using System.Text;

namespace ScriptureCompare.Core;

public sealed class LyricsTextFileService
{
    private const long MaximumFileBytes = 1024 * 1024;

    public ProjectionPage Import(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("找不到所选歌词文件。", path);
        if (info.Length <= 0 || info.Length > MaximumFileBytes)
            throw new InvalidDataException("歌词文件为空或超过 1MB。");

        string text;
        try
        {
            using var reader = new StreamReader(path, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            text = reader.ReadToEnd();
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("歌词不是可识别的 UTF-8/Unicode 文本，请在记事本中另存为 UTF-8。", exception);
        }

        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');
        // A terminating newline closes the last line; it does not add another blank line.
        var lineCount = normalized.Length - (text.EndsWith('\n') || text.EndsWith('\r') ? 1 : 0);
        var lines = normalized.Take(lineCount).Select(line => line.Trim()).ToArray();
        if (!lines.Any(line => line.Length > 0)) throw new InvalidDataException("歌词中没有可导入的非空行。");
        if (lines.Length > 5000) throw new InvalidDataException("歌词行数超过 5000 行。");
        if (lines.Any(line => line.Length > 500)) throw new InvalidDataException("歌词中有一行超过 500 个字符。");

        var title = Path.GetFileNameWithoutExtension(path).Trim();
        if (string.IsNullOrWhiteSpace(title)) title = "未命名歌词";
        if (title.Length > 160) title = title[..160];
        var page = new ProjectionPage { ContentType = PageContentType.Lyrics, Title = title, LyricsSelectionEnabled = true };
        page.Lyrics.AddRange(lines);
        page.LyricsSelectedIndices.AddRange(LyricsSelection.SelectAll(lines, false).Take(2));
        return page;
    }
}
