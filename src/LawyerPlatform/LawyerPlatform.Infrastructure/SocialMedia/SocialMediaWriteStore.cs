using BuildingBlock.Application.Time;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.SocialMedia;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.SocialMedia;
using LawyerPlatform.Infrastructure.Administration;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.SocialMedia;

internal sealed class SocialMediaWriteStore(LawyerPlatformDbContext db, IDateTimeProvider clock) : ISocialMediaWriteStore
{
    public async Task<bool> AuthorizeForUpdateAsync(UserAuthenticationState actor,
        IReadOnlyList<string> permissions, CancellationToken ct)
    {
        RequireTransaction();
        var accounts = db.Database.IsSqlServer()
            ? db.UserAccounts.FromSqlRaw("SELECT * FROM [UserAccounts] WITH (HOLDLOCK)") : db.UserAccounts;
        if (!await accounts.AsNoTracking().AnyAsync(a => a.Id == actor.UserAccountId && a.Role == actor.Role &&
                a.Status == AccountStatus.Active && !a.IsFirstLogin && a.CredentialVersion == actor.CredentialVersion, ct))
            return false;
        if (actor.Role == AccountRole.SuperAdmin) return true;
        if (actor.Role != AccountRole.Admin || permissions.Count == 0) return false;

        // Recheck the live grant chain under transaction locks, bypassing request-scoped reads.
        var grants = await EffectivePermissionReader.ReadCoreAsync(db, actor.UserAccountId, true, ct);
        return permissions.All(grants.Contains);
    }

    public async Task<IReadOnlyList<SocialMediaLink>> LockAllAsync(CancellationToken ct)
    {
        RequireTransaction();
        // One lock covers the entire fixed set, including unchanged and inactive links. Read-committed
        // scans cannot cross the reorder, while snapshot readers can still see the old permutation.
        var links = db.Database.IsSqlServer()
            ? db.SocialMediaLinks.FromSqlRaw("SELECT * FROM [SocialMediaLinks] WITH (TABLOCKX, HOLDLOCK)")
            : db.SocialMediaLinks;
        return await links.AsNoTracking().OrderBy(link => link.Platform).ToListAsync(ct);
    }

    public async Task<bool> ApplyOrderAsync(IReadOnlyList<SocialMediaLink> links, CancellationToken ct)
    {
        RequireTransaction();
        var order = links.OrderBy(link => link.Platform).Select(link => link.DisplayOrder).ToArray();
        if (!order.Order().SequenceEqual(Enumerable.Range(1, SocialMediaLink.PlatformCount)))
            return false;

        if (db.Database.IsSqlServer())
            await UpdateSqlServerAsync(order, ct);
        else
            await UpdateSqliteAsync(links, ct);

        // A previous command dispatched in the same scope might still track the pre-reorder token.
        foreach (var entry in db.ChangeTracker.Entries<SocialMediaLink>().Where(e => e.State == EntityState.Unchanged).ToArray())
            entry.State = EntityState.Detached;

        var persisted = await db.SocialMediaLinks.AsNoTracking().OrderBy(link => link.Platform)
            .Select(link => link.DisplayOrder).ToArrayAsync(ct);
        return order.SequenceEqual(persisted);
    }

    private async Task UpdateSqlServerAsync(int[] order, CancellationToken ct)
    {
        // SQL Server maintains the unique index for the complete set in a single UPDATE. A series
        // of tracked per-row UPDATEs would collide on swaps. Keep both range and uniqueness enforced.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE link
            SET [DisplayOrder] = desired.position, [ModifiedOnUtc] = {clock.UtcNow}
            FROM [SocialMediaLinks] AS link
            JOIN (VALUES (1, {order[0]}), (2, {order[1]}), (3, {order[2]}),
                         (4, {order[3]}), (5, {order[4]}), (6, {order[5]}),
                         (7, {order[6]}), (8, {order[7]}), (9, {order[8]}))
                AS desired(platform, position) ON desired.platform = link.[Platform]
            WHERE link.[DisplayOrder] <> desired.position
            """, ct);
    }

    private async Task UpdateSqliteAsync(IReadOnlyList<SocialMediaLink> links, CancellationToken ct)
    {
        // The SQLite test provider checks uniqueness row by row and has no generated rowversions.
        var now = clock.UtcNow;
        foreach (var link in links)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [SocialMediaLinks]
                SET [DisplayOrder] = {-link.DisplayOrder}, [ModifiedOnUtc] = {now}, [RowVersion] = {Guid.NewGuid().ToByteArray()[..8]}
                WHERE [Id] = {link.Id} AND [DisplayOrder] <> {link.DisplayOrder}
                """, ct);
        }
        await db.SocialMediaLinks.Where(link => link.DisplayOrder < 0)
            .ExecuteUpdateAsync(set => set.SetProperty(link => link.DisplayOrder, link => -link.DisplayOrder), ct);
    }

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Social media writes require the command transaction.");
    }
}
