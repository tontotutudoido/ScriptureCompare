using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public sealed record BibleLibrarySelection(BibleLibraryEntry Entry, BibleImportResult Result);

/// <summary>Imports only after review; changing this library never edits meeting pages.</summary>
public sealed class BibleLibraryWorkflow
{
    private readonly BibleLibrary _library;

    public BibleLibraryWorkflow(BibleLibrary library) => _library = library;

    public async Task<BibleLibrarySelection?> ImportFileAsync(string path, Window? owner, bool recheck = false)
    {
        try
        {
            var preparation = await WithProgressAsync(() => _library.PrepareImport(path),
                UiText.T("正在读取译本并整理报告…"), Path.GetFileName(path), owner);
            using var prepared = preparation.Value;
            if (preparation.Cancelled) return null;

            if (prepared.ExistingEntry is { } existing)
            {
                var reuse = await WithProgressAsync(() => TryLoadExisting(existing),
                    UiText.T("正在核对已导入译本…"), existing.Name, owner);
                if (reuse.Cancelled) return null;
                if (reuse.Value is { CanUse: true, Bible: not null } usable)
                {
                    var useExisting = Ask(owner,
                        UiText.F("“{0}”已在译本列表中，不会重复导入。\n\n是否切换到这个译本？切换只影响之后选取的经文，已有页面和当前投影保持原样。", existing.Name),
                        MessageBoxButton.YesNo, MessageBoxImage.Information);
                    if (useExisting != MessageBoxResult.Yes) return null;
                    _library.SetActive(existing.Id);
                    return new BibleLibrarySelection(existing, usable);
                }
                // A changed reader or damaged managed copy must be reviewed again.
                // A healthy original download can repair that entry without creating
                // a second translation or silently accepting a new report.
            }

            var result = prepared.Result;
            var review = new BibleImportReportWindow(result.Report, result.CanUse,
                confirmText: recheck ? UiText.T("确认检查并使用") : UiText.T("导入并使用"), cancelText: recheck ? UiText.T("取消检查") : UiText.T("取消导入"));
            SetOwner(review, owner);
            if (review.ShowDialog() != true)
            {
                if (review.ChooseAnotherRequested)
                {
                    var another = ChooseImportPath(owner);
                    if (another is not null) return await ImportFileAsync(another, owner);
                }
                return null;
            }
            if (!result.CanUse || result.Bible is null) return null;

            // A prepared import keeps the exact checked file alive until it is committed.
            var commit = await WithProgressAsync(() => _library.CommitImport(prepared),
                UiText.T("正在保存译本与读取报告…"), Path.GetFileName(path), owner, allowCancel: false);
            return new BibleLibrarySelection(commit.Value,
                new BibleImportResult(result.Bible, _library.GetReport(commit.Value.Id)));
        }
        catch (Exception exception)
        {
            ShowError(owner, UiText.T("译本没有导入"), exception.Message);
            return null;
        }
    }

    private BibleImportResult? TryLoadExisting(BibleLibraryEntry entry)
    {
        try { return _library.Load(entry.Id); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidDataException or System.Text.Json.JsonException or InvalidOperationException) { return null; }
    }

    public Task<BibleLibrarySelection?> SelectAsync(Window owner) => SelectCoreAsync(owner);

    internal Task<BibleLibrarySelection?> SelectAtStartupAsync() => SelectCoreAsync(null);

    private Task<BibleLibrarySelection?> SelectCoreAsync(Window? owner)
    {
        try
        {
            var window = new BibleLibraryWindow(_library, this);
            SetOwner(window, owner);
            window.ShowDialog();
            return Task.FromResult(window.Selection);
        }
        catch (Exception exception)
        {
            ShowError(owner, UiText.T("暂时无法打开译本列表"), exception.Message + UiText.T("\n\n已有资料均保留，程序没有重建或清空译本库。"));
            return Task.FromResult<BibleLibrarySelection?>(null);
        }
    }

