using BuildingBlock.Domain.EntitiesHelper;

namespace LawyerPlatform.Domain.Lawyers;

public sealed class LawyerDocumentVerificationHistory : Entity<Guid>
{
    private LawyerDocumentVerificationHistory()
    {
    }

    internal LawyerDocumentVerificationHistory(
        Guid lawyerDocumentId,
        LawyerDocumentVerificationStatus previousStatus,
        LawyerDocumentVerificationStatus newStatus,
        Guid reviewedByUserId,
        DateTime reviewedOnUtc,
        string? rejectionReason)
        : base(Guid.NewGuid())
    {
        LawyerDocumentId = lawyerDocumentId;
        PreviousStatus = previousStatus;
        NewStatus = newStatus;
        ReviewedByUserId = reviewedByUserId;
        ReviewedOnUtc = reviewedOnUtc;
        RejectionReason = rejectionReason;
    }

    public Guid LawyerDocumentId { get; private set; }
    public LawyerDocumentVerificationStatus PreviousStatus { get; private set; }
    public LawyerDocumentVerificationStatus NewStatus { get; private set; }
    public Guid ReviewedByUserId { get; private set; }
    public DateTime ReviewedOnUtc { get; private set; }
    public string? RejectionReason { get; private set; }
}
