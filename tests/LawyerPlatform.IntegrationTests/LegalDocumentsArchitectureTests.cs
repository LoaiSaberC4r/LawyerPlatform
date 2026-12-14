using System.Reflection;
using BuildingBlock.Application.Abstraction.Persistence;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Api.Controllers;
using LawyerPlatform.Application.Features.AdminLegalDocuments;
using LawyerPlatform.Application.Features.PublicLegalDocuments;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.LegalDocuments;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Routing;

namespace LawyerPlatform.IntegrationTests;

public sealed class LegalDocumentsArchitectureTests
{
    [Fact]
    public void AdministrativeAuthorizationAndTransactionsMatchTheExactRouteContract()
    {
        const string view = Permissions.LegalDocuments.View;
        var id = Guid.NewGuid();
        var declared = new (string Action, object Request, string? AdditionalPermission)[]
        {
            (nameof(AdminLegalDocumentsController.GetAll), new GetAdminLegalDocumentsQuery(), null),
            (nameof(AdminLegalDocumentsController.GetHistory), new GetAdminLegalDocumentVersionsQuery("PrivacyPolicy"), null),
            (nameof(AdminLegalDocumentsController.GetVersion), new GetAdminLegalDocumentVersionQuery("PrivacyPolicy", id), null),
            (nameof(AdminLegalDocumentsController.Create), new CreateLegalDocumentVersionCommand("PrivacyPolicy", null),
                Permissions.LegalDocuments.Create),
            (nameof(AdminLegalDocumentsController.Update), new UpdateLegalDocumentDraftCommand("PrivacyPolicy", id, null,
                null, null, null, null, null), Permissions.LegalDocuments.Update),
            (nameof(AdminLegalDocumentsController.Publish), new PublishLegalDocumentVersionCommand("PrivacyPolicy", id, null),
                Permissions.LegalDocuments.Publish),
            (nameof(AdminLegalDocumentsController.Deactivate),
                new DeactivateLegalDocumentVersionCommand("RefundPolicy", id, null, null), Permissions.LegalDocuments.Deactivate),
            (nameof(AdminLegalDocumentsController.Delete), new DeleteLegalDocumentDraftCommand("PrivacyPolicy", id, null),
                Permissions.LegalDocuments.DeleteDraft)
        };
        Assert.Equal(declared.Length, typeof(AdminLegalDocumentsController).GetMethods()
            .Count(action => action.GetCustomAttributes<HttpMethodAttribute>().Any()));
        foreach (var (action, request, additionalPermission) in declared)
        {
            var method = typeof(AdminLegalDocumentsController).GetMethod(action)!;
            var api = method.GetCustomAttributes<RequirePermissionAttribute>().Select(attribute => attribute.Permission).ToArray();
            if (additionalPermission is null)
            {
                Assert.Equal(view, Assert.Single(api));
                Assert.Equal(view, Assert.IsAssignableFrom<IPermissionRequest>(request).RequiredPermission);
            }
            else
            {
                string[] expected = [view, additionalPermission];
                Assert.Equal(expected.Order(StringComparer.Ordinal), api.Order(StringComparer.Ordinal));
                Assert.Equal(expected, Assert.IsAssignableFrom<IMultiplePermissionRequest>(request).RequiredPermissions);
                Assert.IsAssignableFrom<ITransactionalCommand<LawyerPlatformWritePersistence>>(request);
            }
        }

        var catalog = PermissionCatalog.Definitions.Where(permission => permission.Module == "LegalDocuments")
            .OrderBy(permission => permission.DisplayOrder).ToArray();
        Assert.Equal(54, PermissionCatalog.ActiveCodes.Count);
        Assert.Equal(declared.Select(entry => entry.AdditionalPermission ?? view).Distinct().Append(Permissions.LegalDocuments.HardDeleteDraft), catalog.Select(item => item.Code));
        Assert.All(catalog, permission =>
        {
            Assert.True(permission.IsActive);
            Assert.False(string.IsNullOrWhiteSpace(permission.DescriptionAr));
            Assert.False(string.IsNullOrWhiteSpace(permission.DescriptionEn));
        });

        Assert.IsType<AllowAnonymousAttribute>(Assert.Single(
            typeof(PublicLegalDocumentsController).GetCustomAttributes<AllowAnonymousAttribute>()));
        Assert.False(typeof(IPermissionRequest).IsAssignableFrom(typeof(GetPublishedLegalDocumentQuery)));
        Assert.False(typeof(IPermissionRequest).IsAssignableFrom(typeof(GetPublishedLegalDocumentsQuery)));
        Assert.Equal(typeof(ISender), Assert.Single(typeof(AdminLegalDocumentsController).GetConstructors()
            .Single().GetParameters()).ParameterType);
        Assert.Equal(typeof(ISender), Assert.Single(typeof(PublicLegalDocumentsController).GetConstructors()
            .Single().GetParameters()).ParameterType);
    }

    [Fact]
    public void DomainAndApplicationKeepTheirDependencyBoundaries()
    {
        foreach (var assembly in new[] { typeof(LegalDocument).Assembly, typeof(GetAdminLegalDocumentsQuery).Assembly })
        {
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), reference => reference.Name is { } name &&
                (name.Contains("EntityFramework", StringComparison.Ordinal) ||
                 name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) ||
                 name is "LawyerPlatform.Api" or "LawyerPlatform.Infrastructure" or "HtmlSanitizer" or "AngleSharp"));
        }
        Assert.DoesNotContain(typeof(LegalDocument).Assembly.GetReferencedAssemblies(), reference =>
            reference.Name is "MediatR" or "LawyerPlatform.Application");
    }
}
