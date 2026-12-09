namespace LawyerPlatform.Domain.LegalDocuments;

public enum LegalDocumentType
{
    TermsAndConditions = 1,
    PrivacyPolicy = 2,
    LawyerAgreement = 3,
    RefundPolicy = 4
}

public enum LegalDocumentVersionStatus
{
    Draft = 1,
    Published = 2,
    Archived = 3,
    Deactivated = 4
}

public enum LegalDocumentEndReason
{
    Replaced = 1,
    Deactivated = 2
}

public sealed record LegalDocumentDefinition(LegalDocumentType Type, Guid Id, string NameAr, string NameEn)
{
    public bool IsEssential => Type != LegalDocumentType.RefundPolicy;

    public static IReadOnlyList<LegalDocumentDefinition> All { get; } = Array.AsReadOnly(new[]
    {
        new LegalDocumentDefinition(LegalDocumentType.TermsAndConditions,
            new Guid("a1000000-0000-4000-8000-000000000001"), "الشروط والأحكام", "Terms & Conditions"),
        new LegalDocumentDefinition(LegalDocumentType.PrivacyPolicy,
            new Guid("a1000000-0000-4000-8000-000000000002"), "سياسة الخصوصية", "Privacy Policy"),
        new LegalDocumentDefinition(LegalDocumentType.LawyerAgreement,
            new Guid("a1000000-0000-4000-8000-000000000003"), "اتفاقية المحامي", "Lawyer Agreement"),
        new LegalDocumentDefinition(LegalDocumentType.RefundPolicy,
            new Guid("a1000000-0000-4000-8000-000000000004"), "سياسة الاسترداد", "Refund Policy")
    });
}
