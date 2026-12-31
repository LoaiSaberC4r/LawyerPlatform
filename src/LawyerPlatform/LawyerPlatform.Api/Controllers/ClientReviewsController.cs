using System.Text.Json.Serialization;
using LawyerPlatform.Api.OpenApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Asp.Versioning;
using BuildingBlock.Api;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Features.Reviews;
using LawyerPlatform.Domain.Reviews;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

public sealed record ReviewInput(int Rating, string? Comment,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ReviewIdentityMode>))]
    ReviewIdentityMode IdentityMode = ReviewIdentityMode.Anonymous);

public sealed record ReviewEdit(int Rating, string? Comment, string RowVersion,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ReviewIdentityMode>))]
    ReviewIdentityMode IdentityMode = ReviewIdentityMode.Anonymous);

public sealed record DeleteReviewRequest(string RowVersion);

[ApiController, ApiVersion("1.0"), Authorize(Policy = "ClientOnly")]
[Route("api/v{version:apiVersion}/client")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(401), ProducesResponseType<ProblemDetails>(404)]
[ProducesResponseType<ProblemDetails>(409), ProducesResponseType<ProblemDetails>(422)]
public sealed class ClientReviewsController(ISender sender) : ControllerBase
{
    [HttpGet("consultation-requests/{consultationId:guid}/review-eligibility")]
    [ProducesResponseType<ReviewEligibility>(200)]
    public async Task<IActionResult> Eligibility(Guid consultationId, CancellationToken ct)
        => (await sender.Send(new GetReviewEligibility(consultationId), ct)).ToIActionResult(ct);

    [HttpPost("consultation-requests/{consultationId:guid}/review")]
    [LegalAgreementEndpoint(LegalAgreementOperation.ProtectedWrite), EnableRateLimiting("review-write")]
    [ProducesResponseType<ClientReview>(201)]
    public async Task<IActionResult> Create(Guid consultationId, ReviewInput body, CancellationToken ct)
    {
        var result = await sender.Send(new CreateReviewCommand(consultationId, body.Rating, body.Comment, body.IdentityMode), ct);
        return result.IsSuccess ? StatusCode(201, result.Value) : result.ToIActionResult(ct);
    }

    [HttpGet("reviews")]
    [ProducesResponseType<PagedResult<ClientReview>>(200)]
    public async Task<IActionResult> List([FromQuery] ReviewPage page, CancellationToken ct)
        => (await sender.Send(new GetMyReviews(page), ct)).ToIActionResult(ct);

    [HttpGet("reviews/{reviewId:guid}")]
    [ProducesResponseType<ClientReview>(200)]
    public async Task<IActionResult> Get(Guid reviewId, CancellationToken ct)
        => (await sender.Send(new GetMyReview(reviewId), ct)).ToIActionResult(ct);

    [HttpPut("reviews/{reviewId:guid}")]
    [LegalAgreementEndpoint(LegalAgreementOperation.ProtectedWrite), EnableRateLimiting("review-write")]
    [ProducesResponseType<ClientReview>(200)]
    public async Task<IActionResult> Edit(Guid reviewId, ReviewEdit body, CancellationToken ct)
        => (await sender.Send(new EditReviewCommand(reviewId, body.Rating, body.Comment, body.IdentityMode, body.RowVersion), ct))
            .ToIActionResult(ct);

    [HttpDelete("reviews/{reviewId:guid}")]
    [ProducesResponseType(204)]
    public async Task<IActionResult> Delete(Guid reviewId, [FromBody] DeleteReviewRequest body, CancellationToken ct)
    {
        var result = await sender.Send(new DeleteReviewCommand(reviewId, body.RowVersion), ct);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(ct);
    }
}
