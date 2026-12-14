using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.Administration;

internal static class TransactionalPermissionCheck
{
    internal static async Task<bool> AuthorizeAsync(LawyerPlatformDbContext db, UserAuthenticationState actor,
        IReadOnlyList<string> permissions, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Permission recheck requires the command transaction.");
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
}
