using LawyerPlatform.Application.Features.Administration;
using BuildingBlock.Application.Abstraction.Security;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Application.Notifications.Email;

namespace LawyerPlatform.Application.Features.AdminLawyers.Common;

internal enum AdminLawyerDecision
{
    Approve,
    Reject,
    RequestChanges,
    Suspend,
    Reactivate
}

public sealed record AdminLawyerDecisionResponse(
    Guid LawyerId,
    string ApprovalStatus,
    string? Reason,
    DateTime? ApprovedOnUtc,
    DateTime? SuspendedOnUtc,
    string RowVersion);

internal sealed class AdminLawyerDecisionService(
    ICurrentUser currentUser,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork,
    IConcurrencyTokenManager concurrencyTokenManager,
    LawyerAggregateCompletionService completionService,
    ILawyerDocumentPolicy documentPolicy,
    ILawyerAggregatePersistence aggregatePersistence,
    EmailNotificationCoordinator emailNotifications,
    IDateTimeProvider clock,
    AdministrativeAuditWriter audit)
{
    public async Task<Result<AdminLawyerDecisionResponse>> ExecuteAsync(
        Guid lawyerId,
        string rowVersionValue,
        AdminLawyerDecision decision,
        string? reason,
        CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return Result<AdminLawyerDecisionResponse>.Fail(LawyerApplicationErrors.AccountNotFound);
        }

        var profile = await unitOfWork.WriteRepository<LawyerProfile>()
            .FirstOrDefaultAsync(new LawyerAggregateByIdSpecification(lawyerId), cancellationToken);
        if (profile is null)
        {
            return Result<AdminLawyerDecisionResponse>.Fail(LawyerErrors.NotFound);
        }

        var rowVersion = RowVersionCodec.Decode(rowVersionValue);
        if (rowVersion.IsFailure)
        {
            return Result<AdminLawyerDecisionResponse>.Fail(rowVersion.Errors);
        }

        if (decision == AdminLawyerDecision.Approve)
        {
            if (profile.ApprovalStatus != LawyerApprovalStatus.PendingApproval)
            {
                return Result<AdminLawyerDecisionResponse>.Fail(LawyerErrors.InvalidApprovalStatus);
            }

            if (!profile.RowVersion.AsSpan().SequenceEqual(rowVersion.Value))
            {
                return Result<AdminLawyerDecisionResponse>.Fail(LawyerErrors.ConcurrencyConflict);
            }
        }

        var requiresCompletion = decision is AdminLawyerDecision.Approve or AdminLawyerDecision.Reactivate;
        var complete = true;
        LawyerDocumentAvailabilitySnapshot? documentAvailability = null;
        if (requiresCompletion)
        {
            if (documentPolicy.RequiredDocumentTypes.Count == 0)
            {
                return Result<AdminLawyerDecisionResponse>.Fail(LawyerErrors.DocumentRequirementsNotConfigured);
            }

            if (decision == AdminLawyerDecision.Approve)
            {
                documentAvailability = await completionService.CheckDocumentAvailabilityAsync(profile, cancellationToken);
            }

            complete = (await completionService.CalculateAsync(
                profile, cancellationToken, documentAvailability?.AvailableTypes)).ProfileIsComplete;
        }

        concurrencyTokenManager.SetOriginalRowVersion(profile, rowVersion.Value);
        var nowUtc = clock.UtcNow;
        var transition = decision switch
        {
            AdminLawyerDecision.Approve => profile.Approve(
                actorId, complete, documentPolicy.RequiredDocumentTypes, documentAvailability!.AvailableIds, nowUtc),
            AdminLawyerDecision.Reject => profile.Reject(actorId, reason ?? string.Empty, nowUtc),
            AdminLawyerDecision.RequestChanges => profile.RequestChanges(actorId, reason ?? string.Empty, nowUtc),
            AdminLawyerDecision.Suspend => profile.Suspend(actorId, reason ?? string.Empty, nowUtc),
            AdminLawyerDecision.Reactivate => profile.Reactivate(actorId, complete, nowUtc),
            _ => Result.Fail(LawyerErrors.InvalidApprovalStatus)
        };
        if (transition.IsFailure)
        {
            return Result<AdminLawyerDecisionResponse>.Fail(transition.Errors);
        }

        // Keep the existing approval workflow and its completeness checks. A professional
        // suspension must also revoke sessions. Lifting it must never activate an inactive account.
        var account = profile.UserAccount;
        var previousAccountStatus = account.Status;
        var accountChange = decision switch
        {
            AdminLawyerDecision.Suspend when account.Status == AccountStatus.Active => account.Suspend(nowUtc),
            AdminLawyerDecision.Reactivate when account.Status == AccountStatus.Suspended => account.Reactivate(nowUtc),
            AdminLawyerDecision.Suspend or AdminLawyerDecision.Reactivate => account.RevokeSessions(nowUtc),
            _ => Result.Ok()
        };
        if (accountChange.IsFailure) return Result<AdminLawyerDecisionResponse>.Fail(accountChange.Errors);

        var history = profile.StatusHistory.Last();
        aggregatePersistence.Add(history);
        await emailNotifications.QueueLawyerTransitionAsync(profile, history, cancellationToken);

        profile.ModifiedOnUtc = nowUtc;
        var action = decision switch
        {
            AdminLawyerDecision.Approve => "Lawyer.Approved",
            AdminLawyerDecision.Reject => "Lawyer.Rejected",
            AdminLawyerDecision.RequestChanges => "Lawyer.ChangesRequested",
            AdminLawyerDecision.Suspend => "Lawyer.Suspended",
            AdminLawyerDecision.Reactivate => "Lawyer.Reactivated",
            _ => throw new InvalidOperationException("Unknown administrative lawyer decision.")
        };
        await audit.AddAsync(action, "Lawyer", profile.Id, cancellationToken,
            new { Status = history.OldStatus.ToString(), AccountStatus = previousAccountStatus.ToString() },
            new { Status = history.NewStatus.ToString(), AccountStatus = account.Status.ToString(), HistoryId = history.Id });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        var currentReason = profile.ApprovalStatus == LawyerApprovalStatus.Suspended
            ? profile.SuspensionReason
            : profile.ApprovalReason;
        return Result<AdminLawyerDecisionResponse>.Ok(new AdminLawyerDecisionResponse(
            profile.Id,
            profile.ApprovalStatus.ToString(),
            currentReason,
            profile.ApprovedOnUtc,
            profile.SuspendedOnUtc,
            RowVersionCodec.Encode(profile.RowVersion)));
    }
}
