using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.AdminLegalDocuments;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Infrastructure;
using LawyerPlatform.Infrastructure.Options;
using LawyerPlatform.Infrastructure.Persistence;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using static LawyerPlatform.IntegrationTests.LegalDocumentsApiTests;

namespace LawyerPlatform.IntegrationTests;

public sealed class LegalDocumentsAuthorizationTests
{
    [Fact]
    public async Task ViewAndActionCanComeFromDifferentRolesAndRevocationTakesEffectOnTheNextRequest()
    {
        await using var factory = new CustomWebApplicationFactory();
        using var client = PhaseOneTestHelpers.CreateClient(factory);
        await factory.Services.SynchronizePermissionCatalogAsync(Ct);
        await factory.Services.SynchronizePermissionCatalogAsync(Ct);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        var issuer = scope.ServiceProvider.GetRequiredService<IJwtProvider>();
        var actor = Guid.NewGuid();
        var now = DateTime.UtcNow;
        Assert.Equal(43, await db.Permissions.CountAsync(item => item.IsActive, Ct));
        var legalPermissions = await db.Permissions.Where(item => item.Code.StartsWith("LegalDocuments.")).ToListAsync(Ct);
        Assert.Equal(6, legalPermissions.Count);
        Assert.Empty(await db.AdministrativeRolePermissions.ToListAsync(Ct));

        var view = Role("View", legalPermissions.Single(permission => permission.Code == Permissions.LegalDocuments.View));
        var create = Role("Create", legalPermissions.Single(permission => permission.Code == Permissions.LegalDocuments.Create));
        var unrelated = Role("Unrelated", await db.Permissions.SingleAsync(item => item.Code == Permissions.Clients.View, Ct));
        var viewOnly = Account("viewonly", "01099880001", false, view);
        var createOnly = Account("createonly", "01099880002", false, create);
        var neither = Account("unrelated", "01099880003", false, unrelated);
        var both = Account("both", "01099880004", false, view, create);
        var restricted = Account("restricted", "01099880005", true, view, create);
        var lawyer = UserAccount.CreateLawyer("legal-lawyer", "LEGAL-LAWYER", "legal-lawyer@example.test",
            "LEGAL-LAWYER@EXAMPLE.TEST", "01099880006", "integration-hash", now).Value;
        db.Add(lawyer);
        await db.SaveChangesAsync(Ct);

        const string versions = Admin + "/TermsAndConditions/versions";
        await TryCreate(Token(viewOnly), HttpStatusCode.Forbidden);
        using (var read = await client.GetAsync(Admin, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }
        foreach (var account in new[] { createOnly, neither, restricted, lawyer })
        {
            await TryCreate(Token(account), HttpStatusCode.Forbidden);
            await ProblemAsync(await client.GetAsync(Admin, Ct), HttpStatusCode.Forbidden);
        }
        await TryCreate("invalid-token", HttpStatusCode.Unauthorized);
        await TryCreate(Expired(Token(both), scope.ServiceProvider.GetRequiredService<IOptions<JwtOptions>>().Value),
            HttpStatusCode.Unauthorized);

        await using var mediatorScope = factory.Services.CreateAsyncScope();
        var context = mediatorScope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var sender = mediatorScope.ServiceProvider.GetRequiredService<ISender>();
        try
        {
            context.HttpContext = Principal(Token(createOnly));
            Assert.Equal("Permission.AccessDenied", Assert.Single((await sender.Send(
                new CreateLegalDocumentVersionCommand("RefundPolicy", null), Ct)).Errors).Code);
        }
        finally
        {
            context.HttpContext = null;
        }

        var valid = Token(both);
        PhaseOneTestHelpers.UseToken(client, valid);
        await CreateAsync(client, "TermsAndConditions");
        Assert.True(create.Deactivate(now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        await TryCreate(valid, HttpStatusCode.Forbidden);
        using (var read = await client.GetAsync(Admin, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }

        Assert.True(both.ChangePassword("revoked-hash", now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        await TryCreate(valid, HttpStatusCode.Unauthorized);
        var renewed = Token(both);
        Assert.True(both.Deactivate(now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        await TryCreate(renewed, HttpStatusCode.Unauthorized);

        AdministrativeRole Role(string name, Permission permission)
        {
            var role = AdministrativeRole.Create(name, name, null, null, [permission], actor, now).Value;
            db.Add(role);
            return role;
        }

        UserAccount Account(string name, string phone, bool firstLogin, params AdministrativeRole[] roles)
        {
            var account = UserAccount.CreateAdmin(name, name.ToUpperInvariant(), name + "@example.test",
                name.ToUpperInvariant() + "@EXAMPLE.TEST", phone, "integration-hash", now).Value;
            if (!firstLogin)
            {
                Assert.True(account.ChangePassword("next-hash", now).IsSuccess);
            }
            db.AddRange(account, AdministratorProfile.Create(account, name, roles, actor, now).Value);
            return account;
        }

        string Token(UserAccount account) => issuer.GenerateToken(account, new PasswordLifecycleState(null, false,
            account.IsFirstLogin, account.IsFirstLogin ? PasswordChangeReason.FirstLogin : PasswordChangeReason.None)).AccessToken;

        async Task TryCreate(string token, HttpStatusCode expected)
        {
            PhaseOneTestHelpers.UseToken(client, token);
            await ProblemAsync(await client.PostAsJsonAsync(versions, new { }, Ct), expected);
        }
    }

    private static DefaultHttpContext Principal(string token) => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(new JwtSecurityTokenHandler().ReadJwtToken(token).Claims, "test"))
    };

    private static string Expired(string original, JwtOptions options)
    {
        var handler = new JwtSecurityTokenHandler();
        string[] removed = ["iss", "aud", "nbf", "exp", "iat"];
        var claims = handler.ReadJwtToken(original).Claims.Where(claim => !removed.Contains(claim.Type));
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Key)),
            SecurityAlgorithms.HmacSha256);
        return handler.WriteToken(new JwtSecurityToken(options.Issuer, options.Audience, claims,
            DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddHours(-1), credentials));
    }
}
