using BuildingBlock.Infrastructure.Persistence;
using LawyerPlatform.Domain.AboutUs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LawyerPlatform.Infrastructure.Persistence.Configurations;

internal sealed class AboutUsSectionConfiguration : IWriteEntityConfiguration<AboutUsSection>
{
    public void ConfigureAggregate(EntityTypeBuilder<AboutUsSection> builder)
    {
        ConfigureItem(builder);
        builder.ToTable("AboutUsSections", table =>
        {
            table.HasCheckConstraint("CK_AboutUsSections_Identity", string.Join(" OR ",
                Enum.GetValues<AboutUsSectionType>().Select(type =>
                    $"([SectionType] = {(int)type} AND [Id] = '{AboutUsSection.CreateFixed(type).Value.Id}')")));
            table.HasCheckConstraint("CK_AboutUsSections_DisplayOrder", "[DisplayOrder] BETWEEN 1 AND 4");
            table.HasCheckConstraint("CK_AboutUsSections_Active", ActiveContent("Content"));
        });
        builder.Property(x => x.SectionType).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
        builder.HasIndex(x => x.SectionType).IsUnique().HasDatabaseName("UX_AboutUsSections_SectionType");
        builder.HasIndex(x => x.DisplayOrder).IsUnique().HasDatabaseName("UX_AboutUsSections_DisplayOrder");
    }

    internal static string ActiveContent(string field) => $"""
        [IsActive] = 0 OR (
            COALESCE(LTRIM(RTRIM([TitleAr])), '') <> '' AND COALESCE(LTRIM(RTRIM([TitleEn])), '') <> '' AND
            COALESCE(LTRIM(RTRIM([{field}Ar])), '') <> '' AND COALESCE(LTRIM(RTRIM([{field}En])), '') <> '')
        """;

    internal static void ConfigureItem<T>(EntityTypeBuilder<T> builder) where T : class, IAboutUsItem
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.TitleAr).HasMaxLength(AboutUsLimits.MaximumTitleLength);
        builder.Property(x => x.TitleEn).HasMaxLength(AboutUsLimits.MaximumTitleLength);
        builder.Property(x => x.ImageStorageKey).HasMaxLength(500);
        builder.Property(x => x.RowVersion).IsRowVersion();
    }

    internal static void Seed(ModelBuilder model, bool sqlite)
    {
        var sections = model.Entity<AboutUsSection>();
        if (sqlite)
        {
            // SQLite tests stage negative positions because SQLite enforces uniqueness per row.
            sections.ToTable(table => table.HasCheckConstraint("CK_AboutUsSections_DisplayOrder",
                "ABS([DisplayOrder]) BETWEEN 1 AND 4"));
            model.Entity<AboutUsService>().ToTable(table => table.HasCheckConstraint("CK_AboutUsServices_DisplayOrder",
                "ABS([DisplayOrder]) BETWEEN 1 AND 30"));
        }

        sections.HasData(Enum.GetValues<AboutUsSectionType>().Select(type => AboutUsSection.CreateFixed(type).Value)
            .Select(item => new
            {
                item.Id, item.SectionType, item.DisplayOrder, item.CreatedOnUtc, item.IsActive,
                RowVersion = sqlite ? new byte[8] : null
            }));
    }
}

internal sealed class AboutUsServiceConfiguration : IWriteEntityConfiguration<AboutUsService>
{
    public void ConfigureAggregate(EntityTypeBuilder<AboutUsService> builder)
    {
        AboutUsSectionConfiguration.ConfigureItem(builder);
        builder.ToTable("AboutUsServices", table =>
        {
            table.HasCheckConstraint("CK_AboutUsServices_Parent", $"[SectionId] = '{AboutUsSection.ServicesId}'");
            table.HasCheckConstraint("CK_AboutUsServices_DisplayOrder", "[DisplayOrder] BETWEEN 1 AND 30");
            table.HasCheckConstraint("CK_AboutUsServices_Active", AboutUsSectionConfiguration.ActiveContent("Description"));
        });
        builder.Property(x => x.SectionId).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
        builder.HasOne<AboutUsSection>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.SectionId, x.DisplayOrder }).IsUnique().HasDatabaseName("UX_AboutUsServices_SectionId_DisplayOrder");
    }
}
