using BuildingBlock.Domain.EntitiesHelper;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Clients;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;

namespace LawyerPlatform.Domain.Reviews;

public enum ReviewStatus { PendingApproval = 1, Published, Rejected, Hidden }
public enum ReviewIdentityMode { Anonymous = 1, MaskedName }
public enum ModerationAction { Approve = 1, Reject, Hide, Restore, Reconsider }

public sealed class LawyerReview : AggregateRoot<Guid>
{
    public const int MaxLength = 1000;
    private LawyerReview() { }

    public Guid ConsultationRequestId { get; private set; }
    public Guid ClientProfileId { get; private set; }
    public Guid LawyerProfileId { get; private set; }
    public ClientProfile ClientProfile { get; private set; } = null!;
    public LawyerProfile LawyerProfile { get; private set; } = null!;
    public int Rating { get; private set; }
    public string? Comment { get; private set; }
    public ReviewIdentityMode IdentityMode { get; private set; }
    public string? MaskedName { get; private set; }
    public ReviewStatus Status { get; private set; }
    public DateTime CreatedOnUtc { get; private set; }
    public DateTime? UpdatedOnUtc { get; private set; }
    public DateTime? FirstPublishedOnUtc { get; private set; }
    public DateTime? PublishedOnUtc { get; private set; }
    public DateTime? ModeratedOnUtc { get; private set; }
    public Guid? ModeratedByUserId { get; private set; }
    public string? ModerationReason { get; private set; }
    public bool RequiresModeration { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTime? DeletedOnUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public int Contribution => Status == ReviewStatus.Published && !IsDeleted ? Rating : 0;
    public DateTime EditWindowExpiresOnUtc => CreatedOnUtc.AddHours(3);

    public static Result<LawyerReview> Create(Guid consultationId, Guid lawyerId, Guid clientId,
        int rating, string? comment, ReviewIdentityMode identity, string clientName, DateTime now)
    {
        if (consultationId == Guid.Empty || lawyerId == Guid.Empty || clientId == Guid.Empty)
            return Result<LawyerReview>.Fail(ReviewErrors.ConsultationNotFound);

        var review = new LawyerReview
        {
            Id = Guid.NewGuid(), ConsultationRequestId = consultationId, LawyerProfileId = lawyerId,
            ClientProfileId = clientId, CreatedOnUtc = now
        };
        var result = review.SetContent(rating, comment, identity, clientName, now);
        return result.IsSuccess ? Result<LawyerReview>.Ok(review) : Result<LawyerReview>.Fail(result.Errors);
    }

    public Result Edit(int rating, string? comment, ReviewIdentityMode identity, string clientName, DateTime now)
    {
        if (IsDeleted) return Result.Fail(ReviewErrors.AlreadyDeleted);
        if (now >= EditWindowExpiresOnUtc) return Result.Fail(ReviewErrors.EditWindowExpired);
        var result = SetContent(rating, comment, identity, clientName, now);
        if (result.IsSuccess) UpdatedOnUtc = now;
        return result;
    }

    private Result SetContent(int rating, string? comment, ReviewIdentityMode identity, string clientName, DateTime now)
    {
        if (rating is < 1 or > 5) return Result.Fail(ReviewErrors.InvalidRating);
        if (!Enum.IsDefined(identity)) return Result.Fail(ReviewErrors.InvalidIdentityMode);
        var text = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (text?.Length > MaxLength) return Result.Fail(ReviewErrors.CommentTooLong);

        var approvedText = Status == ReviewStatus.Published && Comment == text;
        Rating = rating;
        Comment = text;
        IdentityMode = identity;
        MaskedName = identity == ReviewIdentityMode.MaskedName ? Mask(clientName) : null;
        // A rejection or hide remains binding even after multiple edits or reconsideration.
        if (!RequiresModeration && (text is null || approvedText))
        {
            if (Status != ReviewStatus.Published) Publish(now);
        }
        else Status = ReviewStatus.PendingApproval;
        return Result.Ok();
    }

    public Result Moderate(ModerationAction action, Guid actor, string? reason, DateTime now)
    {
        if (IsDeleted) return Result.Fail(ReviewErrors.AlreadyDeleted);
        var text = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (action is ModerationAction.Reject or ModerationAction.Hide && text is null)
            return Result.Fail(ReviewErrors.ModerationReasonRequired);
        if (text?.Length > MaxLength) return Result.Fail(ReviewErrors.ReasonTooLong);
        if (actor == Guid.Empty) return Result.Fail(ReviewErrors.InvalidStatusTransition);

        switch (Status, action)
        {
            case (ReviewStatus.PendingApproval, ModerationAction.Approve):
            case (ReviewStatus.Hidden, ModerationAction.Restore):
                Publish(now);
                break;
            case (ReviewStatus.PendingApproval, ModerationAction.Reject):
                Status = ReviewStatus.Rejected;
                RequiresModeration = true;
                break;
            case (ReviewStatus.Published, ModerationAction.Hide):
                Status = ReviewStatus.Hidden;
                RequiresModeration = true;
                break;
            case (ReviewStatus.Rejected, ModerationAction.Reconsider):
                Status = ReviewStatus.PendingApproval;
                break;
            default:
                return Result.Fail(ReviewErrors.InvalidStatusTransition);
        }
        ModeratedOnUtc = now;
        ModeratedByUserId = actor;
        ModerationReason = text;
        return Result.Ok();
    }

    public Result Delete(DateTime now)
    {
        if (IsDeleted) return Result.Fail(ReviewErrors.AlreadyDeleted);
        IsDeleted = true;
        DeletedOnUtc = now;
        return Result.Ok();
    }

    private void Publish(DateTime now)
    {
        Status = ReviewStatus.Published;
        RequiresModeration = false;
        FirstPublishedOnUtc ??= now;
        PublishedOnUtc = now;
    }

    private static string? Mask(string name)
    {
        var parts = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(part => part.Contains('@') || part.Any(char.IsDigit))) return null;
        if (!char.IsLetter(parts[0], 0)) return null;
        return parts.Length == 1 || !char.IsLetter(parts[^1], 0)
            ? parts[0]
            : $"{parts[0]} {System.Globalization.StringInfo.GetNextTextElement(parts[^1])}.";
    }
}
