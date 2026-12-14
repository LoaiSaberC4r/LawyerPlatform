using BuildingBlock.Api;
using BuildingBlock.Application.Abstraction.Media;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Api.Contracts.AboutUs;
using LawyerPlatform.Application.Features.AboutUs;
using LawyerPlatform.Domain.AboutUs;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

internal static class AboutUsHttp
{
    // Six bytes per UTF-16 unit for escaped JSON, plus property names, token and whitespace.
    internal const int JsonLimit = 12 * (AboutUsLimits.MaximumSectionContentLength + AboutUsLimits.MaximumTitleLength) + 16_384;
    internal const int MultipartLimit = AboutUsLimits.MaximumImageBytes + 64 * 1024;

    internal static IActionResult AsModification(this Result<bool> result, CancellationToken ct) =>
        result.IsSuccess ? new NoContentResult() : result.ToIActionResult(ct);

    internal static IActionResult AsImage(this Result<AboutUsImage> result, CancellationToken ct) =>
        result.IsSuccess ? new FileStreamResult(result.Value.Content, result.Value.ContentType) : result.ToIActionResult(ct);

    internal static async Task<IActionResult> UploadAsync(ISender sender, IFormCollection fields, AboutUsUpload form,
        AboutUsTarget target, Guid id, CancellationToken ct)
    {
        if (fields.Files.Count != 1 || fields.Count != 1 || fields["rowVersion"].Count != 1)
            return Result<bool>.Fail(Error.Validation(ErrorCodes.Validation.ModelBinding, string.Empty)).ToIActionResult(ct);

        await using var stream = form.File.OpenReadStream();
        var file = new MediaUpload(stream, form.File.FileName, form.File.ContentType, form.File.Length);
        return (await sender.Send(new UploadAboutUsImageCommand(target, id, form.RowVersion, file), ct)).AsModification(ct);
    }
}
