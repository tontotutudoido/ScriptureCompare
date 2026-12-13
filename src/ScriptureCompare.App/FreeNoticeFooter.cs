using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ScriptureCompare.App;

/// <summary>Operator-only notice; keep it outside surfaces that project content.</summary>
public sealed class FreeNoticeFooter : TextBlock
{
    public const string NoticeText = "本软件免费，请勿付费购买。";

    public FreeNoticeFooter()
    {
        Text = NoticeText;
        FontSize = 11;
        Foreground = new SolidColorBrush(Color.FromRgb(101, 112, 138));
        FlowDirection = FlowDirection.LeftToRight;
        TextAlignment = TextAlignment.Left;
        TextWrapping = TextWrapping.Wrap;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        Focusable = false;
        IsHitTestVisible = false;
        AutomationProperties.SetAutomationId(this, "FreeNoticeFooter");
    }
}
