using System.Text.Json.Serialization;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;

namespace LawyerPlatform.Application.Features.AboutUs;

public sealed record PublicAboutUsService(string Title, string Description, int DisplayOrder, string? ImageUrl);
public sealed record PublicAboutUsSection(string SectionType, string Title, string Content, int DisplayOrder,
    string? ImageUrl, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PublicAboutUsService>? Services);

public sealed record GetPublicAboutUsQuery(string Language) : IQuery<IReadOnlyList<PublicAboutUsSection>>;

public interface IAboutUsReader
{
    Task<IReadOnlyList<PublicAboutUsSection>> ReadAsync(bool arabic, CancellationToken ct);
    Task<string?> ImageKeyAsync(AboutUsTarget collection, Guid id, bool publicOnly, CancellationToken ct);
}

internal sealed class PublicAboutUs(IAboutUsReader reader)
    : IQueryHandler<GetPublicAboutUsQuery, IReadOnlyList<PublicAboutUsSection>>
{
    public async Task<Result<IReadOnlyList<PublicAboutUsSection>>> Handle(GetPublicAboutUsQuery request, CancellationToken cancellationToken)
        => Result<IReadOnlyList<PublicAboutUsSection>>.Ok(await reader.ReadAsync(request.Language == "ar", cancellationToken));
}
