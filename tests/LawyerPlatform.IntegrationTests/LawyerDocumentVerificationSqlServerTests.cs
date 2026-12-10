using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BuildingBlock.Application.Time;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Infrastructure.Lawyers;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;

namespace LawyerPlatform.IntegrationTests;

[Collection(LawyerPlatformSqlServerTestGroup.Name)]
[Trait("Category", "SqlServerIntegration")]
public sealed class LawyerDocumentVerificationSqlServerTests(LawyerPlatformSqlServerFixture fixture)
{
    private const string PriorMigration = "20261210105758_AddLegalAgreementAcceptances";
    private const string Pause = "X-Test-Pause-Document-Availability";
    private const string FailSave = "X-Test-Fail-Review-Save";
    private const string FailCommit = "X-Test-Fail-Review-Commit";
    private const string PauseUpload = "X-Test-Pause-Upload-Save";
    private const string PrivateReason = "Synthetic private test reason.";
    private static readonly Guid ReviewerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly string[] Required = ["IdentityVerification", "ProfessionalMembership"];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UpgradeClassifiesAllExistingRowsAndPreservesEvidenceAndConstraints()
    {
        var now = DateTime.UtcNow;
        var connection = NewDatabase();
        await using var db = CreateContext(connection);
        try
        {
            await db.Database.MigrateAsync(Ct);
            var expected = new Dictionary<Guid, (Guid ProfileId, string StorageKey, bool Deleted, LawyerDocumentVerificationStatus Status)>();
            var profiles = Enum.GetValues<LawyerApprovalStatus>().ToDictionary(status => status,
                status => CreateProfile((int)status, now));
            foreach (var (status, profile) in profiles)
            {
                var active = AddDocument(profile, Required[0], now);
                var sibling = AddDocument(profile, Required[0], now);
                var deleted = AddDocument(profile, Required[0], now);
                Assert.True(profile.RemoveDocument(deleted.Id, Required, new HashSet<Guid>(), now).IsSuccess);
                SetPreFeatureStatus(profile, status, now);
                var expectedStatus = status is LawyerApprovalStatus.Approved or LawyerApprovalStatus.Suspended
                    ? LawyerDocumentVerificationStatus.LegacyUnreviewed
                    : LawyerDocumentVerificationStatus.PendingReview;
                expected.Add(active.Id, (profile.Id, active.StorageKey, false, expectedStatus));
                expected.Add(sibling.Id, (profile.Id, sibling.StorageKey, false, expectedStatus));
                expected.Add(deleted.Id, (profile.Id, deleted.StorageKey, true, expectedStatus));
            }

            db.AddRange(profiles.Values);
            await db.SaveChangesAsync(Ct);
            db.ChangeTracker.Clear();
            await db.Database.MigrateAsync(PriorMigration, Ct);
            await db.Database.MigrateAsync(Ct);

            var migrated = await db.LawyerDocuments.IgnoreQueryFilters([LawyerPlatformDatabaseObjectNames.SoftDeleteQueryFilter])
                .AsNoTracking().ToListAsync(Ct);
            Assert.Equal(expected.Count, migrated.Count);
            foreach (var document in migrated)
            {
                Assert.Equal(expected[document.Id], (document.LawyerProfileId, document.StorageKey, document.IsDeleted, document.VerificationStatus));
                Assert.Null(document.ReviewedByUserId);
                Assert.Null(document.ReviewedOnUtc);
                Assert.Null(document.RejectionReason);
            }

            var after = await db.LawyerProfiles.AsNoTracking().ToDictionaryAsync(item => item.Id, item => item.ApprovalStatus, Ct);
            Assert.All(profiles, pair => Assert.Equal(pair.Key, after[pair.Value.Id]));
            Assert.Equal(profiles.Values.Sum(profile => profile.StatusHistory.Count), await db.LawyerApprovalStatusHistory.CountAsync(Ct));
            Assert.Empty(await db.LawyerDocumentVerificationHistories.ToListAsync(Ct));

            var target = migrated.First(document => !document.IsDeleted);
            var actor = profiles[LawyerApprovalStatus.PendingApproval].UserAccountId;
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE LawyerDocuments SET VerificationStatus = 99 WHERE Id = {target.Id}", Ct));
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE LawyerDocuments SET VerificationStatus = 2 WHERE Id = {target.Id}", Ct));
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE LawyerDocuments SET VerificationStatus = 3, ReviewedByUserId = {actor}, ReviewedOnUtc = {now}, RejectionReason = {"\t\u2002"} WHERE Id = {target.Id}", Ct));
            await Assert.ThrowsAsync<SqlException>(() => InsertHistoryAsync(db, target.Id, actor, now, 2, 3, "Illegal previous state."));
            await Assert.ThrowsAsync<SqlException>(() => InsertHistoryAsync(db, target.Id, actor, now, 1, 3, "\u00a0\t"));
            await InsertHistoryAsync(db, target.Id, actor, now, 1, 2, null);
            await Assert.ThrowsAsync<SqlException>(() => InsertHistoryAsync(db, target.Id, actor, now, 4, 2, null));
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM LawyerDocuments WHERE Id = {target.Id}", Ct));
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM UserAccounts WHERE Id = {actor}", Ct));
            var history = await db.LawyerDocumentVerificationHistories.SingleAsync(Ct);
            db.Entry(history).Property(item => item.ReviewedOnUtc).CurrentValue = now.AddDays(1);
            Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
            db.ChangeTracker.Clear();
            db.Remove(await db.LawyerDocumentVerificationHistories.SingleAsync(Ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
            db.ChangeTracker.Clear();

            var approved = await db.LawyerProfiles.Include(profile => profile.Documents)
                .SingleAsync(profile => profile.ApprovalStatus == LawyerApprovalStatus.Approved, Ct);
            var legacy = approved.Documents.Where(document => !document.IsDeleted).ToArray();
            var replacement = AddDocument(approved, Required[0], now);
            var available = new HashSet<Guid> { legacy[1].Id, replacement.Id };
            Assert.True(approved.RemoveDocument(legacy[0].Id, Required, available, now).IsSuccess);
            Assert.Equal("LawyerDocument.VerifiedReplacementRequired",
                Assert.Single(approved.RemoveDocument(legacy[1].Id, Required, available, now).Errors).Code);
            Assert.True(approved.ReviewDocument(replacement.Id, LawyerDocumentVerificationStatus.Verified, ReviewerId,
                now, fileIsAvailable: true).IsSuccess);
            Assert.True(approved.RemoveDocument(legacy[1].Id, Required, available, now).IsSuccess);

            var suspended = await db.LawyerProfiles.Include(profile => profile.Documents)
                .SingleAsync(profile => profile.ApprovalStatus == LawyerApprovalStatus.Suspended, Ct);
            var suspendedFiles = suspended.Documents.Where(document => !document.IsDeleted).ToArray();
            var acceptedLegacy = suspended.ReviewDocument(suspendedFiles[0].Id, LawyerDocumentVerificationStatus.Verified,
                ReviewerId, now, fileIsAvailable: true).Value;
            var rejectedLegacy = suspended.ReviewDocument(suspendedFiles[1].Id, LawyerDocumentVerificationStatus.Rejected,
                ReviewerId, now, fileIsAvailable: false, reason: PrivateReason).Value;
            Assert.Equal(LawyerDocumentVerificationStatus.LegacyUnreviewed, acceptedLegacy.PreviousStatus);
            Assert.Equal(LawyerDocumentVerificationStatus.LegacyUnreviewed, rejectedLegacy.PreviousStatus);
            Assert.True(suspended.Reactivate(ReviewerId, profileIsComplete: true, now).IsSuccess);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ReviewsSerializeOnDocumentAndRootAndRollbackOnSaveOrCommitFailure()
    {
        var clock = new FixedClock(DateTime.UtcNow);
        var connection = NewDatabase();
        await using var db = CreateContext(connection);
        try
        {
            await db.Database.MigrateAsync(Ct);
            await using var host = new CustomWebApplicationFactory(Path.Combine(Path.GetTempPath(), "DocumentReviewSql", Guid.NewGuid().ToString("N")), connection);
            var gate = new ReviewGate();
            await using var factory = host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(gate);
                services.Replace(ServiceDescriptor.Singleton<IDateTimeProvider>(clock));
                services.Replace(ServiceDescriptor.Singleton<IStoredFileAvailability, ControlledStorageAvailability>());
                services.AddSingleton<ReviewSaveFault>();
                services.AddSingleton<ReviewCommitFault>();
                services.ConfigureDbContext<LawyerPlatformDbContext>((provider, options) => options.AddInterceptors(
                    provider.GetRequiredService<ReviewSaveFault>(), provider.GetRequiredService<ReviewCommitFault>()));
            }));
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<LawyerPlatform.Application.Abstractions.Seeding.IEnsureSeeding>().SeedDatabaseAsync(Ct);
            }

            using var reviewer = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
            using var contender = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
            var token = await LoginAndChangeAdminPasswordAsync(reviewer, Ct);
            UseToken(reviewer, token);
            UseToken(contender, token);

            var profile = CreateProfile(101, clock.UtcNow);
            var area = await db.Areas.AsNoTracking().Include(item => item.City)
                .FirstAsync(item => item.IsActive && item.City.IsActive && item.City.Governorate.IsActive, Ct);
            var specialization = await db.LegalSpecializations.AsNoTracking().FirstAsync(item => item.IsActive, Ct);
            Assert.True(profile.UpdateProfessionalProfile(profile.FullName, "Counsel", null, 5, "REVIEW-TEST-101").IsSuccess);
            Assert.True(profile.UpsertPrimaryOffice(area.City.GovernorateId, area.CityId, area.Id, "Test office", null).IsSuccess);
            Assert.True(profile.ReplaceSpecializations([specialization.Id]).IsSuccess);
            var first = AddDocument(profile, Required[0], clock.UtcNow);
            var second = AddDocument(profile, Required[1], clock.UtcNow);
            var third = AddDocument(profile, Required[0], clock.UtcNow);
            foreach (var document in profile.Documents)
            {
                var path = Path.Combine(host.MediaRootPath, document.StorageKey);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path, "%PDF-1.4", Ct);
            }

            Assert.True(profile.SubmitForApproval(profile.UserAccountId, true, true, clock.UtcNow).IsSuccess);
            profile.ModifiedOnUtc = clock.UtcNow.AddMinutes(-1);
            db.Add(profile);
            await db.SaveChangesAsync(Ct);
            var lawyerPath = $"/api/v1/admin/lawyers/{profile.Id}";
            var firstPath = $"{lawyerPath}/documents/{first.Id}";
            var secondPath = $"{lawyerPath}/documents/{second.Id}";
            var thirdPath = $"{lawyerPath}/documents/{third.Id}";
            var initialVersion = Version(profile.RowVersion);
            var firstToken = Version(first.RowVersion);
            var secondToken = Version(second.RowVersion);
            var outboxCount = await db.EmailOutboxMessages.CountAsync(Ct);

            foreach (var fault in new[] { FailSave, FailCommit })
            {
                using var failed = await PostAsync(reviewer, firstPath + "/reject", new { rowVersion = firstToken, reason = PrivateReason }, fault);
                Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
                Assert.DoesNotContain(PrivateReason, await failed.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
                Assert.Equal(initialVersion, Version((await db.LawyerProfiles.AsNoTracking().SingleAsync(item => item.Id == profile.Id, Ct)).RowVersion));
                Assert.Equal(LawyerDocumentVerificationStatus.PendingReview,
                    (await db.LawyerDocuments.AsNoTracking().SingleAsync(item => item.Id == first.Id, Ct)).VerificationStatus);
                Assert.Empty(await db.LawyerDocumentVerificationHistories.ToListAsync(Ct));
                Assert.Empty(await db.AdministrativeAuditLogs.Where(log => log.EntityType == "LawyerDocument").ToListAsync(Ct));
            }

            var waiting = PostAsync(reviewer, firstPath + "/verify", new { rowVersion = firstToken }, Pause);
            JsonElement rejected;
            try
            {
                await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
                using var winner = await PostAsync(contender, firstPath + "/reject", new { rowVersion = firstToken, reason = PrivateReason });
                rejected = await ReadAsync(winner, HttpStatusCode.OK);
            }
            finally
            {
                gate.Release.TrySetResult();
            }
            using (var loser = await waiting)
            {
                await AssertCodeAsync(loser, HttpStatusCode.Conflict, "Lawyer.ConcurrencyConflict");
            }
            Assert.NotEqual(initialVersion, rejected.GetProperty("lawyerRowVersion").GetString());
            Assert.NotEqual(firstToken, rejected.GetProperty("rowVersion").GetString());
            Assert.Equal(clock.UtcNow, (await db.LawyerProfiles.AsNoTracking().SingleAsync(item => item.Id == profile.Id, Ct)).ModifiedOnUtc);
            Assert.Equal(clock.UtcNow, (await db.LawyerDocuments.AsNoTracking().SingleAsync(item => item.Id == first.Id, Ct)).ModifiedOnUtc);
            using (var replay = await PostAsync(reviewer, firstPath + "/reject",
                       new { rowVersion = rejected.GetProperty("rowVersion").GetString(), reason = PrivateReason }))
            {
                await AssertCodeAsync(replay, HttpStatusCode.Conflict, "LawyerDocument.AlreadyReviewed");
            }

            gate.Reset();
            waiting = PostAsync(reviewer, secondPath + "/verify", new { rowVersion = secondToken }, Pause);
            try
            {
                await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
                using var winner = await PostAsync(contender, thirdPath + "/verify", new { rowVersion = Version(third.RowVersion) });
                await ReadAsync(winner, HttpStatusCode.OK);
            }
            finally
            {
                gate.Release.TrySetResult();
            }
            using (var loser = await waiting)
            {
                await AssertCodeAsync(loser, HttpStatusCode.Conflict, "Lawyer.ConcurrencyConflict");
            }
            using (var retry = await PostAsync(reviewer, secondPath + "/verify", new { rowVersion = secondToken }))
            {
                await ReadAsync(retry, HttpStatusCode.OK);
            }

            using (var staleApproval = await PostAsync(reviewer, lawyerPath + "/approve", new { rowVersion = initialVersion }))
            {
                await AssertCodeAsync(staleApproval, HttpStatusCode.Conflict, "Lawyer.ConcurrencyConflict");
            }
            var rows = await db.LawyerDocumentVerificationHistories.AsNoTracking().ToListAsync(Ct);
            Assert.Equal(3, rows.Count);
            Assert.All(rows, row =>
            {
                Assert.Equal(ReviewerId, row.ReviewedByUserId);
                Assert.Equal(clock.UtcNow, row.ReviewedOnUtc);
                Assert.Equal(DateTimeKind.Utc, row.ReviewedOnUtc.Kind);
            });
            var audit = await db.AdministrativeAuditLogs.AsNoTracking().Where(log => log.EntityType == "LawyerDocument").ToListAsync(Ct);
            Assert.Equal(3, audit.Count);
            Assert.All(audit, log =>
            {
                Assert.DoesNotContain(PrivateReason, log.NewValues!, StringComparison.Ordinal);
                Assert.DoesNotContain("file.pdf", log.NewValues!, StringComparison.Ordinal);
                Assert.DoesNotContain("docs/", log.NewValues!, StringComparison.Ordinal);
            });
            Assert.Equal(outboxCount, await db.EmailOutboxMessages.CountAsync(Ct));

            await db.LawyerDocuments.Where(item => item.Id == first.Id).ExecuteUpdateAsync(
                update => update.SetProperty(item => item.IsDeleted, true), Ct);
            var historyPath = lawyerPath + "/documents/verification-history";
            using (var deleted = await reviewer.GetAsync($"{historyPath}?documentId={first.Id}", Ct))
            {
                var page = await ReadAsync(deleted, HttpStatusCode.OK);
                var item = Assert.Single(page.GetProperty("items").EnumerateArray());
                Assert.True(item.GetProperty("isDocumentDeleted").GetBoolean());
                Assert.Equal(PrivateReason, item.GetProperty("rejectionReason").GetString());
                Assert.False(item.TryGetProperty("storageKey", out _));
            }
            using (var firstPage = await reviewer.GetAsync(historyPath + "?pageNumber=1&pageSize=1", Ct))
            using (var secondPage = await reviewer.GetAsync(historyPath + "?pageNumber=2&pageSize=1", Ct))
            {
                var firstItem = Assert.Single((await ReadAsync(firstPage, HttpStatusCode.OK)).GetProperty("items").EnumerateArray());
                var secondItem = Assert.Single((await ReadAsync(secondPage, HttpStatusCode.OK)).GetProperty("items").EnumerateArray());
                Assert.NotEqual(firstItem.GetProperty("id").GetGuid(), secondItem.GetProperty("id").GetGuid());
            }
            using (var missing = await reviewer.GetAsync($"{historyPath}?documentId={Guid.NewGuid()}", Ct))
            {
                await AssertCodeAsync(missing, HttpStatusCode.NotFound, "Lawyer.DocumentNotFound");
            }

            var readyProfile = await db.LawyerProfiles.AsNoTracking().SingleAsync(item => item.Id == profile.Id, Ct);
            var readyVersion = Version(readyProfile.RowVersion);
            gate.Reset();
            waiting = PostAsync(reviewer, lawyerPath + "/approve", new { rowVersion = readyVersion }, Pause);
            try
            {
                await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
                using var changes = await PostAsync(contender, lawyerPath + "/request-changes",
                    new { rowVersion = readyVersion, explanation = "Review the public profile copy." });
                await ReadAsync(changes, HttpStatusCode.OK);
            }
            finally
            {
                gate.Release.TrySetResult();
            }
            using (var approval = await waiting)
            {
                await AssertCodeAsync(approval, HttpStatusCode.Conflict, "Lawyer.ConcurrencyConflict");
            }

            await db.LawyerProfiles.Where(item => item.Id == profile.Id).ExecuteUpdateAsync(
                update => update.SetProperty(item => item.IsDeleted, true), Ct);
            using var hidden = await reviewer.GetAsync($"{historyPath}?documentId={first.Id}", Ct);
            await AssertCodeAsync(hidden, HttpStatusCode.NotFound, "Lawyer.NotFound");

            await AssertDocumentMutationRacesAsync(db, factory.Services, host.MediaRootPath, reviewer, contender, gate, clock.UtcNow);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }

    private static async Task AssertDocumentMutationRacesAsync(LawyerPlatformDbContext db, IServiceProvider services,
        string mediaRoot, HttpClient admin, HttpClient owner, ReviewGate gate, DateTime now)
    {
        AgreementTestData.PublishFixtureVersions(db);
        var profile = CreateProfile(102, now);
        var first = AddDocument(profile, Required[0], now);
        var sibling = AddDocument(profile, Required[0], now);
        var membership = AddDocument(profile, Required[1], now);
        Assert.True(profile.SubmitForApproval(profile.UserAccountId, true, true, now).IsSuccess);
        var available = new HashSet<Guid>();
        foreach (var document in profile.Documents)
        {
            available.Add(document.Id);
            Assert.True(profile.ReviewDocument(document.Id, LawyerDocumentVerificationStatus.Verified, ReviewerId,
                now, fileIsAvailable: true).IsSuccess);
        }
        Assert.True(profile.Approve(ReviewerId, true, Required, available, now).IsSuccess);
        var pending = AddDocument(profile, Required[0], now);
        foreach (var document in profile.Documents)
        {
            var path = Path.Combine(mediaRoot, document.StorageKey);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, "%PDF-1.4", Ct);
        }
        db.Add(profile);
        db.LegalAgreementAcceptances.AddRange(AgreementTestData.Lawyer.Select(item => LegalAgreementAcceptance.Create(
            profile.UserAccountId, null, item.VersionId, LegalAgreementActorType.Lawyer,
            LegalAgreementAcceptanceSource.Registration, item.Language, now, "verificationfixture").Value));
        await db.SaveChangesAsync(Ct);
        await using var scope = services.CreateAsyncScope();
        var issuer = scope.ServiceProvider.GetRequiredService<IJwtProvider>();
        UseToken(owner, issuer.GenerateToken(profile.UserAccount,
            new PasswordLifecycleState(null, false, false, PasswordChangeReason.None)).AccessToken);
        var lawyerPath = $"/api/v1/admin/lawyers/{profile.Id}";

        gate.Reset();
        var waitingDelete = DeleteAsync(first, Pause);
        try
        {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
            using var removed = await DeleteAsync(sibling);
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }
        finally
        {
            gate.Release.TrySetResult();
        }
        using (var staleDelete = await waitingDelete)
        {
            await AssertCodeAsync(staleDelete, HttpStatusCode.Conflict, "Lawyer.ConcurrencyConflict");
        }
        Assert.True(await db.LawyerDocuments.AnyAsync(document => document.Id == first.Id, Ct));
        Assert.False(await db.LawyerDocuments.AnyAsync(document => document.Id == sibling.Id, Ct));

        gate.Reset();
        var waitingReview = PostAsync(admin, $"{lawyerPath}/documents/{pending.Id}/verify", new { rowVersion = Version(pending.RowVersion) }, Pause);
        try
        {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
            using var removed = await DeleteAsync(pending);
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }
        finally
        {
            gate.Release.TrySetResult();
        }
        using (var staleReview = await waitingReview)
        {
            await AssertCodeAsync(staleReview, HttpStatusCode.Conflict, "Lawyer.ConcurrencyConflict");
        }
        Assert.False(await db.LawyerDocumentVerificationHistories.AnyAsync(review => review.LawyerDocumentId == pending.Id, Ct));

        using var upload = new HttpRequestMessage(HttpMethod.Post, "/api/v1/lawyer/documents");
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(Required[0]), "DocumentType");
        using var pdf = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<<>>\nendobj\n%%EOF\n"));
        pdf.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(pdf, "File", "concurrent-upload.pdf");
        upload.Content = form;
        upload.Headers.Add(PauseUpload, "true");
        var filesBefore = Directory.EnumerateFiles(mediaRoot, "*", SearchOption.AllDirectories).Order().ToArray();
        gate.Reset();
        var waitingUpload = owner.SendAsync(upload, Ct);
        try
        {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
            Assert.Equal(filesBefore.Length + 1, Directory.EnumerateFiles(mediaRoot, "*", SearchOption.AllDirectories).Count());
            var current = await db.LawyerProfiles.AsNoTracking().SingleAsync(item => item.Id == profile.Id, Ct);
            using var suspended = await PostAsync(admin, lawyerPath + "/suspend",
                new { rowVersion = Version(current.RowVersion), reason = "Controlled concurrency test." });
            await ReadAsync(suspended, HttpStatusCode.OK);
        }
        finally
        {
            gate.Release.TrySetResult();
        }
        using var staleUpload = await waitingUpload;
        await AssertCodeAsync(staleUpload, HttpStatusCode.Conflict, "Lawyer.ConcurrencyConflict");
        Assert.Equal(filesBefore, Directory.EnumerateFiles(mediaRoot, "*", SearchOption.AllDirectories).Order().ToArray());
        Assert.False(await db.LawyerDocuments.IgnoreQueryFilters([LawyerPlatformDatabaseObjectNames.SoftDeleteQueryFilter]).AnyAsync(document =>
            document.LawyerProfileId == profile.Id && document.OriginalFileName == "concurrent-upload.pdf", Ct));

