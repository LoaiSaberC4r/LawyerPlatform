namespace LawyerPlatform.Api.Contracts.Administration;

public sealed record CreateAdministratorRequest(string FullName, string UserName, string Email, string PhoneNumber,
    string InitialPassword, string ConfirmPassword, Guid[] RoleIds);

public sealed record UpdateAdministratorRequest(string FullName, string UserName, string Email, string PhoneNumber,
    string RowVersion);

public sealed record ReplaceAdministratorRolesRequest(Guid[] RoleIds, string RowVersion);

public sealed record AdministratorStatusRequest(string RowVersion, string? Reason);

public sealed record ResetAdministratorPasswordRequest(string InitialPassword, string ConfirmPassword, string RowVersion);

public sealed record CreateAdministrativeRoleRequest(string NameAr, string NameEn, string? DescriptionAr,
    string? DescriptionEn, Guid[] PermissionIds);

public sealed record UpdateAdministrativeRoleRequest(string NameAr, string NameEn, string? DescriptionAr,
    string? DescriptionEn, string RowVersion);

public sealed record ReplaceAdministrativeRolePermissionsRequest(Guid[] PermissionIds, string RowVersion);

public sealed record AdministrativeRoleStatusRequest(string RowVersion);
