namespace LawyerPlatform.Infrastructure.Media;

internal enum FileCleanupJobStatus
{
    Pending = 1,
    Processing = 2,
    Completed = 3,
    Failed = 4
}

internal sealed class FileCleanupJob
{
    private FileCleanupJob() { }

    public FileCleanupJob(string storageKey, string entityType, Guid entityId, string correlationId, DateTime now,
        Guid? storageOwnerId = null)
    {
        Id = Guid.NewGuid();
        StorageKey = storageKey.Replace('\\', '/');
        EntityType = entityType;
        EntityId = entityId;
        StorageOwnerId = storageOwnerId;
        CorrelationId = correlationId;
        Status = FileCleanupJobStatus.Pending;
        CreatedOnUtc = NextAttemptOnUtc = now;
    }

    public Guid Id { get; private set; }
    public string StorageKey { get; private set; } = string.Empty;
    public string EntityType { get; private set; } = string.Empty;
    public Guid EntityId { get; private set; }
    public Guid? StorageOwnerId { get; private set; }
    public FileCleanupJobStatus Status { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTime CreatedOnUtc { get; private set; }
    public DateTime NextAttemptOnUtc { get; private set; }
    public DateTime? LastAttemptOnUtc { get; private set; }
    public DateTime? LeaseExpiresOnUtc { get; private set; }
    public Guid? ProcessingToken { get; private set; }
    public DateTime? CompletedOnUtc { get; private set; }
    public string? LastErrorCode { get; private set; }
    public string CorrelationId { get; private set; } = string.Empty;
    public byte[] RowVersion { get; private set; } = [];
}
