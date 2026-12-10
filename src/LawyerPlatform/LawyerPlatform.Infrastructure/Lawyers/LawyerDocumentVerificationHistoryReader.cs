using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Application.Features.AdminLawyers.GetDocumentVerificationHistory;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.Lawyers;

internal sealed class LawyerDocumentVerificationHistoryReader(LawyerPlatformDbContext dbContext) : ILawyerDocumentVerificationHistoryReader
{
    public async Task<Result<PagedResult<LawyerDocumentVerificationHistoryItem>>> ReadAsync(
        Guid lawyerId, Guid? documentId, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        // Document evidence survives soft deletion. The parent must remain visible.
        var profiles = dbContext.LawyerProfiles.AsNoTracking().Where(profile =>
            profile.Id == lawyerId && !profile.IsDeleted);
        if (!await profiles.AnyAsync(cancellationToken))
        {
            return Result<PagedResult<LawyerDocumentVerificationHistoryItem>>.Fail(LawyerErrors.NotFound);
        }

        var documents = dbContext.LawyerDocuments.IgnoreQueryFilters([LawyerPlatformDatabaseObjectNames.SoftDeleteQueryFilter]).AsNoTracking()
            .Where(document => profiles.Any(profile => profile.Id == document.LawyerProfileId));
        if (documentId is { } id)
        {
            documents = documents.Where(document => document.Id == id);
            if (!await documents.AnyAsync(cancellationToken))
            {
                return Result<PagedResult<LawyerDocumentVerificationHistoryItem>>.Fail(LawyerErrors.DocumentNotFound);
            }
        }

        var evidence = from document in documents
                       join history in dbContext.LawyerDocumentVerificationHistories.AsNoTracking()
                           on document.Id equals history.LawyerDocumentId
                       select new
                       {
                           history.Id, history.LawyerDocumentId, document.DocumentType, history.PreviousStatus, history.NewStatus,
                           history.ReviewedByUserId, history.ReviewedOnUtc, history.RejectionReason, document.IsDeleted
                       };
        var total = await evidence.LongCountAsync(cancellationToken);
        var page = await evidence.OrderByDescending(item => item.ReviewedOnUtc).ThenByDescending(item => item.Id)
            .Skip(checked((pageNumber - 1) * pageSize)).Take(pageSize)
            .ToArrayAsync(cancellationToken);
        var items = page.Select(item => new LawyerDocumentVerificationHistoryItem(
            item.Id, item.LawyerDocumentId, item.DocumentType, item.PreviousStatus.ToString(), item.NewStatus.ToString(),
            item.ReviewedByUserId, item.ReviewedOnUtc, item.RejectionReason, item.IsDeleted));
        return Result<PagedResult<LawyerDocumentVerificationHistoryItem>>.Ok(
            new PagedResult<LawyerDocumentVerificationHistoryItem>(pageNumber, pageSize, total, items));
    }
}
