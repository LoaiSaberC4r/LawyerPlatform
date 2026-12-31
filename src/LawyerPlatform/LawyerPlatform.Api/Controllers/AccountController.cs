using Asp.Versioning;
using BuildingBlock.Api;
using LawyerPlatform.Application.Features.AccountLifecycle;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LawyerPlatform.Api.Controllers;

public sealed record ConfirmAccountDeletionRequest(Guid ChallengeId, string Otp);

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/account")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
public sealed class AccountController(ISender sender) : ControllerBase
{
    [HttpGet("lifecycle")]
    [Authorize(Policy = "LifecycleStatus")]
    [ProducesResponseType<AccountLifecycleResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Lifecycle(CancellationToken cancellationToken) =>
        (await sender.Send(new GetAccountLifecycleQuery(), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpPost("deactivate")]
    [Authorize(Policy = "AccountOwner")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> Deactivate(CancellationToken cancellationToken) =>
        ExecuteAsync(new DeactivateAccountCommand(), cancellationToken);

    [HttpPost("reactivate")]
    [Authorize(Policy = "ManagementOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> Reactivate(CancellationToken cancellationToken) =>
        ExecuteAsync(new ReactivateAccountCommand(), cancellationToken);

    [HttpPost("hard-delete/request-otp")]
    [Authorize(Policy = "ManagementOnly")]
    [EnableRateLimiting("deletion-request")]
    [ProducesResponseType<DeletionChallengeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> RequestOtp(CancellationToken cancellationToken) =>
        (await sender.Send(new RequestAccountDeletionOtpCommand(), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpPost("hard-delete/confirm")]
    [Authorize(Policy = "ManagementOnly")]
    [EnableRateLimiting("deletion-confirm")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public Task<IActionResult> Confirm(ConfirmAccountDeletionRequest request, CancellationToken cancellationToken) =>
        ExecuteAsync(new ConfirmAccountDeletionCommand(request.ChallengeId, request.Otp), cancellationToken);

    private async Task<IActionResult> ExecuteAsync(IRequest<BuildingBlock.Domain.Results.Result<bool>> command,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(command, cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }
}
