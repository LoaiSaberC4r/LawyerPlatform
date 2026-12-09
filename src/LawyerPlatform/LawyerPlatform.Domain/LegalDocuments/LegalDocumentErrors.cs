using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Domain.LegalDocuments;

public static class LegalDocumentErrors
{
    public static Error NotFound => Error.NotFound("LegalDocument.NotFound", ErrorMessage.LegalDocumentNotFound);
    public static Error VersionNotFound => Error.NotFound("LegalDocument.VersionNotFound", ErrorMessage.LegalDocumentVersionNotFound);
    public static Error NotPublished => Error.NotFound("LegalDocument.NotPublished", ErrorMessage.LegalDocumentNotPublished);
    public static Error InvalidType => Error.Validation("LegalDocument.InvalidType", ErrorMessage.LegalDocumentInvalidType);
    public static Error InvalidStatus => Error.Validation("LegalDocument.InvalidStatus", ErrorMessage.LegalDocumentInvalidStatus);
    public static Error DraftAlreadyExists => Error.Conflict("LegalDocument.DraftAlreadyExists", ErrorMessage.LegalDocumentDraftAlreadyExists);
    public static Error InvalidSourceVersion => Error.Validation("LegalDocument.InvalidSourceVersion", ErrorMessage.LegalDocumentInvalidSourceVersion);
    public static Error EditNotAllowed => Error.Conflict("LegalDocument.EditNotAllowed", ErrorMessage.LegalDocumentEditNotAllowed);
    public static Error DeleteNotAllowed => Error.Conflict("LegalDocument.DeleteNotAllowed", ErrorMessage.LegalDocumentDeleteNotAllowed);
    public static Error PublishNotAllowed => Error.Conflict("LegalDocument.PublishNotAllowed", ErrorMessage.LegalDocumentPublishNotAllowed);
    public static Error DeactivationNotAllowed => Error.Conflict("LegalDocument.DeactivationNotAllowed", ErrorMessage.LegalDocumentDeactivationNotAllowed);
    public static Error IncompleteContent => Error.Validation("LegalDocument.IncompleteContent", ErrorMessage.LegalDocumentIncompleteContent);
    public static Error ChangeSummaryRequired => Error.Validation("LegalDocument.ChangeSummaryRequired", ErrorMessage.LegalDocumentChangeSummaryRequired);
    public static Error DeactivationReasonRequired => Error.Validation("LegalDocument.DeactivationReasonRequired", ErrorMessage.LegalDocumentDeactivationReasonRequired);
    public static Error InvalidRowVersion => Error.Validation("LegalDocument.InvalidRowVersion", ErrorMessage.LegalDocumentInvalidRowVersion);
    public static Error ConcurrencyConflict => Error.Conflict("LegalDocument.ConcurrencyConflict", ErrorMessage.LegalDocumentConcurrencyConflict);
    public static Error InvalidHtmlContent => Error.Validation("LegalDocument.InvalidHtmlContent", ErrorMessage.LegalDocumentInvalidHtmlContent);
    public static Error ContentTooLarge => Error.Validation("LegalDocument.ContentTooLarge", ErrorMessage.LegalDocumentContentTooLarge);
    public static Error VersionLimitReached => Error.Conflict("LegalDocument.VersionLimitReached", ErrorMessage.LegalDocumentVersionLimitReached);
}
