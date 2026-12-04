using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

/// <summary>
/// Builds projection pages from individual verses and measures the same WPF
/// controls that are used on the output screen. All values use a 1080-high
/// logical surface so displays with different resolutions keep the same visual
/// proportions while their real aspect ratio is preserved.
/// </summary>
public static class ScriptureLayoutEngine
{
    public const double LogicalHeight = 1080;
    public const double MinimumBodyFontSize = 64;
    public const double MaximumBodyFontSize = 100;

    public static Size LogicalSizeForPixels(double pixelWidth, double pixelHeight)
    {
        if (!double.IsFinite(pixelWidth) || !double.IsFinite(pixelHeight) || pixelWidth <= 0 || pixelHeight <= 0)
        {
            return new Size(1920, LogicalHeight);
        }

        return new Size(LogicalHeight * pixelWidth / pixelHeight, LogicalHeight);
    }

    public static IReadOnlyList<ScripturePage> BuildPages(
        IEnumerable<PassageRow> sourceRows,
        Size logicalSize,
        double fontAdjustment = 0)
    {
        var rows = sourceRows.ToArray();
        var atoms = rows
            .SelectMany(row => row.Selection.Verses.Select(verse => new VerseAtom(row, verse)))
            .ToArray();

        if (atoms.Length == 0)
        {
            return [ScripturePage.Empty(logicalSize)];
        }

        var minimumFont = MinimumBodyFontSize + fontAdjustment;
        var maximumFont = MaximumBodyFontSize + fontAdjustment;
        var minimumFontPages = PaginateGreedy(atoms, logicalSize, minimumFont);
        if (minimumFontPages.Count == 1)
        {
            var bestSinglePageFont = FindLargestFittingFont(CreateBlocks(atoms), logicalSize, minimumFont, maximumFont);
            return [CreatePage(atoms, logicalSize, bestSinglePageFont)];
        }

        var targetPageCount = minimumFontPages.Count;
        var low = (int)minimumFont;
        var high = (int)maximumFont;
        var sharedFont = low;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (PaginateGreedy(atoms, logicalSize, middle).Count <= targetPageCount)
            {
                sharedFont = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        var balanced = BalancePages(PaginateGreedy(atoms, logicalSize, sharedFont), logicalSize, sharedFont);
        return balanced.Select(page => CreatePage(page, logicalSize, sharedFont)).ToArray();
    }

    public static ScripturePage BuildScrollPage(
        IEnumerable<PassageRow> sourceRows,
        Size logicalSize,
        double fontAdjustment = 0)
    {
        var atoms = sourceRows
            .SelectMany(row => row.Selection.Verses.Select(verse => new VerseAtom(row, verse)))
            .ToArray();
        if (atoms.Length == 0)
        {
            return ScripturePage.Empty(logicalSize);
        }

        var minimumFont = MinimumBodyFontSize + fontAdjustment;
        var maximumFont = MaximumBodyFontSize + fontAdjustment;
        var blocks = CreateBlocks(atoms);
        var font = Fits(blocks, logicalSize, minimumFont)
            ? FindLargestFittingFont(blocks, logicalSize, minimumFont, maximumFont)
            : minimumFont;
        return new ScripturePage(blocks, font, TitleFontSize(font), logicalSize, ContentWidth(logicalSize));
    }

    public static IReadOnlyList<ScripturePage> BuildLyricsPages(
        IReadOnlyList<string> lyrics,
        Size logicalSize,
        double fontAdjustment = 0)
    {
        if (lyrics.Count == 0) return [ScripturePage.Empty(logicalSize)];
        var groups = lyrics.Chunk(2).Select(group => (IReadOnlyList<string>)group).ToArray();
        var minimum = MinimumBodyFontSize + fontAdjustment;
        var maximum = MaximumBodyFontSize + fontAdjustment;
        var shared = FindLargestLyricsFont(groups, logicalSize, minimum, maximum);
        return groups.Select(group => ScripturePage.ForLyrics(group, shared, logicalSize, ContentWidth(logicalSize))).ToArray();
    }

    public static ScripturePage BuildLyricsScrollPage(
        IReadOnlyList<string> lyrics,
        Size logicalSize,
        double fontAdjustment = 0)
    {
        if (lyrics.Count == 0) return ScripturePage.Empty(logicalSize);
        var minimum = MinimumBodyFontSize + fontAdjustment;
        var maximum = MaximumBodyFontSize + fontAdjustment;
        var lines = (IReadOnlyList<string>)lyrics.ToArray();
        var font = LyricsFit(lines, logicalSize, minimum)
            ? FindLargestLyricsFont([lines], logicalSize, minimum, maximum)
            : minimum;
        return ScripturePage.ForLyrics(lines, font, logicalSize, ContentWidth(logicalSize));
    }

    // A manually selected group is always one projection page, even if its
    // lines are not adjacent in the original text.
    public static ScripturePage BuildSelectedLyricsPage(ProjectionPage source, Size logicalSize)
    {
        var lines = source.LyricsSelectedIndices
            .Where(index => index >= 0 && index < source.Lyrics.Count)
            .Distinct()
            .OrderBy(index => index)
            .Select(index => source.Lyrics[index])
            .ToArray();
        if (lines.Length == 0) return ScripturePage.Empty(logicalSize);

        var subtitle = source.LyricsPresentation == LyricsPresentation.Subtitle;
        var width = ContentWidth(logicalSize);
        var height = ContentHeight(logicalSize);
        var maxFont = Math.Max(1, MaximumBodyFontSize + source.FontAdjustment);
        var low = 1;
        var maxGroupLines = subtitle ? (lines.Length + 1) / 2 : lines.Length;
        var groupHeight = subtitle ? height / 2 : height;
        // Even without wrapping, every original line occupies one line height.
        // This bound avoids repeatedly measuring thousands of WPF text controls
        // when the whole document is selected.
        var high = Math.Min((int)maxFont, (int)(groupHeight / (maxGroupLines * 1.5)));
        var best = low;
        while (low <= high)
        {
            var font = (low + high) / 2;
            var fit = SelectedLyricsFit(lines, width, height, font, subtitle);
            if (fit) { best = font; low = font + 1; }
            else high = font - 1;
        }
        return ScripturePage.ForSelectedLyrics(lines, best, logicalSize, width, subtitle);
    }

    /// <summary>
    /// Splits the selected lyrics at the requested font size instead of making
    /// the entire selection smaller. Source indices identify the lines on each
    /// page so the caller can keep the reader's place when repaginating.
    /// </summary>
    public static IReadOnlyList<SelectedLyricsLayoutPage> BuildSelectedLyricsPages(ProjectionPage source, Size logicalSize)
    {
        var indices = source.LyricsSelectedIndices
            .Where(index => index >= 0 && index < source.Lyrics.Count)
            .Distinct()
            .OrderBy(index => index)
            .ToArray();
        if (indices.Length == 0)
            return [new SelectedLyricsLayoutPage(ScripturePage.Empty(logicalSize), [])];

        var subtitle = source.LyricsPresentation == LyricsPresentation.Subtitle;
        var width = ContentWidth(logicalSize);
        var height = ContentHeight(logicalSize);
        var font = Math.Max(1, MaximumBodyFontSize + source.FontAdjustment);
        var pages = new List<SelectedLyricsLayoutPage>();
        var lines = indices.Select(index => source.Lyrics[index] ?? string.Empty).ToArray();
        // Every source line occupies at least one line-height. This bounds the
        // number of lines considered per page without measuring an entire TXT
        // repeatedly. Actual wrapping is still checked by WPF below.
        var lineCapacity = subtitle
            ? 2 * (int)(height / (2 * font * 1.5))
            : (int)(height / (font * 1.5));
        lineCapacity = Math.Max(1, lineCapacity);

        void AddPage(string[] pageLines, int[] pageIndices) =>
            pages.Add(new SelectedLyricsLayoutPage(
                ScripturePage.ForSelectedLyrics(pageLines, font, logicalSize, width, subtitle), pageIndices));

        for (var start = 0; start < lines.Length;)
        {
            var low = 1;
            var high = Math.Min(lineCapacity, lines.Length - start);
            var best = 0;
            while (low <= high)
            {
                var middle = (low + high) / 2;
                if (SelectedLyricsFit(lines[start..(start + middle)], width, height, font, subtitle))
                {
                    best = middle;
                    low = middle + 1;
                }
                else high = middle - 1;
            }

            if (best > 0)
            {
                AddPage(lines[start..(start + best)], indices[start..(start + best)]);
                start += best;
                continue;
            }

            // An individual source line can exceed the screen at the
            // requested size. Split it without losing text, at Unicode text
            // element boundaries. Each fragment retains the source index.
            var remaining = lines[start];
            var index = indices[start++];
            do
            {
                var boundaries = StringInfo.ParseCombiningCharacters(remaining);
                if (boundaries.Length == 0)
                {
                    AddPage([remaining], [index]);
                    break;
                }
                low = 1;
                high = boundaries.Length;
                best = 0;
                while (low <= high)
                {
                    var middle = (low + high) / 2;
                    var end = middle == boundaries.Length ? remaining.Length : boundaries[middle];
                    if (SelectedLyricsFit([remaining[..end]], width, height, font, subtitle))
                    {
                        best = middle;
                        low = middle + 1;
                    }
                    else high = middle - 1;
                }

                // If even one text element is unusually large, keep it rather
                // than looping forever; the Viewbox protects against clipping.
                var count = Math.Max(1, best);
                var split = count == boundaries.Length ? remaining.Length : boundaries[count];
                AddPage([remaining[..split]], [index]);
                remaining = remaining[split..];
            } while (remaining.Length > 0);
        }

        return pages;
    }

    private static bool SelectedLyricsFit(IReadOnlyList<string> lines, double width, double height, double font, bool subtitle)
    {
        var groups = subtitle
            ? new[] { lines.Take((lines.Count + 1) / 2).ToArray(), lines.Skip((lines.Count + 1) / 2).ToArray() }
            : new[] { lines.ToArray() };
        var availableHeight = subtitle ? height / 2 : height;
        return groups.All(group =>
        {
            var panel = CreateSelectedLyricsGroup(group, width, font, Brushes.White, false);
            panel.Measure(new Size(width, double.PositiveInfinity));
            return panel.DesiredSize.Height <= availableHeight;
        });
    }

    public static ScripturePage BuildImagePage(ProjectionPage source, Size logicalSize) =>
        ScripturePage.ForImage(source.ImageData, source.ImageViewMode, source.ImageZoom, logicalSize, logicalSize.Width);

    public static FrameworkElement CreateVisual(
        ScripturePage page,
        Brush foreground,
        bool interactive,
        Guid? selectedPassageId = null,
        Action<Border, DisplayPassage>? initializeInteractiveBlock = null,
        bool topAligned = false)
    {
        if (page.IsImage)
        {
            return CreateImageVisual(page, topAligned);
        }
        if (page.IsLyrics)
        {
            return CreateLyricsVisual(page, foreground, topAligned);
        }

        var panel = new StackPanel
        {
            Width = page.ContentWidth,
            VerticalAlignment = topAligned ? VerticalAlignment.Top : VerticalAlignment.Center
        };

        foreach (var passage in page.Passages)
        {
            var textPanel = new StackPanel();
            textPanel.Children.Add(new TextBlock
            {
                Text = passage.Reference,
                FontSize = page.TitleFontSize,
                FontWeight = FontWeights.SemiBold,
                Foreground = foreground,
                Margin = new Thickness(0, 0, 0, TitleBottomMargin(page.BodyFontSize))
            });
            textPanel.Children.Add(new TextBlock
            {
                Text = passage.Body,
                FontSize = page.BodyFontSize,
                LineHeight = BodyLineHeight(page.BodyFontSize),
                TextWrapping = TextWrapping.Wrap,
                Foreground = foreground
            });

            var border = new Border
            {
                Tag = passage,
                Child = textPanel,
                BorderBrush = passage.SourceRow.Block.Id == selectedPassageId ? Brushes.Gold : Brushes.Transparent,
                BorderThickness = new Thickness(3),
                CornerRadius = new CornerRadius(10),
                Padding = BlockPadding(page.BodyFontSize),
                Margin = new Thickness(0, 0, 0, BlockBottomMargin(page.BodyFontSize)),
                Background = Brushes.Transparent
            };

            if (interactive && initializeInteractiveBlock is not null)
            {
                initializeInteractiveBlock(border, passage);
            }

            panel.Children.Add(border);
        }

        return panel;
    }

    private static FrameworkElement CreateImageVisual(ScripturePage page, bool topAligned)
    {
        using var stream = new MemoryStream(page.ImageData, writable: false);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();

        var image = new Image
        {
            Source = bitmap,
            Stretch = Stretch.Fill,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };
        if (page.ImageViewMode == ImageViewMode.FitHeight)
        {
            image.Height = page.LogicalSize.Height * page.ImageZoom;
            image.Width = bitmap.PixelWidth * image.Height / bitmap.PixelHeight;
        }
        else
        {
            image.Width = page.LogicalSize.Width * page.ImageZoom;
            image.Height = bitmap.PixelHeight * image.Width / bitmap.PixelWidth;
        }
        image.HorizontalAlignment = HorizontalAlignment.Center;
        image.VerticalAlignment = VerticalAlignment.Top;
        Panel.SetZIndex(image, 10);
        return image;
    }

    private static FrameworkElement CreateLyricsVisual(ScripturePage page, Brush foreground, bool topAligned)
    {
        if (page.IsSelectedLyrics)
        {
            return CreateSelectedLyricsVisual(page, foreground);
        }
        var panel = new StackPanel
        {
            Width = page.ContentWidth,
            VerticalAlignment = topAligned ? VerticalAlignment.Top : VerticalAlignment.Center
        };
        var single = page.Lyrics.Count == 1;
        for (var index = 0; index < page.Lyrics.Count; index++)
        {
            var line = new TextBlock
            {
                Text = page.Lyrics[index],
                FontSize = page.BodyFontSize,
                LineHeight = BodyLineHeight(page.BodyFontSize),
                TextWrapping = TextWrapping.Wrap,
                Foreground = foreground,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = single ? TextAlignment.Center : index % 2 == 0 ? TextAlignment.Left : TextAlignment.Right,
                HorizontalAlignment = single ? HorizontalAlignment.Center : index % 2 == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                MaxWidth = page.ContentWidth * 0.88,
                Margin = single
                    ? new Thickness(0)
                    : new Thickness(index % 2 == 0 ? 0 : page.ContentWidth * 0.10, 16,
                        index % 2 == 0 ? page.ContentWidth * 0.10 : 0, 32)
            };
            panel.Children.Add(line);
        }
        return panel;
    }

    private static FrameworkElement CreateSelectedLyricsVisual(ScripturePage page, Brush foreground)
    {
        var height = ContentHeight(page.LogicalSize);
        var grid = new Grid { Width = page.ContentWidth, Height = height };
        if (!page.IsLyricsSubtitle)
        {
            grid.Children.Add(FitLyricsGroup(page.Lyrics, page.ContentWidth, height, page.BodyFontSize, foreground, false));
            return grid;
        }

        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        var split = (page.Lyrics.Count + 1) / 2;
        var first = FitLyricsGroup(page.Lyrics.Take(split), page.ContentWidth, height / 2, page.BodyFontSize, foreground, false);
        first.VerticalAlignment = VerticalAlignment.Top;
        grid.Children.Add(first);
        var second = FitLyricsGroup(page.Lyrics.Skip(split), page.ContentWidth, height / 2, page.BodyFontSize, foreground, true);
        second.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetRow(second, 1);
        grid.Children.Add(second);
        return grid;
    }

    private static Viewbox FitLyricsGroup(IEnumerable<string> lines, double width, double maxHeight, double font, Brush foreground, bool right)
    {
        // The Viewbox is a final safeguard for unusually large selections.
        // It preserves the complete text instead of clipping at the edge.
        var panel = CreateSelectedLyricsGroup(lines, width, font, foreground, right);
        panel.Measure(new Size(width, double.PositiveInfinity));
        return new Viewbox
        {
            Width = width,
            Height = Math.Min(maxHeight, panel.DesiredSize.Height),
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            Child = panel
        };
    }

    private static StackPanel CreateSelectedLyricsGroup(IEnumerable<string> lines, double width, double font, Brush foreground, bool right)
    {
        var panel = new StackPanel { Width = width };
        var group = lines.ToArray();
        if (group.Length > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = string.Join("\n", group),
                FontSize = font,
                LineHeight = font * 1.5,
                MinHeight = font * 1.5 * group.Length,
                TextWrapping = TextWrapping.Wrap,
                Foreground = foreground,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = right ? TextAlignment.Right : TextAlignment.Left
            });
        }
        return panel;
    }

    public static FrameworkElement CreateScrollVisual(
        ScripturePage page,
        Brush foreground,
        bool interactive,
        Guid? selectedPassageId = null,
        Action<Border, DisplayPassage>? initializeInteractiveBlock = null)
    {
        var content = CreateVisual(
            page,
            foreground,
            interactive,
            selectedPassageId,
            initializeInteractiveBlock,
            topAligned: true);
        if (page.IsImage)
        {
            return content;
        }
        var contentHeight = MeasureVisualHeight(page);
        if (MaximumScrollOffset(page, contentHeight) <= 0)
        {
            var centered = new Grid
            {
                Width = page.ContentWidth,
                Height = page.LogicalSize.Height
            };
            content.VerticalAlignment = VerticalAlignment.Center;
            centered.Children.Add(content);
            return centered;
        }

        var document = new StackPanel { Width = page.ContentWidth };
        document.Children.Add(new Border { Height = page.LogicalSize.Height * 0.10 });
        document.Children.Add(content);
        document.Children.Add(new Border { Height = page.LogicalSize.Height * 0.35 });
        return document;
    }

    public static double MeasureVisualHeight(ScripturePage page)
    {
        var visual = CreateVisual(page, Brushes.White, interactive: false, topAligned: true);
        visual.Measure(new Size(page.ContentWidth, double.PositiveInfinity));
        return visual.DesiredSize.Height;
    }

    public static double MaximumScrollOffset(ScripturePage page, double? measuredContentHeight = null)
    {
        var contentHeight = measuredContentHeight ?? MeasureVisualHeight(page);
        if (page.IsImage) return Math.Max(0, contentHeight - page.LogicalSize.Height);
        var topMargin = page.LogicalSize.Height * 0.10;
        var finalBaseline = page.LogicalSize.Height * 0.65;
        return Math.Max(0, topMargin + contentHeight - finalBaseline);
    }

    public static double ScrollVisualY(ScripturePage page, double scrollOffset, double? measuredContentHeight = null)
    {
        var contentHeight = measuredContentHeight ?? MeasureVisualHeight(page);
        var maximum = MaximumScrollOffset(page, contentHeight);
        if (maximum <= 0)
        {
            return Math.Max(0, (page.LogicalSize.Height - contentHeight) / 2);
        }

        return page.LogicalSize.Height * 0.10 - Math.Clamp(scrollOffset, 0, maximum);
    }

    public static double ScrollStep(ScripturePage page) => BodyLineHeight(page.BodyFontSize);

    private static ScripturePage CreatePage(IReadOnlyList<VerseAtom> atoms, Size logicalSize, double bodyFontSize)
    {
        var blocks = CreateBlocks(atoms);
        return new ScripturePage(blocks, bodyFontSize, TitleFontSize(bodyFontSize), logicalSize, ContentWidth(logicalSize));
    }

    private static List<List<VerseAtom>> PaginateGreedy(IReadOnlyList<VerseAtom> atoms, Size logicalSize, double bodyFontSize)
    {
        var pages = new List<List<VerseAtom>>();
        var current = new List<VerseAtom>();
        foreach (var atom in atoms)
        {
            var candidate = new List<VerseAtom>(current) { atom };
            if (current.Count > 0 && !Fits(CreateBlocks(candidate), logicalSize, bodyFontSize))
            {
                pages.Add(current);
                current = [];
            }

            current.Add(atom);
        }

        if (current.Count > 0)
        {
            pages.Add(current);
        }

        return pages;
    }

    private static List<List<VerseAtom>> BalancePages(
        List<List<VerseAtom>> pages,
        Size logicalSize,
        double bodyFontSize)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            for (var pageIndex = 0; pageIndex < pages.Count - 1; pageIndex++)
            {
                var combined = pages[pageIndex].Concat(pages[pageIndex + 1]).ToArray();
                var currentSplit = pages[pageIndex].Count;
                var bestSplit = currentSplit;
                var bestDifference = PageHeightDifference(
                    combined[..currentSplit],
                    combined[currentSplit..],
                    logicalSize,
                    bodyFontSize);

                for (var split = 1; split < combined.Length; split++)
                {
                    var first = combined[..split];
                    var second = combined[split..];
                    if (!Fits(CreateBlocks(first), logicalSize, bodyFontSize) ||
                        !Fits(CreateBlocks(second), logicalSize, bodyFontSize))
                    {
                        continue;
                    }

                    var difference = PageHeightDifference(first, second, logicalSize, bodyFontSize);
                    if (difference + 0.5 < bestDifference)
                    {
                        bestDifference = difference;
                        bestSplit = split;
                    }
                }

                if (bestSplit != currentSplit)
                {
                    pages[pageIndex] = combined[..bestSplit].ToList();
                    pages[pageIndex + 1] = combined[bestSplit..].ToList();
                }
            }
        }

        return pages;
    }

    private static double PageHeightDifference(
        IReadOnlyList<VerseAtom> first,
        IReadOnlyList<VerseAtom> second,
        Size logicalSize,
        double bodyFontSize) =>
        Math.Abs(
            MeasureHeight(CreateBlocks(first), logicalSize, bodyFontSize) -
            MeasureHeight(CreateBlocks(second), logicalSize, bodyFontSize));

    private static double FindLargestFittingFont(
        IReadOnlyList<DisplayPassage> blocks,
        Size logicalSize,
        double minimumFont,
        double maximumFont)
    {
        var low = (int)minimumFont;
        var high = (int)maximumFont;
        var best = low;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (Fits(blocks, logicalSize, middle))
            {
                best = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return best;
    }

    private static double FindLargestLyricsFont(
        IReadOnlyList<IReadOnlyList<string>> groups,
        Size logicalSize,
        double minimumFont,
        double maximumFont)
    {
        var low = (int)minimumFont;
        var high = (int)maximumFont;
        var best = low;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (groups.All(group => LyricsFit(group, logicalSize, middle)))
            {
                best = middle;
                low = middle + 1;
            }
            else high = middle - 1;
        }
        return best;
    }

    private static bool LyricsFit(IReadOnlyList<string> lines, Size logicalSize, double fontSize)
    {
        var page = ScripturePage.ForLyrics(lines, fontSize, logicalSize, ContentWidth(logicalSize));
        var visual = CreateLyricsVisual(page, Brushes.White, topAligned: true);
        visual.Measure(new Size(page.ContentWidth, double.PositiveInfinity));
        return visual.DesiredSize.Height <= ContentHeight(logicalSize);
    }

    private static IReadOnlyList<DisplayPassage> CreateBlocks(IReadOnlyList<VerseAtom> atoms)
    {
        var blocks = new List<DisplayPassage>();
        var start = 0;
        while (start < atoms.Count)
        {
            var sourceId = atoms[start].SourceRow.Block.Id;
            var end = start + 1;
            while (end < atoms.Count && atoms[end].SourceRow.Block.Id == sourceId)
            {
                end++;
            }

            var group = atoms.Skip(start).Take(end - start).ToArray();
            blocks.Add(new DisplayPassage(group[0].SourceRow, group.Select(item => item.Verse).ToArray()));
            start = end;
        }

        return blocks;
    }

    private static bool Fits(IReadOnlyList<DisplayPassage> blocks, Size logicalSize, double bodyFontSize)
        => MeasureHeight(blocks, logicalSize, bodyFontSize) <= ContentHeight(logicalSize);

    private static double MeasureHeight(IReadOnlyList<DisplayPassage> blocks, Size logicalSize, double bodyFontSize)
    {
        var page = new ScripturePage(
            blocks,
            bodyFontSize,
            TitleFontSize(bodyFontSize),
            logicalSize,
            ContentWidth(logicalSize));
        var visual = CreateVisual(page, Brushes.White, interactive: false);
        visual.Measure(new Size(page.ContentWidth, double.PositiveInfinity));
        return visual.DesiredSize.Height;
    }

    private static double ContentWidth(Size logicalSize) => Math.Max(520, logicalSize.Width - Math.Max(128, logicalSize.Width * 0.11));

    private static double ContentHeight(Size logicalSize) => Math.Max(420, logicalSize.Height - 170);

    private static double TitleFontSize(double bodyFontSize) => Math.Max(36, bodyFontSize * 0.72);

    private static double BodyLineHeight(double bodyFontSize) => bodyFontSize * 1.38;

    private static double TitleBottomMargin(double bodyFontSize) => Math.Max(10, bodyFontSize * 0.18);

    private static double BlockBottomMargin(double bodyFontSize) => Math.Max(18, bodyFontSize * 0.34);

    private static Thickness BlockPadding(double bodyFontSize) =>
        new(Math.Max(10, bodyFontSize * 0.16));

    private sealed record VerseAtom(PassageRow SourceRow, BibleVerse Verse);
}

