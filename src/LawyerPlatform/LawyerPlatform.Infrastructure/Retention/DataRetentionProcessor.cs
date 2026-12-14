using System.Diagnostics;
using System.Diagnostics.Metrics;
using BuildingBlock.Application.Time;
using LawyerPlatform.Application.Abstractions.Authentication;
using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Infrastructure.Email;
using LawyerPlatform.Infrastructure.Media;
using LawyerPlatform.Infrastructure.Options;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LawyerPlatform.Infrastructure.Retention;

internal sealed record RetentionResult(long PasswordChallengesEligible, long EmailOutboxEligible,
    long FileCleanupJobsEligible, long TemporaryFilesEligible, long DeletedRecords, long DeletedFiles);

internal sealed partial class DataRetentionProcessor(LawyerPlatformDbContext db, IOptions<DataRetentionOptions> options,
    IPasswordResetPolicy passwordPolicy, IMediaStoragePathResolver paths, IDateTimeProvider clock,
    ILogger<DataRetentionProcessor> logger)
{
    private readonly DataRetentionOptions _settings = options.Value;
    private static readonly Meter Meter = new("LawyerPlatform.DataRetention");
    private static readonly Counter<long> Executions = Meter.CreateCounter<long>("data_retention_execution_total");
    private static readonly Counter<long> Deleted = Meter.CreateCounter<long>("data_retention_deleted_records_total");
    private static readonly Counter<long> Failures = Meter.CreateCounter<long>("data_retention_failed_total");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("data_retention_duration_seconds");
    private static readonly Gauge<long> LastSuccess = Meter.CreateGauge<long>("data_retention_last_success_timestamp");
    private static readonly Gauge<long> Eligible = Meter.CreateGauge<long>("data_retention_eligible_records");

    public async Task<RetentionResult?> RunAsync(CancellationToken ct)
    {
        if (!_settings.Enabled) return null;
        if (!db.Database.IsSqlServer() || db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Retention requires its own SQL Server session.");

        // A session lock spans independent, short batch transactions. Closing a failed session
        // releases ownership. Never hold a database transaction while enumerating files.
        await db.Database.OpenConnectionAsync(ct);
        var acquired = false;
        var started = Stopwatch.GetTimestamp();
        try
        {
            var result = await db.Database.SqlQueryRaw<int>("""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource = N'LawyerPlatform.DataRetention',
                    @LockMode = N'Exclusive', @LockOwner = N'Session', @LockTimeout = 0;
                SELECT @result AS [Value];
                """).ToListAsync(ct);
            if (result.Single() == -1)
            {
                Skipped(logger);
                return null;
            }
            if (result.Single() < 0) throw new InvalidOperationException("Retention coordination failed.");
            acquired = true;
            Executions.Add(1);
            var now = clock.UtcNow;
            var challenges = _settings.PasswordChallenges.Enabled
                ? await ProcessAsync("PasswordChallenges", Challenges(now).LongCountAsync,
                    token => DeleteChallengesAsync(now, token), ct) : default;
            var mail = _settings.EmailOutbox.Enabled
                ? await ProcessAsync("EmailOutbox", Mail(now, false).LongCountAsync,
                    token => DeleteMailAsync(now, token), ct) : default;
            var jobs = _settings.FileCleanupJobs.Enabled
                ? await ProcessAsync("FileCleanupJobs", Jobs(now).LongCountAsync,
                    token => DeleteJobsAsync(now, token), ct) : default;
            var files = _settings.TemporaryFiles.Enabled
                ? await TemporaryUploadCleanup.RunAsync(db, paths, now.AddHours(-_settings.TemporaryFiles.RetentionHours),
                    _settings.DryRun, ct) : default;
            if (_settings.TemporaryFiles.Enabled)
                Eligible.Record(files.Eligible, new KeyValuePair<string, object?>("policy", "TemporaryFiles"));
            var summary = new RetentionResult(challenges.Eligible, mail.Eligible, jobs.Eligible, files.Eligible,
                challenges.Deleted + mail.Deleted + jobs.Deleted, files.Deleted);
            Completed(logger, _settings.DryRun ? "DryRun" : "Live", summary.PasswordChallengesEligible,
                summary.EmailOutboxEligible, summary.FileCleanupJobsEligible, summary.TemporaryFilesEligible,
                summary.DeletedRecords, summary.DeletedFiles, Stopwatch.GetElapsedTime(started).TotalSeconds);
            LastSuccess.Record(new DateTimeOffset(clock.UtcNow).ToUnixTimeSeconds());
            return summary;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Failures.Add(1);
            throw;
        }
        finally
        {
            Duration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds);
            try
            {
                if (acquired)
                    await db.Database.ExecuteSqlRawAsync("""
                        EXEC sys.sp_releaseapplock @Resource = N'LawyerPlatform.DataRetention', @LockOwner = N'Session';
                        """, CancellationToken.None);
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }

    private async Task<(long Eligible, long Deleted)> ProcessAsync(string policy, Func<CancellationToken, Task<long>> count,
        Func<CancellationToken, Task<int>> deleteBatch, CancellationToken ct)
    {
        var eligible = await count(ct);
        var label = new KeyValuePair<string, object?>("policy", policy);
        Eligible.Record(eligible, label);
        if (_settings.DryRun) return (eligible, 0);

        long deleted = 0;
        var strategy = new SqlServerRetryingExecutionStrategy(db, 2, TimeSpan.FromSeconds(2), null);
        while (deleted < eligible)
        {
            var changed = await strategy.ExecuteAsync(async token =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(token);
                await RequireOwnershipAsync(db, token);
                var affected = await deleteBatch(token);
                await transaction.CommitAsync(token);
                return affected;
            }, ct);
            Deleted.Add(changed, label);
            deleted += changed;
            if (changed < _settings.BatchSize) break;
        }
        return (eligible, deleted);
    }

    internal static Task RequireOwnershipAsync(LawyerPlatformDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("""
            IF ISNULL(APPLOCK_MODE('public', 'LawyerPlatform.DataRetention', 'Session'), 'NoLock') <> 'Exclusive'
                THROW 51013, 'Retention ownership lost.', 1;
            """, ct);

    private IQueryable<PasswordResetChallenge> Challenges(DateTime now)
    {
        var cutoff = now.AddDays(-_settings.PasswordChallenges.RetentionDays);
        var throttle = now.AddSeconds(-passwordPolicy.ResendCooldownSeconds);
        return db.PasswordResetChallenges.Where(c => c.CreatedOnUtc <= throttle &&
            ((c.InvalidatedOnUtc != null || c.ConsumedOnUtc != null) &&
                (c.InvalidatedOnUtc == null || c.InvalidatedOnUtc <= cutoff) &&
                (c.ConsumedOnUtc == null || c.ConsumedOnUtc <= cutoff) ||
             c.InvalidatedOnUtc == null && c.ConsumedOnUtc == null && c.ExpiresOnUtc <= cutoff &&
                (c.VerifiedOnUtc == null || c.VerifiedOnUtc <= cutoff) &&
                (c.ResetTokenExpiresOnUtc <= cutoff || c.ResetTokenExpiresOnUtc == null && c.ResetTokenHash == null)));
    }

    private async Task<int> DeleteChallengesAsync(DateTime now, CancellationToken ct)
    {
        var query = Challenges(now);
        var ids = await query.OrderBy(c => c.ExpiresOnUtc).ThenBy(c => c.Id)
            .Select(c => c.Id).Take(_settings.BatchSize).ToArrayAsync(ct);
        return await query.Where(c => ids.Contains(c.Id)).ExecuteDeleteAsync(ct);
    }

    private IQueryable<FileCleanupJob> Jobs(DateTime now)
    {
        var cutoff = now.AddDays(-_settings.FileCleanupJobs.CompletedRetentionDays);
        return db.FileCleanupJobs.Where(j => j.Status == FileCleanupJobStatus.Completed &&
            j.CompletedOnUtc >= j.CreatedOnUtc && j.CompletedOnUtc <= cutoff &&
            j.ProcessingToken == null && j.LeaseExpiresOnUtc == null);
    }

    private async Task<int> DeleteJobsAsync(DateTime now, CancellationToken ct)
    {
        var query = Jobs(now);
        var ids = await query.OrderBy(j => j.CompletedOnUtc).ThenBy(j => j.Id)
            .Select(j => j.Id).Take(_settings.BatchSize).ToArrayAsync(ct);
        return await query.Where(j => ids.Contains(j.Id)).ExecuteDeleteAsync(ct);
    }

    private IQueryable<EmailOutboxMessage> Mail(DateTime now, bool forUpdate)
    {
        var policy = _settings.EmailOutbox;
        var sent = now.AddDays(-policy.SentRetentionDays);
        var cancelled = now.AddDays(-policy.CancelledRetentionDays);
        var failed = now.AddDays(-policy.ReviewedFailedRetentionDays);
        var messages = forUpdate
            ? db.EmailOutboxMessages.FromSqlRaw("SELECT * FROM [EmailOutboxMessages] WITH (UPDLOCK)") : db.EmailOutboxMessages;
        return messages.Where(m => m.ProcessingToken == null && m.NextAttemptOnUtc == null &&
            m.ProcessedOnUtc != null && m.ProcessedOnUtc >= m.CreatedOnUtc &&
            (m.Status == EmailOutboxStatus.Sent && m.ProcessedOnUtc <= sent ||
             policy.CancelledCleanupEnabled && m.Status == EmailOutboxStatus.Cancelled && m.ProcessedOnUtc <= cancelled ||
             policy.FailedCleanupEnabled && m.Status == EmailOutboxStatus.Failed && m.ProcessedOnUtc <= failed &&
                m.FailureReviewedOnUtc >= m.ProcessedOnUtc && m.FailureReviewedOnUtc <= failed));
    }

    private async Task<int> DeleteMailAsync(DateTime now, CancellationToken ct)
    {
        var rows = await Mail(now, true).OrderBy(m => m.ProcessedOnUtc).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.IdempotencyKey }).Take(_settings.BatchSize).ToListAsync(ct);
        if (rows.Count == 0) return 0;

        // Insert the replay guard before removing payloads, in the same transaction. A concurrent
        // enqueue checks the live message first and the receipt second, so there is no visibility gap.
        db.EmailOutboxReceipts.AddRange(rows.Select(m => new EmailOutboxReceipt(EmailOutboxReceipt.Hash(m.IdempotencyKey))));
        await db.SaveChangesAsync(ct);
        var ids = rows.Select(m => m.Id).ToArray();
        var removed = await Mail(now, false).Where(m => ids.Contains(m.Id)).ExecuteDeleteAsync(ct);
        if (removed != ids.Length) throw new DbUpdateConcurrencyException();
        return removed;
    }

    [LoggerMessage(4371, LogLevel.Information, "Skipped retention because another instance owns this run.")]
    private static partial void Skipped(ILogger logger);

    [LoggerMessage(4372, LogLevel.Information,
        "Retention {Mode}: eligible challenges {Challenges}, emails {Emails}, jobs {Jobs}, uploads {Uploads}. Deleted {Records} records and {Files} files in {Seconds} seconds.")]
    private static partial void Completed(ILogger logger, string mode, long challenges, long emails, long jobs,
        long uploads, long records, long files, double seconds);
}
