using System.Globalization;
using Asp.Versioning;
using BuildingBlock.Api;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Application.Features.AboutUs;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController, ApiVersion("1.0"), AllowAnonymous, AboutUsEndpoint]
[Route("api/v{version:apiVersion}/public/about-us")]
public sealed class PublicAboutUsController(ISender sender) : ControllerBase
{
    [HttpGet, AllowPasswordChangeRequired]
    [ProducesResponseType<IReadOnlyList<PublicAboutUsSection>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct)
        => (await sender.Send(new GetPublicAboutUsQuery(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName), ct)).ToIActionResult(ct);

    [HttpGet("sections/{id:guid}/image"), AllowPasswordChangeRequired]
    [ProducesResponseType<FileStreamResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SectionImage(Guid id, CancellationToken ct)
        => (await sender.Send(new GetPublicAboutUsImageQuery(AboutUsTarget.Sections, id), ct)).AsImage(ct);

    [HttpGet("services/{id:guid}/image"), AllowPasswordChangeRequired]
    [ProducesResponseType<FileStreamResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ServiceImage(Guid id, CancellationToken ct)
        => (await sender.Send(new GetPublicAboutUsImageQuery(AboutUsTarget.Services, id), ct)).AsImage(ct);
}
