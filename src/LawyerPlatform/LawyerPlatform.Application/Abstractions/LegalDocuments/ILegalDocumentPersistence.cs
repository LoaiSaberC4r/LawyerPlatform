using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Features.AdminLegalDocuments;
using LawyerPlatform.Application.Features.PublicLegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;

namespace LawyerPlatform.Application.Abstractions.LegalDocuments;

public sealed record LegalDocumentDraftCreation(LegalDocument Document, bool HasDraft, LegalDocumentVersion? Source);

public sealed record LegalDocumentMutation(
    LegalDocument Document, LegalDocumentVersion? Target, LegalDocumentVersion? Current);

public interface ILegalDocumentWriteStore
{
    Task<LegalDocumentDraftCreation?> LoadForCreationAsync(
        LegalDocumentType type, Guid? sourceVersionId, CancellationToken cancellationToken);

    Task<LegalDocumentMutation?> LoadForMutationAsync(
        LegalDocumentType type, Guid versionId, bool includeCurrent, CancellationToken cancellationToken);

    void AddVersion(LegalDocumentVersion version);
}

public interface ILegalDocumentReadStore
{
    Task<IReadOnlyList<AdminLegalDocumentSummaryResponse>> ListAdminAsync(CancellationToken cancellationToken);

    Task<PagedResult<LegalDocumentVersionSummaryResponse>?> GetHistoryAsync(
        LegalDocumentType type, LegalDocumentVersionStatus? status, int pageNumber, int pageSize,
        CancellationToken cancellationToken);

    Task<AdminLegalDocumentVersionResponse?> GetVersionAsync(
        LegalDocumentType type, Guid versionId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PublishedLegalDocumentSummaryResponse>> ListPublishedAsync(
        string language, CancellationToken cancellationToken);

    Task<PublishedLegalDocumentSummaryResponse?> GetCurrentAsync(
        LegalDocumentType type, string language, CancellationToken cancellationToken);

    Task<string?> GetPublishedContentAsync(
        LegalDocumentType type, Guid versionId, string language, CancellationToken cancellationToken);
}
