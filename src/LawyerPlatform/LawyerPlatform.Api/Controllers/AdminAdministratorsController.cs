using Asp.Versioning;
using BuildingBlock.Api;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Api.Contracts.Administration;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Domain.Accounts;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Authorize(Policy = "SuperAdminOnly")]
[Route("api/v{version:apiVersion}/admin/administrators")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
public sealed class AdminAdministratorsController(ISender sender) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(AdministratorDetails), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Create(CreateAdministratorRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new CreateAdministratorCommand(
            new AdministratorIdentity(request.FullName, request.UserName, request.Email, request.PhoneNumber),
            request.InitialPassword, request.ConfirmPassword, request.RoleIds), cancellationToken);
        return result.IsSuccess ? CreatedAtAction(nameof(Get), new { id = result.Value.Id, version = "1" }, result.Value)
            : result.ToIActionResult(cancellationToken);
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<AdministratorSummary>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] AdministratorFilters filters, CancellationToken cancellationToken)
        => (await sender.Send(new ListAdministratorsQuery(filters), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(AdministratorDetails), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
        => (await sender.Send(new GetAdministratorQuery(id), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpPut("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Update(Guid id, UpdateAdministratorRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new UpdateAdministratorCommand(id,
            new AdministratorIdentity(request.FullName, request.UserName, request.Email, request.PhoneNumber), request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPut("{id:guid}/roles")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ReplaceRoles(Guid id, ReplaceAdministratorRolesRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ReplaceAdministratorRolesCommand(id, request.RoleIds, request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("{id:guid}/activate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Activate(Guid id, AdministratorStatusRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ChangeAdministratorStatusCommand(id, AdministratorStatusOperation.Activate, request.Reason, request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("{id:guid}/deactivate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Deactivate(Guid id, AdministratorStatusRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ChangeAdministratorStatusCommand(id, AdministratorStatusOperation.Deactivate, request.Reason, request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("{id:guid}/suspend")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Suspend(Guid id, AdministratorStatusRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ChangeAdministratorStatusCommand(id, AdministratorStatusOperation.Suspend, request.Reason, request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("{id:guid}/reactivate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Reactivate(Guid id, AdministratorStatusRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ChangeAdministratorStatusCommand(id, AdministratorStatusOperation.Reactivate, request.Reason, request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("{id:guid}/reset-password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ResetPassword(Guid id, ResetAdministratorPasswordRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ResetAdministratorPasswordCommand(id,
            request.InitialPassword, request.ConfirmPassword, request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("{id:guid}/revoke-sessions")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> RevokeSessions(Guid id, AdministratorStatusRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new RevokeAdministratorSessionsCommand(id, request.Reason, request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

}
