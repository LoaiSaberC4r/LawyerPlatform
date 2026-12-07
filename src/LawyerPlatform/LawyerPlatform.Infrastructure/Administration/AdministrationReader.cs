using System.Text.Json;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.Administration;

internal sealed class AdministrationReader(
    LawyerPlatformDbContext dbContext, IEffectivePermissionReader effectivePermissions) : IAdministrationReader
{
    public async Task<PagedResult<AdministratorSummary>> ListAdministratorsAsync(
        AdministratorFilters filters, CancellationToken cancellationToken)
    {
        var query = Administrators();
        if (!string.IsNullOrWhiteSpace(filters.SearchText))
        {
            var term = filters.SearchText.Trim();
            query = query.Where(row => row.Profile.FullName.Contains(term) || row.Account.UserName.Contains(term) ||
                row.Account.Email.Contains(term));
        }

        if (filters.Status is { } status)
        {
            query = query.Where(row => row.Account.Status == status);
        }

        if (filters.RoleId is { } roleId)
        {
            query = query.Where(row => row.Profile.Roles.Any(assignment => assignment.AdministrativeRoleId == roleId));
        }

        var total = await query.LongCountAsync(cancellationToken);
        var rows = await query.OrderByDescending(row => row.Profile.CreatedOnUtc).ThenByDescending(row => row.Profile.Id)
            .Skip(Offset(filters.PageNumber, filters.PageSize)).Take(filters.PageSize)
            .Select(row => new
            {
                row.Profile.Id, row.Profile.UserAccountId, row.Profile.FullName, row.Account.UserName,
                row.Account.Email, row.Account.Status, row.Profile.CreatedOnUtc, row.Account.LastLoginOnUtc, row.Profile.RowVersion
            }).ToListAsync(cancellationToken);

        var roles = await ReadRoleSummariesAsync(rows.Select(row => row.Id).ToArray(), false, cancellationToken);
        return new PagedResult<AdministratorSummary>(filters.PageNumber, filters.PageSize, total, rows.Select(row =>
            new AdministratorSummary(row.Id, row.UserAccountId, row.FullName, row.UserName, row.Email, row.Status.ToString(),
                AsUtc(row.CreatedOnUtc), AsUtc(row.LastLoginOnUtc), roles[row.Id].ToArray(), Convert.ToBase64String(row.RowVersion))));
    }

    public async Task<AdministratorDetails?> GetAdministratorAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await Administrators().Where(item => item.Profile.Id == id)
            .Select(item => new
            {
                item.Profile.Id, item.Profile.UserAccountId, item.Profile.FullName, item.Account.UserName,
                item.Account.Email, item.Account.PhoneNumber, item.Account.Status, item.Account.IsFirstLogin,
                item.Profile.CreatedOnUtc, item.Profile.ModifiedOnUtc, item.Account.LastLoginOnUtc,
                item.Account.PasswordChangedOnUtc, item.Profile.RowVersion
            }).SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var roles = await ReadRoleSummariesAsync([id], false, cancellationToken);
        return new AdministratorDetails(row.Id, row.UserAccountId, row.FullName, row.UserName, row.Email, row.PhoneNumber,
            row.Status.ToString(), row.IsFirstLogin, AsUtc(row.CreatedOnUtc), AsUtc(row.ModifiedOnUtc), AsUtc(row.LastLoginOnUtc),
            AsUtc(row.PasswordChangedOnUtc), roles[id].ToArray(), Convert.ToBase64String(row.RowVersion));
    }

    public async Task<PagedResult<AdministrativeRoleListItem>> ListRolesAsync(
        AdministrativeRoleFilters filters, CancellationToken cancellationToken)
    {
        var query = dbContext.AdministrativeRoles.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filters.SearchText))
        {
            var term = AdministrativeRole.NormalizeName(filters.SearchText);
            query = query.Where(role => role.NormalizedNameAr.Contains(term) || role.NormalizedNameEn.Contains(term));
        }

        if (filters.IsActive is { } isActive)
        {
            query = query.Where(role => role.IsActive == isActive);
        }

        var catalog = PermissionCatalog.ActiveCodes.ToArray();
        var total = await query.LongCountAsync(cancellationToken);
        var rows = await query.OrderByDescending(role => role.CreatedOnUtc).ThenByDescending(role => role.Id)
            .Skip(Offset(filters.PageNumber, filters.PageSize)).Take(filters.PageSize)
            .Select(role => new
            {
                role.Id, role.NameAr, role.NameEn, role.IsActive, role.CreatedOnUtc, role.ModifiedOnUtc, role.RowVersion,
                Administrators = dbContext.AdministratorRoles.Count(assignment => assignment.AdministrativeRoleId == role.Id),
                PermissionCount = role.Permissions.Count,
                EffectiveCount = role.IsActive ? (from grant in dbContext.AdministrativeRolePermissions
                    join permission in dbContext.Permissions on grant.PermissionId equals permission.Id
                    where grant.AdministrativeRoleId == role.Id && permission.IsActive && catalog.Contains(permission.Code)
                    select permission.Id).Count() : 0
            }).ToListAsync(cancellationToken);

        return new PagedResult<AdministrativeRoleListItem>(filters.PageNumber, filters.PageSize, total, rows.Select(row =>
            new AdministrativeRoleListItem(row.Id, row.NameAr, row.NameEn, row.IsActive, row.Administrators,
                row.PermissionCount, row.EffectiveCount, AsUtc(row.CreatedOnUtc), AsUtc(row.ModifiedOnUtc), Convert.ToBase64String(row.RowVersion))));
    }

    public async Task<AdministrativeRoleDetails?> GetRoleAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await dbContext.AdministrativeRoles.AsNoTracking().Where(role => role.Id == id)
            .Select(role => new
            {
                role.Id, role.NameAr, role.NameEn, role.DescriptionAr, role.DescriptionEn, role.IsActive,
                role.CreatedOnUtc, role.ModifiedOnUtc, role.RowVersion,
                Administrators = dbContext.AdministratorRoles.Count(assignment => assignment.AdministrativeRoleId == id)
            }).SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var permissions = await ReadPermissionDetailsAsync(
            from grant in dbContext.AdministrativeRolePermissions
            join permission in dbContext.Permissions on grant.PermissionId equals permission.Id
            where grant.AdministrativeRoleId == id
            select permission, cancellationToken);

        return new AdministrativeRoleDetails(row.Id, row.NameAr, row.NameEn, row.DescriptionAr, row.DescriptionEn, row.IsActive,
            row.Administrators, permissions, AsUtc(row.CreatedOnUtc), AsUtc(row.ModifiedOnUtc), Convert.ToBase64String(row.RowVersion));
    }

    public Task<bool> RoleExistsAsync(Guid id, CancellationToken cancellationToken)
        => dbContext.AdministrativeRoles.AnyAsync(role => role.Id == id, cancellationToken);

    public async Task<IReadOnlyList<PermissionGroup>> GetCatalogAsync(CancellationToken cancellationToken)
    {
        var permissions = await ReadPermissionDetailsAsync(dbContext.Permissions, cancellationToken);
        var groups = permissions.ToLookup(permission => permission.Module, StringComparer.Ordinal);
        var knownModules = PermissionCatalog.Modules.Select(module => module.Code).ToHashSet(StringComparer.Ordinal);
        return PermissionCatalog.Modules.Select(module => new PermissionGroup(
                module.Code, module.NameAr, module.NameEn, groups[module.Code].ToArray()))
            .Concat(groups.Where(group => !knownModules.Contains(group.Key)).OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new PermissionGroup(group.Key, group.Key, group.Key, group.ToArray())))
            .ToArray();
    }

    public async Task<CurrentAdministrativeUser?> GetCurrentUserAsync(
        Guid accountId, AccountRole role, CancellationToken cancellationToken)
    {
        var row = await (
            from account in dbContext.UserAccounts.AsNoTracking()
            join profile in dbContext.AdministratorProfiles on account.Id equals profile.UserAccountId into profiles
            from profile in profiles.DefaultIfEmpty()
            where account.Id == accountId && account.Role == role && account.Status == AccountStatus.Active && !account.IsFirstLogin
            select new { ProfileId = (Guid?)profile!.Id, profile!.FullName, account.UserName, account.Email })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null || (role == AccountRole.Admin && row.ProfileId is null))
        {
            return null;
        }

        var fullAccess = role == AccountRole.SuperAdmin;
        var permissions = fullAccess ? PermissionCatalog.ActiveCodes.ToArray() :
            (await effectivePermissions.ReadAsync(accountId, cancellationToken)).Order(StringComparer.Ordinal).ToArray();
        var roles = row.ProfileId is { } id ? (await ReadRoleSummariesAsync([id], true, cancellationToken))[id].ToArray() : [];

        return new CurrentAdministrativeUser(accountId, row.ProfileId, row.FullName, row.UserName, row.Email, role.ToString(),
            nameof(AccountStatus.Active), fullAccess, fullAccess || permissions.Length > 0, roles, permissions);
    }

    public async Task<PagedResult<AdministrativeAuditSummary>> ListAuditAsync(AuditFilters filters, CancellationToken cancellationToken)
    {
        var query = dbContext.AdministrativeAuditLogs.AsNoTracking();
        if (filters.ActorUserId is { } actorId)
        {
            query = query.Where(log => log.ActorUserId == actorId);
        }

        if (filters.ActorRole is { } role)
        {
            query = query.Where(log => log.ActorRole == role);
        }

        if (!string.IsNullOrWhiteSpace(filters.Action))
        {
            query = query.Where(log => log.Action == filters.Action);
        }

        if (!string.IsNullOrWhiteSpace(filters.EntityType))
        {
            query = query.Where(log => log.EntityType == filters.EntityType);
        }

        if (!string.IsNullOrWhiteSpace(filters.EntityId))
        {
            query = query.Where(log => log.EntityId == filters.EntityId);
        }

        if (filters.FromUtc is { } from)
        {
            query = query.Where(log => log.CreatedOnUtc >= from.UtcDateTime);
        }

        if (filters.ToUtc is { } to)
        {
            query = query.Where(log => log.CreatedOnUtc <= to.UtcDateTime);
        }

        var total = await query.LongCountAsync(cancellationToken);
        var rows = await query.OrderByDescending(log => log.CreatedOnUtc).ThenByDescending(log => log.Id)
            .Skip(Offset(filters.PageNumber, filters.PageSize)).Take(filters.PageSize)
            .Select(log => new { log.Id, log.ActorUserId, log.ActorRole, log.Action, log.EntityType,
                log.EntityId, log.CorrelationId, log.CreatedOnUtc }).ToListAsync(cancellationToken);

        return new PagedResult<AdministrativeAuditSummary>(filters.PageNumber, filters.PageSize, total, rows.Select(log =>
            new AdministrativeAuditSummary(log.Id, log.ActorUserId, log.ActorRole.ToString(), log.Action, log.EntityType,
                log.EntityId, log.CorrelationId, AsUtc(log.CreatedOnUtc))));
    }

    public async Task<AdministrativeAuditDetails?> GetAuditAsync(Guid id, CancellationToken cancellationToken)
    {
        var log = await dbContext.AdministrativeAuditLogs.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        return log is null ? null : new AdministrativeAuditDetails(log.Id, log.ActorUserId, log.ActorRole.ToString(),
            log.Action, log.EntityType, log.EntityId, log.CorrelationId, AsUtc(log.CreatedOnUtc),
            ParseAuditValues(log.OldValues), ParseAuditValues(log.NewValues));
    }

    private IQueryable<AdministratorAccount> Administrators() =>
        from profile in dbContext.AdministratorProfiles.AsNoTracking()
        join account in dbContext.UserAccounts.AsNoTracking() on profile.UserAccountId equals account.Id
        where account.Role == AccountRole.Admin
        select new AdministratorAccount { Profile = profile, Account = account };

    private async Task<ILookup<Guid, AdministrativeRoleSummary>> ReadRoleSummariesAsync(
        Guid[] ids, bool activeOnly, CancellationToken cancellationToken)
    {
        var rows = await (
            from assignment in dbContext.AdministratorRoles.AsNoTracking()
            join role in dbContext.AdministrativeRoles.AsNoTracking() on assignment.AdministrativeRoleId equals role.Id
            where ids.Contains(assignment.AdministratorProfileId) && (!activeOnly || role.IsActive)
            orderby role.NormalizedNameEn, role.Id
            select new { assignment.AdministratorProfileId, role.Id, role.NameAr, role.NameEn, role.IsActive })
            .ToListAsync(cancellationToken);

        return rows.ToLookup(row => row.AdministratorProfileId,
            row => new AdministrativeRoleSummary(row.Id, row.NameAr, row.NameEn, row.IsActive));
    }

    private static async Task<IReadOnlyList<PermissionDetails>> ReadPermissionDetailsAsync(
        IQueryable<Permission> query, CancellationToken cancellationToken)
    {
        var rows = await query.AsNoTracking().OrderBy(permission => permission.Module).ThenBy(permission => permission.DisplayOrder)
            .ThenBy(permission => permission.Code)
            .Select(permission => new PermissionDetails(permission.Id, permission.Code, permission.Module,
                permission.NameAr, permission.NameEn, permission.DescriptionAr, permission.DescriptionEn, permission.IsActive,
                permission.DisplayOrder)).ToListAsync(cancellationToken);
        return rows.Select(row => row with { IsActive = row.IsActive && PermissionCatalog.IsSupported(row.Code) }).ToArray();
    }

    private static int Offset(int pageNumber, int pageSize)
        => (int)Math.Min((long)(pageNumber - 1) * pageSize, int.MaxValue);

    private static JsonElement? ParseAuditValues(string? json) => json is null ? null : JsonSerializer.Deserialize<JsonElement>(json);

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateTime? AsUtc(DateTime? value) => value.HasValue ? AsUtc(value.Value) : null;

    private sealed class AdministratorAccount
    {
        public required AdministratorProfile Profile { get; init; }
        public required UserAccount Account { get; init; }
    }
}
