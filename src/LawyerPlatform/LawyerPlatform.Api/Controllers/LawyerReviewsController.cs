using Microsoft.AspNetCore.Authorization;
using Asp.Versioning;
using BuildingBlock.Api;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Features.Reviews;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController, ApiVersion("1.0"), Authorize(Policy = "LawyerOnly")]
[Route("api/v{version:apiVersion}/lawyer/reviews")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LawyerReviewsController(ISender sender) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<PublishedReview>>(200)]
    public async Task<IActionResult> List([FromQuery] ReviewPage page, CancellationToken ct)
        => (await sender.Send(new GetLawyerReviews(page), ct)).ToIActionResult(ct);

    [HttpGet("statistics")]
    [ProducesResponseType<LawyerReviewStatistics>(200)]
    public async Task<IActionResult> Statistics(CancellationToken ct)
        => (await sender.Send(new GetLawyerStatistics(), ct)).ToIActionResult(ct);
}
