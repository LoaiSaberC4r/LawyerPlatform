using System.Data;
using LawyerPlatform.Application.Abstractions.Seeding;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.Seeding;

internal sealed class PermissionCatalogSeeder(LawyerPlatformDbContext dbContext) : ISeeder
{
    public int ExecutionOrder => 600;

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        if (dbContext.Database.IsSqlServer())
        {
            await dbContext.Database.ExecuteSqlRawAsync("""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource = N'LawyerPlatform.PermissionCatalog',
                    @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 30000;
                IF @result < 0 THROW 51000, 'Could not lock permission catalog.', 1;
                """, cancellationToken);
        }

        var existing = await dbContext.Permissions.ToDictionaryAsync(permission => permission.Code, cancellationToken);
        foreach (var definition in PermissionCatalog.Definitions)
        {
            if (!existing.Remove(definition.Code, out var permission))
            {
                permission = new Permission(definition.Code);
                dbContext.Permissions.Add(permission);
            }

            permission.Synchronize(definition.Module, definition.NameAr, definition.NameEn, definition.DescriptionAr,
                definition.DescriptionEn, definition.DisplayOrder, definition.IsActive);
        }

        foreach (var retired in existing.Values)
        {
            retired.Retire();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
