using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using BuildingBlock.Application.Abstraction.Encryption;
using BuildingBlock.Application.Abstraction.Persistence;
using LawyerPlatform.Api.Contracts.LegalDocuments;
using LawyerPlatform.Api.Controllers;
using LawyerPlatform.Application.Behaviors;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Clients;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Infrastructure;
using LawyerPlatform.Infrastructure.Persistence;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LawyerPlatform.IntegrationTests.LegalDocumentsApiTests;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;

namespace LawyerPlatform.IntegrationTests;

public sealed class LegalAgreementAcceptanceApiTests
{
    internal const string StatusPath = "/api/v1/me/legal-agreements";

    [Fact]
    public async Task ExistingAccountCanReadAndSignInWhileMissingPublicationOrAcceptance()
    {
        await using var factory = new CustomWebApplicationFactory();
        await factory.SeedDatabaseAsync(Ct);
        using var admin = CreateClient(factory);
        UseToken(admin, await LoginAndChangeAdminPasswordAsync(admin, Ct));
        using var client = CreateClient(factory);
        var profileId = await SeedLegacyClientAsync(factory.Services, "legacy.agreements", "01123480001");
        UseToken(client, await LoginAndReadTokenAsync(client, "legacy.agreements", ClientPassword, Ct));

        var profile = await client.GetFromJsonAsync<JsonElement>("/api/v1/client/profile", Ct);
        var edit = new { fullName = "Updated legacy client", rowVersion = profile.GetProperty("rowVersion").GetString() };
        var swagger = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json", Ct);
        var schema = swagger.GetProperty("components").GetProperty("schemas").GetProperty("RegisterAccountRequest");
        Assert.Contains(schema.GetProperty("required").EnumerateArray(), item => item.GetString() == "agreements");
        var paths = swagger.GetProperty("paths");
        Assert.True(paths.GetProperty(StatusPath + "/accept").GetProperty("post").GetProperty("responses").TryGetProperty("409", out _));
        Assert.True(paths.GetProperty("/api/v1/client/profile").GetProperty("put").GetProperty("responses").TryGetProperty("503", out _));

        var queries = factory.Services.GetRequiredService<TestDbCommandCounter>();
        queries.Reset();
        var unavailable = await ReadAsync<LegalAgreementStatus>(await client.GetAsync(StatusPath, Ct));
        Assert.Single(queries.Commands, command => command.Contains("LegalAgreementAcceptances", StringComparison.Ordinal));
        Assert.DoesNotContain(queries.Commands, command => command.Contains("ContentAr", StringComparison.Ordinal) ||
            command.Contains("ContentEn", StringComparison.Ordinal));
        Assert.Equal("ConfigurationUnavailable", unavailable.Status);
        Assert.Equal(2, unavailable.Agreements.Count);
        Assert.All(unavailable.Agreements, item =>
        {
            Assert.False(item.IsAvailable);
            Assert.Null(item.CurrentVersionId);
        });
        await AssertAgreementProblemAsync(await client.PutAsJsonAsync("/api/v1/client/profile", edit, Ct),
            HttpStatusCode.ServiceUnavailable, "RequiredDocumentUnavailable");
        var empty = await client.GetFromJsonAsync<JsonElement>(StatusPath + "/history", Ct);
        Assert.Empty(empty.GetProperty("items").EnumerateArray());

        var terms = await PublishDocumentAsync(admin, "TermsAndConditions");
        var privacy = await PublishDocumentAsync(admin, "PrivacyPolicy");
        await AssertAgreementProblemAsync(await client.PutAsJsonAsync("/api/v1/client/profile", edit, Ct),
            HttpStatusCode.Forbidden, "AcceptanceRequired");
        await AssertAgreementProblemAsync(await AcceptAsync(client, [terms]),
            HttpStatusCode.UnprocessableEntity, "AcceptanceSetInvalid");
        await AssertAgreementProblemAsync(await AcceptAsync(client, [terms, terms]),
            HttpStatusCode.UnprocessableEntity, "AcceptanceSetInvalid");
        await AssertAgreementProblemAsync(await AcceptAsync(client, [terms, privacy with { Language = "EN" }]),
            HttpStatusCode.UnprocessableEntity, "InvalidLanguage");

        var status = await ReadAsync<LegalAgreementStatus>(await AcceptAsync(client, [terms, privacy]));
        Assert.True(status.IsAcceptanceComplete);
        Assert.All(status.Agreements, item => Assert.True(item.IsAccepted));
        Assert.Equal("Acknowledgment", status.Agreements[1].ActionType);
        using var updated = await client.PutAsJsonAsync("/api/v1/client/profile", edit, Ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var monitored = await ReadAsync<JsonElement>(await admin.GetAsync(
            $"/api/v1/admin/clients/{profileId:D}/agreement-acceptances?pageSize=1", Ct));
        Assert.Equal(2, monitored.GetProperty("history").GetProperty("totalItems").GetInt32());
        Assert.True(monitored.GetProperty("history").GetProperty("hasNextPage").GetBoolean());
        using var forbidden = await admin.PostAsJsonAsync(StatusPath + "/accept", new { agreements = new[] { terms } }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task LawyerRegistrationRequiresThreeAndReplacementRequiresOnlyTheChangedVersion()
    {
        await using var factory = new AgreementEnabledWebApplicationFactory();
        await factory.SeedDatabaseAsync(Ct);
        using var admin = CreateClient(factory);
        UseToken(admin, await LoginAndChangeAdminPasswordAsync(admin, Ct));
        using var client = CreateClient(factory);
        await AssertAgreementProblemAsync(await RegisterAsync(client, "lawyers", "lawyer.agreements", "01123480002", null),
            HttpStatusCode.UnprocessableEntity, "AcceptanceSetInvalid");
        using var registered = await RegisterAsync(client, "lawyers", "lawyer.agreements", "01123480002", AgreementTestData.Lawyer);
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        var registration = await registered.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("Draft", registration.GetProperty("approvalStatus").GetString());
        var profileId = registration.GetProperty("lawyerProfileId").GetGuid();
        UseToken(client, await LoginAndReadTokenAsync(client, "lawyer.agreements", ClientPassword, Ct));

        var previous = AgreementTestData.Lawyer[2];
        var replacement = await PublishDocumentAsync(admin, "LawyerAgreement");
        var status = await ReadAsync<LegalAgreementStatus>(await client.GetAsync(StatusPath, Ct));
        Assert.Equal("AcceptanceRequired", status.Status);
        Assert.Equal(replacement.VersionId, Assert.Single(status.Agreements, item => !item.IsAccepted).CurrentVersionId);

        await AssertAgreementProblemAsync(await AcceptAsync(client, [previous]),
            HttpStatusCode.Conflict, "VersionOutdated");
        await AssertAgreementProblemAsync(await AcceptAsync(client, []),
            HttpStatusCode.UnprocessableEntity, "AcceptanceSetInvalid");
        Assert.True((await ReadAsync<LegalAgreementStatus>(await AcceptAsync(client, [replacement]))).IsAcceptanceComplete);
        Assert.True((await ReadAsync<LegalAgreementStatus>(await AcceptAsync(client, [replacement with { Language = "ar" }]))).IsAcceptanceComplete);
        Assert.True((await ReadAsync<LegalAgreementStatus>(await AcceptAsync(client, []))).IsAcceptanceComplete);

        var result = await ReadAsync<JsonElement>(await admin.GetAsync(
            $"/api/v1/admin/lawyers/{profileId:D}/agreement-acceptances", Ct));
        var history = result.GetProperty("history").GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(4, history.Length);
        Assert.All(history, item =>
        {
            Assert.False(item.TryGetProperty("correlationId", out _));
            Assert.False(item.TryGetProperty("contentHtml", out _));
        });
        var newEvidence = Assert.Single(history, item => item.GetProperty("versionId").GetGuid() == replacement.VersionId);
        Assert.Equal("en", newEvidence.GetProperty("language").GetString());
        Assert.Equal("ReAcceptance", newEvidence.GetProperty("acceptanceSource").GetString());
    }

    [Fact]
    public async Task EvidenceMonitoringRequiresBothGrantsInApiAndApplication()
    {
        await using var factory = new AgreementEnabledWebApplicationFactory();
        await factory.Services.SynchronizePermissionCatalogAsync(Ct);
        var profileId = await SeedLegacyClientAsync(factory.Services, "monitoring-client", "01123480004");
        using var client = CreateClient(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        var issuer = scope.ServiceProvider.GetRequiredService<IJwtProvider>();
        var actor = Guid.NewGuid();
        var now = DateTime.UtcNow;
        async Task<AdministrativeRole> CreateRoleAsync(string name, string code)
        {
            var permission = await db.Permissions.SingleAsync(item => item.Code == code, Ct);
            var role = AdministrativeRole.Create(name, name, null, null, [permission], actor, now).Value;
            db.Add(role);
            return role;
        }

        string CreateAdmin(string name, string phone, params AdministrativeRole[] roles)
        {
            var email = name + "@example.test";
            var account = UserAccount.CreateAdmin(name, name.ToUpperInvariant(), email, email.ToUpperInvariant(),
                phone, "test-hash", now).Value;
            Assert.True(account.ChangePassword("test-changed-hash", now).IsSuccess);
            db.AddRange(account, AdministratorProfile.Create(account, name, roles, actor, now).Value);
            return issuer.GenerateToken(account, new PasswordLifecycleState(null, false, false, PasswordChangeReason.None)).AccessToken;
        }

        var clients = await CreateRoleAsync("Clients View", Permissions.Clients.View);
        var evidence = await CreateRoleAsync("Agreement View", Permissions.AgreementAcceptances.View);
        var clientsOnly = CreateAdmin("agreement-clients-only", "01123480005", clients);
        var evidenceOnly = CreateAdmin("agreement-evidence-only", "01123480006", evidence);
        var both = CreateAdmin("agreement-both-grants", "01123480007", clients, evidence);
        await db.SaveChangesAsync(Ct);

        var url = $"/api/v1/admin/clients/{profileId:D}/agreement-acceptances";
        foreach (var token in new[] { clientsOnly, evidenceOnly })
        {
            UseToken(client, token);
            using var denied = await client.GetAsync(url, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            await using var direct = factory.Services.CreateAsyncScope();
            var accessor = direct.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            accessor.HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new JwtSecurityTokenHandler().ReadJwtToken(token).Claims, "test"))
            };
            try
            {
                var deniedDirect = await direct.ServiceProvider.GetRequiredService<ISender>()
                    .Send(new GetClientAgreementAcceptancesQuery(profileId, "ar", 1, 20), Ct);
                Assert.Equal("Permission.AccessDenied", Assert.Single(deniedDirect.Errors).Code);
            }
            finally
            {
                accessor.HttpContext = null;
            }
        }

        UseToken(client, both);
        var read = await ReadAsync<JsonElement>(await client.GetAsync(url, Ct));
        Assert.Equal(profileId, read.GetProperty("profileId").GetGuid());
        Assert.Equal("AcceptanceRequired", read.GetProperty("agreementStatus").GetProperty("status").GetString());
        using var missing = await client.GetAsync($"/api/v1/admin/clients/{Guid.NewGuid():D}/agreement-acceptances", Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.True(evidence.Deactivate(now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        using var revoked = await client.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
    }

    [Fact]
    public async Task PersistedEvidenceRejectsSyncUpdateAndAsyncDelete()
    {
        await using var factory = new AgreementEnabledWebApplicationFactory();
        using var client = CreateClient(factory);
        using var response = await RegisterAsync(client, "clients", "immutable.agreements", "01123480003", AgreementTestData.Client);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        var evidence = await db.LegalAgreementAcceptances.FirstAsync(Ct);
        Assert.Equal(DateTimeKind.Utc, evidence.AcceptedOnUtc.Kind);
        db.Entry(evidence).Property(item => item.Language).CurrentValue = "ar";
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        db.ChangeTracker.Clear();
        evidence = await db.LegalAgreementAcceptances.FirstAsync(Ct);
        Assert.Equal("en", evidence.Language);
        db.Remove(evidence);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
        Assert.Equal(2, await db.LegalAgreementAcceptances.AsNoTracking().CountAsync(Ct));
    }

    [Fact]
    public void OwnBusinessMutationsAreExplicitlyClassifiedAndTransactional()
    {
        Type[] controllers = [typeof(ClientController), typeof(LawyerController), typeof(ClientConsultationRequestsController),
            typeof(LawyerConsultationRequestsController)];
        var writes = controllers.SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(HttpPostAttribute)) || method.IsDefined(typeof(HttpPutAttribute)) ||
                method.IsDefined(typeof(HttpDeleteAttribute)) || method.IsDefined(typeof(HttpPatchAttribute))).ToArray();
        var reviewWrites = typeof(ClientReviewsController).GetMethods()
            .Where(m => m.IsDefined(typeof(HttpPostAttribute)) || m.IsDefined(typeof(HttpPutAttribute)));
        writes = [.. writes, .. reviewWrites]; // Owner removal remains available independently of new publications.
        Assert.Equal(13, writes.Length);
        Assert.All(writes, method => Assert.Contains(method.CustomAttributes, attribute =>
            attribute.AttributeType.Name == "LegalAgreementEndpointAttribute" &&
            attribute.ConstructorArguments is [{ Value: 0 }]));
        var commands = typeof(IRequiresCurrentLegalAgreementAcceptance).Assembly.GetTypes()
            .Where(type => type.IsClass && type.IsAssignableTo(typeof(IRequiresCurrentLegalAgreementAcceptance))).ToArray();
        Assert.Equal(13, commands.Length);
        Assert.All(commands, type => Assert.True(type.IsAssignableTo(typeof(ITransactionalCommand<LawyerPlatformWritePersistence>))));
        Assert.True(typeof(AcceptCurrentLegalAgreementsCommand).IsAssignableTo(typeof(ITransactionalCommand<LawyerPlatformWritePersistence>)));
    }

    internal static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string role, string userName,
        string phoneNumber, IReadOnlyList<LegalAgreementAcceptanceItem>? agreements) =>
        client.PostAsJsonAsync($"/api/v1/auth/{role}/register", new
        {
            fullName = "Agreement test account", userName, email = userName + "@example.test",
            phoneNumber, password = ClientPassword, agreements
        }, Ct);

    internal static Task<HttpResponseMessage> AcceptAsync(HttpClient client, IReadOnlyList<LegalAgreementAcceptanceItem> agreements) =>
        client.PostAsJsonAsync(StatusPath + "/accept", new { agreements }, Ct);

    internal static async Task<LegalAgreementAcceptanceItem> PublishDocumentAsync(HttpClient admin, string type)
    {
        var draft = await SaveAsync(admin, await CreateAsync(admin, type), "Agreement fixture", "Test revision");
        await VersionAsync(await PublishAsync(admin, draft));
        return new(draft.VersionId, "en");
    }

    internal static async Task<Guid> SeedLegacyClientAsync(IServiceProvider services, string name, string phone)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        var password = await scope.ServiceProvider.GetRequiredService<IPasswordService>().HashAsync(ClientPassword, Ct);
        var email = name + "@example.test";
        var account = UserAccount.CreateClient(name, name.ToUpperInvariant(), email, email.ToUpperInvariant(),
            phone, password, DateTime.UtcNow).Value;
        var profile = ClientProfile.Create(account, "Legacy agreement client").Value;
        db.UserAccounts.Add(account);
        db.ClientProfiles.Add(profile);
        await db.SaveChangesAsync(Ct);
        return profile.Id;
    }

    internal static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.True(response.Headers.CacheControl?.Private);
            return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
        }
    }

    internal static async Task AssertAgreementProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == status, $"{response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            Assert.Contains(json.RootElement.GetProperty("errors").EnumerateArray(),
                error => error.GetProperty("code").GetString() == "LegalAgreement." + code);
        }
    }
}
