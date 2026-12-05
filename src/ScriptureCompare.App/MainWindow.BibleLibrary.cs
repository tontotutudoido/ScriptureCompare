using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public partial class MainWindow
{
    private BibleLibrary? _bibleLibrary;
    private BibleLibraryWorkflow? _bibleLibraryWorkflow;
    private Guid? _activeBibleId;
    private bool _changingBible;

    public void ConfigureBibleLibrary(BibleLibrary library, BibleLibrarySelection? selection)
    {
        _bibleLibrary = library;
        _bibleLibraryWorkflow = new BibleLibraryWorkflow(library);
        if (selection is not null) ApplyBibleSelection(selection);
        else UpdateActiveBibleUi();
    }

    private void UpdateActiveBibleUi()
    {
        RefreshEmptyBiblePresentation();
        var name = _bible.Books.Count == 0 ? UiText.T("尚未导入译本 · 点击“导入”添加") : UiText.F("当前圣经：{0}", _bible.Title);
        CurrentBibleText.Text = name;
        CurrentBibleText.ToolTip = name;
        Title = _bible.Books.Count == 0 ? UiText.T("圣经投影") : UiText.F("圣经投影 — {0}", _bible.Title);
        BibleImportReportButton.Visibility = Visibility.Visible;
        BibleImportReportButton.Content = UiText.T("译本 ▾");
        BibleImportReportButton.ToolTip = _bibleImportReport is not null
            ? UiText.F("当前译本：{0}\n读取报告已保存，可查看读取范围与编号说明，或切换译本。", _bible.Title)
            : UiText.T("管理已导入的圣经译本，并查看读取报告。");
        QuickReferenceTextBox.IsEnabled = _bible.Books.Count > 0;
    }

    private bool EnsureBibleAvailable()
    {
        if (_bible.Books.Count > 0) return true;
        MessageBox.Show(this, UiText.T("请先点击“导入 → 圣经译本”添加译本，再选取经文。"), UiText.T("尚未导入译本"),
            MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private void CaptureExistingScripture()
    {
        // Resolve against the previous active translation before it can change.
        foreach (var block in _currentPlan.Pages.SelectMany(page => page.Passages).Concat(_currentPlan.Passages))
            block.Capture(_bible);
        if (_copiedPage is not null)
            foreach (var block in _copiedPage.Passages) block.Capture(_bible);
    }

    internal void ApplyBibleSelection(BibleLibrarySelection selection)
    {
        if (!selection.Result.CanUse || selection.Result.Bible is not { } bible)
            throw new InvalidOperationException(UiText.T("本软件尚未能读取这个译本文件。"));
        CaptureExistingScripture();
        _bible = new NamedBible(bible, selection.Entry.Name);
        _referenceParser = new PassageReferenceParser(_bible);
        _activeBibleId = selection.Entry.Id;
        _bibleImportReport = selection.Result.Report;
        UpdateActiveBibleUi();
        // Do not mark the meeting changed or rebuild the current live snapshot.
        StatusText.Text = UiText.F("已切换到“{0}” · 仅用于之后选取的经文，已有页面和当前投影保持原样", selection.Entry.Name);
    }

    internal void RefreshActiveBibleName()
    {
        if (_bibleLibrary?.GetActiveEntry() is not { } entry || entry.Id != _activeBibleId ||
            entry.Name == _bible.Title) return;
        CaptureExistingScripture();
        _bible = new NamedBible(_bible, entry.Name);
        _referenceParser = new PassageReferenceParser(_bible);
        UpdateActiveBibleUi();
        StatusText.Text = UiText.F("当前译本名称已改为“{0}”", entry.Name);
    }

    internal void SynchronizeActiveBibleAfterLibraryChange()
    {
        if (_bibleLibrary is null) return;
        if (_activeBibleId is Guid activeId && !_bibleLibrary.GetEntries().Any(entry => entry.Id == activeId))
        {
            // Existing pages and copied pages keep their own source text even
            // when the library no longer owns the original download copy.
            CaptureExistingScripture();
            _bible = EmptyBible.Instance;
            _referenceParser = new PassageReferenceParser(_bible);
            _activeBibleId = null;
            _bibleImportReport = null;
            UpdateActiveBibleUi();
            StatusText.Text = UiText.T("当前译本已删除。请另选或导入译本；已有经文和投影保持原样。");
            return;
        }
        RefreshActiveBibleName();
    }

    private void ImportMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        UiText.ApplyDirection(menu);
        menu.IsOpen = true;
    }

    private async void ImportBible_Click(object sender, RoutedEventArgs e)
    {
        if (_changingBible) return;
        EnsureBibleLibraryConfigured();
        var picker = new OpenFileDialog
        {
            Title = UiText.T("导入圣经译本"),
            Filter = UiText.T("圣经译本 (*.zip;*.xml;*.usx;*.osis;*.vpl;*.usfm;*.sfm)|*.zip;*.xml;*.usx;*.osis;*.vpl;*.usfm;*.sfm|VPL 逐节文本 (*.vpl;*.txt)|*.vpl;*.txt"),
            CheckFileExists = true,
            Multiselect = false
        };
        if (picker.ShowDialog(this) != true) return;
        _changingBible = true;
        try
        {
            CaptureExistingScripture();
            var selection = await _bibleLibraryWorkflow!.ImportFileAsync(picker.FileName, this);
            if (selection is not null) ApplyBibleSelection(selection);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, UiText.F("译本未能导入，当前聚会和投影保持原样。\n\n{0}", exception.Message), UiText.T("无法导入译本"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _changingBible = false; }
    }

    private void EnsureBibleLibraryConfigured()
    {
        if (_bibleLibraryWorkflow is not null) return;
        _bibleLibrary = new BibleLibrary(_store.RootDirectory);
        _bibleLibraryWorkflow = new BibleLibraryWorkflow(_bibleLibrary);
    }

    private async Task OpenBibleLibraryAsync()
    {
        if (_changingBible) return;
        EnsureBibleLibraryConfigured();
        _changingBible = true;
        try
        {
            CaptureExistingScripture();
            var selection = await _bibleLibraryWorkflow!.SelectAsync(this);
            if (selection is not null) ApplyBibleSelection(selection);
            SynchronizeActiveBibleAfterLibraryChange();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, UiText.F("暂时无法打开译本列表。\n\n{0}", exception.Message), UiText.T("圣经译本"),
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _changingBible = false; }
    }
}
