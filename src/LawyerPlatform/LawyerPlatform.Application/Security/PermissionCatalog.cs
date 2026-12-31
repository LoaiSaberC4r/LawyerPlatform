namespace LawyerPlatform.Application.Security;

public sealed record PermissionDefinition(string Code, string Module, string NameAr, string NameEn,
    string DescriptionAr, string DescriptionEn, int DisplayOrder, bool IsActive);

public sealed record PermissionModule(string Code, string NameAr, string NameEn);

public static class PermissionCatalog
{
    public static IReadOnlyList<PermissionModule> Modules { get; } = Array.AsReadOnly(new PermissionModule[]
    {
        new(nameof(Permissions.Dashboard), "لوحة التحكم", "Dashboard"),
        new(nameof(Permissions.Lawyers), "إدارة المحامين", "Lawyer management"),
        new(nameof(Permissions.Clients), "إدارة العملاء", "Client management"),
        new(nameof(Permissions.Consultations), "إدارة الاستشارات", "Consultation management"),
        new(nameof(Permissions.Governorates), "المحافظات", "Governorates"),
        new(nameof(Permissions.Cities), "المدن", "Cities"),
        new(nameof(Permissions.Areas), "المناطق", "Areas"),
        new(nameof(Permissions.LegalSpecializations), "التخصصات القانونية", "Legal specializations"),
        new(nameof(Permissions.LegalDocuments), "المستندات القانونية", "Legal documents"),
        new(nameof(Permissions.AgreementAcceptances), "قبول الاتفاقيات", "Agreement acceptances"),
        new(nameof(Permissions.AboutUs), "إدارة صفحة من نحن", "About Us Management"),
        new(nameof(Permissions.SocialMedia), "وسائل التواصل الاجتماعي", "Social Media"),
        new(nameof(Permissions.ContactInquiries), "استفسارات التواصل", "Contact inquiries"),
    });

