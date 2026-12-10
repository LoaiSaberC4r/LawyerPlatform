using BuildingBlock.Infrastructure.Persistence;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Lawyers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LawyerPlatform.Infrastructure.Persistence.Configurations;

internal sealed class LawyerDocumentVerificationHistoryConfiguration : IWriteEntityConfiguration<LawyerDocumentVerificationHistory>
{
    private static readonly int[] WhitespaceCharacters =
        [9, 10, 11, 12, 13, 32, 133, 160, 5760, 8192, 8193, 8194, 8195, 8196, 8197, 8198, 8199, 8200, 8201, 8202, 8232, 8233, 8239, 8287, 12288];

    internal static string SqlServerNonBlankReason { get; } =
        $"DATALENGTH(TRIM({string.Join(" + ", WhitespaceCharacters.Select(code => $"NCHAR({code})"))} FROM [RejectionReason] COLLATE Latin1_General_100_BIN2)) > 0";
    internal static string SqliteNonBlankReason { get; } =
        $"length(trim([RejectionReason], char({string.Join(", ", WhitespaceCharacters)}))) > 0";

    public void ConfigureAggregate(EntityTypeBuilder<LawyerDocumentVerificationHistory> builder)
    {
        builder.ToTable("LawyerDocumentVerificationHistories", table =>
            table.HasCheckConstraint("CK_LawyerDocumentVerificationHistories_Transition", HistoryConstraint(SqlServerNonBlankReason)));
        builder.HasKey(history => history.Id);
        builder.Property(history => history.Id).ValueGeneratedNever();
        builder.Property(history => history.RejectionReason).HasMaxLength(LawyerDocumentVerificationRules.MaximumRejectionReasonLength);
        builder.Property(history => history.ReviewedOnUtc).HasConversion(
            value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        builder.HasOne<LawyerDocument>().WithMany().HasForeignKey(history => history.LawyerDocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<UserAccount>().WithMany().HasForeignKey(history => history.ReviewedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(history => history.LawyerDocumentId).IsUnique()
            .HasDatabaseName(LawyerPlatformDatabaseObjectNames.LawyerDocumentVerificationHistoryDocumentIndex);
    }

    internal static void ConfigureSqlite(EntityTypeBuilder<LawyerDocumentVerificationHistory> builder)
        => builder.ToTable(table => table.HasCheckConstraint(
            "CK_LawyerDocumentVerificationHistories_Transition", HistoryConstraint(SqliteNonBlankReason)));

    private static string HistoryConstraint(string nonBlankReason) => $"""
        [PreviousStatus] IN (1, 4) AND
        (([NewStatus] = 2 AND [RejectionReason] IS NULL)
            OR ([NewStatus] = 3 AND [RejectionReason] IS NOT NULL AND {nonBlankReason}))
        """;
}
