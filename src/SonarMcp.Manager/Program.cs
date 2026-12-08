namespace SonarMcp.Manager;

public static class Program
{
    /// <summary>Own entry point so the installer hooks (Change 5) can run before WPF starts.</summary>
    [STAThread]
    public static void Main(string[] args)
    {
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
