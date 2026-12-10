using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BuildingBlock.Application.Abstraction.Encryption;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Infrastructure.Persistence;
using LawyerPlatform.Infrastructure.Seeding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LawyerPlatform.IntegrationTests.LegalAgreementAcceptanceApiTests;
using static LawyerPlatform.IntegrationTests.LegalDocumentsApiTests;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;

namespace LawyerPlatform.IntegrationTests;

[Collection(LegalAgreementSqlServerGroup.Name)]
[Trait("Category", "SqlServerIntegration")]
public sealed class LegalAgreementProtectedWritesSqlServerTests(LawyerPlatformSqlServerFixture fixture)
{
    private const string ClientLogin = "agreement-write-client";
    private const string LawyerLogin = "agreement-write-lawyer";
    private const string GuestPhone = "01126482003";
    private const string GuestReference = "AV-DX7K4N";
    private const string IdentityDocument = "IdentityVerification";
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<<>>\nendobj\n%%EOF\n");
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    private static readonly int[] CivilLaw = [1];

    [Fact]
    public async Task EachWriteFailsClosedWithoutPublicationOrEvidenceAndWithTheSameJwtAfterReplacement()
    {
        var connection = new SqlConnectionStringBuilder(fixture.ConnectionString)
        {
            InitialCatalog = $"AgreementWriteCoverage_{Guid.NewGuid():N}"
        }.ConnectionString;
        await using var db = new LawyerPlatformDbContext(new DbContextOptionsBuilder<LawyerPlatformDbContext>()
            .UseSqlServer(connection).Options);
        try
        {
            await db.Database.MigrateAsync(Ct);
            await using var factory = new CustomWebApplicationFactory(Path.Combine(Path.GetTempPath(),
                "AgreementWriteCoverage", Guid.NewGuid().ToString("N")), connection);
            await factory.SeedDatabaseAsync(Ct);
            var (clientId, lawyerId, targetLawyerId, consultationId) = await SeedProfilesAndRequestAsync(factory);
            using var admin = CreateClient(factory);
            using var client = CreateClient(factory);
            using var lawyer = CreateClient(factory);
            using var guest = CreateClient(factory);
            UseToken(admin, await LoginAndChangeAdminPasswordAsync(admin, Ct));
            var clientToken = await LoginAndReadTokenAsync(client, ClientLogin, ClientPassword, Ct);
            var lawyerToken = await LoginAndReadTokenAsync(lawyer, LawyerLogin, LawyerPassword, Ct);
            UseToken(client, clientToken);
            UseToken(lawyer, lawyerToken);

            var writes = ProtectedWrites(targetLawyerId, consultationId);
            var initial = await ReadWriteStateAsync(db, clientId, lawyerId, consultationId);
            foreach (var write in writes)
            {
                await AssertBlockedAsync(write, initial, HttpStatusCode.ServiceUnavailable, "RequiredDocumentUnavailable");
            }

            var terms = await PublishDocumentAsync(admin, "TermsAndConditions");
            var privacy = await PublishDocumentAsync(admin, "PrivacyPolicy");
            var lawyerAgreement = await PublishDocumentAsync(admin, "LawyerAgreement");
            foreach (var write in writes)
            {
                await AssertBlockedAsync(write, initial, HttpStatusCode.Forbidden, "AcceptanceRequired");
            }

            await AssertAllowedReadsAsync(guest, client, lawyer, admin, targetLawyerId, clientId, consultationId);
            var pending = await ReadAsync<LegalAgreementStatus>(await lawyer.GetAsync(StatusPath, Ct));
            Assert.Equal("AcceptanceRequired", pending.Status);
            var history = await ReadAsync<JsonElement>(await lawyer.GetAsync(StatusPath + "/history", Ct));
            Assert.Empty(history.GetProperty("items").EnumerateArray());
            Assert.True((await ReadAsync<LegalAgreementStatus>(await AcceptAsync(client, [terms, privacy]))).IsAcceptanceComplete);
            Assert.True((await ReadAsync<LegalAgreementStatus>(await AcceptAsync(lawyer, [terms, privacy, lawyerAgreement]))).IsAcceptanceComplete);

            var replacement = await PublishDocumentAsync(admin, "PrivacyPolicy");
            Assert.Equal(clientToken, client.DefaultRequestHeaders.Authorization?.Parameter);
            Assert.Equal(lawyerToken, lawyer.DefaultRequestHeaders.Authorization?.Parameter);
            foreach (var write in writes)
            {
                await AssertBlockedAsync(write, initial, HttpStatusCode.Forbidden, "AcceptanceRequired");
            }

            await AssertAllowedReadsAsync(guest, client, lawyer, admin, targetLawyerId, clientId, consultationId);
            using var passwordChange = await client.PostAsJsonAsync("/api/v1/auth/change-password",
                new { currentPassword = ClientPassword, newPassword = "UpdatedGuardPassword77!" }, Ct);
            Assert.True(passwordChange.StatusCode == HttpStatusCode.OK, await passwordChange.Content.ReadAsStringAsync(Ct));
            const string recoveredPassword = "RecoveredGuardPassword77!";
            await RecoverPasswordAsync(guest, factory.Services, ClientLogin + "@example.test", recoveredPassword);
            UseToken(client, await LoginAndReadTokenAsync(client, ClientLogin, recoveredPassword, Ct));
            Assert.Equal("AcceptanceRequired", (await ReadAsync<LegalAgreementStatus>(await client.GetAsync(StatusPath, Ct))).Status);
            Assert.True((await ReadAsync<LegalAgreementStatus>(await AcceptAsync(client, [replacement]))).IsAcceptanceComplete);
            Assert.True((await ReadAsync<LegalAgreementStatus>(await AcceptAsync(lawyer, [replacement]))).IsAcceptanceComplete);

            foreach (var write in writes)
            {
                var state = await ReadWriteStateAsync(db, clientId, lawyerId, consultationId);
                using (var wrongRole = write.CreateRequest(state))
                using (var forbidden = await (write.Lawyer ? client : lawyer).SendAsync(wrongRole, Ct))
                {
                    Assert.True(forbidden.StatusCode == HttpStatusCode.Forbidden,
                        $"Role check failed for {write.Name} with HTTP {(int)forbidden.StatusCode}.");
                }
                using var request = write.CreateRequest(state);
                using var result = await (write.Lawyer ? lawyer : client).SendAsync(request, Ct);
                Assert.True(result.StatusCode == write.Success,
                    $"After acceptance, {write.Name} returned {(int)result.StatusCode}: {await result.Content.ReadAsStringAsync(Ct)}");
            }

            // The post-acceptance request still goes through the existing rowversion and ownership checks.
            using var staleProfile = await client.PutAsJsonAsync("/api/v1/client/profile",
                new { fullName = "Stale edit", rowVersion = initial.ClientVersion }, Ct);
            Assert.Equal(HttpStatusCode.Conflict, staleProfile.StatusCode);
            using var foreignConsultation = await lawyer.PutAsJsonAsync($"/api/v1/lawyer/consultation-requests/{Guid.NewGuid():D}/status",
                new { status = ConsultationRequestStatus.UnderReview, rowVersion = initial.ConsultationVersion }, Ct);
            Assert.Equal(HttpStatusCode.NotFound, foreignConsultation.StatusCode);

            async Task AssertBlockedAsync(ProtectedWrite write, WriteState state, HttpStatusCode status, string code)
            {
                var before = await CaptureEffectsAsync(db, factory.MediaRootPath);
                using var request = write.CreateRequest(state);
                var actor = write.Lawyer ? lawyer : client;
                using var result = await actor.SendAsync(request, Ct);
                var body = await result.Content.ReadAsStringAsync(Ct);
                Assert.True(result.StatusCode == status, $"{write.Name} returned {(int)result.StatusCode}: {body}");
                using var problem = JsonDocument.Parse(body);
                Assert.Contains(problem.RootElement.GetProperty("errors").EnumerateArray(),
                    error => error.GetProperty("code").GetString() == "LegalAgreement." + code);
                var after = await CaptureEffectsAsync(db, factory.MediaRootPath);
                Assert.True(before.Database == after.Database, $"{write.Name} changed persisted records after a refusal.");
                Assert.Equal(before.Media, after.Media);
            }
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(Ct);
        }
    }

