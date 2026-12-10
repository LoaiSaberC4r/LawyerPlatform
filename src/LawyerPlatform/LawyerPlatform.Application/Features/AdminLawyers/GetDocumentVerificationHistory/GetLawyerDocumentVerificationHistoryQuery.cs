using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using FluentValidation;
using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Application.Security;

namespace LawyerPlatform.Application.Features.AdminLawyers.GetDocumentVerificationHistory;

public sealed record GetLawyerDocumentVerificationHistoryQuery(
    Guid LawyerId, Guid? DocumentId = null, int PageNumber = 1, int PageSize = 20)
    : IQuery<PagedResult<LawyerDocumentVerificationHistoryItem>>, IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.Lawyers.View, Permissions.Lawyers.ViewDocuments];
}

public sealed record LawyerDocumentVerificationHistoryItem(
    Guid Id,
    Guid DocumentId,
    string DocumentType,
    string PreviousStatus,
    string NewStatus,
    Guid ReviewedByUserId,
    DateTime ReviewedOnUtc,
    string? RejectionReason,
    bool IsDocumentDeleted);

internal sealed class GetLawyerDocumentVerificationHistoryQueryValidator : AbstractValidator<GetLawyerDocumentVerificationHistoryQuery>
{
    public GetLawyerDocumentVerificationHistoryQueryValidator()
    {
        RuleFor(query => query.LawyerId).NotEmpty();
        RuleFor(query => query.DocumentId).NotEqual(Guid.Empty);
        RuleFor(query => query.PageNumber).GreaterThan(0);
        RuleFor(query => query.PageSize).InclusiveBetween(1, 100);
        RuleFor(query => query.PageNumber)
            .Must((query, page) => ((long)page - 1) * query.PageSize <= int.MaxValue)
            .WithMessage("Page offset is too large.");
    }
}

internal sealed class GetLawyerDocumentVerificationHistoryQueryHandler(ILawyerDocumentVerificationHistoryReader reader)
    : IQueryHandler<GetLawyerDocumentVerificationHistoryQuery, PagedResult<LawyerDocumentVerificationHistoryItem>>
{
    public Task<Result<PagedResult<LawyerDocumentVerificationHistoryItem>>> Handle(
        GetLawyerDocumentVerificationHistoryQuery query, CancellationToken cancellationToken)
        => reader.ReadAsync(query.LawyerId, query.DocumentId, query.PageNumber, query.PageSize, cancellationToken);
}
