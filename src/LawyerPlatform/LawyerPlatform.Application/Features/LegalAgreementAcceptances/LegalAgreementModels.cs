using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.LegalDocuments;

namespace LawyerPlatform.Application.Features.LegalAgreementAcceptances;

public sealed record LegalAgreementAcceptanceInput(Guid VersionId, string? Language);

public sealed record LegalAgreementStatus(
    string ActorType, string Status, bool IsAcceptanceComplete, IReadOnlyList<LegalAgreementStatusItem> Agreements);

public sealed record LegalAgreementStatusItem(
    string DocumentType, string ActionType, bool IsAvailable, Guid? CurrentVersionId, int? CurrentVersionNumber,
    string? Title, string? Language, DateTime? EffectiveFromUtc, bool IsAccepted, LatestLegalAgreementAcceptance? LatestAcceptance);

public sealed record LatestLegalAgreementAcceptance(Guid VersionId, int VersionNumber, string Language, DateTime AcceptedOnUtc);

public sealed record LegalAgreementHistoryItem(
    Guid Id, string DocumentType, Guid VersionId, int VersionNumber, string ActorType, string AcceptanceSource,
    string ActionType, string Language, DateTime AcceptedOnUtc);

public sealed record AdminAccountAgreementAcceptances(
    Guid ProfileId, LegalAgreementStatus AgreementStatus, PagedResult<LegalAgreementHistoryItem> History);

public sealed record AdminGuestAgreementAcceptances(
    Guid RequestId, string ActorType, IReadOnlyList<LegalAgreementHistoryItem> Acceptances);

public enum LegalAgreementComplianceStatus
{
    NotApplicable,
    UpToDate,
    AcceptanceRequired,
    ConfigurationUnavailable
}

internal static class LegalAgreementRules
{
    private static readonly IReadOnlyList<LegalDocumentType> Standard =
        [LegalDocumentType.TermsAndConditions, LegalDocumentType.PrivacyPolicy];
    private static readonly IReadOnlyList<LegalDocumentType> Professional =
        [LegalDocumentType.TermsAndConditions, LegalDocumentType.PrivacyPolicy, LegalDocumentType.LawyerAgreement];

    public static IReadOnlyList<LegalDocumentType> RequiredTypes(LegalAgreementActorType actor) => actor switch
    {
        LegalAgreementActorType.Client or LegalAgreementActorType.Guest => Standard,
        LegalAgreementActorType.Lawyer => Professional,
        _ => []
    };

    public static LegalAgreementActorType? ForRole(AccountRole role) => role switch
    {
        AccountRole.Client => LegalAgreementActorType.Client,
        AccountRole.Lawyer => LegalAgreementActorType.Lawyer,
        _ => null
    };

    public static string Action(LegalDocumentType type) =>
        type == LegalDocumentType.PrivacyPolicy ? "Acknowledgment" : "Agreement";
}
