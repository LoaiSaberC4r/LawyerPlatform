using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Api.Contracts.LegalDocuments;
using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using LawyerPlatform.Application.Abstractions.Consultations;
using LawyerPlatform.Application.Notifications.Email;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Infrastructure.LegalDocuments;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static LawyerPlatform.IntegrationTests.LegalAgreementAcceptanceApiTests;
using static LawyerPlatform.IntegrationTests.LegalDocumentsApiTests;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;

namespace LawyerPlatform.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class LegalAgreementSqlServerGroup : ICollectionFixture<LawyerPlatformSqlServerFixture>
{
    public const string Name = "Legal agreement SQL Server";
}

[Collection(LegalAgreementSqlServerGroup.Name)]
[Trait("Category", "SqlServerIntegration")]
public sealed class LegalAgreementAcceptanceSqlServerTests(LawyerPlatformSqlServerFixture fixture, ITestOutputHelper output)
{
    private const string Hold = "X-Test-Hold-Agreement-Commit";
    private const string Contender = "X-Test-Observe-Agreement-Guard";
    private const string FailCommit = "X-Test-Fail-Agreement-Commit";
    private const string FailSave = "X-Test-Fail-Agreement-Save";
    private static readonly TimeSpan BarrierLimit = TimeSpan.FromSeconds(8);

