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
    private readonly SpbBible _bible;
    private Testament? _testament;
    private BookInfo? _book;
    private int? _chapter;
    private int? _startVerse;

    public SingleScreenPassagePickerWindow(SpbBible bible, PassageBlock? existing = null)
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            DialogResizeScaling.FitAndAttach(this, ContentScroll, ContentRoot, 1240, 680);
        };
        _bible = bible;
        if (existing is not null)
        {
            _book = bible.GetBook(existing.BookId);
            _testament = _book.Testament;
            _chapter = existing.Chapter;
            _startVerse = existing.StartVerse;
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
        TestamentPanel.Children.Add(ChoiceButton("旧约", () => SelectTestament(Testament.Old), _testament == Testament.Old, 120));
        TestamentPanel.Children.Add(ChoiceButton("新约", () => SelectTestament(Testament.New), _testament == Testament.New, 120));
    }

    private void RenderBooks()
    {
        BookPanel.Children.Clear();
        if (_testament is null)
        {
            AddPlaceholder(BookPanel, "请先点击新约或旧约");
            return;
        }

        foreach (var book in _bible.GetBooks(_testament.Value))
        {
            var selectedBook = book;
            BookPanel.Children.Add(ChoiceButton(book.Name, () => SelectBook(selectedBook), _book?.Id == book.Id, 118));
        }
    }

    private void RenderChapters()
    {
        ChapterPanel.Children.Clear();
        if (_book is null)
        {
            AddPlaceholder(ChapterPanel, "请先选择书卷");
            return;
        }

        for (var chapter = 1; chapter <= _book.ChapterCount; chapter++)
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
            AddPlaceholder(StartVersePanel, "请先选择章");
            return;
        }

        foreach (var verse in _bible.GetChapter(_book.Id, _chapter.Value))
        {
            var selectedVerse = verse.Number;
            StartVersePanel.Children.Add(ChoiceButton($"{selectedVerse}", () => SelectStartVerse(selectedVerse), _startVerse == selectedVerse, 58));
        }
    }

    private void RenderEndVerses()
    {
        EndVersePanel.Children.Clear();
        SingleVerseButton.Visibility = _startVerse is null ? Visibility.Collapsed : Visibility.Visible;
        if (_book is null || _chapter is null || _startVerse is null)
        {
            AddPlaceholder(EndVersePanel, "请先选择起始节");
            return;
        }

        foreach (var verse in _bible.GetChapter(_book.Id, _chapter.Value).Where(verse => verse.Number > _startVerse.Value))
        {
            var selectedVerse = verse.Number;
            EndVersePanel.Children.Add(ChoiceButton($"{selectedVerse}", () => Complete(_startVerse.Value, selectedVerse), false, 58));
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
        Complete(verses[0].Number, verses[^1].Number);
    }

    private void SingleVerse_Click(object sender, RoutedEventArgs e) => Complete(_startVerse!.Value, _startVerse.Value);

    private void Complete(int startVerse, int endVerse)
    {
        Result = new PassageBlock
        {
            BookId = _book!.Id,
            Chapter = _chapter!.Value,
            StartVerse = startVerse,
            EndVerse = endVerse
        };
        DialogResult = true;
    }

    private Button ChoiceButton(string text, Action action, bool selected, double minWidth)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = minWidth,
            Style = (Style)FindResource("PinnedChoiceButton")
        };
        if (selected)
        {
            button.Background = new SolidColorBrush(Color.FromRgb(49, 94, 251));
            button.Foreground = Brushes.White;
            button.FontWeight = FontWeights.Bold;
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
            _testament is null ? null : _testament == Testament.Old ? "旧约" : "新约",
            _book?.Name,
            _chapter is null ? null : $"第{_chapter}章",
            _startVerse is null ? null : $"第{_startVerse}节"
        };
        var selected = parts.OfType<string>().ToArray();
        return selected.Length > 0 ? string.Join("  ›  ", selected) : "请先选择新约或旧约";
    }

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
