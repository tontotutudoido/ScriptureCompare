using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace ScriptureCompare.App;

/// <summary>One accessible, mutually exclusive two-position switch.</summary>
public partial class VerseDisplaySwitch : UserControl
{
    public static readonly DependencyProperty IsDetailedProperty = DependencyProperty.Register(
        nameof(IsDetailed), typeof(bool), typeof(VerseDisplaySwitch),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnModeChanged));

    public VerseDisplaySwitch() => InitializeComponent();

    public bool IsDetailed
    {
        get => (bool)GetValue(IsDetailedProperty);
        set => SetValue(IsDetailedProperty, value);
    }

    public event RoutedEventHandler? ModeChanged;

    private static void OnModeChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var control = (VerseDisplaySwitch)sender;
        control.PositionSlider(animate: true);
        control.ModeChanged?.Invoke(control, new RoutedEventArgs());
    }

    private void Track_SizeChanged(object sender, SizeChangedEventArgs e) => PositionSlider(animate: false);

    private void PositionSlider(bool animate)
    {
        if (Slider is null || Track is null || SliderPosition is null || Track.ActualWidth <= 0) return;
        var half = Track.ActualWidth / 2;
        Slider.Width = half;
        var target = IsDetailed ? half : 0;
        if (!animate || !IsLoaded || !SystemParameters.ClientAreaAnimation)
        {
            SliderPosition.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
            SliderPosition.X = target;
            return;
        }
        var animation = new DoubleAnimation(SliderPosition.X, target, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        SliderPosition.X = target;
        SliderPosition.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private void ModeToggle_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        ModeToggle.Focus();
        SetCurrentValue(IsDetailedProperty, e.GetPosition(ModeToggle).X >= ModeToggle.ActualWidth / 2);
        e.Handled = true;
    }

    private void ModeToggle_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left:
            case Key.Home: SetCurrentValue(IsDetailedProperty, false); break;
            case Key.Right:
            case Key.End: SetCurrentValue(IsDetailedProperty, true); break;
            case Key.Space:
            case Key.Enter: SetCurrentValue(IsDetailedProperty, !IsDetailed); break;
            default: return;
        }
        e.Handled = true;
    }
}