    [Fact]
    public async Task PublicationAndAllFourBusinessPathsSerializeThroughCommitInBothOrders()
    {
        await using var host = new CustomWebApplicationFactory(Path.Combine(Path.GetTempPath(),
            "AgreementSqlTests", Guid.NewGuid().ToString("N")), fixture.ConnectionString);
        var barriers = new AgreementBarriers();
        await using var factory = WithBarriers(host, barriers);
        using var admin = CreateHttpClient(factory);
        await InitializeAsync(factory, admin);
        var terms = await PublishDocumentAsync(admin, "TermsAndConditions");
        var privacy = await PublishDocumentAsync(admin, "PrivacyPolicy");
        var lawyerId = await ConsultationRequestCreationEndpointsTests.CreateLawyerAsync(
            factory, "agreement-sql-eligible", complete: true, approved: true, accountActive: true);

        var iteration = 0;
        foreach (var operation in Enum.GetValues<RacingOperation>())
        {
            foreach (var publishFirst in new[] { false, true })
            {
                iteration++;
                var versionBefore = terms;
                var path = operation switch
                {
                    RacingOperation.Registration => "/api/v1/auth/clients/register",
                    RacingOperation.Guest => "/api/v1/public/consultation-requests",
                    RacingOperation.ReAcceptance => StatusPath + "/accept",
                    _ => "/api/v1/client/profile"
                };
                var login = $"agreement-race-{iteration}";
                var phone = $"011208700{iteration:D2}";
                using var active = CreateHttpClient(factory);
                Guid? profileId = null;
                object body;
                var method = operation == RacingOperation.ProtectedWrite ? HttpMethod.Put : HttpMethod.Post;
                if (operation == RacingOperation.Registration)
                {
                    body = new { fullName = "SQL registration", userName = login, email = login + "@example.test",
                        phoneNumber = phone, password = ClientPassword, agreements = new[] { terms, privacy } };
                }
                else if (operation == RacingOperation.Guest)
                {
                    body = new { lawyerId, consultationType = "Onsite", fullName = "SQL Guest", phoneNumber = phone,
                        description = "SQL agreement race", agreements = new[] { terms, privacy } };
                }
                else
                {
                    profileId = await SeedLegacyClientAsync(factory.Services, login, phone);
                    UseToken(active, await LoginAndReadTokenAsync(active, login, ClientPassword, Ct));
                    if (operation == RacingOperation.ProtectedWrite)
                    {
                        await ReadAsync<LegalAgreementStatus>(await AcceptAsync(active, [terms, privacy]));
                        var profile = await active.GetFromJsonAsync<JsonElement>("/api/v1/client/profile", Ct);
                        body = new { fullName = "Passed the agreement guard", rowVersion = profile.GetProperty("rowVersion").GetString() };
                    }
                    else
                    {
                        body = new { agreements = new[] { terms, privacy } };
                    }
                }

                var draft = await SaveAsync(admin, await CreateAsync(admin, "TermsAndConditions"), "SQL agreement fixture", "SQL race");
                await using var before = fixture.CreateContext();
                var evidenceBefore = await before.LegalAgreementAcceptances.CountAsync(Ct);
                var outboxBefore = await before.EmailOutboxMessages.CountAsync(Ct);
                var stopwatch = Stopwatch.StartNew();
                var publicationPath = PathFor(draft) + "/publish";
                var publishBody = new { draft.RowVersion };
                var holder = publishFirst
                    ? SendAsync(admin, HttpMethod.Post, publicationPath, publishBody, Hold)
                    : SendAsync(active, method, path, body, Hold);
                var commit = barriers.CommitEntered;
                Task<HttpResponseMessage>? contender = null;
                try
                {
                    await commit.Task.WaitAsync(BarrierLimit, Ct);
                    await AssertLockCompatibilityAsync(publishFirst, "Avokatoo:LegalDocumentPublication:1");
                    contender = publishFirst
                        ? SendAsync(active, method, path, body, Contender)
                        : SendAsync(admin, HttpMethod.Post, publicationPath, publishBody, Contender);
                    await barriers.GuardEntered.Task.WaitAsync(BarrierLimit, Ct);
                }
                finally
                {
                    barriers.ReleaseCommit.TrySetResult();
                }

                var holderResponse = await holder.WaitAsync(BarrierLimit, Ct);
                var contenderResponse = await contender!.WaitAsync(BarrierLimit, Ct);
                await VersionAsync(publishFirst ? holderResponse : contenderResponse);
                var activeResponse = publishFirst ? contenderResponse : holderResponse;
                if (publishFirst)
                {
                    if (operation == RacingOperation.ProtectedWrite)
                    {
                        await AssertAgreementProblemAsync(activeResponse, HttpStatusCode.Forbidden, "AcceptanceRequired");
                    }
                    else
                    {
                        await AssertAgreementProblemAsync(activeResponse, HttpStatusCode.Conflict, "VersionOutdated");
                    }
                }
                else
                {
                    using (activeResponse)
                    {
                        var expected = operation is RacingOperation.Registration or RacingOperation.Guest
                            ? HttpStatusCode.Created : HttpStatusCode.OK;
                        Assert.True(activeResponse.StatusCode == expected, await activeResponse.Content.ReadAsStringAsync(Ct));
                    }
                }

                terms = new(draft.VersionId, "en");
                await using var after = fixture.CreateContext();
                var expectedEvidence = !publishFirst && operation != RacingOperation.ProtectedWrite ? 2 : 0;
                Assert.Equal(evidenceBefore + expectedEvidence, await after.LegalAgreementAcceptances.CountAsync(Ct));
                var expectedOutbox = !publishFirst && operation is RacingOperation.Registration or RacingOperation.Guest ? 1 : 0;
                Assert.Equal(outboxBefore + expectedOutbox, await after.EmailOutboxMessages.CountAsync(Ct));
                if (operation == RacingOperation.Registration)
                {
                    Assert.Equal(!publishFirst, await after.UserAccounts.AnyAsync(item => item.PhoneNumber == phone, Ct));
                }
                else if (operation == RacingOperation.Guest)
                {
                    var requestId = await after.ConsultationRequests.Where(item => item.GuestPhoneNumber == phone)
                        .Select(item => (Guid?)item.Id).SingleOrDefaultAsync(Ct);
                    Assert.Equal(!publishFirst, requestId.HasValue);
                    if (requestId is { } id)
                    {
                        var guest = await ReadAsync<AdminGuestAgreementAcceptances>(await admin.GetAsync(
                            $"/api/v1/admin/consultation-requests/{id:D}/agreement-acceptances", Ct));
                        Assert.Equal(2, guest.Acceptances.Count);
                        Assert.Contains(guest.Acceptances, item => item.VersionId == versionBefore.VersionId);
                    }
                }
                else if (operation == RacingOperation.ProtectedWrite)
                {
                    var fullName = await after.ClientProfiles.Where(item => item.Id == profileId)
                        .Select(item => item.FullName).SingleAsync(Ct);
                    Assert.Equal(publishFirst ? "Legacy agreement client" : "Passed the agreement guard", fullName);
                }

                output.WriteLine($"{operation}, publisher first = {publishFirst}: {stopwatch.ElapsedMilliseconds} ms total, " +
                    $"{barriers.ContenderElapsedMilliseconds:F1} ms awaiting the contender's guard");
                barriers.Reset();
            }
        }

        var firstId = await SeedLegacyClientAsync(factory.Services, "agreement-concurrent-a", "01120870101");
        await SeedLegacyClientAsync(factory.Services, "agreement-concurrent-b", "01120870102");
        using var first = CreateHttpClient(factory);
        using var retry = CreateHttpClient(factory);
        using var separate = CreateHttpClient(factory);
        var token = await LoginAndReadTokenAsync(first, "agreement-concurrent-a", ClientPassword, Ct);
        UseToken(first, token);
        UseToken(retry, token);
        UseToken(separate, await LoginAndReadTokenAsync(separate, "agreement-concurrent-b", ClientPassword, Ct));

        var acceptance = new { agreements = new[] { terms, privacy } };
        var held = SendAsync(first, HttpMethod.Post, StatusPath + "/accept", acceptance, Hold);
        Task<HttpResponseMessage>? repeated = null;
        try
        {
            await barriers.CommitEntered.Task.WaitAsync(BarrierLimit, Ct);
            repeated = SendAsync(retry, HttpMethod.Post, StatusPath + "/accept", acceptance, Contender);
            await barriers.GuardEntered.Task.WaitAsync(BarrierLimit, Ct);
            // A second account completes while the first still owns its exclusive account lock.
            Assert.True((await ReadAsync<LegalAgreementStatus>(
                await AcceptAsync(separate, [terms, privacy]).WaitAsync(BarrierLimit, Ct))).IsAcceptanceComplete);
        }
        finally
        {
            barriers.ReleaseCommit.TrySetResult();
        }
        Assert.True((await ReadAsync<LegalAgreementStatus>(await held.WaitAsync(BarrierLimit, Ct))).IsAcceptanceComplete);
        Assert.True((await ReadAsync<LegalAgreementStatus>(await repeated!.WaitAsync(BarrierLimit, Ct))).IsAcceptanceComplete);
        await using var final = fixture.CreateContext();
        var accountId = await final.ClientProfiles.Where(item => item.Id == firstId).Select(item => item.UserAccountId).SingleAsync(Ct);
        var rows = await final.LegalAgreementAcceptances.Where(item => item.UserAccountId == accountId).ToListAsync(Ct);
        Assert.Equal(2, rows.Count);
        Assert.Single(rows.Select(item => item.CorrelationId).Distinct());
        Assert.Single(rows.Select(item => item.AcceptedOnUtc).Distinct());
    }

