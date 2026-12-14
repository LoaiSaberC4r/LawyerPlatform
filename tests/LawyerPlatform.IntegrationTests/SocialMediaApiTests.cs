using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.SocialMedia;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.SocialMedia;
using LawyerPlatform.Infrastructure;
using LawyerPlatform.Infrastructure.Persistence;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;

namespace LawyerPlatform.IntegrationTests;

public sealed class SocialMediaApiTests
{
    internal const string Admin = "/api/v1/admin/social-media-links";
    internal const string Public = "/api/v1/public/social-media-links";
    internal const string Reorder = Admin + "/reorder";
    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BindingValidationLocalizationAndSwaggerMatchTheFourOperations()
    {
        await using var factory = new CustomWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedDatabaseAsync(Ct);
        UseToken(client, await LoginAndChangeAdminPasswordAsync(client, Ct));
        var links = await ReadAsync(client);
        var first = links[0];
        var path = $"{Admin}/{first.Id}";
        await CheckAsync(await client.PutAsJsonAsync(path, new { first.RowVersion }, Ct), HttpStatusCode.BadRequest);
        await CheckAsync(await client.PutAsJsonAsync(path, new { isActive = false }, Ct), HttpStatusCode.BadRequest);
        await CheckAsync(await client.PutAsJsonAsync(path, first, Ct), HttpStatusCode.BadRequest);
        await CheckAsync(await UpdateAsync(client, first with { Id = Guid.Empty }, null, false),
            HttpStatusCode.UnprocessableEntity, "Validation.SocialMedia.InvalidPlatformSelection");
        await CheckAsync(await UpdateAsync(client, first with { Id = Guid.NewGuid() }, null, false),
            HttpStatusCode.NotFound, "SocialMedia.NotFound");
        await CheckAsync(await UpdateAsync(client, first with { RowVersion = "AQ==" }, null, false),
            HttpStatusCode.UnprocessableEntity, "Validation.SocialMedia.InvalidRowVersion");
        await CheckAsync(await UpdateAsync(client, first, "   ", true),
            HttpStatusCode.UnprocessableEntity, "Validation.SocialMedia.UrlRequiredForActivation");
        foreach (var (language, message) in new[] { ("en", "Enter a valid"), ("ar", "يرجى إدخال") })
        {
            client.DefaultRequestHeaders.AcceptLanguage.Clear();
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
            using var invalid = await UpdateAsync(client, first, "file:///private-path", false);
            var problem = await invalid.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.StartsWith(message, problem.GetProperty("detail").GetString());
            Assert.DoesNotContain("private-path", problem.ToString());
            await CheckAsync(invalid, HttpStatusCode.UnprocessableEntity, "Validation.SocialMedia.InvalidUrl");
        }

        await CheckAsync(await ReorderAsync(client, links[..8]), HttpStatusCode.UnprocessableEntity,
            "Validation.SocialMedia.InvalidReorderItemsCount");
        links[0] = first with { Id = Guid.NewGuid() };
        await CheckAsync(await ReorderAsync(client, links), HttpStatusCode.UnprocessableEntity,
            "SocialMedia.InvalidPlatformSelection");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        Assert.False(await db.AdministrativeAuditLogs.AnyAsync(x => x.Action.StartsWith("SocialMedia."), Ct));

        var swagger = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json", Ct);
        var paths = swagger.GetProperty("paths");
        Assert.Equal(4, paths.EnumerateObject().Where(p => p.Name.Contains("social-media-links", StringComparison.Ordinal))
            .Sum(p => p.Value.EnumerateObject().Count()));
        Assert.Contains("SocialMedia.View", paths.GetProperty(Admin).GetProperty("get").GetProperty("description").GetString());
        Assert.False(paths.GetProperty(Public).GetProperty("get").GetProperty("responses").TryGetProperty("401", out _));
        foreach (var write in new[] { Admin + "/{id}", Reorder })
        {
            var put = paths.GetProperty(write).GetProperty("put");
            Assert.Contains("SocialMedia.Update", put.GetProperty("description").GetString());
            foreach (var code in new[] { "204", "400", "401", "403", "409", "422", "500" })
                Assert.True(put.GetProperty("responses").TryGetProperty(code, out _));
        }
        var schemas = swagger.GetProperty("components").GetProperty("schemas");
        Assert.Equal(Enum.GetNames<SocialMediaPlatform>(), schemas.GetProperty(nameof(PublicSocialMediaLinkResponse))
            .GetProperty("properties").GetProperty("platform").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task DelegationRequiresBothLiveGrantsEvenWithAWarmApplicationPermissionReader()
    {
        await using var factory = new CustomWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.Services.SynchronizePermissionCatalogAsync(Ct);
        await using var setup = factory.Services.CreateAsyncScope();
        var db = setup.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        var issuer = setup.ServiceProvider.GetRequiredService<IJwtProvider>();
        var permissions = await db.Permissions.ToDictionaryAsync(p => p.Code, Ct);
        Assert.Equal(58, permissions.Count);
        Assert.Equal(["SocialMedia.Update", "SocialMedia.View"], permissions.Keys
            .Where(code => code.StartsWith("SocialMedia.", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.False(await db.AdministrativeRolePermissions.AnyAsync(Ct));
        var creator = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var view = Role("View", Permissions.SocialMedia.View);
        var update = Role("Update", Permissions.SocialMedia.Update);
        var both = Account(1, false, view, update);
        var viewOnly = Account(2, false, view);
        var updateOnly = Account(3, false, update);
        var neither = Account(4, false, Role("Other", Permissions.Clients.View));
        var restricted = Account(5, true, view, update);
        var lawyer = UserAccount.CreateLawyer("social-lawyer", "SOCIAL-LAWYER", "lawyer@example.test",
            "LAWYER@EXAMPLE.TEST", "01099882701", "fixture-hash", now).Value;
        var customer = UserAccount.CreateClient("social-client", "SOCIAL-CLIENT", "client@example.test",
            "CLIENT@EXAMPLE.TEST", "01099882702", "fixture-hash", now).Value;
        db.AddRange(lawyer, customer);
        await db.SaveChangesAsync(Ct);

        await CheckAsync(await client.GetAsync(Public, Ct), HttpStatusCode.OK);
        await CheckAsync(await client.GetAsync(Admin, Ct), HttpStatusCode.Unauthorized);
        UseToken(client, Token(both));
        var links = await ReadAsync(client);
        var first = links[0];
        client.DefaultRequestHeaders.Authorization = null;
        await CheckAsync(await ReorderAsync(client, links), HttpStatusCode.Unauthorized);
        await CheckAsync(await UpdateAsync(client, first, null, false), HttpStatusCode.Unauthorized);
        UseToken(client, Token(both));
        await CheckAsync(await ReorderAsync(client, links.Select(link =>
            link with { DisplayOrder = 10 - link.DisplayOrder })), HttpStatusCode.NoContent);
        links = await ReadAsync(client);
        Assert.Equal("Snapchat", links[0].Platform);
        first = links[0];
        await CheckAsync(await UpdateAsync(client, first, "http://example.org", true), HttpStatusCode.NoContent);
        foreach (var account in new[] { viewOnly, updateOnly, neither, restricted, lawyer, customer })
        {
            UseToken(client, Token(account));
            await CheckAsync(await client.GetAsync(Public, Ct), HttpStatusCode.OK);
            await CheckAsync(await client.GetAsync(Admin, Ct),
                account == viewOnly ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
            await CheckAsync(await UpdateAsync(client, first, null, false), HttpStatusCode.Forbidden);
            await CheckAsync(await ReorderAsync(client, links), HttpStatusCode.Forbidden);
        }

        await using var direct = factory.Services.CreateAsyncScope();
        var context = direct.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var sender = direct.ServiceProvider.GetRequiredService<ISender>();
        var command = new UpdateSocialMediaLinkCommand(first.Id, null, false, first.RowVersion);
        var validToken = Token(both);
        try
        {
            context.HttpContext = Principal(Token(updateOnly));
            Assert.True((await sender.Send(new GetAdminSocialMediaLinksQuery(), Ct)).IsFailure);
            Assert.Equal("Permission.AccessDenied", Assert.Single((await sender.Send(command, Ct)).Errors).Code);
            context.HttpContext = Principal(validToken);
            await using var granted = factory.Services.CreateAsyncScope();
            var authorized = granted.ServiceProvider.GetRequiredService<ISender>();
            var current = (await authorized.Send(new GetAdminSocialMediaLinksQuery(), Ct)).Value;
            Assert.True(update.Deactivate(now).IsSuccess);
            await db.SaveChangesAsync(Ct);
            var denied = await authorized.Send(command with { RowVersion = current[0].RowVersion }, Ct);
            Assert.Equal("Permission.AccessDenied", Assert.Single(denied.Errors).Code);
            Assert.Equal("Permission.AccessDenied", Assert.Single((await authorized.Send(
                new ReorderSocialMediaLinksCommand(Items(current)), Ct)).Errors).Code);
        }
        finally
        {
            context.HttpContext = null;
        }

        UseToken(client, validToken);
        await CheckAsync(await ReorderAsync(client, links), HttpStatusCode.Forbidden);
        Assert.True(both.ChangePassword("revoked-hash", now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        await CheckAsync(await client.GetAsync(Admin, Ct), HttpStatusCode.Unauthorized);
        await CheckAsync(await UpdateAsync(client, first, null, false), HttpStatusCode.Unauthorized);

        AdministrativeRole Role(string name, string code)
        {
            var role = AdministrativeRole.Create(name, name, null, null, [permissions[code]], creator, now).Value;
            db.Add(role);
            return role;
        }

        UserAccount Account(int n, bool firstLogin, params AdministrativeRole[] roles)
        {
            var account = UserAccount.CreateAdmin($"social{n}", $"SOCIAL{n}", $"social{n}@example.test",
                $"SOCIAL{n}@EXAMPLE.TEST", $"0109988200{n}", "fixture-hash", now).Value;
            if (!firstLogin) Assert.True(account.ChangePassword("new-hash", now).IsSuccess);
            db.AddRange(account, AdministratorProfile.Create(account, $"Admin {n}", roles, creator, now).Value);
            return account;
        }

        string Token(UserAccount account) => issuer.GenerateToken(account, new PasswordLifecycleState(null, false,
            account.IsFirstLogin, account.IsFirstLogin ? PasswordChangeReason.FirstLogin : PasswordChangeReason.None)).AccessToken;

        static DefaultHttpContext Principal(string token) => new()
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new JwtSecurityTokenHandler().ReadJwtToken(token).Claims, "test"))
        };
    }

    internal static async Task<AdminSocialMediaLinkResponse[]> ReadAsync(HttpClient client)
    {
        using var response = await client.GetAsync(Admin, Ct);
        Assert.True(response.Headers.CacheControl?.NoStore);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AdminSocialMediaLinkResponse[]>(Ct))!;
    }

    internal static Task<HttpResponseMessage> UpdateAsync(HttpClient client, AdminSocialMediaLinkResponse link,
        string? url, bool isActive) => client.PutAsJsonAsync($"{Admin}/{link.Id}", new { url, isActive, link.RowVersion }, Ct);

    private static ReorderSocialMediaLinkItem[] Items(IEnumerable<AdminSocialMediaLinkResponse> links) =>
        links.Select(link => new ReorderSocialMediaLinkItem(link.Id, link.DisplayOrder, link.RowVersion)).ToArray();

    internal static Task<HttpResponseMessage> ReorderAsync(HttpClient client, IEnumerable<AdminSocialMediaLinkResponse> links)
        => client.PutAsJsonAsync(Reorder, new { items = Items(links) }, Ct);

    internal static async Task CheckAsync(HttpResponseMessage response, HttpStatusCode status, string? code = null)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(status == response.StatusCode, $"{response.StatusCode}: {body}");
            Assert.True(response.Headers.CacheControl?.NoStore);
            if (status == HttpStatusCode.InternalServerError)
            {
                Assert.DoesNotContain("secret.example", body);
                Assert.DoesNotContain("SqlException", body);
                Assert.DoesNotContain("CK_Test_AuditFailure", body);
            }
            if (status == HttpStatusCode.NoContent) Assert.Empty(body);
            if (code is not null) Assert.Contains($"\"{code}\"", body);
        }
    }
}
