using System.ComponentModel;
using System.Windows;

namespace SonarMcp.Manager;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Logo.Source = Tray.TrayIcon.WindowIcon();
    }

    /// <summary>Set by the app when "Exit" was chosen; otherwise closing only hides to the tray.</summary>
    public bool AllowClose { get; set; }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }

    public void ShowAndActivate()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }
}
