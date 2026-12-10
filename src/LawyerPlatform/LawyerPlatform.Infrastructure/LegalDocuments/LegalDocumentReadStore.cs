using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Application.Features.AdminLegalDocuments;
using LawyerPlatform.Application.Features.PublicLegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.LegalDocuments;

internal sealed class LegalDocumentReadStore(LawyerPlatformDbContext db) : ILegalDocumentReadStore
{
    public async Task<IReadOnlyList<AdminLegalDocumentSummaryResponse>> ListAdminAsync(CancellationToken cancellationToken)
    {
        var query =
            from document in db.LegalDocuments.AsNoTracking()
            join version in OpenPublications(db)
                on new { Root = document.Id, Version = document.CurrentPublishedVersionId }
                equals new { Root = version.LegalDocumentId, Version = (Guid?)version.Id } into published
            from current in published.DefaultIfEmpty()
            join draftVersion in db.LegalDocumentVersions.AsNoTracking().Where(item => item.PublishedOnUtc == null)
                on document.Id equals draftVersion.LegalDocumentId into drafts
            from draft in drafts.DefaultIfEmpty()
            orderby document.DocumentType
            select new
            {
                document.Id,
                document.DocumentType,
                document.LastVersionNumber,
                PublishedId = (Guid?)current.Id,
                PublishedNumber = (int?)current.VersionNumber,
                current.PublishedOnUtc,
                DraftId = (Guid?)draft.Id,
                DraftNumber = (int?)draft.VersionNumber
            };
        var rows = await query.ToListAsync(cancellationToken);
        return rows.Select(row =>
        {
            var definition = LegalDocumentDefinition.All.Single(item => item.Type == row.DocumentType);
            return new AdminLegalDocumentSummaryResponse(row.Id, row.DocumentType.ToString(), definition.NameAr,
                definition.NameEn, definition.IsEssential, row.LastVersionNumber,
                row.PublishedId is { } publishedId
                    ? new(publishedId, row.PublishedNumber!.Value, row.PublishedOnUtc!.Value) : null,
                row.DraftId is { } draftId ? new(draftId, row.DraftNumber!.Value) : null);
        }).ToArray();
    }

    public async Task<PagedResult<LegalDocumentVersionSummaryResponse>?> GetHistoryAsync(
        LegalDocumentType type, LegalDocumentVersionStatus? status, int pageNumber, int pageSize,
        CancellationToken cancellationToken)
    {
        if (!await db.LegalDocuments.AnyAsync(document => document.DocumentType == type, cancellationToken))
        {
            return null;
        }

        var versions = VersionsByType(type);
        if (status.HasValue)
        {
            versions = versions.Where(item => item.Status == status);
        }

        var count = await versions.LongCountAsync(cancellationToken);
        var name = type.ToString();
        var items = await versions.OrderByDescending(item => item.Version.VersionNumber)
            .Skip(checked((pageNumber - 1) * pageSize)).Take(pageSize)
            .Select(item => new LegalDocumentVersionSummaryResponse(item.Version.Id, name, item.Version.VersionNumber,
                FormatStatus(item.Status), item.Version.TitleAr, item.Version.TitleEn, item.Version.SourceVersionId,
                item.Version.CreatedOnUtc, item.Version.ModifiedOnUtc, item.Version.PublishedOnUtc,
                item.Version.EffectiveFromUtc, item.Version.EffectiveToUtc))
            .ToListAsync(cancellationToken);
        return new(pageNumber, pageSize, count, items);
    }

