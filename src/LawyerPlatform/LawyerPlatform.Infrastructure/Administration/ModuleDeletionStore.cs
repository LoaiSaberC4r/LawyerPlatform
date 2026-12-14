using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Notifications.Email;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.ContactInquiries;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Domain.ReferenceData;
using LawyerPlatform.Infrastructure.Email;
using LawyerPlatform.Infrastructure.Media;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static LawyerPlatform.Domain.Administration.HardDeleteErrors;

namespace LawyerPlatform.Infrastructure.Administration;

internal sealed class ModuleDeletionStore(LawyerPlatformDbContext db, IDateTimeProvider clock) : IModuleDeletionStore
{
    private static IQueryable<T> IncludingDeleted<T>(IQueryable<T> query) where T : class =>
        query.IgnoreQueryFilters([LawyerPlatformDatabaseObjectNames.SoftDeleteQueryFilter]).AsNoTracking();

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Permanent deletion requires the command transaction.");
    }

    public async Task<bool> AuthorizeForUpdateAsync(UserAuthenticationState actor, ModuleTarget target, CancellationToken ct)
    {
        RequireTransaction();
        var accounts = db.Database.IsSqlServer()
            ? db.UserAccounts.FromSqlRaw("SELECT * FROM [UserAccounts] WITH (HOLDLOCK)") : db.UserAccounts;
        if (!await accounts.AsNoTracking().AnyAsync(a => a.Id == actor.UserAccountId && a.Role == actor.Role &&
                a.Status == AccountStatus.Active && !a.IsFirstLogin && a.CredentialVersion == actor.CredentialVersion, ct))
            return false;
        if (actor.Role == AccountRole.SuperAdmin) return true;
        if (actor.Role != AccountRole.Admin || target is not DelegatedTarget delegated) return false;

        // Do not reuse the reader's pre-transaction request cache. Hold every link in the grant chain.
        var current = await EffectivePermissionReader.ReadCoreAsync(db, actor.UserAccountId, true, ct);
        return delegated.RequiredPermissions.Count > 0 && delegated.RequiredPermissions.All(current.Contains);
    }

    public Task<Result<ModuleDeletionState>> InspectAsync(ModuleTarget target, bool forUpdate, CancellationToken ct)
    {
        if (forUpdate) RequireTransaction();
        var locked = forUpdate && db.Database.IsSqlServer();
        return target switch
        {
            ReferenceTarget reference => InspectReferenceAsync(reference, locked, ct),
            InquiryTarget inquiry => InspectInquiryAsync(inquiry.Id, locked, ct),
            LawyerDocumentTarget document => InspectDocumentAsync(document, locked, ct),
            DraftTarget draft => InspectDraftAsync(draft, locked, ct),
            _ => throw new InvalidOperationException()
        };
    }

    // Hold the actual principal row through commit. The FK checks of concurrent writers must wait
    // even when the database uses read-committed snapshot isolation.
    private async Task<Result<ModuleDeletionState>> InspectReferenceAsync(ReferenceTarget target, bool locked, CancellationToken ct)
    {
        var id = target.Id;
        ModuleDeletionState state;
        switch (target.Kind)
        {
            case ReferenceKind.Governorate:
                var governorates = locked ? db.Governorates.FromSqlRaw(
                    "SELECT * FROM [Governorates] WITH (XLOCK, HOLDLOCK)") : db.Governorates;
                var governorate = await governorates.AsNoTracking().SingleOrDefaultAsync(g => g.Id == id, ct);
                if (governorate is null) return Result<ModuleDeletionState>.Fail(GovernorateErrors.NotFound);
                state = new(governorate.RowVersion, new { governorate.IsActive });
                if (governorate.IsActive) state.Blockers.Add(GovernorateHardDeleteRequiresInactive);
                if (await db.Cities.AnyAsync(c => c.GovernorateId == id, ct)) state.Blockers.Add(GovernorateHasCities);
                if (await db.LawyerOffices.AnyAsync(o => o.GovernorateId == id, ct)) state.Blockers.Add(GovernorateHasLawyerOffices);
                break;

            case ReferenceKind.City:
                var cities = locked ? db.Cities.FromSqlRaw("SELECT * FROM [Cities] WITH (XLOCK, HOLDLOCK)") : db.Cities;
                var city = await cities.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
                if (city is null) return Result<ModuleDeletionState>.Fail(CityErrors.NotFound);
                state = new(city.RowVersion, new { city.IsActive, city.GovernorateId });
                if (city.IsActive) state.Blockers.Add(CityHardDeleteRequiresInactive);
                if (await db.Areas.AnyAsync(a => a.CityId == id, ct)) state.Blockers.Add(CityHasAreas);
                if (await db.LawyerOffices.AnyAsync(o => o.CityId == id, ct)) state.Blockers.Add(CityHasLawyerOffices);
                break;

            case ReferenceKind.Area:
                var areas = locked ? db.Areas.FromSqlRaw("SELECT * FROM [Areas] WITH (XLOCK, HOLDLOCK)") : db.Areas;
                var area = await areas.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
                if (area is null) return Result<ModuleDeletionState>.Fail(AreaErrors.NotFound);
                state = new(area.RowVersion, new { area.IsActive, area.CityId });
                if (area.IsActive) state.Blockers.Add(AreaHardDeleteRequiresInactive);
                if (await db.LawyerOffices.AnyAsync(o => o.AreaId == id, ct)) state.Blockers.Add(AreaHasLawyerOffices);
                break;

            case ReferenceKind.LegalSpecialization:
                var specializations = locked ? db.LegalSpecializations.FromSqlRaw(
                    "SELECT * FROM [LegalSpecializations] WITH (XLOCK, HOLDLOCK)") : db.LegalSpecializations;
                var specialization = await specializations.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct);
                if (specialization is null) return Result<ModuleDeletionState>.Fail(LegalSpecializationErrors.NotFound);
                state = new(specialization.RowVersion, new { specialization.IsActive });
                if (specialization.IsActive) state.Blockers.Add(LegalSpecializationHardDeleteRequiresInactive);
                // Query assignments directly, without joining through the filtered lawyer profile.
                if (await db.LawyerSpecializations.AnyAsync(s => s.LegalSpecializationId == id, ct))
                    state.Blockers.Add(LegalSpecializationHasAssociatedLawyers);
                if (await db.ConsultationRequests.AnyAsync(r => r.LegalSpecializationId == id, ct))
                    state.Blockers.Add(LegalSpecializationHasConsultationRequests);
                break;
            default:
                return Result<ModuleDeletionState>.Fail(AdministrationErrors.InvalidSelection);
        }

        return Result<ModuleDeletionState>.Ok(state);
    }

    private async Task<Result<ModuleDeletionState>> InspectInquiryAsync(Guid id, bool locked, CancellationToken ct)
    {
        var inquiries = locked ? db.ContactInquiries.FromSqlRaw(
            "SELECT * FROM [ContactInquiries] WITH (XLOCK, HOLDLOCK)") : db.ContactInquiries;
        var version = await inquiries.AsNoTracking().Where(i => i.Id == id).Select(i => i.RowVersion).SingleOrDefaultAsync(ct);
        return version is null ? Result<ModuleDeletionState>.Fail(ContactInquiryErrors.NotFound)
            : Result<ModuleDeletionState>.Ok(new(version, new { Existed = true }));
    }

    private async Task<Result<ModuleDeletionState>> InspectDocumentAsync(LawyerDocumentTarget target, bool locked, CancellationToken ct)
    {
        var profiles = locked ? db.LawyerProfiles.FromSqlRaw(
            "SELECT * FROM [LawyerProfiles] WITH (HOLDLOCK)") : db.LawyerProfiles;
        if (!await profiles.AnyAsync(p => p.Id == target.LawyerId, ct))
            return Result<ModuleDeletionState>.Fail(LawyerErrors.NotFound);

        var source = locked ? db.LawyerDocuments.FromSqlRaw(
            "SELECT * FROM [LawyerDocuments] WITH (XLOCK, HOLDLOCK)") : db.LawyerDocuments;
        var document = await IncludingDeleted(source)
            .Where(d => d.Id == target.DocumentId && d.LawyerProfileId == target.LawyerId)
            .Select(d => new { d.RowVersion, d.IsDeleted, d.VerificationStatus, d.ReviewedOnUtc, d.ReviewedByUserId })
            .SingleOrDefaultAsync(ct);
        if (document is null) return Result<ModuleDeletionState>.Fail(LawyerErrors.DocumentNotFound);
        var state = new ModuleDeletionState(document.RowVersion, new
        {
            target.LawyerId, document.IsDeleted, VerificationStatus = document.VerificationStatus.ToString()
        });
        if (!document.IsDeleted) state.Blockers.Add(LawyerDocumentHardDeleteRequiresSoftDelete);
        if (document.VerificationStatus != LawyerDocumentVerificationStatus.PendingReview ||
            document.ReviewedOnUtc.HasValue || document.ReviewedByUserId.HasValue)
            state.Blockers.Add(LawyerDocumentProtectedVerificationStatus);
        if (await db.LawyerDocumentVerificationHistories.AnyAsync(h => h.LawyerDocumentId == target.DocumentId, ct))
            state.Blockers.Add(LawyerDocumentHasVerificationHistory);

        // Profile approval history contains no document FK. Preserve any direct document decision evidence.
        var audit = locked ? db.AdministrativeAuditLogs.FromSqlRaw(
            "SELECT * FROM [AdministrativeAuditLogs] WITH (HOLDLOCK)") : db.AdministrativeAuditLogs;
        var entityId = target.DocumentId.ToString();
        if (await audit.AnyAsync(a => a.EntityType == nameof(LawyerDocument) && a.EntityId == entityId, ct))
            state.Blockers.Add(LawyerDocumentHasDependencies);
        return Result<ModuleDeletionState>.Ok(state);
    }

    private async Task<Result<ModuleDeletionState>> InspectDraftAsync(DraftTarget target, bool locked, CancellationToken ct)
    {
        if (target.Type is not { } type) return Result<ModuleDeletionState>.Fail(LegalDocumentErrors.InvalidType);
        var roots = locked ? db.LegalDocuments.FromSqlRaw(
            "SELECT * FROM [LegalDocuments] WITH (XLOCK, HOLDLOCK)") : db.LegalDocuments;
        var root = await roots.AsNoTracking().SingleOrDefaultAsync(d => d.DocumentType == type, ct);
        if (root is null) return Result<ModuleDeletionState>.Fail(LegalDocumentErrors.NotFound);
        var versions = locked ? db.LegalDocumentVersions.FromSqlRaw(
            "SELECT * FROM [LegalDocumentVersions] WITH (XLOCK, HOLDLOCK)") : db.LegalDocumentVersions;
        var version = await IncludingDeleted(versions)
            .Where(v => v.Id == target.VersionId && v.LegalDocumentId == root.Id)
            .Select(v => new { v.RowVersion, v.IsDeleted, v.VersionNumber, v.PublishedOnUtc, v.PublishedByUserId,
                v.EffectiveFromUtc, v.EffectiveToUtc }).SingleOrDefaultAsync(ct);
        if (version is null) return Result<ModuleDeletionState>.Fail(LegalDocumentErrors.VersionNotFound);

        var state = new ModuleDeletionState(version.RowVersion, new
        {
            DocumentType = type.ToString(), version.VersionNumber, version.IsDeleted
        });
        if (!version.IsDeleted) state.Blockers.Add(LegalDocumentVersionHardDeleteRequiresSoftDelete);
        if (version.PublishedOnUtc.HasValue || version.PublishedByUserId.HasValue ||
            version.EffectiveFromUtc.HasValue || version.EffectiveToUtc.HasValue || root.CurrentPublishedVersionId == target.VersionId)
            state.Blockers.Add(LegalDocumentVersionPreviouslyPublished);
        if (await db.LegalAgreementAcceptances.AnyAsync(a => a.LegalDocumentVersionId == target.VersionId, ct))
            state.Blockers.Add(LegalDocumentVersionHasAcceptances);
        if (await IncludingDeleted(db.LegalDocumentVersions).AnyAsync(v =>
                v.LegalDocumentId == root.Id && v.SourceVersionId == target.VersionId, ct))
            state.Blockers.Add(LegalDocumentVersionHasDependencies);
        return Result<ModuleDeletionState>.Ok(state);
    }

    public async Task<Result<int>> RemoveAsync(ModuleTarget target, byte[] version, string correlationId, CancellationToken ct)
    {
        RequireTransaction();
        if (target is LawyerDocumentTarget document)
        {
            var candidates = IncludingDeleted(db.LawyerDocuments).Where(d => d.Id == document.DocumentId &&
                d.LawyerProfileId == document.LawyerId && d.IsDeleted && d.RowVersion == version &&
                d.VerificationStatus == LawyerDocumentVerificationStatus.PendingReview);
            var key = await candidates.Select(d => d.StorageKey).SingleOrDefaultAsync(ct);
            if (key is null || await candidates.ExecuteDeleteAsync(ct) != 1) return Result<int>.Fail(ConcurrencyConflict);
            db.FileCleanupJobs.Add(new FileCleanupJob(key, nameof(LawyerDocument), document.DocumentId,
                correlationId, clock.UtcNow, document.LawyerId));
            return Result<int>.Ok(0);
        }

        var deleted = target switch
        {
            ReferenceTarget { Kind: ReferenceKind.Governorate } g => await db.Governorates
                .Where(r => r.Id == g.Id && !r.IsActive && r.RowVersion == version).ExecuteDeleteAsync(ct),
            ReferenceTarget { Kind: ReferenceKind.City } c => await db.Cities
                .Where(r => r.Id == c.Id && !r.IsActive && r.RowVersion == version).ExecuteDeleteAsync(ct),
            ReferenceTarget { Kind: ReferenceKind.Area } a => await db.Areas
                .Where(r => r.Id == a.Id && !r.IsActive && r.RowVersion == version).ExecuteDeleteAsync(ct),
            ReferenceTarget { Kind: ReferenceKind.LegalSpecialization } s => await db.LegalSpecializations
                .Where(r => r.Id == s.Id && !r.IsActive && r.RowVersion == version).ExecuteDeleteAsync(ct),
            DraftTarget draft => await IncludingDeleted(db.LegalDocumentVersions).Where(v =>
                v.Id == draft.VersionId && v.RowVersion == version && v.IsDeleted && v.PublishedOnUtc == null &&
                db.LegalDocuments.Any(d => d.Id == v.LegalDocumentId && d.DocumentType == draft.Type &&
                    d.CurrentPublishedVersionId != v.Id)).ExecuteDeleteAsync(ct),
            InquiryTarget i => await db.ContactInquiries.Where(r => r.Id == i.Id && r.RowVersion == version).ExecuteDeleteAsync(ct),
            _ => throw new InvalidOperationException()
        };
        if (deleted != 1) return Result<int>.Fail(ConcurrencyConflict);
        if (target is not InquiryTarget inquiry) return Result<int>.Ok(0);

        var cancelled = await EmailNotificationOutbox.CancelAsync(db, inquiry.Id,
            [EmailNotificationType.ContactInquirySupportNotification, EmailNotificationType.ContactInquiryConfirmation],
            clock.UtcNow, ct);
        return Result<int>.Ok(cancelled);
    }

    public async Task<Result<PagedResult<DeletedLawyerDocument>>> DeletedDocumentsAsync(
        ListDeletedLawyerDocumentsQuery query, CancellationToken ct)
    {
        if (!await db.LawyerProfiles.AnyAsync(p => p.Id == query.LawyerId, ct))
            return Result<PagedResult<DeletedLawyerDocument>>.Fail(LawyerErrors.NotFound);
        var rows = IncludingDeleted(db.LawyerDocuments).Where(d => d.LawyerProfileId == query.LawyerId && d.IsDeleted);
        var count = await rows.LongCountAsync(ct);
        var items = await rows.OrderByDescending(d => d.DeletedOnUtc).ThenByDescending(d => d.Id)
            .Skip((query.PageNumber - 1) * query.PageSize).Take(query.PageSize)
            .Select(d => new DeletedLawyerDocument(d.Id, d.LawyerProfileId, d.DocumentType, d.VerificationStatus.ToString(),
                d.ContentType, d.FileSize, DateTime.SpecifyKind(d.CreatedOnUtc, DateTimeKind.Utc),
                d.DeletedOnUtc.HasValue ? DateTime.SpecifyKind(d.DeletedOnUtc.Value, DateTimeKind.Utc) : null,
                Convert.ToBase64String(d.RowVersion))).ToArrayAsync(ct);
        return Result<PagedResult<DeletedLawyerDocument>>.Ok(new(query.PageNumber, query.PageSize, count, items));
    }

    public async Task<Result<PagedResult<DeletedDraft>>> DeletedDraftsAsync(LegalDocumentType type, int page, int size, CancellationToken ct)
    {
        var rows = IncludingDeleted(db.LegalDocumentVersions).Where(v => v.IsDeleted && v.PublishedOnUtc == null &&
            db.LegalDocuments.Any(d => d.DocumentType == type && d.Id == v.LegalDocumentId && d.CurrentPublishedVersionId != v.Id));
        var count = await rows.LongCountAsync(ct);
        var items = await rows.OrderByDescending(v => v.VersionNumber).Skip((page - 1) * size).Take(size)
            .Select(v => new DeletedDraft(v.Id, type.ToString(), v.VersionNumber, v.CreatedOnUtc, v.DeletedOnUtc,
                Convert.ToBase64String(v.RowVersion))).ToArrayAsync(ct);
        return Result<PagedResult<DeletedDraft>>.Ok(new(page, size, count, items));
    }
}
