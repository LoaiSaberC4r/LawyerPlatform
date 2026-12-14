using System.Diagnostics;
using System.Text.RegularExpressions;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Persistence;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Clients;
using LawyerPlatform.Domain.Lawyers;

namespace LawyerPlatform.Application.Features.Administration;

public sealed record HardDeleteRequest(string? Reason, string? RowVersion, bool ConfirmPermanentDeletion,
    string? AccountRowVersion = null);

public sealed record HardDeleteBlocker(string Code, string Message, int? Count = null);

public sealed record HardDeleteEligibility(bool CanHardDelete, IReadOnlyList<HardDeleteBlocker> Blockers,
    string RowVersion, string? AccountRowVersion);

public enum HardDeleteTarget { Client, Lawyer, Administrator, AdministrativeRole }

public sealed record GetDeletionEligibilityQuery(HardDeleteTarget Target, Guid Id)
    : IQuery<HardDeleteEligibility>, ISuperAdminRequest;

public interface IHardDeleteCommand : ICommand<bool>, ITransactionalCommand<LawyerPlatformWritePersistence>
{
    HardDeleteRequest Request { get; }
    string AuditAction { get; }
    IFormattable AuditEntityId { get; }
}

public sealed record HardDeleteCommand(HardDeleteTarget Target, Guid Id, HardDeleteRequest Request)
    : IAdministrationCommand<bool>, IHardDeleteCommand
{
    public IFormattable AuditEntityId => Id;
    public string AuditAction => Target switch
    {
        HardDeleteTarget.Client => "Clients.HardDeleted",
        HardDeleteTarget.Lawyer => "Lawyers.HardDeleted",
        HardDeleteTarget.Administrator => "Administrators.HardDeleted",
        HardDeleteTarget.AdministrativeRole => "AdministrativeRoles.HardDeleted",
        _ => throw new InvalidOperationException()
    };
}

internal sealed class HardDeleteValidator : PermanentDeletionValidator<HardDeleteCommand>
{
    public HardDeleteValidator() =>
        RuleFor(item => item.Request.AccountRowVersion)
            .Must(ValidVersion).WithError(() => HardDeleteErrors.InvalidRowVersion)
            .When(item => item.Target != HardDeleteTarget.AdministrativeRole);
}

