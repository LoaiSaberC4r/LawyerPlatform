using BuildingBlock.Domain.EntitiesHelper;
using BuildingBlock.Domain.Primitive;
using BuildingBlock.Domain.Results;

namespace LawyerPlatform.Domain.SocialMedia;

public sealed class SocialMediaLink : AggregateRoot<Guid>, IAuditableEntity
{
    public const int PlatformCount = 9;
    public const int MaxUrlLength = 2048;

    private SocialMediaLink() { }

    public SocialMediaPlatform Platform { get; private set; }
    public string? Url { get; private set; }
    public bool IsActive { get; private set; }
    public int DisplayOrder { get; private set; }
    public DateTime CreatedOnUtc { get; set; }
    public DateTime? ModifiedOnUtc { get; set; }
    public byte[] RowVersion { get; private set; } = [];

    public static Result<SocialMediaLink> CreateFixed(SocialMediaPlatform platform, DateTime createdOnUtc)
    {
        if (!Enum.IsDefined(platform))
            return Result<SocialMediaLink>.Fail(SocialMediaErrors.InvalidPlatformSelection);

        return Result<SocialMediaLink>.Ok(new SocialMediaLink
        {
            Id = new Guid(0x23070000, 0, 0x4000, 0x80, 0, 0, 0, 0, 0, 0, (byte)platform),
            Platform = platform,
            DisplayOrder = (int)platform,
            CreatedOnUtc = createdOnUtc
        });
    }

    public static Error? ValidateUrl(string? url, bool isActive)
    {
        if (string.IsNullOrWhiteSpace(url))
            return isActive ? SocialMediaErrors.UrlRequiredForActivation : null;

        var trimmed = url.Trim();
        if (trimmed.Length > MaxUrlLength)
            return SocialMediaErrors.UrlTooLong;

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
            uri.IsWellFormedOriginalString() ? null : SocialMediaErrors.InvalidUrl;
    }

    public Result Update(string? url, bool isActive)
    {
        if (ValidateUrl(url, isActive) is { } error)
            return Result.Fail(error);

        Url = string.IsNullOrWhiteSpace(url) ? null : url.Trim();
        IsActive = isActive;
        return Result.Ok();
    }

    public Result ChangeDisplayOrder(int displayOrder)
    {
        if (displayOrder is < 1 or > PlatformCount)
            return Result.Fail(SocialMediaErrors.InvalidDisplayOrder);

        DisplayOrder = displayOrder;
        return Result.Ok();
    }
}
