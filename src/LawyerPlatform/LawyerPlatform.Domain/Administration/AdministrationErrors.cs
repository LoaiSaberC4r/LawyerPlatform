using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.Resources;

namespace LawyerPlatform.Domain.Administration;

public static class AdministrationErrors
{
    public static Error AccessDenied => Error.Security("Permission.AccessDenied", ErrorMessage.AccessForbidden);
    public static Error AdministratorNotFound => Error.NotFound("Administrator.NotFound", ErrorMessage.AdministratorNotFound);
    public static Error InvalidAccountRole => Error.Validation("Administrator.InvalidAccountRole", ErrorMessage.AdministratorInvalidRole);
    public static Error FullNameRequired => Error.Validation("Administrator.FullNameRequired", ErrorMessage.AdministratorFullNameRequired);
    public static Error ActiveRoleRequired => Error.Validation("Administrator.ActiveRoleRequired", ErrorMessage.AdministratorActiveRoleRequired);
    public static Error RoleNotFound => Error.NotFound("AdministrativeRole.NotFound", ErrorMessage.AdministrativeRoleNotFound);
    public static Error RoleInactive => Error.Validation("AdministrativeRole.Inactive", ErrorMessage.AdministrativeRoleInactive);
    public static Error InvalidRoleTransition => Error.Domain("AdministrativeRole.InvalidStatusTransition", ErrorMessage.InvalidStatusTransition);
    public static Error RoleNameRequired => Error.Validation("AdministrativeRole.NameRequired", ErrorMessage.AdministrativeRoleNameRequired);
    public static Error DuplicateNameAr => Error.Conflict("AdministrativeRole.DuplicateNameAr", ErrorMessage.AdministrativeRoleDuplicateNameAr);
    public static Error DuplicateNameEn => Error.Conflict("AdministrativeRole.DuplicateNameEn", ErrorMessage.AdministrativeRoleDuplicateNameEn);
    public static Error PermissionRequired => Error.Validation("AdministrativeRole.PermissionRequired", ErrorMessage.AdministrativeRolePermissionRequired);
    public static Error PermissionNotFound => Error.NotFound("Permission.NotFound", ErrorMessage.AdministrativePermissionNotFound);
    public static Error PermissionInactive => Error.Validation("Permission.Inactive", ErrorMessage.AdministrativePermissionInactive);
    public static Error InvalidSelection => Error.Validation("Administration.InvalidSelection", ErrorMessage.AdministrationInvalidSelection);
    public static Error ConcurrencyConflict => Error.Conflict("Administration.ConcurrencyConflict", ErrorMessage.AccountConcurrencyConflict);
    public static Error AuditNotFound => Error.NotFound("AdministrativeAuditLog.NotFound", ErrorMessage.RequestedResourceNotFound);
    public static Error OtpRequired => Error.Security("Auth.OtpVerificationRequired", ErrorMessage.AdminOtpVerificationRequired);
}
