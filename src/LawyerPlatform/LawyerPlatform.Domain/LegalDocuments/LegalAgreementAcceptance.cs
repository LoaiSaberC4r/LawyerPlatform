using BuildingBlock.Domain.EntitiesHelper;
using BuildingBlock.Domain.Results;

namespace LawyerPlatform.Domain.LegalDocuments;

public enum LegalAgreementActorType
{
    Guest = 1,
    Client = 2,
    Lawyer = 3
}

public enum LegalAgreementAcceptanceSource
{
    Registration = 1,
    GuestConsultation = 2,
    ReAcceptance = 3
}

public sealed class LegalAgreementAcceptance : Entity<Guid>
{
    public const int MaximumCorrelationIdLength = 128;

    private LegalAgreementAcceptance()
    {
    }

    public Guid? UserAccountId { get; private set; }
    public Guid? ConsultationRequestId { get; private set; }
    public Guid LegalDocumentVersionId { get; private set; }
    public LegalAgreementActorType ActorType { get; private set; }
    public LegalAgreementAcceptanceSource AcceptanceSource { get; private set; }
    public string Language { get; private set; } = string.Empty;
    public DateTime AcceptedOnUtc { get; private set; }
    public string CorrelationId { get; private set; } = string.Empty;

    public static Result<LegalAgreementAcceptance> Create(
        Guid? userAccountId, Guid? consultationRequestId, Guid versionId, LegalAgreementActorType actor,
        LegalAgreementAcceptanceSource source, string? language, DateTime acceptedOnUtc, string? correlationId)
    {
        var validOwner = actor switch
        {
            LegalAgreementActorType.Guest => userAccountId is null && consultationRequestId.HasValue &&
                source == LegalAgreementAcceptanceSource.GuestConsultation,
            LegalAgreementActorType.Client or LegalAgreementActorType.Lawyer =>
                userAccountId.HasValue && consultationRequestId is null &&
                source is LegalAgreementAcceptanceSource.Registration or LegalAgreementAcceptanceSource.ReAcceptance,
            _ => false
        };
        if (!validOwner || userAccountId == Guid.Empty || consultationRequestId == Guid.Empty)
        {
            return Result<LegalAgreementAcceptance>.Fail(LegalAgreementAcceptanceErrors.InvalidActor);
        }

        if (language is not ("ar" or "en"))
        {
            return Result<LegalAgreementAcceptance>.Fail(LegalAgreementAcceptanceErrors.InvalidLanguage);
        }

        if (versionId == Guid.Empty || acceptedOnUtc.Kind != DateTimeKind.Utc ||
            correlationId is null or { Length: 0 or > MaximumCorrelationIdLength } ||
            !correlationId.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-'))
        {
            return Result<LegalAgreementAcceptance>.Fail(LegalAgreementAcceptanceErrors.AcceptanceSetInvalid);
        }

        return Result<LegalAgreementAcceptance>.Ok(new LegalAgreementAcceptance
        {
            Id = Guid.NewGuid(),
            UserAccountId = userAccountId,
            ConsultationRequestId = consultationRequestId,
            LegalDocumentVersionId = versionId,
            ActorType = actor,
            AcceptanceSource = source,
            Language = language,
            AcceptedOnUtc = acceptedOnUtc,
            CorrelationId = correlationId
        });
    }
}
