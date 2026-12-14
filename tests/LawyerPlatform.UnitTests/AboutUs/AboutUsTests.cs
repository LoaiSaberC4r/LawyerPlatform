using BuildingBlock.Application.Abstraction.Media;
using LawyerPlatform.Application.Features.AboutUs;
using LawyerPlatform.Domain.AboutUs;
using LawyerPlatform.Infrastructure.AboutUs;
using SkiaSharp;

namespace LawyerPlatform.UnitTests.AboutUs;

public sealed class AboutUsTests
{
    private const string Token = "AAAAAAAAB9E=";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly AboutUsHtmlSanitizer sanitizer = new();

    [Fact]
    public void IdentitiesOrderingAndActiveContentAreProtected()
    {
        Assert.Equal(["AboutUs", "Mission", "Vision", "Services"], Enum.GetNames<AboutUsSectionType>());
        Assert.True(AboutUsSection.CreateFixed((AboutUsSectionType)5).IsFailure);
        var section = AboutUsSection.CreateFixed(AboutUsSectionType.Mission).Value;
        Assert.True(typeof(AboutUsSection).GetProperty("SectionType")!.SetMethod!.IsPrivate);
        Assert.True(typeof(AboutUsService).GetProperty("SectionId")!.SetMethod!.IsPrivate);
        Assert.True(section.ChangeDisplayOrder(0).IsFailure);
        Assert.True(section.ChangeDisplayOrder(5).IsFailure);
        var blank = sanitizer.Sanitize(null, false, Ct).Value;
        var draft = new AboutUsContent(null, null, blank, blank, false);
        Assert.True(section.UpdateContent(draft).IsSuccess);
        Assert.True(section.UpdateContent(draft with { IsActive = true }).IsFailure);
        var text = sanitizer.Sanitize("<p>Text</p>", true, Ct).Value;
        var active = new AboutUsContent(" عنوان ", " Title ", text, text, true);
        Assert.True(section.UpdateContent(active).IsSuccess);
        Assert.True(section.UpdateContent(active with { English = blank }).IsFailure);
        Assert.True(section.UpdateContent(active with { TitleAr = "\u200b" }).IsFailure);
        Assert.True(section.UpdateContent(active with { TitleEn = "<b>Title</b>" }).IsFailure);
        Assert.True(section.UpdateContent(active with { TitleEn = new string('a', 201) }).IsFailure);
        Assert.Equal("Title", section.TitleEn);
        Assert.True(AboutUsService.Create(active, 31, DateTime.UnixEpoch).IsFailure);
        var first = AboutUsService.Create(active, 1, DateTime.UnixEpoch).Value;
        var duplicate = AboutUsService.Create(active, 2, DateTime.UnixEpoch).Value;
        Assert.Equal(first.TitleAr, duplicate.TitleAr);
        Assert.Equal(AboutUsSection.ServicesId, first.SectionId);
        Assert.True(first.CanDelete().IsFailure);
        Assert.True(first.UpdateContent(draft).IsSuccess);
        Assert.True(first.CanDelete().IsSuccess);
    }

