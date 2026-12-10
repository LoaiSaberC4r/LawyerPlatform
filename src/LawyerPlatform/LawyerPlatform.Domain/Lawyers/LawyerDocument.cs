using BuildingBlock.Domain.EntitiesHelper;
using BuildingBlock.Domain.Primitive;
using BuildingBlock.Domain.Results;

namespace LawyerPlatform.Domain.Lawyers;

public sealed class LawyerDocument : Entity<Guid>, IAuditableEntity, ISoftDeleteEntity
{
    private LawyerDocument()
    {
    }

    internal LawyerDocument(
        Guid lawyerProfileId,
        string documentType,
        string storageKey,
        string originalFileName,
        string contentType,
        long fileSize,
        DateTime uploadedOnUtc)
        : base(Guid.NewGuid())
    {
        LawyerProfileId = lawyerProfileId;
        DocumentType = documentType.Trim();
        StorageKey = storageKey;
        OriginalFileName = originalFileName.Trim();
        ContentType = contentType.Trim();
        FileSize = fileSize;
        UploadedOnUtc = uploadedOnUtc;
        VerificationStatus = LawyerDocumentVerificationStatus.PendingReview;
    }

    public Guid LawyerProfileId { get; private set; }
    public LawyerProfile LawyerProfile { get; private set; } = null!;
    public string DocumentType { get; private set; } = string.Empty;
    public string StorageKey { get; private set; } = string.Empty;
    public string OriginalFileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long FileSize { get; private set; }
    public DateTime UploadedOnUtc { get; private set; }
    public LawyerDocumentVerificationStatus VerificationStatus { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }
    public DateTime? ReviewedOnUtc { get; private set; }
    public string? RejectionReason { get; private set; }
    public DateTime CreatedOnUtc { get; set; }
    public DateTime? ModifiedOnUtc { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedOnUtc { get; set; }
    public DateTime? RestoredOnUtc { get; set; }
    public byte[] RowVersion { get; private set; } = [];

    internal Result EnsureReviewable()
        => VerificationStatus switch
        {
            LawyerDocumentVerificationStatus.PendingReview or LawyerDocumentVerificationStatus.LegacyUnreviewed => Result.Ok(),
            LawyerDocumentVerificationStatus.Verified or LawyerDocumentVerificationStatus.Rejected
                => Result.Fail(LawyerDocumentVerificationErrors.AlreadyReviewed),
            _ => Result.Fail(LawyerDocumentVerificationErrors.InvalidVerificationStatus)
        };

    internal Result<LawyerDocumentVerificationHistory> Review(
        LawyerDocumentVerificationStatus decision,
        Guid reviewerId,
        DateTime reviewedOnUtc,
        string? reason)
    {
        if (reviewerId == Guid.Empty || reviewedOnUtc == default || reviewedOnUtc.Kind != DateTimeKind.Utc ||
            decision is not (LawyerDocumentVerificationStatus.Verified or LawyerDocumentVerificationStatus.Rejected) ||
            decision == LawyerDocumentVerificationStatus.Verified && reason is not null)
        {
            return Result<LawyerDocumentVerificationHistory>.Fail(LawyerDocumentVerificationErrors.InvalidVerificationStatus);
        }

        var normalizedReason = reason?.Trim();
        if (decision == LawyerDocumentVerificationStatus.Rejected && string.IsNullOrEmpty(normalizedReason))
        {
            return Result<LawyerDocumentVerificationHistory>.Fail(LawyerDocumentVerificationErrors.RejectionReasonRequired);
        }

        if (normalizedReason?.Length > LawyerDocumentVerificationRules.MaximumRejectionReasonLength)
        {
            return Result<LawyerDocumentVerificationHistory>.Fail(LawyerDocumentVerificationErrors.RejectionReasonTooLong);
        }

        var history = new LawyerDocumentVerificationHistory(Id, VerificationStatus, decision, reviewerId, reviewedOnUtc, normalizedReason);
        VerificationStatus = decision;
        ReviewedByUserId = reviewerId;
        ReviewedOnUtc = reviewedOnUtc;
        RejectionReason = normalizedReason;
        ModifiedOnUtc = reviewedOnUtc;
        return Result<LawyerDocumentVerificationHistory>.Ok(history);
    }

    internal void SoftDelete(DateTime nowUtc)
    {
        IsDeleted = true;
        DeletedOnUtc = nowUtc;
        RestoredOnUtc = null;
        ModifiedOnUtc = nowUtc;
    }
}
