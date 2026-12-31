using System.Globalization;
using BuildingBlock.Application.Abstraction.Security;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Lawyers;

namespace LawyerPlatform.Application.Features.AccountLifecycle;

public sealed record LifecycleProfile(Guid Id, Guid UserAccountId, byte[] RowVersion,
    LawyerApprovalStatus? ApprovalStatus = null, string? ProfileImageKey = null)
{
    public bool Suspended => ApprovalStatus == LawyerApprovalStatus.Suspended;
}

public sealed record AccountSnapshot(Guid Id, AccountRole Role, AccountStatus Status, int CredentialVersion,
    DeactivationSource? DeactivatedBy, byte[] RowVersion)
{
    public static AccountSnapshot From(UserAccount account) => new(account.Id, account.Role, account.Status,
        account.CredentialVersion, account.DeactivatedBy, account.RowVersion);
}

public sealed record LifecycleAccount(AccountSnapshot Account, LifecycleProfile Profile, UserAccount? Tracked = null)
{
    public AccountStatus EffectiveStatus => Profile.Suspended ? AccountStatus.Suspended : Account.Status;
}

public interface IAccountLifecycleStore
{
    Task<Guid?> GetProfileIdAsync(AccountRole role, Guid userId, CancellationToken ct);
    Task<LifecycleAccount?> ReadAsync(AccountRole role, Guid profileId, bool forUpdate, CancellationToken ct);
    Task<bool> HasConsultationsAsync(AccountRole role, Guid profileId, bool openOnly, CancellationToken ct);
    Task<bool> LockForConsultationAsync(Guid lawyerId, Guid? clientId, CancellationToken ct);
}

internal sealed class AccountOwner(ICurrentUser user, IAccountLifecycleStore store, IPasswordLifecycleService passwords)
{
    public async Task<Result<LifecycleAccount>> ResolveAsync(bool? management, bool forUpdate, CancellationToken ct)
    {
        var limited = user.GetClaimValue(LawyerPlatformClaimTypes.Purpose) == LawyerPlatformClaimTypes.Management;
        var roleClaim = limited ? LawyerPlatformClaimTypes.AccountKind : LawyerPlatformClaimTypes.Role;
        if (!user.IsAuthenticated || user.UserId is not { } id || management.HasValue && management.Value != limited ||
            !Enum.TryParse<AccountRole>(user.GetClaimValue(roleClaim), out var role) || !AccountLifecyclePolicy.IsOwnerRole(role) ||
            !int.TryParse(user.GetClaimValue(LawyerPlatformClaimTypes.CredentialVersion), NumberStyles.None,
                CultureInfo.InvariantCulture, out var version))
            return Result<LifecycleAccount>.Fail(AccountErrors.InvalidSession);

        var profileId = await store.GetProfileIdAsync(role, id, ct);
        var state = profileId is { } key ? await store.ReadAsync(role, key, forUpdate, ct) : null;
        if (state is null || state.Account.Id != id || state.Account.Role != role ||
            state.Account.CredentialVersion != version ||
            state.Account.Status != (limited ? AccountStatus.Inactive : AccountStatus.Active))
            return Result<LifecycleAccount>.Fail(AccountErrors.InvalidSession);
        if (state.Profile.Suspended)
            return Result<LifecycleAccount>.Fail(AccountErrors.Suspended);
        if (state.Tracked is { } account && passwords.Evaluate(account).PasswordChangeRequired)
            return Result<LifecycleAccount>.Fail(AccountErrors.PasswordChangeRequired);

        return Result<LifecycleAccount>.Ok(state);
    }
}
