using LawyerPlatform.Application.Features.BusinessExports;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Application.Security;
using System.Globalization;
using Asp.Versioning;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using BuildingBlock.Api;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Api.Contracts.Lawyers;
using LawyerPlatform.Api.Middleware;
using LawyerPlatform.Application.Features.AdminLawyers.ApproveLawyer;
using LawyerPlatform.Application.Features.AdminLawyers.Common;
using LawyerPlatform.Application.Features.AdminLawyers.GetDocumentVerificationHistory;
using LawyerPlatform.Application.Features.AdminLawyers.GetLawyerDetails;
using LawyerPlatform.Application.Features.AdminLawyers.GetLawyerDocumentContent;
using LawyerPlatform.Application.Features.AdminLawyers.GetLawyerProfileImage;
using LawyerPlatform.Application.Features.AdminLawyers.GetLawyers;
using LawyerPlatform.Application.Features.AdminLawyers.ReactivateLawyer;
using LawyerPlatform.Application.Features.AdminLawyers.RejectDocument;
using LawyerPlatform.Application.Features.AdminLawyers.RejectLawyer;
using LawyerPlatform.Application.Features.AdminLawyers.RequestLawyerChanges;
using LawyerPlatform.Application.Features.AdminLawyers.SuspendLawyer;
using LawyerPlatform.Application.Features.AdminLawyers.VerifyDocument;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Application.Features.AccountLifecycle;
using LawyerPlatform.Domain.Accounts;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/admin/lawyers")]
public sealed class AdminLawyersController(ISender sender) : ControllerBase
{
    [HttpGet("export")]
    [RequirePermission(Permissions.Lawyers.View)]
    [RequirePermission(Permissions.Lawyers.Export)]
    [BusinessExportEndpoint(typeof(LawyerExportFilters))]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK,
        BusinessExportFile.ExcelContentType, "text/csv")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<IActionResult> Export([FromQuery(Name = "")] LawyerExportFilters filters, CancellationToken cancellationToken)
        => BusinessExportEndpointAttribute.Download(this,
            await sender.Send(new ExportLawyersQuery(filters), cancellationToken), cancellationToken);

    [HttpGet]
    [RequirePermission(Permissions.Lawyers.View)]
    public async Task<IActionResult> GetLawyers(
        [FromQuery] string? searchText,
        [FromQuery] LawyerApprovalStatus? approvalStatus,
        [FromQuery] int? governorateId,
        [FromQuery] int? specializationId,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => (await sender.Send(new GetLawyersQuery(
            searchText,
            approvalStatus,
            governorateId,
            specializationId,
            pageNumber,
            pageSize), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpGet("{lawyerId:guid}/agreement-acceptances")]
    [RequirePermission(Permissions.Lawyers.View)]
    [RequirePermission(Permissions.AgreementAcceptances.View)]
    [LegalAgreementEndpoint(LegalAgreementOperation.Read)]
    [ProducesResponseType<AdminAccountAgreementAcceptances>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAgreementAcceptances(Guid lawyerId,
        [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        (await sender.Send(new GetLawyerAgreementAcceptancesQuery(lawyerId,
            CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, pageNumber, pageSize), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpGet("{lawyerId:guid}")]
    [RequirePermission(Permissions.Lawyers.View)]
    [PrivateLawyerDocumentResponse]
    [ProducesResponseType<AdminLawyerDetailsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetLawyer(Guid lawyerId, CancellationToken cancellationToken)
        => (await sender.Send(new GetLawyerDetailsQuery(lawyerId), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpGet("{lawyerId:guid}/profile-image")]
    [RequirePermission(Permissions.Lawyers.View)]
    public async Task<IActionResult> GetProfileImage(Guid lawyerId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetLawyerProfileImageQuery(lawyerId), cancellationToken);
        return result.IsSuccess
            ? File(result.Value.Content, result.Value.ContentType, result.Value.FileName, enableRangeProcessing: true)
            : result.ToIActionResult(cancellationToken);
    }

    [HttpGet("{lawyerId:guid}/documents/{documentId:guid}/content")]
    [RequirePermission(Permissions.Lawyers.ViewDocuments)]
    [PrivateLawyerDocumentResponse]
    public async Task<IActionResult> GetDocumentContent(
        Guid lawyerId,
        Guid documentId,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new GetLawyerDocumentContentQuery(lawyerId, documentId), cancellationToken);
        return result.IsSuccess
            ? File(result.Value.Content, result.Value.ContentType, result.Value.FileName, enableRangeProcessing: true)
            : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("{lawyerId:guid}/documents/{documentId:guid}/verify")]
    [RequirePermission(Permissions.Lawyers.View)]
    [RequirePermission(Permissions.Lawyers.ViewDocuments)]
    [RequirePermission(Permissions.Lawyers.VerifyDocuments)]
    [PrivateLawyerDocumentResponse]
    [EndpointDescription("Verify an available private document using its eight-byte Base64 row version. Requires Lawyers.View, Lawyers.ViewDocuments and Lawyers.VerifyDocuments.")]
    [ProducesResponseType<LawyerDocumentReviewResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> VerifyDocument(
        Guid lawyerId, Guid documentId, VerifyLawyerDocumentRequest request, CancellationToken cancellationToken)
        => (await sender.Send(new VerifyLawyerDocumentCommand(lawyerId, documentId, request.RowVersion), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPost("{lawyerId:guid}/documents/{documentId:guid}/reject")]
    [RequirePermission(Permissions.Lawyers.View)]
    [RequirePermission(Permissions.Lawyers.ViewDocuments)]
    [RequirePermission(Permissions.Lawyers.RejectDocuments)]
    [PrivateLawyerDocumentResponse]
    [EndpointDescription("Reject a private document with a nonblank reason and its eight-byte Base64 row version. Requires Lawyers.View, Lawyers.ViewDocuments and Lawyers.RejectDocuments.")]
    [ProducesResponseType<LawyerDocumentReviewResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> RejectDocument(
        Guid lawyerId, Guid documentId, RejectLawyerDocumentRequest request, CancellationToken cancellationToken)
        => (await sender.Send(new RejectLawyerDocumentCommand(lawyerId, documentId, request.Reason, request.RowVersion), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpGet("{lawyerId:guid}/documents/verification-history")]
    [RequirePermission(Permissions.Lawyers.View)]
    [RequirePermission(Permissions.Lawyers.ViewDocuments)]
    [PrivateLawyerDocumentResponse]
    [EndpointDescription("Read paginated review evidence, including evidence from soft-deleted documents. Requires Lawyers.View and Lawyers.ViewDocuments.")]
    [ProducesResponseType<PagedResult<LawyerDocumentVerificationHistoryItem>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> GetDocumentVerificationHistory(
        Guid lawyerId, [FromQuery] Guid? documentId, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => (await sender.Send(new GetLawyerDocumentVerificationHistoryQuery(lawyerId, documentId, pageNumber, pageSize), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPost("{lawyerId:guid}/approve")]
    [RequirePermission(Permissions.Lawyers.Approve)]
    [ProducesResponseType<AdminLawyerDecisionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Approve(
        Guid lawyerId,
        LawyerDecisionRequest request,
        CancellationToken cancellationToken)
        => (await sender.Send(new ApproveLawyerCommand(lawyerId, request.RowVersion), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPost("{lawyerId:guid}/reject")]
    [RequirePermission(Permissions.Lawyers.Reject)]
    public async Task<IActionResult> Reject(
        Guid lawyerId,
        RejectLawyerRequest request,
        CancellationToken cancellationToken)
        => (await sender.Send(new RejectLawyerCommand(lawyerId, request.Reason, request.RowVersion), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPost("{lawyerId:guid}/request-changes")]
    [RequirePermission(Permissions.Lawyers.RequestChanges)]
    public async Task<IActionResult> RequestChanges(
        Guid lawyerId,
        RequestLawyerChangesRequest request,
        CancellationToken cancellationToken)
        => (await sender.Send(new RequestLawyerChangesCommand(
            lawyerId,
            request.Explanation,
            request.RowVersion), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpPost("{lawyerId:guid}/deactivate")]
    [Authorize(Policy = "SuperAdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Deactivate(Guid lawyerId, LawyerDecisionRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new AdminDeactivateAccountCommand(AccountRole.Lawyer, lawyerId,
            request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("{lawyerId:guid}/reactivate-account")]
    [RequirePermission(Permissions.Lawyers.Reactivate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ReactivateAccount(Guid lawyerId, LawyerDecisionRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new AdminReactivateLawyerAccountCommand(lawyerId, request.RowVersion), cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("{lawyerId:guid}/suspend")]
    [RequirePermission(Permissions.Lawyers.Suspend)]
    public async Task<IActionResult> Suspend(
        Guid lawyerId,
        SuspendLawyerRequest request,
        CancellationToken cancellationToken)
        => (await sender.Send(new SuspendLawyerCommand(lawyerId, request.Reason, request.RowVersion), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPost("{lawyerId:guid}/reactivate")]
    [RequirePermission(Permissions.Lawyers.Reactivate)]
    public async Task<IActionResult> Reactivate(
        Guid lawyerId,
        LawyerDecisionRequest request,
        CancellationToken cancellationToken)
        => (await sender.Send(new ReactivateLawyerCommand(lawyerId, request.RowVersion), cancellationToken))
            .ToIActionResult(cancellationToken);
}
