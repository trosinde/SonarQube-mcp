using System.Windows;
using System.Windows.Threading;
using SonarMcp.Manager.Core.ViewModels;

namespace SonarMcp.Manager.Tray;

/// <summary>
/// Approval window near the tray (own window instead of a Windows toast: toasts with buttons need a
/// COM activator registration). Stacks when several are open; closes itself when the time is up.
/// </summary>
public partial class ApprovalWindow : Window
{
    private static readonly List<ApprovalWindow> Open = [];

    private readonly DispatcherTimer _timer;

    public ApprovalWindow(ApprovalViewModel vm)
    {
        InitializeComponent();
        ViewModel = vm;
        DataContext = vm;
        AppIcon.Source = TrayIcon.WindowIcon();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            vm.Tick();
            if (vm.IsExpired)
            {
                Close();
            }
        };
        Loaded += (_, _) => Place();
        // A height change (wrapped text, a second window) places all windows again, so none slips behind the taskbar.
        SizeChanged += (_, _) => Restack();
        Closed += (_, _) =>
        {
            _timer.Stop();
            Open.Remove(this);
            Restack();
        };
    }

    public ApprovalViewModel ViewModel { get; }

    /// <summary>true = Allow, false = Deny.</summary>
    public event EventHandler<bool>? Answered;

    public void ShowStacked()
    {
        Open.Add(this);
        Show();
        _timer.Start();
    }

    /// <summary>Brings the window of a request (or the oldest one) to the front; false when none is open.</summary>
    public static bool Activate(string? requestId)
    {
        var w = Open.FirstOrDefault(x => x.ViewModel.Request.RequestId == requestId) ?? Open.FirstOrDefault();
        if (w is null)
        {
            return false;
        }

        w.Activate();
        return true;
    }

    public static bool IsOpenFor(string requestId) => Open.Any(w => w.ViewModel.Request.RequestId == requestId);

    public static void CloseFor(string requestId)
    {
        foreach (var w in Open.Where(w => w.ViewModel.Request.RequestId == requestId).ToList())
        {
            w.Close();
        }
    }

    public static void CloseAll()
    {
        foreach (var w in Open.ToList())
        {
            w.Close();
        }
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        // Never taller than the work area; the content scrolls, the buttons stay visible.
        MaxHeight = Math.Max(160, area.Height - 28);
        var index = Open.IndexOf(this);
        var offset = Open.Take(Math.Max(0, index)).Sum(w => w.ActualHeight);
        Left = area.Right - ActualWidth - 14;
        Top = Math.Max(area.Top, area.Bottom - ActualHeight - 14 - offset);
    }

    private static void Restack()
    {
        foreach (var w in Open)
        {
            w.Place();
        }
    }

    private void OnApprove(object sender, RoutedEventArgs e) => Finish(true);

    private void OnDeny(object sender, RoutedEventArgs e) => Finish(false);

    private void Finish(bool approved)
    {
        Answered?.Invoke(this, approved);
        Close();
    }
}
