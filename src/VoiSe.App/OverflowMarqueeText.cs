using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using FontWeight = Windows.UI.Text.FontWeight;

namespace VoiSe.App;

/// <summary>
/// A single-line label that stays still normally and scrolls only while the
/// pointer is over text that does not fit. This keeps localized cards compact
/// without running permanent animations in the background.
/// </summary>
public sealed class OverflowMarqueeText : Grid
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(OverflowMarqueeText),
        new PropertyMetadata(string.Empty, OnVisualPropertyChanged));
    public static readonly DependencyProperty TextFontSizeProperty = DependencyProperty.Register(
        nameof(TextFontSize), typeof(double), typeof(OverflowMarqueeText),
        new PropertyMetadata(14d, OnVisualPropertyChanged));
    public static readonly DependencyProperty TextFontWeightProperty = DependencyProperty.Register(
        nameof(TextFontWeight), typeof(FontWeight), typeof(OverflowMarqueeText),
        new PropertyMetadata(FontWeights.Normal, OnVisualPropertyChanged));
    public static readonly DependencyProperty TextOpacityProperty = DependencyProperty.Register(
        nameof(TextOpacity), typeof(double), typeof(OverflowMarqueeText),
        new PropertyMetadata(1d, OnVisualPropertyChanged));

    private readonly TextBlock _label;
    private readonly TranslateTransform _translation = new();
    private Storyboard? _storyboard;
    private bool _pointerInside;

    public OverflowMarqueeText()
    {
        MinWidth = 0;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        _label = new TextBlock
        {
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.None,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = _translation
        };
        Children.Add(_label);
        Loaded += (_, _) => RefreshOverflow();
        Unloaded += (_, _) => StopMarquee();
        SizeChanged += (_, _) => RefreshOverflow();
        PointerEntered += (_, _) => { _pointerInside = true; StartMarquee(); };
        PointerExited += (_, _) => { _pointerInside = false; StopMarquee(); };
        ApplyProperties();
    }

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double TextFontSize { get => (double)GetValue(TextFontSizeProperty); set => SetValue(TextFontSizeProperty, value); }
    public FontWeight TextFontWeight { get => (FontWeight)GetValue(TextFontWeightProperty); set => SetValue(TextFontWeightProperty, value); }
    public double TextOpacity { get => (double)GetValue(TextOpacityProperty); set => SetValue(TextOpacityProperty, value); }

    private static void OnVisualPropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs _) =>
        ((OverflowMarqueeText)sender).ApplyProperties();

    private void ApplyProperties()
    {
        if (_label is null) return;
        _label.Text = Text ?? string.Empty;
        _label.FontSize = TextFontSize;
        _label.FontWeight = TextFontWeight;
        _label.Opacity = Math.Clamp(TextOpacity, 0, 1);
        AutomationProperties.SetName(this, _label.Text);
        RefreshOverflow();
    }

    private double MeasureOverflow()
    {
        if (ActualWidth <= 1 || string.IsNullOrEmpty(_label.Text)) return 0;
        _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Max(0, _label.DesiredSize.Width - ActualWidth);
    }

    private void RefreshOverflow()
    {
        if (_label is null) return;
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, Math.Max(0, ActualWidth), Math.Max(0, ActualHeight)) };
        var overflow = MeasureOverflow();
        ToolTipService.SetToolTip(this, overflow > 1 ? _label.Text : null);
        if (_pointerInside)
        {
            StopMarquee();
            StartMarquee();
        }
    }

    private void StartMarquee()
    {
        var overflow = MeasureOverflow();
        if (!_pointerInside || overflow <= 1) return;

        var animation = new DoubleAnimation
        {
            From = 0,
            To = -overflow,
            BeginTime = TimeSpan.FromMilliseconds(350),
            Duration = new Duration(TimeSpan.FromSeconds(Math.Max(1.4, overflow / 34))),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EnableDependentAnimation = true
        };
        Storyboard.SetTarget(animation, _translation);
        Storyboard.SetTargetProperty(animation, nameof(TranslateTransform.X));
        _storyboard = new Storyboard();
        _storyboard.Children.Add(animation);
        try
        {
            _storyboard.Begin();
        }
        catch
        {
            // A theme must never turn a clipped label into a UI crash.
            StopMarquee();
        }
    }

    private void StopMarquee()
    {
        _storyboard?.Stop();
        _storyboard = null;
        _translation.X = 0;
    }
}
