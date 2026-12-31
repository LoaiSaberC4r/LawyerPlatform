using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.AccountLifecycle;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Notifications.Email;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Clients;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Infrastructure.Email;
using LawyerPlatform.Infrastructure.Media;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static LawyerPlatform.Domain.Administration.HardDeleteErrors;

namespace LawyerPlatform.Infrastructure.Administration;

internal sealed class HardDeleteStore(LawyerPlatformDbContext db, IDateTimeProvider clock, IAccountLifecycleStore lifecycle) : IHardDeleteStore
{
    private static readonly string[] AccountMaintenance =
    [
        "Administrator.Created", "Administrator.Updated", "Administrator.LoginSucceeded",
        "Administrator.PasswordReset", "Administrator.PasswordChanged", "Administrator.PasswordRecovered",
        "Administrator.RolesChanged", "Administrator.SessionsRevoked", "Administrator.Activated",
        "Administrator.Deactivated", "Administrator.Suspended", "Administrator.Reactivated"
    ];

    // Lock the actual principal keys. A concurrent FK check must wait until commit, even under RCSI.
    // For evidence without a live FK, hold the indexed predicate range as well.
    public async Task<Result<HardDeleteState>> ReadAsync(HardDeleteTarget target, Guid id,
        UserAuthenticationState actor, bool forUpdate, CancellationToken cancellationToken)
    {
        if (forUpdate) RequireTransaction();
        var locked = forUpdate && db.Database.IsSqlServer();
        var actors = locked ? db.UserAccounts.FromSqlRaw("SELECT * FROM [UserAccounts] WITH (HOLDLOCK)") : db.UserAccounts;
        if (!await actors.AsNoTracking().AnyAsync(a => a.Id == actor.UserAccountId &&
                a.Status == AccountStatus.Active && a.Role == AccountRole.SuperAdmin && !a.IsFirstLogin &&
                a.CredentialVersion == actor.CredentialVersion, cancellationToken))
            return Result<HardDeleteState>.Fail(AdministrationErrors.AccessDenied);

        Guid accountId;
        byte[] version;
        switch (target)
        {
            case HardDeleteTarget.AdministrativeRole:
                var roles = locked ? db.AdministrativeRoles.FromSqlRaw(
                    "SELECT * FROM [AdministrativeRoles] WITH (XLOCK, HOLDLOCK)") : db.AdministrativeRoles;
                var role = await Track(roles, forUpdate).SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
                if (role is null) return Result<HardDeleteState>.Fail(AdministrationErrors.RoleNotFound);
                var roleState = new HardDeleteState(target, id, role.RowVersion, RoleActive: role.IsActive);
                if (role.IsActive) roleState.Blockers.Add(AdministrativeRoleHardDeleteRequiresInactive);
                if (await db.AdministratorRoles.AsNoTracking().AnyAsync(r => r.AdministrativeRoleId == id, cancellationToken))
                    roleState.Blockers.Add(AdministrativeRoleHasAssignedAdministrators);
                return Result<HardDeleteState>.Ok(roleState);

            case HardDeleteTarget.Client:
            case HardDeleteTarget.Lawyer:
                var kind = target == HardDeleteTarget.Client ? AccountRole.Client : AccountRole.Lawyer;
                var current = await lifecycle.ReadAsync(kind, id, forUpdate, cancellationToken);
                if (current is null)
                    return Result<HardDeleteState>.Fail(kind == AccountRole.Client ? ClientErrors.NotFound : LawyerErrors.NotFound);
                return Result<HardDeleteState>.Ok(await InspectAccountAsync(current, kind, cancellationToken));

            case HardDeleteTarget.Administrator:
                var admins = locked ? db.AdministratorProfiles.FromSqlRaw(
                    "SELECT * FROM [AdministratorProfiles] WITH (XLOCK, HOLDLOCK)") : db.AdministratorProfiles;
                var admin = await Track(admins, forUpdate).SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
                if (admin is null) return Result<HardDeleteState>.Fail(AdministrationErrors.AdministratorNotFound);
                accountId = admin.UserAccountId;
                version = admin.RowVersion;
                break;

            default:
                return Result<HardDeleteState>.Fail(AdministrationErrors.InvalidSelection);
        }

        var accounts = locked ? db.UserAccounts.FromSqlRaw(
            "SELECT * FROM [UserAccounts] WITH (XLOCK, HOLDLOCK)") : db.UserAccounts;
        var account = await Track(accounts, forUpdate).SingleAsync(a => a.Id == accountId, cancellationToken);
        var state = new HardDeleteState(target, id, version, AccountSnapshot.From(account));
        state.CheckAdministrator(actor.UserAccountId);
        if (await HasBusinessHistoryAsync(accountId, locked, cancellationToken))
            state.Blockers.Add(AdministratorHasProtectedBusinessHistory);
        if (await All(db.ClientProfiles).AnyAsync(p => p.UserAccountId == accountId, cancellationToken) ||
            await All(db.LawyerProfiles).AnyAsync(p => p.UserAccountId == accountId, cancellationToken))
            state.Blockers.Add(AdministratorHasDependencies);
        return Result<HardDeleteState>.Ok(state);
    }