public sealed record SelectedLyricsLayoutPage(ScripturePage Page, IReadOnlyList<int> SourceIndices);

public sealed class ScripturePage
{
    public ScripturePage(
        IReadOnlyList<DisplayPassage> passages,
        double bodyFontSize,
        double titleFontSize,
        Size logicalSize,
        double contentWidth)
    {
        Passages = passages;
        BodyFontSize = bodyFontSize;
        TitleFontSize = titleFontSize;
        LogicalSize = logicalSize;
        ContentWidth = contentWidth;
        Lyrics = [];
        ImageData = [];
    }

    private ScripturePage(IReadOnlyList<string> lyrics, double bodyFontSize, Size logicalSize, double contentWidth)
    {
        Passages = [];
        Lyrics = lyrics;
        BodyFontSize = bodyFontSize;
        TitleFontSize = 0;
        LogicalSize = logicalSize;
        ContentWidth = contentWidth;
        ImageData = [];
        ImageViewMode = ImageViewMode.FitHeight;
    }

    private ScripturePage(byte[] imageData, ImageViewMode imageViewMode, double imageZoom, Size logicalSize, double contentWidth)
    {
        Passages = [];
        Lyrics = [];
        ImageData = imageData;
        ImageViewMode = imageViewMode;
        ImageZoom = imageZoom;
        BodyFontSize = ScriptureLayoutEngine.MinimumBodyFontSize;
        TitleFontSize = 0;
        LogicalSize = logicalSize;
        ContentWidth = contentWidth;
    }

