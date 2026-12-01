using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class LyricsPaginationTests
{
    private static readonly Size Size = new(1920, 1080);

    public static void SelectedLinesKeepFontAndOrder()
    {
        foreach (var presentation in new[] { LyricsPresentation.Normal, LyricsPresentation.Subtitle })
        {
            var page = NewPage(presentation, Enumerable.Range(0, 40)
                .Select(i => i % 6 == 0 ? "" : $"第{i}句 歌词").ToArray(),
                Enumerable.Range(0, 40).Where(i => i % 4 != 1).Reverse().ToArray());
            var baseline = ScriptureLayoutEngine.BuildSelectedLyricsPages(page, Size);
            page.FontAdjustment = 4;
            var enlarged = ScriptureLayoutEngine.BuildSelectedLyricsPages(page, Size);
            Check(baseline.Count > 1 && enlarged.Count > 1, "A long selection should be split into pages.");
            Check(enlarged.All(p => p.Page.BodyFontSize == baseline[0].Page.BodyFontSize + 4), "Increasing the font did not increase the actual page font.");
            var expectedIndices = page.LyricsSelectedIndices.OrderBy(i => i).ToArray();
            Check(enlarged.SelectMany(p => p.SourceIndices).SequenceEqual(expectedIndices), "Selected source indices changed or disappeared.");
            Check(enlarged.SelectMany(p => p.Page.Lyrics).SequenceEqual(expectedIndices.Select(i => page.Lyrics[i])), "Selected text or blank lines changed or disappeared.");
            foreach (var layout in enlarged) CheckFits(layout.Page, presentation);
        }
    }

    public static void LongLineIsSplitWithoutLosingText()
    {
        foreach (var presentation in new[] { LyricsPresentation.Normal, LyricsPresentation.Subtitle })
        {
            var longLine = string.Concat(Enumerable.Repeat("很长的歌词😀", 400));
            var page = NewPage(presentation, [longLine], [0]);
            var layouts = ScriptureLayoutEngine.BuildSelectedLyricsPages(page, Size);
            Check(layouts.Count > 1, "A long source line should span multiple pages.");
            Check(layouts.All(p => p.SourceIndices.SequenceEqual([0])), "Each fragment should retain its source index.");
            Check(string.Concat(layouts.SelectMany(p => p.Page.Lyrics)) == longLine, "Splitting a long line lost or changed text.");
            foreach (var layout in layouts) CheckFits(layout.Page, presentation);
        }
    }

    public static void EmptySelectionIsOneBlankPage()
    {
        var layouts = ScriptureLayoutEngine.BuildSelectedLyricsPages(NewPage(LyricsPresentation.Normal, ["一"], []), Size);
        Check(layouts.Count == 1 && layouts[0].SourceIndices.Count == 0 && layouts[0].Page.Lyrics.Count == 0,
            "An empty selection should leave one blank page.");
    }

    private static void CheckFits(ScripturePage page, LyricsPresentation presentation)
    {
        var root = new Grid { Width = Size.Width, Height = Size.Height };
        root.Children.Add(ScriptureLayoutEngine.CreateVisual(page, Brushes.White, false));
        root.Measure(Size);
        root.Arrange(new Rect(Size));
        root.UpdateLayout();
        var viewboxes = Descendants(root).OfType<Viewbox>().ToArray();
        foreach (var box in viewboxes)
        {
            var content = (FrameworkElement)box.Child;
            Check(content.DesiredSize.Height <= box.Height + 0.5, "A page does not fit at the requested font size.");
        }
        if (presentation == LyricsPresentation.Subtitle)
        {
            var blocks = Descendants(root).OfType<TextBlock>().ToArray();
            var split = (page.Lyrics.Count + 1) / 2;
            Check(blocks.Length >= 1 && blocks[0].Text == string.Join("\n", page.Lyrics.Take(split)) && blocks[0].TextAlignment == TextAlignment.Left,
                "The first subtitle group should contain the first half aligned left.");
            if (split < page.Lyrics.Count)
                Check(blocks.Length == 2 && blocks[1].Text == string.Join("\n", page.Lyrics.Skip(split)) && blocks[1].TextAlignment == TextAlignment.Right,
                    "The second subtitle group should contain the remaining lines aligned right.");
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static ProjectionPage NewPage(LyricsPresentation presentation, string[] lines, int[] indices)
    {
        var page = new ProjectionPage { ContentType = PageContentType.Lyrics, LyricsSelectionEnabled = true, LyricsPresentation = presentation };
        page.Lyrics.AddRange(lines);
        page.LyricsSelectedIndices.AddRange(indices);
        return page;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
