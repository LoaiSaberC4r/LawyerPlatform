using Asp.Versioning;
using BuildingBlock.Api;
using LawyerPlatform.Api.Contracts.Consultations;
using LawyerPlatform.Api.Contracts.LegalDocuments;
using LawyerPlatform.Api.OpenApi;
using LawyerPlatform.Application.Features.ConsultationRequests.Create;
using LawyerPlatform.Application.Features.ConsultationRequests.CreateGuest;
using LawyerPlatform.Application.Features.ConsultationRequests.PublicTracking;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LawyerPlatform.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[AllowAnonymous]
[Route("api/v{version:apiVersion}/public/consultation-requests")]
public sealed class PublicConsultationRequestsController(ISender sender) : ControllerBase
{
    [HttpPost]
    [LegalAgreementEndpoint(LegalAgreementOperation.ClientOrGuestSubmission)]
    [ProducesResponseType<CreateConsultationRequestResponse>(StatusCodes.Status201Created)]
    [EnableRateLimiting("consultation-guest")]
    public async Task<IActionResult> Create(
        CreateGuestConsultationRequest request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new CreateGuestConsultationRequestCommand(
            request.LawyerId,
            ConsultationTypeContract.Parse(request.ConsultationType),
            request.LegalSpecializationId,
            request.FullName,
            request.PhoneNumber,
            request.Email,
            request.Description,
            request.PreferredAppointmentOnUtc,
            LegalAgreementAcceptanceContract.Map(request.Agreements)), cancellationToken);
        return result.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : result.ToIActionResult(cancellationToken);
    }

    [HttpPost("track")]
    [EnableRateLimiting("consultation-track")]
    public async Task<IActionResult> Track(
        ConsultationTrackingRequest request,
        CancellationToken cancellationToken)
        => (await sender.Send(new TrackConsultationRequestQuery(
            request.ReferenceNumber,
            request.PhoneNumber), cancellationToken)).ToIActionResult(cancellationToken);
}
