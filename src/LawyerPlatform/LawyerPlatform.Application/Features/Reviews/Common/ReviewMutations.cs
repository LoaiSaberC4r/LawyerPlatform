using System.Diagnostics;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Persistence;
using BuildingBlock.Application.Abstraction.Security;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Application.Behaviors;
using LawyerPlatform.Application.Features.AccountLifecycle;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Notifications.Email;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Reviews;

namespace LawyerPlatform.Application.Features.Reviews;

public sealed record CreateReviewCommand(Guid ConsultationId, int Rating, string? Comment, ReviewIdentityMode IdentityMode)
    : ICommand<ClientReview>, ITransactionalCommand<LawyerPlatformWritePersistence>, IRequiresCurrentClientAgreements;

public sealed record EditReviewCommand(Guid ReviewId, int Rating, string? Comment, ReviewIdentityMode IdentityMode, string RowVersion)
    : ICommand<ClientReview>, ITransactionalCommand<LawyerPlatformWritePersistence>, IRequiresCurrentClientAgreements;

public sealed record DeleteReviewCommand(Guid ReviewId, string RowVersion)
    : ICommand<bool>, ITransactionalCommand<LawyerPlatformWritePersistence>;

public sealed record ModerateReviewCommand(Guid ReviewId, ModerationAction Action, string? Reason, string RowVersion)
    : ICommand<AdminReview>, ITransactionalCommand<LawyerPlatformWritePersistence>, IMultiplePermissionRequest
{
    public IReadOnlyList<string> RequiredPermissions => [Permissions.Reviews.View, Permissions.Reviews.Moderate];
}

internal sealed class CreateReviewValidator : AbstractValidator<CreateReviewCommand>
{
    public CreateReviewValidator() => RuleFor(c => c.ConsultationId).NotEmpty();
}