    public async Task<HardDeleteState> InspectAccountAsync(LifecycleAccount current, AccountRole role, CancellationToken ct)
    {
        var (account, profile, _) = current;
        var client = role == AccountRole.Client;
        var target = client ? HardDeleteTarget.Client : HardDeleteTarget.Lawyer;
        var state = new HardDeleteState(target, profile.Id, profile.RowVersion, account, profile);
        var history = await lifecycle.HasConsultationsAsync(role, profile.Id, false, ct);
        state.Blockers.AddRange(AccountLifecyclePolicy.DeletionBlockers(role, current.EffectiveStatus, history));

        // Refuse malformed cross-role ownership without inspecting unrelated historical actions.
        if (account.Role != role || await db.AdministratorProfiles.AnyAsync(p => p.UserAccountId == account.Id, ct) ||
            (client ? await All(db.LawyerProfiles).AnyAsync(p => p.UserAccountId == account.Id, ct)
                    : await All(db.ClientProfiles).AnyAsync(p => p.UserAccountId == account.Id, ct)))
            state.Blockers.Add(client ? ClientHasDependencies : LawyerHasDependencies);
        return state;
    }

    private async Task<bool> HasBusinessHistoryAsync(Guid userId, bool locked, CancellationToken ct)
    {
        // Database-default case folding must not turn unknown actions into maintenance actions.
        var audit = Audit(locked).Where(log => log.ActorUserId == userId);
        if (db.Database.IsSqlServer()
            ? await audit.AnyAsync(log => !AccountMaintenance.Contains(EF.Functions.Collate(log.Action, "Latin1_General_100_BIN2")) ||
                EF.Functions.Like(log.Action, "% "), ct)
            : await audit.AnyAsync(log => !AccountMaintenance.Contains(log.Action), ct))
            return true;

        var changes = locked ? db.LawyerApprovalStatusHistory.FromSqlRaw(
            "SELECT * FROM [LawyerApprovalStatusHistory] WITH (HOLDLOCK)") : db.LawyerApprovalStatusHistory;
        var profiles = locked ? db.LawyerProfiles.FromSqlRaw(
            "SELECT * FROM [LawyerProfiles] WITH (HOLDLOCK)") : db.LawyerProfiles;
        var versions = locked ? db.LegalDocumentVersions.FromSqlRaw(
            "SELECT * FROM [LegalDocumentVersions] WITH (HOLDLOCK)") : db.LegalDocumentVersions;
        return await changes.AsNoTracking().AnyAsync(h => h.ChangedByUserId == userId, ct) ||
            await All(profiles).AnyAsync(p => p.ApprovedByUserId == userId, ct) ||
            await All(db.LawyerDocuments).AnyAsync(d => d.ReviewedByUserId == userId, ct) ||
            await db.LawyerDocumentVerificationHistories.AnyAsync(h => h.ReviewedByUserId == userId, ct) ||
            await db.ConsultationRequestStatusHistory.AnyAsync(h => h.ChangedByUserId == userId, ct) ||
            await All(versions).AnyAsync(v => v.PublishedByUserId == userId || v.EndedByUserId == userId, ct);
    }

