using LawyerPlatform.Application.Features.SocialMedia;
using LawyerPlatform.Domain.SocialMedia;

namespace LawyerPlatform.UnitTests.SocialMedia;

public sealed class SocialMediaTests
{
    private const string Token = "AAAAAAAAB9E=";
    private static SocialMediaLink Facebook() =>
        SocialMediaLink.CreateFixed(SocialMediaPlatform.Facebook, DateTime.UnixEpoch).Value;

    [Theory]
    [InlineData("http://example.org")]
    [InlineData("https://other.example.org:443/a%2Fb?p=test&v=1#fragment")]
    [InlineData("https://example.org/رابط")]
    public void UpdateTrimsOnlyAndPreservesOrderThroughVisibilityChanges(string url)
    {
        var link = Facebook();
        Assert.True(link.ChangeDisplayOrder(7).IsSuccess);
        Assert.True(link.Update("  " + url + "\t", true).IsSuccess);
        Assert.Equal(url, link.Url);
        Assert.True(link.IsActive);
        Assert.True(link.Update(link.Url, false).IsSuccess);
        Assert.Equal(url, link.Url);
        Assert.Equal(7, link.DisplayOrder);
        Assert.False(link.IsActive);
        Assert.True(link.Update("   ", false).IsSuccess);
        Assert.Null(link.Url);
        Assert.Equal(7, link.DisplayOrder);
    }

    [Theory]
    [InlineData("ftp://example.org/")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("//example.org/path")]
    [InlineData("https://")]
    [InlineData("http://bad host")]
    [InlineData("https://example.org/a b")]
    [InlineData("https://example.org/%xx")]
    public void MalformedOrUnsupportedUrlIsRejectedEvenWhileInactive(string url)
    {
        var link = Facebook();
        var result = link.Update(url, false);
        Assert.Equal("SocialMedia.InvalidUrl", Assert.Single(result.Errors).Code);
        Assert.Null(link.Url);
        Assert.Equal("SocialMedia.InvalidUrl", Assert.Single(new UpdateSocialMediaLinkValidator()
            .Validate(new UpdateSocialMediaLinkCommand(link.Id, url, false, Token)).Errors).ErrorCode);
    }

    [Fact]
    public void InvalidChangesDoNotMutateTheLink()
    {
        var link = Facebook();
        var url = "https://example.org/".PadRight(2048, 'a');
        Assert.True(link.Update($"  {url}  ", true).IsSuccess);
        Assert.Equal("SocialMedia.UrlTooLong", Assert.Single(link.Update(url + "a", false).Errors).Code);
        Assert.Equal("SocialMedia.UrlRequiredForActivation", Assert.Single(link.Update(null, true).Errors).Code);
        Assert.True(link.Update("   ", true).IsFailure);
        Assert.True(link.IsActive);
        Assert.Equal(url, link.Url);
        Assert.True(link.ChangeDisplayOrder(0).IsFailure);
        Assert.True(link.ChangeDisplayOrder(10).IsFailure);
        Assert.Equal(1, link.DisplayOrder);
        Assert.True(SocialMediaLink.CreateFixed((SocialMediaPlatform)10, DateTime.UnixEpoch).IsFailure);
    }

    [Fact]
    public void OnlyACompletePermutationWithCanonicalVersionsIsAccepted()
    {
        var validator = new ReorderSocialMediaLinksValidator();
        var items = Enumerable.Range(1, 9).Select(i => new ReorderSocialMediaLinkItem(Guid.NewGuid(), i, Token)).ToArray();
        Assert.True(validator.Validate(new ReorderSocialMediaLinksCommand(items)).IsValid);
        Reject(null, "InvalidReorderItemsCount");
        Reject(items[..8], "InvalidReorderItemsCount");
        Reject([.. items, items[0]], "InvalidReorderItemsCount");
        var first = items[0];
        Replace(null!, "InvalidPlatformSelection");
        Replace(first with { Id = Guid.Empty }, "InvalidPlatformSelection");
        Replace(first with { Id = items[1].Id }, "DuplicatePlatformIds");
        Replace(first with { DisplayOrder = 2 }, "DuplicateDisplayOrders");
        Replace(first with { DisplayOrder = 10 }, "InvalidDisplayOrder");
        foreach (var version in new string?[] { null, "", "AQ==", "!!!!!!!!!!!!", "AAAAAAAAAAAA", "AAAAAAAAB9F=" })
            Replace(first with { RowVersion = version }, "InvalidRowVersion");

        void Replace(ReorderSocialMediaLinkItem item, string code) => Reject([item, .. items.Skip(1)], code);
        void Reject(IReadOnlyList<ReorderSocialMediaLinkItem>? input, string code) =>
            Assert.Equal("SocialMedia." + code, Assert.Single(validator.Validate(new ReorderSocialMediaLinksCommand(input)).Errors).ErrorCode);
    }
}
