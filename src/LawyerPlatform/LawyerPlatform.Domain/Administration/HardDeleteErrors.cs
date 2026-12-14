using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Domain.Administration;

public static class HardDeleteErrors
{
    public static Error GovernorateHardDeleteRequiresInactive => Error.Conflict("Governorate.HardDeleteRequiresInactive", ErrorMessage.GovernorateHardDeleteRequiresInactive);
    public static Error GovernorateHasCities => Error.Conflict("Governorate.HasCities", ErrorMessage.GovernorateHasCities);
    public static Error GovernorateHasLawyerOffices => Error.Conflict("Governorate.HasLawyerOffices", ErrorMessage.GovernorateHasLawyerOffices);
    public static Error CityHardDeleteRequiresInactive => Error.Conflict("City.HardDeleteRequiresInactive", ErrorMessage.CityHardDeleteRequiresInactive);
    public static Error CityHasAreas => Error.Conflict("City.HasAreas", ErrorMessage.CityHasAreas);
    public static Error CityHasLawyerOffices => Error.Conflict("City.HasLawyerOffices", ErrorMessage.CityHasLawyerOffices);
    public static Error AreaHardDeleteRequiresInactive => Error.Conflict("Area.HardDeleteRequiresInactive", ErrorMessage.AreaHardDeleteRequiresInactive);
    public static Error AreaHasLawyerOffices => Error.Conflict("Area.HasLawyerOffices", ErrorMessage.AreaHasLawyerOffices);
    public static Error LegalSpecializationHardDeleteRequiresInactive => Error.Conflict("LegalSpecialization.HardDeleteRequiresInactive", ErrorMessage.LegalSpecializationHardDeleteRequiresInactive);
    public static Error LegalSpecializationHasAssociatedLawyers => Error.Conflict("LegalSpecialization.HasAssociatedLawyers", ErrorMessage.LegalSpecializationHasAssociatedLawyers);
    public static Error LegalSpecializationHasConsultationRequests => Error.Conflict("LegalSpecialization.HasConsultationRequests", ErrorMessage.LegalSpecializationHasConsultationRequests);
    public static Error LawyerDocumentHardDeleteRequiresSoftDelete => Error.Conflict("LawyerDocument.HardDeleteRequiresSoftDelete", ErrorMessage.LawyerDocumentHardDeleteRequiresSoftDelete);
    public static Error LawyerDocumentHasVerificationHistory => Error.Conflict("LawyerDocument.HasVerificationHistory", ErrorMessage.LawyerDocumentHasVerificationHistory);
    public static Error LawyerDocumentProtectedVerificationStatus => Error.Conflict("LawyerDocument.ProtectedVerificationStatus", ErrorMessage.LawyerDocumentProtectedVerificationStatus);
    public static Error LawyerDocumentHasDependencies => Error.Conflict("LawyerDocument.HasDependencies", ErrorMessage.LawyerDocumentHasDependencies);
    public static Error LegalDocumentVersionHardDeleteRequiresSoftDelete => Error.Conflict("LegalDocumentVersion.HardDeleteRequiresSoftDelete", ErrorMessage.LegalDocumentVersionHardDeleteRequiresSoftDelete);
    public static Error LegalDocumentVersionPreviouslyPublished => Error.Conflict("LegalDocumentVersion.PreviouslyPublished", ErrorMessage.LegalDocumentVersionPreviouslyPublished);
    public static Error LegalDocumentVersionHasAcceptances => Error.Conflict("LegalDocumentVersion.HasAcceptances", ErrorMessage.LegalDocumentVersionHasAcceptances);
    public static Error LegalDocumentVersionHasDependencies => Error.Conflict("LegalDocumentVersion.HasDependencies", ErrorMessage.LegalDocumentVersionHasDependencies);

