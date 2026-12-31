using System.Reflection;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Api.Controllers;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.AdminDashboard;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Administration;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LawyerPlatform.IntegrationTests;

public sealed class AdministrativeArchitectureTests
{
    [Fact]
    public void AdministrativeRoutesDeclareAuthorizationAndControllersUseApplicationDispatch()
    {
        var controllers = typeof(AdminLawyersController).Assembly.ExportedTypes
            .Where(type => type.Name.StartsWith("Admin", StringComparison.Ordinal) && typeof(ControllerBase).IsAssignableFrom(type))
            .ToArray();
        var permissions = new List<string>();
        var management = 0;
        var permanent = 0;
        foreach (var controller in controllers)
        {
            Assert.All(controller.GetConstructors().SelectMany(constructor => constructor.GetParameters()),
                parameter => Assert.False(typeof(DbContext).IsAssignableFrom(parameter.ParameterType)));
            var superAdmin = controller.GetCustomAttributes<AuthorizeAttribute>().Any(attribute => attribute.Policy == "SuperAdminOnly");
            foreach (var action in controller.GetMethods().Where(method => method.GetCustomAttributes<HttpMethodAttribute>().Any()))
            {
                var ownerDeactivation = (controller == typeof(AdminClientsController) || controller == typeof(AdminLawyersController))
                    && action.Name == nameof(AdminClientsController.Deactivate);
                if (ownerDeactivation)
                    Assert.Contains(action.GetCustomAttributes<AuthorizeAttribute>(), a => a.Policy == "SuperAdminOnly");
                if (superAdmin || ownerDeactivation)
                {
                    if (controller == typeof(AdminPermanentDeletionController))
                    {
                        permanent++;
                        var route = Assert.Single(action.GetCustomAttributes<HttpMethodAttribute>());
                        Assert.True(route is HttpDeleteAttribute && route.Template!.EndsWith("/permanent", StringComparison.Ordinal) ||
                            route is HttpGetAttribute && (route.Template!.EndsWith("/deletion-eligibility", StringComparison.Ordinal) ||
                                route.Template.EndsWith("/documents/deleted", StringComparison.Ordinal)));
                        continue;
                    }

                    management++;
                    Assert.DoesNotContain(action.GetCustomAttributes<HttpMethodAttribute>(), attribute => attribute.HttpMethods.Contains("DELETE"));
                }
                else
                {
                    var required = action.GetCustomAttributes<RequirePermissionAttribute>()
                        .Select(attribute => attribute.Permission).ToArray();
                    if (controller == typeof(AdminModuleDeletionController))
                    {
                        var route = Assert.Single(action.GetCustomAttributes<HttpMethodAttribute>()).Template!;
                        string[] expected = route.Split('/')[0] switch
                        {
                            "governorates" => [Permissions.Governorates.View, Permissions.Governorates.HardDelete],
                            "cities" => [Permissions.Cities.View, Permissions.Cities.HardDelete],
                            "areas" => [Permissions.Areas.View, Permissions.Areas.HardDelete],
                            "legal-specializations" => [Permissions.LegalSpecializations.View, Permissions.LegalSpecializations.HardDelete],
                            "contact-inquiries" => [Permissions.ContactInquiries.View, Permissions.ContactInquiries.HardDelete],
                            "legal-documents" => [Permissions.LegalDocuments.View, Permissions.LegalDocuments.HardDeleteDraft],
                            _ => throw new InvalidOperationException()
                        };
                        Assert.Equal(expected.Order(StringComparer.Ordinal), required.Order(StringComparer.Ordinal));
                    }
                    else if (action.GetCustomAttributes<HttpGetAttribute>().Any(attribute => attribute.Template == "export"))
                    {
                        string[] expected = controller.Name switch
                        {
                            nameof(AdminLawyersController) => [Permissions.Lawyers.View, Permissions.Lawyers.Export],
                            nameof(AdminClientsController) => [Permissions.Clients.View, Permissions.Clients.Export],
                            nameof(AdminConsultationRequestsController) => [Permissions.Consultations.View, Permissions.Consultations.Export],
                            _ => throw new InvalidOperationException("Unrecognized business export route.")
                        };
                        Assert.Equal(expected.Order(StringComparer.Ordinal), required.Order(StringComparer.Ordinal));
                    }
                    else if (action.GetCustomAttributes<HttpGetAttribute>()
                             .Any(attribute => attribute.Template?.EndsWith("/agreement-acceptances", StringComparison.Ordinal) == true))
                    {
                        var moduleView = controller.Name switch
                        {
                            nameof(AdminLawyersController) => Permissions.Lawyers.View,
                            nameof(AdminClientsController) => Permissions.Clients.View,
                            nameof(AdminConsultationRequestsController) => Permissions.Consultations.View,
                            _ => throw new InvalidOperationException("Unrecognized agreement evidence route.")
                        };
                        Assert.Equal(2, required.Length);
                        Assert.Contains(Permissions.AgreementAcceptances.View, required);
                        Assert.Contains(moduleView, required);
                    }
                    else if (controller == typeof(AdminAboutUsSectionsController) || controller == typeof(AdminAboutUsServicesController))
                    {
                        var route = Assert.Single(action.GetCustomAttributes<HttpMethodAttribute>());
                        string[] expected = route switch
                        {
                            HttpGetAttribute => [Permissions.AboutUs.View],
                            HttpPostAttribute => [Permissions.AboutUs.View, Permissions.AboutUs.CreateService],
                            HttpDeleteAttribute { Template: "{id:guid}/permanent" } => [Permissions.AboutUs.View, Permissions.AboutUs.DeleteService],
                            _ => [Permissions.AboutUs.View, Permissions.AboutUs.Update]
                        };
                        Assert.Equal(expected.Order(StringComparer.Ordinal), required.Order(StringComparer.Ordinal));
                    }
                    else if (controller == typeof(AdminReviewsController))
                    {
                        string[] expected = action.Name == nameof(AdminReviewsController.Reviewer)
                            ? [Permissions.Reviews.View, Permissions.Reviews.ViewReviewerIdentity]
                            : action.IsDefined(typeof(HttpPostAttribute))
                                ? [Permissions.Reviews.View, Permissions.Reviews.Moderate] : [Permissions.Reviews.View];
                        Assert.Equal(expected.Order(StringComparer.Ordinal), required.Order(StringComparer.Ordinal));
                    }
                    else if (controller == typeof(AdminSocialMediaLinksController))
                    {
                        string[] expected = action.IsDefined(typeof(HttpGetAttribute))
                            ? [Permissions.SocialMedia.View]
                            : [Permissions.SocialMedia.View, Permissions.SocialMedia.Update];
                        Assert.Equal(expected.Order(StringComparer.Ordinal), required.Order(StringComparer.Ordinal));
                    }
                    else if (controller == typeof(AdminLegalDocumentsController) &&
                             !action.GetCustomAttributes<HttpGetAttribute>().Any())
                    {
                        Assert.Equal(2, required.Length);
                        Assert.Contains(Permissions.LegalDocuments.View, required);
                    }
                    else if (controller == typeof(AdminLawyersController) && action.Name is
                             nameof(AdminLawyersController.VerifyDocument) or nameof(AdminLawyersController.RejectDocument) or
                             nameof(AdminLawyersController.GetDocumentVerificationHistory))
                    {
                        string[] expected = action.Name switch
                        {
                            nameof(AdminLawyersController.VerifyDocument) =>
                                [Permissions.Lawyers.View, Permissions.Lawyers.ViewDocuments, Permissions.Lawyers.VerifyDocuments],
                            nameof(AdminLawyersController.RejectDocument) =>
                                [Permissions.Lawyers.View, Permissions.Lawyers.ViewDocuments, Permissions.Lawyers.RejectDocuments],
                            _ => [Permissions.Lawyers.View, Permissions.Lawyers.ViewDocuments]
                        };
                        Assert.Equal(expected.Order(StringComparer.Ordinal), required.Order(StringComparer.Ordinal));
                    }
                    else
                    {
                        Assert.Single(required);
                    }

                    Assert.All(required, code => Assert.True(PermissionCatalog.IsSupported(code)));
                    permissions.AddRange(required);
                }
            }
        }

        Assert.Equal(148, permissions.Count);
        Assert.Equal(24, management);
        Assert.Equal(11, permanent);
        Assert.Equal(PermissionCatalog.ActiveCodes.Order(StringComparer.Ordinal),
            permissions.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(typeof(AdministratorProfile).Assembly.GetReferencedAssemblies(), assembly =>
            assembly.Name!.Contains("EntityFramework", StringComparison.Ordinal) ||
            assembly.Name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) ||
            assembly.Name is "ClosedXML" or "MediatR" or "LawyerPlatform.Application" or "LawyerPlatform.Infrastructure" or "LawyerPlatform.Api");
        Assert.DoesNotContain(typeof(GetPermissionCatalogQuery).Assembly.GetReferencedAssemblies(),
            assembly => assembly.Name is "LawyerPlatform.Api" or "LawyerPlatform.Infrastructure" or "ClosedXML" ||
                        assembly.Name!.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ApplicationRejectsAnonymousDispatchWithoutAnApiController()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new CustomWebApplicationFactory();
        using var client = PhaseOneTestHelpers.CreateClient(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        var catalog = await sender.Send(new GetPermissionCatalogQuery(), ct);
        var dashboard = await sender.Send(new GetAdminDashboardQuery(), ct);
        Assert.Equal(ErrorCodes.Common.Unauthorized, Assert.Single(catalog.Errors).Code);
        Assert.Equal(ErrorCodes.Common.Unauthorized, Assert.Single(dashboard.Errors).Code);
    }

    [Fact]
    public async Task SwaggerDocumentsPermissionsManagementAndRestrictedOtp()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new CustomWebApplicationFactory();
        using var client = PhaseOneTestHelpers.CreateClient(factory);
        var document = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json", ct);
        var paths = document.GetProperty("paths");
        var documentDownload = paths.GetProperty("/api/v1/admin/lawyers/{lawyerId}/documents/{documentId}/content")
            .GetProperty("get");
        Assert.Contains(Permissions.Lawyers.ViewDocuments, documentDownload.GetProperty("description").GetString(), StringComparison.Ordinal);
        var administratorCreation = paths.GetProperty("/api/v1/admin/administrators").GetProperty("post");
        Assert.Contains("SuperAdmin", administratorCreation.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.True(administratorCreation.GetProperty("responses").TryGetProperty("201", out _));
        var otp = paths.GetProperty("/api/v1/auth/change-password/request-otp").GetProperty("post");
        Assert.Contains("Restricted first-login tokens", otp.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.True(otp.GetProperty("responses").TryGetProperty("202", out _));
    }
}