    private static IReadOnlyList<ProtectedWrite> ProtectedWrites(Guid targetLawyer, Guid consultation) =>
    [
        new("Client profile", false, HttpStatusCode.OK, s => Json(HttpMethod.Put, "/api/v1/client/profile",
            new { fullName = "Edited guard client", rowVersion = s.ClientVersion })),
        new("Client consultation creation", false, HttpStatusCode.Created, _ => Json(HttpMethod.Post,
            "/api/v1/client/consultation-requests", new { lawyerId = targetLawyer, consultationType = "Onsite", description = "Guard write" })),
        new("Lawyer profile", true, HttpStatusCode.OK, s => Json(HttpMethod.Put, "/api/v1/lawyer/profile",
            new { fullName = "Edited guard lawyer", professionalTitle = "Attorney", biography = "Updated biography", yearsOfExperience = 9,
                professionalRegistrationNumber = "GUARD-WRITES-001", rowVersion = s.LawyerVersion })),
        new("Lawyer image", true, HttpStatusCode.OK, s => FileUpload(HttpMethod.Put, "/api/v1/lawyer/profile/image",
            "image", "profile.png", "image/png", Png, "rowVersion", s.LawyerVersion)),
        new("Lawyer office", true, HttpStatusCode.OK, s => Json(HttpMethod.Put, "/api/v1/lawyer/office",
            new { s.GovernorateId, s.CityId, s.AreaId, detailedAddress = "Updated guard office",
                publicPhoneNumber = "01126482004", rowVersion = s.OfficeVersion })),
        new("Lawyer specializations", true, HttpStatusCode.OK, s => Json(HttpMethod.Put, "/api/v1/lawyer/specializations",
            new { specializationIds = CivilLaw, rowVersion = s.LawyerVersion })),
        new("Lawyer consultation settings", true, HttpStatusCode.OK, s => Json(HttpMethod.Put, "/api/v1/lawyer/consultation-settings",
            new { online = new { price = 950m, availability = new[] { new { dayOfWeek = "Sunday", startTime = "10:00:00", endTime = "16:00:00" } } },
                onsite = new { availability = Array.Empty<object>() }, rowVersion = s.SettingsVersion })),
        new("Lawyer document deletion", true, HttpStatusCode.NoContent, s => WithVersion(HttpMethod.Delete,
            $"/api/v1/lawyer/documents/{s.IdentityId:D}", s.IdentityVersion!)),
        new("Lawyer document upload", true, HttpStatusCode.Created, _ => FileUpload(HttpMethod.Post, "/api/v1/lawyer/documents",
            "file", "identity.pdf", "application/pdf", Pdf, "documentType", IdentityDocument)),
        new("Lawyer approval submission", true, HttpStatusCode.OK, s => WithVersion(HttpMethod.Post,
            "/api/v1/lawyer/submit-for-approval", s.LawyerVersion)),
        new("Lawyer consultation status", true, HttpStatusCode.OK, s => Json(HttpMethod.Put,
            $"/api/v1/lawyer/consultation-requests/{consultation:D}/status",
            new { status = ConsultationRequestStatus.UnderReview, rowVersion = s.ConsultationVersion }))
    ];

