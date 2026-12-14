using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.Specification;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.AboutUs;

namespace LawyerPlatform.Application.Features.AboutUs;

public sealed record AdminAboutUsSection(Guid Id, string SectionType, string? TitleAr, string? TitleEn,
    string? ContentAr, string? ContentEn, string? ImageUrl, bool IsActive, int DisplayOrder, string RowVersion);

public sealed record GetAboutUsSectionsQuery : IQuery<IReadOnlyList<AdminAboutUsSection>>, IPermissionRequest
{
    string IPermissionRequest.RequiredPermission => Permissions.AboutUs.View;
}

internal sealed class GetSections(IReadRepository<AboutUsSection, LawyerPlatformReadPersistence> repository)
    : IQueryHandler<GetAboutUsSectionsQuery, IReadOnlyList<AdminAboutUsSection>>
{
    public async Task<Result<IReadOnlyList<AdminAboutUsSection>>> Handle(GetAboutUsSectionsQuery request, CancellationToken cancellationToken)
        => Result<IReadOnlyList<AdminAboutUsSection>>.Ok(await repository.ListAsync(new Sections(), cancellationToken));

    private sealed class Sections : Specification<AboutUsSection, AdminAboutUsSection>
    {
        public Sections()
        {
            AddOrderBy(x => x.DisplayOrder);
            Select(x => new AdminAboutUsSection(x.Id, x.SectionType.ToString(), x.TitleAr, x.TitleEn, x.ContentAr, x.ContentEn,
                x.ImageStorageKey == null ? null : $"/api/v1/admin/about-us/sections/{x.Id}/image",
                x.IsActive, x.DisplayOrder, RowVersionCodec.Encode(x.RowVersion)));
        }
    }
}
