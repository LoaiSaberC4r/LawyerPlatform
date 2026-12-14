using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.Specification;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.SocialMedia;

namespace LawyerPlatform.Application.Features.SocialMedia;

public sealed record AdminSocialMediaLinkResponse(
    Guid Id, string Platform, string? Url, bool IsActive, int DisplayOrder, string RowVersion);

public sealed record PublicSocialMediaLinkResponse(string Platform, string Url, int DisplayOrder);

public sealed record GetAdminSocialMediaLinksQuery
    : IQuery<IReadOnlyList<AdminSocialMediaLinkResponse>>, IPermissionRequest
{
    string IPermissionRequest.RequiredPermission => Permissions.SocialMedia.View;
}

public sealed record GetPublicSocialMediaLinksQuery : IQuery<IReadOnlyList<PublicSocialMediaLinkResponse>>;

internal sealed class SocialMediaQueries(IReadRepository<SocialMediaLink, LawyerPlatformReadPersistence> repository)
    : IQueryHandler<GetAdminSocialMediaLinksQuery, IReadOnlyList<AdminSocialMediaLinkResponse>>,
      IQueryHandler<GetPublicSocialMediaLinksQuery, IReadOnlyList<PublicSocialMediaLinkResponse>>
{
    public async Task<Result<IReadOnlyList<AdminSocialMediaLinkResponse>>> Handle(
        GetAdminSocialMediaLinksQuery request, CancellationToken cancellationToken)
        => Result<IReadOnlyList<AdminSocialMediaLinkResponse>>.Ok(
            await repository.ListAsync(new AdminLinks(), cancellationToken));

    public async Task<Result<IReadOnlyList<PublicSocialMediaLinkResponse>>> Handle(
        GetPublicSocialMediaLinksQuery request, CancellationToken cancellationToken)
        => Result<IReadOnlyList<PublicSocialMediaLinkResponse>>.Ok(
            await repository.ListAsync(new PublicLinks(), cancellationToken));

    private sealed class AdminLinks : Specification<SocialMediaLink, AdminSocialMediaLinkResponse>
    {
        public AdminLinks()
        {
            AddOrderBy(link => link.DisplayOrder);
            Select(link => new AdminSocialMediaLinkResponse(link.Id, link.Platform.ToString(), link.Url,
                link.IsActive, link.DisplayOrder, RowVersionCodec.Encode(link.RowVersion)));
        }
    }

    private sealed class PublicLinks : Specification<SocialMediaLink, PublicSocialMediaLinkResponse>
    {
        public PublicLinks()
        {
            AddCriteria(link => link.IsActive && link.Url != null);
            AddOrderBy(link => link.DisplayOrder);
            Select(link => new PublicSocialMediaLinkResponse(link.Platform.ToString(), link.Url!, link.DisplayOrder));
        }
    }
}
