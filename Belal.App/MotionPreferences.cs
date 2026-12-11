using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Belal.App;

/// <summary>
/// Global live-updated motion preference synchronized with settings and Windows animation settings.
/// </summary>
public sealed class MotionPreferences : INotifyPropertyChanged
{
    public static MotionPreferences Instance { get; } = new();

    public static readonly DependencyProperty AnimateToggleThumbProperty =
        DependencyProperty.RegisterAttached(
            "AnimateToggleThumb",
            typeof(bool),
            typeof(MotionPreferences),
            new PropertyMetadata(false, OnAnimateToggleThumbChanged));

    private bool _reduceMotion;

    private MotionPreferences()
    {
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool ReduceMotion
    {
        get => _reduceMotion;
        set
        {
            if (_reduceMotion == value)
            {
                return;
            }

            _reduceMotion = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ReduceMotion)));
        }
    }

    public static bool GetAnimateToggleThumb(DependencyObject obj) => (bool)obj.GetValue(AnimateToggleThumbProperty);
    public static void SetAnimateToggleThumb(DependencyObject obj, bool value) => obj.SetValue(AnimateToggleThumbProperty, value);

    private static void OnAnimateToggleThumbChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ToggleButton toggle)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            toggle.Checked += Toggle_CheckedChanged;
            toggle.Unchecked += Toggle_CheckedChanged;
            toggle.Loaded += Toggle_Loaded;
        }
        else
        {
            toggle.Checked -= Toggle_CheckedChanged;
            toggle.Unchecked -= Toggle_CheckedChanged;
            toggle.Loaded -= Toggle_Loaded;
        }
    }

    private static void Toggle_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            ApplyThumbPosition(toggle, animate: false);
        }
    }

    private static void Toggle_CheckedChanged(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton toggle)
        {
            ApplyThumbPosition(toggle, animate: toggle.IsLoaded && !Instance.ReduceMotion);
        }
    }

    private static void ApplyThumbPosition(ToggleButton toggle, bool animate)
    {
        if (toggle.Template?.FindName("KnobTransform", toggle) is not TranslateTransform transform)
        {
            return;
        }

        double targetX = toggle.IsChecked == true ? 20.0 : 0.0;
        if (!animate)
        {
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.X = targetX;
            return;
        }

        var anim = new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(150))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        transform.BeginAnimation(TranslateTransform.XProperty, anim);
    }
}
