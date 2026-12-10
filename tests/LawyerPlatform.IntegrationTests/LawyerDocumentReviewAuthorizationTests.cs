using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.AdminLawyers.GetDocumentVerificationHistory;
using LawyerPlatform.Application.Features.AdminLawyers.RejectDocument;
using LawyerPlatform.Application.Features.AdminLawyers.VerifyDocument;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Infrastructure.Persistence;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LawyerPlatform.IntegrationTests.PhaseOneTestHelpers;

namespace LawyerPlatform.IntegrationTests;

public sealed class LawyerDocumentReviewAuthorizationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReviewAndHistoryEnforceEachGrantAndRecheckRevocation()
    {
        await using var factory = new CustomWebApplicationFactory();
        using var client = CreateClient(factory);
        await factory.SeedDatabaseAsync(Ct);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LawyerPlatformDbContext>();
        var issuer = scope.ServiceProvider.GetRequiredService<IJwtProvider>();
        var roleCreator = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var permissions = await db.Permissions.ToDictionaryAsync(permission => permission.Code, Ct);
        Assert.Equal(46, permissions.Count);
        Assert.Empty(await db.AdministrativeRolePermissions.ToListAsync(Ct));

        var view = Role("Lawyer View", Permissions.Lawyers.View);
        var privateView = Role("Private Document View", Permissions.Lawyers.ViewDocuments);
        var verify = Role("Document Verify", Permissions.Lawyers.VerifyDocuments);
        var reject = Role("Document Reject", Permissions.Lawyers.RejectDocuments);
        var complete = Account(1, view, privateView, verify, reject);
        var withoutView = Account(2, privateView, verify, reject);
        var withoutPrivateView = Account(3, view, verify, reject);
        var withoutAction = Account(4, view, privateView);
        var owner = UserAccount.CreateLawyer("review-owner", "REVIEW-OWNER", "review-owner@example.test",
            "REVIEW-OWNER@EXAMPLE.TEST", "01099880701", "fixture-hash", now).Value;
        var other = UserAccount.CreateLawyer("review-other", "REVIEW-OTHER", "review-other@example.test",
            "REVIEW-OTHER@EXAMPLE.TEST", "01099880702", "fixture-hash", now).Value;
        var customer = UserAccount.CreateClient("review-client", "REVIEW-CLIENT", "review-client@example.test",
            "REVIEW-CLIENT@EXAMPLE.TEST", "01099880703", "fixture-hash", now).Value;
        var profile = LawyerProfile.Create(owner, "Document Owner").Value;
        var otherProfile = LawyerProfile.Create(other, "Other Lawyer").Value;
        var file = AddDocument(profile, "present.pdf");
        var missingFile = AddDocument(profile, "missing.pdf");
        Assert.True(profile.SubmitForApproval(owner.Id, true, true, now).IsSuccess);
        db.AddRange(profile, otherProfile, customer);
        await db.SaveChangesAsync(Ct);
        Directory.CreateDirectory(Path.Combine(factory.MediaRootPath, "docs"));
        await File.WriteAllTextAsync(Path.Combine(factory.MediaRootPath, file.StorageKey), "%PDF-1.4", Ct);

        var lawyerPath = $"/api/v1/admin/lawyers/{profile.Id}";
        var verifyPath = $"{lawyerPath}/documents/{file.Id}/verify";
        var rejectionPath = $"{lawyerPath}/documents/{missingFile.Id}/reject";
        var historyPath = $"{lawyerPath}/documents/verification-history";
        var request = new { rowVersion = Convert.ToBase64String(file.RowVersion) };
        var rejects = new { rowVersion = Convert.ToBase64String(missingFile.RowVersion), reason = "Unable to read the proposed evidence." };
        using (var anonymous = await client.PostAsJsonAsync(verifyPath, request, Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            AssertPrivate(anonymous);
        }
        foreach (var account in new[] { withoutView, withoutPrivateView, withoutAction, owner, customer })
        {
            UseToken(client, Token(account));
            using var denied = await client.PostAsJsonAsync(verifyPath, request, Ct);
            using var deniedReject = await client.PostAsJsonAsync(rejectionPath, rejects, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, deniedReject.StatusCode);
            AssertPrivate(denied);
            using var canReadHistory = await client.GetAsync(historyPath, Ct);
            Assert.Equal(account == withoutAction ? HttpStatusCode.OK : HttpStatusCode.Forbidden, canReadHistory.StatusCode);
        }
        Assert.Empty(await db.LawyerDocumentVerificationHistories.ToListAsync(Ct));

        await using (var direct = factory.Services.CreateAsyncScope())
        {
            var context = direct.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            var sender = direct.ServiceProvider.GetRequiredService<ISender>();
            try
            {
                foreach (var account in new[] { withoutView, withoutPrivateView, withoutAction })
                {
                    context.HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(new JwtSecurityTokenHandler().ReadJwtToken(Token(account)).Claims, "test"))
                    };
                    Assert.Equal("Permission.AccessDenied", Assert.Single((await sender.Send(
                        new VerifyLawyerDocumentCommand(profile.Id, file.Id, request.rowVersion), Ct)).Errors).Code);
                    Assert.Equal("Permission.AccessDenied", Assert.Single((await sender.Send(
                        new RejectLawyerDocumentCommand(profile.Id, missingFile.Id, rejects.reason, rejects.rowVersion), Ct)).Errors).Code);
                    if (account != withoutAction)
                    {
                        Assert.Equal("Permission.AccessDenied", Assert.Single((await sender.Send(
                            new GetLawyerDocumentVerificationHistoryQuery(profile.Id), Ct)).Errors).Code);
                    }
                }
            }
            finally
            {
                context.HttpContext = null;
            }
        }

        UseToken(client, Token(complete));
        using (var foreign = await client.PostAsJsonAsync($"/api/v1/admin/lawyers/{otherProfile.Id}/documents/{file.Id}/verify", request, Ct))
        {
            await AssertProblemAsync(foreign, HttpStatusCode.NotFound, "Lawyer.DocumentNotFound");
        }
        using (var malformed = await client.PostAsJsonAsync(verifyPath, new { rowVersion = "invalid!" }, Ct))
        {
            await AssertProblemAsync(malformed, HttpStatusCode.UnprocessableEntity, "Validation.Lawyer.InvalidRowVersion");
        }
        using (var wrongLength = await client.PostAsJsonAsync(verifyPath, new { rowVersion = "AA==" }, Ct))
        {
            await AssertProblemAsync(wrongLength, HttpStatusCode.UnprocessableEntity, "Validation.Lawyer.InvalidRowVersion");
        }
        using (var absent = await client.PostAsync(verifyPath, new StringContent(string.Empty, Encoding.UTF8, "application/json"), Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, absent.StatusCode);
        }
        using (var noContentType = await client.PostAsync(verifyPath, null, Ct))
        {
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, noContentType.StatusCode);
        }
        using (var unexpectedReason = await client.PostAsJsonAsync(verifyPath, new { request.rowVersion, reason = "Private text" }, Ct))
        {
            Assert.Equal(HttpStatusCode.BadRequest, unexpectedReason.StatusCode);
            Assert.DoesNotContain("Private text", await unexpectedReason.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ar");
        using (var blank = await client.PostAsJsonAsync(rejectionPath, new { rejects.rowVersion, reason = " \u00a0 " }, Ct))
        {
            var errors = await AssertProblemAsync(blank, HttpStatusCode.UnprocessableEntity, "LawyerDocument.RejectionReasonRequired");
            Assert.Contains(errors.EnumerateArray(), error => error.GetProperty("message").GetString()!.Contains("رفض", StringComparison.Ordinal));
        }
        client.DefaultRequestHeaders.AcceptLanguage.Clear();
        using (var longReason = await client.PostAsJsonAsync(rejectionPath, new { rejects.rowVersion, reason = new string('x', 1001) }, Ct))
        {
            await AssertProblemAsync(longReason, HttpStatusCode.UnprocessableEntity, "LawyerDocument.RejectionReasonTooLong");
        }
        using (var offset = await client.GetAsync(historyPath + "?pageNumber=2147483647&pageSize=100", Ct))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, offset.StatusCode);
        }
        using (var verified = await client.PostAsJsonAsync(verifyPath, request, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
            AssertPrivate(verified);
        }
        using (var rejected = await client.PostAsJsonAsync(rejectionPath, rejects, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        }

        Assert.True(privateView.Deactivate(now).IsSuccess);
        await db.SaveChangesAsync(Ct);
        using (var revoked = await client.GetAsync(historyPath, Ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
            AssertPrivate(revoked);
        }
        using (var revokedWrite = await client.PostAsJsonAsync(rejectionPath, rejects, Ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, revokedWrite.StatusCode);
        }
        var redacted = await GetJsonAsync(client, lawyerPath, Ct);
        Assert.All(redacted.GetProperty("documents").EnumerateArray(), document =>
        {
            Assert.Equal(JsonValueKind.Null, document.GetProperty("reviewedOnUtc").ValueKind);
            Assert.Equal(JsonValueKind.Null, document.GetProperty("rejectionReason").ValueKind);
            Assert.Equal(JsonValueKind.Null, document.GetProperty("verificationStatus").ValueKind);
        });

        var openApi = (await GetJsonAsync(client, "/swagger/v1/swagger.json", Ct)).GetProperty("paths");
        foreach (var (path, method, permission) in new[]
                 {
                     ("/documents/{documentId}/verify", "post", Permissions.Lawyers.VerifyDocuments),
                     ("/documents/{documentId}/reject", "post", Permissions.Lawyers.RejectDocuments),
                     ("/documents/verification-history", "get", Permissions.Lawyers.ViewDocuments)
                 })
        {
            var operation = openApi.GetProperty("/api/v1/admin/lawyers/{lawyerId}" + path).GetProperty(method);
            var description = operation.GetProperty("description").GetString();
            Assert.Contains(Permissions.Lawyers.ViewDocuments, description, StringComparison.Ordinal);
            Assert.Contains(permission, description, StringComparison.Ordinal);
            Assert.True(operation.GetProperty("responses").TryGetProperty("200", out _));
            Assert.True(operation.GetProperty("responses").TryGetProperty("422", out _));
        }

        AdministrativeRole Role(string name, string code)
        {
            var role = AdministrativeRole.Create(name, name, null, null, [permissions[code]], roleCreator, now).Value;
            db.Add(role);
            return role;
        }

        UserAccount Account(int index, params AdministrativeRole[] roles)
        {
            var name = $"review-admin-{index}";
            var account = UserAccount.CreateAdmin(name, name.ToUpperInvariant(), name + "@example.test",
                name.ToUpperInvariant() + "@EXAMPLE.TEST", $"010998806{index:D2}", "fixture-hash", now).Value;
            Assert.True(account.ChangePassword("new-fixture-hash", now).IsSuccess);
            db.AddRange(account, AdministratorProfile.Create(account, name, roles, roleCreator, now).Value);
            return account;
        }

        LawyerDocument AddDocument(LawyerProfile parent, string name)
            => parent.AddDocument("IdentityVerification", "docs/" + name, name, "application/pdf", 8, now).Value;

        string Token(UserAccount account) => issuer.GenerateToken(account,
            new PasswordLifecycleState(null, false, false, PasswordChangeReason.None)).AccessToken;
    }

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode expected, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == expected, body);
        AssertPrivate(response);
        var errors = JsonSerializer.Deserialize<JsonElement>(body).GetProperty("errors");
        Assert.Contains(errors.EnumerateArray(), error => error.GetProperty("code").GetString() == code);
        return errors;
    }

    private static void AssertPrivate(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.True(response.Headers.CacheControl?.Private);
    }
}
