using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Persistence;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using FluentValidation;
using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Application.Persistence;

namespace LawyerPlatform.Application.Features.LegalAgreementAcceptances;

public sealed record GetMyLegalAgreementsQuery(string Language) : IQuery<LegalAgreementStatus>;

public sealed record GetMyLegalAgreementHistoryQuery(int PageNumber, int PageSize)
    : IQuery<PagedResult<LegalAgreementHistoryItem>>;

public sealed record AcceptCurrentLegalAgreementsCommand(
    IReadOnlyList<LegalAgreementAcceptanceInput?>? Agreements, string Language)
    : ICommand<LegalAgreementStatus>, ITransactionalCommand<LawyerPlatformWritePersistence>;

internal sealed class PersonalLegalAgreementRequests(
    LegalAgreementAcceptanceService agreements, ILegalAgreementAcceptanceStore store,
    IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork)
    : IQueryHandler<GetMyLegalAgreementsQuery, LegalAgreementStatus>,
        IQueryHandler<GetMyLegalAgreementHistoryQuery, PagedResult<LegalAgreementHistoryItem>>,
        ICommandHandler<AcceptCurrentLegalAgreementsCommand, LegalAgreementStatus>
{
    public async Task<Result<LegalAgreementStatus>> Handle(GetMyLegalAgreementsQuery request, CancellationToken cancellationToken)
    {
        var owner = await agreements.GetActorAsync(cancellationToken);
        return owner.IsFailure
            ? Result<LegalAgreementStatus>.Fail(owner.Errors)
            : Result<LegalAgreementStatus>.Ok(await agreements.ReadStatusAsync(
                owner.Value.Id, owner.Value.Actor, request.Language, cancellationToken));
    }

    public async Task<Result<PagedResult<LegalAgreementHistoryItem>>> Handle(
        GetMyLegalAgreementHistoryQuery request, CancellationToken cancellationToken)
    {
        var owner = await agreements.GetActorAsync(cancellationToken);
        return owner.IsFailure
            ? Result<PagedResult<LegalAgreementHistoryItem>>.Fail(owner.Errors)
            : Result<PagedResult<LegalAgreementHistoryItem>>.Ok(await store.ReadHistoryAsync(
                owner.Value.Id, request.PageNumber, request.PageSize, cancellationToken));
    }

    public async Task<Result<LegalAgreementStatus>> Handle(
        AcceptCurrentLegalAgreementsCommand request, CancellationToken cancellationToken)
    {
        var owner = await agreements.GetActorAsync(cancellationToken);
        if (owner.IsFailure)
        {
            return Result<LegalAgreementStatus>.Fail(owner.Errors);
        }

        var (id, actor) = owner.Value;
        var pending = await agreements.ValidateSubmissionAsync(actor, id, request.Agreements, cancellationToken);
        if (pending.IsFailure)
        {
            return Result<LegalAgreementStatus>.Fail(pending.Errors);
        }

        if (pending.Value.Count > 0)
        {
            if (agreements.StageReAcceptance(id, actor, pending.Value) is { } error)
            {
                return Result<LegalAgreementStatus>.Fail(error);
            }
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result<LegalAgreementStatus>.Ok(await agreements.ReadStatusAsync(id, actor, request.Language, cancellationToken));
    }
}

internal sealed class AcceptCurrentLegalAgreementsValidator : AbstractValidator<AcceptCurrentLegalAgreementsCommand>
{
    public AcceptCurrentLegalAgreementsValidator() =>
        RuleFor(request => request.Agreements).Custom((items, context) =>
            LegalAgreementInputValidation.Validate(context, items, 0, 3));
}

internal sealed class GetMyLegalAgreementHistoryValidator : AbstractValidator<GetMyLegalAgreementHistoryQuery>
{
    public GetMyLegalAgreementHistoryValidator() =>
        RuleFor(request => request).Must(request => LegalAgreementHistoryPaging.IsValid(request.PageNumber, request.PageSize));
}

internal static class LegalAgreementHistoryPaging
{
    public static bool IsValid(int pageNumber, int pageSize) =>
        pageNumber >= 1 && pageSize is >= 1 and <= 100 && (pageNumber - 1L) * pageSize <= int.MaxValue;
}
