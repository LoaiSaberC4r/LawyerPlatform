using BuildingBlock.Infrastructure.Persistence;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Lawyers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LawyerPlatform.Infrastructure.Persistence.Configurations;

internal sealed class LawyerDocumentConfiguration : IWriteEntityConfiguration<LawyerDocument>
{
    public void ConfigureAggregate(EntityTypeBuilder<LawyerDocument> builder)
    {
        builder.ToTable("LawyerDocuments", table => table.HasCheckConstraint(
            "CK_LawyerDocuments_Verification", DocumentVerificationConstraint(LawyerDocumentVerificationHistoryConfiguration.SqlServerNonBlankReason)));
        builder.HasKey(document => document.Id);
        builder.Property(document => document.DocumentType).HasMaxLength(100).IsRequired();
        builder.Property(document => document.StorageKey).HasMaxLength(500).IsRequired();
        builder.Property(document => document.OriginalFileName).HasMaxLength(255).IsRequired();
        builder.Property(document => document.ContentType).HasMaxLength(150).IsRequired();
        builder.Property(document => document.RowVersion).IsRowVersion().IsConcurrencyToken();
        builder.Property(document => document.VerificationStatus).HasDefaultValue(LawyerDocumentVerificationStatus.PendingReview);
        builder.Property(document => document.RejectionReason).HasMaxLength(LawyerDocumentVerificationRules.MaximumRejectionReasonLength);
        builder.Property(document => document.ReviewedOnUtc).HasConversion(
            value => value, value => DateTime.SpecifyKind(value!.Value, DateTimeKind.Utc));
        builder.HasOne<UserAccount>().WithMany().HasForeignKey(document => document.ReviewedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(document => document.LawyerProfile).WithMany(profile => profile.Documents)
            .HasForeignKey(document => document.LawyerProfileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(document => document.StorageKey);
        builder.HasIndex(document => new { document.LawyerProfileId, document.DocumentType, document.IsDeleted })
            .HasDatabaseName("IX_LawyerDocuments_LawyerProfileId_DocumentType_IsDeleted");
    }

    internal static void ConfigureSqlite(EntityTypeBuilder<LawyerDocument> builder)
        => builder.ToTable(table => table.HasCheckConstraint(
            "CK_LawyerDocuments_Verification", DocumentVerificationConstraint(LawyerDocumentVerificationHistoryConfiguration.SqliteNonBlankReason)));

    private static string DocumentVerificationConstraint(string nonBlankReason) => $"""
        ([VerificationStatus] IN (1, 4) AND [ReviewedByUserId] IS NULL AND [ReviewedOnUtc] IS NULL AND [RejectionReason] IS NULL)
        OR ([VerificationStatus] = 2 AND [ReviewedByUserId] IS NOT NULL AND [ReviewedOnUtc] IS NOT NULL AND [RejectionReason] IS NULL)
        OR ([VerificationStatus] = 3 AND [ReviewedByUserId] IS NOT NULL AND [ReviewedOnUtc] IS NOT NULL
            AND [RejectionReason] IS NOT NULL AND {nonBlankReason})
        """;
}
