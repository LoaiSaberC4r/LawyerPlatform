using BuildingBlock.Application.Abstraction.Security;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;

namespace LawyerPlatform.UnitTests.Auth;

public sealed class AdministrativeAuthorizationTests
{
    [Theory]
    [InlineData(AccountRole.SuperAdmin, Permissions.Lawyers.Approve, false, 1, null)]
    [InlineData(AccountRole.SuperAdmin, "Lawyers.Unknown", false, 1, "Permission.AccessDenied")]
    [InlineData(AccountRole.Admin, Permissions.Lawyers.View, false, 1, null)]
    [InlineData(AccountRole.Admin, Permissions.Lawyers.ViewDocuments, false, 1, "Permission.AccessDenied")]
    [InlineData(AccountRole.Admin, Permissions.Lawyers.View, true, 1, "Account.PasswordChangeRequired")]
    [InlineData(AccountRole.Admin, Permissions.Lawyers.View, false, 2, ErrorCodes.Common.Unauthorized)]
    [InlineData(AccountRole.Client, Permissions.Lawyers.View, false, 1, "Permission.AccessDenied")]
    public async Task AuthorizationRequiresKnownPermissionAndCurrentEligibleIdentity(AccountRole role, string code,
        bool firstLogin, int currentVersion, string? expectedError)
    {
        var id = Guid.NewGuid();
        var current = new CurrentUser(id, role);
        var state = new UserAuthenticationState(id, AccountStatus.Active, currentVersion, role, firstLogin);
        var authorization = new AdministrativeAuthorization(current, new Reader(state), new PermissionReader());
        var result = await authorization.CheckAsync(code, TestContext.Current.CancellationToken);
        Assert.Equal(expectedError, result?.Code);
    }

    [Theory]
    [InlineData(AccountRole.SuperAdmin, null, "Permission.AccessDenied")]
    [InlineData(AccountRole.SuperAdmin, "Lawyers.Unknown", "Permission.AccessDenied")]
    [InlineData(AccountRole.Admin, Permissions.Lawyers.Export, "Permission.AccessDenied")]
    [InlineData(AccountRole.SuperAdmin, Permissions.Lawyers.Export, null)]
    public async Task MultiplePermissionsFailClosedAndCheckAll(AccountRole role, string? second, string? errorCode)
    {
        var id = Guid.NewGuid();
        var state = new UserAuthenticationState(id, AccountStatus.Active, 1, role, false);
        var authorization = new AdministrativeAuthorization(new CurrentUser(id, role), new Reader(state), new PermissionReader());
        var result = await authorization.CheckAllAsync(second is null ? [] : [Permissions.Lawyers.View, second],
            TestContext.Current.CancellationToken);
        Assert.Equal(errorCode, result?.Code);
    }

    private sealed class Reader(UserAuthenticationState state) : IUserAuthenticationStateReader
    {
        public Task<UserAuthenticationState?> ReadAsync(Guid userAccountId, CancellationToken cancellationToken)
            => Task.FromResult<UserAuthenticationState?>(state);
    }

    private sealed class PermissionReader : IEffectivePermissionReader
    {
        public Task<IReadOnlySet<string>> ReadAsync(Guid accountId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlySet<string>>(new HashSet<string>(StringComparer.Ordinal) { Permissions.Lawyers.View });
    }

    private sealed class CurrentUser(Guid id, AccountRole role) : ICurrentUser
    {
        public Guid? UserId => id;
        public bool IsAuthenticated => true;
        public string? UserName => null;
        public string? Email => null;
        public IReadOnlyCollection<string> Roles => [role.ToString()];
        public IReadOnlyCollection<string> Permissions => [LawyerPlatform.Application.Security.Permissions.Lawyers.ViewDocuments];

        public string? GetClaimValue(string claimType) => claimType switch
        {
            LawyerPlatformClaimTypes.Role => role.ToString(),
            LawyerPlatformClaimTypes.CredentialVersion => "1",
            LawyerPlatformClaimTypes.PasswordChangeRequired => "false",
            _ => null
        };

        public IReadOnlyCollection<string> GetClaimValues(string claimType)
            => GetClaimValue(claimType) is { } value ? [value] : [];
    }
}
