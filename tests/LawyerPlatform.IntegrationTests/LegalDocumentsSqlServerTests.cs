using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using BuildingBlock.Application.Abstraction;
using LawyerPlatform.Application.Features.AdminLegalDocuments;
using LawyerPlatform.Application.Features.PublicLegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static LawyerPlatform.IntegrationTests.LegalDocumentsApiTests;

namespace LawyerPlatform.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class LegalDocumentsSqlServerGroup : ICollectionFixture<LawyerPlatformSqlServerFixture>
{
    public const string Name = "Legal documents SQL Server";
}

[Collection(LegalDocumentsSqlServerGroup.Name)]
[Trait("Category", "SqlServerIntegration")]
public sealed class LegalDocumentsSqlServerTests(LawyerPlatformSqlServerFixture fixture, ITestOutputHelper output)
{
    private const string Baseline = "20261207114147_AddAdministrativeAccessControl";

    [Fact]
    public async Task FreshInstallAndUpgradePreserveBaselineDataAndEnforceSchema()
    {
        var connection = new SqlConnectionStringBuilder(fixture.ConnectionString)
        {
            InitialCatalog = $"LawyerPlatformLegalUpgrade_{Guid.NewGuid():N}"
        };
        await using var upgrade = new LawyerPlatformDbContext(new DbContextOptionsBuilder<LawyerPlatformDbContext>()
            .UseSqlServer(connection.ConnectionString).Options);
        try
        {
            var migrator = upgrade.GetService<IMigrator>();
            await migrator.MigrateAsync(Baseline, Ct);
            await upgrade.Database.ExecuteSqlRawAsync("""
                INSERT INTO [Governorates] ([Id], [NameAr], [NameEn], [IsActive], [DisplayOrder], [CreatedOnUtc])
                VALUES (490001, N'محافظة اختبار', 'Upgrade marker governorate', 1, 490001, SYSUTCDATETIME())
                """, Ct);

            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.False(upgrade.Database.HasPendingModelChanges());
            Assert.True(await upgrade.Governorates.AnyAsync(item => item.Id == 490001, Ct));
            await AssertSeedAsync(upgrade);
            connection.InitialCatalog = $"LawyerPlatformLegalFresh_{Guid.NewGuid():N}";
            await using (var fresh = new LawyerPlatformDbContext(new DbContextOptionsBuilder<LawyerPlatformDbContext>()
                .UseSqlServer(connection.ConnectionString).Options))
            {
                try
                {
                    await fresh.Database.MigrateAsync(Ct);
                    await AssertSeedAsync(fresh);
                    await fresh.Database.OpenConnectionAsync(Ct);
                    try
                    {
                        output.WriteLine($"SQL Server engine version {fresh.Database.GetDbConnection().ServerVersion}");
                    }
                    finally
                    {
                        await fresh.Database.CloseConnectionAsync();
                    }
                }
                finally
                {
                    await fresh.Database.EnsureDeletedAsync(Ct);
                }
            }

            var terms = LegalDocumentDefinition.All[0].Id;
            var privacy = LegalDocumentDefinition.All[1].Id;
            var actor = Guid.NewGuid();
            var id = Guid.NewGuid();
            await upgrade.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO LegalDocumentVersions
                    (Id, LegalDocumentId, VersionNumber, TitleAr, TitleEn, ContentAr, ContentEn, ChangeSummary,
                     CreatedByUserId, CreatedOnUtc)
                VALUES ({id}, {terms}, 1, '', '', '', '', '', {actor}, SYSUTCDATETIME())
                """, Ct);
            await RejectSqlAsync(() => upgrade.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO LegalDocumentVersions
                    (Id, LegalDocumentId, VersionNumber, TitleAr, TitleEn, ContentAr, ContentEn, ChangeSummary,
                     CreatedByUserId, CreatedOnUtc)
                VALUES (NEWID(), {terms}, 2, '', '', '', '', '', {actor}, SYSUTCDATETIME())
                """, Ct), "UX_LegalDocumentVersions_ActiveDraft", "LegalDocument.DraftAlreadyExists");
            await RejectSqlAsync(() => upgrade.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE LegalDocuments SET CurrentPublishedVersionId = {id} WHERE Id = {privacy}", Ct),
                "FK_LegalDocuments_CurrentPublishedVersion");
            await RejectSqlAsync(() => upgrade.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO LegalDocumentVersions
                    (Id, LegalDocumentId, VersionNumber, TitleAr, TitleEn, ContentAr, ContentEn, ChangeSummary,
                     SourceVersionId, CreatedByUserId, CreatedOnUtc)
                VALUES (NEWID(), {privacy}, 1, '', '', '', '', '', {id}, {actor}, SYSUTCDATETIME())
                """, Ct), "FK_LegalDocumentVersions_SourceVersion");
            await RejectSqlAsync(() => upgrade.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE LegalDocuments SET DocumentType = 5 WHERE Id = {terms}", Ct), "CK_LegalDocuments_DocumentType");
            await RejectSqlAsync(() => upgrade.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE LegalDocuments SET DocumentType = 1 WHERE Id = {privacy}", Ct), "UX_LegalDocuments_DocumentType");
            await RejectSqlAsync(() => upgrade.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE LegalDocumentVersions SET VersionNumber = 0 WHERE Id = {id}", Ct), "CK_LegalDocumentVersions_VersionNumber");
            await RejectSqlAsync(() => upgrade.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE LegalDocumentVersions SET PublishedOnUtc = SYSUTCDATETIME() WHERE Id = {id}", Ct),
                "CK_LegalDocumentVersions_Publication");
            await RejectSqlAsync(() => upgrade.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE LegalDocumentVersions SET EndReason = 3 WHERE Id = {id}", Ct), "CK_LegalDocumentVersions_End");
            await RejectSqlAsync(() => upgrade.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM LegalDocuments WHERE Id = {terms}", Ct), "FK_LegalDocumentVersions_LegalDocuments");
            await upgrade.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE LegalDocumentVersions SET IsDeleted = 1, DeletedOnUtc = SYSUTCDATETIME(), DeletedByUserId = {actor}
                WHERE Id = {id}
                """, Ct);
            Assert.False(await upgrade.LegalDocumentVersions.AnyAsync(version => version.Id == id, Ct));
            Assert.Equal(id, await upgrade.Database.SqlQuery<Guid>(
                $"SELECT Id AS [Value] FROM LegalDocumentVersions WHERE Id = {id}").SingleAsync(Ct));
            await RejectSqlAsync(() => upgrade.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO LegalDocumentVersions
                    (Id, LegalDocumentId, VersionNumber, TitleAr, TitleEn, ContentAr, ContentEn, ChangeSummary,
                     CreatedByUserId, CreatedOnUtc)
                VALUES (NEWID(), {terms}, 1, '', '', '', '', '', {actor}, SYSUTCDATETIME())
                """, Ct), "UX_LegalDocumentVersions_DocumentId_VersionNumber", "LegalDocument.ConcurrencyConflict");
        }
        finally
        {
            await upgrade.Database.EnsureDeletedAsync(Ct);
        }
    }

    [Fact]
    public async Task ConcurrentApiWritersHaveOneWinnerAndStableConflicts()
    {
        const string type = nameof(LegalDocumentType.LawyerAgreement);
        var gate = new LegalSaveGate();
        await using var custom = Factory();
        await using var factory = custom.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddDbContext<LawyerPlatformDbContext>(options => options.AddInterceptors(gate))));
        using var client = await AdminClientAsync(factory);
        const string versions = Admin + "/" + type + "/versions";

        var created = await RaceAsync(gate,
            () => client.PostAsJsonAsync(versions, new { }, Ct),
            () => client.PostAsJsonAsync(versions, new { }, Ct), HttpStatusCode.Created);
        Assert.Equal(1, created.VersionNumber);

        var saved = await RaceAsync(gate,
            () => SameTokenUpdateAsync(client, created, "First writer"),
            () => SameTokenUpdateAsync(client, created, "Second writer"), HttpStatusCode.OK);
        Assert.NotEqual(created.RowVersion, saved.RowVersion);
        Assert.Equal(saved, await client.GetFromJsonAsync<AdminLegalDocumentVersionResponse>(PathFor(saved), Ct));

        var publishRace = await RaceBehindGuardedWriterAsync(gate,
            () => PublishAsync(client, saved), () => PublishAsync(client, saved));
        var published = await VersionAsync(publishRace[0]);
        using (var blockedPublisher = publishRace[1])
        {
            await ConflictAsync(blockedPublisher);
        }
        Assert.Equal("Published", published.Status);

        var draft = await SaveAsync(client, await CreateAsync(client, type), "Replacement", "New terms");
        var winner = await RaceAsync(gate,
            () => PublishAsync(client, draft),
            () => SameTokenUpdateAsync(client, draft, "Competing update"), HttpStatusCode.OK);
        if (winner.Status == "Draft")
        {
            winner = await VersionAsync(await PublishAsync(client, winner));
        }
        var archived = await client.GetFromJsonAsync<AdminLegalDocumentVersionResponse>(PathFor(published), Ct);
        Assert.Equal(published.ContentEn, archived!.ContentEn);
        Assert.Equal(winner.EffectiveFromUtc, archived.EffectiveToUtc);

        var third = await SaveAsync(client, await CreateAsync(client, type), "Third", "Another update");
        gate.Arm();
        var responses = await Task.WhenAll(PublishAsync(client, third), DeleteAsync(client, third));
        using var publish = responses[0];
        using var delete = responses[1];
        Assert.Single(responses, response => response.IsSuccessStatusCode);
        await ConflictAsync(Assert.Single(responses, response => !response.IsSuccessStatusCode));

        var latest = delete.IsSuccessStatusCode
            ? await CreateAsync(client, type)
            : await CreateAsync(client, type, published.VersionId);
        Assert.Equal(4, latest.VersionNumber);
        gate.Arm();
        var removal = DeleteAsync(client, latest);
        try
        {
            await gate.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
            await ProblemAsync(await client.PostAsJsonAsync(versions, new { }, Ct), HttpStatusCode.Conflict,
                "LegalDocument.DraftAlreadyExists");
        }
        finally
        {
            gate.Release();
        }
        using (var removed = await removal)
        {
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }
        var afterDelete = await RaceAsync(gate,
            () => client.PostAsJsonAsync(versions, new { }, Ct),
            () => client.PostAsJsonAsync(versions, new { }, Ct), HttpStatusCode.Created);
        Assert.Equal(5, afterDelete.VersionNumber);

        await using var db = fixture.CreateContext();
        var stored = await db.Database.SqlQuery<StoredVersion>($"""
            SELECT Id, VersionNumber, PublishedOnUtc, EffectiveToUtc, IsDeleted FROM LegalDocumentVersions
            WHERE LegalDocumentId = {afterDelete.DocumentId}
            """).ToListAsync(Ct);
        Assert.Equal(Enumerable.Range(1, 5), stored.Select(version => version.VersionNumber).Order());
        Assert.Single(stored, version => version.PublishedOnUtc is null && !version.IsDeleted);
        var open = Assert.Single(stored, version => version.PublishedOnUtc is not null && version.EffectiveToUtc is null);
        Assert.Equal(open.Id, (await db.LegalDocuments.SingleAsync(item => item.Id == afterDelete.DocumentId, Ct))
            .CurrentPublishedVersionId);
    }

    [Fact]
    public async Task PublicationRollsBackOnAuditAndCommitFailuresAndCacheReselectsAfterCommit()
    {
        const string type = nameof(LegalDocumentType.RefundPolicy);
        var cache = new ControlledLegalCache();
        var faults = new CommitFault();
        var gate = new LegalSaveGate();
        var queries = new LegalProjectionRecorder();
        await using var custom = Factory();
        await using var factory = custom.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<ICacheService>(cache));
            services.AddDbContext<LawyerPlatformDbContext>(options => options.AddInterceptors(faults, queries, gate));
        }));
        using var client = await AdminClientAsync(factory);
        using var guest = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var first = await VersionAsync(await PublishAsync(client,
            await SaveAsync(client, await CreateAsync(client, type), "First refund")));
        Assert.Equal(first.VersionId, (await GetPublicAsync(guest, type, "en")).VersionId);
        Assert.Equal("<p>المحتوى</p>", (await GetPublicAsync(guest, type, "ar")).Content);
        var second = await SaveAsync(client, await CreateAsync(client, type), "Second refund", "Updated");
        var count = cache.Invalidations;

        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE AdministrativeAuditLogs WITH NOCHECK ADD CONSTRAINT CK_Test_LegalPublishAudit
            CHECK (Action <> 'LegalDocumentVersion.Published')
            """, Ct);
        try
        {
            await ProblemAsync(await PublishAsync(client, second), HttpStatusCode.InternalServerError);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE AdministrativeAuditLogs DROP CONSTRAINT CK_Test_LegalPublishAudit", Ct);
        }
        Assert.Equal(count, cache.Invalidations);
        Assert.Equal(first.VersionId, (await GetPublicAsync(guest, type, "en")).VersionId);

        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE LegalDocuments WITH NOCHECK ADD CONSTRAINT CK_Test_LegalBusinessSave
            CHECK (DocumentType <> 4 OR CurrentPublishedVersionId IS NULL)
            """, Ct);
        try
        {
            await ProblemAsync(await PublishAsync(client, second), HttpStatusCode.InternalServerError);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE LegalDocuments DROP CONSTRAINT CK_Test_LegalBusinessSave", Ct);
        }
        Assert.Equal(count, cache.Invalidations);
        Assert.Equal(first.VersionId, (await GetPublicAsync(guest, type, "en")).VersionId);

        faults.FailNextCommit = true;
        await ProblemAsync(await PublishAsync(client, second), HttpStatusCode.InternalServerError);
        Assert.Equal(count, cache.Invalidations);
        Assert.Equal(first.VersionId, (await GetPublicAsync(guest, type, "en")).VersionId);
        Assert.Equal("Draft", (await client.GetFromJsonAsync<AdminLegalDocumentVersionResponse>(PathFor(second), Ct))?.Status);
        Assert.False(await db.AdministrativeAuditLogs.AnyAsync(entry => entry.EntityId == first.VersionId.ToString() &&
            entry.Action == "LegalDocumentVersion.Archived", Ct));

        cache.ArmReadMiss();
        var overlapping = GetPublicAsync(guest, type, "en");
        try
        {
            await cache.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
            var published = await VersionAsync(await PublishAsync(client, second));
            Assert.Equal(count + 1, cache.Invalidations);
            Assert.Equal(published.VersionId, (await GetPublicAsync(guest, type, "en")).VersionId);
        }
        finally
        {
            cache.Continue.TrySetResult();
        }
        var coherent = await overlapping;
        Assert.Equal(first.VersionId, coherent.VersionId);
        Assert.Equal(first.ContentEn, coherent.Content);
        Assert.Equal(second.VersionId, (await GetPublicAsync(guest, type, "en")).VersionId);

        cache.Unavailable = true;
        Assert.Equal(second.ContentEn, (await GetPublicAsync(guest, type, "en")).Content);
        cache.Unavailable = false;

        queries.FailReads = true;
        try
        {
            await ProblemAsync(await ReadPublicAsync(guest, type, "en"), HttpStatusCode.InternalServerError);
        }
        finally
        {
            queries.FailReads = false;
        }

        var current = (await client.GetFromJsonAsync<AdminLegalDocumentVersionResponse>(PathFor(second), Ct))!;
        var third = await SaveAsync(client, await CreateAsync(client, type), "Third refund", "Updated again");
        var responses = await RaceBehindGuardedWriterAsync(gate, () => PublishAsync(client, third),
            () => client.PostAsJsonAsync(PathFor(second) + "/deactivate",
                new { current.RowVersion, reason = "Protected note" }, Ct));
        using var publishedRace = responses[0];
        using var deactivatedRace = responses[1];
        Assert.Single(responses, response => response.IsSuccessStatusCode);
        await ConflictAsync(Assert.Single(responses, response => !response.IsSuccessStatusCode));
        if (publishedRace.IsSuccessStatusCode)
        {
            var latest = await publishedRace.Content.ReadFromJsonAsync<AdminLegalDocumentVersionResponse>(Ct);
            await VersionAsync(await client.PostAsJsonAsync(PathFor(third) + "/deactivate",
                new { latest!.RowVersion, reason = " Protected note " }, Ct));
        }
        await ProblemAsync(await ReadPublicAsync(guest, type, "en"), HttpStatusCode.NotFound, "LegalDocument.NotPublished");

        var latestDeactivated = publishedRace.IsSuccessStatusCode ? third : second;
        if (deactivatedRace.IsSuccessStatusCode)
        {
            var remainingDraft = await client.GetFromJsonAsync<AdminLegalDocumentVersionResponse>(PathFor(third), Ct);
            Assert.Equal("Draft", remainingDraft?.Status);
            using var removed = await DeleteAsync(client, remainingDraft!);
            Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        }
        var copy = await CreateAsync(client, type);
        Assert.Equal(latestDeactivated.VersionId, copy.SourceVersionId);
        Assert.Equal(latestDeactivated.ContentEn, copy.ContentEn);

        queries.Commands.Clear();
        using var publicList = await guest.GetAsync(Public, Ct);
        using var adminList = await client.GetAsync(Admin, Ct);
        using var history = await client.GetAsync(Admin + "/" + type + "/versions?pageSize=1&status=Deactivated", Ct);
        Assert.All(new[] { publicList, adminList, history }, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(5, queries.Commands.Count);
        Assert.All(queries.Commands, sql => Assert.DoesNotContain("ContentEn", sql, StringComparison.Ordinal));
        Assert.All(queries.Commands, sql => Assert.DoesNotContain("ContentAr", sql, StringComparison.Ordinal));
    }

    [Fact]
    public async Task LargeHistoryPagesUseBoundedMetadataQueries()
    {
        var type = LegalDocumentType.PrivacyPolicy;
        var privacy = LegalDocumentDefinition.All.Single(definition => definition.Type == type).Id;
        var actor = Guid.NewGuid();
        const int versions = 64;
        const int htmlCharacters = 96_000;
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH numbers AS (
                SELECT 1 AS n
                UNION ALL SELECT n + 1 FROM numbers WHERE n < {versions}
            )
            INSERT INTO LegalDocumentVersions
                (Id, LegalDocumentId, VersionNumber, TitleAr, TitleEn, ContentAr, ContentEn, ChangeSummary,
                 CreatedByUserId, PublishedByUserId, EndedByUserId, CreatedOnUtc, PublishedOnUtc,
                 EffectiveFromUtc, EffectiveToUtc, EndReason)
            SELECT NEWID(), {privacy}, n, N'عنوان', 'Synthetic title',
                REPLICATE(CONVERT(nvarchar(max), N'م'), {htmlCharacters}),
                REPLICATE(CONVERT(nvarchar(max), N'a'), {htmlCharacters}), 'Synthetic revision',
                {actor}, {actor}, {actor}, '2026-01-01', '2026-01-01', '2026-01-01', '2026-02-01', 1
            FROM numbers
            """, Ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE LegalDocuments SET LastVersionNumber = {versions} WHERE Id = {privacy}", Ct);

