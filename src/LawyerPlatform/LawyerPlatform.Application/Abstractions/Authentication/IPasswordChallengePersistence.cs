using LawyerPlatform.Domain.Accounts;

namespace LawyerPlatform.Application.Abstractions.Authentication;

public interface IPasswordChallengePersistence
{
    Task<UserAccount?> LockAccountAsync(Guid id, CancellationToken cancellationToken);

    Task InvalidateOutstandingAsync(Guid accountId, Guid? exceptId, DateTime nowUtc, CancellationToken cancellationToken);
}
