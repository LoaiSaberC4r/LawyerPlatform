using BuildingBlock.Domain.EntitiesHelper;
using BuildingBlock.Domain.Primitive;
using BuildingBlock.Domain.Results;

namespace LawyerPlatform.Domain.AboutUs;

public enum AboutUsSectionType
{
    AboutUs = 1,
    Mission = 2,
    Vision = 3,
    Services = 4
}

public sealed class AboutUsSection : AggregateRoot<Guid>, IAuditableEntity, IAboutUsItem
{
    private AboutUsSection() { }

    public AboutUsSectionType SectionType { get; private set; }
    public string? TitleAr { get; private set; }
    public string? TitleEn { get; private set; }
    public string? ContentAr { get; private set; }
    public string? ContentEn { get; private set; }
    public string? ImageStorageKey { get; private set; }
    public bool IsActive { get; private set; }
    public int DisplayOrder { get; private set; }
    public DateTime CreatedOnUtc { get; set; }
    public DateTime? ModifiedOnUtc { get; set; }
    public byte[] RowVersion { get; private set; } = [];

    public static Guid ServicesId => FixedId(AboutUsSectionType.Services);

    private static Guid FixedId(AboutUsSectionType type) =>
        new(0x23080000, 0, 0x4000, 0x80, 0, 0, 0, 0, 0, 0, (byte)type);

    public static Result<AboutUsSection> CreateFixed(AboutUsSectionType type)
    {
        if (!Enum.IsDefined(type)) return Result<AboutUsSection>.Fail(AboutUsErrors.InvalidSection);
        return Result<AboutUsSection>.Ok(new AboutUsSection
        {
            Id = FixedId(type),
            SectionType = type,
            DisplayOrder = (int)type,
            CreatedOnUtc = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc)
        });
    }

    public Result UpdateContent(AboutUsContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Validate(false) is { } error) return Result.Fail(error);
        TitleAr = AboutUsContent.Normalize(content.TitleAr);
        TitleEn = AboutUsContent.Normalize(content.TitleEn);
        ContentAr = content.Arabic.Html;
        ContentEn = content.English.Html;
        IsActive = content.IsActive;
        return Result.Ok();
    }

    public Result ChangeDisplayOrder(int order)
    {
        if (order is < 1 or > AboutUsLimits.SectionCount) return Result.Fail(AboutUsErrors.InvalidDisplayOrder);
        DisplayOrder = order;
        return Result.Ok();
    }

    public void ReplaceImage(string storageKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        ImageStorageKey = storageKey;
    }

    public void RemoveImage() => ImageStorageKey = null;
}
