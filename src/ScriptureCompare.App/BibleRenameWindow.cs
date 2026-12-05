using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

/// <summary>Changes the library display name without editing source scripture or reports.</summary>
public sealed class BibleRenameWindow : Window
{
    private readonly TextBox _name;
    private readonly TextBlock _validation;
    private readonly Button _save;

    public string? NewName { get; private set; }

    public BibleRenameWindow(BibleLibraryEntry entry)
    {
        UiText.ApplyDirection(this);
        Title = UiText.T("重命名圣经译本");
        Width = 560;
        Height = 340;
        MinWidth = 320;
        MinHeight = 240;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = ThemeBrush("PageBrush");
        var layout = new Grid { Margin = new Thickness(20) };
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Text = UiText.T("译本显示名称"),
            FontSize = 21,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(new TextBlock
        {
            Text = UiText.T("原文件：") + entry.SourceFileName,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeBrush("MutedTextBrush"),
            Margin = new Thickness(0, 10, 0, 10)
        });
        _name = new TextBox
        {
            Text = entry.Name,
            FlowDirection = FlowDirection.LeftToRight,
            MaxLength = 100,
            AcceptsReturn = false,
            AcceptsTab = false,
            TextWrapping = TextWrapping.NoWrap,
            FontSize = 16,
            Padding = new Thickness(10, 6, 10, 6),
            MinHeight = 40,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        body.Children.Add(_name);
        _validation = new TextBlock
        {
            FontSize = 13,
            Foreground = ThemeBrush("DangerBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 7, 0, 0)
        };
        body.Children.Add(_validation);
        body.Children.Add(new TextBlock
        {
            Text = UiText.T("只修改列表中的显示名称，不改变原始文件、读取报告或已添加的经文。"),
            FontSize = 13,
            Foreground = ThemeBrush("MutedTextBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 9, 0, 0)
        });
        layout.Children.Add(new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        });
        var actions = new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var cancel = ActionButton(UiText.T("取消"));
        cancel.IsCancel = true;
        actions.Children.Add(cancel);
        _save = ActionButton(UiText.T("保存名称"));
        _save.IsDefault = true;
        _save.Background = ThemeBrush("AccentBrush");
        _save.Foreground = ThemeBrush("SurfaceBrush");
        _save.BorderThickness = new Thickness(0);
        _save.Click += (_, _) =>
        {
            if (!ValidateName()) return;
            NewName = _name.Text.Trim();
            DialogResult = true;
        };
        actions.Children.Add(_save);
        Grid.SetRow(actions, 1);
        layout.Children.Add(actions);
        Content = layout;
        DialogTheme.Apply(this);
        _name.TextChanged += (_, _) => ValidateName();
        ValidateName();
        Loaded += (_, _) =>
        {
            _name.Focus();
            _name.SelectAll();
        };
        var scale = UiScaleService.GetScale(UiScaleService.CurrentKey);
        UiScaleService.Apply(layout, scale);
        SourceInitialized += (_, _) => UiScaleService.FitToWorkArea(this,
            560 * scale, 340 * scale, 320, 240);
    }

    private bool ValidateName()
    {
        var text = _name.Text;
        var name = text.Trim();
        var message = name.Length == 0 ? UiText.T("请输入译本名称。")
            : text.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029')
                ? UiText.T("名称只能使用一行文字，不能包含换行或控制字符。")
                : name.Length > 100 ? UiText.T("名称最多可使用 100 个字符。") : "";
        _validation.Text = message;
        _save.IsEnabled = message.Length == 0;
        return _save.IsEnabled;
    }

    private static Brush ThemeBrush(string key) => (Brush)Application.Current.FindResource(key);

    private static Button ActionButton(string label) => new()
    {
        Content = label,
        MinHeight = 38,
        Padding = new Thickness(12, 6, 12, 6),
        FontSize = 14,
        Margin = new Thickness(4)
    };
}
