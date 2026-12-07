using LawyerPlatform.Api.Authorization;
using LawyerPlatform.Application.Security;
using Asp.Versioning;
using BuildingBlock.Api;
using LawyerPlatform.Api.Contracts.ReferenceData;
using LawyerPlatform.Application.Features.AdminLocations.Cities;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LawyerPlatform.Api.Controllers;

[ApiController, ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/admin/cities")]
public sealed class AdminCitiesController(ISender sender) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permissions.Cities.View)]
    public async Task<IActionResult> GetAll(
        [FromQuery] int? governorateId, [FromQuery] string? searchText, [FromQuery] bool? isActive,
        [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => (await sender.Send(new GetAdminCitiesQuery(
            governorateId, searchText, isActive, pageNumber, pageSize), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpGet("{id:int}")]
    [RequirePermission(Permissions.Cities.View)]
    public async Task<IActionResult> GetById(int id, CancellationToken cancellationToken)
        => (await sender.Send(new GetAdminCityQuery(id), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpPost]
    [RequirePermission(Permissions.Cities.Create)]
    public async Task<IActionResult> Create(CreateCityRequest request, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new CreateCityCommand(
            request.GovernorateId, request.NameAr, request.NameEn, request.DisplayOrder), cancellationToken);
        return result.IsSuccess
            ? CreatedAtAction(nameof(GetById), new { id = result.Value.Id, version = "1" }, result.Value)
            : result.ToIActionResult(cancellationToken);
    }

    [HttpPut("{id:int}")]
    [RequirePermission(Permissions.Cities.Update)]
    public async Task<IActionResult> Update(int id, UpdateCityRequest request, CancellationToken cancellationToken)
        => (await sender.Send(new UpdateCityCommand(
            id, request.GovernorateId, request.NameAr, request.NameEn,
            request.DisplayOrder, request.RowVersion), cancellationToken)).ToIActionResult(cancellationToken);

    [HttpPost("{id:int}/activate")]
    [RequirePermission(Permissions.Cities.Activate)]
    public async Task<IActionResult> Activate(int id, ChangeReferenceDataStatusRequest request, CancellationToken cancellationToken)
        => (await sender.Send(new ChangeCityStatusCommand(id, true, request.RowVersion), cancellationToken))
            .ToIActionResult(cancellationToken);

    [HttpPost("{id:int}/deactivate")]
    [RequirePermission(Permissions.Cities.Deactivate)]
    public async Task<IActionResult> Deactivate(int id, ChangeReferenceDataStatusRequest request, CancellationToken cancellationToken)
        => (await sender.Send(new ChangeCityStatusCommand(id, false, request.RowVersion), cancellationToken))
            .ToIActionResult(cancellationToken);
}
