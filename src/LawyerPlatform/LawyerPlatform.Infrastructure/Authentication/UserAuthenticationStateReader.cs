using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.Authentication;

internal sealed class UserAuthenticationStateReader(LawyerPlatformDbContext dbContext)
    : IUserAuthenticationStateReader
{
    private readonly Dictionary<Guid, Task<UserAuthenticationState?>> _reads = [];

    internal void Clear() => _reads.Clear();

    public Task<UserAuthenticationState?> ReadAsync(Guid userAccountId, CancellationToken cancellationToken = default)
    {
        if (!_reads.TryGetValue(userAccountId, out var read))
        {
            read = ReadCoreAsync(userAccountId, cancellationToken);
            _reads.Add(userAccountId, read);
        }

        return read;
    }

    private Task<UserAuthenticationState?> ReadCoreAsync(Guid userAccountId, CancellationToken cancellationToken)
        => dbContext.UserAccounts
            .AsNoTracking()
            .Where(account => account.Id == userAccountId)
            .Select(account => new UserAuthenticationState(
                account.Id,
                account.Status,
                account.CredentialVersion,
                account.Role,
                account.IsFirstLogin))
            .SingleOrDefaultAsync(cancellationToken);
}
