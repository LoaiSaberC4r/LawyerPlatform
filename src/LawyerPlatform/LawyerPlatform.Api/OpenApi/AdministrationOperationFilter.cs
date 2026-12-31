using System.Text.Json.Nodes;
using LawyerPlatform.Api.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace LawyerPlatform.Api.OpenApi;

internal sealed class AdministrationOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var route = context.ApiDescription.RelativePath ?? string.Empty;
        var isAdministration = route.Contains("/admin/", StringComparison.Ordinal) ||
            route.EndsWith("/admin/dashboard", StringComparison.Ordinal);
        if (route.Contains("/account/", StringComparison.Ordinal))
        {
            operation.Description = route.Split("/account/", StringSplitOptions.None)[1] switch
            {
                "lifecycle" => "Lawyer or Client bearer or AccountManagement bearer. Blocking reasons describe permanent deletion. Eligibility is rechecked on execution.",
                "deactivate" => "Active Lawyer or Client bearer. Open consultations prevent deactivation. Sign in again for account management.",
                "reactivate" => "AccountManagement bearer only. Only self-deactivation can be reversed here. Sign in again after success.",
                "hard-delete/request-otp" => "AccountManagement bearer only. Sends a single-use code to the registered email. Requires zero consultation history. Expiry and cooldown are in seconds.",
                "hard-delete/confirm" => "AccountManagement bearer only. Send the challenge ID and email code. A 204 confirms irreversible database deletion. File cleanup runs asynchronously.",
                _ => operation.Description
            };
            return;
        }
        if (!isAdministration && route.Contains("/review", StringComparison.Ordinal))
        {
            operation.Description = route.Contains("/client/", StringComparison.Ordinal)
                ? "Active Client, own completed registered consultation only. One review for life. Use rating 1–5, plain text up to 1000 characters and Anonymous or MaskedName. Comments require approval. Send the current rowVersion on edit (under three hours) and deletion (any time)."
                : "Published reviews only. Sort by Newest, Oldest, HighestRating or LowestRating. Display comments as text. The lawyer route requires the signed-in Lawyer.";
            return;
        }
        if (route.EndsWith("/public/lawyers", StringComparison.Ordinal))
            operation.Description = "MinimumRating 1–5 uses the unrounded average. Sort by Default, HighestRated, MostReviewed, MostBooked or MostCompletedConsultations.";
        var auth = route.Split("/auth/", StringSplitOptions.None);
        var authAction = auth.Length == 2 ? auth[1] : null;
        if (!isAdministration && authAction is not ("me" or "login" or "change-password") &&
            authAction?.StartsWith("change-password/", StringComparison.Ordinal) != true &&
            authAction?.StartsWith("forgot-password/", StringComparison.Ordinal) != true)
        {
            return;
        }

        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
        var requiredPermissions = metadata.OfType<RequirePermissionAttribute>().ToArray();
        var policies = metadata.OfType<AuthorizeAttribute>().Select(attribute => attribute.Policy).ToArray();
        var notes = new List<string>();
        if (requiredPermissions.Length > 0)
        {
            var codes = string.Join(" and ", requiredPermissions.Select(permission => $"`{permission.Permission}`"));
            notes.Add($"SuperAdmin or Admin with {codes}.");
        }
        else if (policies.Contains("SuperAdminOnly", StringComparer.Ordinal))
        {
            notes.Add("SuperAdmin only.");
        }
        else if (policies.Contains("AdministrativeUser", StringComparer.Ordinal))
        {
            notes.Add("SuperAdmin or Admin after completing any mandatory password change. The signed-in account supplies the identity.");
        }
        else if (policies.Contains("AdminOnly", StringComparer.Ordinal))
        {
            notes.Add("Active Admin with a valid bearer token. Restricted first-login tokens are accepted.");
        }

        if (route.Contains("/admin/reviews", StringComparison.Ordinal))
            notes.Add("Use the current rowVersion for moderation. Reject and hide require a reason (up to 1000 characters). Client deletion is irreversible. Identity is restricted to the reviewer route.");
        if (authAction == "login")
        {
            notes.Add("Active accounts receive accessToken. Inactive Lawyers and Clients receive sessionType AccountManagement, managementToken and accountStatus Inactive instead. Use this short-lived bearer only under /account. Mandatory password change requires recovery first for inactive accounts.");
            AddResponse(operation, "401", "Invalid credentials.");
            AddResponse(operation, "403", "Suspended, restricted or password recovery required.");
        }
        if (route.Contains("/admin/lawyers/", StringComparison.Ordinal) || route.Contains("/admin/clients/", StringComparison.Ordinal))
        {
            if (route.EndsWith("/permanent", StringComparison.Ordinal) || route.EndsWith("/deletion-eligibility", StringComparison.Ordinal))
            {
                if (!route.Contains("/documents/", StringComparison.Ordinal))
                    notes.Add("Account must be inactive with no consultation history. Approval, document reviews and audit history do not block account deletion.");
            }
            else if (route.EndsWith("/deactivate", StringComparison.Ordinal) || route.EndsWith("/reactivate-account", StringComparison.Ordinal))
                notes.Add("Send account.rowVersion from the administrative details response. Open consultations block deactivation. Professional approval remains unchanged.");
            else if (route.EndsWith("/reactivate", StringComparison.Ordinal))
                notes.Add(route.Contains("/clients/", StringComparison.Ordinal)
                    ? "Restores an inactive or suspended Client using the current account version."
                    : "Lifts professional suspension after completeness checks. Use reactivate-account for an inactive account.");
        }

        if (authAction is "login" or "change-password")
        {
            notes.Add("Admin passwords have a null passwordExpiresOnUtc. Admin uses email OTP for password changes.");
        }

        if (authAction?.EndsWith("/request-otp", StringComparison.Ordinal) == true)
        {
            notes.Add("The 202 response contains the request ID, expiration in seconds, and resend cooldown in seconds. Defaults are 300 and 60 seconds.");
        }
        else if (authAction?.EndsWith("/verify-otp", StringComparison.Ordinal) == true)
        {
            notes.Add("Successful verification returns a single-use token with a default lifetime of 600 seconds.");
        }

        if (isAdministration && context.ApiDescription.HttpMethod is "POST" or "PUT" && route.Contains('{'))
        {
            notes.Add("Send the latest base64 rowVersion if required by the request schema. Refetch the resource after a 409 conflict.");
        }

        if (operation.Parameters is not null)
        {
            foreach (var parameter in operation.Parameters.OfType<OpenApiParameter>())
            {
                if (string.Equals(parameter.Name, "pageNumber", StringComparison.OrdinalIgnoreCase))
                {
                    parameter.Description = "One-based page number.";
                }
                else if (string.Equals(parameter.Name, "pageSize", StringComparison.OrdinalIgnoreCase))
                {
                    parameter.Description = "Number of results per page. Administrative management accepts 1–100.";
                }
            }
        }

        if (metadata.OfType<BusinessExportEndpointAttribute>().Any())
        {
            notes.Add("Returns an attachment over HTTP or HTTPS. Choose xlsx (default) or csv. Use Accept-Language for ar or en (default). " +
                      "Date filters use yyyy-MM-dd, inclusive UTC days. Repeat a query key for multiple selections. " +
                      "The configured record limit applies to all matching rows.");
            foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
            {
                if (!string.IsNullOrEmpty(parameter.Name))
                {
                    parameter.Name = char.ToLowerInvariant(parameter.Name[0]) + parameter.Name[1..];
                }

                if (parameter.Name?.EndsWith("DateFrom", StringComparison.OrdinalIgnoreCase) == true ||
                    parameter.Name?.EndsWith("DateTo", StringComparison.OrdinalIgnoreCase) == true)
                {
                    parameter.Description = "UTC calendar date, yyyy-MM-dd (inclusive).";
                }
                else if (parameter.Name is "approvalStatuses" or "accountStatuses" or "statuses" or "specializationIds")
                {
                    parameter.Description = "Repeat this query parameter for each selection (OR).";
                }
            }

            AddResponse(operation, "400", "Invalid filter, unsupported format, or too many matching rows.");
            AddResponse(operation, "429", "The available export permits are occupied. Retry after the indicated delay.");
            AddResponse(operation, "503", "Generation or audit persistence failed.");
            if (operation.Responses?.TryGetValue("200", out var success) == true && success is OpenApiResponse attachment)
            {
                attachment.Description = "Localized binary attachment.";
                attachment.Content = new Dictionary<string, OpenApiMediaType>
                {
                    [Application.Features.BusinessExports.BusinessExportFile.ExcelContentType] = Binary(),
                    ["text/csv"] = Binary()
                };
            }
        }

        if (isAdministration || policies.Length != 0)
        {
            AddResponse(operation, "401", "Authentication is missing, expired, or revoked.");
            AddResponse(operation, "403", "The account lacks the required permission or has a mandatory password change.");
        }

        if (context.ApiDescription.HttpMethod is "POST" or "PUT")
        {
            AddResponse(operation, "422", "Validation or business rule failure.");
            if (isAdministration || authAction is "change-password/confirm" or "forgot-password/reset")
            {
                AddResponse(operation, "409", "Concurrency or uniqueness conflict.");
            }
        }

        if (authAction?.Contains('/', StringComparison.Ordinal) == true)
        {
            AddResponse(operation, "429", "Rate limit or resend cooldown.");
        }

        if (notes.Count != 0)
        {
            operation.Description = string.Join("\n\n",
                new[] { operation.Description }.Concat(notes).Where(note => !string.IsNullOrWhiteSpace(note)));
        }

        if (operation.RequestBody is OpenApiRequestBody { Content: { } content } &&
            content.TryGetValue("application/json", out var mediaType))
        {
            mediaType.Example = authAction switch
            {
                "change-password/request-otp" => new JsonObject { ["currentPassword"] = "<current-password>" },
                "change-password/verify-otp" => new JsonObject
                {
                    ["requestId"] = "11111111-1111-4111-8111-111111111111", ["otp"] = "123456"
                },
                "change-password/confirm" => new JsonObject
                {
                    ["requestId"] = "11111111-1111-4111-8111-111111111111", ["changeToken"] = "<single-use-token>",
                    ["newPassword"] = "<new-password>", ["confirmPassword"] = "<new-password>"
                },
                _ => mediaType.Example
            };
        }
    }

    private static OpenApiMediaType Binary() => new()
    {
        Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" }
    };

    private static void AddResponse(OpenApiOperation operation, string status, string description)
    {
        const string ProblemMediaType = "application/problem+json";
        if (operation.Responses is null)
        {
            return;
        }

        var response = operation.Responses.TryGetValue(status, out var existing) && existing is OpenApiResponse mutable
            ? mutable : new OpenApiResponse();
        response.Description = description;
        if (response.Content?.ContainsKey(ProblemMediaType) != true &&
            operation.Responses.TryGetValue("500", out var standard) &&
            standard.Content?.TryGetValue(ProblemMediaType, out var problem) == true)
        {
            response.Content = new Dictionary<string, OpenApiMediaType> { [ProblemMediaType] = problem };
        }

        operation.Responses[status] = response;
    }
}
