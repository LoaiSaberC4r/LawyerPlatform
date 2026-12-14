using System.Diagnostics;
using System.Diagnostics.Metrics;
using BuildingBlock.Application.Abstraction.Media;
using BuildingBlock.Application.Time;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Domain.AboutUs;
using LawyerPlatform.Infrastructure.AboutUs;
using LawyerPlatform.Infrastructure.Options;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LawyerPlatform.Infrastructure.Media;

internal sealed partial class FileCleanupProcessor(LawyerPlatformDbContext db, IDateTimeProvider clock,
    IMediaStorage storage, IMediaStoragePathResolver paths, IOptions<FileCleanupOptions> options,
    ILogger<FileCleanupProcessor> logger)
{
    private static readonly Meter Meter = new("LawyerPlatform.FileCleanup");
    private static readonly Gauge<int> Pending = Meter.CreateGauge<int>("file_cleanup_pending_jobs");
    private static readonly Gauge<double> Oldest = Meter.CreateGauge<double>("file_cleanup_oldest_pending_age_seconds");
    private static readonly Counter<long> Completed = Meter.CreateCounter<long>("file_cleanup_completed_total");
    private static readonly Counter<long> Failed = Meter.CreateCounter<long>("file_cleanup_failed_total");
    private static readonly Counter<long> Retries = Meter.CreateCounter<long>("file_cleanup_retry_total");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("file_cleanup_duration_seconds");
    private readonly FileCleanupOptions _options = options.Value;

    public async Task<int> ProcessBatchAsync(CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Cleanup requires a committed outbox.");

        var now = clock.UtcNow;
        var pending = db.FileCleanupJobs.AsNoTracking().Where(j => j.Status == FileCleanupJobStatus.Pending);
        Pending.Record(await pending.CountAsync(ct));
        var oldest = await pending.MinAsync(j => (DateTime?)j.CreatedOnUtc, ct);
        Oldest.Record(oldest.HasValue ? Math.Max(0, (now - oldest.Value).TotalSeconds) : 0);

        var candidates = await Due(now).AsNoTracking().OrderBy(j => j.CreatedOnUtc).Select(j => new { j.Id, j.AttemptCount })
            .Take(_options.BatchSize).ToArrayAsync(ct);
        var processed = 0;
        foreach (var row in candidates)
        {
            var id = row.Id;
            var token = Guid.NewGuid();
            var start = clock.UtcNow;
            var lease = start.AddMinutes(_options.LeaseDurationMinutes);
            var candidate = Due(start).Where(j => j.Id == id);
            // A crashed final attempt has already consumed its budget. Do not perform another storage operation.
            if (row.AttemptCount >= _options.MaxAttempts)
            {
                var exhausted = await candidate.Where(j => j.AttemptCount >= _options.MaxAttempts)
                    .ExecuteUpdateAsync(update => update.SetProperty(j => j.Status, FileCleanupJobStatus.Failed)
                        .SetProperty(j => j.ProcessingToken, (Guid?)null)
                        .SetProperty(j => j.LeaseExpiresOnUtc, (DateTime?)null)
                        .SetProperty(j => j.LastErrorCode, "AttemptsExhausted"), ct);
                if (exhausted == 0) continue;
                Failed.Add(1);
                Unsuccessful(logger, id, FileCleanupJobStatus.Failed, _options.MaxAttempts, "AttemptsExhausted");
                processed++;
                continue;
            }

            var claimed = await candidate.Where(j => j.AttemptCount < _options.MaxAttempts).ExecuteUpdateAsync(update => update
                .SetProperty(j => j.ProcessingToken, token)
                .SetProperty(j => j.Status, FileCleanupJobStatus.Processing)
                .SetProperty(j => j.AttemptCount, j => j.AttemptCount + 1)
                .SetProperty(j => j.LastAttemptOnUtc, start)
                .SetProperty(j => j.LeaseExpiresOnUtc, lease), ct);
            if (claimed == 0) continue;
            var job = await Owned(id, token).AsNoTracking().SingleOrDefaultAsync(ct);
            if (job is null) continue;

            var timestamp = Stopwatch.GetTimestamp();
            string? error;
            try
            {
                error = await DeleteFileAsync(job, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw; // A subsequent worker recovers the expired lease.
            }
            catch (Exception)
            {
                // Storage exceptions may contain sensitive paths or names.
                error = "StorageUnavailable";
            }
            await FinishAsync(job, token, error, ct);
            Duration.Record(Stopwatch.GetElapsedTime(timestamp).TotalSeconds);
            processed++;
        }

        return processed;
    }

    private IQueryable<FileCleanupJob> Due(DateTime now) => db.FileCleanupJobs.Where(j =>
        j.Status == FileCleanupJobStatus.Pending && j.NextAttemptOnUtc <= now ||
        j.Status == FileCleanupJobStatus.Processing && j.LeaseExpiresOnUtc <= now);

    private IQueryable<FileCleanupJob> Owned(Guid id, Guid token) => db.FileCleanupJobs.Where(j =>
        j.Id == id && j.ProcessingToken == token && j.Status == FileCleanupJobStatus.Processing);

    private async Task<string?> DeleteFileAsync(FileCleanupJob job, CancellationToken ct)
    {
        var key = job.StorageKey;
        var parts = key.Split('/');
        if (job.EntityType is nameof(AboutUsSection) or nameof(AboutUsService))
        {
            if (job.StorageOwnerId is not null || !AboutUsImages.Owned(key, job.EntityType, job.EntityId) ||
                !paths.TryResolveStorageKey(key, out var imagePath))
                return "UnsafeKey";
            if (await AboutUsImages.ReferencedAsync(db, key, ct)) return "StillReferenced";
            return await DeleteSafePathAsync(key, parts, imagePath, ct);
        }

        var storageOwner = job.EntityType switch
        {
            nameof(LawyerProfile) when job.StorageOwnerId is null => job.EntityId,
            nameof(LawyerDocument) when parts is [_, _, "documents", _] => job.StorageOwnerId,
            _ => null
        };
        if (parts.Length != 4 || parts[0] != "lawyers" ||
            !Guid.TryParseExact(parts[1], "N", out var owner) || owner != storageOwner || owner == Guid.Empty ||
            parts[2] is not ("profile" or "documents") ||
            parts[3].Length == 0 || parts[3][0] == '.' || parts[3][^1] == '.' ||
            !parts[3].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') ||
            parts[3].StartsWith("default", StringComparison.OrdinalIgnoreCase) ||
            !paths.TryResolveStorageKey(key, out var physicalPath))
            return "UnsafeKey";

        var legacyKey = key.Replace('/', '\\');
        if (await db.LawyerProfiles.IgnoreQueryFilters([LawyerPlatformDatabaseObjectNames.SoftDeleteQueryFilter])
                .AnyAsync(p => p.ProfileImageStorageKey == key || p.ProfileImageStorageKey == legacyKey, ct) ||
            await db.LawyerDocuments.IgnoreQueryFilters([LawyerPlatformDatabaseObjectNames.SoftDeleteQueryFilter])
                .AnyAsync(d => d.StorageKey == key || d.StorageKey == legacyKey, ct))
            return "StillReferenced";

        return await DeleteSafePathAsync(key, parts, physicalPath, ct);
    }

    private async Task<string?> DeleteSafePathAsync(string key, string[] parts, string physicalPath, CancellationToken ct)
    {
        // The root itself must be online. Never mistake an inaccessible volume for a missing file.
        for (var root = new DirectoryInfo(paths.RootPath); root is not null; root = root.Parent)
            if ((File.GetAttributes(root.FullName) & FileAttributes.ReparsePoint) != 0) return "UnsafeKey";
        var path = paths.RootPath;
        foreach (var part in parts)
        {
            path = Path.Combine(path, part);
            var attributes = Attributes(path);
            if (attributes is null) return null;
            if ((attributes & FileAttributes.ReparsePoint) != 0) return "UnsafeKey";
            if (path == physicalPath && (attributes & FileAttributes.Directory) != 0) return "UnsafeKey";
        }

        await storage.DeleteAsync(key, ct);
        return Attributes(physicalPath) is null ? null : "StorageUnavailable";
    }

    private static FileAttributes? Attributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private async Task FinishAsync(FileCleanupJob job, Guid token, string? error, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var status = error is null ? FileCleanupJobStatus.Completed :
            error == "StorageUnavailable" && job.AttemptCount < _options.MaxAttempts
                ? FileCleanupJobStatus.Pending : FileCleanupJobStatus.Failed;
        var backoff = _options.InitialRetryDelaySeconds * Math.Pow(2, job.AttemptCount - 1);
        var delay = Math.Min(_options.MaxRetryDelayMinutes * 60, backoff * (1 + Random.Shared.NextDouble() * 0.25));
        var next = status == FileCleanupJobStatus.Pending ? now.AddSeconds(delay) : now;
        var changed = await Owned(job.Id, token).ExecuteUpdateAsync(update => update
            .SetProperty(j => j.Status, status)
            .SetProperty(j => j.LastErrorCode, error)
            .SetProperty(j => j.ProcessingToken, (Guid?)null)
            .SetProperty(j => j.LeaseExpiresOnUtc, (DateTime?)null)
            .SetProperty(j => j.NextAttemptOnUtc, next)
            .SetProperty(j => j.CompletedOnUtc, error == null ? now : (DateTime?)null), ct);
        if (changed == 0) return;

        if (status == FileCleanupJobStatus.Completed)
        {
            Completed.Add(1);
            Succeeded(logger, job.Id);
            return;
        }

        (status == FileCleanupJobStatus.Failed ? Failed : Retries).Add(1);
        Unsuccessful(logger, job.Id, status, job.AttemptCount, error!);
    }

    [LoggerMessage(4360, LogLevel.Information, "File cleanup job {JobId} completed.")]
    private static partial void Succeeded(ILogger logger, Guid jobId);

    [LoggerMessage(4361, LogLevel.Warning, "File cleanup job {JobId} is {Status} after attempt {Attempt}: {Code}.")]
    private static partial void Unsuccessful(ILogger logger, Guid jobId, FileCleanupJobStatus status, int attempt, string code);
}
