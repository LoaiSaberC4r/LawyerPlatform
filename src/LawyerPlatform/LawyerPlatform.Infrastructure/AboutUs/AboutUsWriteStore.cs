using System.Diagnostics;
using System.Text.Json;
using BuildingBlock.Application.Time;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.AboutUs;
using LawyerPlatform.Domain.AboutUs;
using LawyerPlatform.Infrastructure.Administration;
using LawyerPlatform.Infrastructure.Media;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.AboutUs;

internal sealed class AboutUsWriteStore(LawyerPlatformDbContext db, IDateTimeProvider clock) : IAboutUsWriteStore
{
    public Task<bool> AuthorizeAsync(UserAuthenticationState actor, IReadOnlyList<string> permissions, CancellationToken ct) =>
        TransactionalPermissionCheck.AuthorizeAsync(db, actor, permissions, ct);

    public async Task<IReadOnlyList<AboutUsPosition>> LockAsync(AboutUsTarget collection, CancellationToken ct)
    {
        RequireTransaction();
        // The same lock coordinates every writer, even when the service table is empty.
        // Discard stale tracked instances from previous dispatches in this scope before loading a target.
        foreach (var entry in db.ChangeTracker.Entries<IAboutUsItem>().Where(e => e.State == EntityState.Unchanged).ToArray())
            entry.State = EntityState.Detached;

        var sql = db.Database.IsSqlServer();
        if (collection == AboutUsTarget.Services)
        {
            var services = sql ? db.AboutUsServices.FromSqlRaw("SELECT * FROM [AboutUsServices] WITH (TABLOCKX, HOLDLOCK)") : db.AboutUsServices;
            return await services.AsNoTracking().OrderBy(x => x.DisplayOrder)
                .Select(x => new AboutUsPosition(x.Id, x.DisplayOrder, x.RowVersion)).ToListAsync(ct);
        }
        var sections = sql ? db.AboutUsSections.FromSqlRaw("SELECT * FROM [AboutUsSections] WITH (TABLOCKX, HOLDLOCK)") : db.AboutUsSections;
        return await sections.AsNoTracking().OrderBy(x => x.DisplayOrder)
            .Select(x => new AboutUsPosition(x.Id, x.DisplayOrder, x.RowVersion)).ToListAsync(ct);
    }

    public async Task<bool> ApplyOrderAsync(AboutUsTarget collection, Guid[] orderedIds, CancellationToken ct)
    {
        RequireTransaction();
        var service = collection == AboutUsTarget.Services;
        if (db.Database.IsSqlServer())
        {
            // OPENJSON gives a zero-based array index. One parameter and one UPDATE handle every collection size.
            var ids = JsonSerializer.Serialize(orderedIds);
            var now = clock.UtcNow;
            if (service)
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE item SET [DisplayOrder] = CONVERT(int, desired.[key]) + 1, [ModifiedOnUtc] = {now}
                    FROM [AboutUsServices] item JOIN OPENJSON({ids}) desired ON item.[Id] = CONVERT(uniqueidentifier, desired.[value])
                    WHERE item.[DisplayOrder] <> CONVERT(int, desired.[key]) + 1
                    """, ct);
            else
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE item SET [DisplayOrder] = CONVERT(int, desired.[key]) + 1, [ModifiedOnUtc] = {now}
                    FROM [AboutUsSections] item JOIN OPENJSON({ids}) desired ON item.[Id] = CONVERT(uniqueidentifier, desired.[value])
                    WHERE item.[DisplayOrder] <> CONVERT(int, desired.[key]) + 1
                    """, ct);
        }
        else if (service) await StageSqliteAsync(db.AboutUsServices, orderedIds, ct);
        else await StageSqliteAsync(db.AboutUsSections, orderedIds, ct);

        var final = await LockAsync(collection, ct);
        return final.Count == orderedIds.Length && final.Select((x, i) => x.Id == orderedIds[i] && x.DisplayOrder == i + 1).All(x => x);
    }

    private async Task StageSqliteAsync<T>(DbSet<T> set, Guid[] ids, CancellationToken ct) where T : class, IAboutUsItem
    {
        var now = clock.UtcNow;
        for (var index = 0; index < ids.Length; index++)
        {
            var position = index + 1;
            var id = ids[index];
            var version = Guid.NewGuid().ToByteArray()[..8];
            await set.Where(x => x.Id == id && x.DisplayOrder != position).ExecuteUpdateAsync(update =>
                update.SetProperty(x => x.DisplayOrder, -position)
                    .SetProperty(x => EF.Property<DateTime?>(x, "ModifiedOnUtc"), now)
                    .SetProperty(x => x.RowVersion, version), ct);
        }
        await set.Where(x => x.DisplayOrder < 0).ExecuteUpdateAsync(update =>
            update.SetProperty(x => x.DisplayOrder, x => -x.DisplayOrder), ct);
    }

    public void QueueCleanup(IAboutUsItem owner, string storageKey)
    {
        RequireTransaction();
        db.FileCleanupJobs.Add(new FileCleanupJob(storageKey, owner.GetType().Name, owner.Id,
            Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N"), clock.UtcNow));
    }

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("About Us writes require the command transaction.");
    }
}
