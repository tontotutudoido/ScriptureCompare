using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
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

    public bool IsImage => ImageData.Length > 0;

    public double BodyFontSize { get; }

    public double TitleFontSize { get; }

    public Size LogicalSize { get; }

    public double ContentWidth { get; }

    public static ScripturePage Empty(Size logicalSize) =>
        new([], ScriptureLayoutEngine.MaximumBodyFontSize, 54, logicalSize, Math.Max(520, logicalSize.Width - Math.Max(128, logicalSize.Width * 0.11)));

    public static ScripturePage ForLyrics(IReadOnlyList<string> lyrics, double bodyFontSize, Size logicalSize, double contentWidth) =>
        new(lyrics, bodyFontSize, logicalSize, contentWidth);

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
            var end = Verses[^1].Number;
            return start == end
                ? $"{SourceRow.Selection.Book.Name} {SourceRow.Selection.Chapter}:{start}"
                : $"{SourceRow.Selection.Book.Name} {SourceRow.Selection.Chapter}:{start}-{end}";
        }
    }

    public string Body => string.Join(" ", Verses.Select(verse => $"{verse.Number} {verse.Text}"));
}
