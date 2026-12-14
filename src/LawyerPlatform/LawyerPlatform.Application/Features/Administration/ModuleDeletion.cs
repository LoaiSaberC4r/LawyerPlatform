using System.Diagnostics;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using FluentValidation;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Features.AdminLegalDocuments;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.ContactInquiries;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.LegalDocuments;

namespace LawyerPlatform.Application.Features.Administration;

public enum ReferenceKind { Governorate, City, Area, LegalSpecialization }

// The controller constructs one of these typed targets. Request bodies cannot supply permissions,
// audit actions, storage identifiers or entity names.
public abstract record ModuleTarget
{
    private protected ModuleTarget() { }
    public abstract IFormattable EntityId { get; }
    public abstract string EntityType { get; }
    public abstract string Action { get; }
}

public abstract record DelegatedTarget : ModuleTarget
{
    private protected DelegatedTarget() { }
    public abstract IReadOnlyList<string> RequiredPermissions { get; }
}

public sealed record ReferenceTarget(ReferenceKind Kind, int Id) : DelegatedTarget
{
    public override IFormattable EntityId => Id;
    public override string EntityType => Kind.ToString();
    public override string Action => Kind switch
    {
        ReferenceKind.Governorate => "Governorates.HardDeleted",
        ReferenceKind.City => "Cities.HardDeleted",
        ReferenceKind.Area => "Areas.HardDeleted",
        ReferenceKind.LegalSpecialization => "LegalSpecializations.HardDeleted",
        _ => throw new InvalidOperationException()
    };
    public override IReadOnlyList<string> RequiredPermissions => Kind switch
    {
        ReferenceKind.Governorate => [Permissions.Governorates.View, Permissions.Governorates.HardDelete],
        ReferenceKind.City => [Permissions.Cities.View, Permissions.Cities.HardDelete],
        ReferenceKind.Area => [Permissions.Areas.View, Permissions.Areas.HardDelete],
        ReferenceKind.LegalSpecialization => [Permissions.LegalSpecializations.View, Permissions.LegalSpecializations.HardDelete],
        _ => []
    };
}

public sealed record InquiryTarget(Guid Id) : DelegatedTarget
{
    public override IFormattable EntityId => Id;
    public override string EntityType => nameof(ContactInquiry);
    public override string Action => "ContactInquiries.HardDeleted";
    public override IReadOnlyList<string> RequiredPermissions =>
        [Permissions.ContactInquiries.View, Permissions.ContactInquiries.HardDelete];
}

public sealed record DraftTarget(string DocumentType, Guid VersionId) : DelegatedTarget
{
    public override IFormattable EntityId => VersionId;
    public override string EntityType => nameof(LegalDocumentVersion);
    public override string Action => "LegalDocuments.Drafts.HardDeleted";
    public override IReadOnlyList<string> RequiredPermissions =>
        [Permissions.LegalDocuments.View, Permissions.LegalDocuments.HardDeleteDraft];
    public LegalDocumentType? Type => LegalDocumentInput.TryParse<LegalDocumentType>(DocumentType, out var type) ? type : null;
}

public sealed record LawyerDocumentTarget(Guid LawyerId, Guid DocumentId) : ModuleTarget
{
    public override IFormattable EntityId => DocumentId;
    public override string EntityType => nameof(LawyerDocument);
    public override string Action => "Lawyers.Documents.HardDeleted";
}

public sealed record GetModuleEligibilityQuery(DelegatedTarget Target) : IQuery<HardDeleteEligibility>, IMultiplePermissionRequest
{
    public IReadOnlyList<string> RequiredPermissions => Target.RequiredPermissions;
}

public sealed record DeleteModuleRecordCommand(DelegatedTarget Target, HardDeleteRequest Request)
    : IHardDeleteCommand, IMultiplePermissionRequest
{
    public IReadOnlyList<string> RequiredPermissions => Target.RequiredPermissions;
    public IFormattable AuditEntityId => Target.EntityId;
    public string AuditAction => Target.Action;
}

