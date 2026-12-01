using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public partial class PassagePickerWindow : Window
{
    private readonly SpbBible _bible;
    private PickerStep _step = PickerStep.Testament;
    private Testament? _testament;
    private BookInfo? _book;
    private int? _chapter;
    private int? _startVerse;
    private int? _endVerse;
    private bool _wholeChapter;

    public PassagePickerWindow(SpbBible bible, PassageBlock? existing = null)
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            DialogResizeScaling.FitAndAttach(this, ContentScroll, ContentRoot, 920, 700);
        };
        _bible = bible;
        if (existing is not null)
        {
            _book = bible.GetBook(existing.BookId);
            _testament = _book.Testament;
            _chapter = existing.Chapter;
            _startVerse = existing.StartVerse;
            _endVerse = existing.EndVerse;
            var chapterVerses = bible.GetChapter(existing.BookId, existing.Chapter);
            _wholeChapter = existing.StartVerse == chapterVerses[0].Number &&
                            existing.EndVerse == chapterVerses[^1].Number;
            _step = PickerStep.Confirm;
        }

        ShowStep();
    }

    public PassageBlock? Result { get; private set; }

    private void ShowStep()
    {
        ChoicesPanel.Children.Clear();
        WholeChapterButton.Visibility = Visibility.Collapsed;
        BackButton.Visibility = _step == PickerStep.Testament ? Visibility.Hidden : Visibility.Visible;
        ConfirmButton.Visibility = _step == PickerStep.Confirm ? Visibility.Visible : Visibility.Collapsed;
        StepCounter.Text = _step == PickerStep.Confirm ? "确认" : $"第 {(int)_step + 1}/5 步";
        SelectionPath.Text = BuildPath();

        switch (_step)
        {
            case PickerStep.Testament:
                StepTitle.Text = "选择新约或旧约";
                StepHelp.Text = "第一步：请选择经文所在的约。";
                AddChoice("旧约（39卷）", () => SelectTestament(Testament.Old), wide: true);
                AddChoice("新约（27卷）", () => SelectTestament(Testament.New), wide: true);
                break;
            case PickerStep.Book:
                StepTitle.Text = "选择书卷";
                StepHelp.Text = $"已选择{TestamentName(_testament!.Value)}，请点击书卷名称。";
                foreach (var book in _bible.GetBooks(_testament.Value))
                {
                    var captured = book;
                    AddChoice(book.Name, () => SelectBook(captured));
                }
                break;
            case PickerStep.Chapter:
                StepTitle.Text = "选择章";
                StepHelp.Text = $"{_book!.Name}共有{_book.ChapterCount}章。";
                for (var chapter = 1; chapter <= _book.ChapterCount; chapter++)
                {
                    var captured = chapter;
                    AddChoice($"第{chapter}章", () => SelectChapter(captured));
                }
                break;
            case PickerStep.StartVerse:
                StepTitle.Text = "选择起始节";
                StepHelp.Text = $"可选择整章，或选择{_book!.Name}第{_chapter}章从哪一节开始。";
                WholeChapterButton.Visibility = Visibility.Visible;
                foreach (var verse in _bible.GetChapter(_book.Id, _chapter!.Value))
                {
                    var captured = verse.Number;
                    AddChoice($"第{captured}节", () => SelectStartVerse(captured));
                }
                break;
            case PickerStep.EndVerse:
                StepTitle.Text = "选择结束节";
                StepHelp.Text = "展示单节请选择“无”；展示范围请选择结束节。";
                AddChoice($"无（只显示第{_startVerse}节）", () => SelectEndVerse(_startVerse!.Value), wide: true, primary: true);
                foreach (var verse in _bible.GetChapter(_book!.Id, _chapter!.Value).Where(verse => verse.Number > _startVerse))
                {
                    var captured = verse.Number;
                    AddChoice($"到第{captured}节", () => SelectEndVerse(captured));
                }
                break;
            case PickerStep.Confirm:
                var selection = _bible.Select(_book!.Id, _chapter!.Value, _startVerse!.Value, _endVerse);
                StepTitle.Text = "确认经文范围";
                StepHelp.Text = _wholeChapter
                    ? "请检查后确认；返回上一步可以重新选择整章或起始节。"
                    : "请检查后确认；返回上一步可以重新选择结束节。";
                AddSummary(selection);
                break;
            default:
                throw new InvalidOperationException("未知的经文选择步骤。");
        }
    }

    private void SelectTestament(Testament testament)
    {
        _testament = testament;
        _book = null;
        _chapter = null;
        _startVerse = null;
        _endVerse = null;
        _wholeChapter = false;
        _step = PickerStep.Book;
        ShowStep();
    }

    private void SelectBook(BookInfo book)
    {
        _book = book;
        _chapter = null;
        _startVerse = null;
        _endVerse = null;
        _wholeChapter = false;
        _step = PickerStep.Chapter;
        ShowStep();
    }

    private void SelectChapter(int chapter)
    {
        _chapter = chapter;
        _startVerse = null;
        _endVerse = null;
        _wholeChapter = false;
        _step = PickerStep.StartVerse;
        ShowStep();
    }

    private void SelectStartVerse(int verse)
    {
        _startVerse = verse;
        _endVerse = null;
        _wholeChapter = false;
        _step = PickerStep.EndVerse;
        ShowStep();
    }

    private void SelectEndVerse(int verse)
    {
        _endVerse = verse;
        _wholeChapter = false;
        _step = PickerStep.Confirm;
        ShowStep();
    }

    private void WholeChapter_Click(object sender, RoutedEventArgs e)
    {
        var verses = _bible.GetChapter(_book!.Id, _chapter!.Value);
        _startVerse = verses[0].Number;
        _endVerse = verses[^1].Number;
        _wholeChapter = true;
        _step = PickerStep.Confirm;
        ShowStep();
    }

    private void AddChoice(string text, Action action, bool wide = false, bool primary = false)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = wide ? 300 : 150,
            MinHeight = 58,
            Margin = new Thickness(7),
            FontSize = 17,
            Tag = action
        };
        if (primary)
        {
            button.Style = (Style)FindResource("PrimaryButton");
        }
        button.Click += Choice_Click;
        ChoicesPanel.Children.Add(button);
    }

    private void AddSummary(PassageSelection selection)
    {
        var panel = new StackPanel { Width = 500, Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock
        {
            Text = selection.Reference,
            FontSize = 30,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        panel.Children.Add(new TextBlock
        {
            Text = string.Join(" ", selection.Verses.Select(verse => $"{verse.Number} {verse.Text}")),
            FontSize = 19,
            LineHeight = 32,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 18, 0, 20)
        });
        ChoicesPanel.Children.Add(panel);
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (_step != PickerStep.Confirm)
        {
            return;
        }

        Result = new PassageBlock
        {
            BookId = _book!.Id,
            Chapter = _chapter!.Value,
            StartVerse = _startVerse!.Value,
            EndVerse = _endVerse!.Value
        };
        DialogResult = true;
    }

    private void Choice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Action action })
        {
            action();
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        _step = _step switch
        {
            PickerStep.Book => PickerStep.Testament,
            PickerStep.Chapter => PickerStep.Book,
            PickerStep.StartVerse => PickerStep.Chapter,
            PickerStep.EndVerse => PickerStep.StartVerse,
            PickerStep.Confirm => _wholeChapter ? PickerStep.StartVerse : PickerStep.EndVerse,
            _ => PickerStep.Testament
        };
        ShowStep();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private string BuildPath()
    {
        var parts = new List<string>();
        if (_testament is not null) parts.Add(TestamentName(_testament.Value));
        if (_book is not null) parts.Add(_book.Name);
        if (_chapter is not null) parts.Add($"第{_chapter}章");
        if (_wholeChapter)
        {
            parts.Add("整章");
        }
        else
        {
            if (_startVerse is not null) parts.Add($"第{_startVerse}节");
            if (_endVerse is not null && _endVerse != _startVerse) parts.Add($"到第{_endVerse}节");
            if (_endVerse is not null && _endVerse == _startVerse) parts.Add("单节");
        }
        return parts.Count == 0 ? "尚未选择" : string.Join("  ›  ", parts);
    }

    private static string TestamentName(Testament testament) => testament == Testament.Old ? "旧约" : "新约";

    private enum PickerStep
    {
        Testament = 0,
        Book = 1,
        Chapter = 2,
        StartVerse = 3,
        EndVerse = 4,
        Confirm = 5
    }
}
