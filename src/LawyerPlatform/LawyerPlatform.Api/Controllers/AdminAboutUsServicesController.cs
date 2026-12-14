using Asp.Versioning;
using BuildingBlock.Api;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Api.Contracts.AboutUs;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Application.Features.AboutUs;
using LawyerPlatform.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController, ApiVersion("1.0"), AboutUsEndpoint]
[Route("api/v{version:apiVersion}/admin/about-us/services")]
public sealed class AdminAboutUsServicesController(ISender sender) : ControllerBase
{
    private const AboutUsTarget Target = AboutUsTarget.Services;

    [HttpGet]
    [RequirePermission(Permissions.AboutUs.View)]
    [ProducesResponseType<IReadOnlyList<AdminAboutUsService>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(CancellationToken ct)
        => (await sender.Send(new GetAboutUsServicesQuery(), ct)).ToIActionResult(ct);

    [HttpPost, Consumes("application/json"), RequestSizeLimit(AboutUsHttp.JsonLimit)]
    [RequirePermission(Permissions.AboutUs.View), RequirePermission(Permissions.AboutUs.CreateService)]
    [ProducesResponseType<AdminAboutUsService>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(CreateAboutUsServiceRequest body, CancellationToken ct)
    {
        var result = await sender.Send(new CreateAboutUsServiceCommand(new(body.TitleAr, body.TitleEn,
            body.DescriptionAr, body.DescriptionEn, body.IsActive)), ct);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : result.ToIActionResult(ct);
    }

    [HttpDelete("{id:guid}/permanent"), Consumes("application/json"), RequestSizeLimit(AboutUsHttp.JsonLimit)]
    [RequirePermission(Permissions.AboutUs.View), RequirePermission(Permissions.AboutUs.DeleteService)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, [FromBody] DeleteAboutUsServiceRequest body, CancellationToken ct)
        => (await sender.Send(new DeleteAboutUsServiceCommand(id, body.RowVersion, body.Reason,
            body.ConfirmPermanentDeletion), ct)).AsModification(ct);

    [HttpPut("{id:guid}"), Consumes("application/json"), RequestSizeLimit(AboutUsHttp.JsonLimit)]
    [RequirePermission(Permissions.AboutUs.View), RequirePermission(Permissions.AboutUs.Update)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Update(Guid id, UpdateAboutUsServiceRequest body, CancellationToken ct)
        => (await sender.Send(new UpdateAboutUsCommand(Target, id, new(body.TitleAr, body.TitleEn,
            body.DescriptionAr, body.DescriptionEn, body.IsActive), body.RowVersion), ct)).AsModification(ct);

    [HttpPut("reorder"), Consumes("application/json"), RequestSizeLimit(AboutUsHttp.JsonLimit)]
    [RequirePermission(Permissions.AboutUs.View), RequirePermission(Permissions.AboutUs.Update)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Reorder(ReorderAboutUsRequest body, CancellationToken ct)
        => (await sender.Send(new ReorderAboutUsCommand(Target, body.Items), ct)).AsModification(ct);

    [HttpGet("{id:guid}/image")]
    [RequirePermission(Permissions.AboutUs.View)]
    [ProducesResponseType<FileStreamResult>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Preview(Guid id, CancellationToken ct)
        => (await sender.Send(new PreviewAboutUsImageQuery(Target, id), ct)).AsImage(ct);

    [HttpPut("{id:guid}/image"), Consumes("multipart/form-data")]
    [RequestSizeLimit(AboutUsHttp.MultipartLimit), RequestFormLimits(MultipartBodyLengthLimit = AboutUsHttp.MultipartLimit)]
    [RequirePermission(Permissions.AboutUs.View), RequirePermission(Permissions.AboutUs.Update)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> Upload(Guid id, [FromForm] AboutUsUpload form, CancellationToken ct)
        => AboutUsHttp.UploadAsync(sender, Request.Form, form, Target, id, ct);

    [HttpDelete("{id:guid}/image"), Consumes("application/json"), RequestSizeLimit(AboutUsHttp.JsonLimit)]
    [RequirePermission(Permissions.AboutUs.View), RequirePermission(Permissions.AboutUs.Update)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Remove(Guid id, [FromBody] RemoveAboutUsImageRequest body, CancellationToken ct)
        => (await sender.Send(new RemoveAboutUsImageCommand(Target, id, body.RowVersion), ct)).AsModification(ct);
}
