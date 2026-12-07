using BuildingBlock.Infrastructure.Persistence;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Administration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LawyerPlatform.Infrastructure.Persistence.Configurations;

internal sealed class AdministratorProfileConfiguration : IWriteEntityConfiguration<AdministratorProfile>
{
    public void ConfigureAggregate(EntityTypeBuilder<AdministratorProfile> builder)
    {
        builder.ToTable("AdministratorProfiles");
        builder.Property(profile => profile.FullName).HasMaxLength(200);
        builder.Property(profile => profile.RowVersion).IsRowVersion();
        builder.HasOne<UserAccount>().WithOne().HasForeignKey<AdministratorProfile>(profile => profile.UserAccountId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(profile => profile.UserAccountId).IsUnique();
        builder.HasIndex(profile => new { profile.CreatedOnUtc, profile.Id });
        builder.HasMany(profile => profile.Roles).WithOne().HasForeignKey(assignment => assignment.AdministratorProfileId)
            .OnDelete(DeleteBehavior.ClientCascade);
        builder.Navigation(profile => profile.Roles).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class AdministrativeRoleConfiguration : IWriteEntityConfiguration<AdministrativeRole>
{
    public void ConfigureAggregate(EntityTypeBuilder<AdministrativeRole> builder)
    {
        builder.ToTable("AdministrativeRoles");
        builder.Property(role => role.NameAr).HasMaxLength(150);
        builder.Property(role => role.NameEn).HasMaxLength(150);
        builder.Property(role => role.NormalizedNameAr).HasMaxLength(150);
        builder.Property(role => role.NormalizedNameEn).HasMaxLength(150);
        builder.Property(role => role.DescriptionAr).HasMaxLength(1000);
        builder.Property(role => role.DescriptionEn).HasMaxLength(1000);
        builder.Property(role => role.RowVersion).IsRowVersion();
        builder.HasIndex(role => role.NormalizedNameAr).IsUnique().HasDatabaseName("UX_AdministrativeRoles_NormalizedNameAr");
        builder.HasIndex(role => role.NormalizedNameEn).IsUnique().HasDatabaseName("UX_AdministrativeRoles_NormalizedNameEn");
        builder.HasMany(role => role.Permissions).WithOne().HasForeignKey(assignment => assignment.AdministrativeRoleId)
            .OnDelete(DeleteBehavior.ClientCascade);
        builder.Navigation(role => role.Permissions).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class AdministratorRoleConfiguration : IWriteEntityConfiguration<AdministratorRole>
{
    public void ConfigureAggregate(EntityTypeBuilder<AdministratorRole> builder)
    {
        builder.ToTable("AdministratorRoles");
        builder.HasKey(assignment => new { assignment.AdministratorProfileId, assignment.AdministrativeRoleId });
        builder.HasOne<AdministrativeRole>().WithMany().HasForeignKey(assignment => assignment.AdministrativeRoleId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(assignment => assignment.AdministrativeRoleId);
    }
}

internal sealed class AdministrativeRolePermissionConfiguration : IWriteEntityConfiguration<AdministrativeRolePermission>
{
    public void ConfigureAggregate(EntityTypeBuilder<AdministrativeRolePermission> builder)
    {
        builder.ToTable("AdministrativeRolePermissions");
        builder.HasKey(assignment => new { assignment.AdministrativeRoleId, assignment.PermissionId });
        builder.HasOne<Permission>().WithMany().HasForeignKey(assignment => assignment.PermissionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PermissionConfiguration : IWriteEntityConfiguration<Permission>
{
    public void ConfigureAggregate(EntityTypeBuilder<Permission> builder)
    {
        builder.ToTable("Permissions");
        builder.Property(permission => permission.Code).HasMaxLength(100);
        builder.Property(permission => permission.Module).HasMaxLength(60);
        builder.Property(permission => permission.NameAr).HasMaxLength(150);
        builder.Property(permission => permission.NameEn).HasMaxLength(150);
        builder.Property(permission => permission.DescriptionAr).HasMaxLength(500);
        builder.Property(permission => permission.DescriptionEn).HasMaxLength(500);
        builder.HasIndex(permission => permission.Code).IsUnique();
        builder.HasIndex(permission => new { permission.Module, permission.IsActive });
    }
}

internal sealed class AdministrativeAuditLogConfiguration : IWriteEntityConfiguration<AdministrativeAuditLog>
{
    public void ConfigureAggregate(EntityTypeBuilder<AdministrativeAuditLog> builder)
    {
        builder.ToTable("AdministrativeAuditLogs");
        builder.Property(log => log.Action).HasMaxLength(100);
        builder.Property(log => log.EntityType).HasMaxLength(80);
        builder.Property(log => log.EntityId).HasMaxLength(64);
        builder.Property(log => log.CorrelationId).HasMaxLength(64);
        builder.Property(log => log.OldValues).HasMaxLength(4000);
        builder.Property(log => log.NewValues).HasMaxLength(4000);
        builder.HasIndex(log => new { log.ActorUserId, log.CreatedOnUtc });
        builder.HasIndex(log => new { log.EntityType, log.EntityId, log.CreatedOnUtc });
        builder.HasIndex(log => new { log.CreatedOnUtc, log.Id });
    }
}
