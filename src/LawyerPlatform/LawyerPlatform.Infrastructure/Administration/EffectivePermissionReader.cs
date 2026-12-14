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
            read = ReadCoreAsync(accountId, cancellationToken);
            _reads.Add(accountId, read);
        }

        return read;
    }

    private async Task<IReadOnlySet<string>> ReadCoreAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var codes = await (
            from profile in dbContext.AdministratorProfiles
            join assignment in dbContext.AdministratorRoles on profile.Id equals assignment.AdministratorProfileId
            join role in dbContext.AdministrativeRoles on assignment.AdministrativeRoleId equals role.Id
            join grant in dbContext.AdministrativeRolePermissions on role.Id equals grant.AdministrativeRoleId
            join permission in dbContext.Permissions on grant.PermissionId equals permission.Id
            where profile.UserAccountId == accountId && role.IsActive && permission.IsActive
            select permission.Code).AsNoTracking().Distinct().ToListAsync(cancellationToken);

        return codes.Where(PermissionCatalog.IsSupported).ToHashSet(StringComparer.Ordinal);
    }
}
