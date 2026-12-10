using System.Globalization;
using Asp.Versioning;
using BuildingBlock.Api;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Api.Contracts.LegalDocuments;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController, ApiVersion("1.0")]
[Authorize(Policy = "LegalAgreementAccount")]
[Route("api/v{version:apiVersion}/me/legal-agreements")]
public sealed class MyLegalAgreementsController(ISender sender) : ControllerBase
{
    [HttpGet]
    [LegalAgreementEndpoint(LegalAgreementOperation.Read)]
    [ProducesResponseType<LegalAgreementStatus>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStatus(CancellationToken cancellationToken) =>
        (await sender.Send(new GetMyLegalAgreementsQuery(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),
            cancellationToken)).ToIActionResult(cancellationToken);

    [HttpGet("history")]
    [LegalAgreementEndpoint(LegalAgreementOperation.Read)]
    [ProducesResponseType<PagedResult<LegalAgreementHistoryItem>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHistory([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        (await sender.Send(new GetMyLegalAgreementHistoryQuery(pageNumber, pageSize), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPost("accept")]
    [LegalAgreementEndpoint(LegalAgreementOperation.Accept)]
    [ProducesResponseType<LegalAgreementStatus>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Accept(AcceptCurrentLegalAgreementsRequest request, CancellationToken cancellationToken) =>
        (await sender.Send(new AcceptCurrentLegalAgreementsCommand(LegalAgreementAcceptanceContract.Map(request.Agreements),
            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName), cancellationToken)).ToIActionResult(cancellationToken);
}
