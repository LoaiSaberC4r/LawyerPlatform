using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using FluentValidation;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Reviews;

namespace LawyerPlatform.Application.Features.Reviews;

public sealed record ListAdminReviews(ReviewPage Page, AdminReviewFilter Filter) : IQuery<PagedResult<AdminReview>>, IPermissionRequest
{
    public string RequiredPermission => Permissions.Reviews.View;
}

public sealed record GetAdminReview(Guid Id) : IQuery<AdminReview>, IPermissionRequest
{
    public string RequiredPermission => Permissions.Reviews.View;
}

public sealed record GetAdminReviewStatistics : IQuery<AdminReviewStatistics>, IPermissionRequest
{
    public string RequiredPermission => Permissions.Reviews.View;
}

public sealed record GetReviewerIdentity(Guid Id) : IQuery<ReviewerIdentity>, IMultiplePermissionRequest
{
    public IReadOnlyList<string> RequiredPermissions => [Permissions.Reviews.View, Permissions.Reviews.ViewReviewerIdentity];
}

public sealed record GetReviewHistory(Guid Id, ReviewPage Page) : IQuery<PagedResult<ReviewRevision>>, IPermissionRequest
{
    public string RequiredPermission => Permissions.Reviews.View;
}

internal sealed class ListAdminReviewsValidator : AbstractValidator<ListAdminReviews>
{
    public ListAdminReviewsValidator()
    {
        RuleFor(x => x.Page).SetValidator(new ReviewPageValidator());
        RuleFor(x => x.Filter.Status).IsInEnum();
        RuleFor(x => x.Filter.LawyerName).MaximumLength(200);
        RuleFor(x => x.Filter.ToUtc).GreaterThanOrEqualTo(x => x.Filter.FromUtc)
            .When(x => x.Filter.FromUtc.HasValue && x.Filter.ToUtc.HasValue);
    }
}

internal sealed class HistoryValidator : AbstractValidator<GetReviewHistory>
{
    public HistoryValidator() => RuleFor(x => x.Page).SetValidator(new ReviewPageValidator());
}

internal sealed class AdminReviewQueries(IReviewStore store) :
    IQueryHandler<ListAdminReviews, PagedResult<AdminReview>>, IQueryHandler<GetAdminReview, AdminReview>,
    IQueryHandler<GetAdminReviewStatistics, AdminReviewStatistics>, IQueryHandler<GetReviewerIdentity, ReviewerIdentity>,
    IQueryHandler<GetReviewHistory, PagedResult<ReviewRevision>>
{
    public async Task<Result<PagedResult<AdminReview>>> Handle(ListAdminReviews q, CancellationToken ct) =>
        Result<PagedResult<AdminReview>>.Ok(await store.AdminListAsync(q.Page, q.Filter, ct));

    public async Task<Result<AdminReview>> Handle(GetAdminReview q, CancellationToken ct) =>
        Found(await store.AdminDetailsAsync(q.Id, ct));

    public async Task<Result<ReviewerIdentity>> Handle(GetReviewerIdentity q, CancellationToken ct) =>
        Found(await store.IdentityAsync(q.Id, ct));

    public async Task<Result<AdminReviewStatistics>> Handle(GetAdminReviewStatistics q, CancellationToken ct) =>
        Result<AdminReviewStatistics>.Ok(await store.SummaryAsync(ct));

    public async Task<Result<PagedResult<ReviewRevision>>> Handle(GetReviewHistory q, CancellationToken ct) =>
        Result<PagedResult<ReviewRevision>>.Ok(await store.HistoryAsync(q.Id, q.Page, ct));

    private static Result<T> Found<T>(T? value) where T : class =>
        value is null ? Result<T>.Fail(ReviewErrors.NotFound) : Result<T>.Ok(value);
}
