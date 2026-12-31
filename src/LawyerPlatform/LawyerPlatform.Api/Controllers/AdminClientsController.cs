using LawyerPlatform.Application.Features.BusinessExports;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Application.Security;
using System.Globalization;
using Asp.Versioning;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using BuildingBlock.Api;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Api.Contracts.Clients;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Application.Features.AdminClients.Common;
using LawyerPlatform.Application.Features.AdminClients.GetClient;
using LawyerPlatform.Application.Features.AdminClients.GetClients;
using LawyerPlatform.Application.Features.AdminClients.ReactivateClient;
using LawyerPlatform.Application.Features.AdminClients.SuspendClient;
using LawyerPlatform.Application.Features.AccountLifecycle;
using LawyerPlatform.Domain.Accounts;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/admin/clients")]
public sealed class AdminClientsController(ISender sender) : ControllerBase
{
    [HttpGet("export")]
    [RequirePermission(Permissions.Clients.View)]
    [RequirePermission(Permissions.Clients.Export)]
    [BusinessExportEndpoint(typeof(ClientExportFilters))]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK,
        BusinessExportFile.ExcelContentType, "text/csv")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> Export([FromQuery(Name = "")] ClientExportFilters filters, CancellationToken cancellationToken)
        => BusinessExportEndpointAttribute.Download(this,
            await sender.Send(new ExportClientsQuery(filters), cancellationToken), cancellationToken);

    [HttpGet]
    [RequirePermission(Permissions.Clients.View)]
    [ProducesResponseType(typeof(PagedResult<AdminClientListItemResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetClients(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => (await sender.Send(
            new GetAdminClientsQuery(pageNumber, pageSize),
            cancellationToken)).ToIActionResult(cancellationToken);

    [HttpGet("{clientId:guid}/agreement-acceptances")]
    [RequirePermission(Permissions.Clients.View)]
    [RequirePermission(Permissions.AgreementAcceptances.View)]
    [LegalAgreementEndpoint(LegalAgreementOperation.Read)]
    [ProducesResponseType<AdminAccountAgreementAcceptances>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAgreementAcceptances(Guid clientId,
        [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        (await sender.Send(new GetClientAgreementAcceptancesQuery(clientId,
            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, pageNumber, pageSize), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpGet("{clientId:guid}")]
    [RequirePermission(Permissions.Clients.View)]
    [ProducesResponseType(typeof(AdminClientDetailsResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetClient(
        [FromRoute, OpenApiParameterDescription("ClientProfile.Id (not UserAccount.Id).")] Guid clientId,
        CancellationToken cancellationToken)
        => (await sender.Send(new GetAdminClientQuery(clientId), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPost("{clientId:guid}/deactivate")]
    [Authorize(Policy = "SuperAdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Deactivate(Guid clientId, ChangeClientAccountStatusRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new AdminDeactivateAccountCommand(AccountRole.Client, clientId,
            request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("{clientId:guid}/suspend")]
    [RequirePermission(Permissions.Clients.Suspend)]
    [ProducesResponseType(typeof(AdminClientLifecycleResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Suspend(
        [FromRoute, OpenApiParameterDescription("ClientProfile.Id (not UserAccount.Id).")] Guid clientId,
        ChangeClientAccountStatusRequest request,
        CancellationToken cancellationToken)
        => (await sender.Send(
            new SuspendClientCommand(clientId, request.RowVersion),
            cancellationToken)).ToIActionResult(cancellationToken);

    [HttpPost("{clientId:guid}/reactivate")]
    [RequirePermission(Permissions.Clients.Reactivate)]
    [ProducesResponseType(typeof(AdminClientLifecycleResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reactivate(
        [FromRoute, OpenApiParameterDescription("ClientProfile.Id (not UserAccount.Id).")] Guid clientId,
        ChangeClientAccountStatusRequest request,
        CancellationToken cancellationToken)
        => (await sender.Send(
            new ReactivateClientCommand(clientId, request.RowVersion),
            cancellationToken)).ToIActionResult(cancellationToken);
}
