namespace ScriptureCompare.Core;

public sealed class HymnImageFileService
{
    public const long MaximumFileBytes = 20 * 1024 * 1024;

    public ProjectionPage Import(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("找不到所选歌篇图片。", path);
        if (info.Length < 12 || info.Length > MaximumFileBytes)
            throw new InvalidDataException("歌篇图片为空、损坏或超过 20MB。");

        var data = File.ReadAllBytes(path);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var mimeType = extension switch
        {
            ".png" when IsPng(data) => "image/png",
            ".jpg" or ".jpeg" when IsJpeg(data) => "image/jpeg",
            _ => throw new InvalidDataException("只支持有效的 JPG、JPEG 或 PNG 歌篇图片。")
        };

        return new ProjectionPage
        {
            ContentType = PageContentType.HymnImage,
            Title = Path.GetFileNameWithoutExtension(path).Trim(),
            ImageFileName = Path.GetFileName(path),
            ImageMimeType = mimeType,
            ImageData = data,
            ImageViewMode = ImageViewMode.FitHeight,
            ImageZoom = 1d
        };
    }

    private static bool IsPng(byte[] data) => data.Length >= 20 &&
        data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
        data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A &&
        HasMarkerNearEnd(data, [0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82]);

    private static bool IsJpeg(byte[] data) => data.Length >= 4 &&
        data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF &&
        HasMarkerNearEnd(data, [0xFF, 0xD9]);

    private static bool HasMarkerNearEnd(byte[] data, ReadOnlySpan<byte> marker)
    {
        var start = Math.Max(0, data.Length - marker.Length - 64);
        for (var index = start; index <= data.Length - marker.Length; index++)
        {
            if (data.AsSpan(index, marker.Length).SequenceEqual(marker)) return true;
        }
        return false;
    }
}