    private static HttpRequestMessage Json(HttpMethod method, string path, object body) =>
        new(method, path) { Content = JsonContent.Create(body) };

    private static HttpRequestMessage WithVersion(HttpMethod method, string path, string rowVersion)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("If-Match", rowVersion);
        return request;
    }

    private static HttpRequestMessage FileUpload(HttpMethod method, string path, string field,
        string name, string type, byte[] bytes, string auxiliaryField, string auxiliaryValue)
    {
        var content = new MultipartFormDataContent();
        content.Add(new StringContent(auxiliaryValue), auxiliaryField);
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(type);
        content.Add(file, field, name);
        return new HttpRequestMessage(method, path) { Content = content };
    }

    private static async Task<(Guid Client, Guid Lawyer, Guid Target, Guid Consultation)> SeedProfilesAndRequestAsync(
        CustomWebApplicationFactory factory)
    {
        var clientId = await SeedLegacyClientAsync(factory.Services, ClientLogin, "01126482001");
        var target = await ConsultationRequestCreationEndpointsTests.CreateLawyerAsync(factory, "agreement-write-approved",
            complete: true, approved: true, accountActive: true);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        var password = await scope.ServiceProvider.GetRequiredService<IPasswordService>().HashAsync(LawyerPassword, Ct);
        var now = DateTime.UtcNow;
        var email = LawyerLogin + "@example.test";
        var account = UserAccount.CreateLawyer(LawyerLogin, LawyerLogin.ToUpperInvariant(), email, email.ToUpperInvariant(),
            "01126482002", password, now).Value;
        var profile = LawyerProfile.Create(account, "Draft guard lawyer").Value;
        Assert.True(profile.UpdateProfessionalProfile(profile.FullName, "Attorney", "Initial guard biography", 7, "GUARD-WRITES-001").IsSuccess);
        var area = EgyptLocationSeedCatalog.Areas[0];
        var city = EgyptLocationSeedCatalog.Cities.Single(item => item.Id == area.CityId);
        Assert.True(profile.UpsertPrimaryOffice(city.GovernorateId, city.Id, area.Id, "Initial guard office", "01126482004").IsSuccess);
        Assert.True(profile.ReplaceSpecializations(CivilLaw).IsSuccess);
        Directory.CreateDirectory(Path.Combine(factory.MediaRootPath, "fixtures"));
        foreach (var (type, name) in new[] { (IdentityDocument, "identity.pdf"), ("ProfessionalMembership", "membership.pdf") })
        {
            var key = "fixtures/" + name;
            await File.WriteAllBytesAsync(Path.Combine(factory.MediaRootPath, key), Pdf, Ct);
            Assert.True(profile.AddDocument(type, key, name, "application/pdf", Pdf.Length, now).IsSuccess);
        }

        var consultation = ConsultationRequest.CreateForGuest(GuestReference, "Guard Guest", GuestPhone,
            "agreement-guest@example.test", profile.Id, ConsultationType.Onsite, null, "Initial request", null, now).Value;
        db.LawyerProfiles.Add(profile);
        db.ConsultationRequests.Add(consultation);
        await db.SaveChangesAsync(Ct);
        return (clientId, profile.Id, target, consultation.Id);
    }

    private static async Task<WriteState> ReadWriteStateAsync(
        LawyerPlatformDbContext db, Guid clientId, Guid lawyerId, Guid requestId)
    {
        var clientVersion = await db.ClientProfiles.Where(item => item.Id == clientId).Select(item => item.RowVersion).SingleAsync(Ct);
        var lawyerVersion = await db.LawyerProfiles.Where(item => item.Id == lawyerId).Select(item => item.RowVersion).SingleAsync(Ct);
        var office = await db.LawyerOffices.Where(item => item.LawyerProfileId == lawyerId && item.IsPrimary).AsNoTracking().SingleAsync(Ct);
        var settings = await db.LawyerConsultationSettings.Where(item => item.LawyerProfileId == lawyerId)
            .Select(item => item.RowVersion).SingleOrDefaultAsync(Ct);
        var identity = await db.LawyerDocuments.Where(item => item.LawyerProfileId == lawyerId && item.DocumentType == IdentityDocument)
            .AsNoTracking().SingleOrDefaultAsync(Ct);
        var consultationVersion = await db.ConsultationRequests.Where(item => item.Id == requestId)
            .Select(item => item.RowVersion).SingleAsync(Ct);
        return new(Convert.ToBase64String(clientVersion), Convert.ToBase64String(lawyerVersion),
            office.GovernorateId, office.CityId, office.AreaId, Convert.ToBase64String(office.RowVersion),
            settings is null ? null : Convert.ToBase64String(settings), identity?.Id,
            identity is null ? null : Convert.ToBase64String(identity.RowVersion),
            Convert.ToBase64String(consultationVersion));
    }

    private static async Task<(string Database, string[] Media)> CaptureEffectsAsync(LawyerPlatformDbContext db, string mediaRoot)
    {
        // Compare persisted rows directly. SQL Server's database-wide rowversion counter need not stay constant.
        var stored = await db.Database.SqlQueryRaw<string>("""
            SELECT (
                SELECT
                    JSON_QUERY((SELECT Id, RowVersion FROM ClientProfiles ORDER BY Id FOR JSON PATH)) AS Clients,
                    JSON_QUERY((SELECT Id, RowVersion FROM LawyerProfiles ORDER BY Id FOR JSON PATH)) AS Lawyers,
                    JSON_QUERY((SELECT Id, RowVersion FROM LawyerOffices ORDER BY Id FOR JSON PATH)) AS Offices,
                    JSON_QUERY((SELECT LawyerProfileId, LegalSpecializationId FROM LawyerSpecializations
                        ORDER BY LawyerProfileId, LegalSpecializationId FOR JSON PATH)) AS Specializations,
                    JSON_QUERY((SELECT Id, RowVersion FROM LawyerConsultationSettings ORDER BY Id FOR JSON PATH)) AS Settings,
                    JSON_QUERY((SELECT Id, DayOfWeek, ConsultationType, StartTime, EndTime FROM LawyerAvailabilities
                        ORDER BY Id FOR JSON PATH)) AS Availability,
                    JSON_QUERY((SELECT Id, RowVersion FROM LawyerDocuments ORDER BY Id FOR JSON PATH)) AS Documents,
                    JSON_QUERY((SELECT Id FROM LawyerApprovalStatusHistory ORDER BY Id FOR JSON PATH)) AS ApprovalHistory,
                    JSON_QUERY((SELECT Id, RowVersion FROM ConsultationRequests ORDER BY Id FOR JSON PATH)) AS Consultations,
                    JSON_QUERY((SELECT Id FROM ConsultationRequestStatusHistory ORDER BY Id FOR JSON PATH)) AS ConsultationHistory,
                    JSON_QUERY((SELECT Id FROM EmailOutboxMessages ORDER BY Id FOR JSON PATH)) AS Outbox,
                    JSON_QUERY((SELECT Id FROM LegalAgreementAcceptances ORDER BY Id FOR JSON PATH)) AS Evidence
                FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
            ) AS [Value]
            """).SingleAsync(Ct);
        var files = new List<string>();
        foreach (var path in Directory.EnumerateFiles(mediaRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            await using var stream = File.OpenRead(path);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, Ct));
            files.Add(Path.GetRelativePath(mediaRoot, path) + "=" + hash);
        }
        return (stored, files.ToArray());
    }

    private static async Task RecoverPasswordAsync(HttpClient guest, IServiceProvider services, string email, string newPassword)
    {
        using var recovery = await guest.PostAsJsonAsync("/api/v1/auth/forgot-password/request-otp", new { email }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, recovery.StatusCode);
        var challenge = await recovery.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var requestId = challenge.GetProperty("requestId").GetGuid();
        var message = Assert.Single(services.GetRequiredService<TestPasswordResetEmailSender>().Messages,
            item => item.To.Contains(email, StringComparer.OrdinalIgnoreCase));
        var otp = Regex.Match(message.HtmlBody!, "(?<![0-9])[0-9]{6}(?![0-9])");
        Assert.True(otp.Success);
        using var verified = await guest.PostAsJsonAsync("/api/v1/auth/forgot-password/verify-otp", new { requestId, otp = otp.Value }, Ct);
        Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
        var verification = await verified.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var resetToken = verification.GetProperty("resetToken").GetString();
        using var reset = await guest.PostAsJsonAsync("/api/v1/auth/forgot-password/reset",
            new { requestId, resetToken, newPassword, confirmPassword = newPassword }, Ct);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
    }

    private static async Task AssertAllowedReadsAsync(HttpClient guest, HttpClient client, HttpClient lawyer, HttpClient admin,
        Guid targetLawyer, Guid clientId, Guid consultationId)
    {
        (HttpClient Client, string Path)[] reads =
        [
            (guest, "/api/v1/public/lawyers"),
            (guest, $"/api/v1/public/lawyers/{targetLawyer:D}"),
            (guest, "/api/v1/public/legal-documents/PrivacyPolicy"),
            (client, "/api/v1/client/profile"),
            (client, "/api/v1/client/consultation-requests"),
            (lawyer, "/api/v1/lawyer/profile"),
            (lawyer, "/api/v1/lawyer/documents"),
            (lawyer, $"/api/v1/lawyer/consultation-requests/{consultationId:D}"),
            (admin, $"/api/v1/admin/clients/{clientId:D}")
        ];
        foreach (var (reader, path) in reads)
        {
            using var response = await reader.GetAsync(path, Ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {await response.Content.ReadAsStringAsync(Ct)}");
        }
        using var tracking = await guest.PostAsJsonAsync("/api/v1/public/consultation-requests/track",
            new { referenceNumber = GuestReference, phoneNumber = GuestPhone }, Ct);
        Assert.Equal(HttpStatusCode.OK, tracking.StatusCode);
    }

    private sealed record ProtectedWrite(string Name, bool Lawyer, HttpStatusCode Success, Func<WriteState, HttpRequestMessage> CreateRequest);

    private sealed record WriteState(string ClientVersion, string LawyerVersion, int GovernorateId, int CityId, int? AreaId,
        string OfficeVersion, string? SettingsVersion, Guid? IdentityId, string? IdentityVersion, string ConsultationVersion);
}
