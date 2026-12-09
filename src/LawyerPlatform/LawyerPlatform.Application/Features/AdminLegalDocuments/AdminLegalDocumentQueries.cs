using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;

namespace LawyerPlatform.Application.Features.AdminLegalDocuments;

internal sealed class AdminLegalDocumentQueries(ILegalDocumentReadStore store)
    : IQueryHandler<GetAdminLegalDocumentsQuery, IReadOnlyList<AdminLegalDocumentSummaryResponse>>,
        IQueryHandler<GetAdminLegalDocumentVersionsQuery, PagedResult<LegalDocumentVersionSummaryResponse>>,
        IQueryHandler<GetAdminLegalDocumentVersionQuery, AdminLegalDocumentVersionResponse>
{
    public async Task<Result<IReadOnlyList<AdminLegalDocumentSummaryResponse>>> Handle(
        GetAdminLegalDocumentsQuery request, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<AdminLegalDocumentSummaryResponse>>.Ok(await store.ListAdminAsync(cancellationToken));

    public async Task<Result<PagedResult<LegalDocumentVersionSummaryResponse>>> Handle(
        GetAdminLegalDocumentVersionsQuery request, CancellationToken cancellationToken)
    {
        if (!LegalDocumentInput.TryParse<LegalDocumentType>(request.DocumentType, out var type))
        {
            return Result<PagedResult<LegalDocumentVersionSummaryResponse>>.Fail(LegalDocumentErrors.InvalidType);
        }
        if (request.Status is not null && !LegalDocumentInput.TryParse<LegalDocumentVersionStatus>(request.Status, out _))
        {
            return Result<PagedResult<LegalDocumentVersionSummaryResponse>>.Fail(LegalDocumentErrors.InvalidStatus);
        }

        var status = request.Status is null ? null : (LegalDocumentVersionStatus?)Enum.Parse<LegalDocumentVersionStatus>(
            request.Status, ignoreCase: true);
        var history = await store.GetHistoryAsync(type, status, request.PageNumber, request.PageSize, cancellationToken);
        return history is null
            ? Result<PagedResult<LegalDocumentVersionSummaryResponse>>.Fail(LegalDocumentErrors.NotFound)
            : Result<PagedResult<LegalDocumentVersionSummaryResponse>>.Ok(history);
    }

    public async Task<Result<AdminLegalDocumentVersionResponse>> Handle(
        GetAdminLegalDocumentVersionQuery request, CancellationToken cancellationToken)
    {
        if (!LegalDocumentInput.TryParse<LegalDocumentType>(request.DocumentType, out var type))
        {
            return Result<AdminLegalDocumentVersionResponse>.Fail(LegalDocumentErrors.InvalidType);
        }

        var version = await store.GetVersionAsync(type, request.VersionId, cancellationToken);
        return version is null
            ? Result<AdminLegalDocumentVersionResponse>.Fail(LegalDocumentErrors.VersionNotFound)
            : Result<AdminLegalDocumentVersionResponse>.Ok(version);
    }
}
