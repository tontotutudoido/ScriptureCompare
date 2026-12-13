using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using ScriptureCompare.Core;
using Forms = System.Windows.Forms;

namespace ScriptureCompare.App;

public partial class HymnLibraryWindow : Window
{
    private readonly HymnLibraryService _library;
    private readonly HymnImageFileService _imageFiles = new();

    public HymnLibraryWindow(HymnLibraryService library)
    {
        InitializeComponent();
        DialogTheme.Apply(this);
        UiText.ApplyDirection(this);
        PreviewViewport.FlowDirection = FlowDirection.LeftToRight;
        PreviewImage.FlowDirection = FlowDirection.LeftToRight;
        SourceInitialized += (_, _) =>
        {
            DialogResizeScaling.FitAndAttach(this, ContentScroll, ContentRoot, 1180, 760);
        };
        _library = library;
        LibraryPathText.Text = library.RootDirectory;
        Loaded += (_, _) => { RefreshList(); SearchTextBox.Focus(); };
    }

    public ProjectionPage? SelectedPage { get; private set; }

    private HymnLibraryEntry? CurrentEntry => HymnList.SelectedItem as HymnLibraryEntry;

    private void RefreshList(Guid? selectId = null)
    {
        var entries = _library.Search(SearchTextBox.Text);
        HymnList.ItemsSource = entries;
        var selected = selectId is Guid id ? entries.FirstOrDefault(entry => entry.Id == id) : entries.FirstOrDefault();
        HymnList.SelectedItem = selected;
        if (selected is not null) HymnList.ScrollIntoView(selected);
        ShowPreview(selected);
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) RefreshList();
    }

    private void HymnList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowPreview(CurrentEntry);

    private void ShowPreview(HymnLibraryEntry? entry)
    {
        PreviewImage.Source = null;
        SelectedTitleText.Text = entry?.Title ?? UiText.T("没有找到歌篇");
        if (entry is null) return;
        try
        {
            var page = _library.LoadPage(entry.Id);
            using var stream = new MemoryStream(page.ImageData, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            PreviewImage.Source = bitmap;
            FitPreview();
        }
        catch (Exception exception)
        {
            SelectedTitleText.Text = UiText.F("{0}（图片无法读取）", entry.Title);
            ToolTip = exception.Message;
        }
    }

    private void PreviewViewport_SizeChanged(object sender, SizeChangedEventArgs e) => FitPreview();

    private void FitPreview()
    {
        if (PreviewImage.Source is not BitmapSource bitmap || PreviewViewport.ActualWidth <= 0 || PreviewViewport.ActualHeight <= 0) return;
        // Display a fitted thumbnail using source pixel proportions. DPI metadata
        // must not stretch a raster or make its native size reserve dialog space.
        var scale = Math.Min(PreviewViewport.ActualWidth / bitmap.PixelWidth, PreviewViewport.ActualHeight / bitmap.PixelHeight);
        PreviewImage.Width = bitmap.PixelWidth * scale;
        PreviewImage.Height = bitmap.PixelHeight * scale;
        Canvas.SetLeft(PreviewImage, (PreviewViewport.ActualWidth - PreviewImage.Width) / 2);
        Canvas.SetTop(PreviewImage, (PreviewViewport.ActualHeight - PreviewImage.Height) / 2);
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = UiText.T("导入新歌篇"),
            Filter = UiText.T("歌篇图片 (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png"),
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var page = _imageFiles.Import(dialog.FileName);
            var crop = new CropImageWindow(page) { Owner = this };
            if (crop.ShowDialog() != true) return;
            page.Title = crop.ResultTitle;
            page.ImageData = crop.ResultImageData;
            var entry = _library.AddOrUpdate(page);
            SearchTextBox.Clear();
            RefreshList(entry.Id);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, UiText.T("无法导入歌篇"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ImportFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = UiText.T("选择已经裁剪并命名好的歌篇文件夹"),
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        if (dialog.ShowDialog() != Forms.DialogResult.OK || string.IsNullOrWhiteSpace(dialog.SelectedPath)) return;
        if (MessageBox.Show(this,
                UiText.T("将导入所选文件夹及其子文件夹中的 JPG、JPEG、PNG。\n\n文件名将作为歌篇名称；图片不会再次裁剪；与歌篇库同名的文件会安全跳过。是否继续？"),
                UiText.T("批量导入已整理歌篇"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

        HymnBatchImportResult result;
        try
        {
            IsEnabled = false;
            Mouse.OverrideCursor = Cursors.Wait;
            result = await Task.Run(() => _library.ImportPreparedFolder(dialog.SelectedPath));
        }
        catch (Exception exception)
        {
            Mouse.OverrideCursor = null;
            IsEnabled = true;
            MessageBox.Show(this, exception.Message, UiText.T("无法批量导入"), MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        finally
        {
            Mouse.OverrideCursor = null;
            IsEnabled = true;
        }

        SearchTextBox.Clear();
        RefreshList();
        var message = UiText.F("找到 {0} 张图片。\n成功导入 {1} 张。\n同名跳过 {2} 张。", result.CandidateCount, result.ImportedCount, result.SkippedDuplicateCount);
        if (result.FailedFiles.Count > 0)
        {
            message += UiText.F("\n读取失败 {0} 张：\n", result.FailedFiles.Count) +
                       string.Join("\n", result.FailedFiles.Take(8));
            if (result.FailedFiles.Count > 8) message += "\n……";
        }
        MessageBox.Show(this, message, UiText.T("批量导入完成"), MessageBoxButton.OK,
            result.FailedFiles.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void AddSelected_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentEntry is not { } entry) return;
        try
        {
            SelectedPage = _library.LoadPage(entry.Id);
            DialogResult = true;
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, UiText.T("无法读取歌篇"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void HymnList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => AddSelected_Click(sender, e);

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentEntry is not { } entry) return;
        if (MessageBox.Show(this, UiText.F("确定从歌篇库删除“{0}”吗？\n\n已导出的聚会文件不会受影响。", entry.Title),
                UiText.T("删除歌篇"), MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        _library.Delete(entry.Id);
        RefreshList();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_library.RootDirectory);
        Process.Start(new ProcessStartInfo("explorer.exe", _library.RootDirectory) { UseShellExecute = true });
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        if (e.Key == Key.Enter && Keyboard.FocusedElement is not TextBox) AddSelected_Click(sender, e);
    }
}
