using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

/// <summary>Shows observations about the supplied file without changing its scripture.</summary>
public sealed class BibleImportReportWindow : Window
{
    private readonly BibleImportReport _report;
    private readonly bool _canUse;
    private readonly TextBlock _operationStatus;

    public bool ChooseAnotherRequested { get; private set; }

    public BibleImportReportWindow(BibleImportReport report, bool canUse, bool reviewOnly = false,
        string? confirmText = null, string? cancelText = null)
    {
        _report = report;
        UiText.ApplyDirection(this);
        var usable = canUse && !report.HasErrors;
        _canUse = usable;
        var presentation = report.CreatePresentation(_canUse);
        Title = UiText.T(presentation.Title) + " — " + Path.GetFileName(report.SourcePath);
        Background = new SolidColorBrush(Color.FromRgb(247, 248, 251));
        Width = 860;
        Height = 680;
        MinWidth = 360;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SourceInitialized += (_, _) => UiScaleService.FitToWorkArea(this, 860, 680, 360, 300);

        // Keep decisions outside the scrolling report, including when details are expanded.
        var layout = new Grid { Margin = new Thickness(16), Background = Background };
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var body = new StackPanel();
        body.Children.Add(new TextBlock
        {
            Name = "ReportStatusTitle",
            Text = UiText.T(presentation.StatusTitle),
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
            Foreground = usable ? new SolidColorBrush(Color.FromRgb(23, 32, 51)) : Brushes.Firebrick,
            TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(new TextBlock
        {
            Text = UiText.T(presentation.Description),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 15,
            Foreground = new SolidColorBrush(Color.FromRgb(81, 96, 122)),
            Margin = new Thickness(0, 9, 0, 14)
        });
        var summary = new StackPanel();
        summary.Children.Add(new TextBlock
        {
            Name = "ReportSummary",
            Text = UiText.F("本次读取：{0} 卷，{1} 章，{2} 段正文，{3} 组合节", report.BookCount, report.ChapterCount, report.VerseCount, report.BridgeCount),
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(23, 32, 51)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });
        summary.Children.Add(new TextBlock
        {
            Text = UiText.F("文件：{0}\n格式：{1}", Path.GetFileName(report.SourcePath), report.Format),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
            Foreground = new SolidColorBrush(Color.FromRgb(81, 96, 122))
        });
        summary.Children.Add(new TextBlock
        {
            Text = UiText.T(presentation.ScopeNote),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
            Foreground = new SolidColorBrush(Color.FromRgb(81, 96, 122)),
            Margin = new Thickness(0, 10, 0, 0)
        });
        var sourceSummary = new Border
        {
            Child = summary,
            Padding = new Thickness(12),
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(217, 222, 232)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Margin = new Thickness(0, 0, 0, 14)
        };

        if (presentation.Blocking.Count > 0)
        {
            body.Children.Add(new TextBlock
            {
                Name = "ReportBlockingHeading",
                Text = UiText.T("本次未能读取的原因"),
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.Firebrick,
                Margin = new Thickness(0, 0, 0, 8)
            });
            body.Children.Add(DetailsBox(presentation.Blocking, "ReportBlockingDetails", Brushes.Firebrick));
        }
        body.Children.Add(sourceSummary);
        AddNotes(body, UiText.T("参考编号提示"), presentation.ReferenceNoteDescription, presentation.ReferenceNotes, "ReportReferenceDetails");
        AddNotes(body, UiText.T("读取说明"), presentation.ReadingNoteDescription, presentation.ReadingNotes, "ReportReadingDetails");

        _operationStatus = new TextBlock
        {
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(49, 94, 251))
        };
        body.Children.Add(_operationStatus);
        layout.Children.Add(new ScrollViewer
        {
            Name = "ReportBodyScroll",
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        });

        var actions = new WrapPanel
        {
            Name = "ReportActions",
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };
        actions.Children.Add(ActionButton(UiText.T("复制报告"), (_, _) => CopyReport()));
        actions.Children.Add(ActionButton(UiText.T("导出报告"), (_, _) => ExportReport()));
        if (reviewOnly)
        {
            actions.Children.Add(ActionButton(UiText.T("关闭"), (_, _) => DialogResult = true, primary: true));
        }
        else
        {
            actions.Children.Add(ActionButton(UiText.T("选择其他文件"), (_, _) =>
            {
                ChooseAnotherRequested = true;
                DialogResult = false;
            }));
            if (canUse && !report.HasErrors)
            {
                if (cancelText is not null)
                    actions.Children.Add(ActionButton(cancelText, (_, _) => DialogResult = false));
                actions.Children.Add(ActionButton(confirmText ?? UiText.T("使用这个译本"), (_, _) => DialogResult = true, primary: true));
            }
            else
            {
                actions.Children.Add(ActionButton(cancelText ?? UiText.T("退出"), (_, _) => DialogResult = false));
            }
        }
        Grid.SetRow(actions, 1);
        layout.Children.Add(actions);
        Content = layout;
    }

    private static void AddNotes(Panel body, string title, string description,
        IReadOnlyList<BibleImportPresentedIssue> issues, string detailName)
    {
        if (issues.Count == 0) return;
        var section = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        section.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(23, 32, 51)),
            Margin = new Thickness(0, 0, 0, 5)
        });
        section.Children.Add(new TextBlock
        {
            Text = UiText.T(description),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
            Foreground = new SolidColorBrush(Color.FromRgb(81, 96, 122)),
            Margin = new Thickness(0, 0, 0, 7)
        });
        foreach (var group in issues.GroupBy(issue => issue.Title))
        {
            section.Children.Add(new TextBlock
            {
                Text = UiText.F("{0}：{1} 项", UiText.T(group.Key), group.Count()),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 14,
                Margin = new Thickness(0, 2, 0, 2)
            });
        }
        section.Children.Add(new Expander
        {
            Name = detailName + "Expander",
            Header = new TextBlock { Text = UiText.T("查看完整说明（源读取记录保留原文）"), TextWrapping = TextWrapping.Wrap },
            IsExpanded = false,
            FontSize = 14,
            Margin = new Thickness(0, 7, 0, 0),
            Content = DetailsBox(issues, detailName)
        });
        body.Children.Add(section);
    }

    private static TextBox DetailsBox(IReadOnlyList<BibleImportPresentedIssue> issues, string name, Brush? foreground = null) => new()
    {
        Name = name,
        Text = string.Join("\n\n", issues.Select(issue => $"{UiText.T(issue.Title)}{(string.IsNullOrWhiteSpace(issue.Reference) ? "" : " · " + issue.Reference)}\n{issue.Message}")),
        FlowDirection = FlowDirection.LeftToRight,
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        FontSize = 14,
        MaxHeight = 260,
        Padding = new Thickness(10),
        Background = Brushes.White,
        Foreground = foreground ?? new SolidColorBrush(Color.FromRgb(23, 32, 51)),
        BorderBrush = new SolidColorBrush(Color.FromRgb(217, 222, 232)),
        Margin = new Thickness(0, 0, 0, 5)
    };

    private static Button ActionButton(string label, RoutedEventHandler action, bool primary = false)
    {
        var button = new Button
        {
            Content = label,
            MinHeight = 38,
            Padding = new Thickness(12, 6, 12, 6),
            FontSize = 14,
            Margin = new Thickness(4),
            IsDefault = primary
        };
        if (primary)
        {
            button.Background = new SolidColorBrush(Color.FromRgb(49, 94, 251));
            button.Foreground = Brushes.White;
            button.BorderThickness = new Thickness(0);
        }
        button.Click += action;
        return button;
    }

    private void CopyReport()
    {
        try
        {
            Clipboard.SetText(GetReportText());
            _operationStatus.Text = UiText.T("读取报告已复制。");
        }
        catch (Exception exception)
        {
            _operationStatus.Text = UiText.T("暂时无法复制，可使用“导出报告”保存。") + exception.Message;
        }
    }

    private void ExportReport()
    {
        var name = Path.GetFileNameWithoutExtension(_report.SourcePath);
        var dialog = new SaveFileDialog
        {
            Title = UiText.T("保存译本读取报告"),
            Filter = UiText.T("文本报告") + " (*.txt)|*.txt",
            DefaultExt = ".txt",
            AddExtension = true,
            FileName = name + "-" + UiText.T("译本读取报告") + ".txt"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            SaveReportToFile(dialog.FileName);
            _operationStatus.Text = UiText.T("读取报告已保存。");
        }
        catch (Exception exception)
        {
            _operationStatus.Text = UiText.F("无法保存报告：{0}", exception.Message);
        }
    }

    // Both actions use the same complete, formatted report. Keeping file output
    // here also lets detached UI checks verify it without opening a save dialog.
    internal string GetReportText() => _report.ToText(_canUse);

    internal void SaveReportToFile(string path)
    {
        if (Path.GetFullPath(path).Equals(Path.GetFullPath(_report.SourcePath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(UiText.T("请为报告选择另外的文件名，保留原始经文文件。"));
        File.WriteAllText(path, GetReportText(), new UTF8Encoding(true));
    }
}
