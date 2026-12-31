using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Application.Security;
using Asp.Versioning;
using BuildingBlock.Api;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Features.Reviews;
using LawyerPlatform.Domain.Reviews;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

public sealed record ModerateReviewRequest(string RowVersion, string? Reason);

[ApiController, ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/admin/reviews")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(401), ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(409), ProducesResponseType<ProblemDetails>(422)]
public sealed class AdminReviewsController(ISender sender) : ControllerBase
{
    [HttpGet, RequirePermission(Permissions.Reviews.View)]
    [ProducesResponseType<PagedResult<AdminReview>>(200)]
    public async Task<IActionResult> List([FromQuery] ReviewPage page, [FromQuery] AdminReviewFilter filter, CancellationToken ct)
        => (await sender.Send(new ListAdminReviews(page, filter), ct)).ToIActionResult(ct);

    [HttpGet("statistics"), RequirePermission(Permissions.Reviews.View)]
    [ProducesResponseType<AdminReviewStatistics>(200)]
    public async Task<IActionResult> Statistics(CancellationToken ct)
        => (await sender.Send(new GetAdminReviewStatistics(), ct)).ToIActionResult(ct);

    [HttpGet("{reviewId:guid}"), RequirePermission(Permissions.Reviews.View)]
    [ProducesResponseType<AdminReview>(200)]
    public async Task<IActionResult> Get(Guid reviewId, CancellationToken ct)
        => (await sender.Send(new GetAdminReview(reviewId), ct)).ToIActionResult(ct);

    [HttpGet("{reviewId:guid}/reviewer"), RequirePermission(Permissions.Reviews.View)]
    [RequirePermission(Permissions.Reviews.ViewReviewerIdentity)]
    [ProducesResponseType<ReviewerIdentity>(200)]
    public async Task<IActionResult> Reviewer(Guid reviewId, CancellationToken ct)
        => (await sender.Send(new GetReviewerIdentity(reviewId), ct)).ToIActionResult(ct);

    [HttpGet("{reviewId:guid}/history"), RequirePermission(Permissions.Reviews.View)]
    [ProducesResponseType<PagedResult<ReviewRevision>>(200)]
    public async Task<IActionResult> History(Guid reviewId, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => (await sender.Send(new GetReviewHistory(reviewId, new ReviewPage(pageNumber, pageSize)), ct)).ToIActionResult(ct);

    [HttpPost("{reviewId:guid}/approve")]
    [RequirePermission(Permissions.Reviews.View), RequirePermission(Permissions.Reviews.Moderate)]
    [ProducesResponseType<AdminReview>(200)]
    public Task<IActionResult> Approve(Guid reviewId, ModerateReviewRequest body, CancellationToken ct)
        => Moderate(reviewId, ModerationAction.Approve, body, ct);

    [HttpPost("{reviewId:guid}/reject")]
    [RequirePermission(Permissions.Reviews.View), RequirePermission(Permissions.Reviews.Moderate)]
    [ProducesResponseType<AdminReview>(200)]
    public Task<IActionResult> Reject(Guid reviewId, ModerateReviewRequest body, CancellationToken ct)
        => Moderate(reviewId, ModerationAction.Reject, body, ct);

    [HttpPost("{reviewId:guid}/hide")]
    [RequirePermission(Permissions.Reviews.View), RequirePermission(Permissions.Reviews.Moderate)]
    [ProducesResponseType<AdminReview>(200)]
    public Task<IActionResult> Hide(Guid reviewId, ModerateReviewRequest body, CancellationToken ct)
        => Moderate(reviewId, ModerationAction.Hide, body, ct);

    [HttpPost("{reviewId:guid}/restore")]
    [RequirePermission(Permissions.Reviews.View), RequirePermission(Permissions.Reviews.Moderate)]
    [ProducesResponseType<AdminReview>(200)]
    public Task<IActionResult> Restore(Guid reviewId, ModerateReviewRequest body, CancellationToken ct)
        => Moderate(reviewId, ModerationAction.Restore, body, ct);

    [HttpPost("{reviewId:guid}/reconsider")]
    [RequirePermission(Permissions.Reviews.View), RequirePermission(Permissions.Reviews.Moderate)]
    [ProducesResponseType<AdminReview>(200)]
    public Task<IActionResult> Reconsider(Guid reviewId, ModerateReviewRequest body, CancellationToken ct)
        => Moderate(reviewId, ModerationAction.Reconsider, body, ct);

    private async Task<IActionResult> Moderate(Guid id, ModerationAction action, ModerateReviewRequest body, CancellationToken ct)
        => (await sender.Send(new ModerateReviewCommand(id, action, body.Reason, body.RowVersion), ct)).ToIActionResult(ct);
}