    public static Error DeletionReasonRequired => Error.Validation("HardDelete.DeletionReasonRequired", ErrorMessage.HardDeleteDeletionReasonRequired);
    public static Error DeletionReasonTooShort => Error.Validation("HardDelete.DeletionReasonTooShort", ErrorMessage.HardDeleteDeletionReasonTooShort);
    public static Error DeletionReasonTooLong => Error.Validation("HardDelete.DeletionReasonTooLong", ErrorMessage.HardDeleteDeletionReasonTooLong);
    public static Error SensitiveReason => Error.Validation("HardDelete.SensitiveReason", ErrorMessage.HardDeleteSensitiveReason);
    public static Error ConfirmationRequired => Error.Validation("HardDelete.ConfirmationRequired", ErrorMessage.HardDeleteConfirmationRequired);
    public static Error InvalidRowVersion => Error.Validation("HardDelete.InvalidRowVersion", ErrorMessage.HardDeleteInvalidRowVersion);
    public static Error ConcurrencyConflict => Error.Conflict("HardDelete.ConcurrencyConflict", ErrorMessage.HardDeleteConcurrencyConflict);
    public static Error ClientHardDeleteRequiresInactiveAccount => Error.Conflict("Client.HardDeleteRequiresInactiveAccount", ErrorMessage.ClientHardDeleteRequiresInactiveAccount);
    public static Error ClientHasConsultationRequests => Error.Conflict("Client.HasConsultationRequests", ErrorMessage.ClientHasConsultationRequests);
    public static Error ClientHasProtectedHistory => Error.Conflict("Client.HasProtectedHistory", ErrorMessage.ClientHasProtectedHistory);
    public static Error ClientHasDependencies => Error.Conflict("Client.HasDependencies", ErrorMessage.ClientHasDependencies);
    public static Error LawyerHardDeleteRequiresInactiveAccount => Error.Conflict("Lawyer.HardDeleteRequiresInactiveAccount", ErrorMessage.LawyerHardDeleteRequiresInactiveAccount);
    public static Error LawyerHardDeleteInvalidApprovalStatus => Error.Conflict("Lawyer.HardDeleteInvalidApprovalStatus", ErrorMessage.LawyerHardDeleteInvalidApprovalStatus);
    public static Error LawyerHasConsultationRequests => Error.Conflict("Lawyer.HasConsultationRequests", ErrorMessage.LawyerHasConsultationRequests);
    public static Error LawyerHasProtectedApprovalHistory => Error.Conflict("Lawyer.HasProtectedApprovalHistory", ErrorMessage.LawyerHasProtectedApprovalHistory);
    public static Error LawyerHasProtectedVerificationHistory => Error.Conflict("Lawyer.HasProtectedVerificationHistory", ErrorMessage.LawyerHasProtectedVerificationHistory);
    public static Error LawyerHasProtectedDocuments => Error.Conflict("Lawyer.HasProtectedDocuments", ErrorMessage.LawyerHasProtectedDocuments);
    public static Error LawyerHasDependencies => Error.Conflict("Lawyer.HasDependencies", ErrorMessage.LawyerHasDependencies);
    public static Error AdministratorHardDeleteRequiresInactiveAccount => Error.Conflict("Administrator.HardDeleteRequiresInactiveAccount", ErrorMessage.AdministratorHardDeleteRequiresInactiveAccount);
    public static Error AdministratorCannotDeleteSelf => Error.Conflict("Administrator.CannotDeleteSelf", ErrorMessage.AdministratorCannotDeleteSelf);
    public static Error AdministratorProtectedAccount => Error.Conflict("Administrator.ProtectedAccount", ErrorMessage.AdministratorProtectedAccount);
    public static Error AdministratorHasProtectedBusinessHistory => Error.Conflict("Administrator.HasProtectedBusinessHistory", ErrorMessage.AdministratorHasProtectedBusinessHistory);
    public static Error AdministratorHasDependencies => Error.Conflict("Administrator.HasDependencies", ErrorMessage.AdministratorHasDependencies);
    public static Error AdministrativeRoleHardDeleteRequiresInactive => Error.Conflict("AdministrativeRole.HardDeleteRequiresInactive", ErrorMessage.AdministrativeRoleHardDeleteRequiresInactive);
    public static Error AdministrativeRoleHasAssignedAdministrators => Error.Conflict("AdministrativeRole.HasAssignedAdministrators", ErrorMessage.AdministrativeRoleHasAssignedAdministrators);
}
