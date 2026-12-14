using Asp.Versioning;
using BuildingBlock.Api;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Application.Features.SocialMedia;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController, ApiVersion("1.0"), SocialMediaEndpoint]
[AllowAnonymous]
[Route("api/v{version:apiVersion}/public/social-media-links")]
public sealed class PublicSocialMediaLinksController(ISender sender) : ControllerBase
{
    [HttpGet]
    [AllowPasswordChangeRequired]
    [ProducesResponseType<IReadOnlyList<PublicSocialMediaLinkResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
        => (await sender.Send(new GetPublicSocialMediaLinksQuery(), cancellationToken))
            .ToIActionResult(cancellationToken);
}
