using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>What the Settings page changes in the window.</summary>
public interface ISettingsHost
{
    /// <summary>The builds folder in use.</summary>
    string BuildsFolder { get; }

    /// <summary>Lists builds from this folder (null: the folder PoB uses).</summary>
    void UseBuildsFolder(string? folder);

    /// <summary>PoB's folder in use, if the engine was found.</summary>
    string? EngineDirectory { get; }

    /// <summary>PoB's version reported by the running engine.</summary>
    string? EngineVersion { get; }

    Task RedownloadEngineAsync();

    /// <summary>Downloads the game's Path of Building again (or for the first time).</summary>
    Task RedownloadEngineAsync(Game game);

    /// <summary>Where the game's Path of Building is, and its version, or null if it isn't downloaded.</summary>
    (string Folder, string Version)? EngineFor(Game game);

    Task CheckForUpdatesAsync(bool quiet);
}

/// <summary>ExileBuilder's settings, its engine and updates, and the About information (licences, notices, shortcuts).</summary>
public sealed class SettingsView : ScrollViewer
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    private readonly StackPanel _root = new() { Margin = new Thickness(24, 18, 24, 32), Spacing = 14, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _buildsFolder = new() { FontSize = 13, Foreground = Palette.Brush(Palette.Text), TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _treeArt = new() { Content = "Show Path of Building's passive tree pictures (off: plain circles, lighter on older PCs)" };
    private readonly CheckBox _updates = new() { Content = "Look for a new version when ExileBuilder starts" };
    private readonly TextBox _feed = new() { Width = 460, PlaceholderText = "https://github.com/llIcantprogramll/ExileBuilder" };
    private readonly TextBlock _engine = new() { FontSize = 13, Foreground = Palette.Brush(Palette.Text), TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _startGame = new() { MinWidth = 220 };
    private readonly TextBlock _engine2 = new() { FontSize = 13, Foreground = Palette.Brush(Palette.Text), TextWrapping = TextWrapping.Wrap };
    private readonly Button _redownload2 = new() { Content = "Download it now" };
    private readonly Button _openEngine2 = new() { Content = "Open its folder" };
    private readonly TextBlock _updateStatus = new() { FontSize = 12.5, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap };
    private ISettingsHost? _host;
    private ExileBuilderSettings _settings = ExileBuilderSettings.Load();
    private bool _updating;

    public SettingsView()
    {
        Background = Palette.Brush(Palette.Background);
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        Content = _root;

        // Builds
        var browse = new Button { Content = "Choose folder..." };
        var reset = new Button { Content = "Use PoB's folder" };
        browse.Click += async (_, _) => await ChooseFolderAsync();
        reset.Click += (_, _) =>
        {
            _settings.BuildsFolder = null;
            _settings.Save();
            _host?.UseBuildsFolder(null);
            Refresh();
        };
        _root.Children.Add(Card("Builds",
            Quiet("ExileBuilder lists and saves builds in the same folder as Path of Building (so both see the same builds), unless you choose another."),
            _buildsFolder, Row(browse, reset)));

        // Which game to start with.
        _startGame.ItemsSource = new[] { "Ask me each time", "Path of Exile 1", "Path of Exile 2" };
        _startGame.SelectionChanged += (_, _) =>
        {
            if (_updating || _startGame.SelectedIndex < 0) return;
            Save(s => s.StartGame = _startGame.SelectedIndex switch { 1 => "poe1", 2 => "poe2", _ => null });
        };
        _root.Children.Add(Card("When ExileBuilder starts",
            Quiet("ExileBuilder asks whether you're building for Path of Exile 1 or 2 and starts only that game's Path of Building. "
                + "Pick a game here to skip the question."),
            _startGame));

        // Passive tree
        _treeArt.IsCheckedChanged += (_, _) => Save(s => s.ShowTreeArt = _treeArt.IsChecked == true);
        _root.Children.Add(Card("Passive tree", _treeArt));

        // Engines: one Path of Building per game.
        var redownload = new Button { Content = "Download it again" };
        var openEngine = new Button { Content = "Open its folder" };
        redownload.Click += async (_, _) => { if (_host is not null) await _host.RedownloadEngineAsync(Game.Poe1); Refresh(); };
        openEngine.Click += (_, _) => Open(_host?.EngineFor(Game.Poe1)?.Folder);
        ToolTip.SetTip(redownload, "If ExileBuilder's calculations stop working, download Path of Building's engine again");
        _redownload2.Click += async (_, _) => { if (_host is not null) await _host.RedownloadEngineAsync(Game.Poe2); Refresh(); };
        _openEngine2.Click += (_, _) => Open(_host?.EngineFor(Game.Poe2)?.Folder);
        ToolTip.SetTip(_redownload2, "Download Path of Building for Path of Exile 2 (about 500 MB), used for PoE2 builds");
        _root.Children.Add(Card("Path of Building's engines",
            Quiet("ExileBuilder runs Path of Building Community's own calculation code, unchanged: Path of Building for Path of Exile 1 builds and "
                + "Path of Building (PoE2) for Path of Exile 2 builds. Each is downloaded from its GitHub releases the first time you need it."),
            Quiet("PATH OF EXILE 1"), _engine, Row(redownload, openEngine),
            Quiet("PATH OF EXILE 2"), _engine2, Row(_redownload2, _openEngine2)));

        // Updates
        var check = new Button { Content = "Check now" };
        check.Click += async (_, _) => { if (_host is not null) await _host.CheckForUpdatesAsync(quiet: false); };
        _updates.IsCheckedChanged += (_, _) => Save(s => s.CheckForUpdates = _updates.IsChecked == true);
        _feed.LostFocus += (_, _) => Save(s => s.UpdateFeed = string.IsNullOrWhiteSpace(_feed.Text) ? null : _feed.Text.Trim());
        ToolTip.SetTip(_feed, "Where ExileBuilder's releases are published: a GitHub repository, or a web folder with the release files");
        _root.Children.Add(Card("Updates",
            Quiet($"This is ExileBuilder {Updater.CurrentVersion}."),
            _updates, Row(new TextBlock { Text = "Releases from", VerticalAlignment = VerticalAlignment.Center, Foreground = Palette.Brush(Palette.TextQuiet), FontSize = 12.5 }, _feed),
            Row(check), _updateStatus));

        // Files
        var openData = new Button { Content = "Open ExileBuilder's data folder" };
        openData.Click += (_, _) => Open(Path.GetDirectoryName(ExileBuilderSettings.DefaultPath));
        ToolTip.SetTip(openData, "Settings and the error log (error.log)");
        _root.Children.Add(Card("Files", Quiet("ExileBuilder keeps its settings and error log here."), Row(openData)));

        // About
        _root.Children.Add(Card("About ExileBuilder",
            Quiet("ExileBuilder is a build planner for Path of Exile, powered by Path of Building Community's engine. It is free and open source under the MIT licence."),
            Quiet("ExileBuilder is an unofficial fan tool. It is not affiliated with or endorsed by Grinding Gear Games. Path of Exile is a trademark of Grinding Gear Games. The passive tree pictures come from Path of Building's download of GGG's published tree data and are not distributed with ExileBuilder."),
            Quiet("Path of Building Community is © its contributors, MIT licence. ExileBuilder uses it unchanged."),
            Row(LinkButton("ExileBuilder's licence", "LICENSE"), LinkButton("Third-party notices", "THIRD-PARTY-NOTICES.md"))));

        // Shortcuts
        var shortcuts = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*"), RowSpacing = 4 };
        var keys = new (string Key, string What)[]
        {
            ("Ctrl+N", "New build"),
            ("Ctrl+I", "Import a character"),
            ("Ctrl+S", "Save (Ctrl+Shift+S: save as)"),
            ("Ctrl+Z / Ctrl+Y", "Undo / redo on the page you're on"),
            ("Mouse wheel", "Zoom the passive tree"),
            ("Drag", "Move the passive tree"),
            ("Click a passive", "Allocate it with its path, or remove it"),
            ("Esc", "Close a popup"),
        };
        for (var i = 0; i < keys.Length; i++)
        {
            shortcuts.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var k = new TextBlock { Text = keys[i].Key, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text), FontSize = 13 };
            var w = new TextBlock { Text = keys[i].What, Foreground = Palette.Brush(Palette.TextQuiet), FontSize = 13 };
            Grid.SetRow(k, i);
            Grid.SetRow(w, i);
            Grid.SetColumn(w, 1);
            shortcuts.Children.Add(k);
            shortcuts.Children.Add(w);
        }
        _root.Children.Add(Card("Keyboard and mouse", shortcuts));
    }

    public void Show(ISettingsHost host)
    {
        _host = host;
        _settings = ExileBuilderSettings.Load();
        Refresh();
    }

    /// <summary>Shows what an update check found.</summary>
    public void SetUpdateStatus(string text) => _updateStatus.Text = text;

    private void Refresh()
    {
        _updating = true;
        _buildsFolder.Text = (_host?.BuildsFolder ?? "") + (_settings.BuildsFolder is null ? "  (Path of Building's folder)" : "");
        _treeArt.IsChecked = _settings.ShowTreeArt;
        _startGame.SelectedIndex = _settings.StartGame switch { "poe1" => 1, "poe2" => 2, _ => 0 };
        _updates.IsChecked = _settings.CheckForUpdates;
        _feed.Text = _settings.UpdateFeed ?? Updater.DefaultFeed;
        _engine.Text = _host?.EngineFor(Game.Poe1) is { } poe1
            ? $"Path of Building {poe1.Version} in {poe1.Folder}"
            : "Not set up yet: it's downloaded when you first open a build.";
        var poe2 = _host?.EngineFor(Game.Poe2);
        _engine2.Text = poe2 is { } p2
            ? $"Path of Building (PoE2) {p2.Version} in {p2.Folder}"
            : "Not downloaded yet: it's downloaded when you first open or start a Path of Exile 2 build.";
        _redownload2.Content = poe2 is null ? "Download it now" : "Download it again";
        _openEngine2.IsEnabled = poe2 is not null;
        _updating = false;
    }

    private void Save(Action<ExileBuilderSettings> change)
    {
        if (_updating) return;
        change(_settings);
        _settings.Save();
    }

    private async Task ChooseFolderAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose the builds folder", AllowMultiple = false });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            _settings.BuildsFolder = path;
            _settings.Save();
            _host?.UseBuildsFolder(path);
            Refresh();
        }
    }

    private static void Open(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception) { }
    }

    private static Button LinkButton(string label, string file)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) =>
        {
            var path = Path.Combine(AppContext.BaseDirectory, file);
            if (!File.Exists(path)) return;
            try { Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }); } catch (Exception) { }
        };
        return button;
    }

    private static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var c in controls) row.Children.Add(c);
        return row;
    }

    private static TextBlock Quiet(string text) => new() { Text = text, FontSize = 12.5, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap };

    private static Border Card(string title, params Control[] children)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(Palette.Text) });
        foreach (var c in children) panel.Children.Add(c);
        return new Border
        {
            Background = Palette.Brush(Color.Parse("#12161C")),
            BorderBrush = Palette.Brush(Palette.PanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 16),
            Child = panel,
        };
    }
}
