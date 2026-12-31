using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Features.Reviews;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Resources;
using LawyerPlatform.Domain.Reviews;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.Reviews;

internal sealed class ReviewStore(LawyerPlatformDbContext db) : IReviewStore
{
    private IQueryable<LawyerReview> IncludingDeleted => db.LawyerReviews
        .IgnoreQueryFilters([LawyerPlatformDatabaseObjectNames.SoftDeleteQueryFilter]).AsNoTracking();

    public Task<OwnedConsultation?> OwnedConsultationAsync(Guid requestId, Guid clientId, CancellationToken ct)
    {
        var reviews = IncludingDeleted;
        return db.ConsultationRequests.AsNoTracking().Where(x => x.Id == requestId && x.ClientProfileId == clientId)
            .Select(x => new OwnedConsultation(x.LawyerProfileId, x.Status,
                reviews.Where(r => r.ConsultationRequestId == x.Id).Select(r => (Guid?)r.Id).FirstOrDefault()))
            .SingleOrDefaultAsync(ct);
    }

    public Task<Dictionary<Guid, Guid>> ConsumedAsync(IReadOnlyCollection<Guid> consultationIds, CancellationToken ct) =>
        IncludingDeleted.Where(r => consultationIds.Contains(r.ConsultationRequestId))
            .ToDictionaryAsync(r => r.ConsultationRequestId, r => r.Id, ct);

    public Task<LawyerReview?> ForUpdateAsync(Guid id, Guid? clientId, CancellationToken ct) =>
        IncludingDeleted.AsTracking().SingleOrDefaultAsync(r => r.Id == id &&
            (!clientId.HasValue || r.ClientProfileId == clientId), ct);

    public Task<string> ClientNameAsync(Guid profileId, CancellationToken ct) =>
        db.ClientProfiles.AsNoTracking().Where(p => p.Id == profileId).Select(p => p.FullName).SingleAsync(ct);

    public Task<ReviewParticipant> ParticipantAsync(Guid profileId, bool lawyer, CancellationToken ct) =>
        lawyer ? db.LawyerProfiles.AsNoTracking().Where(p => p.Id == profileId)
            .Select(p => new ReviewParticipant(p.UserAccountId, p.UserAccount.Email)).SingleAsync(ct)
        : db.ClientProfiles.AsNoTracking().Where(p => p.Id == profileId)
            .Select(p => new ReviewParticipant(p.UserAccountId, p.UserAccount.Email)).SingleAsync(ct);

    public Task<LawyerStatistics?> LockStatisticsAsync(Guid lawyerId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Statistics require the originating command transaction.");
        var query = db.Database.IsSqlServer() ? db.LawyerStatistics.FromSqlRaw(
            "SELECT * FROM [LawyerStatistics] WITH (UPDLOCK, HOLDLOCK)") : db.LawyerStatistics;
        return query.AsTracking().SingleOrDefaultAsync(s => s.LawyerProfileId == lawyerId, ct);
    }

    public void Append(LawyerReviewHistory history) => db.LawyerReviewHistories.Add(history);

