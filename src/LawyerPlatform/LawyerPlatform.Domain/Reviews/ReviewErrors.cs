using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Domain.Reviews;

public static class ReviewErrors
{
    public static Error NotFound => Error.NotFound("Review.NotFound", ErrorMessage.ReviewNotFound);
    public static Error ConsultationNotFound => Error.NotFound("Review.ConsultationNotFound", ErrorMessage.ReviewConsultationNotFound);
    public static Error ConsultationNotCompleted => Error.Conflict("Review.ConsultationNotCompleted", ErrorMessage.ReviewConsultationNotCompleted);
    public static Error AlreadyExists => Error.Conflict("Review.AlreadyExists", ErrorMessage.ReviewAlreadyExists);
    public static Error AlreadyDeleted => Error.Conflict("Review.AlreadyDeleted", ErrorMessage.ReviewAlreadyDeleted);
    public static Error InvalidRating => Error.Validation("Review.InvalidRating", ErrorMessage.ReviewInvalidRating);
    public static Error InvalidIdentityMode => Error.Validation("Review.InvalidIdentityMode", ErrorMessage.ReviewInvalidIdentityMode);
    public static Error CommentTooLong => Error.Validation("Review.CommentTooLong", ErrorMessage.ReviewCommentTooLong);
    public static Error ReasonTooLong => Error.Validation("Review.ReasonTooLong", ErrorMessage.ReviewReasonTooLong);
    public static Error ModerationReasonRequired => Error.Validation("Review.ModerationReasonRequired", ErrorMessage.ReviewModerationReasonRequired);
    public static Error InvalidStatusTransition => Error.Conflict("Review.InvalidStatusTransition", ErrorMessage.ReviewInvalidStatusTransition);
    public static Error EditWindowExpired => Error.Conflict("Review.EditWindowExpired", ErrorMessage.ReviewEditWindowExpired);
    public static Error ConcurrentModification => Error.Conflict("Review.ConcurrentModification", ErrorMessage.ReviewConcurrentModification);
    public static Error InvalidRowVersion => Error.Validation("Review.InvalidRowVersion", ErrorMessage.ReviewInvalidRowVersion);
    public static Error InconsistentState => Error.Conflict("LawyerStatistics.InconsistentState", ErrorMessage.ReviewInconsistentState);
}
