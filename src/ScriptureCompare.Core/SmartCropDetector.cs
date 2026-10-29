namespace ScriptureCompare.Core;

public sealed record SmartCropSuggestion(
    double X,
    double Y,
    double Width,
    double Height,
    bool IsReliable,
    string Description)
{
    public static SmartCropSuggestion FullImage(string description) =>
        new(0, 0, 1, 1, false, description);
}

/// <summary>
/// Finds a conservative content rectangle in screenshots and scanned hymn pages.
/// The detector operates on a small BGRA32 preview and never changes source bytes.
/// </summary>
public static class SmartCropDetector
{
    public static SmartCropSuggestion DetectBgra32(byte[] pixels, int width, int height, int stride)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (width < 20 || height < 20 || stride < width * 4 || pixels.Length < stride * height)
            throw new ArgumentException("智能裁剪收到的图片像素无效。");

        var luminances = new byte[width * height];
        var chromas = new byte[width * height];
        var luminanceHistogram = new int[256];
        for (var y = 0; y < height; y++)
        {
            var row = y * stride;
            for (var x = 0; x < width; x++)
            {
                var offset = row + x * 4;
                var blue = pixels[offset];
                var green = pixels[offset + 1];
                var red = pixels[offset + 2];
                var maximum = Math.Max(red, Math.Max(green, blue));
                var minimum = Math.Min(red, Math.Min(green, blue));
                var luminance = (77 * red + 150 * green + 29 * blue) >> 8;
                var index = y * width + x;
                luminances[index] = (byte)luminance;
                chromas[index] = (byte)(maximum - minimum);
                luminanceHistogram[luminance]++;
            }
        }

        var backgroundLevel = HistogramPercentile(luminanceHistogram, (long)width * height, 0.85);
        var minimumPaperLuminance = Math.Clamp(backgroundLevel - 38, 170, 225);
        var paperRows = new bool[height];
        for (var y = 0; y < height; y++)
        {
            var paper = 0;
            for (var x = 0; x < width; x++)
            {
                var index = y * width + x;
                if (luminances[index] >= backgroundLevel - 10 ||
                    luminances[index] >= minimumPaperLuminance && chromas[index] <= 48) paper++;
            }
            paperRows[y] = paper >= width * 0.62;
        }

        var detectedPaperSpan = DominantSpan(paperRows, null, Math.Max(2, height / 120));
        var paperSpan = detectedPaperSpan is { } detected && detected.Length >= height * 0.25
            ? detected
            : new Span(0, height - 1, 0);

        var paperTop = paperSpan.Start;
        var paperBottom = paperSpan.End;
        var paperHistogram = new int[256];
        for (var y = paperTop; y <= paperBottom; y++)
        for (var x = 0; x < width; x++) paperHistogram[luminances[y * width + x]]++;
        var inkThreshold = Math.Clamp(OtsuThreshold(paperHistogram) + 18, 90, 190);
        var inkRows = new int[height];
        var activeInkRows = new bool[height];
        var minimumRowInk = Math.Max(3, width / 260);
        for (var y = paperTop; y <= paperBottom; y++)
        {
            var ink = 0;
            for (var x = 0; x < width; x++)
            {
                if (luminances[y * width + x] <= inkThreshold) ink++;
            }
            inkRows[y] = ink;
            activeInkRows[y] = ink >= minimumRowInk;
        }

        var maximumContentGap = Math.Max(8, (paperBottom - paperTop + 1) / 13);
        var inkSpan = DominantSpan(activeInkRows, inkRows, maximumContentGap, paperTop, paperBottom);
        if (inkSpan is not { } detectedInk || detectedInk.Score < width * 0.12)
            return SmartCropSuggestion.FullImage("没有找到足够可靠的歌谱主体，已保留整张图片。");

