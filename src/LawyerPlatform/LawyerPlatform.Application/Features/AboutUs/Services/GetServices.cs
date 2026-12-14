using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.Specification;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.AboutUs;

namespace LawyerPlatform.Application.Features.AboutUs;

public sealed record AdminAboutUsService(Guid Id, string? TitleAr, string? TitleEn, string? DescriptionAr,
    string? DescriptionEn, string? ImageUrl, bool IsActive, int DisplayOrder, string RowVersion);

public sealed record GetAboutUsServicesQuery : IQuery<IReadOnlyList<AdminAboutUsService>>, IPermissionRequest
{
    string IPermissionRequest.RequiredPermission => Permissions.AboutUs.View;
}

internal sealed class GetServices(IReadRepository<AboutUsService, LawyerPlatformReadPersistence> repository)
    : IQueryHandler<GetAboutUsServicesQuery, IReadOnlyList<AdminAboutUsService>>
{
    public async Task<Result<IReadOnlyList<AdminAboutUsService>>> Handle(GetAboutUsServicesQuery request, CancellationToken cancellationToken)
        => Result<IReadOnlyList<AdminAboutUsService>>.Ok(await repository.ListAsync(new Services(), cancellationToken));

    private sealed class Services : Specification<AboutUsService, AdminAboutUsService>
    {
        public Services()
        {
            AddOrderBy(x => x.DisplayOrder);
            Select(x => new AdminAboutUsService(x.Id, x.TitleAr, x.TitleEn, x.DescriptionAr, x.DescriptionEn,
                x.ImageStorageKey == null ? null : $"/api/v1/admin/about-us/services/{x.Id}/image",
                x.IsActive, x.DisplayOrder, RowVersionCodec.Encode(x.RowVersion)));
        }
    }
}
