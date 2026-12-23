using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>
/// First run: ExileBuilder needs Path of Building's engine, which it downloads from PoB's GitHub
/// releases (it isn't bundled with ExileBuilder). Shows the download's progress.
/// </summary>
public sealed class EngineSetupOverlay : Border
{
    private readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _text = new() { FontSize = 13, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 1, Height = 8, IsVisible = false };
    private readonly TextBlock _progress = new() { FontSize = 12.5, Foreground = Palette.Brush(Palette.Text) };
    private readonly Button _download = new() { Content = "Download", Classes = { "accent" } };
    private readonly Button _close = new() { Content = "Not now" };
    private TaskCompletionSource<bool>? _done;
    private string _version = "";
    private string _destination = "";
    private Game _game = Game.Poe1;

    public EngineSetupOverlay()
    {
        IsVisible = false;
        Background = Palette.Brush(Color.FromArgb(200, 5, 7, 10));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(_close);
        buttons.Children.Add(_download);
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(_title);
        panel.Children.Add(_text);
        panel.Children.Add(_bar);
        panel.Children.Add(_progress);
        panel.Children.Add(buttons);
        Child = new Border
        {
            Width = 560,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Palette.Brush(Color.Parse("#12161C")),
            BorderBrush = Palette.Brush(Palette.AccentSoft),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(22, 20),
            Child = panel,
        };
        _download.Click += async (_, _) => await DownloadAsync();
        _close.Click += (_, _) =>
        {
            IsVisible = false;
            _done?.TrySetResult(false);
        };
    }

    /// <summary>Asks to download PoB <paramref name="version"/>; true once it's set up.</summary>
    public Task<bool> RunAsync(string version, string destination, bool redownload = false, Game game = Game.Poe1)
    {
        _version = version;
        _destination = destination;
        _game = game;
        var pob = game == Game.Poe2 ? "Path of Building for Path of Exile 2" : "Path of Building";
        _title.Text = redownload ? $"Download {pob} {version} again"
            : game == Game.Poe2 ? "One more step: Path of Building for Path of Exile 2" : "One more step: Path of Building's engine";
        _text.Text = game == Game.Poe2
            ? "Path of Exile 2 builds are calculated with Path of Building Community's PoE2 engine, so the numbers match it exactly. " +
              $"ExileBuilder downloads it ({version}) from its GitHub page once (about 500 MB, mostly passive tree pictures) and keeps it in your " +
              "local app data, so ExileBuilder updates don't need it again. Your Path of Exile 1 builds don't need it."
            : "ExileBuilder does its calculations with Path of Building Community's own engine, so the numbers match PoB exactly. " +
              $"It downloads PoB {version} from PoB's GitHub page once (a few hundred MB, mostly passive tree pictures) and keeps it in your " +
              "local app data, so ExileBuilder updates don't need it again.";
        _progress.Text = "";
        _bar.IsVisible = false;
        _download.IsEnabled = _close.IsEnabled = true;
        _download.Content = "Download";
        IsVisible = true;
        _done = new TaskCompletionSource<bool>();
        return _done.Task;
    }

    internal Task DownloadForTestAsync() => DownloadAsync();

    private async Task DownloadAsync()
    {
        _download.IsEnabled = false;
        _close.IsEnabled = false;
        _bar.IsVisible = true;
        _bar.IsIndeterminate = true;
        var progress = new Progress<EngineSetup.Progress>(p =>
        {
            if (p.Stage == "Downloading")
            {
                var mb = p.Bytes / 1048576.0;
                if (p.Total is > 0 and var total)
                {
                    _bar.IsIndeterminate = false;
                    _bar.Value = (double)p.Bytes / total;
                    _progress.Text = $"Downloading... {mb:0} of {total / 1048576.0:0} MB";
                }
                else
                {
                    _progress.Text = $"Downloading... {mb:0} MB";
                }
            }
            else if (p.Stage == "Unpacking")
            {
                _bar.IsIndeterminate = true;
                _progress.Text = "Unpacking...";
            }
        });
        try
        {
            await EngineSetup.InstallAsync(_version, _destination, progress, game: _game);
            _progress.Text = "Done. Starting the engine...";
            IsVisible = false;
            _done?.TrySetResult(true);
        }
        catch (EngineException ex)
        {
            _bar.IsVisible = false;
            _progress.Text = ex.Message + " Check your internet connection and try again.";
            _download.Content = "Try again";
            _download.IsEnabled = _close.IsEnabled = true;
        }
    }
}
