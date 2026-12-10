using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using FluentValidation;
using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Clients;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.LegalDocuments;

namespace LawyerPlatform.Application.Features.LegalAgreementAcceptances;

public sealed record GetLawyerAgreementAcceptancesQuery(Guid ProfileId, string Language, int PageNumber, int PageSize)
    : IQuery<AdminAccountAgreementAcceptances>, IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.Lawyers.View, Permissions.AgreementAcceptances.View];
}

public sealed record GetClientAgreementAcceptancesQuery(Guid ProfileId, string Language, int PageNumber, int PageSize)
    : IQuery<AdminAccountAgreementAcceptances>, IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.Clients.View, Permissions.AgreementAcceptances.View];
}

public sealed record GetGuestAgreementAcceptancesQuery(Guid RequestId)
    : IQuery<AdminGuestAgreementAcceptances>, IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.Consultations.View, Permissions.AgreementAcceptances.View];
}

internal sealed class AdminLegalAgreementQueries(
    LegalAgreementAcceptanceService agreements, ILegalAgreementAcceptanceStore store)
    : IQueryHandler<GetLawyerAgreementAcceptancesQuery, AdminAccountAgreementAcceptances>,
        IQueryHandler<GetClientAgreementAcceptancesQuery, AdminAccountAgreementAcceptances>,
        IQueryHandler<GetGuestAgreementAcceptancesQuery, AdminGuestAgreementAcceptances>
{
    public Task<Result<AdminAccountAgreementAcceptances>> Handle(
        GetLawyerAgreementAcceptancesQuery request, CancellationToken cancellationToken) =>
        GetAccountAsync(request.ProfileId, LegalAgreementActorType.Lawyer, request.Language, request.PageNumber,
            request.PageSize, LawyerErrors.NotFound, cancellationToken);

    public Task<Result<AdminAccountAgreementAcceptances>> Handle(
        GetClientAgreementAcceptancesQuery request, CancellationToken cancellationToken) =>
        GetAccountAsync(request.ProfileId, LegalAgreementActorType.Client, request.Language, request.PageNumber,
            request.PageSize, ClientErrors.NotFound, cancellationToken);

    public async Task<Result<AdminGuestAgreementAcceptances>> Handle(
        GetGuestAgreementAcceptancesQuery request, CancellationToken cancellationToken)
    {
        var isGuest = await store.IsGuestRequestAsync(request.RequestId, cancellationToken);
        if (isGuest != true)
        {
            return Result<AdminGuestAgreementAcceptances>.Fail(isGuest is null
                ? ConsultationRequestErrors.NotFound : LegalAgreementAcceptanceErrors.GuestRequestNotFound);
        }

        return Result<AdminGuestAgreementAcceptances>.Ok(new(request.RequestId, nameof(LegalAgreementActorType.Guest),
            await store.ReadGuestHistoryAsync(request.RequestId, cancellationToken)));
    }

    private async Task<Result<AdminAccountAgreementAcceptances>> GetAccountAsync(Guid profileId,
        LegalAgreementActorType actor, string language, int pageNumber, int pageSize, Error notFound,
        CancellationToken cancellationToken)
    {
        var accountId = await store.FindProfileAccountAsync(profileId, actor, cancellationToken);
        if (accountId is null)
        {
            return Result<AdminAccountAgreementAcceptances>.Fail(notFound);
        }

        return Result<AdminAccountAgreementAcceptances>.Ok(new(profileId,
            await agreements.ReadStatusAsync(accountId.Value, actor, language, cancellationToken),
            await store.ReadHistoryAsync(accountId.Value, pageNumber, pageSize, cancellationToken)));
    }
}

internal sealed class GetLawyerAgreementAcceptancesValidator : AbstractValidator<GetLawyerAgreementAcceptancesQuery>
{
    public GetLawyerAgreementAcceptancesValidator() =>
        RuleFor(request => request).Must(request => LegalAgreementHistoryPaging.IsValid(request.PageNumber, request.PageSize));
}

internal sealed class GetClientAgreementAcceptancesValidator : AbstractValidator<GetClientAgreementAcceptancesQuery>
{
    public GetClientAgreementAcceptancesValidator() =>
        RuleFor(request => request).Must(request => LegalAgreementHistoryPaging.IsValid(request.PageNumber, request.PageSize));
}
