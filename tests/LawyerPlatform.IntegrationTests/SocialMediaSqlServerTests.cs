using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LawyerPlatform.Application.Features.SocialMedia;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.SocialMedia;
using LawyerPlatform.Infrastructure;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;
using static LawyerPlatform.IntegrationTests.SocialMediaApiTests;

namespace LawyerPlatform.IntegrationTests;

[Trait("Category", "SqlServerIntegration")]
public sealed class SocialMediaSqlServerTests : IAsyncLifetime
{
    // Each scenario gets a freshly migrated database, including the intentional audit constraint failure.
    private readonly LawyerPlatformSqlServerFixture fixture = new();
    public ValueTask InitializeAsync() => fixture.InitializeAsync();
    public ValueTask DisposeAsync() => fixture.DisposeAsync();

    [Fact]
    public async Task MigrationAndUpdatesKeepPublicReadsFreshAndAuditOnlySafeChanges()
    {
        await using var db = fixture.CreateContext();
        Assert.False(db.Database.HasPendingModelChanges());
        var seed = await db.SocialMediaLinks.AsNoTracking().OrderBy(link => link.DisplayOrder).ToListAsync(Ct);
        Assert.Equal(Enumerable.Range(1, 9), seed.Select(link => link.DisplayOrder));
        Assert.Equal(9, seed.Select(link => link.Id).Distinct().Count());
        Assert.All(seed, link =>
        {
            Assert.Equal((int)link.Platform, link.DisplayOrder);
            Assert.Equal(SocialMediaLink.CreateFixed(link.Platform, link.CreatedOnUtc).Value.Id, link.Id);
            Assert.False(link.IsActive);
            Assert.Null(link.Url);
            Assert.Null(link.ModifiedOnUtc);
            Assert.Equal(8, link.RowVersion.Length);
        });
        foreach (var sql in new[]
        {
            "UPDATE SocialMediaLinks SET DisplayOrder = 0 WHERE Platform = 1",
            "UPDATE SocialMediaLinks SET DisplayOrder = 2 WHERE Platform = 1",
            "UPDATE SocialMediaLinks SET Platform = 10 WHERE Platform = 1",
            "UPDATE SocialMediaLinks SET Platform = 2 WHERE Platform = 1",
            "UPDATE SocialMediaLinks SET IsActive = 1 WHERE Platform = 1",
            "UPDATE SocialMediaLinks SET IsActive = 1, Url = '   ' WHERE Platform = 1"
        })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, Ct));
            Assert.True(error.Number is 547 or 2601 or 2627);
        }

        await using var host = Host();
        await using var otherHost = Host();
        using var admin = await AdminAsync(host);
        using var guest = CreateClient(otherHost);
        var counter = host.Services.GetRequiredService<TestDbCommandCounter>();
        counter.Reset();
        var links = await ReadAsync(admin);
        Assert.Single(counter.Commands, c => c.Contains("[SocialMediaLinks]", StringComparison.Ordinal));
        Assert.Equal(Enum.GetNames<SocialMediaPlatform>(), links.Select(link => link.Platform));
        Assert.Equal(Enumerable.Range(1, 9), links.Select(link => link.DisplayOrder));
        Assert.All(links, link => Assert.Equal(8, Convert.FromBase64String(link.RowVersion).Length));
        var publicCounter = otherHost.Services.GetRequiredService<TestDbCommandCounter>();
        publicCounter.Reset();
        Assert.Empty(await PublicAsync(guest));
        var projection = Assert.Single(publicCounter.Commands, c => c.Contains("[SocialMediaLinks]", StringComparison.Ordinal));
        Assert.DoesNotContain("[RowVersion]", projection);
        Assert.DoesNotContain("[Id]", projection);

        const string url = "http://unrelated.example/secret-path?token=private-value#private-fragment";
        var youtube = links[2];
        await CheckAsync(await UpdateAsync(admin, youtube, $"  {url} ", true), HttpStatusCode.NoContent);
        await host.Services.SynchronizePermissionCatalogAsync(Ct);
        var visible = Assert.Single(await PublicAsync(guest));
        Assert.Equal(["displayOrder", "platform", "url"], visible.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("YouTube", visible.GetProperty("platform").GetString());
        Assert.Equal(3, visible.GetProperty("displayOrder").GetInt32());
        Assert.Equal(url, visible.GetProperty("url").GetString());
        var active = (await ReadAsync(admin))[2];
        Assert.NotEqual(youtube.RowVersion, active.RowVersion);
        await CheckAsync(await UpdateAsync(admin, youtube, url, true), HttpStatusCode.Conflict, "SocialMedia.ConcurrencyConflict");
        await CheckAsync(await UpdateAsync(admin, active, url + " ", true), HttpStatusCode.NoContent);
        Assert.Equal(active, (await ReadAsync(admin))[2]);

        await CheckAsync(await UpdateAsync(admin, active, url, false), HttpStatusCode.NoContent);
        Assert.Empty(await PublicAsync(guest));
        var hidden = (await ReadAsync(admin))[2];
        Assert.Equal(url, hidden.Url);
        Assert.False(hidden.IsActive);
        Assert.Equal(3, hidden.DisplayOrder);
        await CheckAsync(await UpdateAsync(admin, hidden, hidden.Url, true), HttpStatusCode.NoContent);
        var again = (await ReadAsync(admin))[2];
        await CheckAsync(await UpdateAsync(admin, again, null, false), HttpStatusCode.NoContent);
        Assert.Null((await ReadAsync(admin))[2].Url);
        Assert.Empty(await PublicAsync(guest));
        var logs = await db.AdministrativeAuditLogs.Where(log => log.Action.StartsWith("SocialMedia.")).ToListAsync(Ct);
        Assert.Equal(["SocialMedia.Activated", "SocialMedia.Deactivated", "SocialMedia.Updated", "SocialMedia.Updated"],
            logs.Select(log => log.Action).Order(StringComparer.Ordinal));
        Assert.All(logs, log =>
        {
            Assert.Equal("SocialMediaLink", log.EntityType);
            Assert.Equal(youtube.Id.ToString(), log.EntityId);
            Assert.False(string.IsNullOrWhiteSpace(log.CorrelationId));
            foreach (var payload in new[] { log.OldValues!, log.NewValues! })
            {
                using var data = JsonDocument.Parse(payload);
                Assert.Equal("YouTube", data.RootElement.GetProperty("platform").GetString());
                Assert.All(data.RootElement.EnumerateObject(), field =>
                    Assert.True(field.Name is "platform" or "isActive" or "urlConfigured" or "urlChanged"));
                Assert.DoesNotContain("private", payload);
                Assert.DoesNotContain("secret", payload);
                Assert.DoesNotContain("example", payload);
            }
        });
    }

    [Fact]
    public async Task SwapsAndFullPermutationsCheckEveryTokenAndRollbackWithAudit()
    {
        await using var host = Host();
        using var admin = await AdminAsync(host);
        using var guest = CreateClient(host);
        var original = await ReadAsync(admin);
        foreach (var item in new[] { original[0], original[6] })
            await CheckAsync(await UpdateAsync(admin, item, $"https://example.org/{item.Platform}", true), HttpStatusCode.NoContent);

        var links = await ReadAsync(admin);
        var target = Swap(links);
        target[6] = original[6]; // stale, even though its position is unchanged
        await CheckAsync(await ReorderAsync(admin, target), HttpStatusCode.Conflict, "SocialMedia.ConcurrencyConflict");
        Assert.Equal(links, await ReadAsync(admin));
        await CheckAsync(await ReorderAsync(admin, Swap(links)), HttpStatusCode.NoContent);
        var swapped = await ReadAsync(admin);
        Assert.Equal(links[0].Id, swapped[1].Id);
        Assert.Equal(links[1].Id, swapped[0].Id);
        Assert.NotEqual(links[0].RowVersion, swapped[1].RowVersion);
        Assert.Equal(links.Skip(2), swapped.Skip(2));
        await CheckAsync(await ReorderAsync(admin, swapped.Reverse()), HttpStatusCode.NoContent);
        Assert.Equal(swapped, await ReadAsync(admin));
        await CheckAsync(await ReorderAsync(admin, Rotate(swapped)), HttpStatusCode.NoContent);
        var rotated = await ReadAsync(admin);
        Assert.Equal(Enumerable.Range(1, 9), rotated.Select(link => link.DisplayOrder));
        Assert.Equal(Rotate(swapped).OrderBy(link => link.DisplayOrder).Select(link => link.Id), rotated.Select(link => link.Id));
        Assert.Equal([3, 8], (await PublicAsync(guest)).Select(item => item.GetProperty("displayOrder").GetInt32()));

        await using var db = fixture.CreateContext();
        Assert.All(await db.SocialMediaLinks.AsNoTracking().ToListAsync(Ct), link => Assert.NotNull(link.ModifiedOnUtc));
        var audit = await db.AdministrativeAuditLogs.Where(log => log.Action == "SocialMedia.Reordered").ToListAsync(Ct);
        Assert.Equal(2, audit.Count);
        Assert.All(audit, log =>
        {
            Assert.Equal("SocialMediaLinks", log.EntityType);
            Assert.Equal("23070000-0000-4000-8000-000000000000", log.EntityId);
            foreach (var payload in new[] { log.OldValues!, log.NewValues! })
            {
                using var data = JsonDocument.Parse(payload);
                var items = data.RootElement.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(Enumerable.Range(1, 9), items.Select(item => item.GetProperty("displayOrder").GetInt32()));
                Assert.Equal(9, items.Select(item => item.GetProperty("platform").GetString()).Distinct().Count());
            }
        });

        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE AdministrativeAuditLogs WITH NOCHECK ADD CONSTRAINT CK_Test_AuditFailure
            CHECK ([Action] NOT LIKE 'SocialMedia.%')
            """, Ct);
        await CheckAsync(await ReorderAsync(admin, Swap(rotated)), HttpStatusCode.InternalServerError);
        await CheckAsync(await UpdateAsync(admin, rotated[0], "https://secret.example", true), HttpStatusCode.InternalServerError);
        Assert.Equal(rotated, await ReadAsync(admin));
        Assert.Equal(4, await db.AdministrativeAuditLogs.CountAsync(log => log.Action.StartsWith("SocialMedia."), Ct));
    }

    [Fact]
    public async Task ConcurrentReordersSerializeAndReadersSeeOnlyACompleteOrder()
    {
        await using var host = Host();
        using var admin = await AdminAsync(host);
        var links = await ReadAsync(admin);
        var gate = new AuditGate();
        await using var other = GatedHost(host, gate);
        using var writer = Writer(other, admin);
        var first = ReorderAsync(writer, Rotate(links));
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        var counter = host.Services.GetRequiredService<TestDbCommandCounter>();
        counter.Reset();
        var competing = ReorderAsync(admin, Swap(links));
        var reader = ReadAsync(admin);
        try
        {
            // Both requests must reach SQL before the first transaction is allowed to commit.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (counter.Commands.Count(c => c.Contains("[SocialMediaLinks]", StringComparison.Ordinal)) < 2)
                await Task.Delay(10, timeout.Token);
            Assert.False(competing.IsCompleted);
        }
        finally
        {
            gate.Release.TrySetResult();
        }
        await CheckAsync(await first, HttpStatusCode.NoContent);
        await CheckAsync(await competing, HttpStatusCode.Conflict, "SocialMedia.ConcurrencyConflict");
        var final = await ReadAsync(admin);
        Assert.Equal(Rotate(links).OrderBy(x => x.DisplayOrder).Select(x => x.Id), final.Select(x => x.Id));
        var seen = await reader;
        Assert.True(seen.SequenceEqual(links) || seen.SequenceEqual(final));
        await using var db = fixture.CreateContext();
        Assert.Single(await db.AdministrativeAuditLogs.Where(log => log.Action.StartsWith("SocialMedia.")).ToListAsync(Ct));
    }

    [Fact]
    public async Task ATrackedUpdateLoadedBeforeReorderLosesAtSaveWithoutLeavingAnAudit()
    {
        await using var host = Host();
        using var admin = await AdminAsync(host);
        var links = await ReadAsync(admin);
        var gate = new AuditGate();
        await using var other = GatedHost(host, gate);
        using var writer = Writer(other, admin);
        var update = UpdateAsync(writer, links[0], "https://example.org", true);
        await gate.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
        try
        {
            await CheckAsync(await ReorderAsync(admin, Swap(links)), HttpStatusCode.NoContent);
        }
        finally
        {
            gate.Release.TrySetResult();
        }
        await CheckAsync(await update, HttpStatusCode.Conflict, "SocialMedia.ConcurrencyConflict");
        Assert.Null((await ReadAsync(admin))[1].Url);
        await using var db = fixture.CreateContext();
        Assert.Equal("SocialMedia.Reordered", Assert.Single(await db.AdministrativeAuditLogs
            .Where(log => log.Action.StartsWith("SocialMedia.")).ToListAsync(Ct)).Action);
    }

    private CustomWebApplicationFactory Host() => new(
        Path.Combine(Path.GetTempPath(), "SocialMediaTests", Guid.NewGuid().ToString("N")), fixture.ConnectionString);

    private static async Task<HttpClient> AdminAsync(CustomWebApplicationFactory host)
    {
        var client = CreateClient(host);
        await host.SeedDatabaseAsync(Ct);
        UseToken(client, await LoginAndChangeAdminPasswordAsync(client, Ct));
        return client;
    }

    private static async Task<JsonElement[]> PublicAsync(HttpClient client)
    {
        using var response = await client.GetAsync(Public, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return (await response.Content.ReadFromJsonAsync<JsonElement[]>(Ct))!;
    }

    private static AdminSocialMediaLinkResponse[] Swap(AdminSocialMediaLinkResponse[] links)
        => [links[0] with { DisplayOrder = 2 }, links[1] with { DisplayOrder = 1 }, .. links.Skip(2)];

    private static IEnumerable<AdminSocialMediaLinkResponse> Rotate(AdminSocialMediaLinkResponse[] links) =>
        links.Select(link => link with { DisplayOrder = link.DisplayOrder % 9 + 1 });

    private static WebApplicationFactory<Program> GatedHost(CustomWebApplicationFactory host, AuditGate gate)
        => host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddDbContext<LawyerPlatformDbContext>(options => options.AddInterceptors(gate))));

    private static HttpClient Writer(WebApplicationFactory<Program> host, HttpClient admin)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = admin.BaseAddress! });
        client.DefaultRequestHeaders.Authorization = admin.DefaultRequestHeaders.Authorization;
        return client;
    }

    private sealed class AuditGate : SaveChangesInterceptor
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ChangeTracker.Entries<AdministrativeAuditLog>()
                .Any(entry => entry.State == EntityState.Added) == true)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
            return result;
        }
    }
}
