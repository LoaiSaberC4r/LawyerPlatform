namespace LawyerPlatform.Application.Features.Lawyers.Common;

public sealed record LawyerProfileCompletionResponse(
    bool ProfessionalProfileComplete,
    bool OfficeComplete,
    bool SpecializationsComplete,
    bool DocumentsComplete,
    bool ProfileIsComplete,
    bool CanSubmitForApproval,
    IReadOnlyList<string> MissingRequirements);

public sealed record LawyerOfficeResponse(
    Guid Id,
    int GovernorateId,
    string GovernorateNameAr,
    string GovernorateNameEn,
    int CityId,
    string CityNameAr,
    string CityNameEn,
    int AreaId,
    string AreaNameAr,
    string AreaNameEn,
    string DetailedAddress,
    string? PublicPhoneNumber,
    decimal? Latitude,
    decimal? Longitude,
    string RowVersion);

public sealed record LawyerSpecializationResponse(
    int Id,
    string NameAr,
    string NameEn);

public sealed record LawyerDocumentResponse(
    Guid Id,
    string DocumentType,
    string OriginalFileName,
    string ContentType,
    long FileSize,
    DateTime UploadedOnUtc,
    string ContentUrl,
    string RowVersion,
    string? VerificationStatus,
    DateTime? ReviewedOnUtc,
    string? RejectionReason);

public sealed record LawyerDocumentVerificationResponse(
    string Status,
    bool IsFullyVerified,
    int TotalDocuments,
    int VerifiedDocuments,
    int PendingDocuments,
    int RejectedDocuments,
    int LegacyUnreviewedDocuments,
    int UnavailableDocuments,
    IReadOnlyList<string> MissingDocumentTypes,
    IReadOnlyList<LawyerDocumentVerificationRequirementResponse> Requirements);

public sealed record LawyerDocumentVerificationRequirementResponse(
    string DocumentType,
    int UploadedCount,
    int VerifiedCount,
    int PendingCount,
    int RejectedCount,
    int LegacyUnreviewedCount,
    bool IsSatisfied);

public sealed record StoredFileResponse(
    Stream Content,
    string ContentType,
    string FileName,
    long Length);
