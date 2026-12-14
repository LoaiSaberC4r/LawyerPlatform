using LawyerPlatform.Infrastructure.Media;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.Retention;

// FileSystemMediaStorage stages .{final-guid}.{extension}.{random-guid}.tmp next to its final file.
// Only these two platform-owned folders use that naming convention. No recursive traversal.
internal static class TemporaryUploadCleanup
{
    public static async Task<(long Eligible, long Deleted)> RunAsync(LawyerPlatformDbContext db,
        IMediaStoragePathResolver paths, DateTime cutoff, bool dryRun, CancellationToken ct)
    {
        long eligible = 0, deleted = 0;
        var lawyers = new DirectoryInfo(Path.Combine(paths.RootPath, "lawyers"));
        if (!lawyers.Exists) return (0, 0);
        for (var directory = lawyers; directory is not null; directory = directory.Parent)
            if (IsLink(directory)) throw new InvalidOperationException("Unsafe media directory.");

        foreach (var owner in lawyers.EnumerateDirectories())
        {
            ct.ThrowIfCancellationRequested();
            if (IsLink(owner) || !IsId(owner.Name)) continue;
            foreach (var kind in new[] { "documents", "profile" })
            {
                var folder = new DirectoryInfo(Path.Combine(owner.FullName, kind));
                if (!folder.Exists || IsLink(folder)) continue;
                foreach (var file in folder.EnumerateFiles(".*.tmp"))
                {
                    ct.ThrowIfCancellationRequested();
                    if (IsLink(file) || !Matches(file.Name, kind) || file.LastWriteTimeUtc > cutoff) continue;
                    var key = $"lawyers/{owner.Name}/{kind}/{file.Name}";
                    if (!paths.TryResolveStorageKey(key, out var path) || path != file.FullName) continue;
                    var legacy = key.Replace('/', '\\');
                    if (await db.LawyerDocuments.IgnoreQueryFilters([LawyerPlatformDatabaseObjectNames.SoftDeleteQueryFilter])
                            .AnyAsync(d => d.StorageKey == key || d.StorageKey == legacy, ct) ||
                        await db.LawyerProfiles.IgnoreQueryFilters([LawyerPlatformDatabaseObjectNames.SoftDeleteQueryFilter])
                            .AnyAsync(p => p.ProfileImageStorageKey == key || p.ProfileImageStorageKey == legacy, ct))
                        continue;

                    if (!dryRun) await DataRetentionProcessor.RequireOwnershipAsync(db, ct);
                    // An active upload owns FileShare.None. Recheck age after acquiring the handle
                    // and keep it open through unlink. Deny other readers and writers on Windows.
                    using var handle = TryOpen(path);
                    if (handle is null || File.GetLastWriteTimeUtc(handle) > cutoff ||
                        IsLink(lawyers) || IsLink(owner) || IsLink(folder) || IsLink(file)) continue;
                    eligible++;
                    if (dryRun) continue;
                    ct.ThrowIfCancellationRequested();
                    File.Delete(path);
                    deleted++;
                }
            }
        }
        return (eligible, deleted);
    }

    private static Microsoft.Win32.SafeHandles.SafeFileHandle? TryOpen(string path)
    {
        try
        {
            return File.OpenHandle(path, FileMode.Open, FileAccess.Read,
                OperatingSystem.IsWindows() ? FileShare.Delete : FileShare.None);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 11 or 32 or 33) { return null; }
    }

    private static bool IsLink(FileSystemInfo item)
    {
        item.Refresh();
        return !item.Exists || (item.Attributes & FileAttributes.ReparsePoint) != 0;
    }

    private static bool IsId(string value) => Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty;

    private static bool Matches(string name, string kind) =>
        name.Split('.') is ["", var finalId, var extension, var tempId, "tmp"] &&
        IsId(finalId) && IsId(tempId) && (extension is "jpg" or "jpeg" or "png" ||
            kind == "profile" && extension == "gif" || kind == "documents" && extension == "pdf");
}
