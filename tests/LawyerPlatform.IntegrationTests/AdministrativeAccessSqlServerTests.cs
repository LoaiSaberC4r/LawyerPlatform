using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using LawyerPlatform.Application.Abstractions.Seeding;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.ReferenceData;
using LawyerPlatform.Infrastructure;
using LawyerPlatform.Infrastructure.Administration;
using LawyerPlatform.Infrastructure.Persistence;
using LawyerPlatform.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LawyerPlatform.IntegrationTests;

[Collection(LawyerPlatformSqlServerTestGroup.Name)]
[Trait("Category", "SqlServerIntegration")]
public sealed class AdministrativeAccessSqlServerTests(LawyerPlatformSqlServerFixture fixture)
{
    private const string InitialPassword = "RbacInitialPassword1!";
    private const string NewPassword = "RbacChangedPassword2!";
    private const string ChangedAgain = "RbacChangedPassword3!";
    private const string ResetPassword = "RbacResetPassword4!";
    private const string Email = "rbac.administrator@example.test";
    private const string AdminPath = "/api/v1/admin";
    private const string AuthPath = "/api/v1/auth";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task RelationalConstraintsAndCatalogSynchronizationPreservePermissionHistory()
    {
        await using var context = fixture.CreateContext();
        var seeder = new PermissionCatalogSeeder(context);
        await seeder.SeedAsync(_ct);
        var current = await context.Permissions.SingleAsync(item => item.Code == Permissions.Lawyers.View, _ct);
        var orphanedCode = new Permission("Retired.TestDefinition");
        orphanedCode.Synchronize("Retired", "صلاحية متوقفة", "Retired test permission", "", "", 1, true);
        var actor = Guid.NewGuid();
        var role = AdministrativeRole.Create("دور قاعدة البيانات", "Relational constraint role", null, null,
            [current, orphanedCode], actor, DateTime.UtcNow).Value;
        var account = UserAccount.CreateAdmin("relational.admin", "RELATIONAL.ADMIN", "relational.admin@example.test",
            "RELATIONAL.ADMIN@EXAMPLE.TEST", "01234000775", "test-password-hash", DateTime.UtcNow).Value;
        var profile = AdministratorProfile.Create(account, "Relational Administrator", [role], actor, DateTime.UtcNow).Value;
        context.AddRange(orphanedCode, role, account, profile);
        await context.SaveChangesAsync(_ct);

        var effective = await new EffectivePermissionReader(context).ReadAsync(account.Id, _ct);
        Assert.Equal(Permissions.Lawyers.View, Assert.Single(effective));
        await seeder.SeedAsync(_ct);
        await seeder.SeedAsync(_ct);
        Assert.False(orphanedCode.IsActive);
        Assert.Equal(current.Id, await context.Permissions.Where(item => item.Code == Permissions.Lawyers.View)
            .Select(item => item.Id).SingleAsync(_ct));
        Assert.Equal(2, await context.AdministrativeRolePermissions.CountAsync(item => item.AdministrativeRoleId == role.Id, _ct));

        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO AdministratorRoles (AdministratorProfileId, AdministrativeRoleId, AssignedByUserId, AssignedOnUtc) VALUES ({profile.Id}, {role.Id}, {actor}, {DateTime.UtcNow})",
            _ct));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO AdministrativeRolePermissions (AdministrativeRoleId, PermissionId, AssignedOnUtc) VALUES ({role.Id}, {current.Id}, {DateTime.UtcNow})",
            _ct));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM AdministrativeRoles WHERE Id = {role.Id}", _ct));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM UserAccounts WHERE Id = {account.Id}", _ct));
    }

    [Fact]
    public async Task AdministrativeLifecycle_UsesCommittedPermissionsAndRevokesSupersededCredentials()
    {
        await using var factory = new CustomWebApplicationFactory(
            Path.Combine(Path.GetTempPath(), "LawyerPlatformTests", Guid.NewGuid().ToString("N")), fixture.ConnectionString);
        using var superAdmin = PhaseOneTestHelpers.CreateClient(factory);
        using var admin = PhaseOneTestHelpers.CreateClient(factory);
        using var secondSession = PhaseOneTestHelpers.CreateClient(factory);
        using var anonymous = PhaseOneTestHelpers.CreateClient(factory);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var seeder = scope.ServiceProvider.GetServices<ISeeder>().OfType<SuperAdminSeeder>().Single();
            await seeder.SeedAsync(_ct);
        }

        await Task.WhenAll(factory.Services.SynchronizePermissionCatalogAsync(_ct), factory.Services.SynchronizePermissionCatalogAsync(_ct));
        var superToken = await PhaseOneTestHelpers.LoginAndChangeAdminPasswordAsync(superAdmin, _ct);
        PhaseOneTestHelpers.UseToken(superAdmin, superToken);

        var superAccess = await GetAsync(superAdmin, AuthPath + "/me");
        Assert.True(superAccess.GetProperty("hasFullAccess").GetBoolean());
        Assert.Equal(JsonValueKind.Null, superAccess.GetProperty("administratorId").ValueKind);

        var catalog = await GetAsync(superAdmin, AdminPath + "/permissions");
        var permissions = catalog.EnumerateArray().SelectMany(group => group.GetProperty("permissions").EnumerateArray())
            .Where(permission => permission.GetProperty("isActive").GetBoolean())
            .ToDictionary(permission => permission.GetProperty("code").GetString()!, Id, StringComparer.Ordinal);
        Assert.Equal(PermissionCatalog.ActiveCodes.Order(StringComparer.Ordinal), permissions.Keys.Order(StringComparer.Ordinal));

        var lawyers = await CreateRoleAsync(superAdmin, "إدارة الاختبار", "RBAC lawyer manager",
            permissions[Permissions.Lawyers.View], permissions[Permissions.Lawyers.Approve], permissions[Permissions.Lawyers.Reject]);
        var support = await CreateRoleAsync(superAdmin, "دعم الاختبار", "RBAC support",
            permissions[Permissions.Clients.View], permissions[Permissions.Consultations.View]);
        var lawyerRolePath = AdminPath + $"/roles/{Id(lawyers)}";
        await ExpectAsync(superAdmin, HttpMethod.Post, AdminPath + "/roles",
            new { nameAr = "نسخة اختبار", nameEn = "  rbac lawyer manager  ", permissionIds = new[] { permissions[Permissions.Lawyers.View] } },
            HttpStatusCode.Conflict);
        Assert.Equal(2, (await GetAsync(superAdmin, AdminPath + "/roles?searchText=RBAC")).GetProperty("totalItems").GetInt32());

        var accountRequest = new
        {
            fullName = "RBAC Administrator", userName = "rbac.administrator", email = Email, phoneNumber = "01234000771",
            initialPassword = InitialPassword, confirmPassword = InitialPassword, roleIds = new[] { Id(lawyers) }
        };
        using (var invalid = await superAdmin.PostAsJsonAsync(AdminPath + "/administrators",
            accountRequest with { confirmPassword = "DifferentExamplePassword9!" }, _ct))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
            Assert.DoesNotContain(InitialPassword, await invalid.Content.ReadAsStringAsync(_ct), StringComparison.Ordinal);
        }

        await AssertCreationRollsBackAsync(superAdmin, accountRequest);
        var created = await SendAsync(superAdmin, HttpMethod.Post, AdminPath + "/administrators", accountRequest, HttpStatusCode.Created);
        var profileId = Id(created);
        var accountId = created.GetProperty("userAccountId").GetGuid();
        var profilePath = AdminPath + $"/administrators/{profileId}";
        Assert.Equal("Active", created.GetProperty("status").GetString());
        Assert.True(created.GetProperty("isFirstLogin").GetBoolean());
        Assert.False(created.TryGetProperty("credentialVersion", out _));
        Assert.DoesNotContain(InitialPassword, created.GetRawText(), StringComparison.Ordinal);
        await ExpectAsync(superAdmin, HttpMethod.Post, AdminPath + "/administrators", accountRequest, HttpStatusCode.Conflict);
        Assert.Equal(1, (await GetAsync(superAdmin, AdminPath + "/administrators?searchText=rbac")).GetProperty("totalItems").GetInt32());
        Assert.Equal(1, (await GetAsync(superAdmin, lawyerRolePath + "/administrators")).GetProperty("totalItems").GetInt32());

        var (lawyerId, documentId, lawyerRowVersion) = await SeedEligibleLawyerAsync(factory.MediaRootPath);
        var restricted = await LoginAsync(admin, Email, InitialPassword, true);
        PhaseOneTestHelpers.UseToken(admin, restricted);
        await ExpectAsync(admin, HttpMethod.Get, AdminPath + "/lawyers", null, HttpStatusCode.Forbidden);
        await ExpectAsync(admin, HttpMethod.Get, AuthPath + "/me", null, HttpStatusCode.Forbidden);
        await ExpectAsync(admin, HttpMethod.Post, AuthPath + "/change-password",
            new { currentPassword = InitialPassword, newPassword = NewPassword }, HttpStatusCode.Forbidden, "Auth.OtpVerificationRequired");
        await ExpectAsync(admin, HttpMethod.Post, AuthPath + "/change-password/request-otp",
            new { currentPassword = "IncorrectPassword8!" }, HttpStatusCode.Unauthorized);
        PhaseOneTestHelpers.UseToken(secondSession, restricted);

        var requests = await Task.WhenAll(
            admin.PostAsJsonAsync(AuthPath + "/change-password/request-otp", new { currentPassword = InitialPassword }, _ct),
            secondSession.PostAsJsonAsync(AuthPath + "/change-password/request-otp", new { currentPassword = InitialPassword }, _ct));
        var challenge = await ReadAsync(Assert.Single(requests, response => response.StatusCode == HttpStatusCode.Accepted));
        Assert.Single(requests, response => response.StatusCode == HttpStatusCode.TooManyRequests);
        foreach (var response in requests)
        {
            response.Dispose();
        }

        var requestId = challenge.GetProperty("requestId").GetGuid();
        var otp = GetOtp(factory, Email, change: true);
        await ExpectAsync(anonymous, HttpMethod.Post, AuthPath + "/forgot-password/verify-otp", new { requestId, otp },
            HttpStatusCode.UnprocessableEntity);
        await ExpectAsync(admin, HttpMethod.Post, AuthPath + "/change-password/verify-otp",
            new { requestId, otp = otp == "000000" ? "999999" : "000000" }, HttpStatusCode.UnprocessableEntity);
        var verifications = await Task.WhenAll(
            admin.PostAsJsonAsync(AuthPath + "/change-password/verify-otp", new { requestId, otp }, _ct),
            secondSession.PostAsJsonAsync(AuthPath + "/change-password/verify-otp", new { requestId, otp }, _ct));
        var verified = await ReadAsync(Assert.Single(verifications, response => response.StatusCode == HttpStatusCode.OK));
        Assert.Single(verifications, response => response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity);
        foreach (var response in verifications)
        {
            response.Dispose();
        }

        var changeToken = verified.GetProperty("changeToken").GetString();
        var confirmation = new { requestId, changeToken, newPassword = NewPassword, confirmPassword = NewPassword };
        var confirmations = await Task.WhenAll(
            admin.PostAsJsonAsync(AuthPath + "/change-password/confirm", confirmation, _ct),
            secondSession.PostAsJsonAsync(AuthPath + "/change-password/confirm", confirmation, _ct));
        Assert.Single(confirmations, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(confirmations, response => response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Unauthorized
            or HttpStatusCode.UnprocessableEntity);
        foreach (var response in confirmations)
        {
            response.Dispose();
        }

        await ExpectAsync(admin, HttpMethod.Get, AuthPath + "/me", null, HttpStatusCode.Unauthorized);
        var normal = await LoginAsync(admin, "rbac.administrator", NewPassword, false);
        PhaseOneTestHelpers.UseToken(admin, normal);
        await AssertPermissionsAsync(admin, Permissions.Lawyers.View, Permissions.Lawyers.Approve, Permissions.Lawyers.Reject);
        await GetAsync(admin, AdminPath + "/lawyers");
        await ExpectAsync(admin, HttpMethod.Get, AdminPath + "/clients", null, HttpStatusCode.Forbidden);
        await ExpectAsync(admin, HttpMethod.Get, AdminPath + $"/lawyers/{lawyerId}/documents/{documentId}/content", null, HttpStatusCode.Forbidden);
        await ExpectAsync(admin, HttpMethod.Post, AdminPath + "/administrators", accountRequest, HttpStatusCode.Forbidden);
        await ExpectAsync(admin, HttpMethod.Get, AdminPath + "/audit-logs", null, HttpStatusCode.Forbidden);
        await ExpectAsync(admin, HttpMethod.Get, AdminPath + "/roles", null, HttpStatusCode.Forbidden);
        var lawyerPath = AdminPath + $"/lawyers/{lawyerId}";
        var details = await GetAsync(superAdmin, lawyerPath);
        foreach (var document in details.GetProperty("documents").EnumerateArray())
        {
            var reviewed = await SendAsync(superAdmin, HttpMethod.Post, $"{lawyerPath}/documents/{Id(document)}/verify",
                new { rowVersion = Version(document) }, HttpStatusCode.OK);
            lawyerRowVersion = reviewed.GetProperty("lawyerRowVersion").GetString()!;
        }

        var viewOnlyDetails = await GetAsync(admin, lawyerPath);
        Assert.True(viewOnlyDetails.GetProperty("documentVerification").GetProperty("isFullyVerified").GetBoolean());
        Assert.All(viewOnlyDetails.GetProperty("documents").EnumerateArray(), document =>
        {
            Assert.Equal(JsonValueKind.Null, document.GetProperty("verificationStatus").ValueKind);
            Assert.Equal(JsonValueKind.Null, document.GetProperty("reviewedOnUtc").ValueKind);
            Assert.Equal(JsonValueKind.Null, document.GetProperty("rejectionReason").ValueKind);
        });
        await ExpectAsync(admin, HttpMethod.Get, lawyerPath + "/documents/verification-history", null, HttpStatusCode.Forbidden);
        var approved = await SendAsync(admin, HttpMethod.Post, AdminPath + $"/lawyers/{lawyerId}/approve",
            new { rowVersion = lawyerRowVersion }, HttpStatusCode.OK);
        Assert.Equal("Approved", approved.GetProperty("approvalStatus").GetString());

        await ExpectAsync(superAdmin, HttpMethod.Put, lawyerRolePath + "/permissions",
            new { rowVersion = Version(lawyers), permissionIds = new[] { permissions[Permissions.Lawyers.View] } }, HttpStatusCode.NoContent);
        await ExpectAsync(superAdmin, HttpMethod.Post, lawyerRolePath + "/deactivate",
            new { rowVersion = Version(lawyers) }, HttpStatusCode.Conflict);
        await ExpectAsync(admin, HttpMethod.Post, AdminPath + $"/lawyers/{lawyerId}/approve",
            new { rowVersion = Version(approved) }, HttpStatusCode.Forbidden);
        await AssertPermissionsAsync(admin, Permissions.Lawyers.View);

        await SetRoleStatusAsync(superAdmin, lawyerRolePath, "deactivate");
        await AssertPermissionsAsync(admin);
        await ExpectAsync(admin, HttpMethod.Get, AdminPath + "/lawyers", null, HttpStatusCode.Forbidden);
        var retainedRole = Assert.Single((await GetAsync(superAdmin, profilePath)).GetProperty("roles").EnumerateArray());
        Assert.Equal(Id(lawyers), Id(retainedRole));
        Assert.False(retainedRole.GetProperty("isActive").GetBoolean());
        await ExpectAsync(superAdmin, HttpMethod.Put, profilePath + "/roles",
            new { rowVersion = Version(created), roleIds = new[] { Id(lawyers), Id(support) } }, HttpStatusCode.NoContent);
        await AssertPermissionsAsync(admin, Permissions.Clients.View, Permissions.Consultations.View);
        await SetRoleStatusAsync(superAdmin, lawyerRolePath, "activate");
        await AssertPermissionsAsync(admin, Permissions.Lawyers.View, Permissions.Clients.View, Permissions.Consultations.View);
        await SetRoleStatusAsync(superAdmin, lawyerRolePath, "deactivate");
        await AssertPermissionsAsync(admin, Permissions.Clients.View, Permissions.Consultations.View);
        await AssertConcurrentAssignmentRejectsInactiveRoleAsync(superAdmin, accountRequest with
        {
            userName = "rbac.inactive.assign", email = "rbac.inactive.assign@example.test", phoneNumber = "01234000772",
            roleIds = new[] { Id(support) }
        }, Id(support));
        await SetRoleStatusAsync(superAdmin, AdminPath + $"/roles/{Id(support)}", "activate");

        PhaseOneTestHelpers.UseToken(secondSession, normal);
        await CompleteChangeAsync(factory, admin, NewPassword, ChangedAgain);
        await ExpectAsync(secondSession, HttpMethod.Get, AuthPath + "/me", null, HttpStatusCode.Unauthorized);
        PhaseOneTestHelpers.UseToken(admin, await LoginAsync(admin, Email, ChangedAgain, false));
        var active = await GetAsync(superAdmin, profilePath);
        Assert.NotEqual(JsonValueKind.Null, active.GetProperty("lastLoginOnUtc").ValueKind);
        await ExpectAsync(superAdmin, HttpMethod.Post, profilePath + "/suspend",
            new { rowVersion = Version(active), reason = "Controlled test" }, HttpStatusCode.NoContent);
        await ExpectAsync(admin, HttpMethod.Get, AuthPath + "/me", null, HttpStatusCode.Unauthorized);
        await ExpectAsync(anonymous, HttpMethod.Post, AuthPath + "/login", new { userNameOrEmail = Email, password = ChangedAgain },
            HttpStatusCode.Forbidden, "Account.Suspended");
        await ExpectAsync(superAdmin, HttpMethod.Post, profilePath + "/reactivate",
            new { rowVersion = Version(await GetAsync(superAdmin, profilePath)) }, HttpStatusCode.NoContent);
        await ExpectAsync(admin, HttpMethod.Get, AuthPath + "/me", null, HttpStatusCode.Unauthorized);
        PhaseOneTestHelpers.UseToken(admin, await LoginAsync(admin, Email, ChangedAgain, false));

        await ExpectAsync(superAdmin, HttpMethod.Post, profilePath + "/reset-password",
            new { rowVersion = Version(await GetAsync(superAdmin, profilePath)), initialPassword = ResetPassword, confirmPassword = ResetPassword },
            HttpStatusCode.NoContent);
        await ExpectAsync(admin, HttpMethod.Get, AuthPath + "/me", null, HttpStatusCode.Unauthorized);
        PhaseOneTestHelpers.UseToken(admin, await LoginAsync(admin, Email, ResetPassword, true));
        await CompleteChangeAsync(factory, admin, ResetPassword, NewPassword);
        await ExpectAsync(admin, HttpMethod.Get, AuthPath + "/me", null, HttpStatusCode.Unauthorized);
        PhaseOneTestHelpers.UseToken(admin, await LoginAsync(admin, Email, NewPassword, false));

        var recovery = await SendAsync(anonymous, HttpMethod.Post, AuthPath + "/forgot-password/request-otp", new { email = Email },
            HttpStatusCode.Accepted);
        var recoveryId = recovery.GetProperty("requestId").GetGuid();
        var recoveryOtp = GetOtp(factory, Email, change: false);
        await ExpectAsync(admin, HttpMethod.Post, AuthPath + "/change-password/verify-otp", new { requestId = recoveryId, otp = recoveryOtp },
            HttpStatusCode.UnprocessableEntity);
        var recovered = await SendAsync(anonymous, HttpMethod.Post, AuthPath + "/forgot-password/verify-otp",
            new { requestId = recoveryId, otp = recoveryOtp }, HttpStatusCode.OK);
        await ExpectAsync(anonymous, HttpMethod.Post, AuthPath + "/forgot-password/reset", new
        {
            requestId = recoveryId, resetToken = recovered.GetProperty("resetToken").GetString(),
            newPassword = ChangedAgain, confirmPassword = ChangedAgain
        }, HttpStatusCode.OK);
        await ExpectAsync(admin, HttpMethod.Get, AuthPath + "/me", null, HttpStatusCode.Unauthorized);
        PhaseOneTestHelpers.UseToken(admin, await LoginAsync(admin, Email, ChangedAgain, false));

        const string replacementEmail = "rbac.replacement@example.test";
        var pending = await SendAsync(admin, HttpMethod.Post, AuthPath + "/change-password/request-otp",
            new { currentPassword = ChangedAgain }, HttpStatusCode.Accepted);
        var pendingId = pending.GetProperty("requestId").GetGuid();
        var pendingOtp = GetOtp(factory, Email, change: true);
        await SendAsync(superAdmin, HttpMethod.Post, AdminPath + "/administrators", accountRequest with
        {
            fullName = "Second Administrator", userName = "secondary.administrator", email = "secondary.administrator@example.test",
            phoneNumber = "01234000774", roleIds = new[] { Id(support) }
        }, HttpStatusCode.Created);
        PhaseOneTestHelpers.UseToken(secondSession, await LoginAsync(secondSession, "secondary.administrator", InitialPassword, true));
        await ExpectAsync(secondSession, HttpMethod.Post, AuthPath + "/change-password/verify-otp",
            new { requestId = pendingId, otp = pendingOtp }, HttpStatusCode.UnprocessableEntity);
        await ExpectAsync(superAdmin, HttpMethod.Put, profilePath, new
        {
            accountRequest.fullName, accountRequest.userName, email = replacementEmail, accountRequest.phoneNumber,
            rowVersion = Version(await GetAsync(superAdmin, profilePath))
        }, HttpStatusCode.NoContent);
        await ExpectAsync(admin, HttpMethod.Get, AuthPath + "/me", null, HttpStatusCode.Unauthorized);
        PhaseOneTestHelpers.UseToken(admin, await LoginAsync(admin, replacementEmail, ChangedAgain, false));
        await ExpectAsync(admin, HttpMethod.Post, AuthPath + "/change-password/verify-otp",
            new { requestId = pendingId, otp = pendingOtp }, HttpStatusCode.UnprocessableEntity);

        var rolesVersion = Version(await GetAsync(superAdmin, profilePath));
        PhaseOneTestHelpers.UseToken(secondSession, superToken);
        var writes = await Task.WhenAll(
            superAdmin.PutAsJsonAsync(profilePath + "/roles", new { rowVersion = rolesVersion, roleIds = Array.Empty<Guid>() }, _ct),
            secondSession.PutAsJsonAsync(profilePath + "/roles", new { rowVersion = rolesVersion, roleIds = new[] { Id(support) } }, _ct));
        Assert.Single(writes, response => response.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(writes, response => response.StatusCode == HttpStatusCode.Conflict);
        foreach (var response in writes)
        {
            response.Dispose();
        }

        await ExpectAsync(superAdmin, HttpMethod.Put, profilePath + "/roles",
            new { rowVersion = Version(await GetAsync(superAdmin, profilePath)), roleIds = Array.Empty<Guid>() }, HttpStatusCode.NoContent);
        await AssertPermissionsAsync(admin);
        await ExpectAsync(superAdmin, HttpMethod.Post, profilePath + "/revoke-sessions",
            new { rowVersion = Version(await GetAsync(superAdmin, profilePath)) }, HttpStatusCode.NoContent);
        await ExpectAsync(admin, HttpMethod.Get, AuthPath + "/me", null, HttpStatusCode.Unauthorized);
        PhaseOneTestHelpers.UseToken(admin, await LoginAsync(admin, replacementEmail, ChangedAgain, false));
        await ExpectAsync(superAdmin, HttpMethod.Post, profilePath + "/deactivate",
            new { rowVersion = Version(await GetAsync(superAdmin, profilePath)), reason = "Controlled test" }, HttpStatusCode.NoContent);
        await ExpectAsync(superAdmin, HttpMethod.Post, profilePath + "/activate",
            new { rowVersion = Version(await GetAsync(superAdmin, profilePath)) }, HttpStatusCode.NoContent);
        await ExpectAsync(admin, HttpMethod.Get, AuthPath + "/me", null, HttpStatusCode.Unauthorized);

        var logs = await GetAsync(superAdmin, AdminPath + $"/audit-logs?actorUserId={accountId}");
        var actions = logs.GetProperty("items").EnumerateArray().ToDictionary(
            item => Id(item), item => item.GetProperty("action").GetString());
        Assert.Contains("Administrator.PasswordChanged", actions.Values);
        Assert.Contains("Administrator.PasswordRecovered", actions.Values);
        Assert.Contains("Administrator.LoginSucceeded", actions.Values);
        var legalAuditId = actions.Single(pair => pair.Value == "Lawyer.Approved").Key;
        var legalAudit = await GetAsync(superAdmin, AdminPath + $"/audit-logs/{legalAuditId}");
        Assert.Equal("Admin", legalAudit.GetProperty("actorRole").GetString());
        Assert.Equal("Approved", legalAudit.GetProperty("newValues").GetProperty("status").GetString());
        Assert.DoesNotContain(Email, legalAudit.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(NewPassword, legalAudit.GetRawText(), StringComparison.Ordinal);

        await using var context = fixture.CreateContext();
        var persisted = await context.PasswordResetChallenges.AsNoTracking().SingleAsync(item => item.Id == requestId, _ct);
        Assert.Equal(1, persisted.FailedAttemptCount);
        Assert.True(persisted.IsConsumed);
        Assert.Equal(PasswordChallengePurpose.ChangePassword, persisted.Purpose);
        Assert.NotNull((await context.PasswordResetChallenges.AsNoTracking().SingleAsync(item => item.Id == pendingId, _ct)).InvalidatedOnUtc);
        Assert.DoesNotContain(otp, persisted.OtpHash, StringComparison.Ordinal);
        Assert.DoesNotContain(changeToken!, persisted.ResetTokenHash!, StringComparison.Ordinal);
        Assert.Equal(accountId, (await context.LawyerApprovalStatusHistory.SingleAsync(item => item.LawyerProfileId == lawyerId &&
            item.NewStatus == LawyerApprovalStatus.Approved, _ct)).ChangedByUserId);
    }

    private async Task AssertCreationRollsBackAsync(HttpClient client, object body)
    {
        await using var context = fixture.CreateContext();
        await context.Database.ExecuteSqlRawAsync("""
            ALTER TABLE [AdministrativeAuditLogs] ADD CONSTRAINT [CK_RbacTest_AdministrativeAudit]
            CHECK ([Action] <> N'Administrator.Created')
            """, _ct);
        try
        {
            await ExpectAsync(client, HttpMethod.Post, AdminPath + "/administrators", body, HttpStatusCode.InternalServerError);
            Assert.False(await context.UserAccounts.AnyAsync(item => item.Email == Email, _ct));
            Assert.False(await context.AdministratorProfiles.AnyAsync(item => item.FullName == "RBAC Administrator", _ct));
        }
        finally
        {
            await context.Database.ExecuteSqlRawAsync(
                "ALTER TABLE [AdministrativeAuditLogs] DROP CONSTRAINT [CK_RbacTest_AdministrativeAudit]", _ct);
        }
    }

    private async Task AssertConcurrentAssignmentRejectsInactiveRoleAsync(HttpClient client, object body, Guid roleId)
    {
        await using var context = fixture.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(_ct);
        var role = await context.AdministrativeRoles.SingleAsync(item => item.Id == roleId, _ct);
        Assert.True(role.Deactivate(DateTime.UtcNow).IsSuccess);
        await context.SaveChangesAsync(_ct);
        var assignment = client.PostAsJsonAsync(AdminPath + "/administrators", body, _ct);
        await transaction.CommitAsync(_ct);
        using var response = await assignment;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        await PhaseOneTestHelpers.AssertProblemCodeAsync(response, "AdministrativeRole.Inactive", _ct);
    }

    private async Task<(Guid LawyerId, Guid DocumentId, string RowVersion)> SeedEligibleLawyerAsync(string mediaRoot)
    {
        const int locationId = 25110;
        await using var context = fixture.CreateContext();
        context.AddRange(
            Governorate.Create(locationId, "محافظة اختبار التصريح", "RBAC Test Governorate", 1).Value,
            City.Create(locationId, locationId, "مدينة اختبار التصريح", "RBAC Test City", 1).Value,
            Area.Create(locationId, locationId, "منطقة اختبار التصريح", "RBAC Test Area", 1).Value,
            LegalSpecialization.Create(locationId, "تخصص اختبار التصريح", "RBAC Test Specialization", 1).Value);
        var now = DateTime.UtcNow;
        var account = UserAccount.CreateLawyer("rbac.lawyer", "RBAC.LAWYER", "rbac.lawyer@example.test",
            "RBAC.LAWYER@EXAMPLE.TEST", "01234000773", "test-password-hash", now).Value;
        var lawyer = LawyerProfile.Create(account, "RBAC Lawyer").Value;
        Assert.True(lawyer.UpdateProfessionalProfile("RBAC Lawyer", "Attorney", null, 8, "LAW-RBAC-1").IsSuccess);
        Assert.True(lawyer.UpsertPrimaryOffice(locationId, locationId, locationId, "Test office", null).IsSuccess);
        Assert.True(lawyer.ReplaceSpecializations([locationId]).IsSuccess);
        Guid documentId = default;
        foreach (var documentType in new[] { "IdentityVerification", "ProfessionalMembership" })
        {
            var key = $"lawyers/{lawyer.Id:N}/documents/{Guid.NewGuid():N}.pdf";
            var file = Path.Combine(mediaRoot, key);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, "%PDF-1.4", _ct);
            var document = lawyer.AddDocument(documentType, key, "file.pdf", "application/pdf", 8, now);
            Assert.True(document.IsSuccess);
            documentId = document.Value.Id;
        }

        Assert.True(lawyer.SubmitForApproval(account.Id, true, true, now).IsSuccess);
        context.Add(lawyer);
        await context.SaveChangesAsync(_ct);
        return (lawyer.Id, documentId, Convert.ToBase64String(lawyer.RowVersion));
    }

    private async Task CompleteChangeAsync(CustomWebApplicationFactory factory, HttpClient client, string currentPassword, string newPassword)
    {
        var request = await SendAsync(client, HttpMethod.Post, AuthPath + "/change-password/request-otp",
            new { currentPassword }, HttpStatusCode.Accepted);
        var requestId = request.GetProperty("requestId").GetGuid();
        var otp = GetOtp(factory, Email, change: true);
        var verified = await SendAsync(client, HttpMethod.Post, AuthPath + "/change-password/verify-otp",
            new { requestId, otp }, HttpStatusCode.OK);
        await ExpectAsync(client, HttpMethod.Post, AuthPath + "/change-password/confirm", new
        {
            requestId, changeToken = verified.GetProperty("changeToken").GetString(), newPassword, confirmPassword = newPassword
        }, HttpStatusCode.OK);
    }

    private async Task<string> LoginAsync(HttpClient client, string identifier, string password, bool restricted)
    {
        using var login = await PhaseOneTestHelpers.LoginAsync(client, identifier, password, _ct);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await ReadAsync(login);
        Assert.Equal("Admin", body.GetProperty("role").GetString());
        Assert.Equal(restricted, body.GetProperty("passwordChangeRequired").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("passwordExpiresOnUtc").ValueKind);
        Assert.False(body.GetProperty("passwordExpired").GetBoolean());
        return body.GetProperty("accessToken").GetString()!;
    }

    private async Task AssertPermissionsAsync(HttpClient client, params string[] expected)
    {
        using var response = await client.GetAsync(AuthPath + "/me", _ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var current = await ReadAsync(response);
        Assert.Equal(expected.Length > 0, current.GetProperty("hasAdministrativeAccess").GetBoolean());
        Assert.Equal(expected.Order(StringComparer.Ordinal), current.GetProperty("permissions").EnumerateArray()
            .Select(item => item.GetString()).Order(StringComparer.Ordinal));
    }

    private async Task<JsonElement> CreateRoleAsync(HttpClient client, string nameAr, string nameEn, params Guid[] permissionIds)
        => await SendAsync(client, HttpMethod.Post, AdminPath + "/roles", new { nameAr, nameEn, permissionIds }, HttpStatusCode.Created);

    private async Task SetRoleStatusAsync(HttpClient client, string path, string status)
        => await ExpectAsync(client, HttpMethod.Post, path + "/" + status,
            new { rowVersion = Version(await GetAsync(client, path)) }, HttpStatusCode.NoContent);

    private async Task<JsonElement> GetAsync(HttpClient client, string path)
        => await SendAsync(client, HttpMethod.Get, path, null, HttpStatusCode.OK);

    private async Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string path, object? body, HttpStatusCode expected)
    {
        using var response = await SendRequestAsync(client, method, path, body);
        Assert.True(response.StatusCode == expected, $"{method} {path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(_ct)}");
        return await ReadAsync(response);
    }

    private async Task ExpectAsync(HttpClient client, HttpMethod method, string path, object? body,
        HttpStatusCode expected, string? code = null)
    {
        using var response = await SendRequestAsync(client, method, path, body);
        Assert.True(response.StatusCode == expected, $"{method} {path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(_ct)}");
        if (code is not null)
        {
            await PhaseOneTestHelpers.AssertProblemCodeAsync(response, code, _ct);
        }
    }

    private async Task<HttpResponseMessage> SendRequestAsync(HttpClient client, HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(request, _ct);
    }

    private Task<JsonElement> ReadAsync(HttpResponseMessage response) => response.Content.ReadFromJsonAsync<JsonElement>(_ct);

    private static Guid Id(JsonElement item) => item.GetProperty("id").GetGuid();

    private static string Version(JsonElement item) => item.GetProperty("rowVersion").GetString()!;

    private static string GetOtp(CustomWebApplicationFactory factory, string email, bool change)
    {
        var sender = factory.Services.GetRequiredService<TestPasswordResetEmailSender>();
        var marker = change ? "Password Change Code" : "Password Reset Code";
        var message = sender.Messages.Last(item => item.Subject.Contains(marker, StringComparison.Ordinal) && item.To.Single() == email);
        return Regex.Match(message.HtmlBody!, "(?<![0-9])[0-9]{6}(?![0-9])").Value;
    }
}
