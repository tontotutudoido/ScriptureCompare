using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public partial class CropImageWindow : Window
{
    private const double HitArea = 24;
    private const double MinimumCropSize = 70;
    private readonly ProjectionPage _source;
    private readonly BitmapSource _bitmap;
    private Rect _normalizedCrop = new(0, 0, 1, 1);
    private Rect _imageRect;
    private Point _dragStart;
    private Rect _cropAtDragStart;
    private DragPart _dragPart;

    public CropImageWindow(ProjectionPage source)
    {
        InitializeComponent();
        DialogTheme.Apply(this);
        UiText.ApplyDirection(this);
        ImageStage.FlowDirection = FlowDirection.LeftToRight;
        SourceInitialized += (_, _) =>
        {
            DialogResizeScaling.FitAndAttach(this, ContentScroll, ContentRoot, 1120, 790);
        };
        _source = source;
        using var stream = new MemoryStream(source.ImageData, writable: false);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        _bitmap = bitmap;
        SourceImage.Source = bitmap;
        NameTextBox.Text = string.IsNullOrWhiteSpace(source.Title)
            ? Path.GetFileNameWithoutExtension(source.ImageFileName)
            : source.Title;
        Loaded += (_, _) =>
        {
            UpdateLayoutGeometry();
            ApplySmartCropSuggestion();
            NameTextBox.Focus();
            NameTextBox.SelectAll();
        };
    }

    public string ResultTitle { get; private set; } = string.Empty;
    public byte[] ResultImageData { get; private set; } = [];

    private void ImageStage_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateLayoutGeometry();

    private void UpdateLayoutGeometry()
    {
        if (_bitmap.PixelWidth <= 0 || _bitmap.PixelHeight <= 0 || CropCanvas.ActualWidth <= 0 || CropCanvas.ActualHeight <= 0)
            return;
        var scale = Math.Min(CropCanvas.ActualWidth / _bitmap.PixelWidth, CropCanvas.ActualHeight / _bitmap.PixelHeight);
        var width = _bitmap.PixelWidth * scale;
        var height = _bitmap.PixelHeight * scale;
        _imageRect = new Rect((CropCanvas.ActualWidth - width) / 2, (CropCanvas.ActualHeight - height) / 2, width, height);
        SourceImage.Width = width;
        SourceImage.Height = height;
        Canvas.SetLeft(SourceImage, _imageRect.X);
        Canvas.SetTop(SourceImage, _imageRect.Y);
        RenderCrop();
    }

    private Rect DisplayCrop => new(
        _imageRect.X + _normalizedCrop.X * _imageRect.Width,
        _imageRect.Y + _normalizedCrop.Y * _imageRect.Height,
        _normalizedCrop.Width * _imageRect.Width,
        _normalizedCrop.Height * _imageRect.Height);

    private void RenderCrop()
    {
        if (_imageRect.IsEmpty) return;
        var crop = DisplayCrop;
        SetRect(MaskTop, _imageRect.X, _imageRect.Y, _imageRect.Width, Math.Max(0, crop.Top - _imageRect.Top));
        SetRect(MaskBottom, _imageRect.X, crop.Bottom, _imageRect.Width, Math.Max(0, _imageRect.Bottom - crop.Bottom));
        SetRect(MaskLeft, _imageRect.X, crop.Top, Math.Max(0, crop.Left - _imageRect.Left), crop.Height);
        SetRect(MaskRight, crop.Right, crop.Top, Math.Max(0, _imageRect.Right - crop.Right), crop.Height);
        SetRect(CropBorder, crop.X, crop.Y, crop.Width, crop.Height);
        Place(HandleTL, crop.Left, crop.Top);
        Place(HandleTR, crop.Right, crop.Top);
        Place(HandleBL, crop.Left, crop.Bottom);
        Place(HandleBR, crop.Right, crop.Bottom);
        Place(HandleT, crop.Left + crop.Width / 2, crop.Top);
        Place(HandleB, crop.Left + crop.Width / 2, crop.Bottom);
        Place(HandleL, crop.Left, crop.Top + crop.Height / 2);
        Place(HandleR, crop.Right, crop.Top + crop.Height / 2);
    }

    private static void SetRect(FrameworkElement element, double x, double y, double width, double height)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        element.Width = Math.Max(0, width);
        element.Height = Math.Max(0, height);
    }

    private static void Place(FrameworkElement element, double centerX, double centerY)
    {
        Canvas.SetLeft(element, centerX - element.Width / 2);
        Canvas.SetTop(element, centerY - element.Height / 2);
    }

    private void CropCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var point = e.GetPosition(CropCanvas);
        _dragPart = HitTest(point);
        if (_dragPart == DragPart.None) return;
        _dragStart = point;
        _cropAtDragStart = DisplayCrop;
        CropCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void CropCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        var point = e.GetPosition(CropCanvas);
        if (_dragPart == DragPart.None)
        {
            CropCanvas.Cursor = CursorFor(HitTest(point));
            return;
        }

        var dx = point.X - _dragStart.X;
        var dy = point.Y - _dragStart.Y;
        var rect = _cropAtDragStart;
        if (_dragPart == DragPart.Move)
        {
            rect.X = Math.Clamp(rect.X + dx, _imageRect.Left, _imageRect.Right - rect.Width);
            rect.Y = Math.Clamp(rect.Y + dy, _imageRect.Top, _imageRect.Bottom - rect.Height);
        }
        else
        {
            var left = _cropAtDragStart.Left;
            var right = _cropAtDragStart.Right;
            var top = _cropAtDragStart.Top;
            var bottom = _cropAtDragStart.Bottom;
            var minimumWidth = Math.Min(MinimumCropSize, _cropAtDragStart.Width);
            var minimumHeight = Math.Min(MinimumCropSize, _cropAtDragStart.Height);
            if (_dragPart.HasFlag(DragPart.Left)) left = Math.Clamp(left + dx, _imageRect.Left, right - minimumWidth);
            if (_dragPart.HasFlag(DragPart.Right)) right = Math.Clamp(right + dx, left + minimumWidth, _imageRect.Right);
            if (_dragPart.HasFlag(DragPart.Top)) top = Math.Clamp(top + dy, _imageRect.Top, bottom - minimumHeight);
            if (_dragPart.HasFlag(DragPart.Bottom)) bottom = Math.Clamp(bottom + dy, top + minimumHeight, _imageRect.Bottom);
            rect = new Rect(left, top, right - left, bottom - top);
        }

        _normalizedCrop = new Rect(
            (rect.X - _imageRect.X) / _imageRect.Width,
            (rect.Y - _imageRect.Y) / _imageRect.Height,
            rect.Width / _imageRect.Width,
            rect.Height / _imageRect.Height);
        SmartCropStatusText.Text = UiText.T("已手动调整裁剪范围。");
        RenderCrop();
        e.Handled = true;
    }

    private void CropCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => EndDrag();

    private void CropCanvas_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _dragPart = DragPart.None;
    }

    private void CropCanvas_MouseLeave(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) EndDrag();
    }

    private void EndDrag()
    {
        if (_dragPart == DragPart.None) return;
        _dragPart = DragPart.None;
        if (CropCanvas.IsMouseCaptured) CropCanvas.ReleaseMouseCapture();
    }

    private DragPart HitTest(Point point)
    {
        var crop = DisplayCrop;
        if (!new Rect(crop.X - HitArea, crop.Y - HitArea, crop.Width + HitArea * 2, crop.Height + HitArea * 2).Contains(point))
            return DragPart.None;
        var left = Math.Abs(point.X - crop.Left) <= HitArea;
        var right = Math.Abs(point.X - crop.Right) <= HitArea;
        var top = Math.Abs(point.Y - crop.Top) <= HitArea;
        var bottom = Math.Abs(point.Y - crop.Bottom) <= HitArea;
        if (left && top) return DragPart.Left | DragPart.Top;
        if (right && top) return DragPart.Right | DragPart.Top;
        if (left && bottom) return DragPart.Left | DragPart.Bottom;
        if (right && bottom) return DragPart.Right | DragPart.Bottom;
        if (left) return DragPart.Left;
        if (right) return DragPart.Right;
        if (top) return DragPart.Top;
        if (bottom) return DragPart.Bottom;
        return crop.Contains(point) ? DragPart.Move : DragPart.None;
    }

    private static Cursor CursorFor(DragPart part)
    {
        if (part == DragPart.Move) return Cursors.SizeAll;
        if (part is DragPart.Left or DragPart.Right) return Cursors.SizeWE;
        if (part is DragPart.Top or DragPart.Bottom) return Cursors.SizeNS;
        if (part == (DragPart.Left | DragPart.Top) || part == (DragPart.Right | DragPart.Bottom)) return Cursors.SizeNWSE;
        if (part == (DragPart.Right | DragPart.Top) || part == (DragPart.Left | DragPart.Bottom)) return Cursors.SizeNESW;
        return Cursors.Arrow;
    }

    private void ResetCrop_Click(object sender, RoutedEventArgs e)
    {
        _normalizedCrop = new Rect(0, 0, 1, 1);
        SmartCropStatusText.Text = UiText.T("已恢复整张图片。");
        RenderCrop();
    }

    private void SmartCrop_Click(object sender, RoutedEventArgs e) => ApplySmartCropSuggestion();

    private void ApplySmartCropSuggestion()
    {
        try
        {
            var scale = Math.Min(1d, 900d / Math.Max(_bitmap.PixelWidth, _bitmap.PixelHeight));
            BitmapSource sample = _bitmap;
            if (scale < 1d)
            {
                var transformed = new TransformedBitmap(_bitmap, new ScaleTransform(scale, scale));
                transformed.Freeze();
                sample = transformed;
            }
            var converted = new FormatConvertedBitmap(sample, PixelFormats.Bgra32, null, 0);
            converted.Freeze();
            var stride = converted.PixelWidth * 4;
            var pixels = new byte[stride * converted.PixelHeight];
            converted.CopyPixels(pixels, stride, 0);
            var suggestion = SmartCropDetector.DetectBgra32(pixels, converted.PixelWidth, converted.PixelHeight, stride);
            if (suggestion.IsReliable)
            {
                _normalizedCrop = new Rect(suggestion.X, suggestion.Y, suggestion.Width, suggestion.Height);
            }
            else
            {
                _normalizedCrop = new Rect(0, 0, 1, 1);
            }
            SmartCropStatusText.Text = UiText.T(suggestion.Description);
            RenderCrop();
        }
        catch
        {
            _normalizedCrop = new Rect(0, 0, 1, 1);
            SmartCropStatusText.Text = UiText.T("智能识别未完成，已安全保留整张图片。");
            RenderCrop();
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        var title = NameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            MessageBox.Show(this, UiText.T("请输入歌篇名称。"), UiText.T("尚未命名"), MessageBoxButton.OK, MessageBoxImage.Information);
            NameTextBox.Focus();
            return;
        }
        if (title.Length > 160) title = title[..160];

        var x = Math.Clamp((int)Math.Round(_normalizedCrop.X * _bitmap.PixelWidth), 0, _bitmap.PixelWidth - 1);
        var y = Math.Clamp((int)Math.Round(_normalizedCrop.Y * _bitmap.PixelHeight), 0, _bitmap.PixelHeight - 1);
        var width = Math.Clamp((int)Math.Round(_normalizedCrop.Width * _bitmap.PixelWidth), 1, _bitmap.PixelWidth - x);
        var height = Math.Clamp((int)Math.Round(_normalizedCrop.Height * _bitmap.PixelHeight), 1, _bitmap.PixelHeight - y);
        var cropped = new CroppedBitmap(_bitmap, new Int32Rect(x, y, width, height));
        BitmapEncoder encoder = _source.ImageMimeType == "image/png"
            ? new PngBitmapEncoder()
            : new JpegBitmapEncoder { QualityLevel = 94 };
        encoder.Frames.Add(BitmapFrame.Create(cropped));
        using var output = new MemoryStream();
        encoder.Save(output);
        if (output.Length > HymnImageFileService.MaximumFileBytes)
        {
            MessageBox.Show(this, UiText.T("裁剪后的图片超过 20MB，请缩小裁剪范围或先在图片软件中压缩。"),
                UiText.T("图片过大"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ResultTitle = title;
        ResultImageData = output.ToArray();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) DialogResult = false;
    }

    [Flags]
    private enum DragPart
    {
        None = 0,
        Move = 1,
        Left = 2,
        Right = 4,
        Top = 8,
        Bottom = 16
    }
}