    [Fact]
    public async Task UpgradePreservesExistingDataAndSqlGuardsRejectInvalidEvidence()
    {
        const string previousMigration = "20261209164234_AddLegalDocumentsManagement";
        var connection = new SqlConnectionStringBuilder(fixture.ConnectionString)
        {
            InitialCatalog = $"LawyerPlatformAgreementUpgrade_{Guid.NewGuid():N}",
            MultipleActiveResultSets = true
        }.ConnectionString;
        await using var db = new LawyerPlatformDbContext(new DbContextOptionsBuilder<LawyerPlatformDbContext>()
            .UseSqlServer(connection).Options);
        try
        {
            // The fixture builders use the current EF model, including the new document columns.
            await db.Database.MigrateAsync(Ct);
            AgreementTestData.PublishFixtureVersions(db);
            await using var host = new CustomWebApplicationFactory(Path.Combine(Path.GetTempPath(),
                "AgreementUpgradeTests", Guid.NewGuid().ToString("N")), connection);
            await using var factory = WithBarriers(host, new AgreementBarriers(), new TestReferences());
            using var admin = CreateHttpClient(factory);
            await InitializeAsync(factory, admin);
            var profileId = await SeedLegacyClientAsync(factory.Services, "agreement-upgrade", "01120930001");
            var lawyerId = await ConsultationRequestCreationEndpointsTests.CreateLawyerAsync(factory, "agreement-upgrade-lawyer",
                complete: true, approved: true, accountActive: true);
            var legacyGuest = ConsultationRequest.CreateForGuest("AV-222222", "Legacy Guest", "01120930002",
                null, lawyerId, ConsultationType.Onsite, null, "Legacy Guest remains trackable", null, DateTime.UtcNow).Value;
            db.ConsultationRequests.Add(legacyGuest);
            await db.SaveChangesAsync(Ct);
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var scopedDb = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
                var profile = await scopedDb.ClientProfiles.Include(item => item.UserAccount).SingleAsync(item => item.Id == profileId, Ct);
                await scope.ServiceProvider.GetRequiredService<EmailNotificationCoordinator>()
                    .QueueClientRegistrationWelcomeAsync(profile, Ct);
                await scopedDb.SaveChangesAsync(Ct);
            }

            var permissionCount = await db.Permissions.CountAsync(Ct);
            var outboxBefore = await db.EmailOutboxMessages.CountAsync(Ct);
            await db.GetService<IMigrator>().MigrateAsync(previousMigration, Ct);
            await db.Database.MigrateAsync(Ct);
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.True(await db.ClientProfiles.AnyAsync(item => item.Id == profileId, Ct));
            Assert.True(await db.ConsultationRequests.AnyAsync(item => item.Id == legacyGuest.Id, Ct));
            Assert.Equal(outboxBefore, await db.EmailOutboxMessages.CountAsync(Ct));
            Assert.Equal(permissionCount, await db.Permissions.CountAsync(Ct));
            Assert.Equal(3, await db.LegalDocumentVersions.CountAsync(item => item.PublishedOnUtc != null, Ct));
            Assert.Equal(0, await db.LegalAgreementAcceptances.CountAsync(Ct));
            await db.Database.OpenConnectionAsync(Ct);
            output.WriteLine($"SQL Server engine version: {db.Database.GetDbConnection().ServerVersion}");
            await db.Database.CloseConnectionAsync();

            var evidencePath = $"/api/v1/admin/consultation-requests/{legacyGuest.Id:D}/agreement-acceptances";
            var legacy = await ReadAsync<AdminGuestAgreementAcceptances>(await admin.GetAsync(evidencePath, Ct));
            Assert.Empty(legacy.Acceptances);
            using var guest = CreateHttpClient(factory);
            using var track = await guest.PostAsJsonAsync("/api/v1/public/consultation-requests/track",
                new { referenceNumber = legacyGuest.ReferenceNumber, phoneNumber = legacyGuest.GuestPhoneNumber }, Ct);
            Assert.Equal(HttpStatusCode.OK, track.StatusCode);
            const string guestPath = "/api/v1/public/consultation-requests";
            var body = new { lawyerId, consultationType = "Onsite", fullName = "New SQL Guest", phoneNumber = legacyGuest.GuestPhoneNumber,
                description = "Evidence follows the winning request", agreements = AgreementTestData.Client };

            using var created = await guest.PostAsJsonAsync(guestPath, body, Ct);
            Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
            var payload = await created.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal("AV-333333", payload.GetProperty("referenceNumber").GetString());
            var winningId = payload.GetProperty("id").GetGuid();
            Assert.Equal(2, await db.LegalAgreementAcceptances.CountAsync(item => item.ConsultationRequestId == winningId, Ct));

            using var exhausted = await guest.PostAsJsonAsync(guestPath, body, Ct);
            Assert.Equal(HttpStatusCode.Conflict, exhausted.StatusCode);
            Assert.Equal(2, await db.ConsultationRequests.CountAsync(Ct));
            Assert.Equal(2, await db.LegalAgreementAcceptances.CountAsync(Ct));
            Assert.Equal(outboxBefore + 1, await db.EmailOutboxMessages.CountAsync(Ct));

            factory.Services.GetRequiredService<TestReferences>().UseFreshCandidates = true;
            foreach (var header in new[] { FailSave, FailCommit })
            {
                using var failedGuest = await SendAsync(guest, HttpMethod.Post, guestPath, body, header);
                Assert.Equal(HttpStatusCode.InternalServerError, failedGuest.StatusCode);
                var account = new { fullName = "Rollback SQL Client", userName = "agreement-rollback",
                    email = "agreement-rollback@example.test", phoneNumber = "01120930003",
                    password = ClientPassword, agreements = AgreementTestData.Client };
                using var failedRegistration = await SendAsync(guest, HttpMethod.Post, "/api/v1/auth/clients/register", account, header);
                Assert.Equal(HttpStatusCode.InternalServerError, failedRegistration.StatusCode);
            }
            Assert.False(await db.UserAccounts.AnyAsync(item => item.PhoneNumber == "01120930003", Ct));
            Assert.Equal(2, await db.ConsultationRequests.CountAsync(Ct));
            Assert.Equal(2, await db.LegalAgreementAcceptances.CountAsync(Ct));
            Assert.Equal(outboxBefore + 1, await db.EmailOutboxMessages.CountAsync(Ct));

            var accountId = await db.ClientProfiles.Where(item => item.Id == profileId).Select(item => item.UserAccountId).SingleAsync(Ct);
            var terms = AgreementTestData.Client[0].VersionId;
            var duplicate = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO LegalAgreementAcceptances
                    (Id, ConsultationRequestId, LegalDocumentVersionId, ActorType, AcceptanceSource, Language, AcceptedOnUtc, CorrelationId)
                VALUES (NEWID(), {winningId}, {terms}, 1, 2, 'en', SYSUTCDATETIME(), 'fixture')
                """, Ct));
            Assert.Contains("UX_LegalAgreementAcceptances_GuestRequest_Version", duplicate.Message, StringComparison.Ordinal);

            async Task RejectInsertAsync(Guid? userId, Guid versionId, int source, string lang, string constraint)
            {
                var rejected = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO LegalAgreementAcceptances
                        (Id, UserAccountId, LegalDocumentVersionId, ActorType, AcceptanceSource, Language, AcceptedOnUtc, CorrelationId)
                    VALUES (NEWID(), {userId}, {versionId}, 2, {source}, {lang}, SYSUTCDATETIME(), 'fixture')
                    """, Ct));
                Assert.Contains(constraint, rejected.Message, StringComparison.Ordinal);
            }

            await RejectInsertAsync(null, terms, 1, "ar", "CK_LegalAgreementAcceptances_Owner");
            await RejectInsertAsync(accountId, terms, 2, "ar", "CK_LegalAgreementAcceptances_Owner");
            await RejectInsertAsync(accountId, terms, 1, "AR", "CK_LegalAgreementAcceptances_Language");
            await RejectInsertAsync(accountId, Guid.Empty, 1, "ar", "CK_LegalAgreementAcceptances_Guids");
            await RejectInsertAsync(accountId, Guid.NewGuid(), 1, "ar", "FK_LegalAgreementAcceptances_LegalDocumentVersions");
            var deletion = await Assert.ThrowsAsync<SqlException>(() =>
                db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM ConsultationRequests WHERE Id = {winningId}", Ct));
            Assert.Contains("FK_LegalAgreementAcceptances_ConsultationRequests", deletion.Message, StringComparison.Ordinal);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(Ct);
        }
    }

    [Fact]
    public async Task GuardTimesOutAndHonorsCancellationWithoutLeakingTransactionLocks()
    {
        await using var first = fixture.CreateContext();
        await using var second = fixture.CreateContext();
        var firstGuard = new LegalAgreementPublicationGuard(first,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<LegalAgreementPublicationGuard>.Instance);
        var secondGuard = new LegalAgreementPublicationGuard(second,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<LegalAgreementPublicationGuard>.Instance);
        Assert.Equal("LegalAgreement.TemporarilyUnavailable",
            (await firstGuard.AcquireExclusiveAsync(LegalDocumentType.RefundPolicy, Ct))?.Code);
        await using var held = await first.Database.BeginTransactionAsync(Ct);
        Assert.Null(await firstGuard.AcquireExclusiveAsync(LegalDocumentType.RefundPolicy, Ct));
        await using var waiting = await second.Database.BeginTransactionAsync(Ct);
        var elapsed = Stopwatch.StartNew();
        Assert.Equal("LegalAgreement.TemporarilyUnavailable", (await secondGuard.AcquireSharedAsync(
            [LegalDocumentType.RefundPolicy], Ct))?.Code);
        output.WriteLine($"A contended publication lock timed out after {elapsed.ElapsedMilliseconds} ms.");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cancellation.CancelAfter(TimeSpan.FromMilliseconds(250));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => secondGuard.AcquireSharedAsync(
            [LegalDocumentType.RefundPolicy], cancellation.Token));
        await waiting.RollbackAsync(Ct);
        await held.RollbackAsync(Ct);
        await using var retry = await second.Database.BeginTransactionAsync(Ct);
        Assert.Null(await secondGuard.AcquireExclusiveAsync(LegalDocumentType.RefundPolicy, Ct));
    }

    private async Task AssertLockCompatibilityAsync(bool publishFirst, string resource)
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT APPLOCK_TEST('public', @resource, 'Shared', 'Session'),
                   APPLOCK_TEST('public', @resource, 'Exclusive', 'Session')
            """;
        command.Parameters.AddWithValue("@resource", resource);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal(publishFirst ? 0 : 1, reader.GetInt32(0));
        Assert.Equal(0, reader.GetInt32(1));
    }

    private static WebApplicationFactory<Program> WithBarriers(CustomWebApplicationFactory host, AgreementBarriers barriers,
        TestReferences? references = null) =>
        host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(barriers);
            services.AddSingleton<CommitObserver>();
            services.AddSingleton<SaveFault>();
            if (references is not null)
            {
                services.AddSingleton(references);
                services.Replace(ServiceDescriptor.Singleton<IConsultationReferenceNumberGenerator>(references));
            }
            services.AddScoped<LegalAgreementPublicationGuard>();
            services.Replace(ServiceDescriptor.Scoped<ILegalAgreementPublicationGuard, GuardObserver>());
            services.ConfigureDbContext<LawyerPlatformDbContext>((provider, options) =>
                options.AddInterceptors(provider.GetRequiredService<CommitObserver>(), provider.GetRequiredService<SaveFault>()));
        }));

    private static async Task InitializeAsync(WebApplicationFactory<Program> factory, HttpClient admin)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<LawyerPlatform.Application.Abstractions.Seeding.IEnsureSeeding>()
            .SeedDatabaseAsync(Ct);
        UseToken(admin, await LoginAndChangeAdminPasswordAsync(admin, Ct));
    }

    private static HttpClient CreateHttpClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object body, string header)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        request.Headers.Add(header, "true");
        return await client.SendAsync(request, Ct);
    }

    private enum RacingOperation
    {
        Registration,
        Guest,
        ReAcceptance,
        ProtectedWrite
    }

    private sealed class AgreementBarriers
    {
        public TaskCompletionSource CommitEntered { get; private set; } = NewSignal();
        public TaskCompletionSource GuardEntered { get; private set; } = NewSignal();
        public TaskCompletionSource ReleaseCommit { get; private set; } = NewSignal();
        public double ContenderElapsedMilliseconds { get; set; }

        public void Reset()
        {
            CommitEntered = NewSignal();
            GuardEntered = NewSignal();
            ReleaseCommit = NewSignal();
        }

        private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class CommitObserver(IHttpContextAccessor accessor, AgreementBarriers barriers) : DbTransactionInterceptor
    {
        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (accessor.HttpContext?.Request.Headers.ContainsKey(FailCommit) == true)
            {
                throw new InvalidOperationException("Controlled pre-commit failure.");
            }
            if (accessor.HttpContext?.Request.Headers.ContainsKey(Hold) == true)
            {
                barriers.CommitEntered.TrySetResult();
                await barriers.ReleaseCommit.Task.WaitAsync(BarrierLimit, cancellationToken);
            }
            return result;
        }
    }

    private sealed class GuardObserver(LegalAgreementPublicationGuard guard, IHttpContextAccessor accessor, AgreementBarriers barriers)
        : ILegalAgreementPublicationGuard
    {
        public Task<Error?> AcquireSharedAsync(IReadOnlyList<LegalDocumentType> types, CancellationToken cancellationToken) =>
            ObserveAsync(() => guard.AcquireSharedAsync(types, cancellationToken));

        public Task<Error?> AcquireExclusiveAsync(LegalDocumentType type, CancellationToken cancellationToken) =>
            ObserveAsync(() => guard.AcquireExclusiveAsync(type, cancellationToken));

        public Task<Error?> AcquireAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
            guard.AcquireAccountAsync(accountId, cancellationToken);

        private async Task<Error?> ObserveAsync(Func<Task<Error?>> action)
        {
            var observe = accessor.HttpContext?.Request.Headers.ContainsKey(Contender) == true;
            var stopwatch = Stopwatch.StartNew();
            if (observe)
            {
                barriers.GuardEntered.TrySetResult();
            }
            var result = await action();
            if (observe)
            {
                barriers.ContenderElapsedMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
            }
            return result;
        }
    }

    private sealed class SaveFault(IHttpContextAccessor accessor) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (accessor.HttpContext?.Request.Headers.ContainsKey(FailSave) == true &&
                eventData.Context?.ChangeTracker.Entries<LegalAgreementAcceptance>().Any(item => item.State == EntityState.Added) == true)
            {
                throw new InvalidOperationException("Controlled evidence-save failure.");
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class TestReferences : IConsultationReferenceNumberGenerator
    {
        private int _attempt;
        public bool UseFreshCandidates { get; set; }

        public string Generate() => Interlocked.Increment(ref _attempt) switch
        {
            1 => "AV-222222",
            _ when UseFreshCandidates => $"AV-44444{(char)('A' + _attempt)}",
            _ => "AV-333333"
        };
    }
}
