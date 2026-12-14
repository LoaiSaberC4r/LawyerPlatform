using System.Text.Json.Serialization;
using LawyerPlatform.Application.Features.SocialMedia;

namespace LawyerPlatform.Api.Contracts.SocialMedia;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateSocialMediaLinkRequest(
    string? Url, [property: JsonRequired] bool IsActive, [property: JsonRequired] string? RowVersion);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReorderSocialMediaLinksRequest(IReadOnlyList<ReorderSocialMediaLinkItem>? Items);
