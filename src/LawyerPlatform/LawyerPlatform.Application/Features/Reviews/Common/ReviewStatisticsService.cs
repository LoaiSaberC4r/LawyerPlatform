using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Reviews;

namespace LawyerPlatform.Application.Features.Reviews;

internal sealed class ReviewStatisticsService(IReviewStore store, IDateTimeProvider clock)
{
    public Task<Result> ChangeRatingAsync(LawyerReview review, int before, CancellationToken ct) =>
        before == review.Contribution ? Task.FromResult(Result.Ok()) :
            ApplyAsync(review.LawyerProfileId, s => s.ChangeRating(before, review.Contribution, clock.UtcNow), ct);

    public Task<Result> ChangeBookingAsync(Guid lawyerId, ConsultationRequestStatus before,
        ConsultationRequestStatus after, CancellationToken ct) =>
        after is ConsultationRequestStatus.UnderReview or ConsultationRequestStatus.Rejected
            ? Task.FromResult(Result.Ok())
            : ApplyAsync(lawyerId, s => s.ChangeBooking(before, after, clock.UtcNow), ct);

    private async Task<Result> ApplyAsync(Guid lawyerId, Func<LawyerStatistics, Result> change, CancellationToken ct)
    {
        var statistics = await store.LockStatisticsAsync(lawyerId, ct);
        return statistics is null ? Result.Fail(ReviewErrors.InconsistentState) : change(statistics);
    }
}
