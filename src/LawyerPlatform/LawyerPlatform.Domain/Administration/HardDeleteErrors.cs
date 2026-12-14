using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Domain.Administration;

public static class HardDeleteErrors
{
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
