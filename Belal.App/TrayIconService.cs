using System.IO;
using System.Windows;
using System.Windows.Resources;
using Belal.Core;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace Belal.App;

/// <summary>
/// Manages the Windows system tray icon and context menu using System.Windows.Forms.NotifyIcon.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly WinForms.ToolStripMenuItem _openItem;
    private readonly WinForms.ToolStripMenuItem _toggleConnectionItem;
    private readonly WinForms.ToolStripMenuItem _exitItem;
    private readonly Drawing.Icon? _ownedIcon;

    private bool _disposed;

    public event EventHandler? OpenRequested;
    public event EventHandler? ToggleConnectionRequested;
    public event EventHandler? ExitRequested;

    public TrayIconService()
    {
        _ownedIcon = LoadAppIcon();

        _openItem = new WinForms.ToolStripMenuItem("Open Belal");
        _openItem.Font = new Drawing.Font(_openItem.Font, Drawing.FontStyle.Bold);
        _openItem.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);

        _toggleConnectionItem = new WinForms.ToolStripMenuItem("Connect");
        _toggleConnectionItem.Click += (_, _) => ToggleConnectionRequested?.Invoke(this, EventArgs.Empty);

        _exitItem = new WinForms.ToolStripMenuItem("Exit");
        _exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _menu = new WinForms.ContextMenuStrip();
        _menu.Items.Add(_openItem);
        _menu.Items.Add(_toggleConnectionItem);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(_exitItem);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _ownedIcon ?? Drawing.SystemIcons.Application,
            Text = "Belal",
            ContextMenuStrip = _menu,
            Visible = false
        };

        _notifyIcon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
            {
                OpenRequested?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    public bool IsVisible
    {
        get => !_disposed && _notifyIcon.Visible;
        set
        {
            if (!_disposed)
            {
                _notifyIcon.Visible = value;
            }
        }
    }

    public void UpdateEngineState(EngineState state)
    {
        if (_disposed)
        {
            return;
        }

        switch (state)
        {
            case EngineState.Running:
                _toggleConnectionItem.Text = "Disconnect";
                _toggleConnectionItem.Enabled = true;
                _notifyIcon.Text = "Belal — Connected";
                break;

            case EngineState.Starting:
                _toggleConnectionItem.Text = "Connecting...";
                _toggleConnectionItem.Enabled = false;
                _notifyIcon.Text = "Belal — Connecting";
                break;

            case EngineState.Stopping:
                _toggleConnectionItem.Text = "Disconnecting...";
                _toggleConnectionItem.Enabled = false;
                _notifyIcon.Text = "Belal — Disconnecting";
                break;

            case EngineState.Error:
                _toggleConnectionItem.Text = "Connect";
                _toggleConnectionItem.Enabled = true;
                _notifyIcon.Text = "Belal — Error";
                break;

            default:
                _toggleConnectionItem.Text = "Connect";
                _toggleConnectionItem.Enabled = true;
                _notifyIcon.Text = "Belal — Disconnected";
                break;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _openItem.Font.Dispose();
        _ownedIcon?.Dispose();
    }

    private static Drawing.Icon? LoadAppIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/belal.ico", UriKind.Absolute);
            StreamResourceInfo? info = Application.GetResourceStream(uri);
            if (info is not null)
            {
                using var stream = info.Stream;
                return new Drawing.Icon(stream);
            }
        }
        catch
        {
        }

        try
        {
            string? processPath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(processPath) && File.Exists(processPath))
            {
                return Drawing.Icon.ExtractAssociatedIcon(processPath);
            }
        }
        catch
        {
        }

        return null;
    }
}