    public async Task<BibleLibrarySelection?> LoadEntryAsync(BibleLibraryEntry entry, Window? owner,
        bool makeActive = true)
    {
        try
        {
            var load = await WithProgressAsync(() => _library.Load(entry.Id),
                UiText.T("正在打开译本…"), entry.Name, owner);
            if (load.Cancelled) return null;
            if (!load.Value.CanUse || load.Value.Bible is null)
            {
                if (System.Linq.Enumerable.Any(load.Value.Report.Issues, issue => issue.Code == "LIBRARY_READER_CHANGED") &&
                    File.Exists(load.Value.Report.SourcePath))
                {
                    // Recheck the owned copy after a reader upgrade. The user
                    // does not need to find a download they may have moved.
                    return await ImportFileAsync(load.Value.Report.SourcePath, owner, recheck: true);
                }
                var report = new BibleImportReportWindow(load.Value.Report, false, reviewOnly: true);
                SetOwner(report, owner);
                report.ShowDialog();
                return null;
            }
            if (makeActive) _library.SetActive(entry.Id);
            return new BibleLibrarySelection(entry, load.Value);
        }
        catch (Exception exception)
        {
            ShowError(owner, UiText.T("暂时无法读取这个译本文件"), exception.Message + UiText.T("\n\n可以重新下载并导入同一译本的完整文件，或从列表选择其他已保存的译本。已保存的聚会不会被修改。"));
            return null;
        }
    }

    internal static string? ChooseImportPath(Window? owner)
    {
        var dialog = new OpenFileDialog
        {
            Title = UiText.T("导入圣经译本"),
            Filter = UiText.T("圣经文件") + " (*.zip;*.xml;*.usx;*.osis;*.vpl;*.usfm;*.sfm)|*.zip;*.xml;*.usx;*.osis;*.vpl;*.usfm;*.sfm|" + UiText.T("VPL 逐节文本") + " (*.vpl;*.txt)|*.vpl;*.txt|" + UiText.T("所有文件") + " (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        return (owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true ? dialog.FileName : null;
    }

    internal static void ShowError(Window? owner, string heading, string message) =>
        Ask(owner, heading + "\n\n" + message, MessageBoxButton.OK, MessageBoxImage.Error);

    private static MessageBoxResult Ask(Window? owner, string text, MessageBoxButton buttons,
        MessageBoxImage image) => owner is null
            ? MessageBox.Show(text, UiText.T("圣经投影 · 圣经译本"), buttons, image)
            : MessageBox.Show(owner, text, UiText.T("圣经投影 · 圣经译本"), buttons, image);

    private static void SetOwner(Window window, Window? owner)
    {
        UiText.ApplyDirection(window);
        if (owner is { IsVisible: true }) window.Owner = owner;
        else window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    private static async Task<(T Value, bool Cancelled)> WithProgressAsync<T>(Func<T> action,
        string heading, string detail, Window? owner, bool allowCancel = true)
    {
        var content = new StackPanel { Margin = new Thickness(24) };
        content.Children.Add(new TextBlock
        {
            Text = heading,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(new TextBlock
        {
            Text = detail,
            FontSize = 15,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 16)
        });
        content.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 6,
            Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("AccentBrush") });
        var loading = new Window
        {
            Title = UiText.T("圣经投影 · 圣经译本"),
            Width = 460,
            Height = 250,
            ResizeMode = ResizeMode.NoResize,
            Content = content
        };
        DialogTheme.Apply(loading);
        SetOwner(loading, owner);
        loading.SourceInitialized += (_, _) => UiScaleService.FitToWorkArea(loading, 460, 250, 240, 180);
        var finished = false;
        var cancelled = false;
        loading.Closing += (_, args) =>
        {
            if (finished) return;
            args.Cancel = true;
            if (allowCancel)
            {
                cancelled = true;
                heading = UiText.T("正在结束读取，请稍候…");
                ((TextBlock)content.Children[0]).Text = heading;
            }
        };
        var ownerWasEnabled = owner?.IsEnabled ?? false;
        if (owner is not null) owner.IsEnabled = false;
        try
        {
            loading.Show();
            return (await Task.Run(action), cancelled);
        }
        finally
        {
            finished = true;
            loading.Close();
            if (owner is not null)
            {
                owner.IsEnabled = ownerWasEnabled;
                if (owner.IsVisible) owner.Activate();
            }
        }
    }
}
