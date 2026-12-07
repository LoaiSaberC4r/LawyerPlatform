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
[Route("api/v{version:apiVersion}/admin/audit-logs")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
public sealed class AdminAuditLogsController(ISender sender) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<AdministrativeAuditSummary>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] AuditFilters filters, CancellationToken cancellationToken)
        => (await sender.Send(new ListAdministrativeAuditQuery(filters), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(AdministrativeAuditDetails), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
        => (await sender.Send(new GetAdministrativeAuditQuery(id), cancellationToken)).ToIActionResult(cancellationToken);

}
