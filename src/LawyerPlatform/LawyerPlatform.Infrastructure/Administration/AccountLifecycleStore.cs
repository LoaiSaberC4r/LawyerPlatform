using System.Globalization;
using BuildingBlock.Application.Abstraction.Security;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.AccountLifecycle;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.Administration;

internal sealed class AccountLifecycleStore(LawyerPlatformDbContext db, ICurrentUser user) : IAccountLifecycleStore
{
    public Task<Guid?> GetProfileIdAsync(AccountRole role, Guid userId, CancellationToken ct) =>
        role == AccountRole.Lawyer
            ? db.LawyerProfiles.Where(p => p.UserAccountId == userId).Select(p => (Guid?)p.Id).SingleOrDefaultAsync(ct)
            : db.ClientProfiles.Where(p => p.UserAccountId == userId).Select(p => (Guid?)p.Id).SingleOrDefaultAsync(ct);

    // Use the same profile primary keys as the consultation foreign keys. Lock the profile before
    // the account, including when the caller initially identified the profile by account ID.
    public async Task<LifecycleAccount?> ReadAsync(AccountRole role, Guid profileId, bool forUpdate, CancellationToken ct)
    {
        if (forUpdate) RequireTransaction();
        var locked = forUpdate && db.Database.IsSqlServer();
        LifecycleProfile? profile;
        if (role == AccountRole.Lawyer)
        {
            var lawyers = locked ? db.LawyerProfiles.FromSqlRaw(
                "SELECT * FROM [LawyerProfiles] WITH (XLOCK, HOLDLOCK)") : db.LawyerProfiles;
            profile = await lawyers.IgnoreQueryFilters().AsNoTracking().Where(p => p.Id == profileId)
                .Select(p => new LifecycleProfile(p.Id, p.UserAccountId, p.RowVersion, p.ApprovalStatus, forUpdate ? p.ProfileImageStorageKey : null))
                .SingleOrDefaultAsync(ct);
        }
        else
        {
            var clients = locked ? db.ClientProfiles.FromSqlRaw(
                "SELECT * FROM [ClientProfiles] WITH (XLOCK, HOLDLOCK)") : db.ClientProfiles;
            profile = await clients.IgnoreQueryFilters().AsNoTracking().Where(p => p.Id == profileId)
                .Select(p => new LifecycleProfile(p.Id, p.UserAccountId, p.RowVersion, null, null))
                .SingleOrDefaultAsync(ct);
        }
        if (profile is null) return null;

        if (!forUpdate)
        {
            var snapshot = await db.UserAccounts.AsNoTracking().Where(a => a.Id == profile.UserAccountId)
                .Select(a => new AccountSnapshot(a.Id, a.Role, a.Status, a.CredentialVersion, a.DeactivatedBy, a.RowVersion))
                .SingleOrDefaultAsync(ct);
            return snapshot is null ? null : new LifecycleAccount(snapshot, profile);
        }

        var accounts = locked ? db.UserAccounts.FromSqlRaw(
            "SELECT * FROM [UserAccounts] WITH (XLOCK, HOLDLOCK)") : db.UserAccounts;
        var account = await accounts.AsTracking().SingleOrDefaultAsync(a => a.Id == profile.UserAccountId, ct);
        return account is null ? null : new LifecycleAccount(AccountSnapshot.From(account), profile, account);
    }

    public Task<bool> HasConsultationsAsync(AccountRole role, Guid profileId, bool openOnly, CancellationToken ct)
    {
        var requests = db.ConsultationRequests.IgnoreQueryFilters().AsNoTracking();
        requests = role == AccountRole.Lawyer
            ? requests.Where(r => r.LawyerProfileId == profileId)
            : requests.Where(r => r.ClientProfileId == profileId);
        if (openOnly)
            requests = requests.Where(r => r.Status == ConsultationRequestStatus.New ||
                r.Status == ConsultationRequestStatus.UnderReview || r.Status == ConsultationRequestStatus.Approved);
        return requests.AnyAsync(ct);
    }

    // Shared locks allow concurrent submissions but exclude lifecycle changes through commit, even
    // under READ_COMMITTED_SNAPSHOT. Always acquire lawyer first, then the optional registered client.
    public async Task<bool> LockForConsultationAsync(Guid lawyerId, Guid? clientId, CancellationToken ct)
    {
        RequireTransaction();
        var sql = db.Database.IsSqlServer();
        var lawyers = sql ? db.LawyerProfiles.FromSqlRaw(
            "SELECT * FROM [LawyerProfiles] WITH (HOLDLOCK)") : db.LawyerProfiles;
        var accounts = sql ? db.UserAccounts.FromSqlRaw(
            "SELECT * FROM [UserAccounts] WITH (HOLDLOCK)") : db.UserAccounts;
        var lawyerAccountId = await lawyers.Where(p => p.Id == lawyerId).Select(p => (Guid?)p.UserAccountId).SingleOrDefaultAsync(ct);
        if (lawyerAccountId is null || !await accounts.AnyAsync(a => a.Id == lawyerAccountId &&
                a.Role == AccountRole.Lawyer && a.Status == AccountStatus.Active, ct))
            return false;
        if (clientId is null) return true;

        var clients = sql ? db.ClientProfiles.FromSqlRaw(
            "SELECT * FROM [ClientProfiles] WITH (HOLDLOCK)") : db.ClientProfiles;
        if (user.UserId is not { } owner || !int.TryParse(user.GetClaimValue(LawyerPlatformClaimTypes.CredentialVersion),
                NumberStyles.None, CultureInfo.InvariantCulture, out var version))
            return false;
        return await clients.AnyAsync(p => p.Id == clientId && p.UserAccountId == owner, ct) &&
            await accounts.AnyAsync(a => a.Id == owner && a.Role == AccountRole.Client &&
                a.Status == AccountStatus.Active && a.CredentialVersion == version, ct);
    }

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Account lifecycle locks require the command transaction.");
    }
}
