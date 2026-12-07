using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.Authentication;

internal sealed class PasswordChallengePersistence(LawyerPlatformDbContext dbContext) : IPasswordChallengePersistence
{
    public Task<UserAccount?> LockAccountAsync(Guid id, CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("An active transaction is required to lock a password challenge account.");
        }

        var accounts = dbContext.Database.IsSqlServer()
            ? dbContext.UserAccounts.FromSqlRaw("SELECT * FROM [UserAccounts] WITH (UPDLOCK, HOLDLOCK)")
            : dbContext.UserAccounts;
        return accounts.AsTracking().SingleOrDefaultAsync(account => account.Id == id, cancellationToken);
    }

    public async Task InvalidateOutstandingAsync(Guid accountId, Guid? exceptId, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var challenges = await dbContext.PasswordResetChallenges.AsTracking()
            .Where(challenge => challenge.UserAccountId == accountId && challenge.Id != exceptId &&
                challenge.InvalidatedOnUtc == null && challenge.ConsumedOnUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var challenge in challenges)
        {
            challenge.Invalidate(nowUtc);
        }
    }
}