public sealed record GetLawyerDocumentEligibilityQuery(LawyerDocumentTarget Target)
    : IQuery<HardDeleteEligibility>, ISuperAdminRequest;

public sealed record HardDeleteLawyerDocumentCommand(LawyerDocumentTarget Target, HardDeleteRequest Request)
    : IHardDeleteCommand, ISuperAdminRequest
{
    public IFormattable AuditEntityId => Target.DocumentId;
    public string AuditAction => Target.Action;
}

public sealed record DeletedLawyerDocument(Guid DocumentId, Guid LawyerId, string DocumentType,
    string VerificationStatus, string ContentType, long FileSize, DateTime CreatedOnUtc, DateTime? DeletedOnUtc, string RowVersion);

public sealed record DeletedDraft(Guid VersionId, string DocumentType, int VersionNumber,
    DateTime CreatedOnUtc, DateTime? DeletedOnUtc, string RowVersion);

public sealed record ListDeletedLawyerDocumentsQuery(Guid LawyerId, int PageNumber, int PageSize)
    : IQuery<PagedResult<DeletedLawyerDocument>>, ISuperAdminRequest;

public sealed record ListDeletedDraftsQuery(string DocumentType, int PageNumber, int PageSize)
    : IQuery<PagedResult<DeletedDraft>>, IMultiplePermissionRequest
{
    public IReadOnlyList<string> RequiredPermissions => [Permissions.LegalDocuments.View, Permissions.LegalDocuments.HardDeleteDraft];
}

internal sealed class DeleteModuleValidator : PermanentDeletionValidator<DeleteModuleRecordCommand>;
internal sealed class DeleteLawyerDocumentValidator : PermanentDeletionValidator<HardDeleteLawyerDocumentCommand>;

internal sealed class DeletedDocumentsValidator : AbstractValidator<ListDeletedLawyerDocumentsQuery>
{
    public DeletedDocumentsValidator()
    {
        RuleFor(q => q.PageSize).InclusiveBetween(1, 100).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(q => q.PageNumber).Must((q, page) => page > 0 && ((long)page - 1) * q.PageSize <= int.MaxValue)
            .WithError(() => AdministrationErrors.InvalidSelection);
    }
}

internal sealed class DeletedDraftsValidator : AbstractValidator<ListDeletedDraftsQuery>
{
    public DeletedDraftsValidator()
    {
        RuleFor(q => q.PageSize).InclusiveBetween(1, 100).WithError(() => AdministrationErrors.InvalidSelection);
        RuleFor(q => q.PageNumber).Must((q, page) => page > 0 && ((long)page - 1) * q.PageSize <= int.MaxValue)
            .WithError(() => AdministrationErrors.InvalidSelection);
    }
}

public sealed record ModuleDeletionState(byte[] RowVersion, object Previous)
{
    public List<Error> Blockers { get; } = [];
}

public interface IModuleDeletionStore
{
    Task<bool> AuthorizeForUpdateAsync(UserAuthenticationState actor, ModuleTarget target, CancellationToken ct);
    Task<Result<ModuleDeletionState>> InspectAsync(ModuleTarget target, bool forUpdate, CancellationToken ct);
    Task<Result<int>> RemoveAsync(ModuleTarget target, byte[] version, string correlationId, CancellationToken ct);
    Task<Result<PagedResult<DeletedLawyerDocument>>> DeletedDocumentsAsync(ListDeletedLawyerDocumentsQuery query, CancellationToken ct);
    Task<Result<PagedResult<DeletedDraft>>> DeletedDraftsAsync(LegalDocumentType type, int page, int size, CancellationToken ct);
}

