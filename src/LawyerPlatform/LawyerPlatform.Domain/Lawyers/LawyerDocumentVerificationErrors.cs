using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Domain.Lawyers;

public static class LawyerDocumentVerificationErrors
{
    public static Error ReviewNotAllowed => Error.Conflict("LawyerDocument.ReviewNotAllowed", ErrorMessage.LawyerDocumentReviewNotAllowed);
    public static Error AlreadyReviewed => Error.Conflict("LawyerDocument.AlreadyReviewed", ErrorMessage.LawyerDocumentAlreadyReviewed);
    public static Error InvalidVerificationStatus => Error.Conflict("LawyerDocument.InvalidVerificationStatus", ErrorMessage.LawyerDocumentInvalidVerificationStatus);
    public static Error RejectionReasonRequired => Error.Validation("LawyerDocument.RejectionReasonRequired", ErrorMessage.LawyerDocumentRejectionReasonRequired);
    public static Error RejectionReasonTooLong => Error.Validation("LawyerDocument.RejectionReasonTooLong", ErrorMessage.LawyerDocumentRejectionReasonTooLong);
    public static Error FileUnavailable => Error.Conflict("LawyerDocument.FileUnavailable", ErrorMessage.LawyerDocumentFileUnavailable);
    public static Error VerifiedReplacementRequired => Error.Conflict("LawyerDocument.VerifiedReplacementRequired", ErrorMessage.LawyerDocumentVerifiedReplacementRequired);
    public static Error DocumentsNotFullyVerified => Error.Conflict("Lawyer.DocumentsNotFullyVerified", ErrorMessage.LawyerDocumentsNotFullyVerified);
}
