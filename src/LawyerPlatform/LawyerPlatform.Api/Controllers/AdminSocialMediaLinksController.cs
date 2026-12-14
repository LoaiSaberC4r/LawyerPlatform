using Asp.Versioning;
using BuildingBlock.Api;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Api.Contracts.SocialMedia;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Application.Features.SocialMedia;
using LawyerPlatform.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController, ApiVersion("1.0"), SocialMediaEndpoint]
[Route("api/v{version:apiVersion}/admin/social-media-links")]
public sealed class AdminSocialMediaLinksController(ISender sender) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permissions.SocialMedia.View)]
    [ProducesResponseType<IReadOnlyList<AdminSocialMediaLinkResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
        => (await sender.Send(new GetAdminSocialMediaLinksQuery(), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPut("{id:guid}")]
    [RequirePermission(Permissions.SocialMedia.View), RequirePermission(Permissions.SocialMedia.Update)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Update(Guid id, UpdateSocialMediaLinkRequest body, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new UpdateSocialMediaLinkCommand(id, body.Url, body.IsActive, body.RowVersion),
            cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPut("reorder")]
    [RequirePermission(Permissions.SocialMedia.View), RequirePermission(Permissions.SocialMedia.Update)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Reorder(ReorderSocialMediaLinksRequest body, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ReorderSocialMediaLinksCommand(body.Items), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }
}
