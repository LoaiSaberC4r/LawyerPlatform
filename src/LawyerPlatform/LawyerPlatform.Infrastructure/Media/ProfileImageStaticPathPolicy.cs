using LawyerPlatform.Domain.Accounts;
using LawyerPlatform.Domain.Lawyers;
using LawyerPlatform.Infrastructure.Options;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.Media;

public static class ProfileImageStaticPathPolicy
{
    public static async Task<bool> CanServeAsync(string? path, LawyerPlatformDbContext db, CancellationToken ct)
    {
        if (!IsAllowed(path)) return false;
        // Historical deployments also serve existing standalone images. Use the committed, immutable
        // deletion record to revoke the entire retired profile namespace, including URL case variants.
        var id = Guid.ParseExact(path!.Split('/')[2], "N");
        if (await db.LawyerProfiles.IgnoreQueryFilters().AnyAsync(p => p.Id == id &&
            (p.UserAccount.Status != AccountStatus.Active || p.ApprovalStatus == LawyerApprovalStatus.Suspended), ct))
            return false;
        var entityId = id.ToString();
        return !await db.AdministrativeAuditLogs.AsNoTracking().AnyAsync(log =>
            log.EntityType == nameof(LawyerProfile) && log.EntityId == entityId && (log.Action == "Lawyers.HardDeleted" || log.Action == "Account.SelfHardDeleted"), ct);
    }

    public static bool IsAllowed(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            !path.StartsWith('/') ||
            path.Contains('%', StringComparison.Ordinal) ||
            path.Contains('\\', StringComparison.Ordinal) ||
            path.Contains(':', StringComparison.Ordinal) ||
            path.Contains('?', StringComparison.Ordinal) ||
            path.Contains('#', StringComparison.Ordinal) ||
            path.Any(char.IsControl))
        {
            return false;
        }

        string normalized;
        try
        {
            normalized = ProfileImagePathRules.NormalizeProfileStorageKey(path[1..]);
        }
        catch (ArgumentException)
        {
            return false;
        }

        return IsSafeFileName(Path.GetFileName(normalized));
    }

    private static bool IsSafeFileName(string fileName)
        => !string.IsNullOrWhiteSpace(fileName) &&
           fileName[0] != '.' &&
           string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal) &&
           fileName.All(character =>
               char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_');
}
