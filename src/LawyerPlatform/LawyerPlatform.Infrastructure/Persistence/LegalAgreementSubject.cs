namespace LawyerPlatform.Infrastructure.Persistence;

// An insert-only reservation of the original account ID. No credentials or contact data.
internal sealed class LegalAgreementSubject(Guid id)
{
    public Guid Id { get; } = id;
}
