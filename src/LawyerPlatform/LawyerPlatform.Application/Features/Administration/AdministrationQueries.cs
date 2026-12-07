using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Administration;

namespace LawyerPlatform.Application.Features.Administration;

public sealed record ListAdministratorsQuery(AdministratorFilters Filters) : IQuery<PagedResult<AdministratorSummary>>, ISuperAdminRequest;
public sealed record GetAdministratorQuery(Guid Id) : IQuery<AdministratorDetails>, ISuperAdminRequest;
public sealed record ListAdministrativeRolesQuery(AdministrativeRoleFilters Filters) : IQuery<PagedResult<AdministrativeRoleListItem>>, ISuperAdminRequest;
public sealed record GetAdministrativeRoleQuery(Guid Id) : IQuery<AdministrativeRoleDetails>, ISuperAdminRequest;
public sealed record ListAssignedAdministratorsQuery(Guid Id, AdministratorFilters Filters) : IQuery<PagedResult<AdministratorSummary>>, ISuperAdminRequest;
public sealed record GetPermissionCatalogQuery : IQuery<IReadOnlyList<PermissionGroup>>, ISuperAdminRequest;
public sealed record ListAdministrativeAuditQuery(AuditFilters Filters) : IQuery<PagedResult<AdministrativeAuditSummary>>, ISuperAdminRequest;
public sealed record GetAdministrativeAuditQuery(Guid Id) : IQuery<AdministrativeAuditDetails>, ISuperAdminRequest;
public sealed record GetCurrentAdministrativeUserQuery : IQuery<CurrentAdministrativeUser>, IAdministrativeAccessRequest;

internal sealed class AdministrationQueryHandler(IAdministrationReader reader, AdministrativeAuthorization authorization)
    : IQueryHandler<ListAdministratorsQuery, PagedResult<AdministratorSummary>>,
      IQueryHandler<GetAdministratorQuery, AdministratorDetails>,
      IQueryHandler<ListAdministrativeRolesQuery, PagedResult<AdministrativeRoleListItem>>,
      IQueryHandler<GetAdministrativeRoleQuery, AdministrativeRoleDetails>,
      IQueryHandler<ListAssignedAdministratorsQuery, PagedResult<AdministratorSummary>>,
      IQueryHandler<GetPermissionCatalogQuery, IReadOnlyList<PermissionGroup>>,
      IQueryHandler<ListAdministrativeAuditQuery, PagedResult<AdministrativeAuditSummary>>,
      IQueryHandler<GetAdministrativeAuditQuery, AdministrativeAuditDetails>,
      IQueryHandler<GetCurrentAdministrativeUserQuery, CurrentAdministrativeUser>
{
    public async Task<Result<PagedResult<AdministratorSummary>>> Handle(ListAdministratorsQuery query, CancellationToken cancellationToken)
        => Result<PagedResult<AdministratorSummary>>.Ok(await reader.ListAdministratorsAsync(query.Filters, cancellationToken));

    public async Task<Result<AdministratorDetails>> Handle(GetAdministratorQuery query, CancellationToken cancellationToken)
        => await reader.GetAdministratorAsync(query.Id, cancellationToken) is { } administrator
            ? Result<AdministratorDetails>.Ok(administrator) : Result<AdministratorDetails>.Fail(AdministrationErrors.AdministratorNotFound);

    public async Task<Result<PagedResult<AdministrativeRoleListItem>>> Handle(ListAdministrativeRolesQuery query, CancellationToken cancellationToken)
        => Result<PagedResult<AdministrativeRoleListItem>>.Ok(await reader.ListRolesAsync(query.Filters, cancellationToken));

    public async Task<Result<AdministrativeRoleDetails>> Handle(GetAdministrativeRoleQuery query, CancellationToken cancellationToken)
        => await reader.GetRoleAsync(query.Id, cancellationToken) is { } role
            ? Result<AdministrativeRoleDetails>.Ok(role) : Result<AdministrativeRoleDetails>.Fail(AdministrationErrors.RoleNotFound);

    public async Task<Result<PagedResult<AdministratorSummary>>> Handle(ListAssignedAdministratorsQuery query, CancellationToken cancellationToken)
        => await reader.RoleExistsAsync(query.Id, cancellationToken)
            ? Result<PagedResult<AdministratorSummary>>.Ok(await reader.ListAdministratorsAsync(
                query.Filters with { RoleId = query.Id }, cancellationToken))
            : Result<PagedResult<AdministratorSummary>>.Fail(AdministrationErrors.RoleNotFound);

    public async Task<Result<IReadOnlyList<PermissionGroup>>> Handle(GetPermissionCatalogQuery query, CancellationToken cancellationToken)
        => Result<IReadOnlyList<PermissionGroup>>.Ok(await reader.GetCatalogAsync(cancellationToken));

    public async Task<Result<PagedResult<AdministrativeAuditSummary>>> Handle(ListAdministrativeAuditQuery query, CancellationToken cancellationToken)
        => Result<PagedResult<AdministrativeAuditSummary>>.Ok(await reader.ListAuditAsync(query.Filters, cancellationToken));

    public async Task<Result<AdministrativeAuditDetails>> Handle(GetAdministrativeAuditQuery query, CancellationToken cancellationToken)
        => await reader.GetAuditAsync(query.Id, cancellationToken) is { } log
            ? Result<AdministrativeAuditDetails>.Ok(log) : Result<AdministrativeAuditDetails>.Fail(AdministrationErrors.AuditNotFound);

    public async Task<Result<CurrentAdministrativeUser>> Handle(GetCurrentAdministrativeUserQuery query, CancellationToken cancellationToken)
    {
        var (actor, error) = await authorization.GetActorAsync(false, cancellationToken);
        if (error is not null)
        {
            return Result<CurrentAdministrativeUser>.Fail(error);
        }

        return await reader.GetCurrentUserAsync(actor!.UserAccountId, actor.Role, cancellationToken) is { } user
            ? Result<CurrentAdministrativeUser>.Ok(user) : Result<CurrentAdministrativeUser>.Fail(AdministrationErrors.AccessDenied);
    }
}
