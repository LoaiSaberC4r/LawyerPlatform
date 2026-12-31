using System.Net.Mail;
using System.Text;
using BuildingBlock.Domain.Results;
using MediatR;
using BuildingBlock.Application.Exceptions;
using BuildingBlock.Application.Abstraction.Media;
using BuildingBlock.Infrastructure.Bootstrap;
using BuildingBlock.Infrastructure.EntityFrameworkCore.SqlServer;
using BuildingBlock.Infrastructure.Options;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Application.Abstractions.Consultations;
using LawyerPlatform.Application.Abstractions.ContactInquiries;
using LawyerPlatform.Application.Abstractions.Dashboards;
using LawyerPlatform.Application.Abstractions.Lawyers;
using LawyerPlatform.Application.Abstractions.LegalDocuments;
using LawyerPlatform.Domain.AboutUs;
using LawyerPlatform.Application.Features.AboutUs;
using LawyerPlatform.Infrastructure.AboutUs;
using LawyerPlatform.Application.Features.SocialMedia;
using LawyerPlatform.Infrastructure.SocialMedia;
using LawyerPlatform.Infrastructure.LegalDocuments;
using LawyerPlatform.Application.Abstractions.Media;
using LawyerPlatform.Application.Abstractions.ReferenceData;
using LawyerPlatform.Application.Security;
using LawyerPlatform.Application.Features.AccountLifecycle;
using LawyerPlatform.Application.Features.Administration;
using LawyerPlatform.Application.Features.BusinessExports;
using LawyerPlatform.Infrastructure.Administration;
using LawyerPlatform.Infrastructure.BusinessExports;
using LawyerPlatform.Application.Abstractions.Seeding;
using LawyerPlatform.Application.Features.Auth.Common;
using LawyerPlatform.Application.Notifications.Email;
using LawyerPlatform.Application.Persistence;
using LawyerPlatform.Infrastructure.Authentication;
using LawyerPlatform.Infrastructure.Consultations;
using LawyerPlatform.Infrastructure.ContactInquiries;
using LawyerPlatform.Infrastructure.Dashboards;
using LawyerPlatform.Infrastructure.Email;
using LawyerPlatform.Infrastructure.Lawyers;
using LawyerPlatform.Infrastructure.Media;
using LawyerPlatform.Infrastructure.Options;
using LawyerPlatform.Infrastructure.Persistence;
using LawyerPlatform.Infrastructure.ReferenceData;
using LawyerPlatform.Infrastructure.Retention;
using LawyerPlatform.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace LawyerPlatform.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddLawyerPlatformInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString("Database")
            ?? throw new InvalidOperationException("Connection string 'Database' is not configured.");

        var migrationsAssemblyName = typeof(LawyerPlatformDbContext)
            .Assembly
            .GetName()
            .Name
            ?? throw new InvalidOperationException("Unable to resolve the migrations assembly name.");

        services.AddSingleton<IExceptionToErrorMapper, LawyerPlatformUniqueConstraintExceptionMapper>();
        services.AddBuildingBlockEntityFrameworkCore<LawyerPlatformWritePersistence>();
        services.AddBuildingBlockInterceptors();
        services.AddBuildingBlockCaching();
        services.AddBuildingBlockPasswordHashing(configuration);
        services.AddBuildingBlockMedia(configuration);
        services.AddOptions<MediaStorageOptions>()
            .Configure<IHostEnvironment>((options, environment) =>
            {
                options.ContentRootPath = environment.ContentRootPath;
                options.RootPath = MediaStoragePathResolver.ResolveRoot(
                    options.RootPath,
                    environment.ContentRootPath);
            });
        services.AddSingleton<IMediaStoragePathResolver, MediaStoragePathResolver>();
        services.AddBuildingBlockFileSystemMediaStorage();
        services.AddBuildingBlockMailKitEmail(configuration);
        services.AddBuildingBlockSqlServerExceptionMapping();

        services.AddOptions<InitialSuperAdminOptions>()
            .Bind(configuration.GetSection(InitialSuperAdminOptions.SectionName))
            .Validate(ValidateInitialSuperAdmin, "Initial SuperAdmin options are invalid.")
            .ValidateOnStart();
        services.AddOptions<PasswordLifecycleOptions>()
            .Bind(configuration.GetSection(PasswordLifecycleOptions.SectionName))
            .Validate(options => options.ExpiryDays > 0, "Password expiry days must be greater than zero.")
            .ValidateOnStart();
        services.AddOptions<PasswordResetOptions>()
            .Bind(configuration.GetSection(PasswordResetOptions.SectionName))
            .Validate(ValidatePasswordReset, "Password reset options are invalid.")
            .ValidateOnStart();
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(ValidateJwt, "JWT options are invalid.")
            .ValidateOnStart();
        services.AddOptions<DatabaseInitializationOptions>()
            .Bind(configuration.GetSection(DatabaseInitializationOptions.SectionName));
        services.AddOptions<BusinessExportOptions>()
            .Bind(configuration.GetSection(BusinessExportOptions.SectionName))
            .Validate(options => options.MaxRecords is > 0 and <= 10_000 &&
                                 options.MaxConcurrentExports is > 0 and <= 2,
                "Business export limits must be within 1–10000 rows and 1–2 concurrent exports.")
            .ValidateOnStart();
        services.AddScoped<AboutUsImages>(provider =>
        {
            // Preserve the shared validator's required-scanner configuration check. About Us has its own format policy.
            _ = provider.GetRequiredService<IMediaUploadValidator>();
            return ActivatorUtilities.CreateInstance<AboutUsImages>(provider);
        });
        services.AddScoped<IAboutUsImages>(provider => provider.GetRequiredService<AboutUsImages>());
        services.Insert(0, ServiceDescriptor.Transient<IPipelineBehavior<UploadAboutUsImageCommand, Result<bool>>, AboutUsUploadExecution>());
        services.AddScoped<IAboutUsWriteStore, AboutUsWriteStore>();
        services.AddScoped<IAboutUsReader, AboutUsReader>();
        services.AddScoped<AboutUsHtml.Sanitizer, AboutUsHtmlSanitizer>();
        services.AddScoped<ISocialMediaWriteStore, SocialMediaWriteStore>();
        services.AddScoped<ILegalDocumentWriteStore, LegalDocumentWriteStore>();
        services.AddScoped<ILegalDocumentReadStore, LegalDocumentReadStore>();
        services.AddScoped<ILegalAgreementAcceptanceStore, LegalAgreementAcceptanceStore>();
        services.AddScoped<ILegalAgreementPublicationGuard, LegalAgreementPublicationGuard>();
        services.AddScoped<ILegalDocumentHtmlSanitizer, LegalDocumentHtmlSanitizer>();
        services.AddScoped<IBusinessExportDataReader, BusinessExportDataReader>();
        services.AddSingleton<IBusinessExportWriter, BusinessExportWriter>();
        services.AddOptions<LawyerDocumentOptions>()
            .Bind(configuration.GetSection(LawyerDocumentOptions.SectionName))
            .Validate(ValidateLawyerDocuments, "Lawyer document options are invalid.")
            .ValidateOnStart();
        services.AddOptions<ProfileImagesOptions>()
            .Bind(configuration.GetSection(ProfileImagesOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ProfileImagesOptions>, ProfileImagesOptionsValidator>();
        services.AddOptions<ConsultationSchedulingOptions>()
            .Bind(configuration.GetSection(ConsultationSchedulingOptions.SectionName))
            .Validate(
                options => ConsultationSchedulingTimeZone.CanResolve(options.TimeZoneId),
                "Consultation scheduling time zone is invalid.")
            .ValidateOnStart();
        services.AddOptions<DataRetentionOptions>()
            .Bind(configuration.GetSection(DataRetentionOptions.SectionName))
            .Validate(options => options.IsValid(), "Data retention options are invalid.")
            .ValidateOnStart();
        services.AddScoped<DataRetentionProcessor>();
        services.AddOptions<FileCleanupOptions>()
            .Bind(configuration.GetSection(FileCleanupOptions.SectionName))
            .Validate(settings => settings.IsValid(), "File cleanup options are invalid.")
            .ValidateOnStart();
        services.AddScoped<FileCleanupProcessor>();
        services.AddOptions<EmailOutboxOptions>()
            .Bind(configuration.GetSection(EmailOutboxOptions.SectionName))
            .Validate(
                options => options.PollingIntervalSeconds > 0 &&
                           options.BatchSize is > 0 and <= 100 &&
                           options.MaxAttempts is > 0 and <= 20 &&
                           options.ClaimLeaseSeconds >= 120,
                "Email outbox options are invalid.")
            .ValidateOnStart();
        services.AddOptions<EmailBrandingOptions>()
            .Bind(configuration.GetSection(EmailBrandingOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<EmailBrandingOptions>, EmailBrandingOptionsValidator>();
        services.AddOptions<FrontendUrlsOptions>()
            .Bind(configuration.GetSection(FrontendUrlsOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<FrontendUrlsOptions>, FrontendUrlsOptionsValidator>();
        services.AddOptions<ContactUsOptions>()
            .Bind(configuration.GetSection(ContactUsOptions.SectionName))
            .Validate(
                options => IsValidEmail(options.SupportEmail),
                "Contact Us options are invalid.")
            .ValidateOnStart();

        services.AddSingleton<IAccountIdentifierNormalizer, AccountIdentifierNormalizer>();
        services.AddSingleton<IPasswordLifecycleService, PasswordLifecycleService>();
        services.AddSingleton<IJwtProvider, JwtProvider>();
        services.AddSingleton<IPasswordResetPolicy, PasswordResetPolicy>();
        services.AddSingleton<IPasswordResetSecretGenerator, PasswordResetSecretGenerator>();
        services.AddSingleton<IPasswordResetTokenHasher, PasswordResetTokenHasher>();
        services.AddScoped<IUserAuthenticationStateReader, UserAuthenticationStateReader>();
        services.AddScoped<IEffectivePermissionReader, EffectivePermissionReader>();
        services.AddScoped<IAdministrationReader, AdministrationReader>();
        services.AddScoped<IAdministrationPersistence, AdministrationPersistence>();
        services.AddScoped<Application.Features.Reviews.IReviewStore, Reviews.ReviewStore>();
        services.AddScoped<IAccountLifecycleStore, AccountLifecycleStore>();
        services.AddScoped<IHardDeleteStore, HardDeleteStore>();
        services.AddScoped<IModuleDeletionStore, ModuleDeletionStore>();
        AddDeletionExecution<HardDeleteCommand>(services);
        AddDeletionExecution<ConfirmAccountDeletionCommand>(services);
        AddDeletionExecution<DeleteModuleRecordCommand>(services);
        AddDeletionExecution<HardDeleteLawyerDocumentCommand>(services);
        services.AddScoped<IPasswordChallengePersistence, PasswordChallengePersistence>();
        services.AddSingleton<ILawyerDocumentPolicy, LawyerDocumentPolicy>();
        services.AddSingleton<IProfileImagePathResolver, ProfileImagePathResolver>();
        services.AddSingleton<IConsultationReferenceNumberGenerator, ConsultationReferenceNumberGenerator>();
        services.AddSingleton<IConsultationSchedulingTimeZone, ConsultationSchedulingTimeZone>();
        services.AddSingleton<IContactUsRecipientProvider, ContactUsRecipientProvider>();
        services.AddScoped<IConsultationAggregatePersistence, ConsultationAggregatePersistence>();
        services.AddScoped<IConsultationRequestCreationPersistence, ConsultationRequestCreationPersistence>();
        services.AddScoped<IDashboardStatisticsReader, DashboardStatisticsReader>();
        services.AddScoped<IReferenceDataIdGenerator, SqlServerReferenceDataIdGenerator>();
        services.AddSingleton<StoredFileReader>();
        services.AddSingleton<IStoredFileReader>(provider => provider.GetRequiredService<StoredFileReader>());
        services.AddSingleton<IStoredFileAvailability>(provider => provider.GetRequiredService<StoredFileReader>());
        services.AddScoped<IConcurrencyTokenManager, ConcurrencyTokenManager>();
        services.AddScoped<ILawyerDocumentVerificationHistoryReader, LawyerDocumentVerificationHistoryReader>();
        services.AddScoped<ILawyerAggregatePersistence, LawyerAggregatePersistence>();
        services.AddScoped<IEmailNotificationOutbox, EmailNotificationOutbox>();
        services.AddSingleton<IEmailBrandingProvider, EmailBrandingProvider>();
        services.AddSingleton<IFrontendUrlsProvider, FrontendUrlsProvider>();
        services.AddScoped<EmailOutboxProcessor>();

        services.AddScoped<EgyptLocationSeedCoordinator>();
        //services.AddScoped<ISeeder, SuperAdminSeeder>();
        //services.AddScoped<ISeeder, GovernorateSeeder>();
        //services.AddScoped<ISeeder, CitySeeder>();
        //services.AddScoped<ISeeder, AreaSeeder>();
        services.AddScoped<ISeeder, LegalSpecializationSeeder>();
        services.AddScoped<PermissionCatalogSeeder>();
        services.AddScoped<ISeeder>(provider => provider.GetRequiredService<PermissionCatalogSeeder>());
        services.AddScoped<IEnsureSeeding, EnsureSeeding>();
        services.AddSingleton<IDatabaseMigrationService, EfCoreDatabaseMigrationService>();
        services.AddHostedService<DatabaseInitializationHostedService>();
        services.AddHostedService<EmailOutboxBackgroundService>();
        services.AddHostedService<FileCleanupBackgroundService>();
        services.AddHostedService<DataRetentionBackgroundService>();

        services.AddDbContext<LawyerPlatformDbContext>((serviceProvider, options) =>
            options
                .UseSqlServer(connectionString, sql =>
                    sql.MigrationsAssembly(migrationsAssemblyName))
                .UseBuildingBlockInterceptors(serviceProvider));

        services.AddBuildingBlockDbContext<LawyerPlatformReadPersistence, LawyerPlatformDbContext>();
        services.AddBuildingBlockDbContext<LawyerPlatformWritePersistence, LawyerPlatformDbContext>();

        return services;
    }

    public static async Task SynchronizePermissionCatalogAsync(this IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PermissionCatalogSeeder>().SeedAsync(cancellationToken);
    }

    public static string GetLawyerPlatformMediaStorageRoot(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetRequiredService<IMediaStoragePathResolver>().RootPath;
    }

    private static void AddDeletionExecution<T>(IServiceCollection services) where T : IPermanentDeletionCommand =>
        services.Insert(0, ServiceDescriptor.Transient<IPipelineBehavior<T, Result<bool>>, HardDeleteExecution<T>>());

    private static bool ValidateInitialSuperAdmin(InitialSuperAdminOptions options)
        => !options.Enabled ||
           options.Id != Guid.Empty &&
           UserNameRules.IsValid(options.UserName) &&
           MailAddress.TryCreate(options.Email, out _) &&
           !string.IsNullOrWhiteSpace(options.PhoneNumber) &&
           !string.IsNullOrWhiteSpace(options.Password);

    private static bool ValidateJwt(JwtOptions options)
        => !string.IsNullOrWhiteSpace(options.Issuer) &&
           !string.IsNullOrWhiteSpace(options.Audience) &&
           options.Key.Length >= 64 &&
           options.AccessTokenExpirationMinutes > 0 &&
           options.ManagementTokenExpirationMinutes is > 0 and <= 30 &&
           options.RestrictedAdminTokenExpirationMinutes is > 0 and <= 15;

    private static bool ValidatePasswordReset(PasswordResetOptions options)
        => options.DeletionRateWindowMinutes is > 0 and <= 60 &&
           options.OtpLength is >= 6 and <= 12 &&
           options.OtpExpirationMinutes is > 0 and <= 30 &&
           options.MaximumVerificationAttempts is > 0 and <= 10 &&
           options.ResendCooldownSeconds is >= 30 and <= 3600 &&
           options.ResetTokenExpirationMinutes is > 0 and <= 60 &&
           Encoding.UTF8.GetByteCount(options.HmacSecret) >= 32 &&
           !options.HmacSecret.StartsWith("replace-with", StringComparison.OrdinalIgnoreCase);

    private static bool ValidateLawyerDocuments(LawyerDocumentOptions options)
        => options.MaximumFileSizeBytes > 0 &&
           options.RequiredDocumentTypes.All(value => !string.IsNullOrWhiteSpace(value)) &&
           options.RequiredDocumentTypes.Distinct(StringComparer.OrdinalIgnoreCase).Count() == options.RequiredDocumentTypes.Length &&
           options.AllowedExtensions.Length > 0 &&
           options.AllowedExtensions.All(value => value.StartsWith('.') && !value.Contains('/') && !value.Contains('\\')) &&
           options.AllowedContentTypes.Length > 0 &&
           options.AllowedContentTypes.All(value => !string.IsNullOrWhiteSpace(value));

    private static bool IsValidEmail(string value)
        => !string.IsNullOrWhiteSpace(value) &&
           value.Length <= 320 &&
           !value.Contains('\r', StringComparison.Ordinal) &&
           !value.Contains('\n', StringComparison.Ordinal) &&
           MailAddress.TryCreate(value.Trim(), out var address) &&
           string.Equals(address.Address, value.Trim(), StringComparison.OrdinalIgnoreCase);
}
