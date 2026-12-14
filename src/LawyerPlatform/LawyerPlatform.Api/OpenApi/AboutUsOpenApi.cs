using System.Text.Json.Nodes;
using LawyerPlatform.Application.Features.AboutUs;
using LawyerPlatform.Domain.AboutUs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LawyerPlatform.Api.OpenApi;

[AttributeUsage(AttributeTargets.Class)]
internal sealed class AboutUsEndpointAttribute : Attribute;

internal sealed class AboutUsOperationFilter : IOperationFilter
{
    private static readonly string[] ImageTypes = ["image/jpeg", "image/png", "image/webp"];

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
        if (!metadata.OfType<AboutUsEndpointAttribute>().Any() || operation.Responses is not { } responses) return;
        var path = context.ApiDescription.RelativePath!;
        var image = path.EndsWith("/image", StringComparison.Ordinal);
        var anonymous = metadata.OfType<IAllowAnonymous>().Any();
        var method = context.ApiDescription.HttpMethod;
        if (anonymous)
        {
            operation.Security = [];
            responses.Remove("401");
            responses.Remove("403");
            operation.Description = "Anonymous. Only active sections and their active services are visible.";
        }

        operation.Description += " Errors use localized ProblemDetails (Accept-Language ar or en, default en).";
        responses.TryAdd("500", new OpenApiResponse { Description = "Unexpected server error." });
        responses.TryAdd("429", new OpenApiResponse { Description = "Request rate limit exceeded." });
        if (image)
            responses.TryAdd("503", new OpenApiResponse { Description = "Image storage unavailable." });
        if (method == "GET")
        {
            responses.Remove("409");
            responses.Remove("422");
            if (image)
            {
                responses["404"] = new OpenApiResponse { Description = "Image missing or unavailable for this audience." };
                responses["200"] = new OpenApiResponse
                {
                    Description = "Streamed image. Cache-Control no-store and X-Content-Type-Options nosniff.",
                    Content = ImageTypes.ToDictionary(mime => mime,
                        _ => new OpenApiMediaType { Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" } })
                };
            }
            else
            {
                responses.Remove("404");
                operation.Description += anonymous
                    ? " Returns one language. Only Services includes a services array."
                    : " Returns all records in display order, both languages and current row versions.";
            }
            return;
        }

        responses.Remove("200");
        responses.TryAdd("400", new OpenApiResponse { Description = "Malformed request or binding failure." });
        responses.TryAdd("409", new OpenApiResponse { Description = "Stale row version or state conflict. Reload the list." });
        responses.TryAdd("413", new OpenApiResponse { Description = "Request too large." });
        responses.TryAdd("415", new OpenApiResponse { Description = "Unsupported request media type." });
        responses.TryAdd("422", new OpenApiResponse { Description = "Validation failed." });
        if (operation.RequestBody is OpenApiRequestBody body) body.Required = true;
        if (method == "POST" || path.EndsWith("/reorder", StringComparison.Ordinal)) responses.Remove("404");
        else responses.TryAdd("404", new OpenApiResponse { Description = "Record not found." });
        operation.Description += (method, image) switch
        {
            ("POST", _) => " Append one service (maximum 30). Active content must be bilingual.",
            ("DELETE", false) => " Permanently delete an inactive service. Send reason, confirmPermanentDeletion=true and current rowVersion in JSON.",
            ("DELETE", true) => " Send current rowVersion in JSON. Removing an absent image is a no-op.",
            ("PUT", true) => " Multipart file and current rowVersion. Static JPEG, PNG or WebP up to 5 MiB and 4096 × 4096 pixels.",
            _ when path.EndsWith("/reorder", StringComparison.Ordinal) => " Include every ID, even inactive and unchanged rows, with current rowVersion and unique positions 1 through count.",
            _ => " Replace both languages and isActive. Activation requires meaningful bilingual titles and sanitized HTML."
        };
    }
}

internal sealed class AboutUsSchemaFilter : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema is not OpenApiSchema { Properties: { } fields } model ||
            context.Type.Namespace is not ("LawyerPlatform.Api.Contracts.AboutUs" or "LawyerPlatform.Application.Features.AboutUs")) return;
        model.Required = fields.Keys.Where(name => name != "services" && (context.Type.Name.StartsWith("Admin", StringComparison.Ordinal) ||
            context.Type.Name.StartsWith("Public", StringComparison.Ordinal) ||
            name is "isActive" or "rowVersion" or "id" or "displayOrder" or "reason" or "confirmPermanentDeletion" or "items" or "file"))
            .ToHashSet(StringComparer.Ordinal);
        if (fields.ContainsKey("sectionType"))
            fields["sectionType"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = Enum.GetNames<AboutUsSectionType>().Select(name => (JsonNode)JsonValue.Create(name)).ToList()
            };
        foreach (var (name, property) in fields)
        {
            if (property is not OpenApiSchema field) continue;
            switch (name)
            {
                case "titleAr" or "titleEn" or "title": field.MaxLength = AboutUsLimits.MaximumTitleLength; break;
                case "descriptionAr" or "descriptionEn" or "description": field.MaxLength = AboutUsLimits.MaximumServiceDescriptionLength; break;
                case "contentAr" or "contentEn" or "content": field.MaxLength = AboutUsLimits.MaximumSectionContentLength; break;
                case "reason": field.MaxLength = AboutUsLimits.MaximumDeletionReasonLength; break;
                case "rowVersion":
                    field.Type = JsonSchemaType.String;
                    field.MinLength = field.MaxLength = 12;
                    field.Description = "Canonical Base64 of eight bytes. Reload the list after 204 or 409.";
                    break;
                case "items": field.MaxItems = AboutUsLimits.MaximumServices; break;
            }
        }
    }
}
