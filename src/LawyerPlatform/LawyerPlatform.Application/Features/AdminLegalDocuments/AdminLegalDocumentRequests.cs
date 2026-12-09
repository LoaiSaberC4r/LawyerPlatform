using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Persistence;
using BuildingBlock.Domain.SharedDto;
using LawyerPlatform.Application.Features.PublicLegalDocuments;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;

namespace LawyerPlatform.Application.Features.AdminLegalDocuments;

public sealed record GetAdminLegalDocumentsQuery
    : IQuery<IReadOnlyList<AdminLegalDocumentSummaryResponse>>, IPermissionRequest
{
    string IPermissionRequest.RequiredPermission => Permissions.LegalDocuments.View;
}

public sealed record GetAdminLegalDocumentVersionsQuery(
    string DocumentType, string? Status = null, int PageNumber = 1, int PageSize = 20)
    : IQuery<PagedResult<LegalDocumentVersionSummaryResponse>>, IPermissionRequest
{
    string IPermissionRequest.RequiredPermission => Permissions.LegalDocuments.View;
}

public sealed record GetAdminLegalDocumentVersionQuery(string DocumentType, Guid VersionId)
    : IQuery<AdminLegalDocumentVersionResponse>, IPermissionRequest
{
    string IPermissionRequest.RequiredPermission => Permissions.LegalDocuments.View;
}

public sealed record CreateLegalDocumentVersionCommand(string DocumentType, Guid? SourceVersionId)
    : ICommand<AdminLegalDocumentVersionResponse>, ITransactionalCommand<LawyerPlatformWritePersistence>,
        IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.LegalDocuments.View, Permissions.LegalDocuments.Create];
}

public sealed record UpdateLegalDocumentDraftCommand(string DocumentType, Guid VersionId, string? RowVersion,
    string? TitleAr, string? TitleEn, string? ContentAr, string? ContentEn, string? ChangeSummary)
    : ICommand<AdminLegalDocumentVersionResponse>, ITransactionalCommand<LawyerPlatformWritePersistence>,
        IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.LegalDocuments.View, Permissions.LegalDocuments.Update];
}

public sealed record PublishLegalDocumentVersionCommand(string DocumentType, Guid VersionId, string? RowVersion)
    : ICommand<AdminLegalDocumentVersionResponse>, ITransactionalCommand<LawyerPlatformWritePersistence>,
        IMultiplePermissionRequest, ICacheInvalidator
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.LegalDocuments.View, Permissions.LegalDocuments.Publish];

    IEnumerable<string> ICacheInvalidator.Tags => LegalDocumentCache.Tags(DocumentType);
}

public sealed record DeactivateLegalDocumentVersionCommand(
    string DocumentType, Guid VersionId, string? RowVersion, string? Reason)
    : ICommand<AdminLegalDocumentVersionResponse>, ITransactionalCommand<LawyerPlatformWritePersistence>,
        IMultiplePermissionRequest, ICacheInvalidator
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.LegalDocuments.View, Permissions.LegalDocuments.Deactivate];

    IEnumerable<string> ICacheInvalidator.Tags => LegalDocumentCache.Tags(DocumentType);
}

public sealed record DeleteLegalDocumentDraftCommand(string DocumentType, Guid VersionId, string? IfMatch)
    : ICommand<bool>, ITransactionalCommand<LawyerPlatformWritePersistence>, IMultiplePermissionRequest
{
    IReadOnlyList<string> IMultiplePermissionRequest.RequiredPermissions =>
        [Permissions.LegalDocuments.View, Permissions.LegalDocuments.DeleteDraft];
}
