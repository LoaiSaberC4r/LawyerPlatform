using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.LegalDocuments;

internal sealed class LegalAgreementAcceptanceStore(LawyerPlatformDbContext db) : ILegalAgreementAcceptanceStore
{
    public async Task<IReadOnlyList<CurrentAgreement>> ReadCurrentAsync(
        IReadOnlyList<LegalDocumentType> types, DateTime utcNow, CancellationToken cancellationToken) =>
        await CurrentPublications(utcNow).Where(item => types.Contains(item.Document.DocumentType))
            .Select(item => new CurrentAgreement(item.Document.DocumentType, item.Version.Id, item.Version.VersionNumber,
                item.Version.TitleAr, item.Version.TitleEn, item.Version.EffectiveFromUtc!.Value))
            .ToListAsync(cancellationToken);

    public Task<bool> ContainsHistoricalPublicationAsync(IReadOnlyList<LegalDocumentType> types, Guid[] submittedIds,
        DateTime utcNow, CancellationToken cancellationToken) =>
        (from version in db.LegalDocumentVersions.AsNoTracking()
         join document in db.LegalDocuments.AsNoTracking() on version.LegalDocumentId equals document.Id
         where submittedIds.Contains(version.Id) && types.Contains(document.DocumentType) &&
             version.PublishedOnUtc != null && version.PublishedByUserId != null &&
             version.EffectiveFromUtc == version.PublishedOnUtc && version.EffectiveToUtc <= utcNow &&
             version.EndReason != null && document.CurrentPublishedVersionId != version.Id
         select version.Id).AnyAsync(cancellationToken);

    public async Task<IReadOnlySet<Guid>> ReadAcceptedVersionsAsync(Guid accountId, Guid[] currentIds,
        CancellationToken cancellationToken) =>
        (await db.LegalAgreementAcceptances.AsNoTracking()
            .Where(item => item.UserAccountId == accountId && currentIds.Contains(item.LegalDocumentVersionId))
            .Select(item => item.LegalDocumentVersionId).ToListAsync(cancellationToken)).ToHashSet();

    public async Task<IReadOnlyList<AgreementStatusFact>> ReadStatusAsync(Guid accountId,
        IReadOnlyList<LegalDocumentType> types, DateTime utcNow, CancellationToken cancellationToken)
    {
        var accountEvidence = db.LegalAgreementAcceptances.AsNoTracking().Where(item => item.UserAccountId == accountId);
        var history = from item in accountEvidence
                      join version in db.LegalDocumentVersions.AsNoTracking() on item.LegalDocumentVersionId equals version.Id
                      select new { Item = item, Version = version };
        var query =
            from document in db.LegalDocuments.AsNoTracking()
            where types.Contains(document.DocumentType)
            join publication in CurrentPublications(utcNow) on document.Id equals publication.Document.Id into publications
            from current in publications.DefaultIfEmpty()
            let latestId = history.Where(item => item.Version.LegalDocumentId == document.Id)
                .OrderByDescending(item => item.Item.AcceptedOnUtc).ThenByDescending(item => item.Item.Id)
                .Select(item => (Guid?)item.Item.Id).FirstOrDefault()
            join row in history on latestId equals (Guid?)row.Item.Id into latestRows
            from latest in latestRows.DefaultIfEmpty()
            orderby document.DocumentType
            select new
            {
                document.DocumentType,
                CurrentId = (Guid?)current.Version.Id,
                CurrentNumber = (int?)current.Version.VersionNumber,
                current.Version.TitleAr,
                current.Version.TitleEn,
                current.Version.EffectiveFromUtc,
                Accepted = accountEvidence.Any(item => item.LegalDocumentVersionId == current.Version.Id),
                LatestId = (Guid?)latest.Version.Id,
                LatestNumber = (int?)latest.Version.VersionNumber,
                LatestLanguage = latest.Item.Language,
                LatestTime = (DateTime?)latest.Item.AcceptedOnUtc
            };
        var rows = await query.ToListAsync(cancellationToken);
        return rows.Select(row => new AgreementStatusFact(row.DocumentType,
            row.CurrentId is { } currentId ? new(row.DocumentType, currentId, row.CurrentNumber!.Value,
                row.TitleAr, row.TitleEn, row.EffectiveFromUtc!.Value) : null,
            row.CurrentId.HasValue && row.Accepted,
            row.LatestId is { } latestId ? new(latestId, row.LatestNumber!.Value, row.LatestLanguage, row.LatestTime!.Value) : null))
            .ToArray();
    }