    private IQueryable<AdministrativeAuditLog> Audit(bool locked) =>
        (locked ? db.AdministrativeAuditLogs.FromSqlRaw(
            "SELECT * FROM [AdministrativeAuditLogs] WITH (HOLDLOCK)") : db.AdministrativeAuditLogs).AsNoTracking();

    private static IQueryable<T> All<T>(IQueryable<T> query) where T : class =>
        query.IgnoreQueryFilters([LawyerPlatformDatabaseObjectNames.SoftDeleteQueryFilter]).AsNoTracking();

    private static IQueryable<T> Track<T>(IQueryable<T> query, bool forUpdate) where T : class =>
        forUpdate ? All(query).AsTracking() : All(query);

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Permanent deletion requires the command transaction.");
    }

    // Explicit, scoped set deletes also cover non-aggregate and live ISoftDeleteEntity rows.
    // No ChangeTracker delete is issued, so the soft-delete interceptor stays enabled.
    public async Task<Result<Dictionary<string, int>>> DeleteAsync(HardDeleteState state, string correlationId,
        CancellationToken cancellationToken)
    {
        RequireTransaction();
        if (state.Blockers.Count != 0)
            return Result<Dictionary<string, int>>.Fail(state.Blockers);

        var counts = new Dictionary<string, int>();
        var id = state.Id;
        var version = state.RowVersion;
        int deleted;
        switch (state.Target)
        {
            case HardDeleteTarget.AdministrativeRole:
                counts["deletedPermissionLinksCount"] = await db.AdministrativeRolePermissions
                    .Where(p => p.AdministrativeRoleId == id).ExecuteDeleteAsync(cancellationToken);
                deleted = await db.AdministrativeRoles.Where(r => r.Id == id && r.RowVersion == version && !r.IsActive)
                    .ExecuteDeleteAsync(cancellationToken);
                break;
            case HardDeleteTarget.Administrator:
                counts["deletedAssignmentsCount"] = await db.AdministratorRoles
                    .Where(r => r.AdministratorProfileId == id).ExecuteDeleteAsync(cancellationToken);
                deleted = await db.AdministratorProfiles.Where(p => p.Id == id && p.RowVersion == version)
                    .ExecuteDeleteAsync(cancellationToken);
                break;
            case HardDeleteTarget.Client:
                deleted = await All(db.ClientProfiles).Where(p => p.Id == id && p.RowVersion == version)
                    .ExecuteDeleteAsync(cancellationToken);
                break;
            case HardDeleteTarget.Lawyer:
                await DeleteLawyerDataAsync(state.Profile!, counts, correlationId, cancellationToken);
                deleted = await All(db.LawyerProfiles).Where(p => p.Id == id && p.RowVersion == version)
                    .ExecuteDeleteAsync(cancellationToken);
                break;
            default:
                throw new InvalidOperationException();
        }

        if (deleted == 1 && state.Account is { } account)
        {
            counts["deletedChallengesCount"] = await db.PasswordResetChallenges.Where(c => c.UserAccountId == account.Id)
                .ExecuteDeleteAsync(cancellationToken);
            counts["retainedLegalAcceptancesCount"] = await db.LegalAgreementAcceptances.AsNoTracking()
                .CountAsync(a => a.UserAccountId == account.Id, cancellationToken);
            counts["cancelledNotificationsCount"] = await CancelNotificationsAsync(id, state.Target, cancellationToken);
            deleted = await db.UserAccounts.Where(a => a.Id == account.Id && a.RowVersion == account.RowVersion &&
                a.Role == account.Role && a.Role != AccountRole.SuperAdmin &&
                (a.Status == AccountStatus.Inactive || a.Role == AccountRole.Admin && a.Status == AccountStatus.Suspended))
                .ExecuteDeleteAsync(cancellationToken);
        }

        return deleted == 1 ? Result<Dictionary<string, int>>.Ok(counts)
            : Result<Dictionary<string, int>>.Fail(ConcurrencyConflict);
    }

    private async Task DeleteLawyerDataAsync(LifecycleProfile lawyer, Dictionary<string, int> counts,
        string correlationId, CancellationToken ct)
    {
        var id = lawyer.Id;
        counts["deletedStatisticsCount"] = await db.LawyerStatistics
            .Where(s => s.LawyerProfileId == id).ExecuteDeleteAsync(ct);
        var documents = All(db.Database.IsSqlServer() ? db.LawyerDocuments.FromSqlRaw(
            "SELECT * FROM [LawyerDocuments] WITH (XLOCK, HOLDLOCK)") : db.LawyerDocuments)
            .Where(d => d.LawyerProfileId == id);
        var keys = await documents.Select(d => d.StorageKey).ToListAsync(ct);
        if (lawyer.ProfileImageKey is { } image) keys.Add(image);
        foreach (var key in keys.Select(k => k.Replace('\\', '/')).Distinct(StringComparer.OrdinalIgnoreCase))
            db.FileCleanupJobs.Add(new FileCleanupJob(key, nameof(LawyerProfile), id, correlationId, clock.UtcNow));

        // Remove owned details (including private reasons) with their parent only. The separate
        // immutable decision audits, original reviewer IDs and legal subjects remain intact.
        counts["deletedVerificationHistoryCount"] = await db.LawyerDocumentVerificationHistories
            .Where(h => documents.Any(d => d.Id == h.LawyerDocumentId)).ExecuteDeleteAsync(ct);
        counts["deletedApprovalHistoryCount"] = await db.LawyerApprovalStatusHistory
            .Where(h => h.LawyerProfileId == id).ExecuteDeleteAsync(ct);
        counts["deletedDocumentsCount"] = await All(db.LawyerDocuments).Where(d => d.LawyerProfileId == id)
            .ExecuteDeleteAsync(ct);
        counts["deletedOfficesCount"] = await All(db.LawyerOffices).Where(o => o.LawyerProfileId == id).ExecuteDeleteAsync(ct);
        counts["deletedSpecializationAssignmentsCount"] = await db.LawyerSpecializations.Where(s => s.LawyerProfileId == id).ExecuteDeleteAsync(ct);
        var settings = db.LawyerConsultationSettings.Where(s => s.LawyerProfileId == id);
        counts["deletedAvailabilitiesCount"] = await db.LawyerAvailabilities
            .Where(a => settings.Any(s => s.Id == a.LawyerConsultationSettingsId)).ExecuteDeleteAsync(ct);
        counts["deletedSettingsCount"] = await settings.ExecuteDeleteAsync(ct);
    }

    private Task<int> CancelNotificationsAsync(Guid id, HardDeleteTarget target, CancellationToken ct)
    {
        if (target == HardDeleteTarget.Administrator) return Task.FromResult(0);
        EmailNotificationType[] types = target == HardDeleteTarget.Client
            ? [EmailNotificationType.ClientRegistrationWelcome, EmailNotificationType.ClientSuspended,
                EmailNotificationType.ClientReactivated]
            : [EmailNotificationType.LawyerRegistrationWelcome, EmailNotificationType.LawyerSubmittedForApproval,
                EmailNotificationType.LawyerApproved, EmailNotificationType.LawyerRejected, EmailNotificationType.LawyerChangesRequested,
                EmailNotificationType.LawyerSuspended, EmailNotificationType.LawyerReactivated];
        return EmailNotificationOutbox.CancelAsync(db, id, types, clock.UtcNow, ct);
    }
}
