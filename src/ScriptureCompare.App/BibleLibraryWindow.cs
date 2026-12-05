using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

/// <summary>The persistent list of imported Bibles and their original import reports.</summary>
public sealed class BibleLibraryWindow : Window
{
    private readonly BibleLibrary _library;
    private readonly BibleLibraryWorkflow _workflow;
    private readonly ListBox _entries;
    private readonly TextBlock _emptyMessage;
    private readonly TextBlock _selectionDetail;
    private readonly Button _useButton;
    private readonly Button _reportButton;
    private readonly Button _renameButton;
    private readonly Button _deleteButton;
    private readonly Button _importButton;
    private bool _busy;

    public BibleLibrarySelection? Selection { get; private set; }

    // Tests supply explicit answers and capture notices without native dialogs.
    // Production leaves these unset and always asks before deleting an entry.
    internal Func<BibleLibraryEntry, bool>? DeleteConfirmation { get; set; }
    internal Action<string>? DeleteNotification { get; set; }

    public BibleLibraryWindow(BibleLibrary library, BibleLibraryWorkflow workflow)
    {
        _library = library;
        _workflow = workflow;
        UiText.ApplyDirection(this);
        Title = UiText.T("圣经译本");
        Width = 900;
        Height = 680;
        MinWidth = 360;
        MinHeight = 300;
        Background = ThemeBrush("PageBrush");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var layout = new Grid { Margin = new Thickness(20) };
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.Children.Add(new TextBlock
        {
            Text = UiText.T("已导入的圣经译本"),
            FontSize = 23,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        var help = new TextBlock
        {
            Text = UiText.T("切换只影响之后选取的经文。已有经文页和当前投影保持原样。"),
            FontSize = 14,
            Foreground = ThemeBrush("MutedTextBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 12)
        };
        Grid.SetRow(help, 1);
        body.Children.Add(help);
        _emptyMessage = new TextBlock
        {
            Text = UiText.T("还没有导入译本。点击下方“导入译本”，选择下载的圣经文件；导入后会保存在本机列表中。"),
            FontSize = 16,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(8, 24, 8, 24)
        };
        Grid.SetRow(_emptyMessage, 2);
        body.Children.Add(_emptyMessage);
        _entries = new ListBox
        {
            MinHeight = 72,
            MaxHeight = 365,
            BorderBrush = ThemeBrush("BorderBrush"),
            Background = ThemeBrush("SurfaceBrush"),
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_entries, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(_entries, ScrollBarVisibility.Auto);
        _entries.SelectionChanged += (_, _) => UpdateSelection();
        _entries.MouseDoubleClick += async (_, args) =>
        {
            if (args.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(_entries, source) is ListBoxItem)
                await UseSelectedAsync();
        };
        _entries.KeyDown += async (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                await UseSelectedAsync();
            }
        };
        Grid.SetRow(_entries, 2);
        body.Children.Add(_entries);
        _selectionDetail = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 13,
            Foreground = ThemeBrush("MutedTextBrush"),
            Margin = new Thickness(2, 10, 2, 0)
        };
        Grid.SetRow(_selectionDetail, 3);
        body.Children.Add(_selectionDetail);
        layout.Children.Add(new Border
        {
            Child = new ScrollViewer
            {
                Content = body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            },
            Padding = new Thickness(16),
            Background = ThemeBrush("SurfaceBrush"),
            BorderBrush = ThemeBrush("BorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8)
        });

        var actions = new UniformGrid
        {
            Columns = 3,
            Margin = new Thickness(0, 10, 0, 0)
        };
        _importButton = ActionButton(UiText.T("导入译本"), async (_, _) => await ImportAsync());
        _reportButton = ActionButton(UiText.T("查看读取报告"), (_, _) => ShowSelectedReport());
        _renameButton = ActionButton(UiText.T("重命名"), (_, _) => RenameSelected());
        _deleteButton = ActionButton(UiText.T("删除译本"), (_, _) => DeleteSelected());
        _deleteButton.SetResourceReference(StyleProperty, "DangerButton");
        _useButton = ActionButton(UiText.T("使用此译本"), async (_, _) => await UseSelectedAsync(), primary: true);
        actions.Children.Add(_importButton);
        actions.Children.Add(_reportButton);
        actions.Children.Add(_renameButton);
        actions.Children.Add(_deleteButton);
        actions.Children.Add(ActionButton(UiText.T("关闭"), (_, _) => Close()));
        actions.Children.Add(_useButton);
        Grid.SetRow(actions, 1);
        layout.Children.Add(actions);
        Content = layout;
        DialogTheme.Apply(this);

        var scale = UiScaleService.GetScale(UiScaleService.CurrentKey);
        UiScaleService.Apply(layout, scale);
        SourceInitialized += (_, _) => UiScaleService.FitToWorkArea(this,
            900 * scale, 680 * scale, 360, 300);
        Closing += (_, args) => { if (_busy) args.Cancel = true; };
        RefreshEntries();
    }

    private void RefreshEntries(Guid? keepSelectedId = null)
    {
        var entries = _library.GetEntries();
        var activeId = _library.GetActiveEntry()?.Id;
        var selectedId = keepSelectedId ?? activeId;
        _entries.Items.Clear();
        foreach (var entry in entries)
        {
            var panel = new StackPanel { Margin = new Thickness(2, 1, 2, 3) };
            panel.Children.Add(new TextBlock
            {
                Text = (entry.Id == activeId ? UiText.T("当前使用 · ") : "") + entry.Name,
                FontWeight = FontWeights.SemiBold,
                FontSize = 17,
                Foreground = ThemeBrush(entry.Id == activeId ? "AccentBrush" : "TextBrush"),
                TextWrapping = TextWrapping.Wrap
            });
            panel.Children.Add(new TextBlock
            {
                Text = entry.SourceFileName + " · " + entry.Format + UiText.T(" · 读取报告已保存"),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeBrush("MutedTextBrush"),
                Margin = new Thickness(0, 5, 0, 0)
            });
            var row = new ListBoxItem
            {
                Content = panel, Tag = entry,
                Padding = new Thickness(12), Margin = new Thickness(0, 2, 0, 2)
            };
            _entries.Items.Add(row);
            if (entry.Id == selectedId) _entries.SelectedItem = row;
        }
        _emptyMessage.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _entries.Visibility = entries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_entries.SelectedItem is null && _entries.Items.Count > 0)
            _entries.SelectedIndex = 0;
        UpdateSelection();
    }

    private BibleLibraryEntry? SelectedEntry => (_entries.SelectedItem as ListBoxItem)?.Tag as BibleLibraryEntry;

    private void UpdateSelection()
    {
        var entry = SelectedEntry;
        _reportButton.IsEnabled = !_busy && entry is not null;
        _renameButton.IsEnabled = !_busy && entry is not null;
        _deleteButton.IsEnabled = !_busy && entry is not null;
        _useButton.IsEnabled = !_busy && entry is not null;
        _selectionDetail.Text = entry is null ? "" :
            UiText.F("导入时间：{0}。读取报告随译本保留，可在这里随时查看、复制或导出。", entry.ImportedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _entries.IsEnabled = !busy;
        _importButton.IsEnabled = !busy;
        UpdateSelection();
    }

    private async Task ImportAsync()
    {
        if (_busy) return;
        var path = BibleLibraryWorkflow.ChooseImportPath(this);
        if (path is null) return;
        SetBusy(true);
        try
        {
            var selection = await _workflow.ImportFileAsync(path, this);
            if (selection is not null)
            {
                Selection = selection;
                _busy = false;
                DialogResult = true;
            }
            else RefreshEntries();
        }
        finally { SetBusy(false); }
    }

    private async Task UseSelectedAsync()
    {
        if (_busy || SelectedEntry is not { } entry) return;
        SetBusy(true);
        try
        {
            var selection = await _workflow.LoadEntryAsync(entry, this);
            if (selection is null) return;
            Selection = selection;
            _busy = false;
            DialogResult = true;
        }
        finally { SetBusy(false); }
    }

    private void ShowSelectedReport()
    {
        if (_busy || SelectedEntry is not { } entry) return;
        try
        {
            // Use the report kept at import time, including its source-file observations.
            var report = _library.GetReport(entry.Id);
            new BibleImportReportWindow(report, !report.HasErrors, reviewOnly: true) { Owner = this }.ShowDialog();
        }
        catch (Exception exception)
        {
            BibleLibraryWorkflow.ShowError(this, UiText.T("暂时无法打开这份读取报告"), exception.Message);
        }
    }

    private void RenameSelected()
    {
        if (_busy || SelectedEntry is not { } entry) return;
        var rename = new BibleRenameWindow(entry) { Owner = this };
        if (rename.ShowDialog() != true || rename.NewName is null) return;
        SetBusy(true);
        try
        {
            _library.Rename(entry.Id, rename.NewName);
            // Editing the name of another list entry must not activate it.
            RefreshEntries(entry.Id);
        }
        catch (Exception exception)
        {
            BibleLibraryWorkflow.ShowError(this, UiText.T("名称没有保存"), exception.Message);
        }
        finally { SetBusy(false); }
    }

    internal BibleLibraryDeleteResult? DeleteSelected()
    {
        if (_busy || SelectedEntry is not { } entry) return null;
        if (!(DeleteConfirmation?.Invoke(entry) ?? ConfirmDelete(entry))) return null;
        var activeDeleted = false;
        SetBusy(true);
        try
        {
            var result = _library.Delete(entry.Id);
            activeDeleted = result.WasActive;
            Selection = null;
            RefreshEntries();
            if (result.WasActive)
                _selectionDetail.Text = UiText.T("当前译本已删除。请另选或导入译本；已有经文和投影保持原样。");
            if (!result.StoredFilesDeleted)
                NotifyDelete(UiText.T("删除译本"),
                    UiText.T("译本已从列表移除。软件保留了额外或无法清理的本机文件；原下载、已有经文和当前投影保持原样。"), error: false);
            return result;
        }
        catch (Exception exception)
        {
            NotifyDelete(UiText.T("译本没有删除"), exception.Message, error: true);
            return null;
        }
        finally
        {
            SetBusy(false);
            if (activeDeleted)
                _selectionDetail.Text = UiText.T("当前译本已删除。请另选或导入译本；已有经文和投影保持原样。");
        }
    }

    private bool ConfirmDelete(BibleLibraryEntry entry)
    {
        var message = UiText.F("确定删除“{0}”吗？\n\n这会从列表移除译本，并删除软件保存的副本和读取报告。原下载文件不会删除；已有经文页和当前投影保持原样。", entry.Name);
        if (_library.GetActiveEntry()?.Id == entry.Id)
            message += "\n\n" + UiText.T("这是当前使用的译本。删除后请另选译本继续添加经文；歌词和图片仍可使用。");
        return MessageBox.Show(this, message, UiText.T("删除译本"), MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private void NotifyDelete(string title, string message, bool error)
    {
        if (DeleteNotification is { } notification) notification(message);
        else if (error) BibleLibraryWorkflow.ShowError(this, title, message);
        else MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static Brush ThemeBrush(string key) => (Brush)Application.Current.FindResource(key);

    private static Button ActionButton(string label, RoutedEventHandler action, bool primary = false)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding());
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
        var button = new Button
        {
            Content = label,
            ContentTemplate = new DataTemplate { VisualTree = text },
            MinHeight = 38,
            Padding = new Thickness(12, 6, 12, 6),
            FontSize = 14,
            Margin = new Thickness(4),
            IsDefault = primary
        };
        if (primary)
        {
            button.SetResourceReference(StyleProperty, "PrimaryButton");
        }
        button.Click += action;
        return button;
    }
}
