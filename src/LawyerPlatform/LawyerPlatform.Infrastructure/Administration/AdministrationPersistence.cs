using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.Administration;

internal sealed class AdministrationPersistence(LawyerPlatformDbContext dbContext) : IAdministrationPersistence
{
    public async Task<IReadOnlyList<AdministrativeRole>> ReadRolesForAssignmentAsync(Guid[] ids, CancellationToken cancellationToken)
    {
        EnsureTransaction();
        // Hold shared locks until the enclosing command commits. A role cannot become inactive between
        // validation and the insertion of an assignment, including when read-committed snapshot is enabled.
        var roles = dbContext.Database.IsSqlServer()
            ? dbContext.AdministrativeRoles.FromSqlRaw("SELECT * FROM [AdministrativeRoles] WITH (HOLDLOCK)")
            : dbContext.AdministrativeRoles;

        return await roles.AsNoTracking().Where(role => ids.Contains(role.Id)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Permission>> ReadPermissionsForAssignmentAsync(Guid[] ids, CancellationToken cancellationToken)
    {
        EnsureTransaction();
        var permissions = dbContext.Database.IsSqlServer()
            ? dbContext.Permissions.FromSqlRaw("SELECT * FROM [Permissions] WITH (HOLDLOCK)")
            : dbContext.Permissions;

        return await permissions.AsNoTracking().Where(permission => ids.Contains(permission.Id)).ToListAsync(cancellationToken);
    }

    public Task<string[]> ReadPermissionCodesAsync(Guid[] ids, CancellationToken cancellationToken)
        => dbContext.Permissions.AsNoTracking().Where(permission => ids.Contains(permission.Id)).OrderBy(permission => permission.Code)
            .Select(permission => permission.Code).ToArrayAsync(cancellationToken);

    private void EnsureTransaction()
    {
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("An active transaction is required to validate administrative assignments.");
        }
    }
}
