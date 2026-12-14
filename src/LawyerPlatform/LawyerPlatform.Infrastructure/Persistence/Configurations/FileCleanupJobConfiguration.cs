using BuildingBlock.Infrastructure.Persistence;
using LawyerPlatform.Infrastructure.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LawyerPlatform.Infrastructure.Persistence.Configurations;

internal sealed class FileCleanupJobConfiguration : IWriteEntityConfiguration<FileCleanupJob>
{
    public void ConfigureAggregate(EntityTypeBuilder<FileCleanupJob> builder)
    {
        builder.ToTable("FileCleanupJobs");
        builder.HasKey(job => job.Id);
        builder.Property(job => job.StorageKey).HasMaxLength(500);
        builder.Property(job => job.EntityType).HasMaxLength(80);
        builder.Property(job => job.CorrelationId).HasMaxLength(64);
        builder.Property(job => job.LastErrorCode).HasMaxLength(80);
        builder.Property(job => job.RowVersion).IsRowVersion();
        builder.HasIndex(job => new { job.EntityId, job.StorageKey }).IsUnique();
        builder.HasIndex(job => new { job.Status, job.NextAttemptOnUtc });
        builder.HasIndex(job => new { job.Status, job.LeaseExpiresOnUtc });
        builder.HasIndex(job => new { job.Status, job.CreatedOnUtc });
        builder.HasIndex(job => new { job.Status, job.CompletedOnUtc, job.Id });
    }
}
