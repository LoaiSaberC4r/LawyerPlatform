using System.Globalization;
using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using BuildingBlock.Domain.Results;
using Ganss.Xss;
using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;

namespace LawyerPlatform.Infrastructure.LegalDocuments;

internal sealed class LegalDocumentHtmlSanitizer : ILegalDocumentHtmlSanitizer
{
    private const int MaximumDepth = 80;
    private const int MaximumTableSpan = 100;
    private const int MaximumLinkLength = 2_048;

    private readonly HtmlSanitizer _sanitizer = CreateSanitizer();

    public Result<SanitizedLegalHtml> Sanitize(string html, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (html.Length > LegalDocumentText.ContentLimit)
        {
            return Result<SanitizedLegalHtml>.Fail(LegalDocumentErrors.ContentTooLarge);
        }
        if (html.Length == 0)
        {
            return Result<SanitizedLegalHtml>.Ok(new("", false));
        }

        try
        {
            // A standalone parser has no browsing context loader.
            var parser = new HtmlParser(new HtmlParserOptions { MaximumDepth = MaximumDepth, IsScripting = true });
            using var document = parser.ParseDocument("<!doctype html><html><head></head><body>" + html);
            if (document.Body is not IHtmlElement body)
            {
                return Result<SanitizedLegalHtml>.Fail(LegalDocumentErrors.InvalidHtmlContent);
            }

            _sanitizer.SanitizeDom(document, body, "");
            foreach (var element in body.QuerySelectorAll("[href],[dir],[align],[colspan],[rowspan],[title]"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var attribute in element.Attributes.ToArray())
                {
                    if (!IsAllowed(element.LocalName, attribute.LocalName, attribute.Value))
                    {
                        element.RemoveAttribute(attribute.Name);
                    }
                }
            }

            var output = body.InnerHtml;
            if (output.Length > LegalDocumentText.ContentLimit)
            {
                return Result<SanitizedLegalHtml>.Fail(LegalDocumentErrors.ContentTooLarge);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var meaningful = body.TextContent.EnumerateRunes().Any(rune => !Rune.IsWhiteSpace(rune) &&
                Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Format or UnicodeCategory.Control or
                    UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.OtherNotAssigned));
            return Result<SanitizedLegalHtml>.Ok(new(output, meaningful));
        }
        catch (Exception ex) when (ex is DomException or ArgumentException)
        {
            return Result<SanitizedLegalHtml>.Fail(LegalDocumentErrors.InvalidHtmlContent);
        }
    }

    private static bool IsAllowed(string tag, string attribute, string value) => attribute switch
    {
        "href" => tag == "a" && IsSafeLink(value),
        "title" => tag == "a" && value.Length <= LegalDocumentText.TitleLimit,
        "dir" => value is "ltr" or "rtl" or "auto",
        "align" => value is "left" or "right" or "center" or "justify",
        "colspan" or "rowspan" => tag is "td" or "th" &&
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var span) &&
            span is >= 1 and <= MaximumTableSpan,
        _ => false
    };

    private static bool IsSafeLink(string value)
    {
        if (value.Length > MaximumLinkLength || value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == '\\'))
        {
            return false;
        }

        return (value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) &&
            Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Host.Length > 0 && uri.UserInfo.Length == 0;
    }

    private static HtmlSanitizer CreateSanitizer()
    {
        var sanitizer = new HtmlSanitizer { KeepChildNodes = false };
        sanitizer.AllowedTags.Clear();
        sanitizer.AllowedTags.UnionWith([
            "p", "br", "h1", "h2", "h3", "h4", "h5", "h6", "strong", "b", "em", "i", "u", "s",
            "ul", "ol", "li", "blockquote", "table", "thead", "tbody", "tfoot", "tr", "th", "td",
            "a", "div", "span", "hr"]);
        sanitizer.AllowedAttributes.Clear();
        sanitizer.AllowedAttributes.UnionWith(["href", "title", "dir", "align", "colspan", "rowspan"]);
        sanitizer.AllowedSchemes.Clear();
        sanitizer.AllowedSchemes.UnionWith(["https", "http"]);
        sanitizer.UriAttributes.Clear();
        sanitizer.UriAttributes.Add("href");
        sanitizer.AllowedCssProperties.Clear();
        sanitizer.AllowedAtRules.Clear();
        return sanitizer;
    }
}
