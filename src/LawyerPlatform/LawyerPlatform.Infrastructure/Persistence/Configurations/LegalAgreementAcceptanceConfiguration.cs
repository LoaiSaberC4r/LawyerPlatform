using BuildingBlock.Infrastructure.Persistence;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.LegalDocuments;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LawyerPlatform.Infrastructure.Persistence.Configurations;

internal sealed class LegalAgreementAcceptanceConfiguration : IWriteEntityConfiguration<LegalAgreementAcceptance>
{
    public void ConfigureAggregate(EntityTypeBuilder<LegalAgreementAcceptance> builder)
    {
        builder.ToTable("LegalAgreementAcceptances", table =>
        {
            table.HasCheckConstraint("CK_LegalAgreementAcceptances_Owner", """
                ([UserAccountId] IS NOT NULL AND [ConsultationRequestId] IS NULL
                    AND [ActorType] IN (2, 3) AND [AcceptanceSource] IN (1, 3))
                OR ([UserAccountId] IS NULL AND [ConsultationRequestId] IS NOT NULL
                    AND [ActorType] = 1 AND [AcceptanceSource] = 2)
                """);
            table.HasCheckConstraint("CK_LegalAgreementAcceptances_Guids", """
                [Id] <> '00000000-0000-0000-0000-000000000000'
                AND [LegalDocumentVersionId] <> '00000000-0000-0000-0000-000000000000'
                AND ([UserAccountId] IS NULL OR [UserAccountId] <> '00000000-0000-0000-0000-000000000000')
                AND ([ConsultationRequestId] IS NULL OR [ConsultationRequestId] <> '00000000-0000-0000-0000-000000000000')
                """);
            table.HasCheckConstraint("CK_LegalAgreementAcceptances_Language",
                "DATALENGTH([Language]) = 2 AND [Language] COLLATE Latin1_General_100_BIN2 IN ('ar', 'en')");
            table.HasCheckConstraint("CK_LegalAgreementAcceptances_Correlation",
                "[CorrelationId] COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9A-Za-z._-]%' AND DATALENGTH([CorrelationId]) BETWEEN 2 AND 256 AND LEN([CorrelationId]) * 2 = DATALENGTH([CorrelationId])");
        });
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.Language).HasMaxLength(2).IsUnicode(false).IsRequired();
        builder.Property(item => item.CorrelationId).HasMaxLength(LegalAgreementAcceptance.MaximumCorrelationIdLength).IsRequired();
        LegalDocumentConfiguration.ConfigureUtc(builder);

        builder.HasOne<UserAccount>().WithMany().HasForeignKey(item => item.UserAccountId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ConsultationRequest>().WithMany().HasForeignKey(item => item.ConsultationRequestId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<LegalDocumentVersion>().WithMany().HasForeignKey(item => item.LegalDocumentVersionId).OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(item => new { item.UserAccountId, item.LegalDocumentVersionId }).IsUnique()
            .HasFilter("[UserAccountId] IS NOT NULL").HasDatabaseName(LawyerPlatformDatabaseObjectNames.AgreementUserVersionIndex);
        builder.HasIndex(item => new { item.ConsultationRequestId, item.LegalDocumentVersionId }).IsUnique()
            .HasFilter("[ConsultationRequestId] IS NOT NULL").HasDatabaseName(LawyerPlatformDatabaseObjectNames.AgreementGuestVersionIndex);
        builder.HasIndex(item => new { item.UserAccountId, item.AcceptedOnUtc, item.Id }).IsDescending(false, true, true)
            .HasDatabaseName("IX_LegalAgreementAcceptances_User_History");
    }

    internal static void ConfigureSqlite(EntityTypeBuilder<LegalAgreementAcceptance> builder)
    {
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_LegalAgreementAcceptances_Language",
                "[Language] COLLATE BINARY IN ('ar', 'en')");
            table.HasCheckConstraint("CK_LegalAgreementAcceptances_Correlation",
                "length([CorrelationId]) BETWEEN 1 AND 128 AND [CorrelationId] NOT GLOB '*[^0-9A-Za-z._-]*'");
        });
    }
}
