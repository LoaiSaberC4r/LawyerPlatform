using System.Buffers.Binary;
using BuildingBlock.Application.Abstraction.Media;
using BuildingBlock.Domain.Results;
using LawyerPlatform.Domain.AboutUs;
using SkiaSharp;

namespace LawyerPlatform.Infrastructure.AboutUs;

internal static class AboutUsImageDecoder
{
    // Each full 4096 x 4096 BGRA pixel buffer is 64 MiB. Bound concurrent native decodes per host.
    private static readonly SemaphoreSlim Slots = new(2, 2);

    internal static string? Mime(string extension) => extension switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => null
    };

    internal static async Task<Result<ValidatedMediaUpload>> ValidateAsync(MediaUpload file,
        IEnumerable<IMalwareScanner> scanners, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(file.FileName) || file.FileName.IndexOfAny(['/', '\\', ':', '%']) >= 0 ||
            file.FileName.Any(char.IsControl) || file.FileName.StartsWith('.'))
            return Result<ValidatedMediaUpload>.Fail(AboutUsErrors.InvalidImage);
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        var mime = Mime(extension);
        if (mime is null || !string.Equals(mime, file.ContentType, StringComparison.OrdinalIgnoreCase))
            return Result<ValidatedMediaUpload>.Fail(AboutUsErrors.InvalidImage);
        if (file.Length > AboutUsLimits.MaximumImageBytes)
            return Result<ValidatedMediaUpload>.Fail(AboutUsErrors.ImageTooLarge);

        await Slots.WaitAsync(ct);
        try
        {
            if (file.Content.CanSeek) file.Content.Position = 0;
            var data = new byte[AboutUsLimits.MaximumImageBytes + 1];
            var length = await file.Content.ReadAtLeastAsync(data, data.Length, throwOnEndOfStream: false, cancellationToken: ct);
            if (length > AboutUsLimits.MaximumImageBytes)
                return Result<ValidatedMediaUpload>.Fail(AboutUsErrors.ImageTooLarge);
            if (length == 0 || file.Length.HasValue && file.Length != length)
                return Result<ValidatedMediaUpload>.Fail(AboutUsErrors.InvalidImage);
            if (Decode(data.AsSpan(0, length), mime) is { } error)
                return Result<ValidatedMediaUpload>.Fail(error);

            var name = $"{Guid.NewGuid():N}{extension}";
            foreach (var scanner in scanners)
            {
                using var scan = new MemoryStream(data, 0, length, writable: false);
                if (!(await scanner.ScanAsync(scan, name, mime, ct)).IsSafe)
                    return Result<ValidatedMediaUpload>.Fail(AboutUsErrors.InvalidImage);
            }

            return Result<ValidatedMediaUpload>.Ok(new(new MemoryStream(data, 0, length, writable: false),
                name, name, mime, extension, length, OwnsStream: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<ValidatedMediaUpload>.Fail(AboutUsErrors.StorageUnavailable);
        }
        finally
        {
            Slots.Release();
        }
    }

    private static Error? Decode(ReadOnlySpan<byte> bytes, string mime)
    {
        // Some codecs tolerate missing trailers. Require a complete container and reject animation before frame enumeration.
        var format = mime switch
        {
            "image/jpeg" when bytes is [0xff, 0xd8, 0xff, .., 0xff, 0xd9] => SKEncodedImageFormat.Jpeg,
            "image/png" when StaticPng(bytes) => SKEncodedImageFormat.Png,
            "image/webp" when bytes.Length >= 21 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8) &&
                BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]) == bytes.Length - 8 &&
                (!bytes[12..].StartsWith("VP8X"u8) || (bytes[20] & 2) == 0) => SKEncodedImageFormat.Webp,
            _ => (SKEncodedImageFormat?)null
        };
        if (format is null) return AboutUsErrors.InvalidImage;
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat != format) return AboutUsErrors.InvalidImage;
        var info = codec.Info;
        if (info.Width is < 1 or > AboutUsLimits.MaximumImageWidth || info.Height is < 1 or > AboutUsLimits.MaximumImageHeight)
            return AboutUsErrors.InvalidImageDimensions;
        if (codec.FrameCount > 1) return AboutUsErrors.InvalidImage;
        using var pixels = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        return codec.GetPixels(pixels.Info, pixels.GetPixels()) == SKCodecResult.Success ? null : AboutUsErrors.InvalidImage;
    }

    private static bool StaticPng(ReadOnlySpan<byte> bytes)
    {
        if (bytes is not [137, 80, 78, 71, 13, 10, 26, 10, ..]) return false;
        bytes = bytes[8..];
        while (bytes.Length >= 12)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes);
            if (length > bytes.Length - 12 || bytes[4..].StartsWith("acTL"u8)) return false;
            if (bytes[4..].StartsWith("IEND"u8))
                return length == 0 && bytes.Length == 12 && BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]) == 0xae426082;
            bytes = bytes[((int)length + 12)..];
        }
        return false;
    }
}