        async Task<HttpResponseMessage> DeleteAsync(LawyerDocument document, string? marker = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/lawyer/documents/{document.Id}");
            request.Headers.TryAddWithoutValidation("If-Match", Version(document.RowVersion));
            if (marker is not null)
            {
                request.Headers.Add(marker, "true");
            }
            return await owner.SendAsync(request, Ct);
        }
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, object payload, string? marker = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(payload) };
        if (marker is not null)
        {
            request.Headers.Add(marker, "true");
        }
        return await client.SendAsync(request, Ct);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(expected == response.StatusCode, body);
        return JsonSerializer.Deserialize<JsonElement>(body);
    }

    private static async Task AssertCodeAsync(HttpResponseMessage response, HttpStatusCode expected, string code)
    {
        var body = await ReadAsync(response, expected);
        Assert.Contains(body.GetProperty("errors").EnumerateArray(), error => error.GetProperty("code").GetString() == code);
    }

    private string NewDatabase() => new SqlConnectionStringBuilder(fixture.ConnectionString)
    {
        InitialCatalog = $"LawyerDocumentReview_{Guid.NewGuid():N}"
    }.ConnectionString;

    private static LawyerPlatformDbContext CreateContext(string connection)
        => new(new DbContextOptionsBuilder<LawyerPlatformDbContext>().UseSqlServer(connection).Options);

    private static string Version(byte[] rowVersion) => Convert.ToBase64String(rowVersion);

    private static LawyerProfile CreateProfile(int index, DateTime now)
    {
        var user = UserAccount.CreateLawyer($"review.lawyer.{index}", $"REVIEW.LAWYER.{index}", $"review{index}@example.test",
            $"REVIEW{index}@EXAMPLE.TEST", $"010{index:D8}", "synthetic-hash", now).Value;
        return LawyerProfile.Create(user, "Document Review Test").Value;
    }

    private static LawyerDocument AddDocument(LawyerProfile profile, string type, DateTime now)
        => profile.AddDocument(type, $"docs/{Guid.NewGuid():N}.pdf", "file.pdf", "application/pdf", 8, now).Value;

    private static void SetPreFeatureStatus(LawyerProfile profile, LawyerApprovalStatus status, DateTime now)
    {
        if (status == LawyerApprovalStatus.Draft)
        {
            return;
        }

        Assert.True(profile.SubmitForApproval(profile.UserAccountId, true, true, now).IsSuccess);
        switch (status)
        {
            case LawyerApprovalStatus.ChangesRequested:
                Assert.True(profile.RequestChanges(ReviewerId, "More information.", now).IsSuccess);
                break;
            case LawyerApprovalStatus.Rejected:
                Assert.True(profile.Reject(ReviewerId, "Application closed.", now).IsSuccess);
                break;
            case LawyerApprovalStatus.Approved:
            case LawyerApprovalStatus.Suspended:
                LegacyLawyerFixture.Approve(profile, ReviewerId, now);
                if (status == LawyerApprovalStatus.Suspended)
                {
                    Assert.True(profile.Suspend(ReviewerId, "Compliance review.", now).IsSuccess);
                }
                break;
        }
    }

    private static Task<int> InsertHistoryAsync(LawyerPlatformDbContext db, Guid document, Guid actor, DateTime now,
        int previous, int decision, string? reason)
        => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO LawyerDocumentVerificationHistories
                (Id, LawyerDocumentId, PreviousStatus, NewStatus, ReviewedByUserId, ReviewedOnUtc, RejectionReason)
            VALUES ({Guid.NewGuid()}, {document}, {previous}, {decision}, {actor}, {now}, {reason})
            """, Ct);

    private sealed class FixedClock(DateTime nowUtc) : IDateTimeProvider
    {
        public DateTime UtcNow => nowUtc;
    }

    private sealed class ReviewGate
    {
        public TaskCompletionSource Entered { get; private set; } = NewSignal();
        public TaskCompletionSource Release { get; private set; } = NewSignal();

        public void Reset()
        {
            Entered = NewSignal();
            Release = NewSignal();
        }

        private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class ControlledStorageAvailability(StoredFileReader storage, IHttpContextAccessor accessor, ReviewGate gate)
        : IStoredFileAvailability
    {
        public async Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default)
        {
            if (accessor.HttpContext?.Request.Headers.ContainsKey(Pause) == true)
            {
                gate.Entered.TrySetResult();
                await gate.Release.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }
            return await storage.ExistsAsync(storageKey, cancellationToken);
        }
    }

    private sealed class ReviewSaveFault(IHttpContextAccessor accessor, ReviewGate gate) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (accessor.HttpContext?.Request.Headers.ContainsKey(FailSave) == true)
            {
                throw new InvalidOperationException(PrivateReason);
            }
            if (accessor.HttpContext?.Request.Headers.ContainsKey(PauseUpload) == true)
            {
                gate.Entered.TrySetResult();
                await gate.Release.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }
            return result;
        }
    }

    private sealed class ReviewCommitFault(IHttpContextAccessor accessor) : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (accessor.HttpContext?.Request.Headers.ContainsKey(FailCommit) == true)
            {
                throw new InvalidOperationException(PrivateReason);
            }
            return ValueTask.FromResult(result);
        }
    }
}
