namespace LawyerPlatform.Application.Security;

public static class Permissions
{
    public static class Dashboard
    {
        public const string View = "Dashboard.View";
    }

    public static class Lawyers
    {
        public const string View = "Lawyers.View";
        public const string ViewDocuments = "Lawyers.ViewDocuments";
        public const string VerifyDocuments = "Lawyers.VerifyDocuments";
        public const string RejectDocuments = "Lawyers.RejectDocuments";
        public const string Approve = "Lawyers.Approve";
        public const string Reject = "Lawyers.Reject";
        public const string RequestChanges = "Lawyers.RequestChanges";
        public const string Suspend = "Lawyers.Suspend";
        public const string Reactivate = "Lawyers.Reactivate";
        public const string Export = "Lawyers.Export";
    }

    public static class Clients
    {
        public const string View = "Clients.View";
        public const string Suspend = "Clients.Suspend";
        public const string Reactivate = "Clients.Reactivate";
        public const string Export = "Clients.Export";
    }

    public static class Consultations
    {
        public const string View = "Consultations.View";
        public const string UpdateStatus = "Consultations.UpdateStatus";
        public const string Export = "Consultations.Export";
    }

    public static class Governorates
    {
        public const string View = "Governorates.View";
        public const string HardDelete = "Governorates.HardDelete";
        public const string Create = "Governorates.Create";
        public const string Update = "Governorates.Update";
        public const string Activate = "Governorates.Activate";
        public const string Deactivate = "Governorates.Deactivate";
    }

    public static class Cities
    {
        public const string View = "Cities.View";
        public const string HardDelete = "Cities.HardDelete";
        public const string Create = "Cities.Create";
        public const string Update = "Cities.Update";
        public const string Activate = "Cities.Activate";
        public const string Deactivate = "Cities.Deactivate";
    }

    public static class Areas
    {
        public const string View = "Areas.View";
        public const string HardDelete = "Areas.HardDelete";
        public const string Create = "Areas.Create";
        public const string Update = "Areas.Update";
        public const string Activate = "Areas.Activate";
        public const string Deactivate = "Areas.Deactivate";
    }

    public static class LegalSpecializations
    {
        public const string View = "LegalSpecializations.View";
        public const string HardDelete = "LegalSpecializations.HardDelete";
        public const string Create = "LegalSpecializations.Create";
        public const string Update = "LegalSpecializations.Update";
        public const string Activate = "LegalSpecializations.Activate";
        public const string Deactivate = "LegalSpecializations.Deactivate";
    }

    public static class ContactInquiries
    {
        public const string View = "ContactInquiries.View";
        public const string HardDelete = "ContactInquiries.HardDelete";
    }

    public static class AgreementAcceptances
    {
        public const string View = "AgreementAcceptances.View";
    }

    public static class Reviews
    {
        public const string View = "Reviews.View";
        public const string Moderate = "Reviews.Moderate";
        public const string ViewReviewerIdentity = "Reviews.ViewReviewerIdentity";
    }

    public static class AboutUs
    {
        public const string View = "AboutUs.View";
        public const string Update = "AboutUs.Update";
        public const string CreateService = "AboutUs.CreateService";
        public const string DeleteService = "AboutUs.DeleteService";
    }

    public static class SocialMedia
    {
        public const string View = "SocialMedia.View";
        public const string Update = "SocialMedia.Update";
    }

    public static class LegalDocuments
    {
        public const string View = "LegalDocuments.View";
        public const string HardDeleteDraft = "LegalDocuments.HardDeleteDraft";
        public const string Create = "LegalDocuments.Create";
        public const string Update = "LegalDocuments.Update";
        public const string Publish = "LegalDocuments.Publish";
        public const string Deactivate = "LegalDocuments.Deactivate";
        public const string DeleteDraft = "LegalDocuments.DeleteDraft";
    }
}
