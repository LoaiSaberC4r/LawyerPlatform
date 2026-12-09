using BuildingBlock.Domain.EntitiesHelper;
using BuildingBlock.Domain.Primitive;
using BuildingBlock.Domain.Results;

namespace LawyerPlatform.Domain.LegalDocuments;

public sealed class LegalDocument : AggregateRoot<Guid>, IAuditableEntity
{
    private LegalDocument()
    {
    }

    private LegalDocument(LegalDocumentDefinition definition, DateTime now) : base(definition.Id)
    {
        DocumentType = definition.Type;
        CreatedOnUtc = now;
    }

    public LegalDocumentType DocumentType { get; private set; }
    public int LastVersionNumber { get; private set; }
    public Guid? CurrentPublishedVersionId { get; private set; }
    public long Revision { get; private set; }
    public DateTime CreatedOnUtc { get; set; }
    public DateTime? ModifiedOnUtc { get; set; }
    public byte[] RowVersion { get; private set; } = [];

    public static Result<LegalDocument> CreateFixed(LegalDocumentType type, DateTime now)
    {
        var definition = LegalDocumentDefinition.All.SingleOrDefault(item => item.Type == type);
        return definition is null
            ? Result<LegalDocument>.Fail(LegalDocumentErrors.InvalidType)
            : Result<LegalDocument>.Ok(new(definition, now));
    }

    public Result<LegalDocumentVersion> CreateDraft(bool hasDraft, LegalDocumentVersion? source,
        LegalDocumentText sanitizedText, Guid actor, DateTime now)
    {
        if (hasDraft)
        {
            return Result<LegalDocumentVersion>.Fail(LegalDocumentErrors.DraftAlreadyExists);
        }
        if (source is not null && (!Owns(source) || source.PublishedOnUtc is null))
        {
            return Result<LegalDocumentVersion>.Fail(LegalDocumentErrors.InvalidSourceVersion);
        }
        if (LastVersionNumber == int.MaxValue)
        {
            return Result<LegalDocumentVersion>.Fail(LegalDocumentErrors.VersionLimitReached);
        }

        var text = source is null ? LegalDocumentText.Empty : sanitizedText with { ChangeSummary = "" };
        if (!text.FitsLimits)
        {
            return Result<LegalDocumentVersion>.Fail(LegalDocumentErrors.ContentTooLarge);
        }

        var version = new LegalDocumentVersion(Id, ++LastVersionNumber, source?.Id, text, actor, now);
        Advance(now);
        return Result<LegalDocumentVersion>.Ok(version);
    }

    public Result EditDraft(LegalDocumentVersion version, LegalDocumentText text, Guid actor, DateTime now)
    {
        if (!IsDraft(version))
        {
            return Result.Fail(LegalDocumentErrors.EditNotAllowed);
        }
        if (!text.FitsLimits)
        {
            return Result.Fail(LegalDocumentErrors.ContentTooLarge);
        }

        version.Edit(text, actor, now);
        Advance(now);
        return Result.Ok();
    }

    public Result Publish(LegalDocumentVersion draft, LegalDocumentVersion? current, LegalDocumentText text,
        bool hasMeaningfulBilingualContent, Guid actor, DateTime now)
    {
        if (!IsDraft(draft) || CurrentPublishedVersionId != current?.Id ||
            (current is not null && !CanEnd(current, now)))
        {
            return Result.Fail(LegalDocumentErrors.PublishNotAllowed);
        }
        if (!text.FitsLimits)
        {
            return Result.Fail(LegalDocumentErrors.ContentTooLarge);
        }
        if (!hasMeaningfulBilingualContent || string.IsNullOrWhiteSpace(text.TitleAr) ||
            string.IsNullOrWhiteSpace(text.TitleEn) || string.IsNullOrWhiteSpace(text.ContentAr) ||
            string.IsNullOrWhiteSpace(text.ContentEn))
        {
            return Result.Fail(LegalDocumentErrors.IncompleteContent);
        }
        if (draft.VersionNumber > 1 && string.IsNullOrWhiteSpace(text.ChangeSummary))
        {
            return Result.Fail(LegalDocumentErrors.ChangeSummaryRequired);
        }

        current?.End(LegalDocumentEndReason.Replaced, null, actor, now);
        draft.Publish(text, actor, now);
        CurrentPublishedVersionId = draft.Id;
        Advance(now);
        return Result.Ok();
    }

    public Result Deactivate(LegalDocumentVersion version, string? reason, Guid actor, DateTime now)
    {
        if (DocumentType != LegalDocumentType.RefundPolicy || !CanEnd(version, now))
        {
            return Result.Fail(LegalDocumentErrors.DeactivationNotAllowed);
        }
        if (string.IsNullOrWhiteSpace(reason))
        {
            return Result.Fail(LegalDocumentErrors.DeactivationReasonRequired);
        }
        if (reason.Length > LegalDocumentText.ReasonLimit)
        {
            return Result.Fail(LegalDocumentErrors.ContentTooLarge);
        }

        version.End(LegalDocumentEndReason.Deactivated, reason.Trim(), actor, now);
        CurrentPublishedVersionId = null;
        Advance(now);
        return Result.Ok();
    }

    public Result DeleteDraft(LegalDocumentVersion version, Guid actor, DateTime now)
    {
        if (!IsDraft(version))
        {
            return Result.Fail(LegalDocumentErrors.DeleteNotAllowed);
        }

        version.Delete(actor, now);
        Advance(now);
        return Result.Ok();
    }

    private bool Owns(LegalDocumentVersion version) => version.LegalDocumentId == Id && !version.IsDeleted;

    private bool IsDraft(LegalDocumentVersion version) => Owns(version) && version.PublishedOnUtc is null;

    private bool CanEnd(LegalDocumentVersion version, DateTime now) =>
        Owns(version) && CurrentPublishedVersionId == version.Id && version.PublishedOnUtc is not null &&
        version.EffectiveFromUtc <= now && version.EffectiveToUtc is null && version.EndReason is null;

    private void Advance(DateTime now)
    {
        Revision = checked(Revision + 1);
        ModifiedOnUtc = now;
    }
}