internal abstract partial class PermanentDeletionValidator<TCommand> : AbstractValidator<TCommand>
    where TCommand : IHardDeleteCommand
{
    protected PermanentDeletionValidator()
    {
        RuleFor(item => item.Request.Reason).Cascade(CascadeMode.Stop)
            .NotEmpty().WithError(() => HardDeleteErrors.DeletionReasonRequired)
            .Must(value => value!.Trim().Length >= 5).WithError(() => HardDeleteErrors.DeletionReasonTooShort)
            .MaximumLength(500).WithError(() => HardDeleteErrors.DeletionReasonTooLong)
            .Must(value => !SensitiveData().IsMatch(value!)).WithError(() => HardDeleteErrors.SensitiveReason);
        RuleFor(item => item.Request.ConfirmPermanentDeletion)
            .Equal(true).WithError(() => HardDeleteErrors.ConfirmationRequired);
        RuleFor(item => item.Request.RowVersion)
            .Must(ValidVersion).WithError(() => HardDeleteErrors.InvalidRowVersion);
    }

    protected static bool ValidVersion(string? value) =>
        value?.Length == 12 && RowVersionCodec.DecodeDocumentReviewToken(value) is not null;

    [GeneratedRegex(@"[@\p{Cc}]|(?:\d[\s().+\-]*){7}|[a-z0-9_+/=-]{32,}|\b(password|passwd|otp|bearer|token|secret|national\s*id|consultation\s*(details|description)|document\s*(details|number))\b|كلمة\s*(المرور|السر)|رمز\s*(التحقق|الدخول)|الرقم\s*القومي|تفاصيل\s*(الاستشارة|المستند)|\.(pdf|docx?|png|jpe?g)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SensitiveData();
}

// Only material needed for the deletion decision and the allowlisted audit snapshot.
public sealed record HardDeleteState(HardDeleteTarget Target, Guid Id, byte[] RowVersion,
    UserAccount? Account = null, LawyerProfile? Lawyer = null, bool? RoleActive = null)
{
    public List<Error> Blockers { get; } = [];

    public void CheckAccount(Guid actorId)
    {
        var account = Account!;
        if (Target == HardDeleteTarget.Administrator && account.Id == actorId)
            Blockers.Add(HardDeleteErrors.AdministratorCannotDeleteSelf);

        if (account.Role == AccountRole.SuperAdmin || account.Id == actorId ||
            Target == HardDeleteTarget.Administrator && account.Role != AccountRole.Admin)
            Blockers.Add(HardDeleteErrors.AdministratorProtectedAccount);
        else if (Target == HardDeleteTarget.Client && account.Role != AccountRole.Client)
            Blockers.Add(HardDeleteErrors.ClientHasDependencies);
        else if (Target == HardDeleteTarget.Lawyer && account.Role != AccountRole.Lawyer)
            Blockers.Add(HardDeleteErrors.LawyerHasDependencies);

        if (account.Status is not (AccountStatus.Inactive or AccountStatus.Suspended))
            Blockers.Add(Target switch
            {
                HardDeleteTarget.Client => HardDeleteErrors.ClientHardDeleteRequiresInactiveAccount,
                HardDeleteTarget.Lawyer => HardDeleteErrors.LawyerHardDeleteRequiresInactiveAccount,
                _ => HardDeleteErrors.AdministratorHardDeleteRequiresInactiveAccount
            });

        if (Lawyer is not null && Lawyer.ApprovalStatus is not (LawyerApprovalStatus.Draft or
            LawyerApprovalStatus.ChangesRequested or LawyerApprovalStatus.Rejected or LawyerApprovalStatus.Suspended))
            Blockers.Add(HardDeleteErrors.LawyerHardDeleteInvalidApprovalStatus);
    }
}

public interface IHardDeleteStore
{
    Task<Result<HardDeleteState>> ReadAsync(HardDeleteTarget target, Guid id, UserAuthenticationState actor,
        bool forUpdate, CancellationToken cancellationToken);
    Task<Result<Dictionary<string, int>>> DeleteAsync(HardDeleteState state, string correlationId,
        CancellationToken cancellationToken);
}

internal sealed class HardDeleteHandler(AdministrativeAuthorization authorization, IHardDeleteStore store,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork, AdministrativeAuditWriter audit)
    : IQueryHandler<GetDeletionEligibilityQuery, HardDeleteEligibility>, ICommandHandler<HardDeleteCommand, bool>
{
    public async Task<Result<HardDeleteEligibility>> Handle(GetDeletionEligibilityQuery query, CancellationToken cancellationToken)
    {
        var read = await InspectAsync(query.Target, query.Id, false, cancellationToken);
        if (read.IsFailure)
            return Result<HardDeleteEligibility>.Fail(read.Errors);

        var state = read.Value;
        return Result<HardDeleteEligibility>.Ok(new(state.Blockers.Count == 0,
            state.Blockers.Select(item => new HardDeleteBlocker(item.Code, item.Message)).ToArray(),
            RowVersionCodec.Encode(state.RowVersion),
            state.Account is null ? null : RowVersionCodec.Encode(state.Account.RowVersion)));
    }

    public async Task<Result<bool>> Handle(HardDeleteCommand command, CancellationToken cancellationToken)
    {
        var read = await InspectAsync(command.Target, command.Id, true, cancellationToken);
        if (read.IsFailure)
            return Result<bool>.Fail(read.Errors);

        var state = read.Value;
        if (command.Request.RowVersion != RowVersionCodec.Encode(state.RowVersion) ||
            state.Account is not null && command.Request.AccountRowVersion != RowVersionCodec.Encode(state.Account.RowVersion))
            return Result<bool>.Fail(HardDeleteErrors.ConcurrencyConflict);
        if (state.Blockers.Count != 0)
            return Result<bool>.Fail(state.Blockers);

        var entityType = command.Target switch
        {
            HardDeleteTarget.Client => nameof(ClientProfile),
            HardDeleteTarget.Lawyer => nameof(LawyerProfile),
            HardDeleteTarget.Administrator => nameof(AdministratorProfile),
            HardDeleteTarget.AdministrativeRole => nameof(AdministrativeRole),
            _ => throw new InvalidOperationException()
        };
        var correlationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        var removed = await store.DeleteAsync(state, correlationId, cancellationToken);
        if (removed.IsFailure)
            return Result<bool>.Fail(removed.Errors);

        var before = new Dictionary<string, object>();
        if (state.Account is not null) before["accountStatus"] = state.Account.Status.ToString();
        if (state.Lawyer is not null) before["approvalStatus"] = state.Lawyer.ApprovalStatus.ToString();
        if (state.RoleActive is { } active) before["isActive"] = active;
        var after = new Dictionary<string, object>
        {
            ["operation"] = "HardDelete",
            ["reason"] = command.Request.Reason!.Trim()
        };
        foreach (var (key, count) in removed.Value) after.Add(key, count);
        await audit.AddAsync(command.AuditAction, entityType, command.Id, cancellationToken, before, after, correlationId);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<bool>.Ok(true);
    }

    private async Task<Result<HardDeleteState>> InspectAsync(HardDeleteTarget target, Guid id, bool forUpdate,
        CancellationToken cancellationToken)
    {
        var (actor, error) = await authorization.GetActorAsync(false, cancellationToken);
        return actor?.Role == AccountRole.SuperAdmin
            ? await store.ReadAsync(target, id, actor, forUpdate, cancellationToken)
            : Result<HardDeleteState>.Fail(error ?? AdministrationErrors.AccessDenied);
    }
}
