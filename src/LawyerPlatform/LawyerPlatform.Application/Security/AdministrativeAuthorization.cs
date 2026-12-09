using System.Globalization;
using BuildingBlock.Application.Abstraction.Security;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;

namespace LawyerPlatform.Application.Security;

public interface IEffectivePermissionReader
{
    Task<IReadOnlySet<string>> ReadAsync(Guid accountId, CancellationToken cancellationToken);
}

public interface IPermissionChecker
{
    Task<Error?> CheckAsync(string permission, CancellationToken cancellationToken);
}

internal sealed class AdministrativeAuthorization(
    ICurrentUser currentUser,
    IUserAuthenticationStateReader stateReader,
    IEffectivePermissionReader permissions) : IPermissionChecker
{
    public Task<Error?> CheckAsync(string permission, CancellationToken cancellationToken)
        => CheckAllAsync([permission], cancellationToken);

    internal async Task<Error?> CheckAllAsync(IReadOnlyList<string> requiredPermissions, CancellationToken cancellationToken)
    {
        var (state, error) = await GetActorAsync(false, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (requiredPermissions.Count == 0 ||
            requiredPermissions.Any(permission => !PermissionCatalog.IsSupported(permission)))
        {
            return AdministrationErrors.AccessDenied;
        }

        if (state!.Role == AccountRole.SuperAdmin)
        {
            return null;
        }

        var effective = await permissions.ReadAsync(state.UserAccountId, cancellationToken);
        return requiredPermissions.All(effective.Contains) ? null : AdministrationErrors.AccessDenied;
    }

    public async Task<(UserAuthenticationState? State, Error? Error)> GetActorAsync(
        bool allowPasswordChangeRequired, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || currentUser.UserId is not { } userId || userId == Guid.Empty ||
            !int.TryParse(currentUser.GetClaimValue(LawyerPlatformClaimTypes.CredentialVersion), NumberStyles.None,
                CultureInfo.InvariantCulture, out var version))
        {
            return (null, Error.Unauthorized(ErrorCodes.Common.Unauthorized, string.Empty));
        }

        var state = await stateReader.ReadAsync(userId, cancellationToken);
        if (state is null || state.Status != AccountStatus.Active || state.CredentialVersion != version ||
            !string.Equals(currentUser.GetClaimValue(LawyerPlatformClaimTypes.Role), state.Role.ToString(), StringComparison.Ordinal))
        {
            return (null, Error.Unauthorized(ErrorCodes.Common.Unauthorized, string.Empty));
        }

        if (state.Role is not (AccountRole.Admin or AccountRole.SuperAdmin))
        {
            return (null, AdministrationErrors.AccessDenied);
        }

        if (!allowPasswordChangeRequired && (state.IsFirstLogin ||
            !string.Equals(currentUser.GetClaimValue(LawyerPlatformClaimTypes.PasswordChangeRequired),
                "false", StringComparison.OrdinalIgnoreCase)))
        {
            return (null, AccountErrors.PasswordChangeRequired);
        }

        return (state, null);
    }
}