internal sealed class ModuleDeletionHandler(IModuleDeletionStore store, AdministrativeAuthorization authorization,
    AdministrativeAuditWriter audit, IUnitOfWork<LawyerPlatformWritePersistence> unitOfWork)
    : IQueryHandler<GetModuleEligibilityQuery, HardDeleteEligibility>,
      IQueryHandler<GetLawyerDocumentEligibilityQuery, HardDeleteEligibility>,
      IQueryHandler<ListDeletedLawyerDocumentsQuery, PagedResult<DeletedLawyerDocument>>,
      IQueryHandler<ListDeletedDraftsQuery, PagedResult<DeletedDraft>>,
      ICommandHandler<DeleteModuleRecordCommand, bool>, ICommandHandler<HardDeleteLawyerDocumentCommand, bool>
{
    public Task<Result<PagedResult<DeletedLawyerDocument>>> Handle(ListDeletedLawyerDocumentsQuery query, CancellationToken cancellationToken)
        => store.DeletedDocumentsAsync(query, cancellationToken);

    public Task<Result<PagedResult<DeletedDraft>>> Handle(ListDeletedDraftsQuery query, CancellationToken cancellationToken)
        => LegalDocumentInput.TryParse<LegalDocumentType>(query.DocumentType, out var type)
            ? store.DeletedDraftsAsync(type, query.PageNumber, query.PageSize, cancellationToken)
            : Task.FromResult(Result<PagedResult<DeletedDraft>>.Fail(LegalDocumentErrors.InvalidType));

    public Task<Result<HardDeleteEligibility>> Handle(GetModuleEligibilityQuery query, CancellationToken cancellationToken)
        => PreviewAsync(query.Target, cancellationToken);

    public Task<Result<HardDeleteEligibility>> Handle(GetLawyerDocumentEligibilityQuery query, CancellationToken cancellationToken)
        => PreviewAsync(query.Target, cancellationToken);

    public Task<Result<bool>> Handle(DeleteModuleRecordCommand command, CancellationToken cancellationToken)
        => DeleteAsync(command.Target, command.Request, cancellationToken);

    public Task<Result<bool>> Handle(HardDeleteLawyerDocumentCommand command, CancellationToken cancellationToken)
        => DeleteAsync(command.Target, command.Request, cancellationToken);

    private async Task<Result<HardDeleteEligibility>> PreviewAsync(ModuleTarget target, CancellationToken ct)
    {
        var result = await store.InspectAsync(target, false, ct);
        if (result.IsFailure) return Result<HardDeleteEligibility>.Fail(result.Errors);
        var state = result.Value;
        return Result<HardDeleteEligibility>.Ok(new(state.Blockers.Count == 0,
            state.Blockers.Select(b => new HardDeleteBlocker(b.Code, b.Message)).ToArray(),
            RowVersionCodec.Encode(state.RowVersion), null));
    }

    private async Task<Result<bool>> DeleteAsync(ModuleTarget target, HardDeleteRequest request, CancellationToken ct)
    {
        var (actor, error) = await authorization.GetActorAsync(false, ct);
        if (actor is null || !await store.AuthorizeForUpdateAsync(actor, target, ct))
            return Result<bool>.Fail(error ?? AdministrationErrors.AccessDenied);

        var result = await store.InspectAsync(target, true, ct);
        if (result.IsFailure) return Result<bool>.Fail(result.Errors);
        var state = result.Value;
        if (request.RowVersion != RowVersionCodec.Encode(state.RowVersion))
            return Result<bool>.Fail(HardDeleteErrors.ConcurrencyConflict);
        if (state.Blockers.Count > 0) return Result<bool>.Fail(state.Blockers);

        var correlationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
        var removed = await store.RemoveAsync(target, state.RowVersion, correlationId, ct);
        if (removed.IsFailure) return Result<bool>.Fail(removed.Errors);

        var after = new Dictionary<string, object> { ["operation"] = "HardDelete", ["reason"] = request.Reason!.Trim() };
        if (target is InquiryTarget) after["cancelledNotificationsCount"] = removed.Value;
        if (target is LawyerDocumentTarget) after["cleanupJobsCount"] = 1;
        await audit.AddAsync(target.Action, target.EntityType, target.EntityId, ct, state.Previous, after, correlationId);
        await unitOfWork.SaveChangesAsync(ct);
        return Result<bool>.Ok(true);
    }
}
