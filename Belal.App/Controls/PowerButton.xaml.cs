using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Belal.Core;

namespace Belal.App.Controls;

public partial class PowerButton : UserControl
{
    public static readonly DependencyProperty StateProperty =
        DependencyProperty.Register(nameof(State), typeof(EngineState), typeof(PowerButton),
            new PropertyMetadata(EngineState.Stopped, OnVisualPropertyChanged));

    public static readonly DependencyProperty ReduceMotionProperty =
        DependencyProperty.Register(nameof(ReduceMotion), typeof(bool), typeof(PowerButton),
            new PropertyMetadata(false, OnVisualPropertyChanged));

    public event RoutedEventHandler? Click;

    private bool _isPressed;

    public EngineState State
    {
        get => (EngineState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public bool ReduceMotion
    {
        get => (bool)GetValue(ReduceMotionProperty);
        set => SetValue(ReduceMotionProperty, value);
    }

    public PowerButton()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateVisualState();
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PowerButton button)
        {
            button.UpdateVisualState();
        }
    }

    private void UpdateVisualState()
    {
        if (CoreSquircle is null || PowerGlyph is null || OuterGlowRing is null || InnerGlowRing is null || SpinningRing is null)
        {
            return;
        }

        StopAnimations();

        bool isBusy = State is EngineState.Starting or EngineState.Stopping;
        IsEnabled = !isBusy;
        Cursor = isBusy ? Cursors.Wait : Cursors.Hand;
        CoreSquircle.Opacity = isBusy ? 0.72 : 1.0;

        switch (State)
        {
            case EngineState.Running:
                CoreSquircle.Background = ResolveBrush("BelalPowerRunningFillBrush", Color.FromArgb(0x30, 0x35, 0xC9, 0x8A));
                CoreSquircle.BorderBrush = ResolveBrush("BelalPowerRunningBorderBrush", Color.FromArgb(0x7A, 0x35, 0xC9, 0x8A));
                PowerGlyph.Foreground = ResolveBrush("BelalAccentBrush", Color.FromRgb(0x35, 0xC9, 0x8A));
                StartRunningGlow();
                break;

            case EngineState.Starting:
            case EngineState.Stopping:
                CoreSquircle.Background = ResolveBrush("BelalGlassFillBrush", Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
                CoreSquircle.BorderBrush = ResolveBrush("BelalGlassBorderBrush", Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
                PowerGlyph.Foreground = ResolveBrush("BelalTextSecondaryBrush", Color.FromRgb(0x9A, 0xA7, 0xB4));
                StartBusyRing();
                break;

            case EngineState.Error:
                CoreSquircle.Background = ResolveBrush("BelalPowerErrorFillBrush", Color.FromArgb(0x24, 0xD9, 0x53, 0x4F));
                CoreSquircle.BorderBrush = ResolveBrush("BelalPowerErrorBorderBrush", Color.FromArgb(0x70, 0xE5, 0x6B, 0x6F));
                PowerGlyph.Foreground = ResolveBrush("BelalErrorTextBrush", Color.FromRgb(0xF2, 0x8B, 0x8F));
                break;

            default:
                CoreSquircle.Background = ResolveBrush("BelalGlassFillBrush", Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
                CoreSquircle.BorderBrush = ResolveBrush("BelalGlassBorderBrush", Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
                PowerGlyph.Foreground = ResolveBrush("BelalTextPrimaryBrush", Color.FromRgb(0xF2, 0xF5, 0xF8));
                break;
        }
    }

    private void StartBusyRing()
    {
        SpinningRing.Visibility = Visibility.Visible;
        if (ReduceMotion)
        {
            SpinnerRotateTransform.Angle = 35;
            return;
        }

        var rotateAnim = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.4))
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        SpinnerRotateTransform.BeginAnimation(RotateTransform.AngleProperty, rotateAnim);
    }

    private void StartRunningGlow()
    {
        InnerGlowRing.Visibility = Visibility.Visible;
        OuterGlowRing.Visibility = Visibility.Visible;

        if (ReduceMotion)
        {
            InnerGlowRing.Opacity = 0.25;
            OuterGlowRing.Opacity = 0.12;
            return;
        }

        var innerAnim = new DoubleAnimation(0.18, 0.34, TimeSpan.FromSeconds(1.5))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };

        var outerAnim = new DoubleAnimation(0.08, 0.18, TimeSpan.FromSeconds(1.5))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };

        InnerGlowRing.BeginAnimation(OpacityProperty, innerAnim);
        OuterGlowRing.BeginAnimation(OpacityProperty, outerAnim);
    }

    private void StopAnimations()
    {
        SpinnerRotateTransform.BeginAnimation(RotateTransform.AngleProperty, null);
        SpinningRing.Visibility = Visibility.Collapsed;

        InnerGlowRing.BeginAnimation(OpacityProperty, null);
        OuterGlowRing.BeginAnimation(OpacityProperty, null);
        InnerGlowRing.Opacity = 0;
        OuterGlowRing.Opacity = 0;
        InnerGlowRing.Visibility = Visibility.Collapsed;
        OuterGlowRing.Visibility = Visibility.Collapsed;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (IsEnabled)
        {
            AnimateHover(1.0);
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        AnimateHover(0.0);
        if (_isPressed)
        {
            _isPressed = false;
            AnimateScale(1.0, 160, spring: true);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled)
        {
            return;
        }

        _isPressed = true;
        Focus();
        CaptureMouse();
        AnimateScale(0.96, 90, spring: false);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        if (_isPressed)
        {
            _isPressed = false;
            AnimateScale(1.0, 170, spring: true);

            Point pos = e.GetPosition(CoreSquircle);
            bool inside = pos.X >= 0 && pos.Y >= 0 && pos.X <= CoreSquircle.ActualWidth && pos.Y <= CoreSquircle.ActualHeight;
            if (inside && IsEnabled)
            {
                Click?.Invoke(this, new RoutedEventArgs(Button.ClickEvent, this));
            }
        }
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (IsEnabled && (e.Key == Key.Enter || e.Key == Key.Space))
        {
            Click?.Invoke(this, new RoutedEventArgs(Button.ClickEvent, this));
            e.Handled = true;
        }
    }

    private void AnimateHover(double targetOpacity)
    {
        if (ReduceMotion)
        {
            HoverOverlay.BeginAnimation(OpacityProperty, null);
            HoverOverlay.Opacity = targetOpacity;
            return;
        }

        var anim = new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        HoverOverlay.BeginAnimation(OpacityProperty, anim);
    }

    private void AnimateScale(double targetScale, int durationMs, bool spring)
    {
        if (ReduceMotion)
        {
            ButtonScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            ButtonScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            ButtonScaleTransform.ScaleX = targetScale;
            ButtonScaleTransform.ScaleY = targetScale;
            return;
        }

        IEasingFunction easing = spring
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 }
            : new CubicEase { EasingMode = EasingMode.EaseOut };

        var anim = new DoubleAnimation(targetScale, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = easing
        };

        ButtonScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        ButtonScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private Brush ResolveBrush(string key, Color fallback)
    {
        return TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);
    }
}
