namespace LawyerPlatform.Infrastructure.Options;

internal sealed class DataRetentionOptions
{
    public const string SectionName = "DataRetention";
    public bool Enabled { get; set; }
    public bool DryRun { get; set; } = true;
    public int ExecutionIntervalHours { get; set; } = 24;
    public int BatchSize { get; set; } = 500;
    public ChallengePolicy PasswordChallenges { get; set; } = new();
    public MailPolicy EmailOutbox { get; set; } = new();
    public JobPolicy FileCleanupJobs { get; set; } = new();
    public TemporaryPolicy TemporaryFiles { get; set; } = new();

    public bool IsValid() => ExecutionIntervalHours is >= 1 and <= 720 && BatchSize is >= 1 and <= 1000 &&
        PasswordChallenges.RetentionDays is >= 1 and <= 3650 &&
        EmailOutbox.SentRetentionDays is >= 1 and <= 3650 &&
        EmailOutbox.ReviewedFailedRetentionDays is >= 90 and <= 3650 &&
        EmailOutbox.CancelledRetentionDays is >= 1 and <= 3650 &&
        FileCleanupJobs.CompletedRetentionDays is >= 1 and <= 3650 &&
        TemporaryFiles.RetentionHours is >= 24 and <= 87600;

    public sealed class ChallengePolicy
    {
        public bool Enabled { get; set; } = true;
        public int RetentionDays { get; set; } = 7;
    }

    public sealed class MailPolicy
    {
        public bool Enabled { get; set; } = true;
        public int SentRetentionDays { get; set; } = 30;
        public bool FailedCleanupEnabled { get; set; }
        public int ReviewedFailedRetentionDays { get; set; } = 90;
        public bool CancelledCleanupEnabled { get; set; }
        public int CancelledRetentionDays { get; set; } = 30;
    }

    public sealed class JobPolicy
    {
        public bool Enabled { get; set; } = true;
        public int CompletedRetentionDays { get; set; } = 30;
    }

    public sealed class TemporaryPolicy
    {
        public bool Enabled { get; set; }
        public int RetentionHours { get; set; } = 24;
    }
}
