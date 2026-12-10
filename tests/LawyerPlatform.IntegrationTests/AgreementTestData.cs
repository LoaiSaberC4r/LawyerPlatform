using LawyerPlatform.Api.Contracts.LegalDocuments;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.IntegrationTests;

public sealed class AgreementEnabledWebApplicationFactory : CustomWebApplicationFactory
{
    protected override bool PublishFixtureAgreements => true;
}

internal static class AgreementTestData
{
    private static readonly Guid ActorId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTime PublishedUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static readonly IReadOnlyList<LegalAgreementAcceptanceItem> Lawyer =
    [
        new(Guid.Parse("307b90af-61f6-4d37-bbae-0f28081c2fe1"), "en"),
        new(Guid.Parse("307b90af-61f6-4d37-bbae-0f28081c2fe2"), "en"),
        new(Guid.Parse("307b90af-61f6-4d37-bbae-0f28081c2fe3"), "ar")
    ];

    public static readonly IReadOnlyList<LegalAgreementAcceptanceItem> Client = Lawyer.Take(2).ToArray();

    public static void AddLawyerEvidence(LawyerPlatformDbContext db, Guid accountId, DateTime nowUtc)
    {
        db.LegalAgreementAcceptances.AddRange(Lawyer.Select(item => LegalAgreementAcceptance.Create(accountId, null,
            item.VersionId, LegalAgreementActorType.Lawyer, LegalAgreementAcceptanceSource.Registration,
            item.Language, nowUtc, "lawyer-test-fixture").Value));
    }

    public static void PublishFixtureVersions(LawyerPlatformDbContext db)
    {
        foreach (var type in new[] { LegalDocumentType.TermsAndConditions, LegalDocumentType.PrivacyPolicy, LegalDocumentType.LawyerAgreement })
        {
            var document = db.LegalDocuments.Single(item => item.DocumentType == type);
            var text = new LegalDocumentText("عنوان للاختبار", "Test title", "<p>نص الاختبار</p>", "<p>Test content</p>", "");
            var draft = document.CreateDraft(false, null, text, ActorId, PublishedUtc).Value;
            db.Entry(draft).Property(item => item.Id).CurrentValue = Lawyer[(int)type - 1].VersionId;
            db.LegalDocumentVersions.Add(draft);
            db.SaveChanges();
            Assert.True(document.Publish(draft, null, text, true, ActorId, PublishedUtc).IsSuccess);
            db.SaveChanges();
        }
    }
}
