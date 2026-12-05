using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public partial class SingleScreenPassagePickerWindow : Window
{
    private readonly IBible _bible;
    private Testament? _testament;
    private BookInfo? _book;
    private int? _chapter;
    private int? _startVerse;

    public SingleScreenPassagePickerWindow(IBible bible, PassageBlock? existing = null)
    {
        InitializeComponent();
        DialogTheme.Apply(this);
        UiText.ApplyDirection(this);
        SourceInitialized += (_, _) =>
        {
            DialogResizeScaling.FitAndAttach(this, ContentScroll, ContentRoot, 1240, 680);
        };
        _bible = bible;
        Title = UiText.F("选择经文 — {0}", bible.Title);
        existing = PassagePickerSeed.ForBible(bible, existing);
        if (existing is not null)
        {
            _book = bible.GetBook(existing.BookId);
            _testament = _book.Testament;
            _chapter = existing.Chapter;
            _startVerse = bible.GetChapter(existing.BookId, existing.Chapter)
                .First(verse => verse.Number <= existing.StartVerse && verse.EndNumber >= existing.StartVerse).Number;
        }

        RenderAll();
    }

    public PassageBlock? Result { get; private set; }

    private void RenderAll()
    {
        RenderTestaments();
        RenderBooks();
        RenderChapters();
        RenderStartVerses();
        RenderEndVerses();
        SelectionPathText.Text = BuildPath();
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
        WholeChapterButton.Visibility = _chapter is null ? Visibility.Collapsed : Visibility.Visible;
        if (_book is null || _chapter is null)
        {
            AddPlaceholder(StartVersePanel, UiText.T("请先选择章"));
            return;
        }

        foreach (var verse in _bible.GetChapter(_book.Id, _chapter.Value))
        {
            var selectedVerse = verse.Number;
            StartVersePanel.Children.Add(ChoiceButton(verse.Label, () => SelectStartVerse(selectedVerse), _startVerse == selectedVerse, 58));
        }
    }

    private void RenderEndVerses()
    {
        EndVersePanel.Children.Clear();
        SingleVerseButton.Visibility = _startVerse is null ? Visibility.Collapsed : Visibility.Visible;
        if (_book is null || _chapter is null || _startVerse is null)
        {
            AddPlaceholder(EndVersePanel, UiText.T("请先选择起始节"));
            return;
        }

        foreach (var verse in _bible.GetChapter(_book.Id, _chapter.Value).Where(verse => verse.Number > _startVerse.Value))
        {
            var selectedVerse = verse.EndNumber;
            EndVersePanel.Children.Add(ChoiceButton(verse.Label, () => Complete(_startVerse.Value, selectedVerse), false, 58));
        }
    }

    private void SelectTestament(Testament testament)
    {
        _testament = testament;
        _book = null;
        _chapter = null;
        _startVerse = null;
        RenderAll();
    }

    private void SelectBook(BookInfo book)
    {
        _book = book;
        _chapter = null;
        _startVerse = null;
        RenderAll();
    }

    private void SelectChapter(int chapter)
    {
        _chapter = chapter;
        _startVerse = null;
        RenderAll();
    }

    private void SelectStartVerse(int verse)
    {
        _startVerse = verse;
        RenderAll();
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
        button.Click += (_, _) => action();
        return button;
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
}
