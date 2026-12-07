using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;

namespace LawyerPlatform.Application.Features.Administration;

public interface IAdministrationReader
{
    Task<PagedResult<AdministratorSummary>> ListAdministratorsAsync(AdministratorFilters filters, CancellationToken cancellationToken);
    Task<AdministratorDetails?> GetAdministratorAsync(Guid id, CancellationToken cancellationToken);
    Task<PagedResult<AdministrativeRoleListItem>> ListRolesAsync(AdministrativeRoleFilters filters, CancellationToken cancellationToken);
    Task<AdministrativeRoleDetails?> GetRoleAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> RoleExistsAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<PermissionGroup>> GetCatalogAsync(CancellationToken cancellationToken);
    Task<CurrentAdministrativeUser?> GetCurrentUserAsync(Guid accountId, AccountRole role, CancellationToken cancellationToken);
    Task<PagedResult<AdministrativeAuditSummary>> ListAuditAsync(AuditFilters filters, CancellationToken cancellationToken);
    Task<AdministrativeAuditDetails?> GetAuditAsync(Guid id, CancellationToken cancellationToken);
}

public interface IAdministrationPersistence
{
    Task<IReadOnlyList<AdministrativeRole>> ReadRolesForAssignmentAsync(Guid[] ids, CancellationToken cancellationToken);
    Task<IReadOnlyList<Permission>> ReadPermissionsForAssignmentAsync(Guid[] ids, CancellationToken cancellationToken);
    Task<string[]> ReadPermissionCodesAsync(Guid[] ids, CancellationToken cancellationToken);
}
