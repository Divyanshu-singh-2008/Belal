using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using Belal.Core;
using Belal.Models;
using Belal.Services;

namespace Belal.App.Views;

public partial class SettingsView : UserControl
{
    public event EventHandler? BackRequested;
    public event EventHandler? SettingsUpdated;

    private BelalSettings _settings = new();
    private BelalSettingsService _settingsService = new();
    private bool _isBinding;

    public SettingsView()
    {
        InitializeComponent();
        VersionText.Text = $"Version {GetAssemblyVersionText()}";
    }

    public void Initialize(BelalSettings settings, BelalSettingsService settingsService, IConnectionEngine engine)
    {
        _settings = settings;
        _settingsService = settingsService;
        _isBinding = true;

        try
        {
            string mode = CommandLineHelper.NormalizeMode(_settings.DefaultMode);
            Mode5Radio.IsChecked = mode == CommandLineHelper.Mode5;
            Mode9Radio.IsChecked = mode == CommandLineHelper.Mode9;

        }
        finally
        {
            _isBinding = false;
        }

        RefreshStatus();
    }

    public void RefreshStatus() { }

    public void SyncMotionFromSystem() { }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private void DefaultModeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_isBinding || sender is not RadioButton rb || rb.Tag is not string mode)
        {
            return;
        }

        _settings.DefaultMode = CommandLineHelper.NormalizeMode(mode);
        SettingsUpdated?.Invoke(this, EventArgs.Empty);
    }

    private static string GetAssemblyVersionText()
    {
        Version? version = Assembly.GetExecutingAssembly().GetName().Version;
        return version is null
            ? string.Empty
            : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    private void EmailLink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        if (e.Uri is not { IsAbsoluteUri: true } uri
            || !string.Equals(uri.Scheme, Uri.UriSchemeMailto, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri.AbsoluteUri,
                UseShellExecute = true
            });
        }
        catch
        {
        }
    }
}
