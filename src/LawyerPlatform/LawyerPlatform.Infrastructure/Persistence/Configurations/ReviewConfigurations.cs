using BuildingBlock.Infrastructure.Persistence;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.Reviews;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LawyerPlatform.Infrastructure.Persistence.Configurations;

internal sealed class LawyerReviewConfiguration : IWriteEntityConfiguration<LawyerReview>
{
    public void ConfigureAggregate(EntityTypeBuilder<LawyerReview> b)
    {
        b.ToTable("LawyerReviews", table =>
        {
            table.HasCheckConstraint("CK_LawyerReviews_Rating", "[Rating] BETWEEN 1 AND 5");
            table.HasCheckConstraint("CK_LawyerReviews_State",
                "[Status] BETWEEN 1 AND 4 AND [IdentityMode] IN (1,2) AND ([Status] <> 2 OR ([FirstPublishedOnUtc] IS NOT NULL AND [RequiresModeration] = 0))");
            table.HasCheckConstraint("CK_LawyerReviews_Deletion",
                "([IsDeleted] = 0 AND [DeletedOnUtc] IS NULL) OR ([IsDeleted] = 1 AND [DeletedOnUtc] IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        // Irreversible owner deletion uses the standard named filter without a public restore setter.
        b.HasQueryFilter(LawyerPlatformDatabaseObjectNames.SoftDeleteQueryFilter, x => !x.IsDeleted);
        b.Property(x => x.Comment).HasMaxLength(LawyerReview.MaxLength);
        b.Property(x => x.ModerationReason).HasMaxLength(LawyerReview.MaxLength);
        b.Property(x => x.MaskedName).HasMaxLength(210);
        b.Property(x => x.CreatedOnUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        b.Property(x => x.UpdatedOnUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v!.Value, DateTimeKind.Utc));
        b.Property(x => x.FirstPublishedOnUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v!.Value, DateTimeKind.Utc));
        b.Property(x => x.PublishedOnUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v!.Value, DateTimeKind.Utc));
        b.Property(x => x.ModeratedOnUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v!.Value, DateTimeKind.Utc));
        b.Property(x => x.DeletedOnUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v!.Value, DateTimeKind.Utc));
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<ConsultationRequest>().WithOne().HasForeignKey<LawyerReview>(x => x.ConsultationRequestId)
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.LawyerProfile).WithMany().HasForeignKey(x => x.LawyerProfileId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ClientProfile).WithMany().HasForeignKey(x => x.ClientProfileId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ConsultationRequestId).IsUnique().HasFilter(null);
        b.HasIndex(x => new { x.LawyerProfileId, x.Status, x.IsDeleted, x.CreatedOnUtc, x.Id });
        b.HasIndex(x => new { x.ClientProfileId, x.CreatedOnUtc, x.Id });
        b.HasIndex(x => new { x.Status, x.IsDeleted, x.CreatedOnUtc, x.Id });
    }
}

internal sealed class ReviewHistoryConfiguration : IWriteEntityConfiguration<LawyerReviewHistory>
{
    public void ConfigureAggregate(EntityTypeBuilder<LawyerReviewHistory> b)
    {
        b.ToTable("LawyerReviewHistory");
        b.HasKey(x => x.Id);
        b.Property(x => x.Comment).HasMaxLength(LawyerReview.MaxLength);
        b.Property(x => x.Reason).HasMaxLength(LawyerReview.MaxLength);
        b.Property(x => x.Action).HasMaxLength(20);
        b.Property(x => x.CorrelationId).HasMaxLength(64);
        b.Property(x => x.ChangedOnUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        b.HasOne<LawyerReview>().WithMany().HasForeignKey(x => x.ReviewId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.ReviewId, x.ChangedOnUtc, x.Id });
    }
}

internal sealed class LawyerStatisticsConfiguration : IWriteEntityConfiguration<LawyerStatistics>
{
    public void ConfigureAggregate(EntityTypeBuilder<LawyerStatistics> b)
    {
        b.ToTable("LawyerStatistics", t =>
        {
            t.HasCheckConstraint("CK_LawyerStatistics_Distribution",
                "[OneStarCount]>=0 AND [TwoStarCount]>=0 AND [ThreeStarCount]>=0 AND [FourStarCount]>=0 AND [FiveStarCount]>=0 AND " +
                "[ReviewsCount]=[OneStarCount]+[TwoStarCount]+[ThreeStarCount]+[FourStarCount]+[FiveStarCount] AND " +
                "[RatingSum]=[OneStarCount]+2*[TwoStarCount]+3*[ThreeStarCount]+4*[FourStarCount]+5*[FiveStarCount]");
            t.HasCheckConstraint("CK_LawyerStatistics_Average",
                "([ReviewsCount]=0 AND [AverageRating] IS NULL) OR ([ReviewsCount]>0 AND [AverageRating] IS NOT NULL AND [AverageRating] BETWEEN 1 AND 5)");
            t.HasCheckConstraint("CK_LawyerStatistics_Bookings",
                "[CompletedConsultationsCount]>=0 AND [ConfirmedBookingsCount]>=[CompletedConsultationsCount]");
        });
        b.HasKey(x => x.LawyerProfileId);
        b.Property(x => x.LawyerProfileId).ValueGeneratedNever();
        b.HasOne<LawyerProfile>().WithOne(x => x.Statistics).HasForeignKey<LawyerStatistics>(x => x.LawyerProfileId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.AverageRating).HasPrecision(20, 15);
        b.Property(x => x.UpdatedOnUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.AverageRating, x.ReviewsCount });
        b.HasIndex(x => x.ConfirmedBookingsCount);
        b.HasIndex(x => x.CompletedConsultationsCount);
        b.HasIndex(x => x.ReviewsCount);
    }
}
