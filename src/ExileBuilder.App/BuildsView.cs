using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

/// <summary>The builds in PoB's builds folder, newest first, with a search box. Clicking one opens it.</summary>
public sealed class BuildsView : DockPanel
{
    private readonly TextBox _search = new() { PlaceholderText = "Search builds by name, class or ascendancy", Width = 360 };
    private readonly TextBlock _folderText = new() { Foreground = Palette.Brush(Palette.TextQuiet), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _list = new() { Spacing = 4, Margin = new Thickness(16, 4, 16, 24) };
    private IReadOnlyList<BuildFileInfo> _builds = [];
    private string? _currentPath;

    /// <summary>The folder being shown.</summary>
    public string Folder { get; private set; } = "";

    /// <summary>Raised with a file path when the user picks a build.</summary>
    public event Action<string>? BuildChosen;

    /// <summary>Raised when the user asks to open a file from somewhere else.</summary>
    public event Action? OpenOtherFile;

    /// <summary>Raised when the user asks to start a new build from scratch.</summary>
    public event Action? NewBuild;

    /// <summary>Raised when the user asks to import a character from their Path of Exile account.</summary>
    public event Action? ImportCharacter;

    /// <summary>Raised when the user switches between Path of Exile 1 and 2 builds.</summary>
    public event Action<Game>? GameChosen;

    /// <summary>The game whose builds are listed (and that "New build" starts).</summary>
    public Game Game { get; private set; } = Game.Poe1;

    private readonly Button _importCharacter = new() { Content = "Import character" };
    private readonly ToggleButton _poe1 = GameToggle("Path of Exile 1");
    private readonly ToggleButton _poe2 = GameToggle("Path of Exile 2");

    private static ToggleButton GameToggle(string label) => new()
    {
        Content = label,
        FontSize = 12.5,
        Padding = new Thickness(12, 5),
        CornerRadius = new CornerRadius(0),
    };

    /// <summary>Shows the game's builds (raising <see cref="GameChosen"/> when it changes).</summary>
    public void ShowGame(Game game, bool raise = true)
    {
        _poe1.IsChecked = game == Game.Poe1;
        _poe2.IsChecked = game == Game.Poe2;
        // Character import reads Path of Exile 1 profiles only (for now).
        _importCharacter.IsVisible = game == Game.Poe1;
        if (game == Game) return;
        Game = game;
        if (raise) GameChosen?.Invoke(game);
    }

    public BuildsView()
    {
        Background = Palette.Brush(Palette.Background);

        var newBuild = new Button { Content = "New build", Classes = { "accent" } };
        ToolTip.SetTip(newBuild, "Start a new build from scratch (Ctrl+N)");
        newBuild.Click += (_, _) => NewBuild?.Invoke();
        ToolTip.SetTip(newBuild, "Start a new build from scratch for the game chosen above (Ctrl+N)");
        var importCharacter = _importCharacter;
        ToolTip.SetTip(importCharacter, "Import a character from your Path of Exile profile (Ctrl+I)");
        importCharacter.Click += (_, _) => ImportCharacter?.Invoke();
        var refresh = new Button { Content = "Refresh" };
        refresh.Click += (_, _) => Refresh();
        var openFolder = new Button { Content = "Open folder" };
        ToolTip.SetTip(openFolder, "Show the builds folder in File Explorer");
        openFolder.Click += (_, _) => OpenInExplorer();
        var openOther = new Button { Content = "Open other file..." };
        openOther.Click += (_, _) => OpenOtherFile?.Invoke();

        _poe1.IsChecked = true;
        _poe1.CornerRadius = new CornerRadius(4, 0, 0, 4);
        _poe2.CornerRadius = new CornerRadius(0, 4, 4, 0);
        _poe1.Click += (_, _) => ShowGame(Game.Poe1);
        _poe2.Click += (_, _) => ShowGame(Game.Poe2);
        ToolTip.SetTip(_poe1, "Path of Exile 1 builds (Path of Building's builds folder)");
        ToolTip.SetTip(_poe2, "Path of Exile 2 builds (Path of Building for PoE2's builds folder)");
        var games = new StackPanel { Orientation = Orientation.Horizontal, Children = { _poe1, _poe2 }, Margin = new Thickness(16, 12, 16, 0) };
        SetDock(games, Dock.Top);
        Children.Add(games);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto,Auto,Auto"), ColumnSpacing = 8, Margin = new Thickness(16, 10, 16, 8) };
        header.Children.Add(_search);
        Grid.SetColumn(_folderText, 1);
        _folderText.Margin = new Thickness(8, 0);
        header.Children.Add(_folderText);
        Grid.SetColumn(newBuild, 2);
        header.Children.Add(newBuild);
        Grid.SetColumn(importCharacter, 3);
        header.Children.Add(importCharacter);
        Grid.SetColumn(refresh, 4);
        header.Children.Add(refresh);
        Grid.SetColumn(openFolder, 5);
        header.Children.Add(openFolder);
        Grid.SetColumn(openOther, 6);
        header.Children.Add(openOther);
        SetDock(header, Dock.Top);
        Children.Add(header);
        Children.Add(new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });

        _search.TextChanged += (_, _) => ShowList();
    }

