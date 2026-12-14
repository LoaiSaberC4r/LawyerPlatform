using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.AboutUs;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Infrastructure;
using LawyerPlatform.Infrastructure.Persistence;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;

namespace LawyerPlatform.IntegrationTests;

public sealed class AboutUsApiTests
{
    internal const string Sections = "/api/v1/admin/about-us/sections";
    internal const string Services = "/api/v1/admin/about-us/services";
    internal const string Public = "/api/v1/public/about-us";
    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StrictBindingLocalizedFailuresAndOpenApiCoverOnlyApprovedOperations()
    {
        await using var host = new CustomWebApplicationFactory();
        using var client = await AdminAsync(host);
        var first = (await SectionsAsync(client))[0];
        var path = $"{Sections}/{first.Id}";
        await CheckAsync(await client.PutAsJsonAsync(path, new { first.RowVersion }, Ct), HttpStatusCode.BadRequest);
        await CheckAsync(await client.PutAsJsonAsync(path, new { isActive = true }, Ct), HttpStatusCode.BadRequest);
        await CheckAsync(await client.PutAsJsonAsync(path, first, Ct), HttpStatusCode.BadRequest);
        await CheckAsync(await client.PostAsJsonAsync(Services, new { isActive = false, sectionId = first.Id }, Ct), HttpStatusCode.BadRequest);
        await CheckAsync(await client.PutAsJsonAsync(path, new { rowVersion = "AQ==", isActive = false }, Ct),
            HttpStatusCode.UnprocessableEntity, "Validation.AboutUs.InvalidRowVersion");
        await CheckAsync(await client.PutAsJsonAsync(Services + "/reorder", new { items = Array.Empty<object>() }, Ct), HttpStatusCode.NoContent);
        await CheckAsync(await client.PutAsJsonAsync(Sections + "/reorder", new { items = new[] { first } }, Ct), HttpStatusCode.BadRequest);
        await CheckAsync(await client.PutAsJsonAsync(Sections + "/reorder", new { items = Array.Empty<object>() }, Ct),
            HttpStatusCode.UnprocessableEntity, "Validation.AboutUs.InvalidReorderItems");
        foreach (var (lang, message) in new[] { ("en", "Activation"), ("ar", "يتطلب") })
        {
            client.DefaultRequestHeaders.AcceptLanguage.Clear();
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(lang);
            using var response = await client.PutAsJsonAsync(path, new { first.RowVersion, isActive = true, contentAr = "secret.example" }, Ct);
            var error = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.StartsWith(message, error.GetProperty("detail").GetString());
            Assert.DoesNotContain("secret.example", error.ToString());
            await CheckAsync(response, HttpStatusCode.UnprocessableEntity, "AboutUs.BilingualContentRequired");
        }

        var swagger = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json", Ct);
        var paths = swagger.GetProperty("paths");
        Assert.Equal(17, paths.EnumerateObject().Where(p => p.Name.Contains("/about-us", StringComparison.Ordinal))
            .Sum(p => p.Value.EnumerateObject().Count()));
        Assert.Contains("AboutUs.CreateService", paths.GetProperty(Services).GetProperty("post").GetProperty("description").GetString());
        var delete = paths.GetProperty(Services + "/{id}/permanent").GetProperty("delete");
        Assert.Contains("AboutUs.DeleteService", delete.GetProperty("description").GetString());
        Assert.True(delete.GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _));
        foreach (var collection in new[] { "sections", "services" })
        {
            var image = paths.GetProperty($"{Public}/{collection}/{{id}}/image").GetProperty("get").GetProperty("responses");
            Assert.False(image.TryGetProperty("401", out _));
            Assert.True(image.GetProperty("200").GetProperty("content").TryGetProperty("image/webp", out _));
            var upload = paths.GetProperty($"/api/v1/admin/about-us/{collection}/{{id}}/image").GetProperty("put");
            Assert.True(upload.GetProperty("requestBody").GetProperty("content").TryGetProperty("multipart/form-data", out _));
        }
    }

    [Fact]
    public async Task DelegatedOperationsRequireLiveViewAndTheSpecificGrant()
    {
        await using var host = new CustomWebApplicationFactory();
        using var client = CreateClient(host);
        await host.Services.SynchronizePermissionCatalogAsync(Ct);
        await using var setup = host.Services.CreateAsyncScope();
        var db = setup.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        var issuer = setup.ServiceProvider.GetRequiredService<IJwtProvider>();
        var permissions = await db.Permissions.ToDictionaryAsync(p => p.Code, Ct);
        Assert.Equal(58, permissions.Count);
        Assert.Equal(["AboutUs.CreateService", "AboutUs.DeleteService", "AboutUs.Update", "AboutUs.View"],
            permissions.Keys.Where(x => x.StartsWith("AboutUs.", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.False(await db.AdministrativeRolePermissions.AnyAsync(Ct));
        var creator = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var view = Role("View", Permissions.AboutUs.View);
        var update = Role("Update", Permissions.AboutUs.Update);
        var editor = Account(1, false, view, update);
        var viewer = Account(2, false, view);
        var updateOnly = Account(3, false, update);
        var other = Account(4, false, Role("Other", Permissions.Clients.View));
        var restricted = Account(5, true, view, update);
        var create = Account(6, false, view, Role("Create", Permissions.AboutUs.CreateService));
        var delete = Account(7, false, view, Role("Delete", Permissions.AboutUs.DeleteService));
        var lawyer = UserAccount.CreateLawyer("about-lawyer", "ABOUT-LAWYER", "lawyer@example.test",
            "LAWYER@EXAMPLE.TEST", "01099882701", "fixture-hash", now).Value;
        var customer = UserAccount.CreateClient("about-client", "ABOUT-CLIENT", "client@example.test",
            "CLIENT@EXAMPLE.TEST", "01099882702", "fixture-hash", now).Value;
        db.AddRange(lawyer, customer);
        await db.SaveChangesAsync(Ct);

        await CheckAsync(await client.GetAsync(Sections, Ct), HttpStatusCode.Unauthorized);
        UseToken(client, Token(create));
        var service = await CreateServiceAsync(client, false);
        var section = (await SectionsAsync(client))[0];
        foreach (var account in new[] { viewer, updateOnly, other, restricted, lawyer, customer, create, delete })
        {
            UseToken(client, Token(account));
            await CheckAsync(await client.GetAsync(Public, Ct), HttpStatusCode.OK);
            await CheckAsync(await client.GetAsync(Services, Ct),
                account == viewer || account == create || account == delete ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
            await CheckAsync(await UpdateAsync(client, section, true), HttpStatusCode.Forbidden);
            if (account != create) await CheckAsync(await PostAsync(client, false), HttpStatusCode.Forbidden);
            if (account != delete) await CheckAsync(await DeleteAsync(client, service), HttpStatusCode.Forbidden);
        }
        UseToken(client, Token(delete));
        await CheckAsync(await DeleteAsync(client, service), HttpStatusCode.NoContent);
        UseToken(client, Token(editor));
        await CheckAsync(await UpdateAsync(client, section, true), HttpStatusCode.NoContent);
        await CheckAsync(await PostAsync(client, false), HttpStatusCode.Forbidden);
        await using var direct = host.Services.CreateAsyncScope();
        var context = direct.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var sender = direct.ServiceProvider.GetRequiredService<ISender>();
        try
        {
            context.HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new JwtSecurityTokenHandler().ReadJwtToken(Token(editor)).Claims, "test"))
            };
            var current = (await sender.Send(new GetAboutUsSectionsQuery(), Ct)).Value[0];
            Assert.True(update.Deactivate(now).IsSuccess);
            await db.SaveChangesAsync(Ct);
            var denied = await sender.Send(new UpdateAboutUsCommand(AboutUsTarget.Sections, current.Id,
                new(null, null, null, null, false), current.RowVersion), Ct);
            Assert.Equal("Permission.AccessDenied", Assert.Single(denied.Errors).Code);
        }
        finally
        {
            context.HttpContext = null;
        }
        Assert.True(editor.ChangePassword("revoked-hash", now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        await CheckAsync(await client.GetAsync(Sections, Ct), HttpStatusCode.Unauthorized);

        AdministrativeRole Role(string name, string code)
        {
            var role = AdministrativeRole.Create(name, name, null, null, [permissions[code]], creator, now).Value;
            db.Add(role);
            return role;
        }

        UserAccount Account(int n, bool firstLogin, params AdministrativeRole[] roles)
        {
            var account = UserAccount.CreateAdmin($"about{n}", $"ABOUT{n}", $"about{n}@example.test",
                $"ABOUT{n}@EXAMPLE.TEST", $"0109988200{n}", "fixture-hash", now).Value;
            if (!firstLogin) Assert.True(account.ChangePassword("new-hash", now).IsSuccess);
            db.AddRange(account, AdministratorProfile.Create(account, $"Admin {n}", roles, creator, now).Value);
            return account;
        }

        string Token(UserAccount account) => issuer.GenerateToken(account, new PasswordLifecycleState(null, false,
            account.IsFirstLogin, account.IsFirstLogin ? PasswordChangeReason.FirstLogin : PasswordChangeReason.None)).AccessToken;
    }

    internal static async Task<HttpClient> AdminAsync(CustomWebApplicationFactory host)
    {
        var client = CreateClient(host);
        await host.SeedDatabaseAsync(Ct);
        UseToken(client, await LoginAndChangeAdminPasswordAsync(client, Ct));
        return client;
    }

    internal static async Task<AdminAboutUsSection[]> SectionsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<AdminAboutUsSection[]>(Sections, Ct))!;
    internal static async Task<AdminAboutUsService[]> ServicesAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<AdminAboutUsService[]>(Services, Ct))!;
    internal static Task<HttpResponseMessage> UpdateAsync(HttpClient client, AdminAboutUsSection x, bool active) =>
        client.PutAsJsonAsync($"{Sections}/{x.Id}", new { titleAr = "عنوان", titleEn = " Title ", contentAr = "<p>نص</p>",
            contentEn = "<p onclick='evil()'>Text</p><script>secret.example</script>", isActive = active, x.RowVersion }, Ct);

    internal static Task<HttpResponseMessage> PostAsync(HttpClient client, bool active) =>
        client.PostAsJsonAsync(Services, new { titleAr = new string('ع', 200), titleEn = new string('E', 200),
            descriptionAr = "<p>خدمة</p>", descriptionEn = "<i>Service</i>", isActive = active }, Ct);

    internal static async Task<AdminAboutUsService> CreateServiceAsync(HttpClient client, bool active)
    {
        using var response = await PostAsync(client, active);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<AdminAboutUsService>(Ct))!;
    }

    internal static Task<HttpResponseMessage> DeleteAsync(HttpClient client, AdminAboutUsService x) =>
        DeleteBodyAsync(client, $"{Services}/{x.Id}/permanent", new { reason = new string('ح', 500), confirmPermanentDeletion = true, x.RowVersion });

    internal static async Task<HttpResponseMessage> DeleteBodyAsync(HttpClient client, string url, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, url) { Content = JsonContent.Create(body) };
        return await client.SendAsync(request, Ct);
    }

    internal static async Task CheckAsync(HttpResponseMessage response, HttpStatusCode status, string? code = null)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(status == response.StatusCode, $"{response.StatusCode}: {body}");
            Assert.True(response.Headers.CacheControl?.NoStore);
            if (code is not null) Assert.Contains($"\"{code}\"", body);
            if (status == HttpStatusCode.NoContent) Assert.Empty(body);
            Assert.DoesNotContain("SqlException", body);
            Assert.DoesNotContain("secret.example", body);
            Assert.DoesNotContain("CK_Test_AuditFailure", body);
        }
    }
}
