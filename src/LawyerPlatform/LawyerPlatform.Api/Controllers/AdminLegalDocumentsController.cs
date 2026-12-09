using Asp.Versioning;
using BuildingBlock.Api;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Api.Contracts.LegalDocuments;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Application.Features.AdminLegalDocuments;
using LawyerPlatform.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace LawyerPlatform.Api.Controllers;

[ApiController, ApiVersion("1.0"), LegalDocumentsEndpoint]
[Route("api/v{version:apiVersion}/admin/legal-documents")]
public sealed class AdminLegalDocumentsController(ISender sender) : ControllerBase
{
    // Two 100,000-character fields escaped as JSON can require 1.2 MB plus the other fields.
    private const int MaximumRequestBytes = 1_250_000;

    [HttpGet]
    [RequirePermission(Permissions.LegalDocuments.View)]
    [ProducesResponseType<IReadOnlyList<AdminLegalDocumentSummaryResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
        => (await sender.Send(new GetAdminLegalDocumentsQuery(), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpGet("{documentType}/versions")]
    [RequirePermission(Permissions.LegalDocuments.View)]
    [ProducesResponseType<PagedResult<LegalDocumentVersionSummaryResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHistory(string documentType, [FromQuery] string? status, [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var filter = Request.Query["status"].Count switch
        {
            0 => null,
            1 => status ?? "",
            _ => ""
        };
        return (await sender.Send(new GetAdminLegalDocumentVersionsQuery(documentType, filter, pageNumber, pageSize),
            cancellationToken)).ToIActionResult(cancellationToken);
    }

    [HttpGet("{documentType}/versions/{versionId}")]
    [RequirePermission(Permissions.LegalDocuments.View)]
    [ProducesResponseType<AdminLegalDocumentVersionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetVersion(string documentType, Guid versionId, CancellationToken cancellationToken)
        => (await sender.Send(new GetAdminLegalDocumentVersionQuery(documentType, versionId), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPost("{documentType}/versions")]
    [RequirePermission(Permissions.LegalDocuments.View), RequirePermission(Permissions.LegalDocuments.Create)]
    [RequestSizeLimit(MaximumRequestBytes)]
    [ProducesResponseType<AdminLegalDocumentVersionResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(string documentType,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CreateLegalDocumentVersionRequest? body,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new CreateLegalDocumentVersionCommand(documentType, body?.SourceVersionId),
            cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetVersion),
                new { version = "1", documentType = result.Value.DocumentType, versionId = result.Value.VersionId },
                result.Value)
            : result.ToIActionResult(cancellationToken);
    }

    [HttpPut("{documentType}/versions/{versionId}")]
    [RequirePermission(Permissions.LegalDocuments.View), RequirePermission(Permissions.LegalDocuments.Update)]
    [RequestSizeLimit(MaximumRequestBytes)]
    [ProducesResponseType<AdminLegalDocumentVersionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(string documentType, Guid versionId,
        UpdateLegalDocumentDraftRequest body, CancellationToken cancellationToken)
        => (await sender.Send(new UpdateLegalDocumentDraftCommand(documentType, versionId, body.RowVersion,
            body.TitleAr, body.TitleEn, body.ContentAr, body.ContentEn, body.ChangeSummary), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPost("{documentType}/versions/{versionId}/publish")]
    [RequirePermission(Permissions.LegalDocuments.View), RequirePermission(Permissions.LegalDocuments.Publish)]
    [RequestSizeLimit(MaximumRequestBytes)]
    [ProducesResponseType<AdminLegalDocumentVersionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Publish(string documentType, Guid versionId,
        PublishLegalDocumentVersionRequest body, CancellationToken cancellationToken)
        => (await sender.Send(new PublishLegalDocumentVersionCommand(documentType, versionId, body.RowVersion),
            cancellationToken)).ToIActionResult(cancellationToken);

    [HttpPost("{documentType}/versions/{versionId}/deactivate")]
    [RequirePermission(Permissions.LegalDocuments.View), RequirePermission(Permissions.LegalDocuments.Deactivate)]
    [RequestSizeLimit(MaximumRequestBytes)]
    [ProducesResponseType<AdminLegalDocumentVersionResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Deactivate(string documentType, Guid versionId,
        DeactivateLegalDocumentVersionRequest body, CancellationToken cancellationToken)
        => (await sender.Send(new DeactivateLegalDocumentVersionCommand(documentType, versionId,
            body.RowVersion, body.Reason), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpDelete("{documentType}/versions/{versionId}")]
    [RequirePermission(Permissions.LegalDocuments.View), RequirePermission(Permissions.LegalDocuments.DeleteDraft)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(string documentType, Guid versionId,
        [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken cancellationToken)
    {
        var token = Request.Headers.IfMatch.Count == 1 ? ifMatch : null;
        var result = await sender.Send(new DeleteLegalDocumentDraftCommand(documentType, versionId, token),
            cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }
}
