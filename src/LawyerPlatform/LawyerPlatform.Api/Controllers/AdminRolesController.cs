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
[Route("api/v{version:apiVersion}/admin/roles")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
public sealed class AdminRolesController(ISender sender) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(AdministrativeRoleDetails), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Create(CreateAdministrativeRoleRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new CreateAdministrativeRoleCommand(
            new AdministrativeRoleIdentity(request.NameAr, request.NameEn, request.DescriptionAr, request.DescriptionEn), request.PermissionIds), cancellationToken);
        return result.IsSuccess ? CreatedAtAction(nameof(Get), new { id = result.Value.Id, version = "1" }, result.Value)
            : result.ToIActionResult(cancellationToken);
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<AdministrativeRoleListItem>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] AdministrativeRoleFilters filters, CancellationToken cancellationToken)
        => (await sender.Send(new ListAdministrativeRolesQuery(filters), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(AdministrativeRoleDetails), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
        => (await sender.Send(new GetAdministrativeRoleQuery(id), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpPut("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Update(Guid id, UpdateAdministrativeRoleRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new UpdateAdministrativeRoleCommand(id,
            new AdministrativeRoleIdentity(request.NameAr, request.NameEn, request.DescriptionAr, request.DescriptionEn), request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPut("{id:guid}/permissions")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ReplacePermissions(Guid id, ReplaceAdministrativeRolePermissionsRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ReplaceAdministrativeRolePermissionsCommand(id, request.PermissionIds, request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("{id:guid}/activate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Activate(Guid id, AdministrativeRoleStatusRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ChangeAdministrativeRoleStatusCommand(id, true, request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("{id:guid}/deactivate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Deactivate(Guid id, AdministrativeRoleStatusRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new ChangeAdministrativeRoleStatusCommand(id, false, request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpGet("{id:guid}/administrators")]
    [ProducesResponseType(typeof(PagedResult<AdministratorSummary>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListAdministrators(Guid id, [FromQuery] string? searchText, [FromQuery] AccountStatus? status,
        CancellationToken cancellationToken, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20)
        => (await sender.Send(new ListAssignedAdministratorsQuery(id,
            new AdministratorFilters(searchText, status, null, pageNumber, pageSize)), cancellationToken)).ToIActionResult(cancellationToken);

}