internal sealed class ReviewMutations(AccountOwner owner, ICurrentUser user, IReviewStore store, ReviewStatisticsService counters,
    IUnitOfWork<LawyerPlatformWritePersistence> unit, IDateTimeProvider clock, AdministrativeAuditWriter audit,
    EmailNotificationCoordinator emails) : ICommandHandler<CreateReviewCommand, ClientReview>,
    ICommandHandler<EditReviewCommand, ClientReview>, ICommandHandler<DeleteReviewCommand, bool>,
    ICommandHandler<ModerateReviewCommand, AdminReview>
{
    public async Task<Result<ClientReview>> Handle(CreateReviewCommand command, CancellationToken ct)
    {
        // The lifecycle lock also serializes duplicate submissions by the same client.
        var client = await ClientAsync(ct);
        if (client.IsFailure) return Result<ClientReview>.Fail(client.Errors);
        var request = await store.OwnedConsultationAsync(command.ConsultationId, client.Value, ct);
        if (request is null) return Result<ClientReview>.Fail(ReviewErrors.ConsultationNotFound);
        if (request.ExistingReviewId.HasValue) return Result<ClientReview>.Fail(ReviewErrors.AlreadyExists);
        if (request.Status != ConsultationRequestStatus.Completed)
            return Result<ClientReview>.Fail(ReviewErrors.ConsultationNotCompleted);

        var name = command.IdentityMode == ReviewIdentityMode.MaskedName
            ? await store.ClientNameAsync(client.Value, ct) : string.Empty;
        var created = LawyerReview.Create(command.ConsultationId, request.LawyerId, client.Value, command.Rating,
            command.Comment, command.IdentityMode, name, clock.UtcNow);
        if (created.IsFailure) return Result<ClientReview>.Fail(created.Errors);
        var review = created.Value;
        await unit.WriteRepository<LawyerReview>().AddAsync(review, ct);
        var saved = await SaveAsync(review, "Create", default, null, ct);
        return await ClientResponseAsync(review, saved, ct);
    }

    public async Task<Result<ClientReview>> Handle(EditReviewCommand command, CancellationToken ct)
    {
        var current = await GetOwnAsync(command.ReviewId, command.RowVersion, ct);
        if (current.IsFailure) return Result<ClientReview>.Fail(current.Errors);
        var review = current.Value;
        var before = Snapshot.From(review);
        var name = command.IdentityMode == ReviewIdentityMode.MaskedName
            ? await store.ClientNameAsync(review.ClientProfileId, ct) : string.Empty;
        var change = review.Edit(command.Rating, command.Comment, command.IdentityMode, name, clock.UtcNow);
        if (change.IsFailure) return Result<ClientReview>.Fail(change.Errors);
        return await ClientResponseAsync(review, await SaveAsync(review, "Edit", before, null, ct), ct);
    }

    public async Task<Result<bool>> Handle(DeleteReviewCommand command, CancellationToken ct)
    {
        var current = await GetOwnAsync(command.ReviewId, command.RowVersion, ct);
        if (current.IsFailure) return Result<bool>.Fail(current.Errors);
        var review = current.Value;
        var before = Snapshot.From(review);
        var change = review.Delete(clock.UtcNow);
        if (change.IsFailure) return Result<bool>.Fail(change.Errors);
        var saved = await SaveAsync(review, "Delete", before, null, ct);
        return saved.IsSuccess ? Result<bool>.Ok(true) : Result<bool>.Fail(saved.Errors);
    }

    public async Task<Result<AdminReview>> Handle(ModerateReviewCommand command, CancellationToken ct)
    {
        if (user.UserId is not { } actor) return Result<AdminReview>.Fail(AdministrationErrors.AccessDenied);
        var current = await LoadAsync(command.ReviewId, command.RowVersion, null, ct);
        if (current.IsFailure) return Result<AdminReview>.Fail(current.Errors);
        var review = current.Value;
        var before = Snapshot.From(review);
        var change = review.Moderate(command.Action, actor, command.Reason, clock.UtcNow);
        if (change.IsFailure) return Result<AdminReview>.Fail(change.Errors);
        var saved = await SaveAsync(review, command.Action.ToString(), before, actor, ct);
        if (saved.IsFailure) return Result<AdminReview>.Fail(saved.Errors);
        return Result<AdminReview>.Ok((await store.AdminDetailsAsync(review.Id, ct))!);
    }

    private async Task<Result<Guid>> ClientAsync(CancellationToken ct)
    {
        var current = await owner.ResolveAsync(false, true, ct);
        if (current.IsFailure) return Result<Guid>.Fail(current.Errors);
        return current.Value.Account.Role == AccountRole.Client
            ? Result<Guid>.Ok(current.Value.Profile.Id) : Result<Guid>.Fail(AccountErrors.InvalidSession);
    }

    private async Task<Result<LawyerReview>> GetOwnAsync(Guid id, string version, CancellationToken ct)
    {
        var client = await ClientAsync(ct);
        return client.IsSuccess ? await LoadAsync(id, version, client.Value, ct) : Result<LawyerReview>.Fail(client.Errors);
    }

    private async Task<Result<LawyerReview>> LoadAsync(Guid id, string version, Guid? clientId, CancellationToken ct)
    {
        if (RowVersionCodec.DecodeDocumentReviewToken(version) is not { } expected)
            return Result<LawyerReview>.Fail(ReviewErrors.InvalidRowVersion);
        var review = await store.ForUpdateAsync(id, clientId, ct);
        if (review is null) return Result<LawyerReview>.Fail(ReviewErrors.NotFound);
        if (review.IsDeleted) return Result<LawyerReview>.Fail(ReviewErrors.AlreadyDeleted);
        return review.RowVersion.AsSpan().SequenceEqual(expected)
            ? Result<LawyerReview>.Ok(review) : Result<LawyerReview>.Fail(ReviewErrors.ConcurrentModification);
    }

    private readonly record struct Snapshot(ReviewStatus? Status, int Contribution, bool PublishedBefore)
    {
        public static Snapshot From(LawyerReview review) =>
            new(review.Status, review.Contribution, review.FirstPublishedOnUtc.HasValue);
    }

    private async Task<Result> SaveAsync(LawyerReview review, string action, Snapshot before, Guid? moderator, CancellationToken ct)
    {
        var trace = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        var history = new LawyerReviewHistory(review, action, before.Status, moderator, trace, clock.UtcNow);
        store.Append(history);
        if (moderator.HasValue)
        {
            await audit.AddAsync($"Reviews.{action}", nameof(LawyerReview), review.Id, ct,
                new { Status = before.Status.ToString() }, new { Status = review.Status.ToString(), HistoryId = history.Id }, trace);
            if (action is nameof(ModerationAction.Approve) or nameof(ModerationAction.Reject) or nameof(ModerationAction.Hide))
                await emails.QueueReviewDecisionAsync(review, history.Id, await store.ParticipantAsync(review.ClientProfileId, false, ct), ct);
        }
        if (!before.PublishedBefore && review.FirstPublishedOnUtc.HasValue)
            await emails.QueueFirstPublicationAsync(review.Id, await store.ParticipantAsync(review.LawyerProfileId, true, ct), ct);

        var delta = await counters.ChangeRatingAsync(review, before.Contribution, ct);
        if (delta.IsFailure) return delta;
        try
        {
            await unit.SaveChangesAsync(ct);
            return Result.Ok();
        }
        catch (Exception ex) when (store.IsDuplicate(ex))
        {
            return Result.Fail(ReviewErrors.AlreadyExists);
        }
    }

    private async Task<Result<ClientReview>> ClientResponseAsync(LawyerReview review, Result saved, CancellationToken ct)
        => saved.IsFailure ? Result<ClientReview>.Fail(saved.Errors)
            : Result<ClientReview>.Ok((await store.OwnAsync(review.Id, review.ClientProfileId, clock.UtcNow, ct))!);
}
