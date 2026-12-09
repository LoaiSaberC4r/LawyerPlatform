using System.Text.Json.Nodes;
using LawyerPlatform.Api.Contracts.LegalDocuments;
using LawyerPlatform.Application.Features.AdminLegalDocuments;
using LawyerPlatform.Application.Features.PublicLegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LawyerPlatform.Api.OpenApi;

[AttributeUsage(AttributeTargets.Class)]
internal sealed class LegalDocumentsEndpointAttribute : Attribute
{
    public bool IsPublic { get; init; }
}

internal sealed class LegalDocumentsOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var legal = context.ApiDescription.ActionDescriptor.EndpointMetadata.OfType<LegalDocumentsEndpointAttribute>()
            .SingleOrDefault();
        if (legal is null || operation.Responses is null)
        {
            return;
        }

        operation.Responses.Remove("422", out var validation);
        operation.Responses["400"] = validation ?? new OpenApiResponse { Description = "Invalid request." };
        if (operation.Responses["400"] is OpenApiResponse badRequest)
        {
            badRequest.Description = "Invalid request, unsupported document type or status, or a validation rule failed.";
        }

        if (legal.IsPublic)
        {
            operation.Responses.Remove("401");
            operation.Responses.Remove("403");
            operation.Responses.Remove("409");
            operation.Description = "Anonymous. Accept-Language selects Arabic or English. The default is Arabic.";
        }
        else if (context.ApiDescription.HttpMethod is "PUT" or "POST")
        {
            operation.Responses["413"] = new OpenApiResponse { Description = "The request exceeds 1,250,000 bytes." };
        }

        if (operation.Responses.TryGetValue("201", out var response) && response is OpenApiResponse created)
        {
            created.Headers = new Dictionary<string, IOpenApiHeader>
            {
                ["Location"] = new OpenApiHeader
                {
                    Description = "Admin version detail URI for the created draft.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uri" }
                }
            };
        }

        foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
        {
            switch (parameter.Name)
            {
                case "documentType":
                    parameter.Schema = LegalDocumentsSchemaFilter.Names<LegalDocumentType>();
                    break;
                case "status":
                    parameter.Schema = LegalDocumentsSchemaFilter.Names<LegalDocumentVersionStatus>();
                    break;
                case "If-Match":
                    parameter.Required = true;
                    parameter.Description = "A single quoted strong Base64 rowVersion. A stale token returns 409.";
                    break;
            }
        }
    }
}

internal sealed class LegalDocumentsSchemaFilter : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        var type = context.Type;
        var properties = schema.Properties;
        if (schema is not OpenApiSchema mutable || properties is null)
        {
            return;
        }

        if (type == typeof(AdminLegalDocumentSummaryResponse) || type == typeof(AdminLegalDocumentVersionResponse) ||
            type == typeof(LegalDocumentVersionSummaryResponse) || type == typeof(PublishedLegalDocumentResponse) ||
            type == typeof(PublishedLegalDocumentSummaryResponse))
        {
            properties["documentType"] = Names<LegalDocumentType>();
            if (properties.ContainsKey("status"))
            {
                properties["status"] = Names<LegalDocumentVersionStatus>();
            }
        }

        if (type == typeof(UpdateLegalDocumentDraftRequest) || type == typeof(PublishLegalDocumentVersionRequest) ||
            type == typeof(DeactivateLegalDocumentVersionRequest))
        {
            (mutable.Required ??= new HashSet<string>(StringComparer.Ordinal)).Add("rowVersion");
            Limit(properties, "rowVersion", 12, "Base64 of the latest 8-byte rowversion.");
        }

        if (type == typeof(DeactivateLegalDocumentVersionRequest))
        {
            (mutable.Required ??= new HashSet<string>(StringComparer.Ordinal)).Add("reason");
            Limit(properties, "reason", LegalDocumentText.ReasonLimit, "Non-blank administrative reason.");
        }
        if (type == typeof(UpdateLegalDocumentDraftRequest))
        {
            Limit(properties, "titleAr", LegalDocumentText.TitleLimit);
            Limit(properties, "titleEn", LegalDocumentText.TitleLimit);
            Limit(properties, "changeSummary", LegalDocumentText.SummaryLimit);
            Limit(properties, "contentAr", LegalDocumentText.ContentLimit, "HTML. Limits apply before and after sanitization.");
            Limit(properties, "contentEn", LegalDocumentText.ContentLimit, "HTML. Limits apply before and after sanitization.");
        }
    }

    internal static OpenApiSchema Names<T>() where T : struct, Enum => new()
    {
        Type = JsonSchemaType.String,
        Enum = Enum.GetNames<T>().Select(name => (JsonNode)JsonValue.Create(name)).ToList()
    };

    private static void Limit(IDictionary<string, IOpenApiSchema> properties, string name, int maxLength,
        string? description = null)
    {
        if (properties.TryGetValue(name, out var property) && property is OpenApiSchema mutable)
        {
            mutable.MaxLength = maxLength;
            mutable.Description = description;
        }
    }
}
