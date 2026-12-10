using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Domain.LegalDocuments;

public static class LegalAgreementAcceptanceErrors
{
    public static Error AcceptanceRequired => Error.Security("LegalAgreement.AcceptanceRequired",
        ErrorMessage.LegalAgreementAcceptanceRequired);

    public static Error AcceptanceSetInvalid => Error.Validation("LegalAgreement.AcceptanceSetInvalid",
        ErrorMessage.LegalAgreementAcceptanceSetInvalid);

    public static Error InvalidLanguage => Error.Validation("LegalAgreement.InvalidLanguage",
        ErrorMessage.LegalAgreementInvalidLanguage);

    public static Error VersionOutdated => Error.Conflict("LegalAgreement.VersionOutdated",
        ErrorMessage.LegalAgreementVersionOutdated);

    public static Error RequiredDocumentUnavailable => Error.Infra("LegalAgreement.RequiredDocumentUnavailable",
        ErrorMessage.LegalAgreementRequiredDocumentUnavailable);

    public static Error InvalidActor => Error.Security("LegalAgreement.InvalidActor",
        ErrorMessage.LegalAgreementInvalidActor);

    public static Error GuestRequestNotFound => Error.NotFound("LegalAgreement.GuestRequestNotFound",
        ErrorMessage.LegalAgreementGuestRequestNotFound);

    public static Error ConcurrencyConflict => Error.Conflict("LegalAgreement.ConcurrencyConflict",
        ErrorMessage.LegalAgreementConcurrencyConflict);

    public static Error TemporarilyUnavailable => Error.Infra("LegalAgreement.TemporarilyUnavailable",
        ErrorMessage.LegalAgreementTemporarilyUnavailable);

}
