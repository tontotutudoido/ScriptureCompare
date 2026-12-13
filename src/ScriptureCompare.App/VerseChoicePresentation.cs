using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ScriptureCompare.App;

internal static class VerseChoicePresentation
{
    private static readonly DependencyProperty VerseNumberProperty = DependencyProperty.RegisterAttached(
        "VerseNumber", typeof(int), typeof(VerseChoicePresentation), new PropertyMetadata(-1));

    public static void Mark(Button button, int number) => button.SetValue(VerseNumberProperty, number);
    public static int Number(DependencyObject item) => (int)item.GetValue(VerseNumberProperty);

    public static void ShowText(Button button, string label, string text, bool isStart = false)
    {
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var number = new TextBlock { Text = label, MinWidth = 28, Margin = new Thickness(0, 0, 10, 0),
            FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight,
            VerticalAlignment = VerticalAlignment.Top };
        var direction = TextDirection(text);
        var body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 16,
            LineHeight = 24, FlowDirection = direction, TextAlignment = direction == FlowDirection.RightToLeft ? TextAlignment.Right : TextAlignment.Left,
            Foreground = new SolidColorBrush(Color.FromRgb(24, 32, 44)) };
        Grid.SetColumn(body, 1);
        if (isStart)
        {
            var identity = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            identity.Children.Add(number);
            identity.Children.Add(new TextBlock { Text = UiText.T("起始节"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(70, 85, 107)), MaxWidth = 70 });
            content.Children.Add(identity);
        }
        else content.Children.Add(number);
        content.Children.Add(body);
        button.ContentTemplate = null;
        button.Content = content;
        button.MinWidth = 0;
        button.MaxWidth = double.PositiveInfinity;
        button.MinHeight = 46;
        button.Padding = new Thickness(10, 8, 10, 8);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
    }

    public static FlowDirection TextDirection(string text)
    {
        // Digits, punctuation and combining marks do not establish text direction.
        foreach (var character in text)
        {
            var category = char.GetUnicodeCategory(character);
            if (category is not (UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or
                UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter)) continue;
            return character is >= '\u0590' and <= '\u08ff' or >= '\ufb1d' and <= '\ufdff' or >= '\ufe70' and <= '\ufeff'
                ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
        return FlowDirection.LeftToRight;
    }

    public static void SetRows(WrapPanel panel, ScrollViewer viewport, bool detailed)
    {
        panel.HorizontalAlignment = detailed ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        panel.Width = detailed && viewport.ViewportWidth > 0 ? viewport.ViewportWidth : double.NaN;
        panel.ItemWidth = detailed && viewport.ViewportWidth > 0 ? viewport.ViewportWidth : double.NaN;
    }

    public static Anchor? Capture(Panel panel, ScrollViewer viewport)
    {
        if (viewport.ViewportHeight <= 0) return null;
        foreach (var child in panel.Children.OfType<FrameworkElement>().Where(child => Number(child) >= 0))
        {
            var bounds = child.TransformToAncestor(viewport).TransformBounds(new Rect(child.RenderSize));
            if (bounds.Bottom > 0 && bounds.Top < viewport.ViewportHeight)
                return new Anchor(Number(child), bounds.Top);
        }
        return null;
    }

    public static void Restore(Panel panel, ScrollViewer viewport, Anchor? anchor, Func<bool>? stillCurrent = null)
    {
        if (anchor is null) return;
        viewport.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (stillCurrent is not null && !stillCurrent()) return;
            viewport.UpdateLayout();
            var target = panel.Children.OfType<FrameworkElement>().FirstOrDefault(child => Number(child) == anchor.Value.Number);
            if (target is null || target.ActualHeight <= 0) return;
            var bounds = target.TransformToAncestor(viewport).TransformBounds(new Rect(target.RenderSize));
            // A long detail row can have been partially scrolled. After changing
            // to a short number tile, keep that same verse visible rather than
            // restoring an offset larger than its new height.
            var top = Math.Clamp(anchor.Value.Top, -Math.Max(0, bounds.Height - 1), Math.Max(0, viewport.ViewportHeight - 1));
            viewport.ScrollToVerticalOffset(viewport.VerticalOffset + bounds.Top - top);
        }));
    }

    public static void ReserveLastRowAtTop(Panel panel, ScrollViewer viewport, FrameworkElement spacer, bool enabled)
    {
        var last = panel.Children.OfType<FrameworkElement>().LastOrDefault(child => Number(child) >= 0);
        var height = enabled && last is not null ? Math.Max(0, viewport.ViewportHeight - last.DesiredSize.Height + last.Margin.Top) : 0;
        if (double.IsNaN(spacer.Height) || Math.Abs(spacer.Height - height) > 0.1) spacer.Height = height;
    }

    public readonly record struct Anchor(int Number, double Top);
}
