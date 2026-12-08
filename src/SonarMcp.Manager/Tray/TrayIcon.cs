using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace SonarMcp.Manager.Tray;

/// <summary>Tray icon states from the UI proposal.</summary>
public enum TrayState
{
    /// <summary>All instances OK.</summary>
    Running,

    /// <summary>Approval waiting or a token expires soon (yellow dot).</summary>
    Attention,

    /// <summary>An instance unreachable or its token rejected (red dot).</summary>
    Error,

    /// <summary>All calls rejected (grey with pause bars).</summary>
    Stopped,
}

/// <summary>Notification-area icon; a click shows the menu, a double-click opens the Manager.</summary>
public sealed class TrayIcon : IDisposable
{
    public const string AppName = "SonarQube MCP Manager";

    private readonly Forms.NotifyIcon _icon = new();
    private Icon? _current;

    public TrayIcon()
    {
        _icon.Text = AppName;
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button is Forms.MouseButtons.Right or Forms.MouseButtons.Left)
            {
                MenuRequested?.Invoke(this, EventArgs.Empty);
            }
        };
        _icon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                OpenRequested?.Invoke(this, EventArgs.Empty);
            }
        };
        _icon.BalloonTipClicked += (_, _) => BalloonClicked?.Invoke(this, EventArgs.Empty);
        SetStatus(TrayState.Running, AppName);
        _icon.Visible = true;
    }

    public event EventHandler? OpenRequested;

    public event EventHandler? MenuRequested;

    public event EventHandler? BalloonClicked;

    public void SetStatus(TrayState state, string tooltip)
    {
        var old = _current;
        _current = CreateIcon(state, 32, tray: true);
        _icon.Icon = _current;
        _icon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        if (old is not null)
        {
            DestroyIcon(old.Handle);
            old.Dispose();
        }
    }

    public void ShowBalloon(string title, string text, bool warning) =>
        _icon.ShowBalloonTip(8000, title, text, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);

    /// <summary>
    /// The logo: a blue tile with fading matrix cells and a lens. The tray variant is the simplified
    /// 16 px glyph with a status dot (yellow, red) or grey with pause bars when stopped.
    /// </summary>
    public static Icon CreateIcon(TrayState state, int size, bool tray)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            var s = size / 24f;
            var tile = state == TrayState.Stopped ? Color.FromArgb(0x8A, 0x8A, 0x8A) : Color.FromArgb(0x00, 0x5F, 0xB8);
            using (var bg = new SolidBrush(tile))
            {
                g.FillPath(bg, Rounded(1 * s, 1 * s, 22 * s, 22 * s, 5 * s));
            }

            void Cell(float x, float y, float w, int alpha)
            {
                using var b = new SolidBrush(Color.FromArgb(alpha, Color.White));
                g.FillPath(b, Rounded(x * s, y * s, w * s, w * s, 1 * s));
            }

            using var pen = new Pen(Color.White, (tray ? 2f : 1.8f) * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (tray)
            {
                Cell(5, 5, 5, 255);
                Cell(5, 12, 5, 153);
                if (state == TrayState.Stopped)
                {
                    using var bar = new SolidBrush(Color.White);
                    g.FillRectangle(bar, 13 * s, 12 * s, 2 * s, 7 * s);
                    g.FillRectangle(bar, 17 * s, 12 * s, 2 * s, 7 * s);
                }
                else
                {
                    g.DrawEllipse(pen, (16 - 3.6f) * s, (15 - 3.6f) * s, 7.2f * s, 7.2f * s);
                }
            }
            else
            {
                Cell(5, 5, 4, 255);
                Cell(10, 5, 4, 179);
                Cell(5, 10, 4, 179);
                Cell(5, 15, 4, 115);
                g.DrawEllipse(pen, (15.5f - 3.6f) * s, (15.5f - 3.6f) * s, 7.2f * s, 7.2f * s);
                g.DrawLine(pen, 18.2f * s, 18.2f * s, 20.5f * s, 20.5f * s);
            }

            if (state is TrayState.Attention or TrayState.Error)
            {
                var color = state == TrayState.Attention ? Color.FromArgb(0xE3, 0xB1, 0x00) : Color.FromArgb(0xC4, 0x2B, 0x1C);
                using var dot = new SolidBrush(color);
                using var ring = new Pen(Color.White, 1.2f * s);
                g.FillEllipse(dot, 16 * s, 0, 8 * s, 8 * s);
                g.DrawEllipse(ring, 16 * s, 0, 8 * s, 8 * s);
            }
        }

        return Icon.FromHandle(bmp.GetHicon());
    }

    public static BitmapSource WindowIcon()
    {
        var icon = CreateIcon(TrayState.Running, 32, tray: false);
        try
        {
            return Imaging.CreateBitmapSourceFromHIcon(icon.Handle, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }
        finally
        {
            DestroyIcon(icon.Handle);
            icon.Dispose();
        }
    }

    private static GraphicsPath Rounded(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        p.AddArc(x, y, 2 * r, 2 * r, 180, 90);
        p.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270, 90);
        p.AddArc(x + w - 2 * r, y + h - 2 * r, 2 * r, 2 * r, 0, 90);
        p.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        if (_current is not null)
        {
            DestroyIcon(_current.Handle);
            _current.Dispose();
        }
    }
}
