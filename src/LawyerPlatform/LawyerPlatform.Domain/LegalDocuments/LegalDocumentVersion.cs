using BuildingBlock.Domain.EntitiesHelper;
using BuildingBlock.Domain.Primitive;

namespace LawyerPlatform.Domain.LegalDocuments;

public sealed record LegalDocumentText(
    string TitleAr, string TitleEn, string ContentAr, string ContentEn, string ChangeSummary)
{
    public const int TitleLimit = 250;
    public const int ContentLimit = 100_000;
    public const int SummaryLimit = 1_000;
    public const int ReasonLimit = 1_000;

    public static LegalDocumentText Empty { get; } = new("", "", "", "", "");

    internal bool FitsLimits => TitleAr.Length <= TitleLimit && TitleEn.Length <= TitleLimit &&
        ContentAr.Length <= ContentLimit && ContentEn.Length <= ContentLimit && ChangeSummary.Length <= SummaryLimit;
}

public sealed class LegalDocumentVersion : Entity<Guid>, IAuditableEntity, ISoftDeleteEntity
{
    private LegalDocumentVersion()
    {
    }

    internal LegalDocumentVersion(Guid documentId, int versionNumber, Guid? sourceVersionId,
        LegalDocumentText text, Guid actor, DateTime now) : base(Guid.NewGuid())
    {
        LegalDocumentId = documentId;
        VersionNumber = versionNumber;
        SourceVersionId = sourceVersionId;
        CreatedByUserId = actor;
        CreatedOnUtc = now;
        SetText(text);
    }

    public Guid LegalDocumentId { get; private set; }
    public int VersionNumber { get; private set; }
    public Guid? SourceVersionId { get; private set; }
    public string TitleAr { get; private set; } = "";
    public string TitleEn { get; private set; } = "";
    public string ContentAr { get; private set; } = "";
    public string ContentEn { get; private set; } = "";
    public string ChangeSummary { get; private set; } = "";
    public Guid CreatedByUserId { get; private set; }
    public Guid? ModifiedByUserId { get; private set; }
    public Guid? PublishedByUserId { get; private set; }
    public Guid? EndedByUserId { get; private set; }
    public Guid? DeletedByUserId { get; private set; }
    public DateTime CreatedOnUtc { get; set; }
    public DateTime? ModifiedOnUtc { get; set; }
    public DateTime? PublishedOnUtc { get; private set; }
    public DateTime? EffectiveFromUtc { get; private set; }
    public DateTime? EffectiveToUtc { get; private set; }
    public LegalDocumentEndReason? EndReason { get; private set; }
    public string? DeactivationReason { get; private set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedOnUtc { get; set; }
    public DateTime? RestoredOnUtc { get; set; }
    public byte[] RowVersion { get; private set; } = [];

    public LegalDocumentText GetText() => new(TitleAr, TitleEn, ContentAr, ContentEn, ChangeSummary);

    public LegalDocumentVersionStatus GetStatus(Guid? currentVersionId) => EndReason switch
    {
        LegalDocumentEndReason.Replaced => LegalDocumentVersionStatus.Archived,
        LegalDocumentEndReason.Deactivated => LegalDocumentVersionStatus.Deactivated,
        null when PublishedOnUtc is null => LegalDocumentVersionStatus.Draft,
        null when Id == currentVersionId && EffectiveToUtc is null && !IsDeleted => LegalDocumentVersionStatus.Published,
        _ => throw new InvalidOperationException("The legal document publication state is inconsistent.")
    };

    internal void Edit(LegalDocumentText text, Guid actor, DateTime now)
    {
        SetText(text);
        Touch(actor, now);
    }

    internal void Publish(LegalDocumentText text, Guid actor, DateTime now)
    {
        SetText(text);
        PublishedOnUtc = EffectiveFromUtc = now;
        PublishedByUserId = actor;
        Touch(actor, now);
    }

    internal void End(LegalDocumentEndReason reason, string? detail, Guid actor, DateTime now)
    {
        EndReason = reason;
        DeactivationReason = detail;
        EffectiveToUtc = now;
        EndedByUserId = actor;
        Touch(actor, now);
    }

    internal void Delete(Guid actor, DateTime now)
    {
        IsDeleted = true;
        DeletedOnUtc = now;
        DeletedByUserId = actor;
        Touch(actor, now);
    }

    private void SetText(LegalDocumentText text)
    {
        TitleAr = text.TitleAr.Trim();
        TitleEn = text.TitleEn.Trim();
        ContentAr = text.ContentAr;
        ContentEn = text.ContentEn;
        ChangeSummary = text.ChangeSummary.Trim();
    }

    private void Touch(Guid actor, DateTime now)
    {
        ModifiedByUserId = actor;
        ModifiedOnUtc = now;
    }
}
