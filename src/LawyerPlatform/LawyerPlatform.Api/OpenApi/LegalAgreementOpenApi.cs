using System.Text.Json.Nodes;
using LawyerPlatform.Api.Contracts.Auth;
using LawyerPlatform.Api.Contracts.Consultations;
using LawyerPlatform.Api.Contracts.LegalDocuments;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using LawyerPlatform.Domain.LegalDocuments;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LawyerPlatform.Api.OpenApi;

internal enum LegalAgreementOperation
{
    ProtectedWrite,
    ClientOrGuestSubmission,
    LawyerSubmission,
    Read,
    Accept
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class LegalAgreementEndpointAttribute(LegalAgreementOperation operation) : Attribute
{
    public LegalAgreementOperation Operation { get; } = operation;
    public bool PrivateResponse => Operation is LegalAgreementOperation.Read or LegalAgreementOperation.Accept;
}

internal sealed class LegalAgreementOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.ApiDescription.ActionDescriptor.EndpointMetadata.OfType<LegalAgreementEndpointAttribute>()
            .SingleOrDefault() is not { } marker || operation.Responses is null)
        {
            return;
        }

        var description = marker.Operation switch
        {
            LegalAgreementOperation.ClientOrGuestSubmission => "Submit the current Terms and Conditions and Privacy Policy versions after explicit user action.",
            LegalAgreementOperation.LawyerSubmission => "Submit the current Terms and Conditions, Privacy Policy, and Lawyer Agreement versions after explicit user action.",
            LegalAgreementOperation.Accept => "Submit every outstanding current version. An explicit empty array succeeds only when up to date.",
            LegalAgreementOperation.ProtectedWrite => "Requires current agreement acceptance for the authenticated account.",
            _ => "Returns agreement metadata. Responses use Cache-Control: no-store, private."
        };
        operation.Description = string.IsNullOrEmpty(operation.Description)
            ? description : operation.Description + " " + description;

        operation.Responses.TryAdd("503", new OpenApiResponse { Description = "Agreement processing is unavailable." });
        if (marker.Operation == LegalAgreementOperation.ProtectedWrite)
        {
            operation.Responses.TryAdd("403", new OpenApiResponse { Description = "Forbidden or current legal agreement acceptance required." });
        }
        if (marker.Operation is LegalAgreementOperation.Accept or LegalAgreementOperation.ClientOrGuestSubmission or
            LegalAgreementOperation.LawyerSubmission)
        {
            operation.Responses.TryAdd("409", new OpenApiResponse { Description = "A submitted publication was superseded, or another conflict occurred." });
            operation.Responses.TryAdd("422", new OpenApiResponse { Description = "The agreement input is invalid or incomplete." });
        }
    }
}

internal sealed class LegalAgreementSchemaFilter : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema is not OpenApiSchema mutable || schema.Properties is not { } properties)
        {
            return;
        }

        var type = context.Type;
        if (type == typeof(LegalAgreementAcceptanceItem))
        {
            mutable.Required = new HashSet<string>(["versionId", "language"], StringComparer.Ordinal);
            properties["language"] = Names(["ar", "en"]);
        }
        else if (type == typeof(RegisterAccountRequest) || type == typeof(CreateGuestConsultationRequest) ||
            type == typeof(AcceptCurrentLegalAgreementsRequest))
        {
            (mutable.Required ??= new HashSet<string>(StringComparer.Ordinal)).Add("agreements");
            if (properties["agreements"] is OpenApiSchema agreements)
            {
                agreements.MinItems = type == typeof(AcceptCurrentLegalAgreementsRequest) ? 0 : 2;
                agreements.MaxItems = type == typeof(CreateGuestConsultationRequest) ? 2 : 3;
            }
        }
        else if (type == typeof(LegalAgreementStatus))
        {
            properties["status"] = Names(["UpToDate", "AcceptanceRequired", "ConfigurationUnavailable"]);
            properties["actorType"] = Names(["Client", "Lawyer"]);
        }
        else if (type == typeof(LegalAgreementStatusItem) || type == typeof(LegalAgreementHistoryItem))
        {
            properties["documentType"] = Names(["TermsAndConditions", "PrivacyPolicy", "LawyerAgreement"]);
            properties["actionType"] = Names(["Agreement", "Acknowledgment"]);
            if (type == typeof(LegalAgreementHistoryItem))
            {
                properties["actorType"] = LegalDocumentsSchemaFilter.Names<LegalAgreementActorType>();
                properties["acceptanceSource"] = LegalDocumentsSchemaFilter.Names<LegalAgreementAcceptanceSource>();
            }
        }
    }

    private static OpenApiSchema Names(string[] names) => new()
    {
        Type = JsonSchemaType.String,
        Enum = names.Select(name => (JsonNode)JsonValue.Create(name)!).ToList()
    };
}