    public async Task<PagedResult<LegalAgreementHistoryItem>> ReadHistoryAsync(Guid accountId, int pageNumber, int pageSize,
        CancellationToken cancellationToken)
    {
        var query = db.LegalAgreementAcceptances.AsNoTracking().Where(item => item.UserAccountId == accountId);
        var count = await query.LongCountAsync(cancellationToken);
        var rows = await ReadHistoryItemsAsync(query.OrderByDescending(item => item.AcceptedOnUtc)
            .ThenByDescending(item => item.Id).Skip(checked((pageNumber - 1) * pageSize)).Take(pageSize), cancellationToken);
        return new(pageNumber, pageSize, count, rows);
    }

    public Task<Guid?> FindProfileAccountAsync(Guid profileId, LegalAgreementActorType actor, CancellationToken cancellationToken) =>
        actor switch
        {
            LegalAgreementActorType.Client => db.ClientProfiles.AsNoTracking()
                .Where(item => item.Id == profileId && item.UserAccount.Role == AccountRole.Client)
                .Select(item => (Guid?)item.UserAccountId).SingleOrDefaultAsync(cancellationToken),
            LegalAgreementActorType.Lawyer => db.LawyerProfiles.AsNoTracking()
                .Where(item => item.Id == profileId && item.UserAccount.Role == AccountRole.Lawyer)
                .Select(item => (Guid?)item.UserAccountId).SingleOrDefaultAsync(cancellationToken),
            _ => Task.FromResult<Guid?>(null)
        };

    public Task<bool?> IsGuestRequestAsync(Guid requestId, CancellationToken cancellationToken) =>
        db.ConsultationRequests.AsNoTracking()
            .Where(item => item.Id == requestId && db.LawyerProfiles.Any(lawyer => lawyer.Id == item.LawyerProfileId))
            .Select(item => (bool?)(item.ClientProfileId == null && item.GuestPhoneNumber != null))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<IReadOnlyList<LegalAgreementHistoryItem>> ReadGuestHistoryAsync(Guid requestId,
        CancellationToken cancellationToken) =>
        ReadHistoryItemsAsync(db.LegalAgreementAcceptances.AsNoTracking()
            .Where(item => item.ConsultationRequestId == requestId)
            .OrderByDescending(item => item.AcceptedOnUtc).ThenByDescending(item => item.Id), cancellationToken);

    public void Append(IReadOnlyList<LegalAgreementAcceptance> evidence) => db.LegalAgreementAcceptances.AddRange(evidence);

    private async Task<IReadOnlyList<LegalAgreementHistoryItem>> ReadHistoryItemsAsync(
        IQueryable<LegalAgreementAcceptance> evidence, CancellationToken cancellationToken)
    {
        var rows = await (from item in evidence
                          join version in db.LegalDocumentVersions.AsNoTracking() on item.LegalDocumentVersionId equals version.Id
                          join document in db.LegalDocuments.AsNoTracking() on version.LegalDocumentId equals document.Id
                          orderby item.AcceptedOnUtc descending, item.Id descending
                          select new
                          {
                              item.Id, document.DocumentType, version.VersionNumber, item.LegalDocumentVersionId,
                              item.ActorType, item.AcceptanceSource, item.Language, item.AcceptedOnUtc
                          }).ToListAsync(cancellationToken);
        return rows.Select(row => new LegalAgreementHistoryItem(row.Id, row.DocumentType.ToString(),
            row.LegalDocumentVersionId, row.VersionNumber, row.ActorType.ToString(), row.AcceptanceSource.ToString(),
            row.DocumentType == LegalDocumentType.PrivacyPolicy ? "Acknowledgment" : "Agreement", row.Language, row.AcceptedOnUtc)).ToArray();
    }

    private IQueryable<Publication> CurrentPublications(DateTime utcNow) =>
        from document in db.LegalDocuments.AsNoTracking()
        join version in LegalDocumentReadStore.OpenPublications(db)
            on new { Root = document.Id, Version = document.CurrentPublishedVersionId }
            equals new { Root = version.LegalDocumentId, Version = (Guid?)version.Id }
        where version.EffectiveFromUtc <= utcNow && version.Id != Guid.Empty && version.PublishedByUserId != Guid.Empty
        select new Publication { Document = document, Version = version };

    private sealed class Publication
    {
        public required LegalDocument Document { get; init; }
        public required LegalDocumentVersion Version { get; init; }
    }
}