        var queries = new LegalProjectionRecorder();
        await using var custom = Factory();
        await using var factory = custom.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddDbContext<LawyerPlatformDbContext>(options => options.AddInterceptors(queries))));
        using var client = await AdminClientAsync(factory);
        const string path = Admin + "/PrivacyPolicy/versions?status=Archived&pageSize=10&pageNumber=2";

        using var warm = await client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
        queries.Commands.Clear();
        var stopwatch = Stopwatch.StartNew();
        var page = await client.GetFromJsonAsync<System.Text.Json.JsonElement>(path, Ct);
        stopwatch.Stop();
        Assert.Equal(versions, page.GetProperty("totalItems").GetInt32());
        var pageVersions = page.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("versionNumber").GetInt32()).ToArray();
        Assert.Equal(Enumerable.Range(45, 10).Reverse(), pageVersions);
        var commands = queries.Commands.ToArray();
        Assert.Equal(3, commands.Length);
        Assert.All(commands, sql =>
        {
            Assert.DoesNotContain("ContentAr", sql, StringComparison.Ordinal);
            Assert.DoesNotContain("ContentEn", sql, StringComparison.Ordinal);
        });
        Assert.Contains("OFFSET", commands[^1], StringComparison.Ordinal);
        Assert.Contains("FETCH NEXT", commands[^1], StringComparison.Ordinal);
        output.WriteLine($"Warm page GET of 10 out of {versions} historical versions, " +
            $"{htmlCharacters} characters per language: {stopwatch.Elapsed.TotalMilliseconds:F1} ms, {commands.Length} legal SQL reads.");
    }

    private CustomWebApplicationFactory Factory() => new(
        Path.Combine(Path.GetTempPath(), "LawyerPlatformLegalTests", Guid.NewGuid().ToString("N")), fixture.ConnectionString);

    private static async Task<HttpClient> AdminClientAsync(WebApplicationFactory<Program> factory)
    {

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        var firstLogin = !await db.UserAccounts.AnyAsync(account => account.UserName == "superadmin", Ct);
        if (firstLogin)
        {
            await scope.ServiceProvider.GetRequiredService<LawyerPlatform.Application.Abstractions.Seeding.IEnsureSeeding>()
                .SeedDatabaseAsync(Ct);
        }
        var token = firstLogin
            ? await PhaseOneTestHelpers.LoginAndChangeAdminPasswordAsync(client, Ct)
            : await PhaseOneTestHelpers.LoginAndReadTokenAsync(client, "superadmin", "ChangedAdminPassword2", Ct);
        PhaseOneTestHelpers.UseToken(client, token);
        return client;
    }

    private static async Task AssertSeedAsync(LawyerPlatformDbContext db)
    {
        var roots = await db.LegalDocuments.OrderBy(item => item.DocumentType).ToListAsync(Ct);
        Assert.Equal(LegalDocumentDefinition.All.Select(item => item.Id), roots.Select(item => item.Id));
        Assert.All(roots, item =>
        {
            Assert.Equal(0, item.LastVersionNumber);
            Assert.Equal(0, item.Revision);
            Assert.Null(item.CurrentPublishedVersionId);
            Assert.Equal(8, item.RowVersion.Length);
        });
        Assert.Equal(0, await db.Database.SqlQueryRaw<long>(
            "SELECT COUNT_BIG(*) AS [Value] FROM LegalDocumentVersions").SingleAsync(Ct));
    }

    private static async Task RejectSqlAsync(Func<Task<int>> execute, string constraint, string? expectedModuleCode = null)
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() => execute());
        Assert.Contains(constraint, exception.Message, StringComparison.Ordinal);
        var mapped = new LawyerPlatformUniqueConstraintExceptionMapper()
            .TryMap(new DbUpdateException("Controlled SQL constraint test.", exception), out var error);
        Assert.Equal(expectedModuleCode is not null, mapped);
        if (mapped)
        {
            Assert.Equal(expectedModuleCode, error.Code);
        }
    }

    private static Task<HttpResponseMessage> SameTokenUpdateAsync(HttpClient client, AdminLegalDocumentVersionResponse version,
        string title) => client.PutAsJsonAsync(PathFor(version), new
    {
        titleAr = "عنوان", titleEn = title, contentAr = "<p>محتوى</p>", contentEn = "<p>Content</p>",
        changeSummary = "Changes", version.RowVersion
    }, Ct);

    private static async Task<HttpResponseMessage[]> RaceBehindGuardedWriterAsync(LegalSaveGate gate,
        Func<Task<HttpResponseMessage>> first, Func<Task<HttpResponseMessage>> second)
    {
        gate.Arm();
        var writer = first();
        Task<HttpResponseMessage> contender;
        try
        {
            await gate.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
            contender = second();
        }
        finally
        {
            // A second pointer writer now waits on the publication lock before it can reach SaveChanges.
            gate.Release();
        }
        return await Task.WhenAll(writer, contender);
    }

    private static async Task<AdminLegalDocumentVersionResponse> RaceAsync(LegalSaveGate gate,
        Func<Task<HttpResponseMessage>> first, Func<Task<HttpResponseMessage>> second, HttpStatusCode success)
    {
        gate.Arm();
        var responses = await Task.WhenAll(first(), second());
        using var firstResponse = responses[0];
        using var secondResponse = responses[1];
        var winner = Assert.Single(responses, response => response.IsSuccessStatusCode);
        await ConflictAsync(Assert.Single(responses, response => !response.IsSuccessStatusCode));
        return await VersionAsync(winner, success);
    }

    private static async Task ConflictAsync(HttpResponseMessage response)
    {
        var message = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"{response.StatusCode}: {message}");
        Assert.True(message.Contains("LegalDocument.ConcurrencyConflict", StringComparison.Ordinal) ||
            message.Contains("LegalDocument.DraftAlreadyExists", StringComparison.Ordinal));
    }

    private static async Task<PublishedLegalDocumentResponse> GetPublicAsync(HttpClient client, string type, string language)
    {
        using var response = await ReadPublicAsync(client, type, language);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PublishedLegalDocumentResponse>(Ct))!;
    }

    private sealed record StoredVersion(Guid Id, int VersionNumber, DateTime? PublishedOnUtc, DateTime? EffectiveToUtc,
        bool IsDeleted);

    private sealed class LegalSaveGate : SaveChangesInterceptor
    {
        private TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _remaining;

        public TaskCompletionSource Arrived { get; private set; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Arm()
        {
            _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _remaining, 2);
        }

        public void Release()
        {
            Volatile.Write(ref _remaining, 0);
            _release.TrySetResult();
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Volatile.Read(ref _remaining) == 0 || eventData.Context?.ChangeTracker.Entries<LegalDocument>()
                    .Any(entry => entry.State == EntityState.Modified) != true)
            {
                return result;
            }

            Arrived.TrySetResult();
            if (Interlocked.Decrement(ref _remaining) == 0)
            {
                _release.TrySetResult();
            }

            await _release.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            return result;
        }
    }

    private sealed class CommitFault : DbTransactionInterceptor
    {
        public bool FailNextCommit { get; set; }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (FailNextCommit)
            {
                FailNextCommit = false;
                throw new InvalidOperationException("Controlled commit failure.");
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class LegalProjectionRecorder : DbCommandInterceptor
    {
        public ConcurrentQueue<string> Commands { get; } = new();
        public bool FailReads { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("[LegalDocuments]", StringComparison.Ordinal))
            {
                if (FailReads)
                {
                    throw new InvalidOperationException("Controlled authoritative lookup failure.");
                }
                Commands.Enqueue(command.CommandText);
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class ControlledLegalCache : ICacheService
    {
        private readonly ConcurrentDictionary<string, object> _entries = new();
        private int _blockNextRead;
        private int _invalidations;

        public int Invalidations => Volatile.Read(ref _invalidations);
        public bool Unavailable { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ArmReadMiss() => Interlocked.Exchange(ref _blockNextRead, 1);

        public async Task<(bool found, T? value)> TryGetAsync<T>(string key, CancellationToken ct = default)
        {
            if (Unavailable)
            {
                throw new InvalidOperationException("Cache read unavailable.");
            }
            if (Interlocked.Exchange(ref _blockNextRead, 0) == 1)
            {
                Entered.TrySetResult();
                await Continue.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);
                return (false, default);
            }

            return _entries.TryGetValue(key, out var item) && item is T value ? (true, value) : (false, default);
        }

        public Task SetAsync<T>(string key, T value, TimeSpan ttl, IEnumerable<string> tags, CancellationToken ct = default)
        {
            if (Unavailable)
            {
                throw new InvalidOperationException("Cache write unavailable.");
            }
            _entries[key] = value!;
            return Task.CompletedTask;
        }

        public Task InvalidateByTagsAsync(IEnumerable<string> tags, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _invalidations);
            throw new InvalidOperationException("Controlled cache invalidation failure.");
        }

        public Task RemoveAsync(string key, CancellationToken ct = default) => throw new NotSupportedException();
        public Task ClearAllAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }
}
