namespace LawyerPlatform.Domain.Lawyers;

public enum LawyerDocumentVerificationStatus
{
    PendingReview = 1,
    Verified = 2,
    Rejected = 3,
    LegacyUnreviewed = 4
}
