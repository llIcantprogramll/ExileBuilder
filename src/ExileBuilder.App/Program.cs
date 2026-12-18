using Avalonia;

namespace ExileBuilder.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // The installer's hooks (install, update, uninstall) run here and exit; a normal start carries on.
        Velopack.VelopackApp.Build().Run();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
