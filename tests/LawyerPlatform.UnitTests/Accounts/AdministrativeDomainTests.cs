using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;

namespace LawyerPlatform.UnitTests.Accounts;

public sealed class AdministrativeDomainTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void AccountLifecycleRevokesCredentialsWithoutRestoringOldSessions()
    {
        var account = CreateAccount();
        Assert.Equal(4, (int)account.Role);
        Assert.Equal(1, account.CredentialVersion);
        Assert.True(account.IsFirstLogin);
        Assert.True(account.Activate(Now).IsFailure);
        Assert.True(account.ChangePassword("changed-hash", Now).IsSuccess);
        Assert.False(account.IsFirstLogin);
        Assert.True(account.Suspend(Now).IsSuccess);
        Assert.Equal(3, account.CredentialVersion);
        Assert.True(account.Deactivate(Now).IsFailure);
        Assert.True(account.Reactivate(Now).IsSuccess);
        Assert.Equal(3, account.CredentialVersion);
        Assert.True(account.Deactivate(Now).IsSuccess);
        Assert.True(account.ResetPassword("reset-hash", Now.AddHours(1)).IsSuccess);
        Assert.Equal(5, account.CredentialVersion);
        Assert.Equal(AccountStatus.Inactive, account.Status);
        Assert.True(account.IsFirstLogin);
        Assert.Equal(Now.AddHours(1), account.PasswordChangedOnUtc);
        Assert.True(account.Activate(Now).IsSuccess);
        Assert.Equal(5, account.CredentialVersion);
    }

    [Fact]
    public void ProfilePreservesInactiveAssignmentsAndRejectsNewOnes()
    {
        var actor = Guid.NewGuid();
        var role = CreateRole(actor);
        var another = CreateRole(actor);
        var account = CreateAccount();
        Assert.True(AdministratorProfile.Create(account, "Admin", [], actor, Now).IsFailure);
        Assert.True(AdministratorProfile.Create(account, "Admin", [role, role], actor, Now).IsFailure);
        var profile = AdministratorProfile.Create(account, "Admin", [role], actor, Now).Value;
        Assert.True(role.Deactivate(Now).IsSuccess);
        Assert.True(another.Deactivate(Now).IsSuccess);
        Assert.True(profile.ReplaceRoles([role], actor, Now).IsSuccess);
        Assert.Equal(Now, Assert.Single(profile.Roles).AssignedOnUtc);
        Assert.True(profile.ReplaceRoles([role, another], actor, Now).IsFailure);
        Assert.True(profile.ReplaceRoles([], actor, Now).IsSuccess);
        Assert.Empty(profile.Roles);
        Assert.True(profile.ReplaceRoles([role], actor, Now).IsFailure);
    }

    [Fact]
    public void RoleReplacementRequiresActivePermissionAndPreservesRetainedLinks()
    {
        var permission = CreatePermission("Lawyers.View");
        var second = CreatePermission("Clients.View");
        var actor = Guid.NewGuid();
        Assert.True(AdministrativeRole.Create("اسم", "Role", null, null, [permission, permission], actor, Now).IsFailure);
        var role = AdministrativeRole.Create(" اسم ", " Role ", null, null, [permission, second], actor, Now).Value;
        Assert.Equal("ROLE", role.NormalizedNameEn);
        Assert.True(role.ReplacePermissions([permission], Now.AddMinutes(1)).IsSuccess);
        Assert.Equal(Now, Assert.Single(role.Permissions).AssignedOnUtc);
        permission.Retire();
        Assert.True(role.ReplacePermissions([permission], Now).IsFailure);
        Assert.True(role.Deactivate(Now).IsSuccess);
        Assert.Single(role.Permissions);
        Assert.True(role.Deactivate(Now).IsFailure);
        Assert.True(role.Activate(Now).IsSuccess);
    }

    [Fact]
    public void ChallengeIsBoundToCurrentAccountPurposeAndCredentials()
    {
        var account = CreateAccount();
        var challenge = PasswordResetChallenge.Create(Guid.NewGuid(), account.Id, "hash", Now, Now.AddMinutes(5),
            PasswordChallengePurpose.ChangePassword, account.CredentialVersion).Value;

        Assert.True(challenge.Matches(account, PasswordChallengePurpose.ChangePassword));
        Assert.False(challenge.Matches(account, PasswordChallengePurpose.ForgotPassword));
        Assert.False(challenge.Matches(CreateAccount(), PasswordChallengePurpose.ChangePassword));
        Assert.True(account.RevokeSessions(Now).IsSuccess);
        Assert.False(challenge.Matches(account, PasswordChallengePurpose.ChangePassword));
    }

    private static UserAccount CreateAccount()
        => UserAccount.CreateAdmin("admin", "ADMIN", "admin@example.test", "ADMIN@EXAMPLE.TEST", "01234567890", "hash", Now).Value;

    private static AdministrativeRole CreateRole(Guid actor)
        => AdministrativeRole.Create("دور", "Role", null, null, [CreatePermission("Lawyers.View")], actor, Now).Value;

    private static Permission CreatePermission(string code)
    {
        var permission = new Permission(code);
        permission.Synchronize("Test", "صلاحية", "Permission", "", "", 1, true);
        return permission;
    }
}
