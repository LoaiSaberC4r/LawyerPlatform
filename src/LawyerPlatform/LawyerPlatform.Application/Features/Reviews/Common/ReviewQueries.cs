using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using FluentValidation;
using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Application.Features.AccountLifecycle;
using LawyerPlatform.Application.Features.PublicLawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.Reviews;

namespace LawyerPlatform.Application.Features.Reviews;

public sealed record GetReviewEligibility(Guid ConsultationId) : IQuery<ReviewEligibility>;
public sealed record GetMyReviews(ReviewPage Page) : IQuery<PagedResult<ClientReview>>;
public sealed record GetMyReview(Guid Id) : IQuery<ClientReview>;
public sealed record GetPublishedReviews(Guid LawyerId, ReviewPage Page) : IQuery<PagedResult<PublishedReview>>;
public sealed record GetLawyerReviews(ReviewPage Page) : IQuery<PagedResult<PublishedReview>>;
public sealed record GetLawyerStatistics : IQuery<LawyerReviewStatistics>;

internal sealed class ReviewPageValidator : AbstractValidator<ReviewPage>
{
    public ReviewPageValidator()
    {
        RuleFor(p => p.PageNumber).GreaterThan(0).LessThanOrEqualTo(int.MaxValue / 100);
        RuleFor(p => p.PageSize).InclusiveBetween(1, 100);
        RuleFor(p => p.Rating).InclusiveBetween(1, 5).WithErrorCode("Review.InvalidRating")
            .WithMessage((_, _) => ReviewErrors.InvalidRating.Message);
        RuleFor(p => p.Sort).IsInEnum();
    }
}

internal sealed class MyReviewsValidator : AbstractValidator<GetMyReviews>
{
    public MyReviewsValidator() => RuleFor(q => q.Page).SetValidator(new ReviewPageValidator());
}

internal sealed class LawyerReviewsValidator : AbstractValidator<GetLawyerReviews>
{
    public LawyerReviewsValidator() => RuleFor(q => q.Page).SetValidator(new ReviewPageValidator());
}

internal sealed class PublishedReviewsValidator : AbstractValidator<GetPublishedReviews>
{
    public PublishedReviewsValidator() => RuleFor(q => q.Page).SetValidator(new ReviewPageValidator());
}

internal sealed class ReviewQueries(AccountOwner owner, IReviewStore store, IDateTimeProvider clock,
    IReadRepository<LawyerProfile, LawyerPlatformReadPersistence> profiles, ILawyerDocumentPolicy documents) :
    IQueryHandler<GetReviewEligibility, ReviewEligibility>, IQueryHandler<GetMyReviews, PagedResult<ClientReview>>,
    IQueryHandler<GetMyReview, ClientReview>, IQueryHandler<GetLawyerReviews, PagedResult<PublishedReview>>,
    IQueryHandler<GetPublishedReviews, PagedResult<PublishedReview>>, IQueryHandler<GetLawyerStatistics, LawyerReviewStatistics>
{
    public async Task<Result<ReviewEligibility>> Handle(GetReviewEligibility query, CancellationToken ct)
    {
        var client = await OwnAsync(AccountRole.Client, ct);
        if (client is null) return Result<ReviewEligibility>.Fail(AccountErrors.InvalidSession);
        var request = await store.OwnedConsultationAsync(query.ConsultationId, client.Profile.Id, ct);
        return request is null ? Result<ReviewEligibility>.Fail(ReviewErrors.ConsultationNotFound) :
            Result<ReviewEligibility>.Ok(ReviewEligibility.For(query.ConsultationId,
                request.Status == ConsultationRequestStatus.Completed, request.ExistingReviewId));
    }

    public async Task<Result<PagedResult<ClientReview>>> Handle(GetMyReviews query, CancellationToken ct)
    {
        var client = await OwnAsync(AccountRole.Client, ct);
        return client is null ? Result<PagedResult<ClientReview>>.Fail(AccountErrors.InvalidSession) :
            Result<PagedResult<ClientReview>>.Ok(await store.ClientListAsync(client.Profile.Id, query.Page, clock.UtcNow, ct));
    }

    public async Task<Result<ClientReview>> Handle(GetMyReview query, CancellationToken ct)
    {
        var client = await OwnAsync(AccountRole.Client, ct);
        if (client is null) return Result<ClientReview>.Fail(AccountErrors.InvalidSession);
        var review = await store.OwnAsync(query.Id, client.Profile.Id, clock.UtcNow, ct);
        return review is null ? Result<ClientReview>.Fail(ReviewErrors.NotFound) : Result<ClientReview>.Ok(review);
    }

    public async Task<Result<PagedResult<PublishedReview>>> Handle(GetLawyerReviews query, CancellationToken ct)
    {
        var lawyer = await OwnAsync(AccountRole.Lawyer, ct);
        return lawyer is null ? Result<PagedResult<PublishedReview>>.Fail(AccountErrors.InvalidSession) :
            Result<PagedResult<PublishedReview>>.Ok(await store.PublishedAsync(lawyer.Profile.Id, query.Page, ct));
    }

    public async Task<Result<LawyerReviewStatistics>> Handle(GetLawyerStatistics query, CancellationToken ct)
    {
        var lawyer = await OwnAsync(AccountRole.Lawyer, ct);
        if (lawyer is null) return Result<LawyerReviewStatistics>.Fail(AccountErrors.InvalidSession);
        var item = await store.StatisticsAsync(lawyer.Account.Id, ct);
        return item is null ? Result<LawyerReviewStatistics>.Fail(LawyerErrors.NotFound) : Result<LawyerReviewStatistics>.Ok(item);
    }

    public async Task<Result<PagedResult<PublishedReview>>> Handle(GetPublishedReviews query, CancellationToken ct)
    {
        var id = await profiles.FirstOrDefaultAsync(new PublicReviewLawyer(query.LawyerId, documents), ct);
        return id is null ? Result<PagedResult<PublishedReview>>.Fail(LawyerErrors.NotFound) :
            Result<PagedResult<PublishedReview>>.Ok(await store.PublishedAsync(id.Id, query.Page, ct));
    }

    private async Task<LifecycleAccount?> OwnAsync(AccountRole role, CancellationToken ct)
    {
        var result = await owner.ResolveAsync(false, false, ct);
        return result.IsSuccess && result.Value.Account.Role == role ? result.Value : null;
    }

    private sealed record VisibleProfile(Guid Id);
    private sealed class PublicReviewLawyer : PublicLawyerSpecification<VisibleProfile>
    {
        public PublicReviewLawyer(Guid id, ILawyerDocumentPolicy policy)
        {
            AddCriteria(p => p.Id == id);
            ApplyPublicEligibility(policy);
            UseNoTracking();
            Select(p => new VisibleProfile(p.Id));
        }
    }
}
