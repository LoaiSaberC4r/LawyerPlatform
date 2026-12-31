using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LawyerPlatform.Application.Notifications.Email;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Reviews;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static LawyerPlatform.IntegrationTests.HardDeleteSqlServerTests;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;

namespace LawyerPlatform.IntegrationTests;

[Trait("Category", "SqlServerIntegration")]
public sealed class LawyerReviewsSqlServerTests(LawyerPlatformSqlServerFixture fixture) : IClassFixture<LawyerPlatformSqlServerFixture>
{
    private static readonly string[] AnonymousLabels = ["Anonymous Client", "عميل مجهول"];
    private const string My = "/api/v1/client/reviews";
    private const string Admin = "/api/v1/admin/reviews";
    private const string Public = "/api/v1/public/lawyers";
    private const string Requests = "/api/v1/client/consultation-requests/";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private CustomWebApplicationFactory Host() =>
        new(Path.Combine(Path.GetTempPath(), "Reviews", Guid.NewGuid().ToString("N")), fixture.ConnectionString);

    private static async Task PrepareAsync(CustomWebApplicationFactory host, LawyerPlatformDbContext db)
    {
        if (await db.Governorates.AnyAsync(Ct)) return;
        await host.SeedDatabaseAsync(Ct);
        AgreementTestData.PublishFixtureVersions(db);
        var account = await db.UserAccounts.SingleAsync(x => x.Id == Actor, Ct);
        Assert.True(account.ChangePassword("test-admin-changed", DateTime.UtcNow).IsSuccess);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
    }

    private static async Task<Guid> ClientAsync(HttpClient client, string name, int number)
    {
        var registration = await RegisterClientAsync(client, name, name + "@example.test",
            $"01098765{number:D3}", "Ali Middle Hassan", Ct);
        UseToken(client, await LoginAndReadTokenAsync(client, name, ClientPassword, Ct));
        return registration.ClientProfileId;
    }

    private static ConsultationRequest Request(Guid lawyer, Guid? client, ConsultationRequestStatus status = ConsultationRequestStatus.Completed)
    {
        var now = DateTime.UtcNow.AddDays(-10);
        var code = "AV-" + Guid.NewGuid().ToString("N")[..10];
        var request = client is { } id
            ? ConsultationRequest.CreateForClient(code, id, lawyer, ConsultationType.Onsite, null, "Private", null, now).Value
            : ConsultationRequest.CreateForGuest(code, "Guest", "01098765001", "owner@example.test",
                lawyer, ConsultationType.Onsite, null, "Private", null, now).Value;
        if (status == ConsultationRequestStatus.Completed)
            Assert.True(request.ChangeStatus(ConsultationRequestStatus.Approved, Actor, null, now).IsSuccess);
        if (status != ConsultationRequestStatus.New)
            Assert.True(request.ChangeStatus(status, Actor, "Test", now).IsSuccess);
        return request;
    }