    public bool IsDuplicate(Exception exception) =>
        exception is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } sql } &&
        sql.Message.Contains("IX_LawyerReviews_ConsultationRequestId", StringComparison.Ordinal) ||
        exception is DbUpdateException { InnerException: { } other } &&
        other.Message.Contains("UNIQUE constraint failed: LawyerReviews.ConsultationRequestId", StringComparison.Ordinal);

    public Task<PagedResult<PublishedReview>> PublishedAsync(Guid lawyerId, ReviewPage page, CancellationToken ct)
    {
        var anonymous = ErrorMessage.ReviewAnonymousClient;
        var source = db.LawyerReviews.AsNoTracking().Where(x => x.LawyerProfileId == lawyerId &&
            x.Status == ReviewStatus.Published && !x.IsDeleted);
        return PageAsync(Ordered(source, page).Select(x => new PublishedReview(x.Id, x.MaskedName ?? anonymous,
            x.Rating, x.Comment, x.CreatedOnUtc, true)), page, ct);
    }

    public Task<LawyerReviewStatistics?> StatisticsAsync(Guid accountId, CancellationToken ct) =>
        db.LawyerProfiles.AsNoTracking().Where(p => p.UserAccountId == accountId && p.UserAccount.Status == AccountStatus.Active)
            .Select(p => new LawyerReviewStatistics(LawyerReviewStatistics.Display(p.Statistics.RatingSum, p.Statistics.ReviewsCount),
                p.Statistics.ReviewsCount, p.Statistics.ConfirmedBookingsCount, p.Statistics.CompletedConsultationsCount,
                new RatingDistribution(p.Statistics.FiveStarCount, p.Statistics.FourStarCount, p.Statistics.ThreeStarCount,
                    p.Statistics.TwoStarCount, p.Statistics.OneStarCount))).SingleOrDefaultAsync(ct);

    private static IQueryable<ClientReview> ClientProjection(IQueryable<LawyerReview> query, DateTime now) =>
        query.Select(x => new ClientReview(x.Id, x.ConsultationRequestId, x.LawyerProfileId, x.LawyerProfile.FullName,
            x.Rating, x.Comment, x.IdentityMode.ToString(), x.Status.ToString(),
            x.CreatedOnUtc, x.UpdatedOnUtc,
            x.CreatedOnUtc > now.AddHours(-3), true, DateTime.SpecifyKind(x.CreatedOnUtc.AddHours(3), DateTimeKind.Utc),
            x.Status == ReviewStatus.Hidden || x.Status == ReviewStatus.Rejected ? x.ModerationReason : null,
            Convert.ToBase64String(x.RowVersion)));

    public Task<ClientReview?> OwnAsync(Guid id, Guid clientId, DateTime now, CancellationToken ct) =>
        ClientProjection(db.LawyerReviews.AsNoTracking().Where(x => x.ClientProfileId == clientId && x.Id == id), now)
            .SingleOrDefaultAsync(ct);

    public Task<PagedResult<ClientReview>> ClientListAsync(Guid clientId, ReviewPage page, DateTime now, CancellationToken ct) =>
        PageAsync(ClientProjection(Ordered(db.LawyerReviews.AsNoTracking()
            .Where(x => x.ClientProfileId == clientId), page), now), page, ct);

    private static IQueryable<AdminReview> AdminProjection(IQueryable<LawyerReview> source)
    {
        var anonymous = ErrorMessage.ReviewAnonymousClient;
        return source.Select(x => new AdminReview(x.Id, x.LawyerProfileId, x.LawyerProfile.FullName, x.MaskedName ?? anonymous,
            x.Rating, x.Comment, x.IdentityMode.ToString(), x.Status.ToString(), x.CreatedOnUtc, x.UpdatedOnUtc,
            x.FirstPublishedOnUtc, x.PublishedOnUtc, x.ModeratedOnUtc, x.ModeratedByUserId, x.ModerationReason,
            x.IsDeleted, x.DeletedOnUtc, Convert.ToBase64String(x.RowVersion)));
    }

    public Task<PagedResult<AdminReview>> AdminListAsync(ReviewPage page, AdminReviewFilter filter, CancellationToken ct)
    {
        var q = IncludingDeleted;
        if (filter.LawyerId.HasValue) q = q.Where(x => x.LawyerProfileId == filter.LawyerId);
        if (!string.IsNullOrWhiteSpace(filter.LawyerName)) q = q.Where(x => x.LawyerProfile.FullName.Contains(filter.LawyerName.Trim()));
        if (filter.Status.HasValue) q = q.Where(x => x.Status == filter.Status);
        if (filter.FromUtc.HasValue) q = q.Where(x => x.CreatedOnUtc >= filter.FromUtc);
        if (filter.ToUtc.HasValue) q = q.Where(x => x.CreatedOnUtc <= filter.ToUtc);
        if (filter.HasComment.HasValue) q = q.Where(x => (x.Comment != null) == filter.HasComment.Value);
        if (filter.IsDeleted.HasValue) q = q.Where(x => x.IsDeleted == filter.IsDeleted);
        return PageAsync(AdminProjection(Ordered(q, page)), page, ct);
    }

    public Task<AdminReview?> AdminDetailsAsync(Guid id, CancellationToken ct) =>
        AdminProjection(IncludingDeleted.Where(x => x.Id == id)).SingleOrDefaultAsync(ct);

    public Task<ReviewerIdentity?> IdentityAsync(Guid id, CancellationToken ct) =>
        IncludingDeleted.Where(x => x.Id == id).Select(x => new ReviewerIdentity(x.ClientProfileId, x.ClientProfile.FullName))
            .SingleOrDefaultAsync(ct);

    public Task<PagedResult<ReviewRevision>> HistoryAsync(Guid id, ReviewPage page, CancellationToken ct) =>
        PageAsync(db.LawyerReviewHistories.AsNoTracking().Where(x => x.ReviewId == id)
            .OrderByDescending(x => x.ChangedOnUtc).ThenByDescending(x => x.Id)
            .Select(x => new ReviewRevision(x.Action, x.PreviousStatus.HasValue ? x.PreviousStatus.Value.ToString() : null,
                x.Status.ToString(), x.Rating, x.Comment, x.IdentityMode.ToString(), x.ModeratorId, x.Reason,
                x.ChangedOnUtc, x.CorrelationId)), page, ct);

    public async Task<AdminReviewStatistics> SummaryAsync(CancellationToken ct) =>
        await IncludingDeleted.GroupBy(x => 1).Select(g => new AdminReviewStatistics(
            g.LongCount(x => !x.IsDeleted),
            g.LongCount(x => !x.IsDeleted && x.Status == ReviewStatus.PendingApproval),
            g.LongCount(x => !x.IsDeleted && x.Status == ReviewStatus.Published),
            g.LongCount(x => !x.IsDeleted && x.Status == ReviewStatus.Rejected),
            g.LongCount(x => !x.IsDeleted && x.Status == ReviewStatus.Hidden),
            g.LongCount(x => x.IsDeleted))).SingleOrDefaultAsync(ct) ?? new(0, 0, 0, 0, 0, 0);

    private static IOrderedQueryable<LawyerReview> Ordered(IQueryable<LawyerReview> q, ReviewPage page)
    {
        if (page.Rating.HasValue) q = q.Where(x => x.Rating == page.Rating);
        if (page.WithCommentOnly) q = q.Where(x => x.Comment != null);
        return page.Sort switch
        {
            ReviewSort.Oldest => q.OrderBy(x => x.CreatedOnUtc).ThenBy(x => x.Id),
            ReviewSort.HighestRating => q.OrderByDescending(x => x.Rating).ThenByDescending(x => x.CreatedOnUtc).ThenByDescending(x => x.Id),
            ReviewSort.LowestRating => q.OrderBy(x => x.Rating).ThenByDescending(x => x.CreatedOnUtc).ThenByDescending(x => x.Id),
            _ => q.OrderByDescending(x => x.CreatedOnUtc).ThenByDescending(x => x.Id)
        };
    }

    private static async Task<PagedResult<T>> PageAsync<T>(IQueryable<T> query, ReviewPage page, CancellationToken ct)
    {
        var total = await query.LongCountAsync(ct);
        var items = await query.Skip((page.PageNumber - 1) * page.PageSize).Take(page.PageSize).ToArrayAsync(ct);
        return new PagedResult<T>(page.PageNumber, page.PageSize, total, items);
    }
}