    public Task<AdminLegalDocumentVersionResponse?> GetVersionAsync(
        LegalDocumentType type, Guid versionId, CancellationToken cancellationToken)
    {
        var name = type.ToString();
        return VersionsByType(type).Where(item => item.Version.Id == versionId)
            .Select(item => new AdminLegalDocumentVersionResponse(
                item.Version.Id, item.Version.LegalDocumentId, name, item.Version.VersionNumber, FormatStatus(item.Status),
                item.Version.TitleAr, item.Version.TitleEn, item.Version.ContentAr, item.Version.ContentEn,
                item.Version.ChangeSummary, item.Version.SourceVersionId, item.Version.CreatedByUserId,
                item.Version.CreatedOnUtc, item.Version.ModifiedByUserId, item.Version.ModifiedOnUtc,
                item.Version.PublishedByUserId, item.Version.PublishedOnUtc, item.Version.EffectiveFromUtc,
                item.Version.EffectiveToUtc, item.Version.EndedByUserId, item.Version.DeactivationReason,
                Convert.ToBase64String(item.Version.RowVersion)))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PublishedLegalDocumentSummaryResponse>> ListPublishedAsync(
        string language, CancellationToken cancellationToken) =>
        await PublishedMetadata(language).OrderBy(row => row.Type)
            .Select(row => new PublishedLegalDocumentSummaryResponse(row.Type.ToString(), row.Id, row.Number, row.Title,
                language, row.Published, row.Effective))
            .ToListAsync(cancellationToken);

    public Task<PublishedLegalDocumentSummaryResponse?> GetCurrentAsync(
        LegalDocumentType type, string language, CancellationToken cancellationToken)
    {
        var name = type.ToString();
        return PublishedMetadata(language).Where(row => row.Type == type)
            .Select(row => new PublishedLegalDocumentSummaryResponse(name, row.Id, row.Number, row.Title,
                language, row.Published, row.Effective))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public Task<string?> GetPublishedContentAsync(
        LegalDocumentType type, Guid versionId, string language, CancellationToken cancellationToken)
    {
        var query = from document in db.LegalDocuments.AsNoTracking()
                    join version in db.LegalDocumentVersions.AsNoTracking() on document.Id equals version.LegalDocumentId
                    where document.DocumentType == type && version.Id == versionId && version.PublishedOnUtc != null
                    select language == "ar" ? version.ContentAr : version.ContentEn;
        return query.SingleOrDefaultAsync(cancellationToken);
    }

    private IQueryable<VersionState> VersionsByType(LegalDocumentType type) =>
        from document in db.LegalDocuments.AsNoTracking()
        join version in db.LegalDocumentVersions.AsNoTracking() on document.Id equals version.LegalDocumentId
        where document.DocumentType == type
        select new VersionState
        {
            Version = version,
            Status = version.PublishedOnUtc == null ? LegalDocumentVersionStatus.Draft :
                version.EndReason == LegalDocumentEndReason.Replaced ? LegalDocumentVersionStatus.Archived :
                version.EndReason == LegalDocumentEndReason.Deactivated ? LegalDocumentVersionStatus.Deactivated :
                document.CurrentPublishedVersionId == version.Id && version.EffectiveToUtc == null
                    ? LegalDocumentVersionStatus.Published : null
        };

    internal static IQueryable<LegalDocumentVersion> OpenPublications(LawyerPlatformDbContext db) =>
        db.LegalDocumentVersions.AsNoTracking().Where(version =>
            version.PublishedOnUtc != null && version.PublishedByUserId != null &&
            version.PublishedOnUtc == version.EffectiveFromUtc && version.EffectiveToUtc == null &&
            version.EndReason == null);

    private IQueryable<PublicMetadata> PublishedMetadata(string language) =>
        from document in db.LegalDocuments.AsNoTracking()
        join version in OpenPublications(db)
            on new { Root = document.Id, Version = document.CurrentPublishedVersionId }
            equals new { Root = version.LegalDocumentId, Version = (Guid?)version.Id }
        select new PublicMetadata
        {
            Type = document.DocumentType,
            Id = version.Id,
            Number = version.VersionNumber,
            Title = language == "ar" ? version.TitleAr : version.TitleEn,
            Published = version.PublishedOnUtc!.Value,
            Effective = version.EffectiveFromUtc!.Value
        };

    private static string FormatStatus(LegalDocumentVersionStatus? status) => status?.ToString() ??
        throw new InvalidOperationException("The legal document publication state is inconsistent.");

    private sealed class VersionState
    {
        public required LegalDocumentVersion Version { get; init; }
        public LegalDocumentVersionStatus? Status { get; init; }
    }

    private sealed class PublicMetadata
    {
        public LegalDocumentType Type { get; init; }
        public Guid Id { get; init; }
        public int Number { get; init; }
        public required string Title { get; init; }
        public DateTime Published { get; init; }
        public DateTime Effective { get; init; }
    }
}
