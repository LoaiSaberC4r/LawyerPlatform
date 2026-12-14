using System.Text.Json.Nodes;
using LawyerPlatform.Api.Contracts.SocialMedia;
using LawyerPlatform.Application.Features.SocialMedia;
using LawyerPlatform.Domain.SocialMedia;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LawyerPlatform.Api.OpenApi;

[AttributeUsage(AttributeTargets.Class)]
internal sealed class SocialMediaEndpointAttribute : Attribute;

internal sealed class SocialMediaOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
        if (!metadata.OfType<SocialMediaEndpointAttribute>().Any() || operation.Responses is not { } responses)
            return;

        responses.TryAdd("500", new OpenApiResponse { Description = "Unexpected server error." });
        if (context.ApiDescription.HttpMethod == "GET")
        {
            responses.Remove("404");
            responses.Remove("409");
            responses.Remove("422");
            if (metadata.OfType<IAllowAnonymous>().Any())
            {
                operation.Security = [];
                responses.Remove("401");
                responses.Remove("403");
                operation.Description = "Anonymous. Active links in display order, retaining gaps. May return an empty array.";
            }
            else
            {
                operation.Description += " Returns all nine links in display order with the current row versions.";
            }
            return;
        }

        responses.Remove("200");
        responses.TryAdd("400", new OpenApiResponse { Description = "Malformed JSON or binding failure." });
        if (context.ApiDescription.RelativePath?.EndsWith("/reorder", StringComparison.Ordinal) == true)
        {
            responses.Remove("404");
            operation.Description += " Submit all nine IDs, distinct positions 1–9 and every current rowVersion. A stale token rejects the entire change.";
        }
        else
        {
            responses.TryAdd("404", new OpenApiResponse { Description = "Unknown link ID." });
            operation.Description += " Replace the URL and activation state. Clear the URL only while inactive.";
        }
    }
}

internal sealed class SocialMediaSchemaFilter : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        var type = context.Type;
        if (schema is not OpenApiSchema { Properties: { } fields } model ||
            (type != typeof(AdminSocialMediaLinkResponse) && type != typeof(PublicSocialMediaLinkResponse) &&
             type != typeof(UpdateSocialMediaLinkRequest) && type != typeof(ReorderSocialMediaLinksRequest) &&
             type != typeof(ReorderSocialMediaLinkItem)))
            return;

        model.Required = fields.Keys.ToHashSet(StringComparer.Ordinal);
        if (type == typeof(UpdateSocialMediaLinkRequest))
            model.Required.Remove("url");
        if (fields.ContainsKey("platform"))
            fields["platform"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = Enum.GetNames<SocialMediaPlatform>().Select(name => (JsonNode)JsonValue.Create(name)).ToList()
            };
        if (fields.TryGetValue("rowVersion", out var token) && token is OpenApiSchema version)
        {
            version.Type = JsonSchemaType.String;
            version.MinLength = version.MaxLength = 12;
            version.Description = "Canonical Base64 for eight bytes. Reload the admin list after 204 or 409.";
        }
        if (fields.TryGetValue("url", out var address) && address is OpenApiSchema url)
        {
            url.MaxLength = SocialMediaLink.MaxUrlLength;
            url.Description = "Absolute HTTP or HTTPS URL after trimming. Required when active.";
        }
        if (fields.TryGetValue("items", out var list) && list is OpenApiSchema items)
        {
            items.Type = JsonSchemaType.Array;
            items.MinItems = items.MaxItems = SocialMediaLink.PlatformCount;
        }
        if (fields.TryGetValue("displayOrder", out var position) && position is OpenApiSchema order)
        {
            order.Minimum = "1";
            order.Maximum = "9";
        }
    }
}
