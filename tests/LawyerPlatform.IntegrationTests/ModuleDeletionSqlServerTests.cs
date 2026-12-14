using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlock.Application.Time;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Notifications.Email;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.ContactInquiries;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Domain.ReferenceData;
using LawyerPlatform.Infrastructure.Email;
using LawyerPlatform.Infrastructure.Media;
using LawyerPlatform.Infrastructure.Options;
using LawyerPlatform.Infrastructure.Persistence;
using LawyerPlatform.Infrastructure.Retention;
using LawyerPlatform.Infrastructure.Seeding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static LawyerPlatform.IntegrationTests.HardDeleteSqlServerTests;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;

namespace LawyerPlatform.IntegrationTests;

[Trait("Category", "SqlServerIntegration")]
public sealed class ModuleDeletionSqlServerTests(LawyerPlatformSqlServerFixture fixture) : IClassFixture<LawyerPlatformSqlServerFixture>
{
    private const string Root = "/api/v1/admin/";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private CustomWebApplicationFactory CreateHost() =>
        new(Path.Combine(Path.GetTempPath(), "ModuleDeletion", Guid.NewGuid().ToString("N")), fixture.ConnectionString);

    [Fact]
    public async Task DelegatedDeletionRechecksGrantsAndProtectsDependenciesIncludingInactiveChildren()
    {
        await using var host = CreateHost();
        await using var db = fixture.CreateContext();
        using var admin = await SuperAdminAsync(host, db);
        using var delegated = CreateClient(host);
        await new PermissionCatalogSeeder(db).SeedAsync(Ct);
        var permissions = await db.Permissions.ToListAsync(Ct);
        var now = DateTime.UtcNow;
        var role = AdministrativeRole.Create("دور الحذف", "Removal", null, null, permissions, Actor, now).Value;
        var account = UserAccount.CreateAdmin("admin.test", "ADMIN.TEST", "admin.test@example.test",
            "ADMIN.TEST@EXAMPLE.TEST", "01130920903", "test-hash", now).Value;
        Assert.True(account.ChangePassword("changed-hash", now).IsSuccess);
        var profile = AdministratorProfile.Create(account, "Test administrator", [role], Actor, now).Value;
        var parent = Governorate.Create(87001, "محافظة", "Province", 1).Value;
        var city = City.Create(87002, parent.Id, "مدينة", "City", 1).Value;
        var area = Area.Create(87003, city.Id, "منطقة", "Area", 1).Value;
        var free = LegalSpecialization.Create(87004, "تخصص", "Unused", 1).Value;
        var used = LegalSpecialization.Create(87005, "تخصص مرتبط", "In use", 2).Value;
        var lawyer = Lawyer("01130920904");
        Assert.True(lawyer.ReplaceSpecializations([used.Id]).IsSuccess);
        lawyer.IsDeleted = true;
        db.AddRange(profile, account, role, parent, city, area, free, used, lawyer,
            ConsultationRequest.CreateForGuest("AV-223344", "Guest Client", "01130920905", null, lawyer.Id,
                ConsultationType.Onsite, used.Id, "Retained consultation", null, now).Value);
        await db.SaveChangesAsync(Ct);
        Authenticate(host, delegated, account);
        var documents = Root + $"lawyers/{lawyer.Id}/documents/";
        Assert.Equal(HttpStatusCode.Forbidden, (await delegated.GetAsync(documents + "deleted", Ct)).StatusCode);
        var areaPath = Root + "areas/" + area.Id;
        var active = await Inspect(delegated, areaPath);
        Assert.False(active.CanHardDelete);
        Assert.Equal(HttpStatusCode.Forbidden, await Delete(delegated, documents + Guid.NewGuid(), active));
        Assert.Equal(HttpStatusCode.Conflict, await Delete(delegated, areaPath, active));

        parent.Deactivate();
        city.Deactivate();
        used.Deactivate();
        free.Deactivate();
        await db.SaveChangesAsync(Ct);
        var cityPath = Root + "cities/" + city.Id;
        var parentPath = Root + "governorates/" + parent.Id;
        Assert.False((await Inspect(delegated, cityPath)).CanHardDelete);
        var blocked = await Inspect(admin, Root + "legal-specializations/" + used.Id);
        Assert.Equal(2, blocked.Blockers.Count);
        area.Deactivate();
        await db.SaveChangesAsync(Ct);
        Assert.False((await Inspect(delegated, cityPath)).CanHardDelete);
        Assert.False((await Inspect(delegated, parentPath)).CanHardDelete);
        var preview = await Inspect(delegated, areaPath);
        Assert.True(preview.CanHardDelete);
        Assert.True(role.ReplacePermissions([permissions.Single(p => p.Code == Permissions.Areas.View)], now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(HttpStatusCode.Forbidden, await Delete(delegated, areaPath, preview));
        Assert.True(role.ReplacePermissions(permissions, now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(HttpStatusCode.NoContent, await Delete(delegated, areaPath, preview));
        Assert.Equal(HttpStatusCode.NoContent, await Delete(delegated, cityPath, await Inspect(delegated, cityPath)));

        await AssertWriterBlockedAsync(host, new ReferenceTarget(ReferenceKind.Governorate, parent.Id), writer =>
        {
            writer.Add(City.Create(87006, parent.Id, "جديدة", "New city", 2).Value);
            return writer.SaveChangesAsync(Ct);
        });
        var freePath = Root + "legal-specializations/" + free.Id;
        Assert.Equal(HttpStatusCode.NoContent, await Delete(delegated, parentPath, await Inspect(delegated, parentPath)));
        Assert.Equal(HttpStatusCode.NoContent, await Delete(delegated, freePath, await Inspect(delegated, freePath)));
        Assert.False(await db.Governorates.AnyAsync(g => g.Id == parent.Id, Ct));
        Assert.False(await db.Cities.AnyAsync(c => c.Id == city.Id, Ct));
        Assert.False(await db.Areas.AnyAsync(a => a.Id == area.Id, Ct));
        Assert.False(await db.LegalSpecializations.AnyAsync(s => s.Id == free.Id, Ct));
        Assert.True(await db.LegalSpecializations.AnyAsync(s => s.Id == used.Id, Ct));
    }

    private async Task AssertWriterBlockedAsync(CustomWebApplicationFactory host, ModuleTarget target,
        Func<LawyerPlatformDbContext, Task> write)
    {
        await using var scope = host.Services.CreateAsyncScope();
        await using var writer = fixture.CreateContext();
        var sp = scope.ServiceProvider;
        await using var transaction = await sp.GetRequiredService<LawyerPlatformDbContext>().Database.BeginTransactionAsync(Ct);
        var locked = await sp.GetRequiredService<IModuleDeletionStore>().InspectAsync(target, true, Ct);
        Assert.Empty(locked.Value.Blockers);
        await writer.Database.OpenConnectionAsync(Ct);
        await writer.Database.ExecuteSqlRawAsync("SET LOCK_TIMEOUT 500", Ct);
        var failure = await Record.ExceptionAsync(() => write(writer));
        Assert.Equal(1222, Assert.IsType<SqlException>(failure?.GetBaseException()).Number);
        await transaction.RollbackAsync(Ct);
    }

    private static LawyerProfile Lawyer(string phone)
    {
        var user = "test" + phone;
        var email = user + "@example.test";
        return LawyerProfile.Create(UserAccount.CreateLawyer(user, user.ToUpperInvariant(), email, email.ToUpperInvariant(),
            phone, "test-hash", DateTime.UtcNow).Value, "Test lawyer").Value;
    }

    [Fact]
    public async Task DocumentRemovalRequiresOwnershipAndLeavesReferencedFilesIntact()
    {
        await using var host = CreateHost();
        await using var db = fixture.CreateContext();
        using var admin = await SuperAdminAsync(host, db);
        var lawyer = Lawyer("01130920906");
        var other = Lawyer("01130920907");
        var now = DateTime.UtcNow;
        var key = $"lawyers/{lawyer.Id:N}/documents/{Guid.NewGuid():N}.pdf";
        var file = Path.Combine(host.MediaRootPath, key);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, [1, 2, 3], Ct);
        var document = lawyer.AddDocument("IdentityVerification", key, "test.pdf", "application/pdf", 3, now).Value;
        db.AddRange(lawyer, other);
        await db.SaveChangesAsync(Ct);
        var path = Root + $"lawyers/{lawyer.Id}/documents/";
        var item = path + document.Id;
        var wrong = Root + $"lawyers/{other.Id}/documents/{document.Id}";
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(wrong + "/deletion-eligibility", Ct)).StatusCode);
        Assert.False((await Inspect(admin, item)).CanHardDelete);
        document.IsDeleted = true;
        document.DeletedOnUtc = now;
        var protectedKey = $"lawyers/{lawyer.Id:N}/documents/{Guid.NewGuid():N}.pdf";
        var protectedFile = Path.Combine(host.MediaRootPath, protectedKey);
        await File.WriteAllBytesAsync(protectedFile, [4], Ct);
        var reviewed = lawyer.AddDocument("IdentityVerification", protectedKey, "private.pdf", "application/pdf", 1, now).Value;
        reviewed.IsDeleted = true;
        reviewed.DeletedOnUtc = now;
        db.Add(reviewed);
        db.Entry(reviewed).Property(d => d.VerificationStatus).CurrentValue = LawyerDocumentVerificationStatus.LegacyUnreviewed;
        await db.SaveChangesAsync(Ct);
        var list = await admin.GetFromJsonAsync<JsonElement>(path + "deleted?pageSize=1", Ct);
        Assert.Equal(2, list.GetProperty("totalItems").GetInt32());
        Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.DoesNotContain("storageKey", list.ToString(), StringComparison.OrdinalIgnoreCase);
        var blocked = await Inspect(admin, path + reviewed.Id);
        Assert.False(blocked.CanHardDelete);
        Assert.Equal(HttpStatusCode.Conflict, await Delete(admin, path + reviewed.Id, blocked));
        var preview = await Inspect(admin, item);
        Assert.Equal(HttpStatusCode.NotFound, await Delete(admin, wrong, preview));
        Assert.Equal(HttpStatusCode.NoContent, await Delete(admin, item, preview));
        Assert.False(await db.LawyerDocuments.IgnoreQueryFilters().AnyAsync(d => d.Id == document.Id, Ct));
        var job = await db.FileCleanupJobs.SingleAsync(j => j.EntityId == document.Id, Ct);
        Assert.Equal(lawyer.Id, job.StorageOwnerId);
        Assert.Equal(FileCleanupJobStatus.Pending, job.Status);
        Assert.True(File.Exists(file));
        var shared = new FileCleanupJob(protectedKey, nameof(LawyerDocument), Guid.NewGuid(), "shared", now, lawyer.Id);
        var profileKey = $"lawyers/{lawyer.Id:N}/profile/{Guid.NewGuid():N}.png";
        var image = Path.Combine(host.MediaRootPath, profileKey);
        Directory.CreateDirectory(Path.GetDirectoryName(image)!);
        await File.WriteAllBytesAsync(image, [5], Ct);
        var wrongFolder = new FileCleanupJob(profileKey, nameof(LawyerDocument), Guid.NewGuid(), "profile", now, lawyer.Id);
        var exhausted = new FileCleanupJob(protectedKey, nameof(LawyerDocument), Guid.NewGuid(), "lease", now, lawyer.Id);
        var max = host.Services.GetRequiredService<IOptions<FileCleanupOptions>>().Value.MaxAttempts;
        db.AddRange(shared, wrongFolder, exhausted);
        db.Entry(exhausted).Property(j => j.Status).CurrentValue = FileCleanupJobStatus.Processing;
        db.Entry(exhausted).Property(j => j.ProcessingToken).CurrentValue = Guid.NewGuid();
        db.Entry(exhausted).Property(j => j.LeaseExpiresOnUtc).CurrentValue = now.AddSeconds(-1);
        db.Entry(exhausted).Property(j => j.AttemptCount).CurrentValue = max;
        await db.SaveChangesAsync(Ct);
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<FileCleanupProcessor>().ProcessBatchAsync(Ct);
        await db.Entry(exhausted).ReloadAsync(Ct);
        Assert.Equal(FileCleanupJobStatus.Failed, exhausted.Status);
        Assert.Equal(max, exhausted.AttemptCount);
        Assert.Equal("AttemptsExhausted", exhausted.LastErrorCode);
        Assert.Null(exhausted.ProcessingToken);
        await db.Entry(wrongFolder).ReloadAsync(Ct);
        Assert.Equal("UnsafeKey", wrongFolder.LastErrorCode);
        Assert.True(File.Exists(image));
        await db.Entry(shared).ReloadAsync(Ct);
        Assert.Equal("StillReferenced", shared.LastErrorCode);
        Assert.True(File.Exists(protectedFile));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task DraftDeletionSerializesWithPublicationAndRetainsVersionNumbersAndAcceptances()
    {
        await using var host = CreateHost();
        await using var db = fixture.CreateContext();
        using var admin = await SuperAdminAsync(host, db);
        using var client = CreateClient(host);
        var registration = await RegisterClientAsync(client, "legal.test", "legal@example.test", "01130920908", "Legal client", Ct);
        const string versions = Root + "legal-documents/PrivacyPolicy/versions/";
        var firstId = AgreementTestData.Client[1].VersionId;
        var next = await LegalDocumentsApiTests.CreateAsync(admin, "PrivacyPolicy");
        next = await LegalDocumentsApiTests.SaveAsync(admin, next, "Updated policy", "Revision");
        using var published = await LegalDocumentsApiTests.PublishAsync(admin, next);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        foreach (var id in new[] { firstId, next.VersionId })
        {
            var blocked = await Inspect(admin, versions + id);
            Assert.False(blocked.CanHardDelete);
            Assert.Equal(HttpStatusCode.Conflict, await Delete(admin, versions + id, blocked));
        }

        var draft = await LegalDocumentsApiTests.CreateAsync(admin, "PrivacyPolicy");
        var path = versions + draft.VersionId;
        Assert.False((await Inspect(admin, path)).CanHardDelete);
        using var soft = await LegalDocumentsApiTests.DeleteAsync(admin, draft);
        Assert.Equal(HttpStatusCode.NoContent, soft.StatusCode);
        var list = await admin.GetFromJsonAsync<JsonElement>(versions + "deleted", Ct);
        var item = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(draft.VersionId, item.GetProperty("versionId").GetGuid());
        Assert.False(item.TryGetProperty("contentEn", out _));
        await AssertWriterBlockedAsync(host, new DraftTarget("PrivacyPolicy", draft.VersionId), writer =>
            writer.LegalDocuments.Where(d => d.DocumentType == LegalDocumentType.PrivacyPolicy)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.Revision, d => d.Revision + 1), Ct));
        Assert.Equal(HttpStatusCode.NoContent, await Delete(admin, path, await Inspect(admin, path)));
        var root = await db.LegalDocuments.AsNoTracking().SingleAsync(d => d.DocumentType == LegalDocumentType.PrivacyPolicy, Ct);
        Assert.Equal(next.VersionId, root.CurrentPublishedVersionId);
        Assert.Equal(draft.VersionNumber, root.LastVersionNumber);
        Assert.False(await db.LegalDocumentVersions.IgnoreQueryFilters().AnyAsync(v => v.Id == draft.VersionId, Ct));
        Assert.True(await db.LegalAgreementAcceptances.AnyAsync(a =>
            a.UserAccountId == registration.UserAccountId && a.LegalDocumentVersionId == firstId, Ct));
        Assert.Equal(draft.VersionNumber + 1, (await LegalDocumentsApiTests.CreateAsync(admin, "PrivacyPolicy")).VersionNumber);
    }

