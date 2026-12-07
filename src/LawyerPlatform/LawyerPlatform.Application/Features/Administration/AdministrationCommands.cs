using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Persistence;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;

namespace LawyerPlatform.Application.Features.Administration;

public interface IAdministrationCommand<T> : ICommand<T>, ISuperAdminRequest,
    ITransactionalCommand<LawyerPlatformWritePersistence>;

public sealed record CreateAdministratorCommand(AdministratorIdentity Identity, string InitialPassword,
    string ConfirmPassword, Guid[] RoleIds) : IAdministrationCommand<AdministratorDetails>;

public sealed record UpdateAdministratorCommand(Guid Id, AdministratorIdentity Identity, string RowVersion)
    : IAdministrationCommand<bool>;

public sealed record ReplaceAdministratorRolesCommand(Guid Id, Guid[] RoleIds, string RowVersion)
    : IAdministrationCommand<bool>;

public sealed record ChangeAdministratorStatusCommand(Guid Id, AdministratorStatusOperation Operation, string? Reason, string RowVersion)
    : IAdministrationCommand<bool>;

public sealed record ResetAdministratorPasswordCommand(Guid Id, string InitialPassword, string ConfirmPassword, string RowVersion)
    : IAdministrationCommand<bool>;

public sealed record RevokeAdministratorSessionsCommand(Guid Id, string? Reason, string RowVersion)
    : IAdministrationCommand<bool>;

public sealed record AdministrativeRoleIdentity(string NameAr, string NameEn, string? DescriptionAr, string? DescriptionEn);

public sealed record CreateAdministrativeRoleCommand(AdministrativeRoleIdentity Identity, Guid[] PermissionIds)
    : IAdministrationCommand<AdministrativeRoleDetails>;

public sealed record UpdateAdministrativeRoleCommand(Guid Id, AdministrativeRoleIdentity Identity, string RowVersion)
    : IAdministrationCommand<bool>;

public sealed record ReplaceAdministrativeRolePermissionsCommand(Guid Id, Guid[] PermissionIds, string RowVersion)
    : IAdministrationCommand<bool>;

public sealed record ChangeAdministrativeRoleStatusCommand(Guid Id, bool Activate, string RowVersion)
    : IAdministrationCommand<bool>;
