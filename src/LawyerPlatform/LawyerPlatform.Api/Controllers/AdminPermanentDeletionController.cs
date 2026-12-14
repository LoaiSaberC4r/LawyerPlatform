using Asp.Versioning;
using BuildingBlock.Api;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Features.Administration;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Authorize(Policy = "SuperAdminOnly")]
[Route("api/v{version:apiVersion}/admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
public sealed class AdminPermanentDeletionController(ISender sender) : ControllerBase
{
    [HttpGet("clients/{clientId:guid}/deletion-eligibility")]
    [ProducesResponseType(typeof(HardDeleteEligibility), StatusCodes.Status200OK)]
    public Task<IActionResult> GetClientEligibility(Guid clientId, CancellationToken cancellationToken)
        => EligibilityAsync(HardDeleteTarget.Client, clientId, cancellationToken);

    [HttpDelete("clients/{clientId:guid}/permanent")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<IActionResult> DeleteClient(Guid clientId, [FromBody] HardDeleteRequest request,
        CancellationToken cancellationToken)
        => DeleteAsync(HardDeleteTarget.Client, clientId, request, cancellationToken);

    [HttpGet("lawyers/{lawyerId:guid}/deletion-eligibility")]
    [ProducesResponseType(typeof(HardDeleteEligibility), StatusCodes.Status200OK)]
    public Task<IActionResult> GetLawyerEligibility(Guid lawyerId, CancellationToken cancellationToken)
        => EligibilityAsync(HardDeleteTarget.Lawyer, lawyerId, cancellationToken);

    [HttpDelete("lawyers/{lawyerId:guid}/permanent")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<IActionResult> DeleteLawyer(Guid lawyerId, [FromBody] HardDeleteRequest request,
        CancellationToken cancellationToken)
        => DeleteAsync(HardDeleteTarget.Lawyer, lawyerId, request, cancellationToken);

    [HttpGet("administrators/{id:guid}/deletion-eligibility")]
    [ProducesResponseType(typeof(HardDeleteEligibility), StatusCodes.Status200OK)]
    public Task<IActionResult> GetAdministratorEligibility(Guid id, CancellationToken cancellationToken)
        => EligibilityAsync(HardDeleteTarget.Administrator, id, cancellationToken);

    [HttpDelete("administrators/{id:guid}/permanent")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<IActionResult> DeleteAdministrator(Guid id, [FromBody] HardDeleteRequest request,
        CancellationToken cancellationToken)
        => DeleteAsync(HardDeleteTarget.Administrator, id, request, cancellationToken);

    [HttpGet("roles/{id:guid}/deletion-eligibility")]
    [ProducesResponseType(typeof(HardDeleteEligibility), StatusCodes.Status200OK)]
    public Task<IActionResult> GetAdministrativeRoleEligibility(Guid id, CancellationToken cancellationToken)
        => EligibilityAsync(HardDeleteTarget.AdministrativeRole, id, cancellationToken);

    [HttpDelete("roles/{id:guid}/permanent")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<IActionResult> DeleteAdministrativeRole(Guid id, [FromBody] HardDeleteRequest request,
        CancellationToken cancellationToken)
        => DeleteAsync(HardDeleteTarget.AdministrativeRole, id, request, cancellationToken);

    [HttpGet("lawyers/{lawyerId:guid}/documents/deleted")]
    [ProducesResponseType(typeof(PagedResult<DeletedLawyerDocument>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListDeletedDocuments(Guid lawyerId, [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
        => (await sender.Send(new ListDeletedLawyerDocumentsQuery(lawyerId, pageNumber, pageSize), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpGet("lawyers/{lawyerId:guid}/documents/{documentId:guid}/deletion-eligibility")]
    [ProducesResponseType(typeof(HardDeleteEligibility), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetDocumentEligibility(Guid lawyerId, Guid documentId, CancellationToken cancellationToken)
        => (await sender.Send(new GetLawyerDocumentEligibilityQuery(new(lawyerId, documentId)), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpDelete("lawyers/{lawyerId:guid}/documents/{documentId:guid}/permanent")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> DeleteDocument(Guid lawyerId, Guid documentId, [FromBody] HardDeleteRequest request,
        CancellationToken cancellationToken)
    {
        var command = new HardDeleteLawyerDocumentCommand(new(lawyerId, documentId), request);
        var result = await sender.Send(command, cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    private async Task<IActionResult> EligibilityAsync(HardDeleteTarget target, Guid id, CancellationToken cancellationToken)
        => (await sender.Send(new GetDeletionEligibilityQuery(target, id), cancellationToken)).ToIActionResult(cancellationToken);

    private async Task<IActionResult> DeleteAsync(HardDeleteTarget target, Guid id, HardDeleteRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new HardDeleteCommand(target, id, request), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }
}
