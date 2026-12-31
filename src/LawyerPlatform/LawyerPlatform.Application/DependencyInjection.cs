using BuildingBlock.Application.Abstraction;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Application.Features.AboutUs;
using LawyerPlatform.Application.Features.AccountLifecycle;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.Auth.PasswordChallenges;
using BuildingBlock.Application.Bootstrap;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using LawyerPlatform.Application.Features.Lawyers.Common;
using LawyerPlatform.Application.Features.AdminLawyers.Common;
using LawyerPlatform.Application.Features.ConsultationRequests.Create;
using LawyerPlatform.Application.Features.AdminClients.Common;
using LawyerPlatform.Application.Notifications.Email;
using LawyerPlatform.Application.Common.Validation;
using LawyerPlatform.Application.Features.BusinessExports;
using LawyerPlatform.Application.Behaviors;
using LawyerPlatform.Application.Features.LegalAgreementAcceptances;
using LawyerPlatform.Application.Features.Clients.Profile;
using LawyerPlatform.Application.Features.ConsultationRequests.CreateClient;
using LawyerPlatform.Application.Features.Lawyers.ConsultationSettings.Update;
using LawyerPlatform.Application.Features.Lawyers.ConsultationSettings.Common;
using LawyerPlatform.Application.Features.Lawyers.GetOwnProfile;
using LawyerPlatform.Application.Features.Lawyers.UpdateOwnProfile;
using LawyerPlatform.Application.Features.Lawyers.UpdateProfileImage;
using LawyerPlatform.Application.Features.Lawyers.UpsertPrimaryOffice;
using LawyerPlatform.Application.Features.Lawyers.ReplaceSpecializations;
using LawyerPlatform.Application.Features.Lawyers.UploadDocument;
using LawyerPlatform.Application.Features.Lawyers.DeleteDocument;
using LawyerPlatform.Application.Features.Lawyers.SubmitForApproval;
using LawyerPlatform.Application.Features.ConsultationRequests.Lawyer.UpdateStatus;

namespace LawyerPlatform.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddLawyerPlatformApplication(this IServiceCollection services)
    {
        ValidatorOptions.Global.LanguageManager = new ErrorMessageLanguageManager();

        services.AddMediatR(configuration =>
            configuration.RegisterServicesFromAssembly(AssemblyReference.Assembly));

        services.AddValidatorsFromAssembly(
            AssemblyReference.Assembly,
            includeInternalTypes: true);

        services.AddAdministrativeAuthorization();
        services.AddBuildingBlockApplicationBehaviors();
        services.AddScoped<LegalAgreementAcceptanceService>();
        services.AddLegalAgreementEnforcement<UpdateOwnClientProfileCommand, ClientOwnProfileResponse>();
        services.AddLegalAgreementEnforcement<CreateClientConsultationRequestCommand, CreateConsultationRequestResponse>();
        services.AddLegalAgreementEnforcement<UpdateLawyerConsultationSettingsCommand, LawyerConsultationSettingsResponse>();
        services.AddLegalAgreementEnforcement<UpdateOwnProfileCommand, LawyerOwnProfileResponse>();
        services.AddLegalAgreementEnforcement<UpdateProfileImageCommand, UpdateProfileImageResponse>();
        services.AddLegalAgreementEnforcement<UpsertPrimaryOfficeCommand, LawyerOfficeResponse>();
        services.AddLegalAgreementEnforcement<ReplaceSpecializationsCommand, ReplaceSpecializationsResponse>();
        services.AddLegalAgreementEnforcement<UploadDocumentCommand, LawyerDocumentResponse>();
        services.AddLegalAgreementEnforcement<DeleteDocumentCommand>();
        services.AddLegalAgreementEnforcement<SubmitForApprovalCommand, SubmitForApprovalResponse>();
        services.AddLegalAgreementEnforcement<UpdateLawyerConsultationStatusCommand, UpdateLawyerConsultationStatusResponse>();
        services.AddScoped<LawyerAggregateCompletionService>();
        services.AddScoped<AdminLawyerDecisionService>();
        services.AddScoped<LawyerDocumentReviewService>();
        services.AddScoped<ConsultationRequestCreationService>();
        services.AddScoped<AdminClientLifecycleService>();
        services.AddScoped<AccountOwner>();
        services.AddScoped<PermanentDeletionService>();
        services.AddScoped<AdministrativeAuditWriter>();
        services.AddScoped<AboutUsWrites>();
        services.AddSingleton<BusinessExportPermit>();
        services.AddScoped<PasswordChallengeService>();
        services.AddLegalAgreementEnforcement<Features.Reviews.CreateReviewCommand, Features.Reviews.ClientReview>();
        services.AddLegalAgreementEnforcement<Features.Reviews.EditReviewCommand, Features.Reviews.ClientReview>();
        services.AddScoped<Features.Reviews.ReviewStatisticsService>();
        services.AddScoped<EmailNotificationCoordinator>();
        services.AddSingleton<IEmailNotificationFactory, BilingualEmailNotificationFactory>();
        services.AddSingleton<IPasswordResetOtpEmailFactory, PasswordResetOtpEmailFactory>();

        return services;
    }
}
