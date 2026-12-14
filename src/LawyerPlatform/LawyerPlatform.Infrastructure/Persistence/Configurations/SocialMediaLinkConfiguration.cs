using BuildingBlock.Infrastructure.Persistence;
using LawyerPlatform.Domain.SocialMedia;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LawyerPlatform.Infrastructure.Persistence.Configurations;

internal sealed class SocialMediaLinkConfiguration : IWriteEntityConfiguration<SocialMediaLink>
{
    public void ConfigureAggregate(EntityTypeBuilder<SocialMediaLink> builder)
    {
        builder.ToTable("SocialMediaLinks", table =>
        {
            table.HasCheckConstraint("CK_SocialMediaLinks_Platform", "[Platform] BETWEEN 1 AND 9");
            table.HasCheckConstraint("CK_SocialMediaLinks_DisplayOrder", "[DisplayOrder] BETWEEN 1 AND 9");
            table.HasCheckConstraint("CK_SocialMediaLinks_ActiveUrl",
                "[IsActive] = 0 OR ([Url] IS NOT NULL AND LTRIM(RTRIM([Url])) <> '')");
        });
        builder.HasKey(link => link.Id);
        builder.Property(link => link.Id).ValueGeneratedNever();
        builder.Property(link => link.Platform).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
        builder.Property(link => link.Url).HasMaxLength(SocialMediaLink.MaxUrlLength);
        builder.Property(link => link.RowVersion).IsRowVersion();
        builder.HasIndex(link => link.Platform).IsUnique().HasDatabaseName("UX_SocialMediaLinks_Platform");
        builder.HasIndex(link => link.DisplayOrder).IsUnique().HasDatabaseName("UX_SocialMediaLinks_DisplayOrder");
    }

    internal static void Seed(EntityTypeBuilder<SocialMediaLink> builder, bool sqlite)
    {
        if (sqlite)
        {
            // Only the SQLite test provider needs a disjoint range during a permutation.
            builder.ToTable(table => table.HasCheckConstraint("CK_SocialMediaLinks_DisplayOrder",
                "ABS([DisplayOrder]) BETWEEN 1 AND 9"));
        }
        var created = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);
        builder.HasData(Enum.GetValues<SocialMediaPlatform>()
            .Select(platform => SocialMediaLink.CreateFixed(platform, created).Value)
            .Select(link => new
            {
                link.Id,
                link.Platform,
                link.DisplayOrder,
                link.IsActive,
                link.CreatedOnUtc,
                RowVersion = sqlite ? new byte[8] : null
            }));
    }
}