        var contentTop = detectedInk.Start;
        var contentBottom = detectedInk.End;
        var columnInk = new int[width];
        long totalInk = 0;
        for (var y = contentTop; y <= contentBottom; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (luminances[y * width + x] > inkThreshold) continue;
                columnInk[x]++;
                totalInk++;
            }
        }

        if (totalInk < width * height * 0.00045)
            return SmartCropSuggestion.FullImage("图片中的有效墨迹太少，已保留整张图片。");

        var left = Quantile(columnInk, totalInk, 0.0025);
        var right = Quantile(columnInk, totalInk, 0.9975);
        if (right <= left) return SmartCropSuggestion.FullImage("无法稳定判断左右边界，已保留整张图片。");

        var rawWidth = right - left + 1;
        var rawHeight = contentBottom - contentTop + 1;
        var marginX = Math.Max(4, (int)Math.Round(rawWidth * 0.04));
        var marginY = Math.Max(4, (int)Math.Round(rawHeight * 0.04));
        left = Math.Max(0, left - marginX);
        right = Math.Min(width - 1, right + marginX);
        var top = Math.Max(paperTop, contentTop - marginY);
        var bottom = Math.Min(paperBottom, contentBottom + marginY);

        var cropWidth = right - left + 1;
        var cropHeight = bottom - top + 1;
        var reliable = cropWidth >= width * 0.35 && cropHeight >= height * 0.15 &&
                       detectedInk.Score >= width * 0.35;
        if (!reliable)
            return SmartCropSuggestion.FullImage("识别结果不够可靠，已保留整张图片供您手动裁剪。");

        return new SmartCropSuggestion(
            (double)left / width,
            (double)top / height,
            (double)cropWidth / width,
            (double)cropHeight / height,
            true,
            "已智能框选歌谱主体，并在四周保留安全边距；请检查后确认。");
    }

    private static Span? DominantSpan(
        IReadOnlyList<bool> active,
        IReadOnlyList<int>? weights,
        int allowedGap,
        int start = 0,
        int? end = null)
    {
        var last = Math.Min(active.Count - 1, end ?? active.Count - 1);
        Span? best = null;
        var index = Math.Max(0, start);
        while (index <= last)
        {
            while (index <= last && !active[index]) index++;
            if (index > last) break;
            var spanStart = index;
            var spanEnd = index;
            long score = 0;
            var gap = 0;
            while (index <= last)
            {
                if (active[index])
                {
                    spanEnd = index;
                    gap = 0;
                    score += weights?[index] ?? 1;
                }
                else if (++gap > allowedGap)
                {
                    break;
                }
                index++;
            }
            var candidate = new Span(spanStart, spanEnd, score);
            if (best is null || candidate.Score > best.Value.Score ||
                candidate.Score == best.Value.Score && candidate.Length > best.Value.Length)
                best = candidate;
            if (index <= spanEnd) index = spanEnd + 1;
        }
        return best;
    }

    private static int Quantile(IReadOnlyList<int> values, long total, double probability)
    {
        var target = Math.Clamp((long)Math.Round(total * probability), 0, total - 1);
        long cumulative = 0;
        for (var index = 0; index < values.Count; index++)
        {
            cumulative += values[index];
            if (cumulative > target) return index;
        }
        return values.Count - 1;
    }

    private static int HistogramPercentile(IReadOnlyList<int> histogram, long total, double probability)
    {
        var target = Math.Clamp((long)Math.Round(total * probability), 0, total - 1);
        long cumulative = 0;
        for (var value = 0; value < histogram.Count; value++)
        {
            cumulative += histogram[value];
            if (cumulative > target) return value;
        }
        return histogram.Count - 1;
    }

    private static int OtsuThreshold(IReadOnlyList<int> histogram)
    {
        long total = 0;
        long weightedSum = 0;
        for (var value = 0; value < histogram.Count; value++)
        {
            total += histogram[value];
            weightedSum += (long)value * histogram[value];
        }
        if (total == 0) return 178;

        long backgroundWeight = 0;
        long backgroundSum = 0;
        var bestThreshold = 178;
        var bestVariance = -1d;
        for (var value = 0; value < histogram.Count; value++)
        {
            backgroundWeight += histogram[value];
            if (backgroundWeight == 0) continue;
            var foregroundWeight = total - backgroundWeight;
            if (foregroundWeight == 0) break;
            backgroundSum += (long)value * histogram[value];
            var backgroundMean = (double)backgroundSum / backgroundWeight;
            var foregroundMean = (double)(weightedSum - backgroundSum) / foregroundWeight;
            var difference = backgroundMean - foregroundMean;
            var variance = (double)backgroundWeight * foregroundWeight * difference * difference;
            if (variance <= bestVariance) continue;
            bestVariance = variance;
            bestThreshold = value;
        }
        return bestThreshold;
    }

    private readonly record struct Span(int Start, int End, long Score)
    {
        public int Length => End - Start + 1;
    }
}