    public static IReadOnlyList<PermissionDefinition> Definitions { get; } = Array.AsReadOnly(new PermissionDefinition[]
    {
        Define(Permissions.Dashboard.View, nameof(Permissions.Dashboard), "عرض لوحة التحكم", "View dashboard", 1),

        Define(Permissions.Lawyers.View, nameof(Permissions.Lawyers), "عرض المحامين", "View lawyers", 1),
        Define(Permissions.Lawyers.ViewDocuments, nameof(Permissions.Lawyers), "عرض مستندات المحامين الخاصة", "View private lawyer documents", 2),
        Define(Permissions.Lawyers.Approve, nameof(Permissions.Lawyers), "اعتماد المحامين", "Approve lawyers", 3),
        Define(Permissions.Lawyers.Reject, nameof(Permissions.Lawyers), "رفض طلبات المحامين", "Reject lawyer applications", 4),
        Define(Permissions.Lawyers.RequestChanges, nameof(Permissions.Lawyers), "طلب تعديلات على ملفات المحامين", "Request lawyer profile changes", 5),
        Define(Permissions.Lawyers.Suspend, nameof(Permissions.Lawyers), "تعليق المحامين", "Suspend lawyers", 6),
        Define(Permissions.Lawyers.Reactivate, nameof(Permissions.Lawyers), "إعادة تنشيط المحامين", "Reactivate lawyers", 7),
        Define(Permissions.Lawyers.Export, nameof(Permissions.Lawyers), "تصدير بيانات المحامين", "Export lawyer data", 8),
        Define(Permissions.Lawyers.VerifyDocuments, nameof(Permissions.Lawyers), "التحقق من مستندات المحامين", "Verify lawyer documents", 9),
        Define(Permissions.Lawyers.RejectDocuments, nameof(Permissions.Lawyers), "رفض مستندات المحامين", "Reject lawyer documents", 10),

        Define(Permissions.Clients.View, nameof(Permissions.Clients), "عرض العملاء", "View clients", 1),
        Define(Permissions.Clients.Suspend, nameof(Permissions.Clients), "تعليق العملاء", "Suspend clients", 2),
        Define(Permissions.Clients.Reactivate, nameof(Permissions.Clients), "إعادة تنشيط العملاء", "Reactivate clients", 3),
        Define(Permissions.Clients.Export, nameof(Permissions.Clients), "تصدير بيانات العملاء", "Export client data", 4),

        Define(Permissions.Consultations.View, nameof(Permissions.Consultations), "عرض طلبات الاستشارات", "View consultation requests", 1),
        Define(Permissions.Consultations.UpdateStatus, nameof(Permissions.Consultations), "تحديث حالة الاستشارة", "Update consultation status", 2),
        Define(Permissions.Consultations.Export, nameof(Permissions.Consultations), "تصدير طلبات الاستشارات", "Export consultation requests", 3),

        Define(Permissions.Governorates.HardDelete, nameof(Permissions.Governorates), "حذف المحافظات نهائياً", "Permanently delete governorates", 6),
        Define(Permissions.Governorates.View, nameof(Permissions.Governorates), "عرض المحافظات", "View governorates", 1),
        Define(Permissions.Governorates.Create, nameof(Permissions.Governorates), "إضافة المحافظات", "Create governorates", 2),
        Define(Permissions.Governorates.Update, nameof(Permissions.Governorates), "تعديل المحافظات", "Update governorates", 3),
        Define(Permissions.Governorates.Activate, nameof(Permissions.Governorates), "تفعيل المحافظات", "Activate governorates", 4),
        Define(Permissions.Governorates.Deactivate, nameof(Permissions.Governorates), "إلغاء تفعيل المحافظات", "Deactivate governorates", 5),

        Define(Permissions.Cities.HardDelete, nameof(Permissions.Cities), "حذف المدن نهائياً", "Permanently delete cities", 6),
        Define(Permissions.Cities.View, nameof(Permissions.Cities), "عرض المدن", "View cities", 1),
        Define(Permissions.Cities.Create, nameof(Permissions.Cities), "إضافة المدن", "Create cities", 2),
        Define(Permissions.Cities.Update, nameof(Permissions.Cities), "تعديل المدن", "Update cities", 3),
        Define(Permissions.Cities.Activate, nameof(Permissions.Cities), "تفعيل المدن", "Activate cities", 4),
        Define(Permissions.Cities.Deactivate, nameof(Permissions.Cities), "إلغاء تفعيل المدن", "Deactivate cities", 5),

        Define(Permissions.Areas.HardDelete, nameof(Permissions.Areas), "حذف المناطق نهائياً", "Permanently delete areas", 6),
        Define(Permissions.Areas.View, nameof(Permissions.Areas), "عرض المناطق", "View areas", 1),
        Define(Permissions.Areas.Create, nameof(Permissions.Areas), "إضافة المناطق", "Create areas", 2),
        Define(Permissions.Areas.Update, nameof(Permissions.Areas), "تعديل المناطق", "Update areas", 3),
        Define(Permissions.Areas.Activate, nameof(Permissions.Areas), "تفعيل المناطق", "Activate areas", 4),
        Define(Permissions.Areas.Deactivate, nameof(Permissions.Areas), "إلغاء تفعيل المناطق", "Deactivate areas", 5),

        Define(Permissions.LegalSpecializations.HardDelete, nameof(Permissions.LegalSpecializations), "حذف التخصصات القانونية نهائياً", "Permanently delete legal specializations", 6),
        Define(Permissions.LegalSpecializations.View, nameof(Permissions.LegalSpecializations), "عرض التخصصات القانونية", "View legal specializations", 1),
        Define(Permissions.LegalSpecializations.Create, nameof(Permissions.LegalSpecializations), "إضافة التخصصات القانونية", "Create legal specializations", 2),
        Define(Permissions.LegalSpecializations.Update, nameof(Permissions.LegalSpecializations), "تعديل التخصصات القانونية", "Update legal specializations", 3),
        Define(Permissions.LegalSpecializations.Activate, nameof(Permissions.LegalSpecializations), "تفعيل التخصصات القانونية", "Activate legal specializations", 4),
        Define(Permissions.LegalSpecializations.Deactivate, nameof(Permissions.LegalSpecializations), "إلغاء تفعيل التخصصات القانونية", "Deactivate legal specializations", 5),

        Define(Permissions.AgreementAcceptances.View, nameof(Permissions.AgreementAcceptances), "عرض سجلات قبول الاتفاقيات", "View agreement acceptances", 1),
        Define(Permissions.LegalDocuments.HardDeleteDraft, nameof(Permissions.LegalDocuments), "حذف مسودات المستندات القانونية نهائياً", "Permanently delete legal document drafts", 7),
        Define(Permissions.LegalDocuments.View, nameof(Permissions.LegalDocuments), "عرض المستندات القانونية", "View legal documents", 1),
        Define(Permissions.LegalDocuments.Create, nameof(Permissions.LegalDocuments), "إنشاء إصدارات المستندات القانونية", "Create legal document versions", 2),
        Define(Permissions.LegalDocuments.Update, nameof(Permissions.LegalDocuments), "تعديل مسودات المستندات القانونية", "Update legal document drafts", 3),
        Define(Permissions.LegalDocuments.Publish, nameof(Permissions.LegalDocuments), "نشر المستندات القانونية", "Publish legal documents", 4),
        Define(Permissions.LegalDocuments.Deactivate, nameof(Permissions.LegalDocuments), "إيقاف المستندات القانونية", "Deactivate legal documents", 5),
        Define(Permissions.LegalDocuments.DeleteDraft, nameof(Permissions.LegalDocuments), "حذف مسودات المستندات القانونية", "Delete legal document drafts", 6),

        Define(Permissions.Reviews.View, nameof(Permissions.Reviews), "عرض التقييمات", "View reviews", 1),
        Define(Permissions.Reviews.Moderate, nameof(Permissions.Reviews), "الإشراف على التقييمات", "Moderate reviews", 2),
        Define(Permissions.Reviews.ViewReviewerIdentity, nameof(Permissions.Reviews), "عرض هوية صاحب التقييم", "View reviewer identity", 3),

        Define(Permissions.AboutUs.View, nameof(Permissions.AboutUs), "عرض محتوى من نحن", "View About Us content", 1),
        Define(Permissions.AboutUs.Update, nameof(Permissions.AboutUs), "تعديل محتوى من نحن", "Update About Us content", 2),
        Define(Permissions.AboutUs.CreateService, nameof(Permissions.AboutUs), "إضافة خدمات من نحن", "Create About Us services", 3),
        Define(Permissions.AboutUs.DeleteService, nameof(Permissions.AboutUs), "حذف خدمات من نحن نهائيًا", "Permanently delete About Us services", 4),
        Define(Permissions.SocialMedia.View, nameof(Permissions.SocialMedia), "عرض روابط التواصل الاجتماعي", "View social media links", 1),
        Define(Permissions.SocialMedia.Update, nameof(Permissions.SocialMedia), "تعديل روابط التواصل الاجتماعي", "Update social media links", 2),

        Define(Permissions.ContactInquiries.HardDelete, nameof(Permissions.ContactInquiries), "حذف استفسارات التواصل نهائياً", "Permanently delete contact inquiries", 2),
        Define(Permissions.ContactInquiries.View, nameof(Permissions.ContactInquiries), "عرض استفسارات التواصل", "View contact inquiries", 1),
    });

    public static IReadOnlyList<string> ActiveCodes { get; } = Array.AsReadOnly(Definitions
        .Where(permission => permission.IsActive).Select(permission => permission.Code).ToArray());

    private static readonly HashSet<string> Supported = ActiveCodes.ToHashSet(StringComparer.Ordinal);

    public static bool IsSupported(string code) => Supported.Contains(code);

    private static PermissionDefinition Define(string code, string module, string nameAr, string nameEn, int displayOrder)
        => new(code, module, nameAr, nameEn, $"السماح بـ{nameAr}", $"Allows the action: {nameEn}.", displayOrder, true);
}
