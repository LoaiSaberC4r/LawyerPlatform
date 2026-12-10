using BuildingBlock.Application.Abstraction.Security;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Application.Time;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.Specification;
using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Domain.Lawyers;

namespace LawyerPlatform.Application.Features.AdminLawyers.Common;

public sealed record LawyerDocumentReviewResponse(
    Guid DocumentId,
    Guid LawyerId,
    string DocumentType,
    string VerificationStatus,
    Guid ReviewedByUserId,
    DateTime ReviewedOnUtc,
    string? RejectionReason,
    string RowVersion,
    string LawyerRowVersion);

internal sealed class LawyerDocumentReviewService(
    ICurrentUser currentUser,
    IDateTimeProvider clock,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork,
    IConcurrencyTokenManager concurrency,
    ILawyerAggregatePersistence persistence,
    IStoredFileAvailability storage,
    ILawyerDocumentPolicy documentPolicy,
    AdministrativeAuditWriter audit)
{
    public async Task<Result<LawyerDocumentReviewResponse>> ReviewAsync(
        Guid lawyerId,
        Guid documentId,
        string? rowVersion,
        LawyerDocumentVerificationStatus decision,
        string? reason,
        CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return Result<LawyerDocumentReviewResponse>.Fail(LawyerApplicationErrors.AccountNotFound);
        }

        var token = RowVersionCodec.DecodeDocumentReviewToken(rowVersion);
        if (token is null)
        {
            return Result<LawyerDocumentReviewResponse>.Fail(LawyerErrors.InvalidRowVersion);
        }

        var profile = await unitOfWork.WriteRepository<LawyerProfile>()
            .FirstOrDefaultAsync(new DocumentReviewProfileSpecification(lawyerId), cancellationToken);
        if (profile is null)
        {
            return Result<LawyerDocumentReviewResponse>.Fail(LawyerErrors.NotFound);
        }

        var document = profile.Documents.SingleOrDefault(item => item.Id == documentId && !item.IsDeleted);
        if (document is null)
        {
            return Result<LawyerDocumentReviewResponse>.Fail(LawyerErrors.DocumentNotFound);
        }

        if (!document.RowVersion.AsSpan().SequenceEqual(token))
        {
            return Result<LawyerDocumentReviewResponse>.Fail(LawyerErrors.ConcurrencyConflict);
        }

        var reviewable = profile.GetReviewableDocument(documentId);
        if (reviewable.IsFailure)
        {
            return Result<LawyerDocumentReviewResponse>.Fail(reviewable.Errors);
        }

        var fileIsAvailable = decision == LawyerDocumentVerificationStatus.Verified &&
            await storage.ExistsAsync(document.StorageKey, cancellationToken);
        var review = profile.ReviewDocument(documentId, decision, actorId, clock.UtcNow, fileIsAvailable, reason);
        if (review.IsFailure)
        {
            return Result<LawyerDocumentReviewResponse>.Fail(review.Errors);
        }

        var history = review.Value;
        concurrency.SetOriginalRowVersion(document, token);
        // The audit interceptor clears timestamp-only modifications before saving.
        concurrency.MarkPropertyModified(profile, item => item.ApprovalStatus);
        persistence.Add(history);

        var newStatus = history.NewStatus.ToString();
        var safeType = documentPolicy.RequiredDocumentTypes.FirstOrDefault(type =>
            string.Equals(type, document.DocumentType, StringComparison.OrdinalIgnoreCase));
        await audit.AddAsync($"LawyerDocument.{newStatus}", "LawyerDocument", document.Id, cancellationToken,
            new { Status = history.PreviousStatus.ToString() },
            new { LawyerId = profile.Id, DocumentId = document.Id, DocumentType = safeType, Status = newStatus, HistoryId = history.Id });
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result<LawyerDocumentReviewResponse>.Ok(new LawyerDocumentReviewResponse(
            document.Id, profile.Id, document.DocumentType, newStatus, history.ReviewedByUserId, history.ReviewedOnUtc,
            history.RejectionReason, RowVersionCodec.Encode(document.RowVersion), RowVersionCodec.Encode(profile.RowVersion)));
    }
}

internal sealed class DocumentReviewProfileSpecification : Specification<LawyerProfile>
{
    public DocumentReviewProfileSpecification(Guid lawyerId)
    {
        AddCriteria(profile => profile.Id == lawyerId && !profile.IsDeleted);
        AddInclude(profile => profile.Documents);
        UseTracking();
        UseSplitQuery();
    }
}
