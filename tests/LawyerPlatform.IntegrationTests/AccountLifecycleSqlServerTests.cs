using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LawyerPlatform.IntegrationTests.HardDeleteSqlServerTests;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;

namespace LawyerPlatform.IntegrationTests;

[Trait("Category", "SqlServerIntegration")]
public sealed class AccountLifecycleSqlServerTests(LawyerPlatformSqlServerFixture fixture) : IClassFixture<LawyerPlatformSqlServerFixture>
{
    private const string Root = "/api/v1/account/";
    private const string RequestOtp = Root + "hard-delete/request-otp";
    private const string Confirm = Root + "hard-delete/confirm";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private CustomWebApplicationFactory Host() =>
        new(Path.Combine(Path.GetTempPath(), "AccountLifecycle", Guid.NewGuid().ToString("N")), fixture.ConnectionString);

    [Theory]
    [InlineData(ConsultationRequestStatus.New, true)]
    [InlineData(ConsultationRequestStatus.UnderReview, true)]
    [InlineData(ConsultationRequestStatus.Approved, true)]
    [InlineData(ConsultationRequestStatus.Rejected, false)]
    [InlineData(ConsultationRequestStatus.Completed, false)]
    public async Task BothOwnersRespectOpenRequestsAndPreserveAllHistory(ConsultationRequestStatus status, bool open)
    {
        await using var host = Host();
        await using var db = fixture.CreateContext();
        using var admin = await SuperAdminAsync(host, db);
        using var lawyer = CreateClient(host);
        using var client = CreateClient(host);
        var n = (int)status;
        var l = await RegisterLawyerAsync(lawyer, $"lawyer{n}", $"lawyer{n}@example.test", $"0103000000{n}", "Lawyer", Ct);
        var c = await RegisterClientAsync(client, $"client{n}", $"client{n}@example.test", $"0104000000{n}", "Client", Ct);
        var now = DateTime.UtcNow;
        var request = ConsultationRequest.CreateForClient($"AV-44444{n}", c.ClientProfileId, l.LawyerProfileId,
            ConsultationType.Onsite, null, "Lifecycle consultation", null, now).Value;
        if (status == ConsultationRequestStatus.Completed)
            Assert.True(request.ChangeStatus(ConsultationRequestStatus.Approved, Actor, null, now).IsSuccess);
        if (status != ConsultationRequestStatus.New)
            Assert.True(request.ChangeStatus(status, Actor, status == ConsultationRequestStatus.Rejected ? "Declined" : null, now).IsSuccess);
        db.Add(request);
        await db.SaveChangesAsync(Ct);
        await CheckAsync(client, $"client{n}", ClientPassword, "clients/" + c.ClientProfileId);
        await CheckAsync(lawyer, $"lawyer{n}", LawyerPassword, "lawyers/" + l.LawyerProfileId);
        Assert.Equal(status, (await db.ConsultationRequests.AsNoTracking().SingleAsync(r => r.Id == request.Id, Ct)).Status);

        async Task CheckAsync(HttpClient user, string name, string password, string path)
        {
            var adminPath = "/api/v1/admin/" + path;
            UseToken(user, await LoginAndReadTokenAsync(user, name, password, Ct));
            var lifecycle = await GetJsonAsync(user, Root + "lifecycle", Ct);
            Assert.Equal(!open, lifecycle.GetProperty("canDeactivate").GetBoolean());
            Assert.True(lifecycle.GetProperty("hasConsultationHistory").GetBoolean());
            var response = await user.PostAsync(Root + "deactivate", null, Ct);
            if (open)
            {
                await AssertProblemCodeAsync(response, "AccountLifecycle.OpenConsultationsExist", Ct);
                var account = await Inspect(admin, adminPath);
                var denied = await admin.PostAsJsonAsync(adminPath + "/deactivate", new { rowVersion = account.AccountRowVersion }, Ct);
                await AssertProblemCodeAsync(denied, "AccountLifecycle.OpenConsultationsExist", Ct);
            }
            else
            {
                Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
                await ManageAsync(user, name, password);
                Assert.Equal(HttpStatusCode.Conflict, (await user.PostAsync(RequestOtp, null, Ct)).StatusCode);
            }
            var preview = await Inspect(admin, adminPath);
            Assert.Contains(preview.Blockers, b => b.Code.EndsWith(".HasConsultationRequests", StringComparison.Ordinal));
            Assert.Equal(HttpStatusCode.Conflict, await Delete(admin, adminPath, preview));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyManagementWithItsOwnSingleUseOtpCanDelete(bool lawyer)
    {
        await using var host = Host();
        await using var db = fixture.CreateContext();
        using var admin = await SuperAdminAsync(host, db);
        using var user = CreateClient(host);
        var name = lawyer ? "delete.owner.lawyer" : "delete.owner.client";
        var email = name + "@example.test";
        var password = lawyer ? LawyerPassword : ClientPassword;
        var id = lawyer
            ? (await RegisterLawyerAsync(user, name, email, "01050000112", "Lawyer", Ct)).LawyerProfileId
            : (await RegisterClientAsync(user, name, email, "01050000113", "Client", Ct)).ClientProfileId;
        var path = "/api/v1/admin/" + (lawyer ? "lawyers/" : "clients/") + id;
        var profilePath = lawyer ? "/api/v1/lawyer/profile" : "/api/v1/client/profile";
        var token = await LoginAndReadTokenAsync(user, name, password, Ct);
        UseToken(user, token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.PostAsync(RequestOtp, null, Ct)).StatusCode);
        if (lawyer)
        {
            var account = (await GetJsonAsync(admin, path, Ct)).GetProperty("account");
            var rowVersion = account.GetProperty("rowVersion").GetString();
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(path + "/deactivate", new { rowVersion }, Ct)).StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync(Root + "deactivate", null, Ct)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync(profilePath, Ct)).StatusCode);
        await ManageAsync(user, name, password);
        var status = await GetJsonAsync(user, Root + "lifecycle", Ct);
        Assert.True(status.GetProperty("canHardDelete").GetBoolean());
        Assert.Equal(!lawyer, status.GetProperty("canReactivate").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync(profilePath, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync(path, Ct)).StatusCode);
        if (lawyer)
            Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsync(Root + "reactivate", null, Ct)).StatusCode);
        else
        {
            Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync(Root + "reactivate", null, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync(Root + "lifecycle", Ct)).StatusCode);
            UseToken(user, token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync(profilePath, Ct)).StatusCode);
            UseToken(user, await LoginAndReadTokenAsync(user, name, password, Ct));
            Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync(Root + "deactivate", null, Ct)).StatusCode);
            await ManageAsync(user, name, password);
        }

        var sender = host.Services.GetRequiredService<TestPasswordResetEmailSender>();
        string LastCode() => Regex.Match(sender.Messages.Last(m => m.To.Contains(email)).HtmlBody!, @"(?<!\d)[0-9]{6}(?!\d)").Value;
        using var anonymous = CreateClient(host);
        var reset = await anonymous.PostAsJsonAsync("/api/v1/auth/forgot-password/request-otp", new { email }, Ct);
        var resetId = (await reset.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("requestId").GetGuid();
        var resetCode = LastCode();
        var challengeId = await RequestAsync(user);
        var otp = LastCode();
        Assert.Equal(6, otp.Length);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await user.PostAsync(RequestOtp, null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await anonymous.PostAsJsonAsync(
            "/api/v1/auth/forgot-password/verify-otp", new { requestId = challengeId, otp }, Ct)).StatusCode);
        await AssertProblemCodeAsync(await user.PostAsJsonAsync(Confirm, new { challengeId = resetId, otp = resetCode }, Ct),
            "AccountDeletion.ChallengeInvalid", Ct);
        var wrong = otp == "000000" ? "111111" : "000000";
        await AssertProblemCodeAsync(await user.PostAsJsonAsync(Confirm, new { challengeId, otp = wrong }, Ct),
            "AccountDeletion.OtpInvalid", Ct);
        var challenge = await db.PasswordResetChallenges.AsNoTracking().SingleAsync(c => c.Id == challengeId, Ct);
        Assert.Equal(1, challenge.FailedAttemptCount);
        Assert.NotEqual(otp, challenge.OtpHash);
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsJsonAsync(Confirm, new { challengeId, otp }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.PostAsJsonAsync(Confirm, new { challengeId, otp }, Ct)).StatusCode);
        Assert.False(await db.UserAccounts.AnyAsync(a => a.Id == challenge.UserAccountId, Ct));
        Assert.False(await db.PasswordResetChallenges.AnyAsync(c => c.UserAccountId == challenge.UserAccountId, Ct));
        Assert.True(await db.AdministrativeAuditLogs.AnyAsync(a => a.ActorUserId == challenge.UserAccountId &&
            a.Action == "Account.SelfHardDeleted" && a.EntityId == id.ToString(), Ct));
    }

    [Fact]
    public async Task ExpiryAndAttemptCapAreEnforcedAndHistoryAfterIssuanceBlocksConfirmation()
    {
        await using var host = Host();
        await using var db = fixture.CreateContext();
        using var admin = await SuperAdminAsync(host, db);
        using var user = CreateClient(host);
        const string name = "history.owner";
        var lawyer = await RegisterLawyerAsync(user, name, "history@example.test", "01050000114", "Lawyer", Ct);
        UseToken(user, await LoginAndReadTokenAsync(user, name, LawyerPassword, Ct));
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync(Root + "deactivate", null, Ct)).StatusCode);
        await ManageAsync(user, name, LawyerPassword);
        var challengeId = await RequestAsync(user);
        var sender = host.Services.GetRequiredService<TestPasswordResetEmailSender>();
        string Code() => Regex.Match(sender.Messages.Last().HtmlBody!, @"(?<!\d)[0-9]{6}(?!\d)").Value;
        Task<HttpResponseMessage> Submit(string otp) => user.PostAsJsonAsync(Confirm, new { challengeId, otp }, Ct);
        var past = DateTime.UtcNow.AddMinutes(-10);
        var challenges = db.PasswordResetChallenges.Where(c => c.UserAccountId == lawyer.UserAccountId);
        await challenges.ExecuteUpdateAsync(u => u.SetProperty(c => c.CreatedOnUtc, past).SetProperty(c => c.ExpiresOnUtc, past.AddMinutes(5)), Ct);
        await AssertProblemCodeAsync(await Submit(Code()), "AccountDeletion.OtpExpired", Ct);
        challengeId = await RequestAsync(user);
        var wrong = Code() == "111111" ? "222222" : "111111";
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Submit(wrong)).StatusCode);
        await AssertProblemCodeAsync(await Submit(Code()), "AccountDeletion.OtpAttemptsExceeded", Ct);
        await challenges.Where(c => c.Id == challengeId).ExecuteUpdateAsync(u => u.SetProperty(c => c.CreatedOnUtc, past.AddMinutes(1)), Ct);
        challengeId = await RequestAsync(user);
        var request = ConsultationRequest.CreateForGuest("AV-992233", "Guest", "01055555555", null, lawyer.LawyerProfileId,
            ConsultationType.Onsite, null, "Late history", null, DateTime.UtcNow).Value;
        db.Add(request);
        await db.SaveChangesAsync(Ct);
        await AssertProblemCodeAsync(await Submit(Code()), "Lawyer.HasConsultationRequests", Ct);
        Assert.True(await db.ConsultationRequests.AnyAsync(r => r.Id == request.Id, Ct));
    }

    private static async Task ManageAsync(HttpClient client, string name, string password)
    {
        using var login = await LoginAsync(client, name, password, Ct);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await login.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("AccountManagement", body.GetProperty("sessionType").GetString());
        Assert.False(body.TryGetProperty("accessToken", out _));
        Assert.False(body.TryGetProperty("refreshToken", out _));
        UseToken(client, body.GetProperty("managementToken").GetString()!);
    }

    private static async Task<Guid> RequestAsync(HttpClient client)
    {
        using var response = await client.PostAsync(RequestOtp, null, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("challengeId").GetGuid();
    }
}
