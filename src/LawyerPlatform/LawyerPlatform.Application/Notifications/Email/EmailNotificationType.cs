namespace LawyerPlatform.Application.Notifications.Email;

public enum EmailNotificationType
{
    LawyerSubmittedForApproval = 1,
    LawyerApproved = 2,
    LawyerChangesRequested = 3,
    LawyerRejected = 4,
    LawyerSuspended = 5,
    LawyerReactivated = 6,
    ConsultationRequestCreatedForLawyer = 7,
    ConsultationRequestCreatedConfirmation = 8,
    ConsultationUnderReview = 9,
    ConsultationApproved = 10,
    ConsultationRejected = 11,
    ConsultationCompleted = 12,
    ClientSuspended = 13,
    ClientReactivated = 14,
    LawyerRegistrationWelcome = 15,
    ClientRegistrationWelcome = 16,
    ContactInquirySupportNotification = 17,
    ContactInquiryConfirmation = 18,
    ReviewFirstPublished = 19,
    ReviewApproved = 20,
    ReviewRejected = 21,
    ReviewHidden = 22
}
