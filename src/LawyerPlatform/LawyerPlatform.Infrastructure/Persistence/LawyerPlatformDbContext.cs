using BuildingBlock.Infrastructure.Extensions;
using BuildingBlock.Infrastructure.Persistence;
using LawyerPlatform.Domain.AboutUs;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using LawyerPlatform.Domain.Clients;
using LawyerPlatform.Domain.Consultations;
using LawyerPlatform.Domain.ContactInquiries;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.LegalDocuments;
using LawyerPlatform.Domain.ReferenceData;
using LawyerPlatform.Domain.SocialMedia;
using LawyerPlatform.Domain.Reviews;
using LawyerPlatform.Infrastructure.Email;
using LawyerPlatform.Infrastructure.Media;
using LawyerPlatform.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace LawyerPlatform.Infrastructure.Persistence;

public sealed class LawyerPlatformDbContext(DbContextOptions<LawyerPlatformDbContext> options)
    : DbContext(options)
{
    internal DbSet<FileCleanupJob> FileCleanupJobs => Set<FileCleanupJob>();
    internal DbSet<LegalAgreementSubject> LegalAgreementSubjects => Set<LegalAgreementSubject>();
    public DbSet<UserAccount> UserAccounts => Set<UserAccount>();
    public DbSet<PasswordResetChallenge> PasswordResetChallenges => Set<PasswordResetChallenge>();
    public DbSet<AdministratorProfile> AdministratorProfiles => Set<AdministratorProfile>();
    public DbSet<AdministrativeRole> AdministrativeRoles => Set<AdministrativeRole>();
    public DbSet<AdministratorRole> AdministratorRoles => Set<AdministratorRole>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<AdministrativeRolePermission> AdministrativeRolePermissions => Set<AdministrativeRolePermission>();
    public DbSet<AdministrativeAuditLog> AdministrativeAuditLogs => Set<AdministrativeAuditLog>();
    public DbSet<ClientProfile> ClientProfiles => Set<ClientProfile>();
    public DbSet<LawyerProfile> LawyerProfiles => Set<LawyerProfile>();
    public DbSet<Governorate> Governorates => Set<Governorate>();
    public DbSet<City> Cities => Set<City>();
    public DbSet<Area> Areas => Set<Area>();
    public DbSet<LegalSpecialization> LegalSpecializations => Set<LegalSpecialization>();
    public DbSet<LawyerOffice> LawyerOffices => Set<LawyerOffice>();
    public DbSet<LawyerSpecialization> LawyerSpecializations => Set<LawyerSpecialization>();
    public DbSet<AboutUsSection> AboutUsSections => Set<AboutUsSection>();
    public DbSet<AboutUsService> AboutUsServices => Set<AboutUsService>();
    public DbSet<SocialMediaLink> SocialMediaLinks => Set<SocialMediaLink>();
    public DbSet<LegalDocument> LegalDocuments => Set<LegalDocument>();
    public DbSet<LegalDocumentVersion> LegalDocumentVersions => Set<LegalDocumentVersion>();
    public DbSet<LegalAgreementAcceptance> LegalAgreementAcceptances => Set<LegalAgreementAcceptance>();
    public DbSet<LawyerDocument> LawyerDocuments => Set<LawyerDocument>();
    public DbSet<LawyerDocumentVerificationHistory> LawyerDocumentVerificationHistories => Set<LawyerDocumentVerificationHistory>();
    public DbSet<LawyerApprovalStatusHistory> LawyerApprovalStatusHistory => Set<LawyerApprovalStatusHistory>();
    public DbSet<LawyerConsultationSettings> LawyerConsultationSettings => Set<LawyerConsultationSettings>();
    public DbSet<LawyerAvailability> LawyerAvailabilities => Set<LawyerAvailability>();
    public DbSet<LawyerReview> LawyerReviews => Set<LawyerReview>();
    public DbSet<LawyerReviewHistory> LawyerReviewHistories => Set<LawyerReviewHistory>();
    public DbSet<LawyerStatistics> LawyerStatistics => Set<LawyerStatistics>();
    public DbSet<ConsultationRequest> ConsultationRequests => Set<ConsultationRequest>();
    public DbSet<ConsultationRequestStatusHistory> ConsultationRequestStatusHistory => Set<ConsultationRequestStatusHistory>();
    public DbSet<ContactInquiry> ContactInquiries => Set<ContactInquiry>();
    internal DbSet<EmailOutboxReceipt> EmailOutboxReceipts => Set<EmailOutboxReceipt>();
    public DbSet<EmailOutboxMessage> EmailOutboxMessages => Set<EmailOutboxMessage>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureAppendOnlyEvidence();
        ReserveSubjectIds();
        PrepareSqliteRowVersions();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureAppendOnlyEvidence();
        ReserveSubjectIds();
        PrepareSqliteRowVersions();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyWriteConfigurations(typeof(LawyerPlatformDbContext).Assembly);
        modelBuilder.Entity<LegalAgreementSubject>(subject =>
        {
            subject.ToTable("LegalAgreementSubjects");
            subject.HasKey(item => item.Id);
            subject.Property(item => item.Id).ValueGeneratedNever();
        });
        modelBuilder.Entity<EmailOutboxReceipt>(receipt =>
        {
            receipt.ToTable("EmailOutboxReceipts");
            receipt.HasKey(item => item.KeyHash);
            receipt.Property(item => item.KeyHash).HasMaxLength(64).IsUnicode(false).ValueGeneratedNever();
        });
        modelBuilder.ApplySoftDeleteQueryFilter();

        if (string.Equals(Database.ProviderName, "Microsoft.EntityFrameworkCore.SqlServer", StringComparison.Ordinal))
        {
            modelBuilder.HasSequence<int>(
                    LawyerPlatformDatabaseObjectNames.GovernorateIdSequence,
                    LawyerPlatformDatabaseObjectNames.Schema)
                .StartsAt(LawyerPlatformDatabaseObjectNames.GovernorateIdSequenceStart);
            modelBuilder.HasSequence<int>(
                    LawyerPlatformDatabaseObjectNames.CityIdSequence,
                    LawyerPlatformDatabaseObjectNames.Schema)
                .StartsAt(LawyerPlatformDatabaseObjectNames.CityIdSequenceStart);
            modelBuilder.HasSequence<int>(
                    LawyerPlatformDatabaseObjectNames.AreaIdSequence,
                    LawyerPlatformDatabaseObjectNames.Schema)
                .StartsAt(LawyerPlatformDatabaseObjectNames.AreaIdSequenceStart);
            modelBuilder.HasSequence<int>(
                    LawyerPlatformDatabaseObjectNames.LegalSpecializationIdSequence,
                    LawyerPlatformDatabaseObjectNames.Schema)
                .StartsAt(LawyerPlatformDatabaseObjectNames.LegalSpecializationIdSequenceStart);
        }

        var sqlite = string.Equals(Database.ProviderName, "Microsoft.EntityFrameworkCore.Sqlite", StringComparison.Ordinal);
        AboutUsSectionConfiguration.Seed(modelBuilder, sqlite);
        SocialMediaLinkConfiguration.Seed(modelBuilder.Entity<SocialMediaLink>(), sqlite);
        LegalDocumentConfiguration.Seed(modelBuilder.Entity<LegalDocument>(), sqlite);
        if (sqlite)
        {
            LegalAgreementAcceptanceConfiguration.ConfigureSqlite(modelBuilder.Entity<LegalAgreementAcceptance>());
            LawyerDocumentConfiguration.ConfigureSqlite(modelBuilder.Entity<LawyerDocument>());
            LawyerDocumentVerificationHistoryConfiguration.ConfigureSqlite(modelBuilder.Entity<LawyerDocumentVerificationHistory>());
            ConfigureSqliteConcurrencyFallback(modelBuilder);
        }
    }

    private static void ConfigureSqliteConcurrencyFallback(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LawyerStatistics>().Property(s => s.AverageRating).HasConversion<double>();
        modelBuilder.Entity<Governorate>()
            .Property(item => item.NameEn)
            .UseCollation("NOCASE");
        modelBuilder.Entity<City>()
            .Property(item => item.NameEn)
            .UseCollation("NOCASE");
        modelBuilder.Entity<Area>()
            .Property(item => item.NameEn)
            .UseCollation("NOCASE");
        modelBuilder.Entity<LegalSpecialization>()
            .Property(item => item.NameEn)
            .UseCollation("NOCASE");

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var rowVersion = entityType.FindProperty("RowVersion");
            if (rowVersion is null)
            {
                continue;
            }

            rowVersion.ValueGenerated = ValueGenerated.Never;
            rowVersion.SetBeforeSaveBehavior(PropertySaveBehavior.Save);
            rowVersion.SetAfterSaveBehavior(PropertySaveBehavior.Save);
        }
    }

    private void ReserveSubjectIds()
    {
        // Insert once per new identity, even if the account has not yet accepted a publication.
        // Retrying an unsaved registration may already have staged its reservation.
        var ids = ChangeTracker.Entries<UserAccount>().Where(entry => entry.State == EntityState.Added)
            .Select(entry => entry.Entity.Id).ToArray();
        if (ids.Length == 0) return;

        var staged = ChangeTracker.Entries<LegalAgreementSubject>().Where(entry => entry.State == EntityState.Added)
            .Select(entry => entry.Entity.Id);
        LegalAgreementSubjects.AddRange(ids.Except(staged).Select(id => new LegalAgreementSubject(id)).ToArray());
    }

    private void EnsureAppendOnlyEvidence()
    {
        ChangeTracker.DetectChanges();
        if (ChangeTracker.Entries().Any(entry => entry.Entity is LawyerReviewHistory or AdministrativeAuditLog or LegalAgreementSubject or EmailOutboxReceipt &&
            entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Administrative audit and historical identities are append-only.");
        }

        if (ChangeTracker.Entries<LegalAgreementAcceptance>().Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Legal agreement evidence is append-only.");
        }

        if (ChangeTracker.Entries<LawyerDocumentVerificationHistory>().Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Lawyer document review evidence is append-only.");
        }
    }

    private void PrepareSqliteRowVersions()
    {
        if (!string.Equals(Database.ProviderName, "Microsoft.EntityFrameworkCore.Sqlite", StringComparison.Ordinal))
        {
            return;
        }

        foreach (var entry in ChangeTracker.Entries().Where(entry => entry.State is EntityState.Added or EntityState.Modified))
        {
            var rowVersion = entry.Metadata.FindProperty("RowVersion");
            if (rowVersion is not null)
            {
                entry.Property("RowVersion").CurrentValue = Guid.NewGuid().ToByteArray()[..8];
            }
        }
    }
}
