using System.Text.Json.Serialization;
using LawyerPlatform.Application.Features.AboutUs;

namespace LawyerPlatform.Api.Contracts.AboutUs;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateAboutUsSectionRequest(string? TitleAr, string? TitleEn, string? ContentAr, string? ContentEn,
    [property: JsonRequired] bool IsActive, [property: JsonRequired] string? RowVersion);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateAboutUsServiceRequest(string? TitleAr, string? TitleEn, string? DescriptionAr, string? DescriptionEn,
    [property: JsonRequired] bool IsActive, [property: JsonRequired] string? RowVersion);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateAboutUsServiceRequest(string? TitleAr, string? TitleEn, string? DescriptionAr,
    string? DescriptionEn, [property: JsonRequired] bool IsActive);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReorderAboutUsRequest(IReadOnlyList<AboutUsOrderItem>? Items);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DeleteAboutUsServiceRequest(string? Reason, bool ConfirmPermanentDeletion, [property: JsonRequired] string? RowVersion);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RemoveAboutUsImageRequest([property: JsonRequired] string? RowVersion);

public sealed class AboutUsUpload
{
    public required IFormFile File { get; init; }
    public required string RowVersion { get; init; }
}