    public IReadOnlyList<DisplayPassage> Passages { get; }

    public IReadOnlyList<string> Lyrics { get; }

    public byte[] ImageData { get; }

    public ImageViewMode ImageViewMode { get; }

    public double ImageZoom { get; }

    public bool IsLyrics => Lyrics.Count > 0;

    public bool IsSelectedLyrics { get; private init; }

    public bool IsLyricsSubtitle { get; private init; }

    public bool IsImage => ImageData.Length > 0;

    public double BodyFontSize { get; }

    public double TitleFontSize { get; }

    public Size LogicalSize { get; }

    public double ContentWidth { get; }

    public static ScripturePage Empty(Size logicalSize) =>
        new([], ScriptureLayoutEngine.MaximumBodyFontSize, 54, logicalSize, Math.Max(520, logicalSize.Width - Math.Max(128, logicalSize.Width * 0.11)));

    public static ScripturePage ForLyrics(IReadOnlyList<string> lyrics, double bodyFontSize, Size logicalSize, double contentWidth) =>
        new(lyrics, bodyFontSize, logicalSize, contentWidth);

    public static ScripturePage ForSelectedLyrics(IReadOnlyList<string> lyrics, double bodyFontSize, Size logicalSize, double contentWidth, bool subtitle) =>
        new(lyrics, bodyFontSize, logicalSize, contentWidth) { IsSelectedLyrics = true, IsLyricsSubtitle = subtitle };

    public static ScripturePage ForImage(byte[] imageData, ImageViewMode imageViewMode, double imageZoom, Size logicalSize, double contentWidth) =>
        new(imageData, imageViewMode, imageZoom, logicalSize, contentWidth);
}

public sealed class DisplayPassage
{
    public DisplayPassage(PassageRow sourceRow, IReadOnlyList<BibleVerse> verses)
    {
        SourceRow = sourceRow;
        Verses = verses;
    }

    public PassageRow SourceRow { get; }

    public IReadOnlyList<BibleVerse> Verses { get; }

    public string Reference
    {
        get
        {
            if (Verses.Count == 0)
            {
                return SourceRow.Reference;
            }

            var start = Verses[0].Number;
            var end = Verses[^1].EndNumber;
            return start == end
                ? $"{SourceRow.Selection.Book.Name} {SourceRow.Selection.Chapter}:{start}"
                : $"{SourceRow.Selection.Book.Name} {SourceRow.Selection.Chapter}:{start}-{end}";
        }
    }

    public string Body => string.Join(" ", Verses.Select(verse => $"{verse.Label} {verse.Text}"));
}
