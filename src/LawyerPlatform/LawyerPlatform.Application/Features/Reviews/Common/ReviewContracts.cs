using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Reviews;

namespace LawyerPlatform.Application.Features.Reviews;

public enum ReviewSort { Newest, Oldest, HighestRating, LowestRating }
public sealed record ReviewPage(int PageNumber = 1, int PageSize = 20, int? Rating = null,
    bool WithCommentOnly = false, ReviewSort Sort = ReviewSort.Newest);
public sealed record AdminReviewFilter(Guid? LawyerId, string? LawyerName, ReviewStatus? Status,
    DateTime? FromUtc, DateTime? ToUtc, bool? HasComment, bool? IsDeleted);
public sealed record ReviewEligibility(Guid ConsultationRequestId, bool CanCreateReview, bool HasReview,
    Guid? ReviewId, string? BlockingReason)
{
    public static ReviewEligibility For(Guid id, bool completed, Guid? reviewId) =>
        new(id, completed && reviewId is null, reviewId.HasValue, reviewId,
            reviewId.HasValue ? "Review.AlreadyExists" : completed ? null : "Review.ConsultationNotCompleted");
}

public sealed record PublishedReview(Guid Id, string ReviewerDisplayName, int Rating, string? Comment,
    DateTime CreatedOnUtc, bool IsVerifiedConsultation = true);
public sealed record ClientReview(Guid Id, Guid ConsultationRequestId, Guid LawyerId, string LawyerDisplayName,
    int Rating, string? Comment, string IdentityMode, string Status, DateTime CreatedOnUtc, DateTime? UpdatedOnUtc,
    bool CanEdit, bool CanDelete, DateTime EditWindowExpiresOnUtc, string? ModerationReason, string RowVersion);
public sealed record AdminReview(Guid Id, Guid LawyerId, string LawyerDisplayName, string ReviewerDisplayName,
    int Rating, string? Comment, string IdentityMode, string Status, DateTime CreatedOnUtc, DateTime? UpdatedOnUtc,
    DateTime? FirstPublishedOnUtc, DateTime? PublishedOnUtc, DateTime? ModeratedOnUtc, Guid? ModeratedByUserId,
    string? ModerationReason, bool IsDeleted, DateTime? DeletedOnUtc, string RowVersion);
public sealed record ReviewerIdentity(Guid ClientProfileId, string FullName);
public sealed record ReviewRevision(string Action, string? PreviousStatus, string Status, int Rating,
    string? Comment, string IdentityMode, Guid? ModeratorId, string? Reason, DateTime ChangedOnUtc, string CorrelationId);
public sealed record AdminReviewStatistics(long TotalReviewsCount, long PendingApprovalCount, long PublishedCount,
    long RejectedCount, long HiddenCount, long DeletedCount);

public sealed record RatingDistribution(long FiveStarCount, long FourStarCount, long ThreeStarCount,
    long TwoStarCount, long OneStarCount);

public sealed record LawyerReviewStatistics(decimal? AverageRating, long ReviewsCount,
    long ConfirmedBookingsCount, long CompletedConsultationsCount, RatingDistribution RatingDistribution)
{
    public static decimal? Display(long sum, long count) =>
        count == 0 ? null : Math.Round((decimal)sum / count, 1, MidpointRounding.AwayFromZero);
}

public sealed record OwnedConsultation(Guid LawyerId, ConsultationRequestStatus Status, Guid? ExistingReviewId);
public sealed record ReviewParticipant(Guid UserId, string Email);

public interface IReviewStore
{
    Task<OwnedConsultation?> OwnedConsultationAsync(Guid requestId, Guid clientId, CancellationToken ct);
    Task<Dictionary<Guid, Guid>> ConsumedAsync(IReadOnlyCollection<Guid> consultationIds, CancellationToken ct);
    Task<LawyerReview?> ForUpdateAsync(Guid id, Guid? clientId, CancellationToken ct);
    Task<string> ClientNameAsync(Guid profileId, CancellationToken ct);
    Task<ReviewParticipant> ParticipantAsync(Guid profileId, bool lawyer, CancellationToken ct);
    Task<LawyerStatistics?> LockStatisticsAsync(Guid lawyerId, CancellationToken ct);
    void Append(LawyerReviewHistory history);
    bool IsDuplicate(Exception exception);
    Task<PagedResult<PublishedReview>> PublishedAsync(Guid lawyerId, ReviewPage page, CancellationToken ct);
    Task<LawyerReviewStatistics?> StatisticsAsync(Guid accountId, CancellationToken ct);
    Task<ClientReview?> OwnAsync(Guid id, Guid clientId, DateTime now, CancellationToken ct);
    Task<PagedResult<ClientReview>> ClientListAsync(Guid clientId, ReviewPage page, DateTime now, CancellationToken ct);
    Task<PagedResult<AdminReview>> AdminListAsync(ReviewPage page, AdminReviewFilter filter, CancellationToken ct);
    Task<AdminReview?> AdminDetailsAsync(Guid id, CancellationToken ct);
    Task<AdminReviewStatistics> SummaryAsync(CancellationToken ct);
    Task<ReviewerIdentity?> IdentityAsync(Guid id, CancellationToken ct);
    Task<PagedResult<ReviewRevision>> HistoryAsync(Guid id, ReviewPage page, CancellationToken ct);
}
