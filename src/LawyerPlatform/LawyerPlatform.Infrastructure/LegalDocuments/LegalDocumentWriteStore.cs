using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.LegalDocuments;

internal sealed class LegalDocumentWriteStore(LawyerPlatformDbContext db) : ILegalDocumentWriteStore
{
    public async Task<LegalDocumentDraftCreation?> LoadForCreationAsync(
        LegalDocumentType type, Guid? sourceVersionId, CancellationToken cancellationToken)
    {
        var state = await db.LegalDocuments.AsTracking().Where(root => root.DocumentType == type)
            .Select(root => new
            {
                Document = root,
                HasDraft = db.LegalDocumentVersions.Any(version =>
                    version.LegalDocumentId == root.Id && version.PublishedOnUtc == null)
            }).SingleOrDefaultAsync(cancellationToken);
        if (state is null)
        {
            return null;
        }
        if (state.HasDraft)
        {
            return new(state.Document, true, null);
        }

        var sourceId = sourceVersionId ?? state.Document.CurrentPublishedVersionId;
        var published = db.LegalDocumentVersions.AsNoTracking()
            .Where(version => version.LegalDocumentId == state.Document.Id && version.PublishedOnUtc != null);
        var source = sourceId.HasValue
            ? await published.SingleOrDefaultAsync(version => version.Id == sourceId, cancellationToken)
            : await published.OrderByDescending(version => version.VersionNumber).FirstOrDefaultAsync(cancellationToken);
        return new(state.Document, false, source);
    }

    public Task<LegalDocumentMutation?> LoadForMutationAsync(
        LegalDocumentType type, Guid versionId, bool includeCurrent, CancellationToken cancellationToken)
    {
        var query =
            from document in db.LegalDocuments.AsTracking()
            where document.DocumentType == type
            join targetVersion in db.LegalDocumentVersions.AsTracking().Where(item => item.Id == versionId)
                on document.Id equals targetVersion.LegalDocumentId into targets
            from target in targets.DefaultIfEmpty()
            join currentVersion in db.LegalDocumentVersions.AsTracking().Where(_ => includeCurrent)
                on new { Document = document.Id, Version = document.CurrentPublishedVersionId }
                equals new { Document = currentVersion.LegalDocumentId, Version = (Guid?)currentVersion.Id }
                into currentVersions
            from current in currentVersions.DefaultIfEmpty()
            select new LegalDocumentMutation(document, target, current);
        return query.SingleOrDefaultAsync(cancellationToken);
    }

    public void AddVersion(LegalDocumentVersion version) => db.LegalDocumentVersions.Add(version);
}
