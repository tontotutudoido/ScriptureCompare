using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public partial class PassagePickerWindow : Window
{
    private readonly IBible _bible;
    private PickerStep _step = PickerStep.Testament;
    private Testament? _testament;
    private BookInfo? _book;
    private int? _chapter;
    private int? _startVerse;
    private int? _endVerse;
    private bool _wholeChapter;
    private int _versePresentationRevision;
    private bool _initialEndPositionPending;

    public PassagePickerWindow(IBible bible, PassageBlock? existing = null)
    {
        InitializeComponent();
        DialogTheme.Apply(this);
        UiText.ApplyDirection(this);
        SourceInitialized += (_, _) =>
        {
            DialogResizeScaling.FitAndAttach(this, ContentScroll, ContentRoot, 920, 700);
        };
        _bible = bible;
        ChoicesPanel.SizeChanged += (_, _) => UpdateEndTail();
        Title = UiText.F("选择经文 — {0}", bible.Title);
        existing = PassagePickerSeed.ForBible(bible, existing);
        if (existing is not null)
        {
            _book = bible.GetBook(existing.BookId);
            _testament = _book.Testament;
            _chapter = existing.Chapter;
            var chapterVerses = bible.GetChapter(existing.BookId, existing.Chapter);
            _startVerse = chapterVerses.First(verse => verse.Number <= existing.StartVerse && verse.EndNumber >= existing.StartVerse).Number;
            _endVerse = chapterVerses.First(verse => verse.Number <= existing.EndVerse && verse.EndNumber >= existing.EndVerse).EndNumber;
            _wholeChapter = _startVerse == chapterVerses[0].Number && _endVerse == chapterVerses[^1].EndNumber;
            _step = PickerStep.Confirm;
        }

        ShowStep();
        Loaded += (_, _) => { if (_initialEndPositionPending) RequestInitialEndPosition(); };
    }

    public PassageBlock? Result { get; private set; }

    private void ShowStep()
    {
        _versePresentationRevision++;
        ChoicesPanel.Children.Clear();
        VerseModeSwitch.Visibility = IsVerseStep ? Visibility.Visible : Visibility.Hidden;
        VerseChoicePresentation.SetRows(ChoicesPanel, ChoicesScroll, _step == PickerStep.EndVerse || IsVerseStep && VerseModeSwitch.IsDetailed);
        WholeChapterButton.Visibility = Visibility.Collapsed;
        SingleVerseActions.Visibility = _step == PickerStep.EndVerse ? Visibility.Visible : Visibility.Collapsed;
        if (_step != PickerStep.EndVerse) EndVerseTail.Height = 0;
        BackButton.Visibility = _step == PickerStep.Testament ? Visibility.Hidden : Visibility.Visible;
        ConfirmButton.Visibility = _step == PickerStep.Confirm ? Visibility.Visible : Visibility.Collapsed;
        StepCounter.Text = _step == PickerStep.Confirm ? UiText.T("确认") : UiText.F("第 {0}/5 步", (int)_step + 1);
        SelectionPath.Text = BuildPath();

        switch (_step)
        {
            case PickerStep.Testament:
                StepTitle.Text = UiText.T("选择书卷分组");
                StepHelp.Text = UiText.T("第一步：请选择经文所在的分组。");
                if (_bible.GetBooks(Testament.Old).Count > 0)
                    AddChoice(UiText.F("旧约（{0}卷）", _bible.GetBooks(Testament.Old).Count), () => SelectTestament(Testament.Old), wide: true);
                if (_bible.GetBooks(Testament.New).Count > 0)
                    AddChoice(UiText.F("新约（{0}卷）", _bible.GetBooks(Testament.New).Count), () => SelectTestament(Testament.New), wide: true);
                if (_bible.GetBooks(Testament.Other).Count > 0)
                    AddChoice(UiText.F("其他书卷（{0}卷）", _bible.GetBooks(Testament.Other).Count), () => SelectTestament(Testament.Other), wide: true);
                break;
            case PickerStep.Book:
                StepTitle.Text = UiText.T("选择书卷");
                StepHelp.Text = UiText.F("已选择{0}，请点击书卷名称。", TestamentName(_testament!.Value));
                foreach (var book in _bible.GetBooks(_testament.Value))
                {
                    var captured = book;
                    AddChoice(BookChoiceName(book), () => SelectBook(captured));
                }
                break;
            case PickerStep.Chapter:
                StepTitle.Text = UiText.T("选择章");
                StepHelp.Text = UiText.F("{0}有{1}章可选。", _book!.Name, _bible.GetChapterNumbers(_book.Id).Count);
                foreach (var chapter in _bible.GetChapterNumbers(_book.Id))
                {
                    var captured = chapter;
                    AddChoice(UiText.F("第{0}章", chapter), () => SelectChapter(captured));
                }
                break;
            case PickerStep.StartVerse:
                StepTitle.Text = UiText.T("选择起始节");
                StepHelp.Text = UiText.F("可选择整章，或选择{0}第{1}章从哪一节开始。", _book!.Name, _chapter);
                WholeChapterButton.Visibility = Visibility.Visible;
                foreach (var verse in _bible.GetChapter(_book.Id, _chapter!.Value))
                {
                    var captured = verse.Number;
                    AddVerseChoice(UiText.F("第{0}节", verse.Label), verse, () => SelectStartVerse(captured), _startVerse == verse.Number);
                }
                break;
            case PickerStep.EndVerse:
                StepTitle.Text = UiText.T("选择结束节");
                StepHelp.Text = UiText.T("展示单节请选择“无”；展示范围请选择结束节。");
                var firstVerse = _bible.GetChapter(_book!.Id, _chapter!.Value).First(verse => verse.Number == _startVerse);
                SingleVerseButton.Content = UiText.F("无（只显示第{0}节）", firstVerse.Label);
                foreach (var verse in _bible.GetChapter(_book!.Id, _chapter!.Value))
                {
                    var captured = verse.EndNumber;
                    AddVerseChoice(UiText.F("第{0}节", verse.Label), verse, () => SelectEndVerse(captured), _endVerse == verse.EndNumber,
                        contextOnly: verse.Number <= _startVerse, isStart: verse.Number == _startVerse);
                }
                break;
            case PickerStep.Confirm:
                var selection = _bible.Select(_book!.Id, _chapter!.Value, _startVerse!.Value, _endVerse);
                StepTitle.Text = UiText.T("确认经文范围");
                StepHelp.Text = _wholeChapter
                    ? UiText.T("请检查后确认；返回上一步可以重新选择整章或起始节。")
                    : UiText.T("请检查后确认；返回上一步可以重新选择结束节。");
                AddSummary(selection);
                break;
            default:
                throw new InvalidOperationException(UiText.T("未知的经文选择步骤。"));
        }
    }

    private bool IsVerseStep => _step is PickerStep.StartVerse or PickerStep.EndVerse;

    private void VerseDisplayMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_bible is null || !IsVerseStep) return;
        var anchor = VerseChoicePresentation.Capture(ChoicesPanel, ChoicesScroll);
        // ShowStep redraws only choices from the current state; no selection
        // method is called and the switch itself keeps keyboard focus.
        ShowStep();
        var revision = _versePresentationRevision;
        VerseChoicePresentation.Restore(ChoicesPanel, ChoicesScroll, anchor, () => revision == _versePresentationRevision);
    }

    private void VerseChoicesScroll_Changed(object sender, ScrollChangedEventArgs e)
    {
        if (e.ViewportWidthChange != 0 && IsVerseStep)
            VerseChoicePresentation.SetRows(ChoicesPanel, ChoicesScroll, _step == PickerStep.EndVerse || VerseModeSwitch.IsDetailed);
        if (ChoicesPanel is not null && EndVerseTail is not null) UpdateEndTail();
    }

    private void UpdateEndTail() => VerseChoicePresentation.ReserveLastRowAtTop(ChoicesPanel, ChoicesScroll, EndVerseTail, _step == PickerStep.EndVerse);

    private void AddVerseChoice(string label, BibleVerse verse, Action action, bool selected, bool contextOnly = false, bool isStart = false)
    {
        var button = AddChoice(isStart ? label + " · " + UiText.T("起始节") : label, action);
        VerseChoicePresentation.Mark(button, verse.Number);
        if (VerseModeSwitch.IsDetailed) VerseChoicePresentation.ShowText(button, verse.Label, verse.Text, isStart);
        System.Windows.Automation.AutomationProperties.SetName(button,
            label + (isStart ? " · " + UiText.T("起始节") : "") + (VerseModeSwitch.IsDetailed ? " " + verse.Text : ""));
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
            return;
        }
        if (selected)
        {
            button.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
            button.SetResourceReference(BorderBrushProperty, "AccentBrush");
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
        RequestInitialEndPosition();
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
        _endVerse = verses[^1].EndNumber;
        _wholeChapter = true;
        _step = PickerStep.Confirm;
        ShowStep();
    }

    private Button AddChoice(string text, Action action, bool wide = false, bool primary = false)
    {
        var button = new Button
        {
            Content = text,
            ContentTemplate = (DataTemplate)FindResource("PickerChoiceLabel"),
            MinWidth = wide ? 300 : 150,
            MaxWidth = wide ? 340 : 190,
            MinHeight = 50,
            Margin = new Thickness(6),
            FontSize = 17,
            Tag = action
        };
        if (primary)
        {
            button.Style = (Style)FindResource("PrimaryButton");
        }
        button.Click += Choice_Click;
        ChoicesPanel.Children.Add(button);
        return button;
    }

    private void AddSummary(PassageSelection selection)
    {
        var panel = new StackPanel { Width = 500, Margin = new Thickness(20), FlowDirection = FlowDirection.LeftToRight };
        panel.Children.Add(new TextBlock
        {
            Text = selection.Reference,
            FontSize = 30,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        panel.Children.Add(new TextBlock
        {
            Text = string.Join(" ", selection.Verses.Select(verse => $"{verse.Label} {verse.Text}")),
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
        Result.Capture(_bible);
        DialogResult = true;
    }

    private void Choice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { IsEnabled: true, Tag: Action action })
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
        if (_step == PickerStep.EndVerse) RequestInitialEndPosition();
    }

    private void SingleVerse_Click(object sender, RoutedEventArgs e)
    {
        if (_step != PickerStep.EndVerse || _book is null || _chapter is null || _startVerse is null) return;
        var verse = _bible.GetChapter(_book.Id, _chapter.Value).First(item => item.Number == _startVerse.Value);
        SelectEndVerse(verse.EndNumber);
    }

    private void RequestInitialEndPosition()
    {
        if (_step != PickerStep.EndVerse || _startVerse is null) return;
        _initialEndPositionPending = true;
        if (!IsLoaded && ChoicesScroll.ViewportHeight <= 0) return;
        _initialEndPositionPending = false;
        var revision = _versePresentationRevision;
        VerseChoicePresentation.Restore(ChoicesPanel, ChoicesScroll, new VerseChoicePresentation.Anchor(_startVerse.Value, 0),
            () => revision == _versePresentationRevision && _step == PickerStep.EndVerse);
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
        if (_chapter is not null) parts.Add(UiText.F("第{0}章", _chapter));
        if (_wholeChapter)
        {
            parts.Add(UiText.T("整章"));
        }
        else
        {
            if (_startVerse is not null) parts.Add(UiText.F("第{0}节", _startVerse));
            if (_endVerse is not null && _endVerse != _startVerse) parts.Add(UiText.F("到第{0}节", _endVerse));
            if (_endVerse is not null && _endVerse == _startVerse) parts.Add(UiText.T("单节"));
        }
        return parts.Count == 0 ? UiText.T("尚未选择") : string.Join("  ›  ", parts);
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
