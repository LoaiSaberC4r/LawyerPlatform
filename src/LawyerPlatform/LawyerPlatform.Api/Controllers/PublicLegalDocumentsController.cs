using System.Globalization;
using Asp.Versioning;
using BuildingBlock.Api;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Application.Features.PublicLegalDocuments;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController, ApiVersion("1.0"), LegalDocumentsEndpoint(IsPublic = true)]
[AllowAnonymous]
[Route("api/v{version:apiVersion}/public/legal-documents")]
public sealed class PublicLegalDocumentsController(ISender sender) : ControllerBase
{
    [AllowPasswordChangeRequired]
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<PublishedLegalDocumentSummaryResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
        => (await sender.Send(new GetPublishedLegalDocumentsQuery(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName),
            cancellationToken)).ToIActionResult(cancellationToken);

    [AllowPasswordChangeRequired]
    [HttpGet("{documentType}")]
    [ProducesResponseType<PublishedLegalDocumentResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCurrent(string documentType, CancellationToken cancellationToken)
        => (await sender.Send(new GetPublishedLegalDocumentQuery(documentType,
            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName), cancellationToken)).ToIActionResult(cancellationToken);
}
