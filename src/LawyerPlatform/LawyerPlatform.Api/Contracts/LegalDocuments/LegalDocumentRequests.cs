namespace LawyerPlatform.Api.Contracts.LegalDocuments;

public sealed record CreateLegalDocumentVersionRequest(Guid? SourceVersionId);
public sealed record UpdateLegalDocumentDraftRequest(string? TitleAr, string? TitleEn, string? ContentAr,
    string? ContentEn, string? ChangeSummary, string? RowVersion);
public sealed record PublishLegalDocumentVersionRequest(string? RowVersion);
public sealed record DeactivateLegalDocumentVersionRequest(string? Reason, string? RowVersion);
