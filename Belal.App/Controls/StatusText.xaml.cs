using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Belal.Core;

namespace Belal.App.Controls;

public partial class StatusText : UserControl
{
    public static readonly DependencyProperty StateProperty =
        DependencyProperty.Register(nameof(State), typeof(EngineState), typeof(StatusText),
            new PropertyMetadata(EngineState.Stopped, OnStatusChanged));

    public static readonly DependencyProperty SecondaryMessageProperty =
        DependencyProperty.Register(nameof(SecondaryMessage), typeof(string), typeof(StatusText),
            new PropertyMetadata("Belal is not running", OnStatusChanged));

    public EngineState State
    {
        get => (EngineState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public string SecondaryMessage
    {
        get => (string)GetValue(SecondaryMessageProperty);
        set => SetValue(SecondaryMessageProperty, value);
    }

    public StatusText()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateDisplay();
    }

    private static void OnStatusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is StatusText statusText)
        {
            statusText.UpdateDisplay();
        }
    }

    private void UpdateDisplay()
    {
        if (PrimaryStatusBlock is null || SecondaryStatusBlock is null)
        {
            return;
        }

        (string label, Brush foreground) = State switch
        {
            EngineState.Starting => ("Starting...", ResolveBrush("BelalTextPrimaryBrush", Color.FromRgb(0xF2, 0xF5, 0xF8))),
            EngineState.Running => ("Running", ResolveBrush("BelalAccentBrush", Color.FromRgb(0x35, 0xC9, 0x8A))),
            EngineState.Stopping => ("Stopping...", ResolveBrush("BelalTextPrimaryBrush", Color.FromRgb(0xF2, 0xF5, 0xF8))),
            EngineState.Error => ("Error", ResolveBrush("BelalErrorTextBrush", Color.FromRgb(0xF2, 0x8B, 0x8F))),
            _ => ("Stopped", ResolveBrush("BelalTextPrimaryBrush", Color.FromRgb(0xF2, 0xF5, 0xF8)))
        };

        PrimaryStatusBlock.Text = label;
        PrimaryStatusBlock.Foreground = foreground;
        SecondaryStatusBlock.Text = string.IsNullOrWhiteSpace(SecondaryMessage)
            ? "Belal is not running"
            : SecondaryMessage;
    }

    private Brush ResolveBrush(string key, Color fallback)
    {
        return TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);
    }
}
