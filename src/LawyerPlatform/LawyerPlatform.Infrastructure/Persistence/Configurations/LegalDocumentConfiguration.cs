using BuildingBlock.Infrastructure.Persistence;
using LawyerPlatform.Domain.LegalDocuments;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace LawyerPlatform.Infrastructure.Persistence.Configurations;

internal sealed class LegalDocumentConfiguration : IWriteEntityConfiguration<LegalDocument>
{
    public void ConfigureAggregate(EntityTypeBuilder<LegalDocument> builder)
    {
        builder.ToTable("LegalDocuments", table =>
        {
            table.HasCheckConstraint("CK_LegalDocuments_DocumentType", "[DocumentType] IN (1, 2, 3, 4)");
            table.HasCheckConstraint("CK_LegalDocuments_Counters", "[LastVersionNumber] >= 0 AND [Revision] >= 0");
        });
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.RowVersion).IsRowVersion();
        builder.HasIndex(item => item.DocumentType).IsUnique().HasDatabaseName("UX_LegalDocuments_DocumentType");
        builder.HasOne<LegalDocumentVersion>().WithMany()
            .HasForeignKey(item => new { item.Id, item.CurrentPublishedVersionId })
            .HasPrincipalKey(version => new { version.LegalDocumentId, version.Id })
            .HasConstraintName("FK_LegalDocuments_CurrentPublishedVersion")
            .OnDelete(DeleteBehavior.NoAction);
        ConfigureUtc(builder);
    }

    internal static void Seed(EntityTypeBuilder<LegalDocument> builder, bool sqlite)
    {
        var seedDate = new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc);
        var data = LegalDocumentDefinition.All.Select(definition => new
        {
            definition.Id,
            DocumentType = definition.Type,
            LastVersionNumber = 0,
            Revision = 0L,
            CreatedOnUtc = seedDate,
            RowVersion = sqlite ? new byte[8] : null
        });
        builder.HasData(data);
    }

    internal static void ConfigureUtc<TEntity>(EntityTypeBuilder<TEntity> builder) where TEntity : class
    {
        var converter = new ValueConverter<DateTime, DateTime>(value => value,
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        foreach (var property in builder.Metadata.GetProperties().Where(item =>
                     item.ClrType == typeof(DateTime) || item.ClrType == typeof(DateTime?)))
        {
            property.SetValueConverter(converter);
        }
    }
}

internal sealed class LegalDocumentVersionConfiguration : IWriteEntityConfiguration<LegalDocumentVersion>
{
    public void ConfigureAggregate(EntityTypeBuilder<LegalDocumentVersion> builder)
    {
        builder.ToTable("LegalDocumentVersions", table =>
        {
            table.HasCheckConstraint("CK_LegalDocumentVersions_VersionNumber", "[VersionNumber] > 0");
            table.HasCheckConstraint("CK_LegalDocumentVersions_Publication", """
                ([PublishedOnUtc] IS NULL AND [PublishedByUserId] IS NULL AND [EffectiveFromUtc] IS NULL
                    AND [EffectiveToUtc] IS NULL)
                OR ([PublishedOnUtc] IS NOT NULL AND [PublishedByUserId] IS NOT NULL AND [EffectiveFromUtc] IS NOT NULL
                    AND [EffectiveFromUtc] = [PublishedOnUtc])
                """);
            table.HasCheckConstraint("CK_LegalDocumentVersions_End", """
                ([EffectiveToUtc] IS NULL AND [EndedByUserId] IS NULL AND [EndReason] IS NULL AND [DeactivationReason] IS NULL)
                OR ([EffectiveToUtc] IS NOT NULL AND [EffectiveFromUtc] IS NOT NULL AND [EffectiveToUtc] >= [EffectiveFromUtc]
                    AND [EndedByUserId] IS NOT NULL AND [EndReason] IS NOT NULL
                    AND (([EndReason] = 1 AND [DeactivationReason] IS NULL)
                      OR ([EndReason] = 2 AND [DeactivationReason] IS NOT NULL AND TRIM([DeactivationReason]) <> '')))
                """);
            table.HasCheckConstraint("CK_LegalDocumentVersions_Deletion", """
                [RestoredOnUtc] IS NULL AND
                    (([IsDeleted] = 0 AND [DeletedOnUtc] IS NULL AND [DeletedByUserId] IS NULL)
                    OR ([IsDeleted] = 1 AND [PublishedOnUtc] IS NULL AND [DeletedOnUtc] IS NOT NULL AND [DeletedByUserId] IS NOT NULL))
                """);
        });
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.TitleAr).HasMaxLength(LegalDocumentText.TitleLimit);
        builder.Property(item => item.TitleEn).HasMaxLength(LegalDocumentText.TitleLimit);
        builder.Property(item => item.ChangeSummary).HasMaxLength(LegalDocumentText.SummaryLimit);
        builder.Property(item => item.DeactivationReason).HasMaxLength(LegalDocumentText.ReasonLimit);
        builder.Property(item => item.IsDeleted).HasDefaultValue(false);
        builder.Property(item => item.RowVersion).IsRowVersion();
        LegalDocumentConfiguration.ConfigureUtc(builder);

        builder.HasAlternateKey(item => new { item.LegalDocumentId, item.Id });
        builder.HasOne<LegalDocument>().WithMany()
            .HasForeignKey(item => item.LegalDocumentId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<LegalDocumentVersion>().WithMany()
            .HasForeignKey(item => new { item.LegalDocumentId, item.SourceVersionId })
            .HasPrincipalKey(item => new { item.LegalDocumentId, item.Id })
            .HasConstraintName("FK_LegalDocumentVersions_SourceVersion")
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasIndex(item => item.PublishedByUserId);
        builder.HasIndex(item => item.EndedByUserId);
        builder.HasIndex(item => new { item.LegalDocumentId, item.VersionNumber }).IsUnique()
            .HasDatabaseName(LawyerPlatformDatabaseObjectNames.LegalDocumentVersionNumberIndex);
        builder.HasIndex(item => item.LegalDocumentId).IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [PublishedOnUtc] IS NULL")
            .HasDatabaseName(LawyerPlatformDatabaseObjectNames.LegalDocumentActiveDraftIndex);
    }
}
