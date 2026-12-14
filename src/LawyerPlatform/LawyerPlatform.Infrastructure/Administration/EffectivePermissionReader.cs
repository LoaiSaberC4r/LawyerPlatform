using LawyerPlatform.Application.Security;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.Administration;

internal sealed class EffectivePermissionReader(LawyerPlatformDbContext dbContext) : IEffectivePermissionReader
{
    private readonly Dictionary<Guid, Task<IReadOnlySet<string>>> _reads = [];

    internal void Clear() => _reads.Clear();

    public Task<IReadOnlySet<string>> ReadAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (!_reads.TryGetValue(accountId, out var read))
        {
            read = ReadCoreAsync(dbContext, accountId, false, cancellationToken);
            _reads.Add(accountId, read);
        }

        return read;
    }

    internal static async Task<IReadOnlySet<string>> ReadCoreAsync(LawyerPlatformDbContext db, Guid accountId,
        bool holdLocks, CancellationToken cancellationToken)
    {
        var locked = holdLocks && db.Database.IsSqlServer();
        var profiles = locked ? db.AdministratorProfiles.FromSqlRaw("SELECT * FROM [AdministratorProfiles] WITH (HOLDLOCK)") : db.AdministratorProfiles;
        var assignments = locked ? db.AdministratorRoles.FromSqlRaw("SELECT * FROM [AdministratorRoles] WITH (HOLDLOCK)") : db.AdministratorRoles;
        var roles = locked ? db.AdministrativeRoles.FromSqlRaw("SELECT * FROM [AdministrativeRoles] WITH (HOLDLOCK)") : db.AdministrativeRoles;
        var grants = locked ? db.AdministrativeRolePermissions.FromSqlRaw("SELECT * FROM [AdministrativeRolePermissions] WITH (HOLDLOCK)") : db.AdministrativeRolePermissions;
        var permissions = locked ? db.Permissions.FromSqlRaw("SELECT * FROM [Permissions] WITH (HOLDLOCK)") : db.Permissions;
        var codes = await (
            from profile in profiles
            join assignment in assignments on profile.Id equals assignment.AdministratorProfileId
            join role in roles on assignment.AdministrativeRoleId equals role.Id
            join grant in grants on role.Id equals grant.AdministrativeRoleId
            join permission in permissions on grant.PermissionId equals permission.Id
            where profile.UserAccountId == accountId && role.IsActive && permission.IsActive
            select permission.Code).AsNoTracking().Distinct().ToListAsync(cancellationToken);

        return codes.Where(PermissionCatalog.IsSupported).ToHashSet(StringComparer.Ordinal);
    }
}