    [Theory]
    [InlineData("<p></p>")]
    [InlineData("<p>  &nbsp; </p>")]
    [InlineData("<div><br></div>")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<span>\u200d\u200b\u200e\u0300</span>")]
    [InlineData("<iframe src='https://example.org'></iframe><svg><text>evil</text></svg>")]
    public void FormattingIsNotMeaningful(string html) => Assert.False(sanitizer.Sanitize(html, false, Ct).Value.Meaningful);

    [Theory]
    [InlineData("java&#x73;cript:alert(1)")]
    [InlineData("java&#x09;script:alert(1)")]
    [InlineData("data:text/html,X")]
    [InlineData("//evil.example")]
    [InlineData("/relative")]
    [InlineData("https://evil.example\\@example.org/")]
    [InlineData("https://user:password@example.org/")]
    [InlineData("vbscript:msgbox(1)")]
    public void UnsafeLinksLoseTheirDestination(string href) =>
        Assert.Equal("<a>text</a>", sanitizer.Sanitize($"<a href='{href}'>text</a>", false, Ct).Value.Html);

    [Theory]
    [InlineData("left")]
    [InlineData("right")]
    [InlineData("center")]
    [InlineData("justify")]
    public void FormattingSurvivesButOnlyAllowedCssAndLinksRemain(string alignment)
    {
        var html = $"""
            <div style="color:red;text-align:{alignment};background:url(https://evil.example)" onload="evil()">
            <h2>title</h2><ul><li><strong>safe</strong></li></ul><a href="https://example.org/" onclick="evil()">link</a>
            <p style="text-align:initial;position:absolute">ok</p><img src=x onerror=evil()><video src=x></video>
            <script>evil()</script><style>@import 'evil';</style><form><input></form><iframe></iframe><svg></svg></div>
            """;
        var clean = sanitizer.Sanitize(html, false, Ct).Value.Html!;
        Assert.Contains($"style=\"text-align: {alignment}\"", clean);
        Assert.Contains("<ul><li><strong>safe</strong></li></ul>", clean);
        Assert.Contains("<a href=\"https://example.org/\">link</a>", clean);
        Assert.Contains("<p>ok</p>", clean);
        foreach (var value in new[] { "evil", "video", "iframe", "svg", "<script", "img", "input", "onload", "onclick", "color", "background", "position" })
            Assert.DoesNotContain(value, clean);
        Assert.Equal(clean, sanitizer.Sanitize(clean, false, Ct).Value.Html);
    }

    [Theory]
    [InlineData(true, 5000)]
    [InlineData(false, 20000)]
    public void SanitizationBoundsInputAndOutputAndRepairsMarkup(bool service, int limit)
    {
        Assert.True(sanitizer.Sanitize(new string('a', limit), service, Ct).IsSuccess);
        Assert.True(sanitizer.Sanitize(new string(' ', limit + 1), service, Ct).IsFailure);
        Assert.True(sanitizer.Sanitize(new string('&', limit), service, Ct).IsFailure);
        Assert.True(sanitizer.Sanitize("invalid\0", service, Ct).IsFailure);
        Assert.Equal("<p><b>ok</b></p>", sanitizer.Sanitize("<p><b>ok", service, Ct).Value.Html);
    }

    [Fact]
    public void ReorderAndDeletionRequireCompleteValidInputs()
    {
        var validator = new ReorderAboutUsValidator();
        var items = Enumerable.Range(1, 4).Select(n => new AboutUsOrderItem(Guid.NewGuid(), n, Token)).ToArray();
        Assert.True(validator.Validate(new ReorderAboutUsCommand(AboutUsTarget.Sections, items)).IsValid);
        Assert.True(validator.Validate(new ReorderAboutUsCommand(AboutUsTarget.Services, [])).IsValid);
        Assert.False(validator.Validate(new ReorderAboutUsCommand(AboutUsTarget.Sections, items[..3])).IsValid);
        foreach (var invalid in new[] { null!, items[1], items[0] with { DisplayOrder = 3 }, items[0] with { DisplayOrder = 0 },
            items[0] with { RowVersion = "AAAAAAAAB9F=" }, items[0] with { RowVersion = "AQ==" } })
            Assert.False(validator.Validate(new ReorderAboutUsCommand(AboutUsTarget.Sections, [invalid, .. items.Skip(1)])).IsValid);
        var deletion = new DeleteAboutUsValidator();
        var command = new DeleteAboutUsServiceCommand(Guid.NewGuid(), Token, "delete", true);
        Assert.True(deletion.Validate(command).IsValid);
        Assert.False(deletion.Validate(command with { ConfirmPermanentDeletion = false }).IsValid);
        foreach (var reason in new[] { null, "\u200b", " ", "<b>hi</b>", new string('x', 501) })
            Assert.False(deletion.Validate(command with { Reason = reason }).IsValid);
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg, "file.jpeg", "image/jpeg")]
    [InlineData(SKEncodedImageFormat.Png, "file.png", "image/png")]
    [InlineData(SKEncodedImageFormat.Webp, "file.webp", "image/webp")]
    public async Task DecoderRequiresCompleteMatchingStaticImages(SKEncodedImageFormat format, string name, string mime)
    {
        var bytes = Encode(format, 16, 16);
        using var stream = new MemoryStream(bytes);
        var upload = new MediaUpload(stream, name, mime);
        await using var valid = (await AboutUsImageDecoder.ValidateAsync(upload, [], Ct)).Value;
        Assert.Equal(bytes.Length, valid.Length);
        Assert.NotEqual(name, valid.SafeFileName);
        foreach (var invalid in new[] { upload with { FileName = "../" + name }, upload with { FileName = "bad.svg" },
            upload with { FileName = "bad.gif" }, upload with { ContentType = "image/gif" }, upload with { Length = 1 },
            upload with { FileName = "x.jpg", ContentType = "image/png" } })
            Assert.True((await AboutUsImageDecoder.ValidateAsync(invalid, [], Ct)).IsFailure);
        foreach (var body in new[] { Array.Empty<byte>(), bytes[..^1], "GIF89a"u8.ToArray(), "<svg/>"u8.ToArray(), "corrupt"u8.ToArray() })
        {
            using var bad = new MemoryStream(body);
            Assert.True((await AboutUsImageDecoder.ValidateAsync(upload with { Content = bad }, [], Ct)).IsFailure);
        }
    }

    [Fact]
    public async Task DecoderBoundsBytesAndDimensions()
    {
        foreach (var bytes in new[] { Encode(SKEncodedImageFormat.Png, 4097, 1), Encode(SKEncodedImageFormat.Png, 1, 4097),
            new byte[AboutUsLimits.MaximumImageBytes + 1] })
        {
            using var stream = new MemoryStream(bytes);
            var result = await AboutUsImageDecoder.ValidateAsync(new(stream, "x.png", "image/png"), [], Ct);
            Assert.Equal(bytes.Length > AboutUsLimits.MaximumImageBytes ? "AboutUs.ImageTooLarge" : "AboutUs.InvalidImageDimensions",
                Assert.Single(result.Errors).Code);
        }
    }

    private static byte[] Encode(SKEncodedImageFormat format, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Blue);
        using var encoded = bitmap.Encode(format, 85);
        return encoded.ToArray();
    }
}
