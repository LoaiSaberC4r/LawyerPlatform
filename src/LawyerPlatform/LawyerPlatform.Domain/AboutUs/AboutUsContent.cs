using System.Globalization;
using System.Text;
using BuildingBlock.Domain.Results;

namespace LawyerPlatform.Domain.AboutUs;

public static class AboutUsLimits
{
    public const int SectionCount = 4;
    public const int MaximumServices = 30;
    public const int MaximumTitleLength = 200;
    public const int MaximumSectionContentLength = 20_000;
    public const int MaximumServiceDescriptionLength = 5_000;
    public const int MaximumDeletionReasonLength = 500;
    public const int MaximumImageBytes = 5 * 1024 * 1024;
    public const int MaximumImageWidth = 4096;
    public const int MaximumImageHeight = 4096;
}

// Only the sanitizer can construct a value. Application commands cannot pass raw HTML to an aggregate.
public sealed class AboutUsHtml
{
    private AboutUsHtml(string? html, bool meaningful) => (Html, Meaningful) = (html, meaningful);

    public string? Html { get; }
    public bool Meaningful { get; }

    public abstract class Sanitizer
    {
        public abstract Result<AboutUsHtml> Sanitize(string? input, bool service, CancellationToken ct);

        protected static AboutUsHtml FromSanitized(string? html, string visibleText) =>
            new(string.IsNullOrWhiteSpace(html) ? null : html, AboutUsContent.Meaningful(visibleText));
    }
}

public sealed record AboutUsContent(string? TitleAr, string? TitleEn, AboutUsHtml Arabic, AboutUsHtml English, bool IsActive)
{
    public static bool Meaningful(string? text) => text is not null && text.EnumerateRunes().Any(rune =>
        !Rune.IsWhiteSpace(rune) && Rune.GetUnicodeCategory(rune) is not
            (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.NonSpacingMark or
             UnicodeCategory.EnclosingMark or UnicodeCategory.OtherNotAssigned));

    public static bool PlainText(string? text) =>
        text is null || (!text.Contains('<') && !text.Contains('>') && !text.Any(char.IsControl));

    internal static string? Normalize(string? title) => string.IsNullOrWhiteSpace(title) ? null : title.Trim();

    internal Error? Validate(bool service)
    {
        if (Normalize(TitleAr)?.Length > AboutUsLimits.MaximumTitleLength ||
            Normalize(TitleEn)?.Length > AboutUsLimits.MaximumTitleLength)
            return AboutUsErrors.TitleTooLong;
        if (!PlainText(Normalize(TitleAr)) || !PlainText(Normalize(TitleEn)))
            return AboutUsErrors.InvalidTitle;
        var limit = service ? AboutUsLimits.MaximumServiceDescriptionLength : AboutUsLimits.MaximumSectionContentLength;
        if (Arabic.Html?.Length > limit || English.Html?.Length > limit)
            return service ? AboutUsErrors.DescriptionTooLong : AboutUsErrors.ContentTooLong;
        if (IsActive && (!Meaningful(TitleAr) || !Meaningful(TitleEn) || !Arabic.Meaningful || !English.Meaningful))
            return AboutUsErrors.BilingualContentRequired;
        return null;
    }
}

public interface IAboutUsItem
{
    Guid Id { get; }
    string? TitleAr { get; }
    string? TitleEn { get; }
    string? ImageStorageKey { get; }
    bool IsActive { get; }
    int DisplayOrder { get; }
    byte[] RowVersion { get; }
    Result UpdateContent(AboutUsContent content);
    void ReplaceImage(string storageKey);
    void RemoveImage();
}