    /// <summary>Shows the builds in <paramref name="folder"/> (or reloads the current folder).</summary>
    public void Refresh(string? folder = null)
    {
        if (folder is not null) Folder = folder;
        _builds = BuildLibrary.ListBuilds(Folder);
        _folderText.Text = $"{_builds.Count} builds in {Folder}";
        ShowList();
    }

    /// <summary>Marks the build that's open, so it stands out in the list.</summary>
    public void SetCurrent(string? path)
    {
        _currentPath = path;
        ShowList();
    }

    private void ShowList()
    {
        _list.Children.Clear();
        if (!Directory.Exists(Folder))
        {
            _list.Children.Add(Note($"The builds folder doesn't exist yet. Saving a build will create it:\n{Folder}"));
            return;
        }
        var filter = _search.Text?.Trim() ?? "";
        var shown = _builds.Where(b => filter.Length == 0
            || b.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || (b.Ascendancy?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false)
            || (b.ClassName?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false)
            || b.Folder.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        if (_builds.Count == 0)
        {
            _list.Children.Add(Note("No builds here yet. Load a build code or link, then press Save."));
            return;
        }
        if (shown.Count == 0)
        {
            _list.Children.Add(Note("No builds match your search."));
            return;
        }
        foreach (var build in shown)
        {
            _list.Children.Add(Row(build));
        }
    }

    private static TextBlock Note(string text) =>
        new() { Text = text, Foreground = Palette.Brush(Palette.TextQuiet), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8) };

    private Control Row(BuildFileInfo build)
    {
        var isCurrent = string.Equals(build.Path, _currentPath, StringComparison.OrdinalIgnoreCase);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,220,140") };
        var names = new StackPanel { Spacing = 1 };
        names.Children.Add(new TextBlock { Text = build.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Palette.Brush(isCurrent ? Palette.Accent : Palette.Text), TextTrimming = TextTrimming.CharacterEllipsis });
        if (build.Folder.Length > 0)
        {
            names.Children.Add(new TextBlock { Text = build.Folder, FontSize = 11, Foreground = Palette.Brush(Palette.TextQuiet) });
        }
        grid.Children.Add(names);
        var who = build.Ascendancy ?? build.ClassName ?? "";
        var kind = new TextBlock
        {
            Text = build.Level is { } level ? $"{who}, level {level}" : who,
            Foreground = Palette.Brush(Palette.Text),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(kind, 1);
        grid.Children.Add(kind);
        var when = new TextBlock
        {
            Text = build.Modified.ToString("d MMM yyyy, HH:mm"),
            Foreground = Palette.Brush(Palette.TextQuiet),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        Grid.SetColumn(when, 2);
        grid.Children.Add(when);

        var normal = isCurrent ? Palette.Brush(Color.FromArgb(40, Palette.Accent.R, Palette.Accent.G, Palette.Accent.B)) : Palette.Brush(Palette.Panel);
        var row = new Border
        {
            Child = grid,
            Background = normal,
            BorderBrush = Palette.Brush(isCurrent ? Palette.AccentSoft : Palette.PanelBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 9),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        row.PointerEntered += (_, _) => row.Background = Palette.Brush(Color.Parse("#1D232B"));
        row.PointerExited += (_, _) => row.Background = normal;
        row.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) BuildChosen?.Invoke(build.Path);
        };
        return row;
    }

    private void OpenInExplorer()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            Process.Start(new ProcessStartInfo { FileName = Folder, UseShellExecute = true });
        }
        catch (Exception)
        {
            // Nothing useful to do if the shell can't open it.
        }
    }
}
