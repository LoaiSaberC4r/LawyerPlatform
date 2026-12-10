using LawyerPlatform.Domain.LegalDocuments;
using static LawyerPlatform.Domain.LegalDocuments.LegalAgreementAcceptanceSource;
using static LawyerPlatform.Domain.LegalDocuments.LegalAgreementActorType;

namespace LawyerPlatform.UnitTests.LegalDocuments;

public sealed class LegalAgreementAcceptanceTests
{
    [Theory]
    [InlineData(Guest, GuestConsultation)]
    [InlineData(Client, Registration)]
    [InlineData(Lawyer, ReAcceptance)]
    public void CreatesEvidenceForTheExactOwnerAndVersion(LegalAgreementActorType actor, LegalAgreementAcceptanceSource source)
    {
        var owner = Guid.NewGuid();
        var version = Guid.NewGuid();
        var utc = new DateTime(2026, 12, 10, 10, 30, 0, DateTimeKind.Utc);
        var record = LegalAgreementAcceptance.Create(actor == Guest ? null : owner, actor == Guest ? owner : null,
            version, actor, source, "ar", utc, "test-correlation").Value;
        Assert.NotEqual(Guid.Empty, record.Id);
        Assert.Equal(owner, actor == Guest ? record.ConsultationRequestId : record.UserAccountId);
        Assert.Null(actor == Guest ? record.UserAccountId : record.ConsultationRequestId);
        Assert.Equal(version, record.LegalDocumentVersionId);
        Assert.Equal(actor, record.ActorType);
        Assert.Equal(source, record.AcceptanceSource);
        Assert.Equal("ar", record.Language);
        Assert.Equal(utc, record.AcceptedOnUtc);
        Assert.Equal("test-correlation", record.CorrelationId);
    }

    [Fact]
    public void RejectsInvalidOwnershipLanguageTimeAndCorrelation()
    {
        var id = Guid.NewGuid();
        var version = Guid.NewGuid();
        var utc = DateTime.UtcNow;
        Assert.True(LegalAgreementAcceptance.Create(null, null, version, Client, Registration, "ar", utc, "id").IsFailure);
        Assert.True(LegalAgreementAcceptance.Create(id, Guid.NewGuid(), version, Guest, GuestConsultation, "ar", utc, "id").IsFailure);
        Assert.True(LegalAgreementAcceptance.Create(Guid.Empty, null, version, Client, Registration, "ar", utc, "id").IsFailure);
        Assert.True(LegalAgreementAcceptance.Create(id, null, version, (LegalAgreementActorType)4, Registration, "ar", utc, "id").IsFailure);
        Assert.True(LegalAgreementAcceptance.Create(id, null, version, Client, GuestConsultation, "ar", utc, "id").IsFailure);
        Assert.True(LegalAgreementAcceptance.Create(id, null, version, Client, (LegalAgreementAcceptanceSource)99, "ar", utc, "id").IsFailure);
        Assert.True(LegalAgreementAcceptance.Create(id, null, Guid.Empty, Client, Registration, "ar", utc, "id").IsFailure);
        Assert.True(LegalAgreementAcceptance.Create(id, null, version, Client, Registration, "AR", utc, "id").IsFailure);
        Assert.True(LegalAgreementAcceptance.Create(id, null, version, Client, Registration, "ar", DateTime.Now, "id").IsFailure);
        Assert.True(LegalAgreementAcceptance.Create(id, null, version, Client, Registration, "ar", utc, "").IsFailure);
        Assert.True(LegalAgreementAcceptance.Create(id, null, version, Client, Registration, "ar", utc, "header\r\nvalue").IsFailure);
        Assert.True(LegalAgreementAcceptance.Create(id, null, version, Client, Registration, "ar", utc, new string('x', 129)).IsFailure);
    }
}
