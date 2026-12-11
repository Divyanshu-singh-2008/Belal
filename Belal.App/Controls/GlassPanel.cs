using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Belal.App.Controls;

[TemplatePart(Name = "PART_SurfaceBorder", Type = typeof(Border))]
[TemplatePart(Name = "PART_HoverOverlay", Type = typeof(Border))]
public class GlassPanel : ContentControl
{
    public static readonly DependencyProperty PanelCornerRadiusProperty =
        DependencyProperty.Register(nameof(PanelCornerRadius), typeof(CornerRadius), typeof(GlassPanel),
            new PropertyMetadata(new CornerRadius(20)));

    public static readonly DependencyProperty PanelPaddingProperty =
        DependencyProperty.Register(nameof(PanelPadding), typeof(Thickness), typeof(GlassPanel),
            new PropertyMetadata(new Thickness(16)));

    public static readonly DependencyProperty HasDropShadowProperty =
        DependencyProperty.Register(nameof(HasDropShadow), typeof(bool), typeof(GlassPanel),
            new PropertyMetadata(false, OnShadowChanged));

    public static readonly DependencyProperty IsInteractiveProperty =
        DependencyProperty.Register(nameof(IsInteractive), typeof(bool), typeof(GlassPanel),
            new PropertyMetadata(false));

    public static readonly DependencyProperty ReduceMotionProperty =
        DependencyProperty.Register(nameof(ReduceMotion), typeof(bool), typeof(GlassPanel),
            new PropertyMetadata(false));

    private Border? _surfaceBorder;
    private Border? _hoverOverlay;

    static GlassPanel()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(GlassPanel), new FrameworkPropertyMetadata(typeof(GlassPanel)));
    }

    public CornerRadius PanelCornerRadius
    {
        get => (CornerRadius)GetValue(PanelCornerRadiusProperty);
        set => SetValue(PanelCornerRadiusProperty, value);
    }

    public Thickness PanelPadding
    {
        get => (Thickness)GetValue(PanelPaddingProperty);
        set => SetValue(PanelPaddingProperty, value);
    }

    public bool HasDropShadow
    {
        get => (bool)GetValue(HasDropShadowProperty);
        set => SetValue(HasDropShadowProperty, value);
    }

    public bool IsInteractive
    {
        get => (bool)GetValue(IsInteractiveProperty);
        set => SetValue(IsInteractiveProperty, value);
    }

    public bool ReduceMotion
    {
        get => (bool)GetValue(ReduceMotionProperty);
        set => SetValue(ReduceMotionProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _surfaceBorder = GetTemplateChild("PART_SurfaceBorder") as Border;
        _hoverOverlay = GetTemplateChild("PART_HoverOverlay") as Border;
        UpdateDropShadow();
    }

    private static void OnShadowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is GlassPanel panel)
        {
            panel.UpdateDropShadow();
        }
    }

    private void UpdateDropShadow()
    {
        if (_surfaceBorder is null)
        {
            return;
        }

        _surfaceBorder.Effect = HasDropShadow
            ? TryFindResource("BelalGlassShadowEffect") as Effect
            : null;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (IsInteractive)
        {
            AnimateHover(1.0);
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (IsInteractive)
        {
            AnimateHover(0.0);
        }
    }

    private void AnimateHover(double targetOpacity)
    {
        if (_hoverOverlay is null)
        {
            return;
        }

        if (ReduceMotion)
        {
            _hoverOverlay.BeginAnimation(OpacityProperty, null);
            _hoverOverlay.Opacity = targetOpacity;
            return;
        }

        var anim = new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        _hoverOverlay.BeginAnimation(OpacityProperty, anim);
    }
}