    private static EmailOutboxMessage Message(Guid aggregate, EmailNotificationType type, DateTime created) =>
        new(Guid.NewGuid(), type, aggregate, Guid.NewGuid().ToString("N"), "guest@example.test", "Subject", "Body", created);

    [Fact]
    public async Task DirectInquiryDeletionChecksVersionAndCancelsOnlyLinkedNotificationsWithoutCopyingContent()
    {
        await using var host = CreateHost();
        await using var db = fixture.CreateContext();
        using var admin = await SuperAdminAsync(host, db);
        var now = DateTime.UtcNow;
        var inquiry = ContactInquiry.Create("Guest User", "01130920909", "guest@example.test",
            "Support", "Private inquiry", now).Value;
        var confirmation = Message(inquiry.Id, EmailNotificationType.ContactInquiryConfirmation, now);
        var support = Message(inquiry.Id, EmailNotificationType.ContactInquirySupportNotification, now);
        var unrelated = Message(Guid.NewGuid(), confirmation.NotificationType, now);
        var unrelatedType = Message(inquiry.Id, EmailNotificationType.ClientRegistrationWelcome, now);
        db.AddRange(inquiry, confirmation, support, unrelated, unrelatedType);
        db.Entry(support).Property(m => m.Status).CurrentValue = EmailOutboxStatus.Processing;
        db.Entry(support).Property(m => m.ProcessingToken).CurrentValue = Guid.NewGuid();
        await db.SaveChangesAsync(Ct);
        var path = Root + "contact-inquiries/" + inquiry.Id;
        var preview = await Inspect(admin, path);
        var detail = await admin.GetFromJsonAsync<JsonElement>(path, Ct);
        Assert.Equal(preview.RowVersion, detail.GetProperty("rowVersion").GetString());
        Assert.Equal(HttpStatusCode.Conflict, await Delete(admin, path, preview with { RowVersion = "AAAAAAAAAAA=" }));
        Assert.True(await db.ContactInquiries.AnyAsync(i => i.Id == inquiry.Id, Ct));
        Assert.Equal(HttpStatusCode.NoContent, await Delete(admin, path, preview));
        Assert.False(await db.ContactInquiries.AnyAsync(i => i.Id == inquiry.Id, Ct));
        Assert.Equal(2, await db.EmailOutboxMessages.CountAsync(m => m.AggregateId == inquiry.Id &&
            m.Status == EmailOutboxStatus.Cancelled && m.ProcessingToken == null && m.ProcessedOnUtc != null, Ct));
        Assert.Equal(2, await db.EmailOutboxMessages.CountAsync(m => (m.Id == unrelated.Id || m.Id == unrelatedType.Id) &&
            m.Status == EmailOutboxStatus.Pending, Ct));
        var audit = await db.AdministrativeAuditLogs.SingleAsync(a => a.Action == "ContactInquiries.HardDeleted" &&
            a.EntityId == inquiry.Id.ToString(), Ct);
        foreach (var secret in new[] { inquiry.FullName, inquiry.Email, inquiry.PhoneNumber, inquiry.Message })
            Assert.DoesNotContain(secret, JsonSerializer.Serialize(audit), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetentionHonorsDisableDryRunLeasesReviewAndReplayProtection()
    {
        await using var host = CreateHost();
        await using var scope = host.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<LawyerPlatformDbContext>();
        using var admin = await SuperAdminAsync(host, db);
        var now = DateTime.UtcNow;
        var old = now.AddDays(-120);
        var lawyer = Lawyer("01130920910");
        db.Add(lawyer);
        var expired = PasswordResetChallenge.Create(Guid.NewGuid(), lawyer.UserAccount.Id, "expired", old, old.AddMinutes(5)).Value;
        var valid = PasswordResetChallenge.Create(Guid.NewGuid(), Actor, "valid", now, now.AddMinutes(5)).Value;
        var token = PasswordResetChallenge.Create(Guid.NewGuid(), Actor, "verified", old, old.AddMinutes(5),
            PasswordChallengePurpose.ChangePassword).Value;
        Assert.True(token.Verify(old, 3).IsSuccess);
        Assert.True(token.IssueResetToken("token", now.AddMinutes(5), old).IsSuccess);
        db.AddRange(expired, valid, token);

        EmailOutboxMessage AddMail(EmailOutboxStatus status, bool reviewed = false)
        {
            var mail = Message(Guid.NewGuid(), EmailNotificationType.ClientRegistrationWelcome, old);
            db.Add(mail);
            db.Entry(mail).Property(m => m.Status).CurrentValue = status;
            if (status is EmailOutboxStatus.Sent or EmailOutboxStatus.Cancelled or EmailOutboxStatus.Failed)
                db.Entry(mail).Property(m => m.ProcessedOnUtc).CurrentValue = old.AddDays(1);
            if (reviewed) db.Entry(mail).Property(m => m.FailureReviewedOnUtc).CurrentValue = old.AddDays(2);
            return mail;
        }
        var sent = AddMail(EmailOutboxStatus.Sent);
        var failed = AddMail(EmailOutboxStatus.Failed);
        var reviewed = AddMail(EmailOutboxStatus.Failed, true);
        var cancelled = AddMail(EmailOutboxStatus.Cancelled);
        var pending = AddMail(EmailOutboxStatus.Pending);
        var processing = AddMail(EmailOutboxStatus.Processing);
        db.Entry(processing).Property(m => m.ProcessingToken).CurrentValue = Guid.NewGuid();
        var legacy = AddMail(EmailOutboxStatus.Cancelled);
        db.Entry(legacy).Property(m => m.ProcessedOnUtc).CurrentValue = null;

        FileCleanupJob AddJob(FileCleanupJobStatus status)
        {
            var job = new FileCleanupJob($"lawyers/{lawyer.Id:N}/documents/{Guid.NewGuid():N}.pdf",
                nameof(LawyerProfile), lawyer.Id, "retention", old);
            db.Add(job);
            db.Entry(job).Property(j => j.Status).CurrentValue = status;
            if (status == FileCleanupJobStatus.Completed) db.Entry(job).Property(j => j.CompletedOnUtc).CurrentValue = old;
            return job;
        }
        var queuedJob = AddJob(FileCleanupJobStatus.Pending);
        db.Entry(queuedJob).Property(j => j.NextAttemptOnUtc).CurrentValue = now.AddDays(1);
        var claimed = AddJob(FileCleanupJobStatus.Processing);
        db.Entry(claimed).Property(j => j.LeaseExpiresOnUtc).CurrentValue = now.AddDays(1);
        db.Entry(claimed).Property(j => j.ProcessingToken).CurrentValue = Guid.NewGuid();
        var completed = AddJob(FileCleanupJobStatus.Completed);
        var unresolved = AddJob(FileCleanupJobStatus.Failed);
        var audit = new AdministrativeAuditLog(Actor, AccountRole.SuperAdmin, "Lawyers.Documents.HardDeleted",
            "LawyerDocument", Guid.NewGuid().ToString(), null, null, "retention", old);
        db.Add(audit);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var dir = Directory.CreateDirectory(Path.Combine(host.MediaRootPath, "lawyers", lawyer.Id.ToString("N"), "documents"));
        string Temporary() => Path.Combine(dir.FullName, $".{Guid.NewGuid():N}.pdf.{Guid.NewGuid():N}.tmp");
        var orphan = Temporary();
        var busy = Temporary();
        var recent = Temporary();
        var normal = Path.Combine(dir.FullName, $"{Guid.NewGuid():N}.pdf");
        foreach (var path in new[] { orphan, busy, recent, normal })
        {
            await File.WriteAllBytesAsync(path, [1], Ct);
            if (path != recent) File.SetLastWriteTimeUtc(path, old);
        }
        await using var upload = File.Open(busy, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var options = new DataRetentionOptions { BatchSize = 1 };
        options.TemporaryFiles.Enabled = true;
        var processor = new DataRetentionProcessor(db, Options.Create(options), sp.GetRequiredService<IPasswordResetPolicy>(),
            sp.GetRequiredService<IMediaStoragePathResolver>(), sp.GetRequiredService<IDateTimeProvider>(),
            NullLogger<DataRetentionProcessor>.Instance);
        Assert.Null(await processor.RunAsync(Ct));
        options.Enabled = true;
        await using (var competing = fixture.CreateContext())
        await using (var transaction = await competing.Database.BeginTransactionAsync(Ct))
        {
            await competing.Database.ExecuteSqlRawAsync("""
                EXEC sys.sp_getapplock @Resource = N'LawyerPlatform.DataRetention',
                    @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 0;
                """, Ct);
            Assert.Null(await processor.RunAsync(Ct));
            await transaction.RollbackAsync(Ct);
        }
        Assert.Equal(new RetentionResult(1, 1, 1, 1, 0, 0), await processor.RunAsync(Ct));
        Assert.True(File.Exists(orphan));
        Assert.True(await db.EmailOutboxMessages.AnyAsync(m => m.Id == sent.Id, Ct));
        Assert.False(await db.EmailOutboxReceipts.AnyAsync(Ct));
        options.EmailOutbox.FailedCleanupEnabled = true;
        options.EmailOutbox.CancelledCleanupEnabled = true;
        options.DryRun = false;
        Assert.Equal(new RetentionResult(1, 3, 1, 1, 5, 1), await processor.RunAsync(Ct));
        Assert.False(File.Exists(orphan));
        Assert.True(File.Exists(recent) && File.Exists(normal) && File.Exists(busy));
        Assert.False(await db.PasswordResetChallenges.AnyAsync(c => c.Id == expired.Id, Ct));
        Assert.Equal(2, await db.PasswordResetChallenges.CountAsync(c => c.Id == valid.Id || c.Id == token.Id, Ct));
        Assert.False(await db.FileCleanupJobs.AnyAsync(j => j.Id == completed.Id, Ct));
        Assert.Equal(3, await db.FileCleanupJobs.CountAsync(j =>
            j.Id == unresolved.Id || j.Id == claimed.Id || j.Id == queuedJob.Id, Ct));
        Assert.True(await db.AdministrativeAuditLogs.AnyAsync(a => a.Id == audit.Id, Ct));
        var keep = new[] { failed.Id, pending.Id, processing.Id, legacy.Id };
        Assert.Equal(keep.Length, await db.EmailOutboxMessages.CountAsync(m => keep.Contains(m.Id), Ct));
        foreach (var mail in new[] { sent, reviewed, cancelled })
        {
            await sp.GetRequiredService<IEmailNotificationOutbox>().QueueAsync(new QueueEmailNotification(
                mail.NotificationType, mail.AggregateId, mail.IdempotencyKey, mail.RecipientEmail, mail.Subject, mail.HtmlBody), Ct);
            await db.SaveChangesAsync(Ct);
            Assert.False(await db.EmailOutboxMessages.AnyAsync(m => m.IdempotencyKey == mail.IdempotencyKey, Ct));
        }
    }
}
