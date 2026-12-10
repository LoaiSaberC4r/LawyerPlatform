using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using LawyerPlatform.Domain.LegalDocuments;

namespace LawyerPlatform.Application.Abstractions.LegalDocuments;

public sealed record CurrentAgreement(
    LegalDocumentType DocumentType, Guid Id, int Number, string TitleAr, string TitleEn, DateTime EffectiveFromUtc);

public sealed record AgreementStatusFact(
    LegalDocumentType Type, CurrentAgreement? Current, bool IsAccepted, LatestLegalAgreementAcceptance? Latest);

public interface ILegalAgreementAcceptanceStore
{
    Task<IReadOnlyList<CurrentAgreement>> ReadCurrentAsync(
        IReadOnlyList<LegalDocumentType> types, DateTime utcNow, CancellationToken cancellationToken);
    Task<bool> ContainsHistoricalPublicationAsync(
        IReadOnlyList<LegalDocumentType> types, Guid[] submittedIds, DateTime utcNow, CancellationToken cancellationToken);
    Task<IReadOnlySet<Guid>> ReadAcceptedVersionsAsync(
        Guid accountId, Guid[] currentIds, CancellationToken cancellationToken);
    Task<IReadOnlyList<AgreementStatusFact>> ReadStatusAsync(
        Guid accountId, IReadOnlyList<LegalDocumentType> types, DateTime utcNow, CancellationToken cancellationToken);
    Task<PagedResult<LegalAgreementHistoryItem>> ReadHistoryAsync(
        Guid accountId, int pageNumber, int pageSize, CancellationToken cancellationToken);
    Task<Guid?> FindProfileAccountAsync(Guid profileId, LegalAgreementActorType actor, CancellationToken cancellationToken);
    Task<bool?> IsGuestRequestAsync(Guid requestId, CancellationToken cancellationToken);
    Task<IReadOnlyList<LegalAgreementHistoryItem>> ReadGuestHistoryAsync(Guid requestId, CancellationToken cancellationToken);
    void Append(IReadOnlyList<LegalAgreementAcceptance> evidence);
}

public interface ILegalAgreementPublicationGuard
{
    Task<Error?> AcquireSharedAsync(IReadOnlyList<LegalDocumentType> types, CancellationToken cancellationToken);
    Task<Error?> AcquireExclusiveAsync(LegalDocumentType type, CancellationToken cancellationToken);
    Task<Error?> AcquireAccountAsync(Guid accountId, CancellationToken cancellationToken);
}
