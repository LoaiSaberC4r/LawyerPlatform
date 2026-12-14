using Asp.Versioning;
using BuildingBlock.Api;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/admin")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
public sealed class AdminModuleDeletionController(ISender sender) : ControllerBase
{
    [HttpGet("governorates/{id:int}/deletion-eligibility")]
    [RequirePermission(Permissions.Governorates.View), RequirePermission(Permissions.Governorates.HardDelete)]
    [ProducesResponseType(typeof(HardDeleteEligibility), StatusCodes.Status200OK)]
    public Task<IActionResult> GetGovernorateEligibility(int id, CancellationToken cancellationToken)
        => EligibilityAsync(new ReferenceTarget(ReferenceKind.Governorate, id), cancellationToken);

    [HttpDelete("governorates/{id:int}/permanent")]
    [RequirePermission(Permissions.Governorates.View), RequirePermission(Permissions.Governorates.HardDelete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> DeleteGovernorate(int id, [FromBody] HardDeleteRequest request,
        CancellationToken cancellationToken) => DeleteAsync(new ReferenceTarget(ReferenceKind.Governorate, id), request, cancellationToken);

    [HttpGet("cities/{id:int}/deletion-eligibility")]
    [RequirePermission(Permissions.Cities.View), RequirePermission(Permissions.Cities.HardDelete)]
    [ProducesResponseType(typeof(HardDeleteEligibility), StatusCodes.Status200OK)]
    public Task<IActionResult> GetCityEligibility(int id, CancellationToken cancellationToken)
        => EligibilityAsync(new ReferenceTarget(ReferenceKind.City, id), cancellationToken);

    [HttpDelete("cities/{id:int}/permanent")]
    [RequirePermission(Permissions.Cities.View), RequirePermission(Permissions.Cities.HardDelete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> DeleteCity(int id, [FromBody] HardDeleteRequest request,
        CancellationToken cancellationToken) => DeleteAsync(new ReferenceTarget(ReferenceKind.City, id), request, cancellationToken);

    [HttpGet("areas/{id:int}/deletion-eligibility")]
    [RequirePermission(Permissions.Areas.View), RequirePermission(Permissions.Areas.HardDelete)]
    [ProducesResponseType(typeof(HardDeleteEligibility), StatusCodes.Status200OK)]
    public Task<IActionResult> GetAreaEligibility(int id, CancellationToken cancellationToken)
        => EligibilityAsync(new ReferenceTarget(ReferenceKind.Area, id), cancellationToken);

    [HttpDelete("areas/{id:int}/permanent")]
    [RequirePermission(Permissions.Areas.View), RequirePermission(Permissions.Areas.HardDelete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> DeleteArea(int id, [FromBody] HardDeleteRequest request,
        CancellationToken cancellationToken) => DeleteAsync(new ReferenceTarget(ReferenceKind.Area, id), request, cancellationToken);

    [HttpGet("legal-specializations/{id:int}/deletion-eligibility")]
    [RequirePermission(Permissions.LegalSpecializations.View), RequirePermission(Permissions.LegalSpecializations.HardDelete)]
    [ProducesResponseType(typeof(HardDeleteEligibility), StatusCodes.Status200OK)]
    public Task<IActionResult> GetLegalSpecializationEligibility(int id, CancellationToken cancellationToken)
        => EligibilityAsync(new ReferenceTarget(ReferenceKind.LegalSpecialization, id), cancellationToken);

    [HttpDelete("legal-specializations/{id:int}/permanent")]
    [RequirePermission(Permissions.LegalSpecializations.View), RequirePermission(Permissions.LegalSpecializations.HardDelete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> DeleteLegalSpecialization(int id, [FromBody] HardDeleteRequest request,
        CancellationToken cancellationToken) => DeleteAsync(new ReferenceTarget(ReferenceKind.LegalSpecialization, id), request, cancellationToken);

    [HttpGet("legal-documents/{documentType}/versions/{versionId:guid}/deletion-eligibility")]
    [RequirePermission(Permissions.LegalDocuments.View), RequirePermission(Permissions.LegalDocuments.HardDeleteDraft)]
    [ProducesResponseType(typeof(HardDeleteEligibility), StatusCodes.Status200OK)]
    public Task<IActionResult> GetDraftEligibility(string documentType, Guid versionId, CancellationToken cancellationToken)
        => EligibilityAsync(new DraftTarget(documentType, versionId), cancellationToken);

    [HttpDelete("legal-documents/{documentType}/versions/{versionId:guid}/permanent")]
    [RequirePermission(Permissions.LegalDocuments.View), RequirePermission(Permissions.LegalDocuments.HardDeleteDraft)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> DeleteDraft(string documentType, Guid versionId, [FromBody] HardDeleteRequest request,
        CancellationToken cancellationToken) => DeleteAsync(new DraftTarget(documentType, versionId), request, cancellationToken);

    [HttpGet("contact-inquiries/{id:guid}/deletion-eligibility")]
    [RequirePermission(Permissions.ContactInquiries.View), RequirePermission(Permissions.ContactInquiries.HardDelete)]
    [ProducesResponseType(typeof(HardDeleteEligibility), StatusCodes.Status200OK)]
    public Task<IActionResult> GetInquiryEligibility(Guid id, CancellationToken cancellationToken)
        => EligibilityAsync(new InquiryTarget(id), cancellationToken);

    [HttpDelete("contact-inquiries/{id:guid}/permanent")]
    [RequirePermission(Permissions.ContactInquiries.View), RequirePermission(Permissions.ContactInquiries.HardDelete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> DeleteInquiry(Guid id, [FromBody] HardDeleteRequest request,
        CancellationToken cancellationToken) => DeleteAsync(new InquiryTarget(id), request, cancellationToken);

    [HttpGet("legal-documents/{documentType}/versions/deleted")]
    [RequirePermission(Permissions.LegalDocuments.View), RequirePermission(Permissions.LegalDocuments.HardDeleteDraft)]
    [ProducesResponseType(typeof(PagedResult<DeletedDraft>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListDeletedDrafts(string documentType, [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
        => (await sender.Send(new ListDeletedDraftsQuery(documentType, pageNumber, pageSize), cancellationToken))
            .ToIActionResult(cancellationToken);

    private async Task<IActionResult> EligibilityAsync(DelegatedTarget target, CancellationToken ct)
        => (await sender.Send(new GetModuleEligibilityQuery(target), ct)).ToIActionResult(ct);

    private async Task<IActionResult> DeleteAsync(DelegatedTarget target, HardDeleteRequest request, CancellationToken ct)
    {
        var result = await sender.Send(new DeleteModuleRecordCommand(target, request), ct);
        return result.IsSuccess ? NoContent() : result.ToIActionResult(ct);
    }
}
