using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlock.Application.Abstraction.Encryption;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;

namespace LawyerPlatform.IntegrationTests;

[Trait("Category", "SqlServerIntegration")]
public sealed class LifecycleConcurrencySqlServerTests(LawyerPlatformSqlServerFixture fixture) : IClassFixture<LawyerPlatformSqlServerFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExclusiveDeactivationPrecedesGuestSubmissionAndRegisteredSubmissionPrecedesClientDeactivation()
    {
        await using var host = new CustomWebApplicationFactory(Path.Combine(Path.GetTempPath(), "LifecycleRace",
            Guid.NewGuid().ToString("N")), fixture.ConnectionString);
        await host.SeedDatabaseAsync(Ct);
        await using var db = fixture.CreateContext();
        AgreementTestData.PublishFixtureVersions(db);
        const string name = "race.lawyer";
        var id = await ConsultationRequestCreationEndpointsTests.CreateLawyerAsync(host, name, true, true, true);
        var profile = await db.LawyerProfiles.Include(p => p.UserAccount).SingleAsync(p => p.Id == id, Ct);
        await using var scope = host.Services.CreateAsyncScope();
        var hash = await scope.ServiceProvider.GetRequiredService<IPasswordService>().HashAsync(LawyerPassword, Ct);
        Assert.True(profile.UserAccount.ChangePassword(hash, DateTime.UtcNow).IsSuccess);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var gate = new PauseBeforeSave();
        await using var factory = host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.ConfigureDbContext<LawyerPlatformDbContext>(options => options.AddInterceptors(gate))));
        var options = new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") };
        using var lawyer = factory.CreateClient(options);
        using var guest = factory.CreateClient(options);
        using var client = factory.CreateClient(options);
        var commands = factory.Services.GetRequiredService<TestDbCommandCounter>();
        var clientId = await RegisterClientAsync(client, "race.client", "race.client@example.test", "01050000118", "Client", Ct);
        UseToken(client, await LoginAndReadTokenAsync(client, "race.client", ClientPassword, Ct));
        UseToken(lawyer, await LoginAndReadTokenAsync(lawyer, name, LawyerPassword, Ct));
        const string deactivate = "/api/v1/account/deactivate";
        var details = "/api/v1/public/lawyers/" + id;
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync(details, Ct)).StatusCode);

        gate.Arm();
        var disable = lawyer.PostAsync(deactivate, null, Ct);
        var submission = await CompeteAsync(() => guest.PostAsJsonAsync("/api/v1/public/consultation-requests", new
        {
            agreements = AgreementTestData.Client, lawyerId = id, consultationType = "Onsite", fullName = "Guest",
            phoneNumber = "01012345678", description = "Guest race"
        }, Ct), "[LawyerProfiles] WITH (HOLDLOCK)");
        Assert.Equal(HttpStatusCode.NoContent, (await disable).StatusCode);
        await AssertProblemCodeAsync(submission, "ConsultationRequest.LawyerUnavailable", Ct);
        Assert.False(await db.ConsultationRequests.AnyAsync(r => r.LawyerProfileId == id, Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync(details, Ct)).StatusCode);
        var search = await GetJsonAsync(guest, "/api/v1/public/lawyers", Ct);
        Assert.Empty(search.GetProperty("items").EnumerateArray());

        using var login = await LoginAsync(lawyer, name, LawyerPassword, Ct);
        var limited = await login.Content.ReadFromJsonAsync<JsonElement>(Ct);
        UseToken(lawyer, limited.GetProperty("managementToken").GetString()!);
        Assert.Equal(HttpStatusCode.NoContent, (await lawyer.PostAsync("/api/v1/account/reactivate", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync(details, Ct)).StatusCode);
        Assert.True(await db.LawyerProfiles.AnyAsync(p => p.Id == id && p.ApprovalStatus == LawyerApprovalStatus.Approved, Ct));

        gate.Arm();
        var create = client.PostAsJsonAsync("/api/v1/client/consultation-requests", new
        {
            lawyerId = id, consultationType = "Onsite", description = "Registered race"
        }, Ct);
        var blocked = await CompeteAsync(() => client.PostAsync(deactivate, null, Ct), "[ClientProfiles] WITH (XLOCK");
        Assert.Equal(HttpStatusCode.Created, (await create).StatusCode);
        await AssertProblemCodeAsync(blocked, "AccountLifecycle.OpenConsultationsExist", Ct);
        Assert.True(await db.ConsultationRequests.AnyAsync(r => r.LawyerProfileId == id &&
            r.ClientProfileId == clientId.ClientProfileId && r.Status == ConsultationRequestStatus.New, Ct));
        Assert.True(await db.UserAccounts.AnyAsync(a => a.Id == clientId.UserAccountId && a.Status == AccountStatus.Active, Ct));

        async Task<HttpResponseMessage> CompeteAsync(Func<Task<HttpResponseMessage>> start, string query)
        {
            await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            commands.Reset();
            Task<HttpResponseMessage> competing;
            try
            {
                competing = start();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                while (!commands.Commands.Any(sql => sql.Contains(query, StringComparison.Ordinal)))
                    await Task.Delay(10, timeout.Token);
                Assert.False(competing.IsCompleted);
            }
            finally
            {
                gate.Release.TrySetResult();
            }
            return await competing;
        }
    }

    private sealed class PauseBeforeSave : SaveChangesInterceptor
    {
        private int _armed;
        public TaskCompletionSource Entered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Arm()
        {
            Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref _armed, 1);
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
            return result;
        }
    }
}
