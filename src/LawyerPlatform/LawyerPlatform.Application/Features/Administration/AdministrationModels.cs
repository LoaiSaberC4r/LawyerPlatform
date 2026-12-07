using System.Text.Json;
using LawyerPlatform.Domain.Accounts;

namespace LawyerPlatform.Application.Features.Administration;

public sealed record AdministrativeRoleSummary(Guid Id, string NameAr, string NameEn, bool IsActive);

public sealed record AdministratorSummary(
    Guid Id, Guid UserAccountId, string FullName, string UserName, string Email, string Status,
    DateTime CreatedOnUtc, DateTime? LastLoginOnUtc, IReadOnlyList<AdministrativeRoleSummary> Roles, string RowVersion);

public sealed record AdministratorDetails(
    Guid Id, Guid UserAccountId, string FullName, string UserName, string Email, string PhoneNumber,
    string Status, bool IsFirstLogin, DateTime CreatedOnUtc, DateTime? ModifiedOnUtc, DateTime? LastLoginOnUtc,
    DateTime PasswordChangedOnUtc, IReadOnlyList<AdministrativeRoleSummary> Roles, string RowVersion);

public sealed record AdministrativeRoleListItem(
    Guid Id, string NameAr, string NameEn, bool IsActive, int AssignedAdministratorCount, int PermissionCount,
    int EffectivePermissionCount, DateTime CreatedOnUtc, DateTime? ModifiedOnUtc, string RowVersion);

public sealed record PermissionDetails(
    Guid Id, string Code, string Module, string NameAr, string NameEn, string DescriptionAr,
    string DescriptionEn, bool IsActive, int DisplayOrder);

public sealed record PermissionGroup(string Module, string NameAr, string NameEn, IReadOnlyList<PermissionDetails> Permissions);

public sealed record AdministrativeRoleDetails(
    Guid Id, string NameAr, string NameEn, string? DescriptionAr, string? DescriptionEn, bool IsActive,
    int AssignedAdministratorCount, IReadOnlyList<PermissionDetails> Permissions,
    DateTime CreatedOnUtc, DateTime? ModifiedOnUtc, string RowVersion);

public sealed record AdministrativeAuditSummary(
    Guid Id, Guid ActorUserId, string ActorRole, string Action, string EntityType, string EntityId,
    string CorrelationId, DateTime CreatedOnUtc);

public sealed record AdministrativeAuditDetails(
    Guid Id, Guid ActorUserId, string ActorRole, string Action, string EntityType, string EntityId,
    string CorrelationId, DateTime CreatedOnUtc, JsonElement? OldValues, JsonElement? NewValues);

public sealed record CurrentAdministrativeUser(
    Guid UserAccountId, Guid? AdministratorId, string? FullName, string UserName, string Email, string Role,
    string AccountStatus, bool HasFullAccess, bool HasAdministrativeAccess,
    IReadOnlyList<AdministrativeRoleSummary> Roles, IReadOnlyList<string> Permissions);

public sealed record AdministratorIdentity(string FullName, string UserName, string Email, string PhoneNumber);

public enum AdministratorStatusOperation
{
    Activate, Deactivate, Suspend, Reactivate
}

public sealed record AdministratorFilters(string? SearchText = null, AccountStatus? Status = null,
    Guid? RoleId = null, int PageNumber = 1, int PageSize = 20);

public sealed record AdministrativeRoleFilters(string? SearchText = null, bool? IsActive = null,
    int PageNumber = 1, int PageSize = 20);

public sealed record AuditFilters(Guid? ActorUserId = null, AccountRole? ActorRole = null, string? Action = null,
    string? EntityType = null, string? EntityId = null, DateTimeOffset? FromUtc = null, DateTimeOffset? ToUtc = null,
    int PageNumber = 1, int PageSize = 20);
