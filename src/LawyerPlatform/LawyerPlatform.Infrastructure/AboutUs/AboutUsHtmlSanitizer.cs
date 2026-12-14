using AngleSharp;
using AngleSharp.Css.Dom;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using BuildingBlock.Domain.Results;
using Ganss.Xss;
using LawyerPlatform.Domain.AboutUs;

namespace LawyerPlatform.Infrastructure.AboutUs;

internal sealed class AboutUsHtmlSanitizer : AboutUsHtml.Sanitizer
{
    private readonly HtmlSanitizer _policy = CreatePolicy();

    public override Result<AboutUsHtml> Sanitize(string? input, bool service, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var limit = service ? AboutUsLimits.MaximumServiceDescriptionLength : AboutUsLimits.MaximumSectionContentLength;
        var tooLong = service ? AboutUsErrors.DescriptionTooLong : AboutUsErrors.ContentTooLong;
        if (input?.Length > limit) return Result<AboutUsHtml>.Fail(tooLong);
        if (string.IsNullOrWhiteSpace(input)) return Result<AboutUsHtml>.Ok(FromSanitized(null, ""));
        if (input.Contains('\0')) return Result<AboutUsHtml>.Fail(AboutUsErrors.InvalidHtmlContent);

        try
        {
            // No loader is installed. CSS declarations are parsed locally and rebuilt from a single allowed value.
            using var context = BrowsingContext.New(Configuration.Default.WithCss());
            var parser = new HtmlParser(new HtmlParserOptions { MaximumDepth = 80, IsScripting = true }, context);
            using var document = parser.ParseDocument("<!doctype html><html><head></head><body>" + input.Trim());
            if (document.Body is not IHtmlElement body) return Result<AboutUsHtml>.Fail(AboutUsErrors.InvalidHtmlContent);
            _policy.SanitizeDom(document, body, "");
            foreach (var element in body.QuerySelectorAll("[href],[style]"))
            {
                ct.ThrowIfCancellationRequested();
                if (element.GetAttribute("href") is { } href && (element.LocalName != "a" || !SafeLink(href)))
                    element.RemoveAttribute("href");
                if (!element.HasAttribute("style")) continue;
                var alignment = element.GetStyle()?.GetPropertyValue("text-align").ToLowerInvariant();
                element.RemoveAttribute("style");
                if (alignment is "left" or "right" or "center" or "justify")
                    element.SetAttribute("style", $"text-align: {alignment}");
            }
            var html = body.InnerHtml;
            return html.Length > limit ? Result<AboutUsHtml>.Fail(tooLong)
                : Result<AboutUsHtml>.Ok(FromSanitized(html, body.TextContent));
        }
        catch (Exception ex) when (ex is DomException or ArgumentException or FormatException)
        {
            return Result<AboutUsHtml>.Fail(AboutUsErrors.InvalidHtmlContent);
        }
    }

    private static bool SafeLink(string href) =>
        !href.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == '\\') &&
        Uri.TryCreate(href, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" &&
        uri.Host.Length > 0 && uri.UserInfo.Length == 0 && uri.IsWellFormedOriginalString();

    private static HtmlSanitizer CreatePolicy()
    {
        var policy = new HtmlSanitizer { KeepChildNodes = false };
        policy.AllowedTags.Clear();
        policy.AllowedTags.UnionWith(["p", "br", "h2", "h3", "h4", "strong", "b", "em", "i", "u",
            "ul", "ol", "li", "blockquote", "a", "div", "span"]);
        policy.AllowedAttributes.Clear();
        policy.AllowedAttributes.UnionWith(["href", "style"]);
        policy.AllowedSchemes.Clear();
        policy.AllowedSchemes.UnionWith(["http", "https"]);
        policy.UriAttributes.Clear();
        policy.UriAttributes.Add("href");
        policy.AllowedAtRules.Clear();
        policy.AllowedCssProperties.Clear();
        policy.AllowedCssProperties.Add("text-align");
        return policy;
    }
}
