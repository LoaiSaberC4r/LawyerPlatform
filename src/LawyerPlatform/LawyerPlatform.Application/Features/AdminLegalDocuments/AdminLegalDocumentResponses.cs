namespace LawyerPlatform.Application.Features.AdminLegalDocuments;

public sealed record PublishedVersionReference(Guid VersionId, int VersionNumber, DateTime PublishedOnUtc);
public sealed record DraftVersionReference(Guid VersionId, int VersionNumber);

public sealed record AdminLegalDocumentSummaryResponse(Guid DocumentId, string DocumentType, string NameAr,
    string NameEn, bool IsEssential, int LastVersionNumber, PublishedVersionReference? PublishedVersion,
    DraftVersionReference? DraftVersion);

public sealed record LegalDocumentVersionSummaryResponse(Guid VersionId, string DocumentType, int VersionNumber,
    string Status, string TitleAr, string TitleEn, Guid? SourceVersionId, DateTime CreatedOnUtc, DateTime? ModifiedOnUtc,
    DateTime? PublishedOnUtc, DateTime? EffectiveFromUtc, DateTime? EffectiveToUtc);

public sealed record AdminLegalDocumentVersionResponse(Guid VersionId, Guid DocumentId, string DocumentType,
    int VersionNumber, string Status, string TitleAr, string TitleEn, string ContentAr, string ContentEn,
    string ChangeSummary, Guid? SourceVersionId, Guid CreatedByUserId, DateTime CreatedOnUtc, Guid? ModifiedByUserId,
    DateTime? ModifiedOnUtc, Guid? PublishedByUserId, DateTime? PublishedOnUtc, DateTime? EffectiveFromUtc,
    DateTime? EffectiveToUtc, Guid? EndedByUserId, string? DeactivationReason, string RowVersion);
