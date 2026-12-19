using System.Runtime.InteropServices;
using Avalonia;

namespace ExileBuilder.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportCrash(e.ExceptionObject as Exception);
        try
        {
            // The installer's hooks (install, update, uninstall) run here and exit; a normal start carries on.
            Velopack.VelopackApp.Build().Run();
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            ReportCrash(ex);
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    /// <summary>
    /// If ExileBuilder fails to start or crashes, say so (instead of quietly closing) and keep the
    /// details in crash.log beside the settings, so the problem can be found and fixed.
    /// </summary>
    private static void ReportCrash(Exception? ex)
    {
        var log = "";
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "ExileBuilder");
            Directory.CreateDirectory(folder);
            log = Path.Combine(folder, "crash.log");
            var version = typeof(Program).Assembly.GetName().Version;
            File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] ExileBuilder {version}\n{ex}\n\n");
        }
        catch
        {
            // Nothing more can be done if the log can't be written.
        }
        if (OperatingSystem.IsWindows())
        {
            try
            {
                MessageBoxW(IntPtr.Zero,
                    $"ExileBuilder ran into a problem and has to close.\n\n{ex?.GetType().Name}: {ex?.Message}\n\nThe details are in:\n{log}",
                    "ExileBuilder", 0x10);
            }
            catch
            {
                // No message box (for example, no desktop session).
            }
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
