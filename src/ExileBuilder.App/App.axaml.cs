using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace ExileBuilder.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Always open filling the screen, whatever its resolution (restoring gives a centred window).
            desktop.MainWindow = new MainWindow { WindowState = Avalonia.Controls.WindowState.Maximized };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
