using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public partial class SingleScreenPassagePickerWindow : Window
{
    private readonly IBible _bible;
    private Testament? _testament;
    private BookInfo? _book;
    private int? _chapter;
    private int? _startVerse;
    private int? _endVerse;
    private int _versePresentationRevision;
    private bool _initialEndPositionPending;
    private DetailStep _detailStep;
    private LayoutKind _layoutKind;
    private VerseChoicePresentation.Anchor? _startReadingAnchor;
    private VerseChoicePresentation.Anchor? _endReadingAnchor;
    private DialogResizeScaling? _resizeScaling;

    private enum DetailStep { Chapters, StartVerse, EndVerse }
    private enum LayoutKind { BriefColumns, CompactChapters, WideVerse }

    public SingleScreenPassagePickerWindow(IBible bible, PassageBlock? existing = null)
    {
        InitializeComponent();
        DialogTheme.Apply(this);
        UiText.ApplyDirection(this);
        SourceInitialized += (_, _) =>
        {
            _resizeScaling = DialogResizeScaling.FitAndAttach(this, ContentScroll, ContentRoot,
                _layoutKind == LayoutKind.BriefColumns ? 1240 : Width, 680);
            _resizeScaling.KeepDefaultScale = VerseModeSwitch.IsDetailed;
        };
        _bible = bible;
        EndVersePanel.SizeChanged += (_, _) => UpdateEndTail();
        Title = UiText.F("选择经文 — {0}", bible.Title);
        existing = PassagePickerSeed.ForBible(bible, existing);
        if (existing is not null)
        {
            _book = bible.GetBook(existing.BookId);
            _testament = _book.Testament;
            _chapter = existing.Chapter;
            _startVerse = bible.GetChapter(existing.BookId, existing.Chapter)
                .First(verse => verse.Number <= existing.StartVerse && verse.EndNumber >= existing.StartVerse).Number;
            _endVerse = bible.GetChapter(existing.BookId, existing.Chapter)
                .First(verse => verse.Number <= existing.EndVerse && verse.EndNumber >= existing.EndVerse).EndNumber;
            _detailStep = DetailStep.EndVerse;
        }

        RenderAll();
        if (_startVerse is not null) RequestInitialEndPosition();
        Loaded += (_, _) => { if (_initialEndPositionPending) RequestInitialEndPosition(); };
    }

    public PassageBlock? Result { get; private set; }

    private void RenderAll()
    {
        _versePresentationRevision++;
        RenderTestaments();
        RenderBooks();
        RenderChapters();
        RenderStartVerses();
        RenderEndVerses();
        SelectionPathText.Text = BuildPath();
        ApplyPickerLayout();
    }

    private void RenderTestaments()
    {
        TestamentPanel.Children.Clear();
        if (_bible.GetBooks(Testament.Old).Count > 0)
            TestamentPanel.Children.Add(ChoiceButton(UiText.T("旧约"), () => SelectTestament(Testament.Old), _testament == Testament.Old, 120));
        if (_bible.GetBooks(Testament.New).Count > 0)
            TestamentPanel.Children.Add(ChoiceButton(UiText.T("新约"), () => SelectTestament(Testament.New), _testament == Testament.New, 120));
        if (_bible.GetBooks(Testament.Other).Count > 0)
            TestamentPanel.Children.Add(ChoiceButton(UiText.T("其他书卷"), () => SelectTestament(Testament.Other), _testament == Testament.Other, 120));
    }

    private void RenderBooks()
    {
        BookPanel.Children.Clear();
        if (_testament is null)
        {
            AddPlaceholder(BookPanel, UiText.T("请先选择书卷分组"));
            return;
        }

        foreach (var book in _bible.GetBooks(_testament.Value))
        {
            var selectedBook = book;
            BookPanel.Children.Add(ChoiceButton(BookChoiceName(book), () => SelectBook(selectedBook), _book?.Id == book.Id, 118));
        }
    }

    private void RenderChapters()
    {
        ChapterPanel.Children.Clear();
        if (_book is null)
        {
            AddPlaceholder(ChapterPanel, UiText.T("请先选择书卷"));
            return;
        }

        foreach (var chapter in _bible.GetChapterNumbers(_book.Id))
        {
            var selectedChapter = chapter;
            ChapterPanel.Children.Add(ChoiceButton($"{chapter}", () => SelectChapter(selectedChapter), _chapter == chapter, 58));
        }
    }

    private void RenderStartVerses()
    {
        StartVersePanel.Children.Clear();
        VerseChoicePresentation.SetRows(StartVersePanel, StartVerseScroll, VerseModeSwitch.IsDetailed);
        WholeChapterButton.Visibility = _chapter is null ? Visibility.Collapsed : Visibility.Visible;
        if (_book is null || _chapter is null)
        {
            AddPlaceholder(StartVersePanel, UiText.T("请先选择章"));
            return;
        }

        foreach (var verse in _bible.GetChapter(_book.Id, _chapter.Value))
        {
            var selectedVerse = verse.Number;
            StartVersePanel.Children.Add(VerseButton(verse, () => SelectStartVerse(selectedVerse), _startVerse == selectedVerse));
        }
    }

    private void RenderEndVerses()
    {
        EndVersePanel.Children.Clear();
        VerseChoicePresentation.SetRows(EndVersePanel, EndVerseScroll, true);
        SingleVerseButton.Visibility = _startVerse is null ? Visibility.Collapsed : Visibility.Visible;
        SingleVerseActions.Visibility = _startVerse is null ? Visibility.Collapsed : Visibility.Visible;
        if (_book is null || _chapter is null || _startVerse is null)
        {
            AddPlaceholder(EndVersePanel, UiText.T("请先选择起始节"));
            return;
        }

        var chapter = _bible.GetChapter(_book.Id, _chapter.Value);
        var first = chapter.First(verse => verse.Number == _startVerse.Value);
        SingleVerseButton.Content = UiText.F("无（只显示第{0}节）", first.Label);
        foreach (var verse in chapter)
        {
            var selectedVerse = verse.EndNumber;
            EndVersePanel.Children.Add(VerseButton(verse, () => Complete(_startVerse.Value, selectedVerse), _endVerse == selectedVerse,
                contextOnly: verse.Number <= _startVerse.Value, isStart: verse.Number == _startVerse.Value));
        }
    }

    private void SelectTestament(Testament testament)
    {
        _testament = testament;
        _book = null;
        _chapter = null;
        _startVerse = null;
        _endVerse = null;
        _detailStep = DetailStep.Chapters;
        _startReadingAnchor = _endReadingAnchor = null;
        RenderAll();
    }

    private void SelectBook(BookInfo book)
    {
        _book = book;
        _chapter = null;
        _startVerse = null;
        _endVerse = null;
        _detailStep = DetailStep.Chapters;
        _startReadingAnchor = _endReadingAnchor = null;
        RenderAll();
    }

    private void SelectChapter(int chapter)
    {
        _chapter = chapter;
        _startVerse = null;
        _endVerse = null;
        _detailStep = DetailStep.StartVerse;
        _startReadingAnchor = _endReadingAnchor = null;
        RenderAll();
    }

    private void SelectStartVerse(int verse)
    {
        RememberReadingAnchors();
        _startVerse = verse;
        _endVerse = null;
        _detailStep = DetailStep.EndVerse;
        _endReadingAnchor = null;
        RenderAll();
        RequestInitialEndPosition();
    }

    private void WholeChapter_Click(object sender, RoutedEventArgs e)
    {
        var verses = _bible.GetChapter(_book!.Id, _chapter!.Value);
        Complete(verses[0].Number, verses[^1].EndNumber);
    }

    private void SingleVerse_Click(object sender, RoutedEventArgs e)
    {
        var verse = _bible.GetChapter(_book!.Id, _chapter!.Value).First(item => item.Number == _startVerse);
        Complete(verse.Number, verse.EndNumber);
    }

    private void Complete(int startVerse, int endVerse)
    {
        _endVerse = endVerse;
        Result = new PassageBlock
        {
            BookId = _book!.Id,
            Chapter = _chapter!.Value,
            StartVerse = startVerse,
            EndVerse = endVerse
        };
        Result.Capture(_bible);
        DialogResult = true;
    }

    private Button VerseButton(BibleVerse verse, Action action, bool selected, bool contextOnly = false, bool isStart = false)
    {
        var button = ChoiceButton(verse.Label + (isStart ? " · " + UiText.T("起始节") : ""), action, selected, 58);
        VerseChoicePresentation.Mark(button, verse.Number);
        if (VerseModeSwitch.IsDetailed) VerseChoicePresentation.ShowText(button, verse.Label, verse.Text, isStart);
        System.Windows.Automation.AutomationProperties.SetName(button,
            verse.Label + (isStart ? " · " + UiText.T("起始节") : "") + (VerseModeSwitch.IsDetailed ? " " + verse.Text : ""));
        if (contextOnly)
        {
            button.ClearValue(BackgroundProperty);
            button.ClearValue(ForegroundProperty);
            button.ClearValue(BorderBrushProperty);
            button.ClearValue(FontWeightProperty);
            button.Style = (Style)FindResource("ContextVerseButton");
            button.IsEnabled = false;
            button.Focusable = false;
            button.IsTabStop = false;
        }
        return button;
    }

    private void VerseDisplayMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_bible is null) return;
        RememberReadingAnchors();
        _versePresentationRevision++;
        RenderStartVerses();
        RenderEndVerses();
        ApplyPickerLayout();
        RestoreReadingAnchors();
    }

    private void RememberReadingAnchors()
    {
        if (StartVerseColumn.Visibility == Visibility.Visible)
            _startReadingAnchor = VerseChoicePresentation.Capture(StartVersePanel, StartVerseScroll) ?? _startReadingAnchor;
        if (EndVerseColumn.Visibility == Visibility.Visible)
            _endReadingAnchor = VerseChoicePresentation.Capture(EndVersePanel, EndVerseScroll) ?? _endReadingAnchor;
    }

    private void RestoreReadingAnchors()
    {
        var revision = _versePresentationRevision;
        if (StartVerseColumn.Visibility == Visibility.Visible)
            VerseChoicePresentation.Restore(StartVersePanel, StartVerseScroll, _startReadingAnchor, () => revision == _versePresentationRevision);
        if (EndVerseColumn.Visibility == Visibility.Visible)
            VerseChoicePresentation.Restore(EndVersePanel, EndVerseScroll, _endReadingAnchor, () => revision == _versePresentationRevision);
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (!VerseModeSwitch.IsDetailed || _detailStep == DetailStep.Chapters) return;
        RememberReadingAnchors();
        _versePresentationRevision++;
        _detailStep = _detailStep == DetailStep.EndVerse ? DetailStep.StartVerse : DetailStep.Chapters;
        ApplyPickerLayout();
        RestoreReadingAnchors();
        // Returning only changes which picker stage is visible. The caller's
        // live projection is updated exclusively after Complete / DialogResult.
    }

    private void ApplyPickerLayout()
    {
        var detailed = VerseModeSwitch.IsDetailed;
        var verseStage = detailed && _detailStep != DetailStep.Chapters && _chapter is not null;
        var kind = !detailed ? LayoutKind.BriefColumns : verseStage ? LayoutKind.WideVerse : LayoutKind.CompactChapters;
        BackButton.Visibility = verseStage ? Visibility.Visible : Visibility.Collapsed;
        PickerTitle.Text = verseStage ? UiText.T(_detailStep == DetailStep.EndVerse ? "选择结束节" : "选择起始节") : UiText.T("点击选择经文");
        ContentRoot.MinWidth = detailed ? 620 : 918;
        if (_resizeScaling is not null) _resizeScaling.KeepDefaultScale = detailed;
        foreach (var column in new[] { TestamentColumn, BookColumn, ChapterColumn })
        {
            column.Visibility = verseStage ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetRow(column, detailed ? 1 : 0);
            Grid.SetRowSpan(column, detailed ? 1 : 2);
        }
        StartVerseColumn.Visibility = !detailed || verseStage && _detailStep == DetailStep.StartVerse ? Visibility.Visible : Visibility.Collapsed;
        EndVerseColumn.Visibility = !detailed || verseStage && _detailStep == DetailStep.EndVerse ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(StartVerseColumn, verseStage ? 0 : 3);
        Grid.SetColumn(EndVerseColumn, verseStage ? 0 : 4);
        Grid.SetColumnSpan(StartVerseColumn, verseStage ? 5 : 1);
        Grid.SetColumnSpan(EndVerseColumn, verseStage ? 5 : 1);
        Grid.SetColumn(VerseModeSwitch, detailed ? 0 : 3);
        Grid.SetColumnSpan(VerseModeSwitch, detailed ? 5 : 2);
        var widths = !detailed ? new[] { 168d, 1.35, 1, 1.08, 1.15 } : new[] { 168d, 1.35, 1, 0, 0 };
        for (var i = 0; i < widths.Length; i++)
            ChoiceGrid.ColumnDefinitions[i].Width = new GridLength(widths[i], i == 0 ? GridUnitType.Pixel : GridUnitType.Star);
        if (_layoutKind == kind) return;
        _layoutKind = kind;
        FitLayoutWindow(kind);
    }

    private void FitLayoutWindow(LayoutKind kind)
    {
        // GetWorkArea uses this owned window's monitor and WPF DPI. Keep the
        // chapter controls compact, and devote the available width to one
        // detailed scripture list instead of squeezing it into a number column.
        var work = UiScaleService.GetWorkArea(this);
        var preferredWidth = kind switch
        {
            LayoutKind.CompactChapters => 900d,
            LayoutKind.WideVerse => Math.Clamp(work.Width * .90, 1000d, 1440d),
            _ => 1240d
        };
        MinWidth = Math.Min(500, work.Width);
        MinHeight = Math.Min(320, work.Height);
        Width = Math.Clamp(preferredWidth, MinWidth, work.Width);
        Height = Math.Clamp(Height, MinHeight, work.Height);
        if (IsVisible) Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(CenterVisibleWindow));
    }

    private void CenterVisibleWindow()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || !IsVisible || !GetWindowRect(handle, out var bounds)) return;
        var area = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        // Native coordinates avoid dividing a negative/mixed-DPI monitor origin
        // by the current monitor's scale factor.
        _ = SetWindowPos(handle, IntPtr.Zero, area.Left + Math.Max(0, (area.Width - (bounds.Right - bounds.Left)) / 2),
            area.Top + Math.Max(0, (area.Height - (bounds.Bottom - bounds.Top)) / 2), 0, 0, 0x0001 | 0x0004 | 0x0010);
    }

    private void VerseChoicesScroll_Changed(object sender, ScrollChangedEventArgs e)
    {
        if (StartVersePanel is null || EndVersePanel is null || EndVerseTail is null) return;
        if (e.ViewportWidthChange != 0)
        {
            VerseChoicePresentation.SetRows(StartVersePanel, StartVerseScroll, VerseModeSwitch.IsDetailed);
            VerseChoicePresentation.SetRows(EndVersePanel, EndVerseScroll, true);
        }
        UpdateEndTail();
    }

    private void UpdateEndTail() => VerseChoicePresentation.ReserveLastRowAtTop(EndVersePanel, EndVerseScroll, EndVerseTail, _startVerse is not null);

    private Button ChoiceButton(string text, Action action, bool selected, double minWidth)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = minWidth,
            MaxWidth = minWidth == 120 ? 120 : 180,
            Style = (Style)FindResource("PinnedChoiceButton")
        };
        if (selected)
        {
            button.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
            button.SetResourceReference(ForegroundProperty, "AccentBrush");
            button.SetResourceReference(BorderBrushProperty, "AccentBrush");
            button.FontWeight = FontWeights.SemiBold;
        }
        button.Click += (_, _) => { if (button.IsEnabled) action(); };
        return button;
    }

    private void RequestInitialEndPosition()
    {
        if (_startVerse is null) return;
        _initialEndPositionPending = true;
        if (!IsLoaded && EndVerseScroll.ViewportHeight <= 0) return;
        _initialEndPositionPending = false;
        var revision = _versePresentationRevision;
        VerseChoicePresentation.Restore(EndVersePanel, EndVerseScroll, new VerseChoicePresentation.Anchor(_startVerse.Value, 0),
            () => revision == _versePresentationRevision);
    }

    private static void AddPlaceholder(Panel panel, string text) => panel.Children.Add(new TextBlock
    {
        Text = text,
        Foreground = new SolidColorBrush(Color.FromRgb(101, 112, 138)),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(8),
        FontSize = 15
    });

    private string BuildPath()
    {
        var parts = new[]
        {
            _testament is null ? null : TestamentName(_testament.Value),
            _book?.Name,
            _chapter is null ? null : UiText.F("第{0}章", _chapter),
            _startVerse is null ? null : UiText.F("第{0}节", _startVerse)
        };
        var selected = parts.OfType<string>().ToArray();
        return selected.Length > 0 ? string.Join("  ›  ", selected) : UiText.T("请先选择书卷分组");
    }

    private string BookChoiceName(BookInfo book) => _bible.Books.Count(other =>
        string.Equals(other.Name, book.Name, StringComparison.OrdinalIgnoreCase)) > 1
        ? $"{book.Name}（{(string.IsNullOrWhiteSpace(book.Code) ? book.Id.ToString() : book.Code)}）"
        : book.Name;

    private static string TestamentName(Testament testament) => testament switch
    {
        Testament.Old => UiText.T("旧约"),
        Testament.New => UiText.T("新约"),
        _ => UiText.T("其他书卷")
    };

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            e.Handled = true;
        }
    }

    [StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect { public int Left; public int Top; public int Right; public int Bottom; }
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);
}
