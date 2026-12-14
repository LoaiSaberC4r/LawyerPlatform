namespace LawyerPlatform.Infrastructure.Options;

internal sealed class FileCleanupOptions
{
    public const string SectionName = "FileCleanup";
    public bool Enabled { get; set; } = true;
    public int BatchSize { get; set; } = 50;
    public int MaxAttempts { get; set; } = 10;
    public int PollingIntervalSeconds { get; set; } = 30;
    public int LeaseDurationMinutes { get; set; } = 5;
    public int InitialRetryDelaySeconds { get; set; } = 60;
    public int MaxRetryDelayMinutes { get; set; } = 60;

    public bool IsValid() => BatchSize is >= 1 and <= 500 && MaxAttempts is >= 1 and <= 30 &&
        PollingIntervalSeconds is >= 1 and <= 3600 && LeaseDurationMinutes is >= 1 and <= 120 &&
        MaxRetryDelayMinutes is >= 1 and <= 1440 && InitialRetryDelaySeconds >= 1 &&
        InitialRetryDelaySeconds <= MaxRetryDelayMinutes * 60;
}
