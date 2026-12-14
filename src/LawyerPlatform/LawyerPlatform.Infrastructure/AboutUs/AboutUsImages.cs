using BuildingBlock.Application.Abstraction.Media;
using BuildingBlock.Domain.Results;
using BuildingBlock.Infrastructure.Exceptions;
using LawyerPlatform.Application.Features.AboutUs;
using LawyerPlatform.Domain.AboutUs;
using LawyerPlatform.Infrastructure.Media;
using LawyerPlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LawyerPlatform.Infrastructure.AboutUs;

internal sealed class AboutUsImages(IMediaStorage storage, IMediaStoragePathResolver paths, IEnumerable<IMalwareScanner> scanners)
    : IAboutUsImages
{
    internal List<(string Key, string Entity, Guid Id)> Saved { get; } = [];

    public Task<Result<ValidatedMediaUpload>> ValidateAsync(MediaUpload file, CancellationToken ct) =>
        AboutUsImageDecoder.ValidateAsync(file, scanners, ct);

    public async Task<Result<string>> SaveAsync(IAboutUsItem owner, ValidatedMediaUpload file, CancellationToken ct)
    {
        var folder = owner is AboutUsService ? "services" : "sections";
        var directory = $"about-us/{folder}/{owner.Id:N}";
        var key = $"{directory}/{file.SafeFileName}";
        try
        {
            if (!SafePath(key, out _)) return Result<string>.Fail(AboutUsErrors.StorageUnavailable);
            var saved = await storage.SaveAsync(file, new MediaStorageRequest(directory, file.SafeFileName), ct);
            Saved.Add((saved.Key, owner.GetType().Name, owner.Id));
            return saved.Key == key ? Result<string>.Ok(key) : Result<string>.Fail(AboutUsErrors.StorageUnavailable);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MediaServiceException)
        {
            return Result<string>.Fail(AboutUsErrors.StorageUnavailable);
        }
    }

    public Result<AboutUsImage> Open(AboutUsTarget collection, Guid id, string key)
    {
        var entity = collection == AboutUsTarget.Services ? nameof(AboutUsService) : nameof(AboutUsSection);
        if (!Owned(key, entity, id)) return Result<AboutUsImage>.Fail(AboutUsErrors.ImageNotFound);
        try
        {
            if (!SafePath(key, out var path)) return Result<AboutUsImage>.Fail(AboutUsErrors.ImageNotFound);
            var mime = AboutUsImageDecoder.Mime(Path.GetExtension(key))!;
            try
            {
                var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                    81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                return Result<AboutUsImage>.Ok(new(stream, mime));
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return Result<AboutUsImage>.Fail(AboutUsErrors.ImageNotFound);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<AboutUsImage>.Fail(AboutUsErrors.StorageUnavailable);
        }
    }

    internal static bool Owned(string key, string entity, Guid id)
    {
        var folder = entity switch
        {
            nameof(AboutUsService) => "services",
            nameof(AboutUsSection) => "sections",
            _ => null
        };
        var file = Path.GetFileName(key);
        var extension = Path.GetExtension(file);
        return folder != null && id != Guid.Empty && AboutUsImageDecoder.Mime(extension) != null &&
            Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var name) && name != Guid.Empty &&
            key == $"about-us/{folder}/{id:N}/{name:N}{extension}";
    }

    internal static async Task<bool> ReferencedAsync(LawyerPlatformDbContext db, string key, CancellationToken ct) =>
        await db.AboutUsSections.AsNoTracking().AnyAsync(x => x.ImageStorageKey == key, ct) ||
        await db.AboutUsServices.AsNoTracking().AnyAsync(x => x.ImageStorageKey == key, ct);

    private bool SafePath(string key, out string path)
    {
        if (!paths.TryResolveStorageKey(key, out path)) return false;
        for (var root = new DirectoryInfo(paths.RootPath); root is not null; root = root.Parent)
            if ((File.GetAttributes(root.FullName) & FileAttributes.ReparsePoint) != 0) return false;
        var current = paths.RootPath;
        foreach (var part in key.Split('/'))
        {
            current = Path.Combine(current, part);
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false;
            }
            catch (FileNotFoundException) { break; }
            catch (DirectoryNotFoundException) { break; }
        }
        return true;
    }
}
