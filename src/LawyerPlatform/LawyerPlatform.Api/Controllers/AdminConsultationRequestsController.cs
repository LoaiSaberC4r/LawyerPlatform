using LawyerPlatform.Application.Features.BusinessExports;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Application.Security;
using Asp.Versioning;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using BuildingBlock.Api;
using LawyerPlatform.Api.Contracts.Consultations;
using LawyerPlatform.Application.Features.ConsultationRequests.Admin.GetRequest;
using LawyerPlatform.Application.Features.ConsultationRequests.Admin.GetRequests;
using LawyerPlatform.Application.Features.ConsultationRequests.Admin.UpdateStatus;
using LawyerPlatform.Domain.Consultations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/admin/consultation-requests")]
public sealed class AdminConsultationRequestsController(ISender sender) : ControllerBase
{
    [HttpGet("export")]
    [RequirePermission(Permissions.Consultations.View)]
    [RequirePermission(Permissions.Consultations.Export)]
    [BusinessExportEndpoint(typeof(ConsultationExportFilters))]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK,
        BusinessExportFile.ExcelContentType, "text/csv")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> Export([FromQuery(Name = "")] ConsultationExportFilters filters, CancellationToken cancellationToken)
        => BusinessExportEndpointAttribute.Download(this,
            await sender.Send(new ExportConsultationsQuery(filters), cancellationToken), cancellationToken);

    [HttpGet]
    [RequirePermission(Permissions.Consultations.View)]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? searchText,
        [FromQuery] ConsultationRequestStatus? status,
        [FromQuery] Guid? lawyerId,
        [FromQuery] Guid? clientProfileId,
        [FromQuery] string? requesterType,
        [FromQuery] DateTime? createdFromUtc,
        [FromQuery] DateTime? createdToUtc,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => (await sender.Send(new GetAdminConsultationRequestsQuery(
            searchText, status, lawyerId, clientProfileId, requesterType,
            createdFromUtc, createdToUtc, pageNumber, pageSize), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpGet("{requestId:guid}/agreement-acceptances")]
    [RequirePermission(Permissions.Consultations.View)]
    [RequirePermission(Permissions.AgreementAcceptances.View)]
    [LegalAgreementEndpoint(LegalAgreementOperation.Read)]
    [ProducesResponseType<AdminGuestAgreementAcceptances>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAgreementAcceptances(Guid requestId,
        CancellationToken cancellationToken = default) =>
        (await sender.Send(new GetGuestAgreementAcceptancesQuery(requestId), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpGet("{requestId:guid}")]
    [RequirePermission(Permissions.Consultations.View)]
    public async Task<IActionResult> GetById(Guid requestId, CancellationToken cancellationToken)
        => (await sender.Send(new GetAdminConsultationRequestQuery(requestId), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPut("{requestId:guid}/status")]
    [RequirePermission(Permissions.Consultations.UpdateStatus)]
    public async Task<IActionResult> UpdateStatus(
        Guid requestId,
        UpdateConsultationStatusRequest request,
        CancellationToken cancellationToken)
        => (await sender.Send(new UpdateAdminConsultationStatusCommand(
            requestId, request.Status, request.Reason, request.RowVersion), cancellationToken))
            .ToIActionResult(cancellationToken);
}
