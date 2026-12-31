using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Persistence;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;

namespace LawyerPlatform.Application.Features.AccountLifecycle;

public sealed record AccountLifecycleResponse(string AccountStatus, string? DeactivationSource, bool CanDeactivate,
    bool CanReactivate, bool CanHardDelete, bool HasOpenConsultations, bool HasConsultationHistory,
    IReadOnlyList<string> BlockingReasons);

public sealed record GetAccountLifecycleQuery : IQuery<AccountLifecycleResponse>;
public sealed record DeactivateAccountCommand : ICommand<bool>, ITransactionalCommand<LawyerPlatformWritePersistence>;
public sealed record ReactivateAccountCommand : ICommand<bool>, ITransactionalCommand<LawyerPlatformWritePersistence>;

// Suspension and deactivation are distinct privileges. The catalog has no delegated deactivation grant.
public sealed record AdminDeactivateAccountCommand(AccountRole Role, Guid ProfileId, string RowVersion)
    : ICommand<bool>, ITransactionalCommand<LawyerPlatformWritePersistence>, ISuperAdminRequest;

public sealed record AdminReactivateLawyerAccountCommand(Guid ProfileId, string RowVersion)
    : ICommand<bool>, ITransactionalCommand<LawyerPlatformWritePersistence>, IPermissionRequest
{
    string IPermissionRequest.RequiredPermission => Permissions.Lawyers.Reactivate;
}

internal sealed class AccountLifecycleHandlers(AccountOwner owner, IAccountLifecycleStore store,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork, IDateTimeProvider clock, AdministrativeAuditWriter audit)
    : IQueryHandler<GetAccountLifecycleQuery, AccountLifecycleResponse>,
      ICommandHandler<DeactivateAccountCommand, bool>, ICommandHandler<ReactivateAccountCommand, bool>,
      ICommandHandler<AdminDeactivateAccountCommand, bool>, ICommandHandler<AdminReactivateLawyerAccountCommand, bool>
{
    public async Task<Result<AccountLifecycleResponse>> Handle(GetAccountLifecycleQuery request, CancellationToken cancellationToken)
    {
        var read = await owner.ResolveAsync(null, false, cancellationToken);
        if (read.IsFailure) return Result<AccountLifecycleResponse>.Fail(read.Errors);

        var (account, profile, _) = read.Value;
        var history = await store.HasConsultationsAsync(account.Role, profile.Id, false, cancellationToken);
        var open = history && await store.HasConsultationsAsync(account.Role, profile.Id, true, cancellationToken);
        var blockers = AccountLifecyclePolicy.DeletionBlockers(account.Role, account.Status, history).Select(e => e.Code).ToArray();
        return Result<AccountLifecycleResponse>.Ok(new(account.Status.ToString(), account.DeactivatedBy?.ToString(),
            AccountLifecyclePolicy.DeactivationBlocker(account.Status, open) is null,
            AccountLifecyclePolicy.CanSelfReactivate(account.Status, account.DeactivatedBy),
            blockers.Length == 0, open, history, blockers));
    }

    public Task<Result<bool>> Handle(DeactivateAccountCommand request, CancellationToken cancellationToken) =>
        ChangeOwnStatusAsync(false, cancellationToken);

    public Task<Result<bool>> Handle(ReactivateAccountCommand request, CancellationToken cancellationToken) =>
        ChangeOwnStatusAsync(true, cancellationToken);

    private async Task<Result<bool>> ChangeOwnStatusAsync(bool reactivate, CancellationToken ct)
    {
        var read = await owner.ResolveAsync(reactivate, true, ct);
        return read.IsFailure ? Result<bool>.Fail(read.Errors) : await ChangeAsync(read.Value, true, reactivate, ct);
    }

    public Task<Result<bool>> Handle(AdminDeactivateAccountCommand request, CancellationToken cancellationToken) =>
        ChangeByAdminAsync(request.Role, request.ProfileId, request.RowVersion, false, cancellationToken);

    public Task<Result<bool>> Handle(AdminReactivateLawyerAccountCommand request, CancellationToken cancellationToken) =>
        ChangeByAdminAsync(AccountRole.Lawyer, request.ProfileId, request.RowVersion, true, cancellationToken);

    private async Task<Result<bool>> ChangeByAdminAsync(AccountRole role, Guid profileId, string version, bool reactivate, CancellationToken ct)
    {
        if (!AccountLifecyclePolicy.IsOwnerRole(role)) return Result<bool>.Fail(AdministrationErrors.AccessDenied);
        if (!RowVersionCodec.TryDecode(version, out var expected)) return Result<bool>.Fail(AccountErrors.InvalidRowVersion);
        var state = await store.ReadAsync(role, profileId, true, ct);
        if (state is null || state.Account.Role != role) return Result<bool>.Fail(AccountErrors.NotFound);
        if (!state.Account.RowVersion.AsSpan().SequenceEqual(expected)) return Result<bool>.Fail(AccountErrors.ConcurrencyConflict);
        if (state.Profile.Suspended) return Result<bool>.Fail(AccountErrors.Suspended);
        return await ChangeAsync(state, false, reactivate, ct);
    }

    private async Task<Result<bool>> ChangeAsync(LifecycleAccount state, bool self, bool reactivate, CancellationToken ct)
    {
        var account = state.Tracked!;
        var profile = state.Profile;
        var previous = account.Status;
        if (!reactivate)
        {
            var open = await store.HasConsultationsAsync(account.Role, profile.Id, true, ct);
            if (AccountLifecyclePolicy.DeactivationBlocker(previous, open) is { } error)
                return Result<bool>.Fail(error);
        }

        var transition = (reactivate, self, previous) switch
        {
            (true, false, AccountStatus.Suspended) => account.Reactivate(clock.UtcNow),
            (true, _, _) => account.ReactivateInactive(clock.UtcNow, self),
            _ => account.Deactivate(clock.UtcNow, self ? DeactivationSource.Self : DeactivationSource.Administration)
        };
        if (transition.IsFailure) return Result<bool>.Fail(transition.Errors);

        var before = new { Status = previous.ToString() };
        var after = new { Status = account.Status.ToString() };
        var action = reactivate ? "Reactivated" : "Deactivated";
        if (self)
            await audit.AddAsync(account.Id, account.Role, $"Account.Self{action}", nameof(UserAccount), account.Id, ct, before, after);
        else
            await audit.AddAsync($"Account.Admin{action}", nameof(UserAccount), account.Id, ct, before, after);
        await unitOfWork.SaveChangesAsync(ct);
        return Result<bool>.Ok(true);
    }
}
