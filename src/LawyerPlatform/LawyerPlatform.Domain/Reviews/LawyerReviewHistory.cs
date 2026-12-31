using BuildingBlock.Domain.EntitiesHelper;

namespace LawyerPlatform.Domain.Reviews;

// Snapshots are append-only. Client identity is available only through the parent review.
public sealed class LawyerReviewHistory : Entity<Guid>
{
    private LawyerReviewHistory() { }

    public LawyerReviewHistory(LawyerReview review, string action, ReviewStatus? previous,
        Guid? moderator, string correlationId, DateTime now) : base(Guid.NewGuid())
    {
        ReviewId = review.Id;
        Action = action;
        PreviousStatus = previous;
        Status = review.Status;
        Rating = review.Rating;
        Comment = review.Comment;
        IdentityMode = review.IdentityMode;
        ModeratorId = moderator;
        Reason = moderator.HasValue ? review.ModerationReason : null;
        ChangedOnUtc = now;
        CorrelationId = correlationId;
    }

    public Guid ReviewId { get; private set; }
    public string Action { get; private set; } = null!;
    public ReviewStatus? PreviousStatus { get; private set; }
    public ReviewStatus Status { get; private set; }
    public int Rating { get; private set; }
    public string? Comment { get; private set; }
    public ReviewIdentityMode IdentityMode { get; private set; }
    public Guid? ModeratorId { get; private set; }
    public string? Reason { get; private set; }
    public DateTime ChangedOnUtc { get; private set; }
    public string CorrelationId { get; private set; } = null!;
}