    private static async Task<JsonElement> JsonAsync(Task<HttpResponseMessage> task)
    {
        using var response = await task;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static string Version(JsonElement item) => item.GetProperty("rowVersion").GetString()!;
    private static string CreatePath(Guid id) => Requests + id + "/review";
    private static Task<HttpResponseMessage> Submit(HttpClient client, Guid id, int rating, string? comment = null) =>
        client.PostAsJsonAsync(CreatePath(id), new { rating, comment }, Ct);
    private static Task<HttpResponseMessage> Moderate(HttpClient admin, JsonElement item, string action, string? reason = null) =>
        admin.PostAsJsonAsync($"{Admin}/{item.GetProperty("id").GetGuid()}/{action}", new { rowVersion = Version(item), reason }, Ct);
    private static Task<HttpResponseMessage> Edit(HttpClient client, JsonElement item, int rating, string? comment = null) =>
        client.PutAsJsonAsync($"{My}/{item.GetProperty("id").GetGuid()}",
            new { rowVersion = Version(item), rating, comment, identityMode = "MaskedName" }, Ct);
    private static async Task<HttpResponseMessage> RemoveAsync(HttpClient client, JsonElement item)
    {
        using var message = new HttpRequestMessage(HttpMethod.Delete, $"{My}/{item.GetProperty("id").GetGuid()}")
            { Content = JsonContent.Create(new { rowVersion = Version(item) }) };
        return await client.SendAsync(message, Ct);
    }

    [Fact]
    public async Task VerifiedOwnerModerationPrivacyNotificationsAndLifetimeDeletion()
    {
        await using var host = Host();
        await using var db = fixture.CreateContext();
        await PrepareAsync(host, db);
        using var admin = await SuperAdminAsync(host, db);
        using var owner = CreateClient(host);
        using var other = CreateClient(host);
        using var visitor = CreateClient(host);
        using var lawyer = CreateClient(host);
        var clientId = await ClientAsync(owner, "owner", 1);
        await ClientAsync(other, "other", 2);
        var id = await ConsultationRequestCreationEndpointsTests.CreateLawyerAsync(host, "verified", true, true, true);
        var profile = await db.LawyerProfiles.Include(p => p.UserAccount).SingleAsync(p => p.Id == id, Ct);
        Authenticate(host, lawyer, profile.UserAccount);
        var path = $"{Public}/{id}/reviews";
        var request = Request(id, clientId, ConsultationRequestStatus.New);
        var guest = Request(id, null, ConsultationRequestStatus.New);
        db.AddRange(request, guest);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Submit(visitor, request.Id, 5)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Submit(lawyer, request.Id, 5)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Submit(owner, request.Id, 5)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Submit(other, request.Id, 5)).StatusCode);
        foreach (var item in new[] { request, guest })
        {
            var statusPath = "/api/v1/admin/consultation-requests/" + item.Id + "/status";
            var approved = await JsonAsync(admin.PutAsJsonAsync(statusPath,
                new { status = 3, rowVersion = Convert.ToBase64String(item.RowVersion) }, Ct));
            await JsonAsync(admin.PutAsJsonAsync(statusPath, new { status = 5, rowVersion = Version(approved) }, Ct));
            var mail = await db.EmailOutboxMessages.SingleAsync(x => x.AggregateId == item.Id &&
                x.NotificationType == EmailNotificationType.ConsultationCompleted, Ct);
            Assert.Equal(item == request, mail.HtmlBody.Contains("to review your lawyer", StringComparison.Ordinal));
        }
        Assert.Equal(HttpStatusCode.NotFound, (await Submit(owner, guest.Id, 4)).StatusCode);
        var eligible = await JsonAsync(owner.GetAsync(CreatePath(request.Id) + "-eligibility", Ct));
        Assert.True(eligible.GetProperty("canCreateReview").GetBoolean());
        var review = await JsonAsync(Submit(owner, request.Id, 5, "  خدمة ممتازة  "));
        var reviewId = review.GetProperty("id").GetGuid();
        Assert.Equal("PendingApproval", review.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(My + "/" + reviewId, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Edit(other, review, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RemoveAsync(other, review)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Submit(owner, request.Id, 4)).StatusCode);
        Assert.Empty((await JsonAsync(visitor.GetAsync(path, Ct))).GetProperty("items").EnumerateArray());
        Assert.Empty((await JsonAsync(lawyer.GetAsync("/api/v1/lawyer/reviews", Ct))).GetProperty("items").EnumerateArray());
        var summary = await JsonAsync(admin.GetAsync(Admin + "/statistics", Ct));
        Assert.True(summary.GetProperty("pendingApprovalCount").GetInt64() >= 1);
        var listing = await JsonAsync(admin.GetAsync($"{Admin}?lawyerId={id}&hasComment=true&status=PendingApproval", Ct));
        Assert.Single(listing.GetProperty("items").EnumerateArray());
        var reviewer = await JsonAsync(admin.GetAsync($"{Admin}/{reviewId}/reviewer", Ct));
        Assert.Equal(clientId, reviewer.GetProperty("clientProfileId").GetGuid());
        var approvedReview = await JsonAsync(Moderate(admin, review, "approve"));
        await AssertCounts(5);
        var metrics = await JsonAsync(lawyer.GetAsync("/api/v1/lawyer/reviews/statistics", Ct));
        var dashboard = await JsonAsync(lawyer.GetAsync("/api/v1/lawyer/dashboard", Ct));
        Assert.Equal(metrics.ToString(), dashboard.GetProperty("reviewStatistics").ToString());
        Assert.Equal(5m, metrics.GetProperty("averageRating").GetDecimal());
        Assert.Equal(1, metrics.GetProperty("ratingDistribution").GetProperty("fiveStarCount").GetInt64());
        var published = Assert.Single((await JsonAsync(visitor.GetAsync(path, Ct))).GetProperty("items").EnumerateArray());
        Assert.Equal(6, published.EnumerateObject().Count());
        Assert.Equal(DateTimeKind.Utc, published.GetProperty("createdOnUtc").GetDateTime().Kind);
        Assert.Contains(published.GetProperty("reviewerDisplayName").GetString(), AnonymousLabels);
        Assert.DoesNotContain("Hassan", published.ToString(), StringComparison.Ordinal);
        Assert.Equal("خدمة ممتازة", published.GetProperty("comment").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Edit(owner, review, 2)).StatusCode);
        var masked = await JsonAsync(Edit(owner, approvedReview, 3, "خدمة ممتازة"));
        await AssertCounts(3);
        var own = await JsonAsync(lawyer.GetAsync("/api/v1/lawyer/reviews?rating=3&withCommentOnly=true", Ct));
        var visible = Assert.Single(own.GetProperty("items").EnumerateArray());
        Assert.Equal("Ali H.", visible.GetProperty("reviewerDisplayName").GetString());
        Assert.Equal(6, visible.EnumerateObject().Count());
        var pending = await JsonAsync(Edit(owner, masked, 2, "New text"));
        await AssertCounts(0);
        var rejected = await JsonAsync(Moderate(admin, pending, "reject", "Private information"));
        var reconsidered = await JsonAsync(Moderate(admin, rejected, "reconsider"));
        var again = await JsonAsync(Moderate(admin, reconsidered, "approve"));
        var hidden = await JsonAsync(Moderate(admin, again, "hide", "Personal data"));
        await AssertCounts(0);
        var restored = await JsonAsync(Moderate(admin, hidden, "restore"));
        await AssertCounts(2);
        Assert.Equal(1, await db.EmailOutboxMessages.CountAsync(x => x.AggregateId == reviewId &&
            x.NotificationType == EmailNotificationType.ReviewFirstPublished, Ct));
        Assert.Equal(2, await db.EmailOutboxMessages.CountAsync(x => x.AggregateId == reviewId &&
            x.NotificationType == EmailNotificationType.ReviewApproved, Ct));
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync("/api/v1/account/deactivate", null, Ct)).StatusCode);
        await AssertCounts(2);
        var limited = await JsonAsync(LoginAsync(owner, "owner", ClientPassword, Ct));
        UseToken(owner, limited.GetProperty("managementToken").GetString()!);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Submit(owner, request.Id, 4)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync("/api/v1/account/reactivate", null, Ct)).StatusCode);
        UseToken(owner, await LoginAndReadTokenAsync(owner, "owner", ClientPassword, Ct));
        Assert.Equal(review.GetProperty("editWindowExpiresOnUtc").GetDateTime(),
            (await JsonAsync(owner.GetAsync(My + "/" + reviewId, Ct))).GetProperty("editWindowExpiresOnUtc").GetDateTime());
        Assert.Equal(HttpStatusCode.NoContent, (await RemoveAsync(owner, restored)).StatusCode);
        await AssertCounts(0);
        Assert.Equal(HttpStatusCode.Conflict, (await Submit(owner, request.Id, 1)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Moderate(admin, restored, "restore")).StatusCode);
        var details = await JsonAsync(owner.GetAsync(Requests + request.Id, Ct));
        Assert.False(details.GetProperty("reviewEligibility").GetProperty("canCreateReview").GetBoolean());
        var history = await JsonAsync(admin.GetAsync($"{Admin}/{reviewId}/history", Ct));
        Assert.Equal("Delete", history.GetProperty("items")[0].GetProperty("action").GetString());
        Assert.Empty((await JsonAsync(owner.GetAsync(My, Ct))).GetProperty("items").EnumerateArray());

        async Task AssertCounts(int stars)
        {
            var s = await db.LawyerStatistics.AsNoTracking().SingleAsync(x => x.LawyerProfileId == id, Ct);
            Assert.Equal(2, s.ConfirmedBookingsCount);
            Assert.Equal(2, s.CompletedConsultationsCount);
            Assert.Equal(stars == 0 ? 0 : 1, s.ReviewsCount);
            Assert.Equal(stars, s.RatingSum);
            Assert.Equal(stars == 0 ? (decimal?)null : stars, s.AverageRating);
            Assert.Equal(stars, s.OneStarCount + 2*s.TwoStarCount + 3*s.ThreeStarCount + 4*s.FourStarCount + 5*s.FiveStarCount);
        }
    }

    [Fact]
    public async Task ConcurrentMutationsUseCurrentVersionsAndFailedWritesRollBackStatisticsAndMail()
    {
        await using var host = Host();
        await using var db = fixture.CreateContext();
        await PrepareAsync(host, db);
        using var admin = await SuperAdminAsync(host, db);
        using var alice = CreateClient(host);
        using var bob = CreateClient(host);
        var a = await ClientAsync(alice, "alice", 3);
        var b = await ClientAsync(bob, "bob", 4);
        var id = await ConsultationRequestCreationEndpointsTests.CreateLawyerAsync(host, "concurrent", true, true, true);
        var first = Request(id, a);
        var second = Request(id, b);
        var pending = Request(id, a);
        var blocked = Request(id, b);
        db.AddRange(first, second, pending, blocked);
        await db.SaveChangesAsync(Ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.ReconcileLawyerStatistics @LawyerProfileId={id}, @Apply=1", Ct);

        var responses = await Task.WhenAll(Submit(alice, first.Id, 4), Submit(alice, first.Id, 4), Submit(bob, second.Id, 2));
        Assert.Equal(2, responses.Count(x => x.StatusCode == HttpStatusCode.Created));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var stats = await ReadAsync();
        Assert.Equal(6, stats.RatingSum);
        Assert.Equal(2, stats.ReviewsCount);
        Assert.Equal(3, stats.AverageRating);
        var toModerate = await JsonAsync(Submit(alice, pending.Id, 1, "waiting"));
        var race = await Task.WhenAll(Edit(alice, toModerate, 5), Moderate(admin, toModerate, "approve"));
        Assert.Single(race, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(race, r => r.StatusCode == HttpStatusCode.Conflict);
        var rating = await db.LawyerReviews.Where(x => x.ConsultationRequestId == pending.Id).Select(x => x.Rating).SingleAsync(Ct);
        var current = await ReadAsync();
        Assert.Equal(6 + rating, current.RatingSum);
        Assert.Equal(3, current.ReviewsCount);
        var notifications = await db.EmailOutboxMessages.CountAsync(Ct);
        foreach (var table in new[] { "LawyerStatistics", "LawyerReviewHistory" })
        {
            const string failStats = "ALTER TABLE LawyerStatistics WITH NOCHECK ADD CONSTRAINT CK_ReviewTestFailure CHECK (ReviewsCount < 4)";
            const string failHistory = "ALTER TABLE LawyerReviewHistory WITH NOCHECK ADD CONSTRAINT CK_ReviewTestFailure CHECK (Rating <> 3)";
            await db.Database.ExecuteSqlRawAsync(table == "LawyerStatistics" ? failStats : failHistory, Ct);
            try
            {
                Assert.False((await Submit(bob, blocked.Id, 3)).IsSuccessStatusCode);
                Assert.False(await db.LawyerReviews.AnyAsync(x => x.ConsultationRequestId == blocked.Id, Ct));
                Assert.Equal(current.RowVersion, (await ReadAsync()).RowVersion);
                Assert.Equal(notifications, await db.EmailOutboxMessages.CountAsync(Ct));
            }
            finally
            {
                await db.Database.ExecuteSqlRawAsync(table == "LawyerStatistics"
                    ? "ALTER TABLE LawyerStatistics DROP CONSTRAINT CK_ReviewTestFailure"
                    : "ALTER TABLE LawyerReviewHistory DROP CONSTRAINT CK_ReviewTestFailure", Ct);
            }
        }

        async Task<LawyerStatistics> ReadAsync() =>
            await db.LawyerStatistics.AsNoTracking().SingleAsync(s => s.LawyerProfileId == id, Ct);
    }

    [Fact]
    public async Task ViewModerateAndUnmaskAreSeparateAdministrativeGrants()
    {
        await using var host = Host();
        await using var db = fixture.CreateContext();
        await PrepareAsync(host, db);
        using var owner = CreateClient(host);
        var client = await ClientAsync(owner, "grants", 5);
        var lawyer = await ConsultationRequestCreationEndpointsTests.CreateLawyerAsync(host, "granted", true, true, true);
        var request = Request(lawyer, client);
        db.Add(request);
        await db.SaveChangesAsync(Ct);
        var review = await JsonAsync(Submit(owner, request.Id, 2, "Comment"));
        var url = $"{Admin}/{review.GetProperty("id").GetGuid()}";
        var permissions = await db.Permissions.ToDictionaryAsync(x => x.Code, Ct);
        using var viewer = await AccountAsync("viewer", "01098665001", Permissions.Reviews.View);
        using var moderator = await AccountAsync("moderator", "01098665002", Permissions.Reviews.View, Permissions.Reviews.Moderate);
        using var identity = await AccountAsync("identity", "01098665003", Permissions.Reviews.View, Permissions.Reviews.ViewReviewerIdentity);
        var details = await JsonAsync(viewer.GetAsync(url, Ct));
        Assert.DoesNotContain("Hassan", details.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await Moderate(viewer, review, "approve")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await moderator.GetAsync(url + "/reviewer", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Moderate(moderator, review, "approve")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await identity.GetAsync(url + "/reviewer", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await moderator.PutAsJsonAsync(url, new { rating = 5 }, Ct)).StatusCode);
        Assert.Equal(2, (await db.LawyerReviews.SingleAsync(x => x.ConsultationRequestId == request.Id, Ct)).Rating);

        async Task<HttpClient> AccountAsync(string name, string phone, params string[] grants)
        {
            var now = DateTime.UtcNow;
            var role = AdministrativeRole.Create(name, name, null, null, grants.Select(x => permissions[x]).ToArray(), Actor, now).Value;
            var account = UserAccount.CreateAdmin(name, name.ToUpperInvariant(), name + "@example.test",
                name.ToUpperInvariant() + "@EXAMPLE.TEST", phone, "test-hash", now).Value;
            Assert.True(account.ChangePassword("another-hash", now).IsSuccess);
            db.AddRange(role, account, AdministratorProfile.Create(account, name, [role], Actor, now).Value);
            await db.SaveChangesAsync(Ct);
            var http = CreateClient(host);
            Authenticate(host, http, account);
            return http;
        }
    }

    [Fact]
    public async Task SearchUsesUnroundedRatingsAndSeparateBookingCountersAndHidesIneligibleProfiles()
    {
        await using var host = Host();
        await using var db = fixture.CreateContext();
        await PrepareAsync(host, db);
        using var owner = CreateClient(host);
        using var visitor = CreateClient(host);
        var client = await ClientAsync(owner, "searchowner", 6);
        var almost = await ProfileAsync("almost");
        var best = await ProfileAsync("best");
        var booked = await ProfileAsync("booked");
        var completed = await ProfileAsync("completed");
        for (var n = 0; n < 25; n++)
        {
            AddReview(almost, n == 0 ? 4 : 5);
            db.Add(Request(completed, null));
            db.Add(Request(booked, null, ConsultationRequestStatus.Approved));
        }
        db.Add(Request(completed, null));
        for (var n = 0; n < 3; n++) db.Add(Request(booked, null, ConsultationRequestStatus.Approved));
        AddReview(best, 5);
        await db.SaveChangesAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("EXEC dbo.ReconcileLawyerStatistics @All=1, @Apply=1", Ct);
        const string search = Public + "?searchText=ranked&";
        var almostDetails = await JsonAsync(visitor.GetAsync($"{Public}/{almost}", Ct));
        Assert.Equal(5m, almostDetails.GetProperty("averageRating").GetDecimal());
        Assert.Equal(24, almostDetails.GetProperty("ratingDistribution").GetProperty("fiveStarCount").GetInt64());
        Assert.Equal(4.96m, (await db.LawyerStatistics.AsNoTracking().SingleAsync(x => x.LawyerProfileId == almost, Ct)).AverageRating);
        var unrated = await JsonAsync(visitor.GetAsync($"{Public}/{booked}", Ct));
        Assert.Equal(JsonValueKind.Null, unrated.GetProperty("averageRating").ValueKind);
        var five = await JsonAsync(visitor.GetAsync(search + "minimumRating=5", Ct));
        Assert.Equal(best, Assert.Single(five.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        foreach (var (sort, expected) in new[] { ("HighestRated", best), ("MostReviewed", almost),
                     ("MostBooked", booked), ("MostCompletedConsultations", completed) })
        {
            var page = await JsonAsync(visitor.GetAsync(search + "pageSize=1&sort=" + sort, Ct));
            Assert.Equal(4, page.GetProperty("totalItems").GetInt64());
            Assert.Equal(expected, page.GetProperty("items")[0].GetProperty("id").GetGuid());
        }
        var url = $"{Public}/{almost}/reviews";
        var list = await JsonAsync(visitor.GetAsync(url + "?sort=LowestRating&pageSize=1", Ct));
        Assert.Equal(4, list.GetProperty("items")[0].GetProperty("rating").GetInt32());
        var profile = await db.LawyerProfiles.Include(x => x.UserAccount).SingleAsync(x => x.Id == almost, Ct);
        var now = DateTime.UtcNow;
        Assert.True(profile.UserAccount.Deactivate(now, DeactivationSource.Self).IsSuccess);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(url, Ct)).StatusCode);
        Assert.True(profile.UserAccount.ReactivateInactive(now, true).IsSuccess);
        Assert.True(profile.UserAccount.Suspend(now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(url, Ct)).StatusCode);
        Assert.True(profile.UserAccount.Reactivate(now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(25, (await JsonAsync(visitor.GetAsync(url, Ct))).GetProperty("totalItems").GetInt64());

        Task<Guid> ProfileAsync(string suffix) =>
            ConsultationRequestCreationEndpointsTests.CreateLawyerAsync(host, "ranked" + suffix, true, true, true);

        void AddReview(Guid id, int rating)
        {
            var request = Request(id, client);
            db.AddRange(request, LawyerReview.Create(request.Id, id, client, rating, null,
                ReviewIdentityMode.Anonymous, "Author", DateTime.UtcNow).Value);
        }
    }

    [Fact]
    public async Task UpgradeBackfillsRegisteredAndGuestHistoryAndRepairIsIdempotent()
    {
        // Keep the downgrade confined to an empty disposable database with no reviews.
        await using var isolated = new LawyerPlatformSqlServerFixture();
        await isolated.InitializeAsync();
        await using var host = new CustomWebApplicationFactory(Path.Combine(Path.GetTempPath(), "ReviewUpgrade",
            Guid.NewGuid().ToString("N")), isolated.ConnectionString);
        await using var db = isolated.CreateContext();
        using var admin = await SuperAdminAsync(host, db);
        using var client = CreateClient(host);
        using var lawyer = CreateClient(host);
        var user = await ClientAsync(client, "historical", 7);
        var profile = await RegisterLawyerAsync(lawyer, "legacy", "legacy@example.test", "01098765008", "Lawyer", Ct);
        var id = profile.LawyerProfileId;
        var registered = Request(id, user);
        db.AddRange(registered, Request(id, null), Request(id, null, ConsultationRequestStatus.Approved),
            Request(id, null, ConsultationRequestStatus.Rejected), Request(id, null, ConsultationRequestStatus.UnderReview));
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        await db.Database.MigrateAsync("20261231114203_AccountLifecycle", Ct);
        var mail = await db.EmailOutboxMessages.CountAsync(Ct);
        await db.Database.MigrateAsync(Ct);
        var s = await db.LawyerStatistics.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(3, s.ConfirmedBookingsCount);
        Assert.Equal(2, s.CompletedConsultationsCount);
        Assert.Null(s.AverageRating);
        Assert.Equal(0, await db.LawyerReviews.CountAsync(Ct));
        Assert.Equal(mail, await db.EmailOutboxMessages.CountAsync(Ct));
        var first = await JsonAsync(Submit(client, registered.Id, 4));
        Assert.Equal("Published", first.GetProperty("status").GetString());
        var before = await db.LawyerStatistics.AsNoTracking().SingleAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("EXEC dbo.ReconcileLawyerStatistics @All=1, @Apply=1", Ct);
        Assert.Equal(before.RowVersion, (await db.LawyerStatistics.AsNoTracking().SingleAsync(Ct)).RowVersion);
        await db.Database.ExecuteSqlRawAsync("UPDATE LawyerStatistics SET ConfirmedBookingsCount=100", Ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.ReconcileLawyerStatistics @LawyerProfileId={id}", Ct);
        Assert.Equal(100, (await db.LawyerStatistics.AsNoTracking().SingleAsync(Ct)).ConfirmedBookingsCount);
        await db.Database.ExecuteSqlInterpolatedAsync($"EXEC dbo.ReconcileLawyerStatistics @LawyerProfileId={id}, @Apply=1", Ct);
        var repaired = await db.LawyerStatistics.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(3, repaired.ConfirmedBookingsCount);
        Assert.Equal(4, repaired.RatingSum);
        Assert.Equal(1, repaired.FourStarCount);
        Assert.Equal(mail + 1, await db.EmailOutboxMessages.CountAsync(Ct));
    }
}
