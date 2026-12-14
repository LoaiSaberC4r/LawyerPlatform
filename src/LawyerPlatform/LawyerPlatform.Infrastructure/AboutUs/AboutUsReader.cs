using System.Data;
using LawyerPlatform.Application.Features.AboutUs;
using LawyerPlatform.Domain.AboutUs;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.AboutUs;

internal sealed class AboutUsReader(LawyerPlatformDbContext db) : IAboutUsReader
{
    public async Task<IReadOnlyList<PublicAboutUsSection>> ReadAsync(bool arabic, CancellationToken ct)
    {
        // Keep the parent visibility decision stable while reading its children, including on locking READ COMMITTED databases.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var sections = await db.AboutUsSections.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.DisplayOrder)
            .Select(x => new PublicAboutUsSection(x.SectionType.ToString(), (arabic ? x.TitleAr : x.TitleEn)!,
                (arabic ? x.ContentAr : x.ContentEn)!, x.DisplayOrder,
                x.ImageStorageKey == null ? null : $"/api/v1/public/about-us/sections/{x.Id}/image", null)).ToListAsync(ct);
        var index = sections.FindIndex(x => x.SectionType == nameof(AboutUsSectionType.Services));
        if (index >= 0)
        {
            var services = await db.AboutUsServices.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.DisplayOrder)
                .Select(x => new PublicAboutUsService((arabic ? x.TitleAr : x.TitleEn)!,
                    (arabic ? x.DescriptionAr : x.DescriptionEn)!, x.DisplayOrder,
                    x.ImageStorageKey == null ? null : $"/api/v1/public/about-us/services/{x.Id}/image")).ToListAsync(ct);
            sections[index] = sections[index] with { Services = services };
        }
        await transaction.CommitAsync(ct);
        return sections;
    }

    public Task<string?> ImageKeyAsync(AboutUsTarget collection, Guid id, bool publicOnly, CancellationToken ct) =>
        collection == AboutUsTarget.Services
            ? db.AboutUsServices.AsNoTracking()
                .Where(x => x.Id == id && (!publicOnly || x.IsActive && db.AboutUsSections.Any(p => p.Id == x.SectionId && p.IsActive)))
                .Select(x => x.ImageStorageKey).SingleOrDefaultAsync(ct)
            : db.AboutUsSections.AsNoTracking().Where(x => x.Id == id && (!publicOnly || x.IsActive))
                .Select(x => x.ImageStorageKey).SingleOrDefaultAsync(ct);
}
