using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using BuildingBlock.Application.Abstraction.Media;
using BuildingBlock.Application.Time;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Infrastructure.Email;
using LawyerPlatform.Infrastructure.Media;
using LawyerPlatform.Infrastructure.Persistence;
using LawyerPlatform.Infrastructure.Seeding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using LawyerPlatform.Infrastructure.Options;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;

namespace LawyerPlatform.IntegrationTests;

[Trait("Category", "SqlServerIntegration")]
public sealed class HardDeleteSqlServerTests(LawyerPlatformSqlServerFixture fixture) : IClassFixture<LawyerPlatformSqlServerFixture>
{
    private const string Root = "/api/v1/admin/";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal static readonly Guid Actor = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task ClientDeletionPreservesEvidenceRejectsStaleCredentialsAndSerializesCompetingRequests()
    {
        await using var host = CreateHost();
        await using var db = fixture.CreateContext();
        using var admin = await SuperAdminAsync(host, db);
        using var client = CreateClient(host);
        const string email = "deletion@example.test";
        Task<RegisteredClient> Register() => RegisterClientAsync(client, "delete.client", email, "01130920001", "Delete client", Ct);
        var first = await Register();
        var jwt = await LoginAndReadTokenAsync(client, email, ClientPassword, Ct);
        var path = Root + "clients/" + first.ClientProfileId;
        var active = await Inspect(admin, path);
        Assert.False(active.CanHardDelete);
        Assert.Equal(HttpStatusCode.Conflict, await Delete(admin, path, active));
        var evidence = await db.LegalAgreementAcceptances.AsNoTracking().Where(a => a.UserAccountId == first.UserAccountId)
            .OrderBy(a => a.Id).ToArrayAsync(Ct);
        Assert.Equal(2, evidence.Length);

        var otpResponse = await client.PostAsJsonAsync("/api/v1/auth/forgot-password/request-otp", new { email }, Ct);
        var requestId = (await otpResponse.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("requestId").GetGuid();
        var body = host.Services.GetRequiredService<TestPasswordResetEmailSender>().Messages.Single(m => m.To.Contains(email)).HtmlBody!;
        var otp = Regex.Match(body, @"(?<!\d)[0-9]{6}(?!\d)").Value;
        var verified = await client.PostAsJsonAsync("/api/v1/auth/forgot-password/verify-otp", new { requestId, otp }, Ct);
        var resetToken = (await verified.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("resetToken").GetString();

        var account = await db.UserAccounts.SingleAsync(a => a.Id == first.UserAccountId, Ct);
        Assert.True(account.Suspend(DateTime.UtcNow).IsSuccess);
        await db.SaveChangesAsync(Ct);
        var suspended = await Inspect(admin, path);
        Assert.False(suspended.CanHardDelete);
        Assert.Equal(HttpStatusCode.Conflict, await Delete(admin, path, suspended));
        Assert.True(account.Reactivate(DateTime.UtcNow).IsSuccess);
        Assert.True(account.Deactivate(DateTime.UtcNow).IsSuccess);
        await db.SaveChangesAsync(Ct);
        var eligible = await Inspect(admin, path);
        Assert.True(eligible.CanHardDelete);
        Assert.Equal(HttpStatusCode.Conflict, await Delete(admin, path, active));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, await Delete(admin, path, eligible, email));
        var outcomes = await Task.WhenAll(Delete(admin, path, eligible), Delete(admin, path, eligible));
        Assert.Single(outcomes, status => status == HttpStatusCode.NoContent);
        Assert.Single(outcomes, status => status is HttpStatusCode.NotFound or HttpStatusCode.Conflict);
        Assert.False(await db.UserAccounts.AnyAsync(a => a.Id == account.Id, Ct));
        Assert.False(await db.ClientProfiles.IgnoreQueryFilters().AnyAsync(p => p.Id == first.ClientProfileId, Ct));
        Assert.False(await db.PasswordResetChallenges.AnyAsync(c => c.Id == requestId, Ct));
        Assert.True(await db.LegalAgreementSubjects.AnyAsync(s => s.Id == account.Id, Ct));
        Assert.Equal(JsonSerializer.Serialize(evidence), JsonSerializer.Serialize(await db.LegalAgreementAcceptances.AsNoTracking()
            .Where(a => a.UserAccountId == account.Id).OrderBy(a => a.Id).ToArrayAsync(Ct)));
        Assert.True(await db.EmailOutboxMessages.AnyAsync(m => m.AggregateId == first.ClientProfileId &&
            m.Status == EmailOutboxStatus.Cancelled, Ct));
        var log = await db.AdministrativeAuditLogs.SingleAsync(a => a.Action == "Clients.HardDeleted" &&
            a.EntityId == first.ClientProfileId.ToString(), Ct);
        Assert.Contains("Administrative duplicate", log.NewValues, StringComparison.Ordinal);
        Assert.DoesNotContain(email, log.NewValues, StringComparison.Ordinal);
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM AdministrativeAuditLogs WHERE Id = {log.Id}", Ct));
        var second = await Register();
        Assert.NotEqual(first.UserAccountId, second.UserAccountId);
        Assert.NotEqual(first.ClientProfileId, second.ClientProfileId);
        Assert.Equal(2, await db.LegalAgreementAcceptances.CountAsync(a => a.UserAccountId == second.UserAccountId, Ct));
        UseToken(client, jwt);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/client/profile", Ct)).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        const string newPassword = "DifferentPassword12!";
        var reset = await client.PostAsJsonAsync("/api/v1/auth/forgot-password/reset",
            new { requestId, resetToken, newPassword, confirmPassword = newPassword }, Ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reset.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, ClientPassword, Ct)).StatusCode);
    }

    [Fact]
    public async Task AuditFailureRollsBackLawyerFilesAndJobsThenCommittedDeletionRevokesAccessBeforeCleanup()
    {
        await using var host = CreateHost();
        await using var db = fixture.CreateContext();
        using var admin = await SuperAdminAsync(host, db);
        using var client = CreateClient(host);
        var registered = await RegisterLawyerAsync(client, "delete.lawyer", "deletelawyer@example.test",
            "01130920002", "Delete lawyer", Ct);
        var id = registered.LawyerProfileId;
        var profile = await db.LawyerProfiles.Include(p => p.UserAccount).SingleAsync(p => p.Id == id, Ct);
        var key = $"lawyers/{id:N}/profile/{Guid.NewGuid():N}.png";
        var file = Path.Combine(host.MediaRootPath, key);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, [1, 2, 3], Ct);
        Assert.True(profile.ReplaceProfileImage(key).IsSuccess);
        Assert.True(profile.UpdateProfessionalProfile("Delete lawyer", null, null, 1, "REG-DELETE").IsSuccess);
        var document = profile.AddDocument("IdentityVerification", $"lawyers/{id:N}/documents/{Guid.NewGuid():N}.pdf",
            "test.pdf", "application/pdf", 10, DateTime.UtcNow).Value;
        var now = DateTime.UtcNow;
        Assert.True(profile.SubmitForApproval(profile.UserAccountId, true, true, now).IsSuccess);
        var review = profile.ReviewDocument(document.Id, LawyerDocumentVerificationStatus.Verified, Actor, now, true).Value;
        Assert.True(profile.Approve(Actor, true, ["IdentityVerification"], new HashSet<Guid> { document.Id }, now).IsSuccess);
        var prior = new AdministrativeAuditLog(Actor, AccountRole.SuperAdmin, "Lawyer.Approved", "Lawyer",
            id.ToString(), null, null, "prior", now);
        document.IsDeleted = true;
        db.AddRange(document, review, prior);
        db.AddRange(profile.StatusHistory);
        Assert.True(profile.UserAccount.Deactivate(now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        var path = Root + "lawyers/" + id;
        var eligible = await Inspect(admin, path);
        Assert.True(eligible.CanHardDelete);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/uploads/" + key, Ct)).StatusCode);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER [RejectTestAudit] ON [AdministrativeAuditLogs] AFTER INSERT AS
            BEGIN
                IF EXISTS (SELECT 1 FROM inserted WHERE Action = 'Lawyers.HardDeleted')
                    THROW 51012, 'Injected audit failure', 1;
            END
            """, Ct);
        try
        {
            Assert.Equal(HttpStatusCode.InternalServerError, await Delete(admin, path, eligible));
            Assert.True(await db.LawyerProfiles.AnyAsync(p => p.Id == id, Ct));
            Assert.True(await db.LawyerDocuments.IgnoreQueryFilters().AnyAsync(d => d.Id == document.Id, Ct));
            Assert.True(await db.LawyerStatistics.AnyAsync(s => s.LawyerProfileId == id, Ct));
            Assert.False(await db.FileCleanupJobs.AnyAsync(j => j.EntityId == id, Ct));
            Assert.True(File.Exists(file));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER [RejectTestAudit]", Ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, await Delete(admin, path, eligible));
        Assert.True(File.Exists(file));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/uploads/" + key, Ct)).StatusCode);
        Assert.False(await db.LawyerStatistics.AnyAsync(s => s.LawyerProfileId == id, Ct));
        Assert.False(await db.LawyerProfiles.IgnoreQueryFilters().AnyAsync(p => p.Id == id, Ct));
        Assert.False(await db.LawyerDocuments.IgnoreQueryFilters().AnyAsync(d => d.Id == document.Id, Ct));
        Assert.True(await db.AdministrativeAuditLogs.AnyAsync(l => l.Id == prior.Id, Ct));
        Assert.False(await db.LawyerDocumentVerificationHistories.AnyAsync(h => h.Id == review.Id, Ct));
        Assert.False(await db.LawyerApprovalStatusHistory.AnyAsync(h => h.LawyerProfileId == id, Ct));
        Assert.Equal(2, await db.FileCleanupJobs.CountAsync(j => j.EntityId == id, Ct));
        await using var scope = host.Services.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<FileCleanupProcessor>();
        await processor.ProcessBatchAsync(Ct);
        Assert.False(File.Exists(file));
        Assert.Equal(2, await db.FileCleanupJobs.CountAsync(j => j.EntityId == id && j.Status == FileCleanupJobStatus.Completed, Ct));

        var fresh = await RegisterLawyerAsync(client, "delete.lawyer", "deletelawyer@example.test",
            "01130920002", "New lawyer", Ct);
        var draft = await db.LawyerProfiles.SingleAsync(p => p.Id == fresh.LawyerProfileId, Ct);
        Assert.NotEqual(id, draft.Id);
        Assert.Equal(LawyerApprovalStatus.Draft, draft.ApprovalStatus);
        Assert.True(draft.UpdateProfessionalProfile("New lawyer", null, null, 1, "REG-DELETE").IsSuccess);
        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task AdministratorAndRoleRequireSuperAdminAndPreserveAuditAndPermissionDefinitions()
    {
        await using var host = CreateHost();
        await using var db = fixture.CreateContext();
        using var admin = await SuperAdminAsync(host, db);
        using var regular = CreateClient(host);
        await new PermissionCatalogSeeder(db).SeedAsync(Ct);
        var permissions = await db.Permissions.ToListAsync(Ct);
        var now = DateTime.UtcNow;
        var role = AdministrativeRole.Create("دور اختبار الحذف", "Deletion test", null, null, permissions, Actor, now).Value;
        var account = UserAccount.CreateAdmin("admin.delete", "ADMIN.DELETE", "admin.delete@example.test",
            "ADMIN.DELETE@EXAMPLE.TEST", "01130920003", "test-hash", now).Value;
        Assert.True(account.ChangePassword("another-hash", now).IsSuccess);
        var profile = AdministratorProfile.Create(account, "Test administrator", [role], Actor, now).Value;
        var log = new AdministrativeAuditLog(account.Id, AccountRole.Admin, "Administrator.LoginSucceeded",
            "UserAccount", account.Id.ToString(), null, null, "test", now);
        db.AddRange(account, profile, role, log);
        await db.SaveChangesAsync(Ct);
        var adminPath = Root + "administrators/" + profile.Id;
        var rolePath = Root + "roles/" + role.Id;
        Authenticate(host, regular, account);
        var active = await Inspect(admin, adminPath);
        Assert.Equal(HttpStatusCode.Forbidden, (await regular.GetAsync(adminPath + "/deletion-eligibility", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await Delete(regular, adminPath, active));
        using var owner = CreateClient(host);
        var client = await RegisterClientAsync(owner, "permission.client", "permission.client@example.test",
            "01130920009", "Client", Ct);
        var clientPath = Root + "clients/" + client.ClientProfileId;
        var version = (await Inspect(admin, clientPath)).AccountRowVersion;
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(clientPath + "/deactivate",
            new { rowVersion = version }, Ct)).StatusCode);
        var eligible = await Inspect(admin, clientPath);
        Assert.True(eligible.CanHardDelete);
        Assert.Equal(HttpStatusCode.Forbidden, await Delete(regular, clientPath, eligible));
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync(clientPath + "/reactivate",
            new { rowVersion = eligible.AccountRowVersion }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(Root + "administrators/" + Actor + "/deletion-eligibility", Ct)).StatusCode);
        Assert.True(account.Suspend(now).IsSuccess);
        Assert.True(role.Deactivate(now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        var assigned = await Inspect(admin, rolePath);
        Assert.Contains(assigned.Blockers, item => item.Code == "AdministrativeRole.HasAssignedAdministrators");
        Assert.Equal(HttpStatusCode.Conflict, await Delete(admin, rolePath, assigned));
        Assert.Equal(HttpStatusCode.NoContent, await Delete(admin, adminPath, await Inspect(admin, adminPath)));
        Assert.False(await db.AdministratorRoles.AnyAsync(r => r.AdministratorProfileId == profile.Id, Ct));
        Assert.True(await db.AdministrativeAuditLogs.AnyAsync(a => a.Id == log.Id && a.ActorUserId == account.Id, Ct));
        Assert.True(await db.AdministrativeRoles.AnyAsync(r => r.Id == role.Id, Ct));
        Assert.Equal(HttpStatusCode.NoContent, await Delete(admin, rolePath, await Inspect(admin, rolePath)));
        Assert.False(await db.AdministrativeRolePermissions.AnyAsync(p => p.AdministrativeRoleId == role.Id, Ct));
        Assert.Equal(permissions.Count, await db.Permissions.CountAsync(Ct));
        db.ChangeTracker.Clear();
        var freshRole = AdministrativeRole.Create("دور اختبار الحذف", "Deletion test", null, null, [permissions[0]], Actor, now).Value;
        var freshAccount = UserAccount.CreateAdmin("admin.delete", "ADMIN.DELETE", "admin.delete@example.test",
            "ADMIN.DELETE@EXAMPLE.TEST", "01130920003", "new-hash", now).Value;
        var freshProfile = AdministratorProfile.Create(freshAccount, "New administrator", [freshRole], Actor, now).Value;
        Assert.True(freshAccount.Suspend(now).IsSuccess);
        db.AddRange(freshAccount, freshProfile, freshRole, new AdministrativeAuditLog(freshAccount.Id, AccountRole.Admin,
            "Unclassified.Decision", "Example", freshProfile.Id.ToString(), null, null, "test", now));
        await db.SaveChangesAsync(Ct);
        Assert.NotEqual(role.Id, freshRole.Id);
        Assert.NotEqual(account.Id, freshAccount.Id);
        Assert.Equal(1, await db.AdministrativeRolePermissions.CountAsync(p => p.AdministrativeRoleId == freshRole.Id, Ct));
        var protectedAdmin = await Inspect(admin, Root + "administrators/" + freshProfile.Id);
        Assert.Contains(protectedAdmin.Blockers, b => b.Code == "Administrator.HasProtectedBusinessHistory");

        // A malformed legacy profile must not turn a SuperAdmin into a deletable administrator.
        var malformed = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO AdministratorProfiles (Id, UserAccountId, FullName, CreatedByUserId, CreatedOnUtc)
            VALUES ({malformed}, {Actor}, 'Legacy profile', {Actor}, {now})
            """, Ct);
        var self = await Inspect(admin, Root + "administrators/" + malformed);
        Assert.Contains(self.Blockers, b => b.Code == "Administrator.CannotDeleteSelf");
        Assert.Contains(self.Blockers, b => b.Code == "Administrator.ProtectedAccount");
        Assert.Equal(HttpStatusCode.Conflict, await Delete(admin, Root + "administrators/" + malformed, self));
    }

    [Fact]
    public async Task RetainedConsultationBlocksAfterCleanPreviewButLegacyDocumentDoesNot()
    {
        await using var host = CreateHost();
        await using var db = fixture.CreateContext();
        using var admin = await SuperAdminAsync(host, db);
        var now = DateTime.UtcNow;
        var account = UserAccount.CreateLawyer("blocked.delete", "BLOCKED.DELETE", "blocked@example.test",
            "BLOCKED@EXAMPLE.TEST", "01130920004", "test-hash", now).Value;
        var profile = LawyerProfile.Create(account, "Protected lawyer").Value;
        account.Deactivate(now);
        db.Add(profile);
        await db.SaveChangesAsync(Ct);
        var path = Root + "lawyers/" + profile.Id;
        var preview = await Inspect(admin, path);
        Assert.True(preview.CanHardDelete);
        // A second connection cannot attach a consultation between the decision and commit.
        await using (var scope = host.Services.CreateAsyncScope())
        await using (var writer = fixture.CreateContext())
        {
            var sp = scope.ServiceProvider;
            await using var transaction = await sp.GetRequiredService<LawyerPlatformDbContext>().Database.BeginTransactionAsync(Ct);
            var actor = await sp.GetRequiredService<IUserAuthenticationStateReader>().ReadAsync(Actor, Ct);
            var locked = await sp.GetRequiredService<IHardDeleteStore>().ReadAsync(HardDeleteTarget.Lawyer,
                profile.Id, actor!, true, Ct);
            Assert.Empty(locked.Value.Blockers);
            await writer.Database.OpenConnectionAsync(Ct);
            await writer.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 500", Ct);
            writer.Add(ConsultationRequest.CreateForGuest("AV-223345", "Guest Client", "01130920005", null, profile.Id,
                ConsultationType.Onsite, null, "Concurrent consultation", null, now).Value);
            var failure = await Record.ExceptionAsync(() => writer.SaveChangesAsync(Ct));
            Assert.Equal(1222, Assert.IsType<SqlException>(failure?.GetBaseException()).Number);
            await transaction.RollbackAsync(Ct);
        }

        var doc = profile.AddDocument("IdentityVerification", "legacy.pdf", "legacy.pdf", "application/pdf", 1, now).Value;
        doc.IsDeleted = true;
        db.Add(doc);
        db.Entry(doc).Property(d => d.VerificationStatus).CurrentValue = LawyerDocumentVerificationStatus.LegacyUnreviewed;
        db.Add(ConsultationRequest.CreateForGuest("AV-223344", "Guest Client", "01130920005", null, profile.Id,
            ConsultationType.Onsite, null, "Retained consultation", null, now).Value);
        await db.SaveChangesAsync(Ct);
        var blocked = await Inspect(admin, path);
        Assert.Contains(blocked.Blockers, b => b.Code == "Lawyer.HasConsultationRequests");
        Assert.Single(blocked.Blockers);
        Assert.Equal(HttpStatusCode.Conflict, await Delete(admin, path, preview));
    }

    [Fact]
    public async Task UpgradeKeepsOriginalAcceptanceRowsAndRefusesLossyDowngrade()
    {
        const string previous = "20261210131843_AddLawyerDocumentVerification";
        var connection = new SqlConnectionStringBuilder(fixture.ConnectionString)
        {
            InitialCatalog = $"AccountDeletionUpgrade_{Guid.NewGuid():N}"
        }.ConnectionString;
        await using var db = new LawyerPlatformDbContext(new DbContextOptionsBuilder<LawyerPlatformDbContext>()
            .UseSqlServer(connection).Options);
        try
        {
            await db.Database.MigrateAsync(previous, Ct);
            AgreementTestData.PublishFixtureVersions(db);
            var id = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [UserAccounts] ([Id], [UserName], [NormalizedUserName], [Email], [NormalizedEmail],
                    [PhoneNumber], [PasswordHash], [Role], [Status], [IsFirstLogin], [PasswordChangedOnUtc], [CreatedOnUtc])
                VALUES ({id}, 'legacy', 'LEGACY', 'legacy@example.test', 'LEGACY@EXAMPLE.TEST', '01130920006',
                    'test', 2, 2, 0, SYSUTCDATETIME(), SYSUTCDATETIME())
                """, Ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [LegalAgreementAcceptances] ([Id], [UserAccountId], [LegalDocumentVersionId],
                    [ActorType], [AcceptanceSource], [Language], [AcceptedOnUtc], [CorrelationId])
                SELECT NEWID(), {id}, [Id], 3, 1, 'ar', SYSUTCDATETIME(), 'legacyfixture'
                FROM [LegalDocumentVersions] WHERE [PublishedOnUtc] IS NOT NULL
                """, Ct);
            Assert.Equal(3, await db.LegalAgreementAcceptances.CountAsync(Ct));
            async Task<string> Snapshot() => JsonSerializer.Serialize(await db.LegalAgreementAcceptances.AsNoTracking()
                .Where(a => a.UserAccountId == id).OrderBy(a => a.Id).ToListAsync(Ct));
            var before = await Snapshot();
            await db.Database.MigrateAsync(Ct);
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.True(await db.LegalAgreementSubjects.AnyAsync(s => s.Id == id, Ct));
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM [UserAccounts] WHERE Id = {id}", Ct);
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE LegalAgreementAcceptances SET Language = 'ar' WHERE UserAccountId = {id}", Ct));
            await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync(previous, Ct));
            Assert.Equal(before, await Snapshot());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(Ct);
        }
    }

    [Fact]
    public async Task CleanupRejectsTraversalRecoversExpiredLeaseAndRetriesTemporaryFailure()
    {
        await using var host = CreateHost();
        using var client = CreateClient(host);
        await using var scope = host.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<LawyerPlatformDbContext>();
        var id = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var key = $"lawyers/{id:N}/documents/{Guid.NewGuid():N}.pdf";
        var file = Path.Combine(host.MediaRootPath, key);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, [1, 2, 3], Ct);
        var job = new FileCleanupJob(key, nameof(LawyerProfile), id, "cleanup-test", now);
        var unsafeJob = new FileCleanupJob($"lawyers/{id:N}/documents/../default.png", nameof(LawyerProfile), id, "cleanup-test", now);
        db.AddRange(job, unsafeJob);
        await db.SaveChangesAsync(Ct);
        var stale = Guid.NewGuid();
        await db.FileCleanupJobs.Where(j => j.Id == job.Id).ExecuteUpdateAsync(u => u
            .SetProperty(j => j.Status, FileCleanupJobStatus.Processing)
            .SetProperty(j => j.ProcessingToken, stale)
            .SetProperty(j => j.LeaseExpiresOnUtc, now.AddMinutes(-1)), Ct);

        var failing = new FileCleanupProcessor(db, sp.GetRequiredService<IDateTimeProvider>(), new FailingStorage(),
            sp.GetRequiredService<IMediaStoragePathResolver>(), sp.GetRequiredService<IOptions<FileCleanupOptions>>(),
            NullLogger<FileCleanupProcessor>.Instance);
        await failing.ProcessBatchAsync(Ct);
        await db.Entry(job).ReloadAsync(Ct);
        await db.Entry(unsafeJob).ReloadAsync(Ct);
        Assert.True(File.Exists(file));
        Assert.Equal(FileCleanupJobStatus.Failed, unsafeJob.Status);
        Assert.Equal("UnsafeKey", unsafeJob.LastErrorCode);
        Assert.Equal(FileCleanupJobStatus.Pending, job.Status);
        Assert.True(job.NextAttemptOnUtc > now);
        Assert.Null(job.ProcessingToken);
        Assert.Equal("StorageUnavailable", job.LastErrorCode);
        await db.FileCleanupJobs.Where(j => j.Id == job.Id).ExecuteUpdateAsync(u => u.SetProperty(j => j.NextAttemptOnUtc, now), Ct);
        await sp.GetRequiredService<FileCleanupProcessor>().ProcessBatchAsync(Ct);
        await db.Entry(job).ReloadAsync(Ct);
        Assert.Equal(FileCleanupJobStatus.Completed, job.Status);
        Assert.Equal(2, job.AttemptCount);
        Assert.False(File.Exists(file));
    }

    private sealed class FailingStorage : IMediaStorage
    {
        public Task<StoredMedia> SaveAsync(ValidatedMediaUpload upload, MediaStorageRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task DeleteAsync(string key, CancellationToken ct = default) => throw new IOException("Test outage");
    }

    private CustomWebApplicationFactory CreateHost() =>
        new(Path.Combine(Path.GetTempPath(), "HardDeleteTests", Guid.NewGuid().ToString("N")), fixture.ConnectionString);

    internal static async Task<HttpClient> SuperAdminAsync(CustomWebApplicationFactory host, LawyerPlatformDbContext db)
    {
        var client = CreateClient(host);
        var actor = await db.UserAccounts.SingleOrDefaultAsync(a => a.Id == Actor, Ct);
        if (actor is null)
        {
            AgreementTestData.PublishFixtureVersions(db);
            actor = UserAccount.CreateSuperAdmin(Actor, "admin.delete.test", "ADMIN.DELETE.TEST", "actor@example.test",
                "ACTOR@EXAMPLE.TEST", "01130920000", "test-hash", DateTime.UtcNow).Value;
            Assert.True(actor.ChangePassword("changed-hash", DateTime.UtcNow).IsSuccess);
            db.Add(actor);
            await db.SaveChangesAsync(Ct);
        }
        Authenticate(host, client, actor);
        return client;
    }

    internal static void Authenticate(CustomWebApplicationFactory host, HttpClient client, UserAccount account) =>
        UseToken(client, host.Services.GetRequiredService<IJwtProvider>().GenerateToken(account,
            new PasswordLifecycleState(null, false, false, PasswordChangeReason.None)).AccessToken);

    internal static async Task<HardDeleteEligibility> Inspect(HttpClient client, string path)
    {
        var response = await client.GetAsync(path + "/deletion-eligibility", Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<HardDeleteEligibility>(Ct))!;
    }

    internal static async Task<HttpStatusCode> Delete(HttpClient client, string path, HardDeleteEligibility eligibility,
        string reason = "Administrative duplicate")
    {
        using var message = new HttpRequestMessage(HttpMethod.Delete, path + "/permanent")
        {
            Content = JsonContent.Create(new HardDeleteRequest(reason, eligibility.RowVersion, true, eligibility.AccountRowVersion))
        };
        using var response = await client.SendAsync(message, Ct);
        return response.StatusCode;
    }
}
