using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ExileBuilder.Engine;

namespace ExileBuilder.App;

public partial class MainWindow : Window, ISkillEditor, IItemEditor, IConfigEditor, ICompareHost, ITimelessHost, ICalcsHost, ISettingsHost
{
    private readonly Func<Game, EngineOptions> _engineOptions;
    private Game _game = Game.Poe1;     // the game the running engine (and the open build) is for
    private readonly SemaphoreSlim _engineLock = new(1, 1);
    private readonly Dictionary<string, TreeData> _treeCache = [];
    private EngineClient? _engine;
    private TreeData? _currentTree;
    private string? _currentFile;          // the build file open, or null for an unsaved (imported) build
    private string _buildName = "";
    private bool _dirty;
    private bool _closeConfirmed;
    private readonly Dictionary<int, NodePreview> _previewCache = [];
    private TreePoints? _treePoints;
    private BuildSkills? _skills;
    private IReadOnlyList<GemListEntry> _gemList = [];
    private (bool CanUndo, bool CanRedo) _itemUndo;
    private ConfigState? _config;
    private Task? _engineStart;
    private string? _engineError;       // why the engine didn't start, if it didn't
    private string? _pobSource;         // PoB's src folder, where the tree art lives
    private readonly Dictionary<string, TreeArtSet?> _artCache = [];
    private readonly SetSelector _itemSets = new(SetKind.Item, "Item set");
    private readonly SetSelector _skillSets = new(SetKind.Skill, "Skill set");
    private readonly SetSelector _configSets = new(SetKind.Config, "Config set");
    private BuildSets? _sets;
    private bool _showingLoadouts;

    public MainWindow() : this(DefaultEngineOptions) { }

    public MainWindow(Func<EngineOptions> engineOptions) : this(_ => engineOptions()) { }

    public MainWindow(Func<Game, EngineOptions> engineOptions)
    {
        _engineOptions = engineOptions;
        InitializeComponent();
        SetUpShell();

        LoadButton.Click += async (_, _) => await LoadFromInputAsync();
        SaveButton.Click += async (_, _) => await SaveAsync();
        SaveAsButton.Click += async (_, _) => await SaveAsAsync();
        BuildsPanel.BuildChosen += async path => await LoadAsync(path);
        BuildsPanel.OpenOtherFile += async () => await OpenFileAsync();
        BuildsPanel.NewBuild += async () => await NewBuildAsync();
        BuildsPanel.ImportCharacter += () => ImportPanel.Open();
        ImportPanel.ImportCharacter = ImportCharacterAsync;
        CharacterPanel.FitButton.Click += (_, _) => TreeView.FitWholeTree();
        CharacterPanel.ShowArtChanged += ShowTreeArt;
        CharacterPanel.NodePowerChosen += _ => RestartNodePower();
        // Tree tooltips stay below the bar over the tree.
        CharacterPanel.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty) TreeView.TooltipTopInset = CharacterPanel.Bounds.Bottom + 8;
        };
        TimelessButton.Click += async (_, _) =>
        {
            if (CurrentSummary is null) return;
            TimelessFinder.IsVisible = true;
            await TimelessFinder.OpenAsync(this);
        };
        TimelessFinder.Closed += () => TimelessFinder.IsVisible = false;
        _powerTimer.Tick += (_, _) => { _powerTimer.Stop(); RestartNodePower(); };
        ItemSetBar.Child = _itemSets;
        SkillSetBar.Child = _skillSets;
        ConfigSetBar.Child = _configSets;
        foreach (var selector in new[] { CharacterPanel.TreeSets, _itemSets, _skillSets, _configSets })
        {
            selector.Chosen += async (kind, id) => await SwitchSetAsync(kind, id);
            selector.Manage += async (kind, action, entry) => await ManageSetAsync(kind, action, entry);
        }
        LoadoutBox.SelectionChanged += async (_, _) =>
        {
            if (_showingLoadouts || LoadoutBox.SelectedItem is not ComboBoxItem { Tag: string name }) return;
            if (_sets?.Loadouts.FirstOrDefault(l => l.Active)?.Name == name) return;
            await ApplySetChangeAsync(e => e.SetLoadoutAsync(name), treeChanged: true, $"Switched to loadout {name}");
        };
        NotesPanel.Changed += async text => await SaveNotesAsync(text);
        MainTabs.SelectionChanged += async (_, _) =>
        {
            if (MainTabs.SelectedIndex == 6) await ComparePanel.ShowAsync(this);
            if (MainTabs.SelectedIndex == 7) await CalcsPanel.ShowAsync(this);
            if (MainTabs.SelectedIndex == 8) SettingsPanel.Show(this);
        };
        UnderlayToggle.IsCheckedChanged += (_, _) => { TreeView.ShowUnderlay = UnderlayToggle.IsChecked == true; UpdateCompareLegend(); };
        DiffToggle.IsCheckedChanged += (_, _) => { TreeView.ShowDifferences = DiffToggle.IsChecked == true; UpdateCompareLegend(); };
        CharacterPanel.ClassChosen += async id => await ChangeClassAsync(id);
        CharacterPanel.AscendancyChosen += async id =>
            await ApplyCharacterChangeAsync(e => e.SetAscendancyAsync(id), "Ascendancy changed");
        CharacterPanel.SecondaryAscendancyChosen += async id =>
            await ApplyCharacterChangeAsync(e => e.SetAscendancyAsync(id, secondary: true), "Bloodline changed");
        CharacterPanel.LevelChosen += async level =>
            await ApplyCharacterChangeAsync(e => e.SetLevelAsync(level), level is null ? "Level set to Auto" : $"Level set to {level}");
        BuildInputBox.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) await LoadFromInputAsync();
        };
        SearchBox.TextChanged += (_, _) =>
        {
            TreeView.SetSearch(SearchBox.Text);
            if (!string.IsNullOrWhiteSpace(SearchBox.Text) && SearchBox.Text.Length >= 2)
            {
                SetStatus($"{TreeView.SearchMatchCount} nodes match \"{SearchBox.Text}\"");
            }
        };
        Opened += (_, _) =>
        {
            var settings = ExileBuilderSettings.Load();
            BuildsPanel.Refresh(BuildsFolderFor(Game.Poe1));
            BuildsPanel.GameChosen += async game =>
            {
                BuildsPanel.Refresh(BuildsFolderFor(game));
                // Nothing open yet: load that game's Path of Building now, so it's ready.
                if (_currentTree is null && game != _game) await SwitchGameAsync(game);
            };
            CharacterPanel.SetShowArt(settings.ShowTreeArt);
            MainTabs.SelectedIndex = 0;
            _engineStart = StartChosenGameAsync(settings);
            if (settings.CheckForUpdates) _ = CheckForUpdatesAfterStartAsync();
        };
        Closing += async (_, e) =>
        {
            if (_dirty && !_closeConfirmed)
            {
                e.Cancel = true;
                if (await ConfirmDiscardAsync("before closing"))
                {
                    _closeConfirmed = true;
                    Close();
                }
                return;
            }
            if (_engine is not null) await _engine.DisposeAsync();
        };

        BreakdownPanel.Closed += () => Select(null);
        TreeView.HoveredNodeChanged += async node => await PreviewAsync(node);
        TreeView.NodeClicked += async node => await ClickNodeAsync(node);
        UndoButton.Click += async (_, _) => await UndoAsync();
        RedoButton.Click += async (_, _) => await RedoAsync();
        MainTabs.SelectionChanged += (_, _) => UpdateUndoButtons();
        CopyCodeButton.Click += async (_, _) => await CopyBuildCodeAsync();
        MasteryCancel.Click += (_, _) => MasteryChooser.IsVisible = false;
        KeyDown += async (_, e) =>
        {
            if (Dialog.IsOpen) return;
            var ctrl = e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control);
            var shift = e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift);
            if (ctrl && e.Key == Avalonia.Input.Key.I && !shift && !ImportPanel.IsVisible)
            {
                e.Handled = true;
                ImportPanel.Open();
                return;
            }
            if (ImportPanel.IsVisible) return;
            if (ctrl && e.Key == Avalonia.Input.Key.N && !shift)
            {
                e.Handled = true;
                await NewBuildAsync();
                return;
            }
            if (ctrl && e.Key == Avalonia.Input.Key.S && SaveButton.IsEnabled)
            {
                e.Handled = true;
                if (shift) await SaveAsAsync(); else await SaveAsync();
                return;
            }
            if (FocusManager?.GetFocusedElement() is TextBox) return;
            if (ctrl && e.Key == Avalonia.Input.Key.Z && !shift && UndoButton.IsEnabled)
            {
                e.Handled = true;
                await UndoAsync();
            }
            else if (ctrl && (e.Key == Avalonia.Input.Key.Y || (e.Key == Avalonia.Input.Key.Z && shift)) && RedoButton.IsEnabled)
            {
                e.Handled = true;
                await RedoAsync();
            }
            else if (e.Key == Avalonia.Input.Key.Escape && MasteryChooser.IsVisible)
            {
                MasteryChooser.IsVisible = false;
            }
        };
        ShowEmptySidebar();

        // Safety net: an unexpected error shows a message and is logged instead of closing ExileBuilder.
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = true;
            ReportUnexpectedError(e.Exception);
        };
    }

    private bool _reportingError;

    private async void ReportUnexpectedError(Exception ex)
    {
        var log = Path.Combine(Path.GetDirectoryName(ExileBuilderSettings.DefaultPath)!, "error.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            await File.AppendAllTextAsync(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {ex}\n\n");
        }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
        {
            // Nowhere to log it; the message below still shows.
        }
        SetStatus($"Something went wrong: {FirstLine(ex.Message)}", error: true);
        if (_reportingError) return;
        _reportingError = true;
        try
        {
            await Dialog.AskAsync("Something went wrong",
                $"{FirstLine(ex.Message)}\n\nExileBuilder kept running, but the last action may not have finished. "
                + $"The details are saved in {log}, so you can send them to get it fixed.",
                null, ("ok", "OK", true));
        }
        finally
        {
            _reportingError = false;
        }
    }

    /// <summary>The ExileBuilder folder layout, with the console engine host next to this app.</summary>
    private static EngineOptions DefaultEngineOptions(Game game)
    {
        var located = EngineOptions.Locate(null, game);
        var host = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "ExileBuilder.EngineHost.exe" : "ExileBuilder.EngineHost");
        return new EngineOptions
        {
            PobDirectory = located.PobDirectory,
            BridgePath = located.BridgePath,
            ExtraCPath = located.ExtraCPath,
            HostExecutable = host,
        };
    }

    /// <summary>Ask which game to build for when ExileBuilder starts (the snapshot tool turns this off).</summary>
    public bool AskGameAtStart { get; set; } = true;

    /// <summary>Picks a game on the start screen (snapshot tool).</summary>
    public void ChooseGameForTest(Game game) => GameChooser.ChooseForTest(game);

    internal static string GameKey(Game game) => game == Game.Poe2 ? "poe2" : "poe1";

    internal static Game? GameFromKey(string? key) => key switch { "poe1" => Game.Poe1, "poe2" => Game.Poe2, _ => null };

    /// <summary>
    /// Starts with the game set in Settings, or asks: Path of Exile 1 or 2. Only the chosen game's
    /// Path of Building is started (and downloaded first if needed).
    /// </summary>
    private async Task StartChosenGameAsync(ExileBuilderSettings settings)
    {
        var game = GameFromKey(settings.StartGame);
        if (game is null && AskGameAtStart)
        {
            string Status(Game g) => EngineFor(g) is { } found
                ? $"Ready · {found.Version}"
                : g == Game.Poe2 ? "Downloads Path of Building (PoE2) first (about 500 MB, once)" : "Downloads Path of Building first (a few hundred MB, once)";
            SetStatus("Choose Path of Exile 1 or Path of Exile 2 to start.");
            var (chosen, remember) = await GameChooser.ChooseAsync(Status(Game.Poe1), Status(Game.Poe2), GameFromKey(settings.LastGame));
            game = chosen;
            var saved = ExileBuilderSettings.Load();
            saved.LastGame = GameKey(chosen);
            if (remember) saved.StartGame = GameKey(chosen);
            saved.Save();
        }
        _game = game ?? Game.Poe1;
        BuildsPanel.ShowGame(_game);
        BuildsPanel.Refresh(BuildsFolderFor(_game));
        UpdateGameBadge();
        await StartEngineAsync();
    }

    /// <summary>Waits for the engine to be ready (used by the snapshot tool).</summary>
    public Task WhenEngineReady() => _engineStart ?? StartEngineAsync();

    private async Task StartEngineAsync()
    {
        try
        {
            var options = _engineOptions(_game);
            _pobSource = Path.Combine(options.PobDirectory, "src");
            var timer = System.Diagnostics.Stopwatch.StartNew();
            _engine = await EngineClient.StartAsync(options);
            SetStatus(_game == Game.Poe2
                ? $"Path of Building for Path of Exile 2 v{_engine.Info.PobVersion.TrimStart('v')} ready in {timer.Elapsed.TotalSeconds:0.0}s."
                : $"Path of Building engine v{_engine.Info.PobVersion} ready in {timer.Elapsed.TotalSeconds:0.0}s. Paste a build code or link to begin.");
            LoadButton.IsEnabled = true;
        }
        catch (EngineMissingException missing)
        {
            // First run: offer to download PoB's engine, then start it.
            _engineError = missing.Message + " Open a build, or restart ExileBuilder, to download it.";
            SetStatus(missing.Message, error: true);
            if (await EngineSetupPanel.RunAsync(missing.Version, EngineSetup.UserEngineDirectoryFor(missing.Game), game: missing.Game))
            {
                _engineError = null;
                await StartEngineAsync();
            }
        }
        catch (EngineException ex)
        {
            var message = EngineClient.StripColourCodes(ex.Message);
            _engineError = message;
            SetStatus(message, error: true);
            await Dialog.AskAsync("Path of Building's engine didn't start",
                message + "\n\nIf you've just updated ExileBuilder, check that you extracted it over your existing ExileBuilder folder (not into a new folder inside it). You can also download PoB's engine again in Settings.",
                null, ("ok", "OK", true));
        }
    }

    /// <summary>Downloads PoB's engine again (Settings), then restarts it.</summary>
    public Task RedownloadEngineAsync() => RedownloadEngineAsync(_game);

    /// <summary>Downloads the game's Path of Building again (Settings), then starts it.</summary>
    public async Task RedownloadEngineAsync(Game game)
    {
        var engineFolder = BridgeFolder();
        var version = EngineSetup.PinnedVersion(engineFolder, game);
        if (_engine is not null)
        {
            await _engine.DisposeAsync();
            _engine = null;
        }
        if (await EngineSetupPanel.RunAsync(version, EngineSetup.UserEngineDirectoryFor(game), redownload: true, game: game))
        {
            await SwitchGameAsync(game, force: true);
        }
        else if (_engine is null)
        {
            _engineStart = StartEngineAsync();
            await _engineStart;
        }
    }

    /// <summary>The folder holding bridge.lua and the pinned version files.</summary>
    private static string BridgeFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "engine", "bridge.lua"))) return Path.Combine(dir.FullName, "engine");
        }
        return Path.Combine(AppContext.BaseDirectory, "engine");
    }

    /// <summary>Shows which game the open build is for, next to its class in the header.</summary>
    private void UpdateGameBadge()
    {
        if (GameBadge is null) return;
        GameBadge.IsVisible = _game == Game.Poe2;
        // Not available for Path of Exile 2 builds yet.
        TimelessButton.IsVisible = _game == Game.Poe1;
        CharacterPanel.SetArtAvailable(_game == Game.Poe1);
    }

    /// <summary>The game the open build (and the running engine) is for.</summary>
    public Game CurrentGame => _game;

    /// <summary>
    /// Makes sure the engine running is the game's Path of Building, stopping the other one
    /// first. Returns false if it couldn't start (the reason is shown).
    /// </summary>
    private async Task<bool> SwitchGameAsync(Game game, bool force = false)
    {
        if (_engineStart is { IsCompleted: false } starting) await starting;
        if (!force && game == _game && _engine is not null) return true;
        if (_engine is not null)
        {
            await _engine.DisposeAsync();
            _engine = null;
        }
        _game = game;
        // What the other engine told us doesn't apply to this one.
        _gemList = [];
        _previewCache.Clear();
        _engineError = null;
        SetStatus(game == Game.Poe2 ? "Starting Path of Building for Path of Exile 2..." : "Starting Path of Building...");
        _engineStart = StartEngineAsync();
        await _engineStart;
        UpdateGameBadge();
        return _engine is not null;
    }

    private async Task LoadFromInputAsync()
    {
        if (string.IsNullOrWhiteSpace(BuildInputBox.Text)) return;
        await LoadAsync(BuildInputBox.Text);
    }

    private async Task OpenFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a Path of Building build",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("PoB builds") { Patterns = ["*.xml", "*.txt"] },
                new FilePickerFileType("All files") { Patterns = ["*"] },
            ],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            await LoadAsync(path);
        }
    }

    /// <summary>Loads a build from a code, link or file path and shows its tree and stats.</summary>
    /// <summary>Waits for the engine if it's still starting; explains and returns false if it isn't running.</summary>
    private async Task<bool> EnsureEngineAsync()
    {
        if (_engine is null && _engineStart is { IsCompleted: false } starting)
        {
            // Opened a build while the engine is still starting: wait for it.
            SetStatus("Waiting for Path of Building's engine to start...");
            await starting;
        }
        if (_engine is null)
        {
            var reason = _engineError ?? "Path of Building's engine isn't running.";
            SetStatus(reason, error: true);
            if (_engineStart is { IsCompleted: true } && !EngineSetupPanel.IsVisible)
            {
                _engineStart = StartEngineAsync();
                await _engineStart;
                if (_engine is not null) return true;
            }
            await Dialog.AskAsync("Path of Building's engine isn't running", reason, null, ("ok", "OK", true));
            return false;
        }
        return _engine is not null;
    }

    public async Task LoadAsync(string input)
    {
        if (_dirty && !await ConfirmDiscardAsync("before opening another build")) return;
        // Read the build first: whether it's for PoE1 or PoE2 decides which engine opens it.
        string xml, name;
        try
        {
            SetStatus("Reading build...");
            (xml, name) = await BuildInput.ReadAsync(input);
        }
        catch (Exception ex) when (ex is FormatException or HttpRequestException or IOException or InvalidDataException or TaskCanceledException)
        {
            var message = ex is TaskCanceledException ? "The download timed out. Check your internet connection and try again." : EngineClient.StripColourCodes(ex.Message);
            SetStatus($"Couldn't load that build: {FirstLine(message)}", error: true);
            await Dialog.AskAsync("Couldn't load that build", message, null, ("ok", "OK", true));
            return;
        }
        var game = GameInfo.FromXml(xml);
        if (game != _game && !await SwitchGameAsync(game)) return;
        if (!await EnsureEngineAsync() || _engine is null) return;
        string? loadError = null;
        LoadButton.IsEnabled = false;
        SetStatus("Loading build...");
        await _engineLock.WaitAsync();
        try
        {
            var trimmed = input.Trim().Trim('"');
            var fromFile = trimmed.Length < 260 && File.Exists(trimmed) && trimmed.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFullPath(trimmed) : null;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var summary = await _engine.LoadBuildXmlAsync(xml, name);
            await ShowBuildAsync(summary, fromFile, fromFile is not null ? name : SuggestName(summary), timer);
        }
        catch (Exception ex) when (ex is FormatException or HttpRequestException or IOException or InvalidDataException or EngineException or TaskCanceledException)
        {
            loadError = ex is TaskCanceledException ? "The download timed out. Check your internet connection and try again." : EngineClient.StripColourCodes(ex.Message);
            SetStatus($"Couldn't load that build: {FirstLine(ex.Message)}", error: true);
        }
        finally
        {
            _engineLock.Release();
            LoadButton.IsEnabled = true;
        }
        if (loadError is not null)
        {
            await Dialog.AskAsync("Couldn't load that build", loadError, null, ("ok", "OK", true));
        }
    }

    /// <summary>
    /// Shows the build that's now in the engine on every tab. Call with the engine lock held.
    /// <paramref name="file"/> is the file it came from, or null for an unsaved build.
    /// </summary>
    private async Task ShowBuildAsync(BuildSummary summary, string? file, string name, System.Diagnostics.Stopwatch timer)
    {
        if (_engine is null) return;
        var state = await _engine.GetTreeStateAsync();
        if (!_treeCache.TryGetValue(state.TreeVersion, out var tree))
        {
            tree = await _engine.GetTreeDataAsync();
            _treeCache[state.TreeVersion] = tree;
        }
        _currentTree = tree;
        ShowTreeArtWhenLoaded(state.TreeVersion);
        UpdateCompareLegend();
        CalcsPanel.BuildChanged();
        _ = FillPowerStatsAsync();
        TreeView.SetPower(null);
        if (CharacterPanel.PowerStat is not null) { _powerTimer.Stop(); _powerTimer.Start(); }
        ComparePanel.BuildChanged();
        _previewCache.Clear();
        _itemUndo = (false, false);
        ItemsPanel.ClearPreview();
        MasteryChooser.IsVisible = false;
        TreeView.SetTree(tree, state);
        TreeView.SetSearch(SearchBox.Text);
        ShowPoints(state.Points);
        CopyCodeButton.IsEnabled = true;
        SaveButton.IsEnabled = true;
        SaveAsButton.IsEnabled = true;
        _currentFile = file;
        _buildName = name;
        SetDirty(false);
        BuildsPanel.ShowGame(_game);
        BuildsPanel.SetCurrent(_currentFile);
        UpdateGameBadge();
        if (MainTabs.SelectedIndex == 0) MainTabs.SelectedIndex = 1;
        ShowStats(summary);
        await RefreshBreakdownAsync(summary);
        ItemsPanel.Show(await _engine.GetItemsAsync(), this);
        if (_gemList.Count == 0) _gemList = await _engine.GetGemListAsync();
        _skills = await _engine.GetSkillsAsync();
        SkillsPanel.Show(_skills, this);
        await RefreshConfigAsync();
        UpdateUndoButtons();
        var points = state.Allocated.Count(a => tree.Nodes.FirstOrDefault(n => n.Id == a.Id) is { Ascendancy: null, Type: not "ClassStart" });
        SetStatus($"{summary.Ascendancy ?? summary.ClassName}, level {summary.Level} · {points} passive points · tree {state.TreeVersion.Replace('_', '.')} · loaded in {timer.ElapsedMilliseconds} ms");
        CharacterPanel.Show(await _engine.GetCharacterAsync());
        ShowSets(await _engine.GetSetsAsync());
        NotesPanel.Show((await _engine.GetNotesAsync()).Text);
    }

    // ---- Trade search -----------------------------------------------------------

    public async Task<TradeSlots?> GetTradeSlotsAsync()
    {
        if (_engine is null) return null;
        await _engineLock.WaitAsync();
        try { return await _engine.GetTradeSlotsAsync(); }
        catch (EngineException ex) { SetStatus(FirstLine(ex.Message), error: true); return null; }
        finally { _engineLock.Release(); }
    }

    public async Task<TradeQuery?> BuildTradeQueryAsync(TradeOptions options)
    {
        if (_engine is null) return null;
        await _engineLock.WaitAsync();
        try { return await _engine.BuildTradeQueryAsync(options); }
        catch (EngineException ex) { SetStatus(FirstLine(EngineClient.StripColourCodes(ex.Message)), error: true); return null; }
        finally { _engineLock.Release(); }
    }

    // ---- Settings and updates --------------------------------------------------

    public void UseBuildsFolder(string? folder) =>
        BuildsPanel.Refresh(BuildsPanel.Game == Game.Poe1 && folder is not null && Directory.Exists(folder) ? folder : BuildsFolderFor(BuildsPanel.Game));

    /// <summary>
    /// Where the game's builds are listed and saved: for PoE1 the folder chosen in Settings, if
    /// any, else Path of Building's; for PoE2 Path of Building for PoE2's folder.
    /// </summary>
    private static string BuildsFolderFor(Game game)
    {
        if (game == Game.Poe1 && ExileBuilderSettings.Load().BuildsFolder is { } folder && Directory.Exists(folder)) return folder;
        return BuildLibrary.LocateBuildsFolder(game);
    }

    public string? EngineDirectory => _pobSource is null ? null : Path.GetDirectoryName(_pobSource);

    public (string Folder, string Version)? EngineFor(Game game)
    {
        try
        {
            var options = EngineOptions.Locate(null, game);
            var version = EngineSetup.InstalledVersion(options.PobDirectory) ?? EngineSetup.PinnedVersion(BridgeFolder(), game);
            return (options.PobDirectory, version);
        }
        catch (EngineException)
        {
            return null;
        }
    }

    public string? EngineVersion => _engine?.Info.PobVersion is { } v ? "v" + v.TrimStart('v') : null;

    private async Task CheckForUpdatesAfterStartAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(4)); // let the engine start first
        await CheckForUpdatesAsync(quiet: true);
    }

    /// <summary>Looks for a new release; offers to install it. Quiet: say nothing unless there is one.</summary>
    public async Task CheckForUpdatesAsync(bool quiet)
    {
        var updater = new Updater(ExileBuilderSettings.Load().UpdateFeed);
        void Report(string text)
        {
            SettingsPanel.SetUpdateStatus(text);
            if (!quiet) SetStatus(text);
        }
        if (!updater.HasFeed)
        {
            Report("Updates aren't set up yet: ExileBuilder doesn't know where its releases are published.");
            return;
        }
        if (!updater.IsInstalled)
        {
            Report("This copy of ExileBuilder wasn't installed with Setup.exe, so it can't update itself.");
            return;
        }
        try
        {
            Report("Looking for a new version...");
            var update = await updater.CheckAsync();
            if (update is null)
            {
                Report($"ExileBuilder {Updater.CurrentVersion} is the newest version.");
                return;
            }
            var version = update.TargetFullRelease.Version.ToString();
            Report($"ExileBuilder {version} is available.");
            var answer = await Dialog.AskAsync($"ExileBuilder {version} is available",
                $"You have {Updater.CurrentVersion}. Download and install it now? ExileBuilder restarts when it's done" + (_dirty ? " (you'll be asked to save your build first)." : "."),
                null, ("later", "Later", false), ("update", "Update now", true));
            if (answer != "update") return;
            if (_dirty && !await ConfirmDiscardAsync("before updating")) return;
            await updater.DownloadAsync(update, percent => Avalonia.Threading.Dispatcher.UIThread.Post(() => SetStatus($"Downloading ExileBuilder {version}... {percent}%")));
            _closeConfirmed = true;
            updater.ApplyAndRestart(update);
        }
        catch (Exception ex)
        {
            Report("Couldn't check for updates: " + FirstLine(ex.Message));
        }
    }

    // ---- Calcs page -------------------------------------------------------------

    public async Task<CalcsPage?> GetCalcsAsync(int? group, string? mode, bool minion)
    {
        if (_engine is null || CurrentSummary is null) return null;
        await _engineLock.WaitAsync();
        try { return await _engine.GetCalcsAsync(group, mode, minion); }
        catch (EngineException ex) { SetStatus(FirstLine(EngineClient.StripColourCodes(ex.Message)), error: true); return null; }
        finally { _engineLock.Release(); }
    }

    public async Task ShowCalcsBreakdownAsync(CalcsSection section, CalcsSub sub, CalcsRow row, CalcsCell cell, bool minion)
    {
        if (_engine is null) return;
        await _engineLock.WaitAsync();
        try
        {
            var breakdown = await _engine.GetCalcsBreakdownAsync(section.Section, sub.Sub, row.Row, cell.Col, minion);
            BreakdownPanel.ShowOther($"{sub.Label}: {row.Label}", cell.Text, breakdown);
        }
        catch (EngineException ex) { SetStatus(FirstLine(ex.Message), error: true); }
        finally { _engineLock.Release(); }
    }

    // ---- Timeless jewel finder -------------------------------------------------

    public async Task<TimelessSearch?> TimelessOptionsAsync(int? jewelType, int? conqueror, int? socket)
    {
        if (_engine is null) return null;
        await _engineLock.WaitAsync();
        try { return await _engine.TimelessOptionsAsync(jewelType, conqueror, socket); }
        catch (EngineException ex) { SetStatus(FirstLine(EngineClient.StripColourCodes(ex.Message)), error: true); return null; }
        finally { _engineLock.Release(); }
    }

    public async Task<TimelessSearch?> TimelessSearchAsync(int jewelType, int conqueror, int socket, IReadOnlyList<TimelessWanted> stats, bool onlyAllocated)
    {
        if (_engine is null) return null;
        await _engineLock.WaitAsync();
        try { return await _engine.TimelessSearchAsync(jewelType, conqueror, socket, stats, onlyAllocated); }
        catch (EngineException ex) { SetStatus(FirstLine(EngineClient.StripColourCodes(ex.Message)), error: true); return null; }
        finally { _engineLock.Release(); }
    }

    public async Task TryItemAsync(string text, string label)
    {
        MainTabs.SelectedIndex = 2;
        await ItemsPanel.PreviewRawAsync(text, label, exact: true);
    }

    // ---- Node power -------------------------------------------------------------

    private readonly Avalonia.Threading.DispatcherTimer _powerTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private int _powerVersion;

    private async Task FillPowerStatsAsync()
    {
        if (await GetCraftBasesAsync() is { } bases) CharacterPanel.SetPowerStats(bases.SortStats);
    }

    /// <summary>Starts working out node power for the chosen stat (or hides it when off).</summary>
    private void RestartNodePower()
    {
        var version = ++_powerVersion;
        var stat = CharacterPanel.PowerStat;
        if (stat is null || _engine is null || CurrentSummary is null)
        {
            TreeView.SetPower(null);
            return;
        }
        _ = RunNodePowerAsync(version, stat);
    }

    private async Task RunNodePowerAsync(int version, string stat)
    {
        var first = true;
        while (true)
        {
            TreePower power;
            await _engineLock.WaitAsync();
            try
            {
                if (version != _powerVersion || _engine is null) return;
                power = await _engine.TreePowerAsync(stat.Length == 0 ? null : stat, first);
            }
            catch (EngineException ex)
            {
                SetStatus(FirstLine(ex.Message), error: true);
                return;
            }
            finally
            {
                _engineLock.Release();
            }
            first = false;
            if (version != _powerVersion) return;
            if (power.Done)
            {
                TreeView.SetPower(power);
                SetStatus($"Node power: {power.Label}. Point at a passive to see its value.");
                NodePowerReady = true;
                return;
            }
            SetStatus($"Working out node power... {power.Progress}%");
            await Task.Delay(15); // let other engine calls (hover previews) in between
        }
    }

    /// <summary>For the snapshot tool: true once node power has been shown.</summary>
    internal bool NodePowerReady { get; private set; }

    // ---- Compare with another build ------------------------------------------

    private string? _compareXml;

    public CompareBuild? Compared { get; private set; }
    public string? ComparedName { get; private set; }
    public string BuildsFolder => BuildsPanel.Folder;

    public async Task<string?> LoadCompareAsync(string input)
    {
        if (!await EnsureEngineAsync() || _engine is null) return "Path of Building's engine isn't running.";
        if (CurrentSummary is null) return "Open your own build first (for example import your character), then compare it.";
        string xml, name;
        try
        {
            (xml, name) = await BuildInput.ReadAsync(input);
        }
        catch (Exception ex) when (ex is FormatException or HttpRequestException or IOException or InvalidDataException or TaskCanceledException)
        {
            return "Couldn't read that build: " + FirstLine(ex.Message);
        }
        await _engineLock.WaitAsync();
        try
        {
            Compared = await _engine.CompareLoadAsync(xml);
            _compareXml = xml;
            ComparedName = string.IsNullOrWhiteSpace(name) ? "the original" : name;
            SetStatus($"Comparing with {ComparedName}");
            await LoadCompareTreeAsync();
            return null;
        }
        catch (EngineException ex)
        {
            return "PoB couldn't load that build: " + FirstLine(EngineClient.StripColourCodes(ex.Message));
        }
        finally
        {
            _engineLock.Release();
        }
    }

    public async Task<CompareReport?> CompareReportAsync(string stat)
    {
        if (_engine is null || _compareXml is null) return null;
        await _engineLock.WaitAsync();
        try { return await _engine.CompareReportAsync(_compareXml, stat); }
        catch (EngineException ex) { SetStatus(FirstLine(ex.Message), error: true); return null; }
        finally { _engineLock.Release(); }
    }

    public async Task ApplySuggestionAsync(CompareSuggestion s)
    {
        switch (s.Category)
        {
            case "Tree" when s.NodeId is { } node:
                await ApplyTreeChangeAsync(e => e.ToggleNodeAsync(node), $"Allocated {s.Name} (from the original build)");
                break;
            case "Item" when s.ItemText is { } text && s.Slot is { } slot:
                await EquipItemAsync(text, slot);
                break;
            case "Item" when s.ItemText is { } jewel:
                MainTabs.SelectedIndex = 2;
                await ItemsPanel.PreviewRawAsync(jewel, "From the original build");
                break;
            case "Support gem" when s.GemId is { } gem && s.Group is { } group:
                await AddGemAsync(group, gem);
                break;
            case "Config" when s.ConfigVar is { } var:
                object? value = s.ConfigClear == true ? null : s.ConfigValue.ValueKind switch
                {
                    System.Text.Json.JsonValueKind.True => true,
                    System.Text.Json.JsonValueKind.False => false,
                    System.Text.Json.JsonValueKind.Number => s.ConfigValue.GetDouble(),
                    System.Text.Json.JsonValueKind.String => s.ConfigValue.GetString(),
                    _ => null,
                };
                await SetConfigAsync(var, value);
                break;
        }
    }

    /// <summary>Shows the compared build's tree under yours on the Tree page.</summary>
    public void ShowTreeComparison()
    {
        UnderlayToggle.IsChecked = true;
        MainTabs.SelectedIndex = 1;
    }

    /// <summary>Gives the tree view the compared build's passives (it works out the differences itself).</summary>
    private async Task LoadCompareTreeAsync()
    {
        if (_engine is null || _compareXml is null) return;
        try
        {
            var diff = await _engine.CompareTreeDiffAsync(_compareXml);
            TreeView.SetCompareTree(diff.Theirs);
        }
        catch (EngineException)
        {
            TreeView.SetCompareTree(null);
        }
        UpdateCompareLegend();
    }

    private void UpdateCompareLegend()
    {
        CompareLegend.IsVisible = TreeView.HasCompareTree;
        CompareLegendName.Text = "vs " + (ComparedName ?? "the original");
        CompareCounts.Text = TreeView.ShowDifferences
            ? $"{TreeView.MissingCount} only they have · {TreeView.ExtraCount} only you have"
            : "";
    }

    private void HideTreeDifferences()
    {
        TreeView.SetCompareTree(null);
        UpdateCompareLegend();
    }

    public void ClearCompare()
    {
        _compareXml = null;
        Compared = null;
        ComparedName = null;
        HideTreeDifferences();
    }

    // ---- Sets, loadouts and notes --------------------------------------------

    private void ShowSets(BuildSets sets)
    {
        _sets = sets;
        CharacterPanel.TreeSets.Show(sets.Tree);
        _itemSets.Show(sets.Item);
        _skillSets.Show(sets.Skill);
        _configSets.Show(sets.Config);
        _showingLoadouts = true;
        try
        {
            // PoB lists a loadout for each tree whose item, skill and config sets match by name.
            LoadoutBar.IsVisible = sets.Loadouts.Count > 1;
            var items = sets.Loadouts.Select(l => new ComboBoxItem { Content = l.Name, Tag = l.Name }).ToList();
            LoadoutBox.ItemsSource = items;
            LoadoutBox.SelectedItem = items.FirstOrDefault(i => sets.Loadouts.Any(l => l.Active && l.Name == (string)i.Tag!));
        }
        finally
        {
            _showingLoadouts = false;
        }
    }

    private Task SwitchSetAsync(SetKind kind, int id)
    {
        var title = _sets?.Of(kind).List.FirstOrDefault(s => s.Id == id)?.Title ?? "set";
        return ApplySetChangeAsync(e => e.SetActiveSetAsync(kind, id), kind == SetKind.Tree, $"Switched to {SetLabel(kind)} {title}");
    }

    private static string SetLabel(SetKind kind) => kind switch
    {
        SetKind.Tree => "tree",
        SetKind.Item => "item set",
        SetKind.Skill => "skill set",
        _ => "config set",
    };

    /// <summary>Adds, copies, renames or deletes a set, asking for a name or confirmation first.</summary>
    internal async Task ManageSetAsync(SetKind kind, SetAction action, SetEntry? entry, string? presetTitle = null)
    {
        var label = SetLabel(kind);
        string? title = presetTitle;
        if (title is null && action is SetAction.New or SetAction.Copy or SetAction.Rename)
        {
            var initial = action switch
            {
                SetAction.New => kind == SetKind.Tree ? "New tree" : "New " + label,
                SetAction.Copy => (entry?.Title ?? "Default") + " (Copy)",
                _ => entry?.Title ?? "",
            };
            var heading = action switch
            {
                SetAction.New => $"New {label}",
                SetAction.Copy => $"Copy {label} \"{entry?.Title}\"",
                _ => $"Rename {label}",
            };
            var hint = kind == SetKind.Tree && action != SetAction.Rename
                ? "Tip: give matching tree, item, skill and config sets the same name and PoB makes them a loadout you can switch in one go."
                : "";
            var answer = await Dialog.AskAsync(heading, hint, initial, ("cancel", "Cancel", false), ("ok", action == SetAction.Rename ? "Rename" : "Create", true));
            if (answer != "ok") return;
            title = Dialog.InputText.Trim();
            if (title.Length == 0) return;
        }
        else if (presetTitle is null && action == SetAction.Delete)
        {
            var answer = await Dialog.AskAsync($"Delete {label}?",
                $"Delete \"{entry?.Title}\"?" + (kind == SetKind.Item ? " Its items stay in the build." : ""),
                null, ("cancel", "Cancel", false), ("delete", "Delete", true));
            if (answer != "delete") return;
        }
        var verb = action switch { SetAction.New => "Added", SetAction.Copy => "Copied", SetAction.Rename => "Renamed", _ => "Deleted" };
        await ApplySetChangeAsync(e => e.ManageSetAsync(kind, action, entry?.Id, action == SetAction.Delete ? null : title),
            kind == SetKind.Tree && action != SetAction.Rename, $"{verb} {label} {(action == SetAction.Delete ? entry?.Title : title ?? entry?.Title)}");
    }

    /// <summary>Switching or changing sets can change everything, so every tab is refreshed.</summary>
    internal async Task ApplySetChangeAsync(Func<EngineClient, Task<SetChange>> change, bool treeChanged, string description)
    {
        if (_engine is null || _currentTree is null) return;
        await _engineLock.WaitAsync();
        try
        {
            var result = await change(_engine);
            var state = await _engine.GetTreeStateAsync();
            if (state.TreeVersion != _currentTree.TreeVersion)
            {
                // A tree set on an older passive tree version.
                if (!_treeCache.TryGetValue(state.TreeVersion, out var tree))
                {
                    tree = await _engine.GetTreeDataAsync();
                    _treeCache[state.TreeVersion] = tree;
                }
                _currentTree = tree;
                ShowTreeArtWhenLoaded(state.TreeVersion);
            }
            _previewCache.Clear();
            TreeView.SetTree(_currentTree, state, refit: treeChanged);
            ShowPoints(state.Points);
            ShowStats(result.Summary);
            await RefreshBreakdownAsync(result.Summary);
            _itemUndo = (false, false);
            ItemsPanel.Show(await _engine.GetItemsAsync(), this);
            _skills = await _engine.GetSkillsAsync();
            SkillsPanel.Show(_skills, this);
            await RefreshConfigAsync();
            CharacterPanel.Show(await _engine.GetCharacterAsync());
            ShowSets(result.Sets);
            UpdateUndoButtons();
            SetDirty(true);
            SetStatus(description);
        }
        catch (EngineException ex)
        {
            if (_sets is not null) ShowSets(_sets);
            SetStatus(FirstLine(EngineClient.StripColourCodes(ex.Message)), error: true);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    internal BuildSets? CurrentSets => _sets;

    private async Task SaveNotesAsync(string text)
    {
        if (_engine is null) return;
        await _engineLock.WaitAsync();
        try
        {
            await _engine.SetNotesAsync(text);
            SetDirty(true);
        }
        catch (EngineException ex)
        {
            SetStatus(FirstLine(ex.Message), error: true);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    private Task? _artLoading;

    /// <summary>
    /// Shows the tree art once it's loaded, without holding up the build: the tree first
    /// appears with plain circles, and the art replaces them a moment later (once per tree version).
    /// </summary>
    private void ShowTreeArtWhenLoaded(string treeVersion)
    {
        if (!CharacterPanel.ShowArt || _game == Game.Poe2)
        {
            TreeView.SetArt(null);
            return;
        }
        if (_artCache.TryGetValue(treeVersion, out var cached))
        {
            TreeView.SetArt(cached);
            return;
        }
        TreeView.SetArt(null);
        _artLoading = LoadArtAsync();
        async Task LoadArtAsync()
        {
            TreeArt? data = null;
            await _engineLock.WaitAsync();
            try
            {
                if (_engine is not null && _currentTree?.TreeVersion == treeVersion && !_artCache.ContainsKey(treeVersion))
                {
                    data = await _engine.GetTreeArtAsync();
                }
            }
            catch (EngineException) { }
            finally { _engineLock.Release(); }
            if (data is null || _pobSource is null) return;
            if (data.Images.Count == 0)
            {
                // No pictures ExileBuilder can draw (PoE2's tree): keep the plain tree.
                _artCache[treeVersion] = null;
                TreeView.SetArt(null);
                return;
            }
            var art = await TreeArtSet.LoadAsync(data, _pobSource);
            _artCache[treeVersion] = art;
            if (_currentTree?.TreeVersion == treeVersion && CharacterPanel.ShowArt) TreeView.SetArt(art);
        }
    }

    /// <summary>Waits for tree art that's loading (used by the snapshot tool).</summary>
    public Task WhenTreeArtLoaded() => _artLoading ?? Task.CompletedTask;

    private void ShowTreeArt(bool show)
    {
        if (_currentTree is null) return;
        if (show) ShowTreeArtWhenLoaded(_currentTree.TreeVersion);
        else TreeView.SetArt(null);
    }

    /// <summary>
    /// Downloads a character's passive tree and items from pathofexile.com and imports them into
    /// a new build with PoB's own import code. Returns null when done, or a message to show.
    /// </summary>
    internal async Task<string?> ImportCharacterAsync(string account, PoeRealm realm, PoeCharacter character, PoeAccountClient client)
    {
        // Character import reads Path of Exile 1's character pages, so it runs on PoE1's engine.
        if (_game != Game.Poe1 && !await SwitchGameAsync(Game.Poe1)) return "Path of Building's engine didn't start.";
        if (!await EnsureEngineAsync() || _engine is null) return "Path of Building's engine isn't running.";
        if (_dirty && !await ConfirmDiscardAsync("before importing a character")) return "Import cancelled.";
        string passives, items;
        try
        {
            SetStatus($"Downloading {character.Name}'s passive tree...");
            passives = await client.GetPassiveTreeAsync(account, character.Name, realm);
            SetStatus($"Downloading {character.Name}'s items...");
            items = await client.GetItemsAsync(account, character.Name, realm);
        }
        catch (PoeImportException ex)
        {
            SetStatus($"Couldn't import {character.Name}: {FirstLine(ex.Message)}", error: true);
            return ex.Message;
        }
        await _engineLock.WaitAsync();
        try
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var summary = await _engine.ImportCharacterAsync(character.ListEntry, passives, items);
            await ShowBuildAsync(summary, null, character.Name, timer);
            MainTabs.SelectedIndex = 1;
            SetStatus($"Imported {character.Name} ({summary.Ascendancy ?? summary.ClassName}, level {summary.Level}, {character.League}) from pathofexile.com. Save it to keep it.");
            return null;
        }
        catch (EngineException ex)
        {
            var message = EngineClient.StripColourCodes(ex.Message);
            SetStatus($"Couldn't import {character.Name}: {FirstLine(message)}", error: true);
            return "Path of Building couldn't import this character: " + FirstLine(message);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    /// <summary>Starts a new build from scratch, as PoB's "New" does: level 1 Scion, empty tree.</summary>
    internal async Task NewBuildAsync()
    {
        if (_dirty && !await ConfirmDiscardAsync("before starting a new build")) return;
        // A new build is for the game chosen on the Builds page.
        if (BuildsPanel.Game != _game && !await SwitchGameAsync(BuildsPanel.Game)) return;
        if (!await EnsureEngineAsync() || _engine is null) return;
        await _engineLock.WaitAsync();
        try
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var summary = await _engine.NewBuildAsync();
            await ShowBuildAsync(summary, null, "New build", timer);
            MainTabs.SelectedIndex = 1;
            SetStatus(_game == Game.Poe2
                ? "New Path of Exile 2 build: pick a class and ascendancy above the tree, then click nodes to allocate them"
                : "New build: pick a class and ascendancy above the tree, then click nodes to allocate them");
        }
        catch (EngineException ex)
        {
            SetStatus($"Couldn't start a new build: {FirstLine(ex.Message)}", error: true);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    // ---- Tree editing ---------------------------------------------------------

    /// <summary>Undo and Redo act on the Items or Skills tab while it's showing, otherwise on the tree.</summary>
    private bool UndoTargetsSkills => MainTabs.SelectedIndex == 3;
    private bool UndoTargetsItems => MainTabs.SelectedIndex == 2;
    private bool UndoTargetsConfig => MainTabs.SelectedIndex == 4;
    private bool UndoTargetsNothing => MainTabs.SelectedIndex is 0 or 5 or 6 or 7 or 8; // Builds, Notes, Compare, Calcs, Settings

    private void UpdateUndoButtons()
    {
        if (UndoTargetsNothing)
        {
            UndoButton.IsEnabled = RedoButton.IsEnabled = false;
            return;
        }
        UndoButton.IsEnabled = UndoTargetsSkills ? _skills?.CanUndo == true : UndoTargetsItems ? _itemUndo.CanUndo
            : UndoTargetsConfig ? _config?.CanUndo == true : _treePoints?.CanUndo == true;
        RedoButton.IsEnabled = UndoTargetsSkills ? _skills?.CanRedo == true : UndoTargetsItems ? _itemUndo.CanRedo
            : UndoTargetsConfig ? _config?.CanRedo == true : _treePoints?.CanRedo == true;
        var what = UndoTargetsSkills ? "skill" : UndoTargetsItems ? "item" : UndoTargetsConfig ? "configuration" : "tree";
        Avalonia.Controls.ToolTip.SetTip(UndoButton, $"Undo the last {what} change (Ctrl+Z)");
        Avalonia.Controls.ToolTip.SetTip(RedoButton, $"Redo the last {what} change (Ctrl+Y)");
    }

    private Task UndoAsync() =>
        UndoTargetsSkills ? ApplySkillChangeAsync(e => e.UndoSkillsAsync(), "Undone")
        : UndoTargetsItems ? ApplyItemChangeAsync(e => e.UndoItemsAsync(), "Undone")
        : UndoTargetsConfig ? ApplyConfigChangeAsync(e => e.UndoConfigAsync(), "Undone")
        : ApplyTreeChangeAsync(e => e.UndoTreeAsync(), "Undone");

    private Task RedoAsync() =>
        UndoTargetsSkills ? ApplySkillChangeAsync(e => e.RedoSkillsAsync(), "Redone")
        : UndoTargetsItems ? ApplyItemChangeAsync(e => e.RedoItemsAsync(), "Redone")
        : UndoTargetsConfig ? ApplyConfigChangeAsync(e => e.RedoConfigAsync(), "Redone")
        : ApplyTreeChangeAsync(e => e.RedoTreeAsync(), "Redone");

    private void ShowPoints(TreePoints? points)
    {
        _treePoints = points;
        UpdateUndoButtons();
        if (points is null)
        {
            PointsText.Text = "";
            return;
        }
        var over = points.Used > points.Max || points.AscendancyUsed > points.AscendancyMax;
        PointsText.Text = $"Passive points {points.Used} / {points.Max}   Ascendancy {points.AscendancyUsed} / {points.AscendancyMax}";
        PointsText.Foreground = Palette.Brush(over ? Color.Parse("#E5736B") : Palette.TextQuiet);
    }

    /// <summary>Fetches what clicking the hovered node would do, shortly after the mouse settles on it.</summary>
    private async Task PreviewAsync(TreeNode? node)
    {
        if (node is null || _engine is null) return;
        if (_previewCache.TryGetValue(node.Id, out var cached))
        {
            TreeView.SetPreview(cached);
            return;
        }
        await Task.Delay(60);
        if (TreeView.HoveredNode != node) return;
        // Don't queue hover work behind a load or an edit; the next hover will try again.
        if (!await _engineLock.WaitAsync(0)) return;
        try
        {
            var preview = await _engine.PreviewNodeAsync(node.Id);
            _previewCache[node.Id] = preview;
            if (TreeView.HoveredNode == node) TreeView.SetPreview(preview);
        }
        catch (EngineException)
        {
            // A preview is a nicety; ignore failures.
        }
        finally
        {
            _engineLock.Release();
        }
    }

    private async Task ClickNodeAsync(TreeNode node)
    {
        if (_engine is null) return;
        NodePreview? preview = _previewCache.GetValueOrDefault(node.Id);
        if (preview is null)
        {
            await _engineLock.WaitAsync();
            try { preview = await _engine.PreviewNodeAsync(node.Id); }
            catch (EngineException ex) { SetStatus(FirstLine(ex.Message), error: true); return; }
            finally { _engineLock.Release(); }
        }
        if (!preview.Allocated && preview.MasteryOptions is { Count: > 0 } options)
        {
            ShowMasteryChooser(node, options);
            return;
        }
        if (!preview.Allocated && !preview.CanAllocate)
        {
            SetStatus(preview.Granted ? "That node is granted by an item." : $"{node.Name} can't be reached from your allocated passives.", error: !preview.Granted);
            return;
        }
        var verb = preview.Allocated ? "Removed" : "Allocated";
        await ApplyTreeChangeAsync(e => e.ToggleNodeAsync(node.Id), $"{verb} {node.Name}");
    }

    private void ShowMasteryChooser(TreeNode node, IReadOnlyList<MasteryOption> options)
    {
        MasteryTitle.Text = node.Name ?? "Mastery";
        MasteryOptionsPanel.Children.Clear();
        foreach (var option in options)
        {
            var button = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Avalonia.Thickness(12, 8),
                Content = new TextBlock { Text = option.Text, TextWrapping = TextWrapping.Wrap, FontSize = 13 },
            };
            button.Click += async (_, _) =>
            {
                MasteryChooser.IsVisible = false;
                await ApplyTreeChangeAsync(e => e.ToggleNodeAsync(node.Id, option.Id), $"Allocated {node.Name}");
            };
            MasteryOptionsPanel.Children.Add(button);
        }
        MasteryChooser.IsVisible = true;
    }

    /// <summary>Runs a tree change (allocate, remove, undo, redo) and refreshes everything that depends on it.</summary>
    public async Task ApplyTreeChangeAsync(Func<EngineClient, Task<TreeChange>> change, string description)
    {
        if (_engine is null || _currentTree is null) return;
        await _engineLock.WaitAsync();
        try
        {
            var result = await change(_engine);
            _previewCache.Clear();
            TreeView.SetTree(_currentTree, result.Tree, refit: false);
            ShowStats(result.Summary);
            ShowPoints(result.Tree.Points);
            await RefreshBreakdownAsync(result.Summary);
            ItemsPanel.Show(await _engine.GetItemsAsync(), this); // jewels follow their sockets
            CharacterPanel.Show(await _engine.GetCharacterAsync()); // Auto level, or an undone class change
            await RefreshConfigAsync();
            SetDirty(true);
            SetStatus(description);
        }
        catch (EngineException ex)
        {
            SetStatus(FirstLine(ex.Message), error: true);
        }
        finally
        {
            _engineLock.Release();
        }
        // Refresh the hovered node's preview for the new tree.
        if (TreeView.HoveredNode is { } hovered) await PreviewAsync(hovered);
    }

    // ---- Class, ascendancy and level ----------------------------------------

    /// <summary>
    /// Changes class as PoB does: straight away if the tree connects to the new class's
    /// start, otherwise after asking whether to reset the tree or connect a path to it.
    /// </summary>
    internal async Task ChangeClassAsync(int classId)
    {
        var applied = await ApplyCharacterChangeAsync(e => e.SetClassAsync(classId), "Class changed");
        if (applied is not { NeedsChoice: true } pending) return;
        var className = pending.ClassName ?? "that class";
        var choice = await Dialog.AskAsync("Change class",
            $"Your tree doesn't connect to the {className} starting point, so changing class will reset your passive tree.\n\n"
            + $"Connect path allocates the shortest path from your tree to the {className} start instead, keeping your tree.",
            null, ("cancel", "Cancel", false), ("reset", "Reset tree", false), ("connect", "Connect path", true));
        var mode = choice switch { "connect" => ClassChangeMode.Connect, "reset" => ClassChangeMode.Reset, _ => (ClassChangeMode?)null };
        if (mode is null)
        {
            CharacterPanel.Revert();
            return;
        }
        await ApplyCharacterChangeAsync(e => e.SetClassAsync(classId, mode.Value),
            mode == ClassChangeMode.Connect ? $"Changed class to {className}, connecting your tree" : $"Changed class to {className}; tree reset");
    }

    internal async Task<CharacterChange?> ApplyCharacterChangeAsync(Func<EngineClient, Task<CharacterChange>> change, string description)
    {
        if (_engine is null || _currentTree is null) return null;
        await _engineLock.WaitAsync();
        try
        {
            var result = await change(_engine);
            if (result.NeedsChoice || result.Summary is null || result.Tree is null) return result;
            _previewCache.Clear();
            TreeView.SetTree(_currentTree, result.Tree, refit: false);
            ShowStats(result.Summary);
            ShowPoints(result.Tree.Points);
            CharacterPanel.Show(result.Character);
            await RefreshBreakdownAsync(result.Summary);
            ItemsPanel.Show(await _engine.GetItemsAsync(), this);
            await RefreshConfigAsync();
            SetDirty(true);
            SetStatus(description);
            return result;
        }
        catch (EngineException ex)
        {
            CharacterPanel.Revert();
            SetStatus(FirstLine(EngineClient.StripColourCodes(ex.Message)), error: true);
            return null;
        }
        finally
        {
            _engineLock.Release();
        }
    }

    // ---- Skill editing ------------------------------------------------------

    public IReadOnlyList<GemListEntry> GemList => _gemList;

    public Task SetGemAsync(int group, int gem, int? level = null, int? quality = null, bool? enabled = null) =>
        ApplySkillChangeAsync(e => e.SetGemAsync(group, gem, level, quality, enabled), "Gem updated");

    public Task AddGemAsync(int group, string gemId) =>
        ApplySkillChangeAsync(e => e.AddGemAsync(group, gemId), $"Added {_gemList.FirstOrDefault(g => g.Id == gemId)?.Name ?? "gem"}");

    public Task RemoveGemAsync(int group, int gem) =>
        ApplySkillChangeAsync(e => e.RemoveGemAsync(group, gem), "Gem removed");

    public Task SetGroupAsync(int group, bool? enabled = null, bool? includeInFullDps = null) =>
        ApplySkillChangeAsync(e => e.SetGroupAsync(group, enabled, includeInFullDps), "Socket group updated");

    public Task AddGroupAsync() =>
        ApplySkillChangeAsync(e => e.AddGroupAsync(), "Added a socket group");

    public async Task RemoveGroupAsync(int group)
    {
        var label = _skills?.Groups.FirstOrDefault(g => g.Index == group)?.Label;
        var answer = await Dialog.AskAsync("Remove socket group?",
            $"Remove \"{(string.IsNullOrWhiteSpace(label) ? "this socket group" : label)}\" and its gems? You can undo this.",
            null, ("cancel", "Cancel", false), ("remove", "Remove", true));
        if (answer == "remove")
        {
            await ApplySkillChangeAsync(e => e.RemoveGroupAsync(group), "Socket group removed");
        }
    }

    /// <summary>Runs a skill change and refreshes the stats, breakdown and Skills tab.</summary>
    public async Task ApplySkillChangeAsync(Func<EngineClient, Task<SkillChange>> change, string description)
    {
        if (_engine is null) return;
        await _engineLock.WaitAsync();
        try
        {
            var result = await change(_engine);
            _skills = result.Skills;
            ShowStats(result.Summary);
            await RefreshBreakdownAsync(result.Summary);
            SkillsPanel.Show(result.Skills, this);
            await RefreshConfigAsync();
            UpdateUndoButtons();
            SetDirty(true);
            SetStatus(description);
        }
        catch (EngineException ex)
        {
            SetStatus(FirstLine(ex.Message), error: true);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    // ---- Item editing -------------------------------------------------------

    public async Task<ItemPreview?> PreviewItemAsync(string text, bool exact = false)
    {
        if (_engine is null) return null;
        await _engineLock.WaitAsync();
        try
        {
            var preview = await _engine.PreviewItemAsync(text, exact);
            SetStatus(preview.Slots.Count == 0
                ? $"{preview.Item.Name ?? "Item"} doesn't fit any slot this build can use."
                : $"{preview.Item.Name ?? "Item"}: compared in {preview.Slots.Count} slot{(preview.Slots.Count == 1 ? "" : "s")}.");
            return preview;
        }
        catch (EngineException ex)
        {
            SetStatus(FirstLine(ex.Message), error: true);
            return null;
        }
        finally
        {
            _engineLock.Release();
        }
    }

    public async Task EquipItemAsync(string text, string slot, bool exact = false)
    {
        await ApplyItemChangeAsync(e => e.EquipItemAsync(text, slot, exact), $"Equipped in {slot}");
        ItemsPanel.ClearPreview();
    }

    public async Task<ItemEditResult?> EditItemAsync(string text, IEnumerable<ItemEdit> ops)
    {
        if (_engine is null) return null;
        await _engineLock.WaitAsync();
        try { return await _engine.EditItemAsync(text, ops); }
        catch (EngineException ex) { SetStatus(FirstLine(EngineClient.StripColourCodes(ex.Message)), error: true); return null; }
        finally { _engineLock.Release(); }
    }

    public async Task<ItemEditOptions?> GetItemEditOptionsAsync(string text, string kind, string? source, string? skill)
    {
        if (_engine is null) return null;
        await _engineLock.WaitAsync();
        try { return await _engine.GetItemEditOptionsAsync(text, kind, source, skill); }
        catch (EngineException ex) { SetStatus(FirstLine(EngineClient.StripColourCodes(ex.Message)), error: true); return null; }
        finally { _engineLock.Release(); }
    }

    public async Task<ItemEditRanking?> RankItemEditsAsync(string text, string? slot, string stat, IEnumerable<ItemEdit> candidates)
    {
        if (_engine is null) return null;
        await _engineLock.WaitAsync();
        try { return await _engine.RankItemEditsAsync(text, slot, stat, candidates); }
        catch (EngineException ex) { SetStatus(FirstLine(ex.Message), error: true); return null; }
        finally { _engineLock.Release(); }
    }

    public Task EquipSavedItemAsync(int id, string slot) =>
        ApplyItemChangeAsync(e => e.EquipSavedItemAsync(id, slot), $"Equipped in {slot}");

    public Task UnequipItemAsync(string slot) =>
        ApplyItemChangeAsync(e => e.UnequipItemAsync(slot), $"Removed the item in {slot}");

    private UniqueDatabase? _uniqueDb;

    public async Task<UniqueDatabase?> GetUniqueDatabaseAsync()
    {
        if (_uniqueDb is not null || _engine is null) return _uniqueDb;
        await _engineLock.WaitAsync();
        try
        {
            _uniqueDb = await _engine.GetUniqueDatabaseAsync();
        }
        catch (EngineException ex)
        {
            SetStatus($"Couldn't load the unique database: {FirstLine(ex.Message)}", error: true);
        }
        finally
        {
            _engineLock.Release();
        }
        return _uniqueDb;
    }

    private CraftBases? _craftBases;

    public async Task<CraftBases?> GetCraftBasesAsync()
    {
        if (_craftBases is not null) return _craftBases;
        if (_engine is null) return null;
        await _engineLock.WaitAsync();
        try { return _craftBases = await _engine.GetCraftBasesAsync(); }
        catch (EngineException ex) { SetStatus(FirstLine(ex.Message), error: true); return null; }
        finally { _engineLock.Release(); }
    }

    public async Task<CraftResult?> CraftAsync(CraftRecipe recipe)
    {
        if (_engine is null) return null;
        await _engineLock.WaitAsync();
        try { return await _engine.CraftAsync(recipe); }
        catch (EngineException ex) { SetStatus(FirstLine(EngineClient.StripColourCodes(ex.Message)), error: true); return null; }
        finally { _engineLock.Release(); }
    }

    public async Task<CraftRanking?> RankCraftModsAsync(CraftRecipe recipe, string stat, IEnumerable<string> mods)
    {
        if (_engine is null) return null;
        await _engineLock.WaitAsync();
        try { return await _engine.RankCraftModsAsync(recipe, stat, mods); }
        catch (EngineException ex) { SetStatus(FirstLine(ex.Message), error: true); return null; }
        finally { _engineLock.Release(); }
    }

    public async Task<UniqueRanking?> RankUniquesAsync(IEnumerable<string> names, string stat)
    {
        if (_engine is null) return null;
        await _engineLock.WaitAsync();
        try
        {
            return await _engine.RankUniquesAsync(names, stat);
        }
        catch (EngineException ex)
        {
            SetStatus($"Couldn't rank uniques: {FirstLine(ex.Message)}", error: true);
            return null;
        }
        finally
        {
            _engineLock.Release();
        }
    }

    public async Task<string?> ReadClipboardTextAsync()
    {
        var clipboard = GetTopLevel(this)?.Clipboard;
        return clipboard is null ? null : await clipboard.TryGetTextAsync();
    }

    /// <summary>Runs an item change and refreshes the stats, breakdown and Items tab.</summary>
    public async Task ApplyItemChangeAsync(Func<EngineClient, Task<ItemChange>> change, string description)
    {
        if (_engine is null) return;
        await _engineLock.WaitAsync();
        try
        {
            var result = await change(_engine);
            _itemUndo = (result.CanUndo, result.CanRedo);
            ShowStats(result.Summary);
            await RefreshBreakdownAsync(result.Summary);
            ItemsPanel.Show(result.Items, this);
            // Items can grant skills, so the Skills tab may change too.
            _skills = await _engine.GetSkillsAsync();
            SkillsPanel.Show(_skills, this);
            // Jewels show on the tree, and items can change passive points.
            if (_currentTree is not null)
            {
                var tree = await _engine.GetTreeStateAsync();
                TreeView.SetTree(_currentTree, tree, refit: false);
                ShowPoints(tree.Points);
            }
            await RefreshConfigAsync();
            UpdateUndoButtons();
            SetDirty(true);
            SetStatus(description);
        }
        catch (EngineException ex)
        {
            SetStatus(FirstLine(ex.Message), error: true);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    // ---- Configuration ------------------------------------------------------

    /// <summary>Reloads the configuration options (which ones are relevant can change with skills, items and the tree). Call inside the engine lock.</summary>
    private async Task RefreshConfigAsync()
    {
        if (_engine is null) return;
        _config = await _engine.GetConfigAsync();
        ConfigPanel.Show(_config, this);
    }

    public Task SetConfigAsync(string var, object? value) =>
        ApplyConfigChangeAsync(e => e.SetConfigAsync(var, value), "Configuration updated");

    public async Task ApplyConfigChangeAsync(Func<EngineClient, Task<ConfigChange>> change, string description)
    {
        if (_engine is null) return;
        await _engineLock.WaitAsync();
        try
        {
            var result = await change(_engine);
            _config = result.Config;
            ShowStats(result.Summary);
            await RefreshBreakdownAsync(result.Summary);
            ConfigPanel.Show(result.Config, this);
            UpdateUndoButtons();
            SetDirty(true);
            SetStatus(description);
        }
        catch (EngineException ex)
        {
            SetStatus(FirstLine(ex.Message), error: true);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    // ---- Saving -------------------------------------------------------------

    private void SetDirty(bool dirty)
    {
        _dirty = dirty;
        if (dirty) ComparePanel.BuildChanged();
        if (dirty) CalcsPanel.BuildChanged();
        Title = _buildName.Length == 0 ? "ExileBuilder" : $"{_buildName}{(dirty ? " *" : "")} - ExileBuilder";
        UpdateHeader();
    }

    /// <summary>A name for a build that isn't saved yet, like "Slayer Static Strike".</summary>
    private static string SuggestName(BuildSummary summary)
    {
        var who = summary.Ascendancy ?? summary.ClassName ?? "New";
        var skill = summary.MainSkill?.Split(" of ")[0];
        return BuildLibrary.SafeFileName(skill is null ? $"{who} build" : $"{who} {skill}");
    }

    /// <summary>Saves to the open file, or asks for a name if the build hasn't been saved yet.</summary>
    public async Task<bool> SaveAsync()
    {
        if (_currentFile is null) return await SaveAsAsync();
        return await SaveToAsync(_currentFile);
    }

    public async Task<bool> SaveAsAsync()
    {
        if (_engine is null) return false;
        // A build is saved with its game's builds, where that game's Path of Building finds it.
        var folder = BuildsFolderFor(_game);
        var answer = await Dialog.AskAsync("Save build",
            _game == Game.Poe2 ? $"Saved to your Path of Exile 2 builds folder:\n{folder}" : $"Saved to your PoB builds folder:\n{folder}",
            _buildName, ("cancel", "Cancel", false), ("save", "Save", true));
        if (answer != "save") return false;
        var name = BuildLibrary.SafeFileName(Dialog.InputText);
        var path = Path.Combine(folder, name + ".xml");
        if (File.Exists(path) && !string.Equals(path, _currentFile, StringComparison.OrdinalIgnoreCase))
        {
            var overwrite = await Dialog.AskAsync("Replace existing build?",
                $"A build called \"{name}\" already exists. Replace it with this one?",
                null, ("cancel", "Cancel", false), ("replace", "Replace", true));
            if (overwrite != "replace") return false;
        }
        _buildName = name;
        return await SaveToAsync(path);
    }

    internal async Task<bool> SaveToAsync(string path)
    {
        if (_engine is null) return false;
        await _engineLock.WaitAsync();
        try
        {
            var xml = await _engine.ExportXmlAsync();
            BuildLibrary.Save(path, xml);
            _currentFile = path;
            _buildName = Path.GetFileNameWithoutExtension(path);
            SetDirty(false);
            BuildsPanel.ShowGame(_game);
            BuildsPanel.Refresh(BuildsFolderFor(_game));
            BuildsPanel.SetCurrent(path);
            SetStatus($"Saved {path}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EngineException)
        {
            SetStatus($"Couldn't save the build: {FirstLine(ex.Message)}", error: true);
            return false;
        }
        finally
        {
            _engineLock.Release();
        }
    }

    /// <summary>Asks what to do with unsaved changes. Returns true if it's fine to continue.</summary>
    private async Task<bool> ConfirmDiscardAsync(string when)
    {
        var answer = await Dialog.AskAsync("Save your changes?",
            $"\"{_buildName}\" has changes that aren't saved. Save them {when}?",
            null, ("cancel", "Cancel", false), ("discard", "Don't save", false), ("save", "Save", true));
        return answer switch
        {
            "save" => await SaveAsync(),
            "discard" => true,
            _ => false,
        };
    }

    private async Task CopyBuildCodeAsync()
    {
        if (_engine is null) return;
        await _engineLock.WaitAsync();
        try
        {
            var code = await _engine.ExportCodeAsync();
            var clipboard = GetTopLevel(this)?.Clipboard;
            if (clipboard is null)
            {
                SetStatus("Couldn't reach the clipboard.", error: true);
                return;
            }
            await clipboard.SetTextAsync(code);
            SetStatus($"Build code copied ({code.Length:N0} characters). Paste it into PoB's Import/Export tab or pobb.in.");
        }
        catch (EngineException ex)
        {
            SetStatus($"Couldn't export the build: {FirstLine(ex.Message)}", error: true);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    private void ShowEmptySidebar()
    {
        StatsPanel.Children.Clear();
        StatsPanel.Children.Add(new TextBlock
        {
            Text = "Build stats appear here.",
            Foreground = Palette.Brush(Palette.TextQuiet),
            Margin = new Avalonia.Thickness(0, 4),
        });
    }

    /// <summary>Makes a socket group the main skill and refreshes the stats and skills.</summary>
    public Task SetMainSkillAsync(int group) => SetMainSkillAsync(group, null, null, null);

    /// <summary>
    /// Makes a socket group the main skill and sets which of its skills is counted, its part and
    /// its stages (null leaves each as it is), then refreshes the stats and skills.
    /// </summary>
    public async Task SetMainSkillAsync(int group, int? skill, int? part, int? stages)
    {
        if (_engine is null) return;
        await _engineLock.WaitAsync();
        try
        {
            var summary = await _engine.SetMainSkillAsync(group, skill, part, stages);
            ShowStats(summary);
            await RefreshBreakdownAsync(summary);
            _skills = await _engine.GetSkillsAsync();
            SkillsPanel.Show(_skills, this);
            UpdateUndoButtons();
            SetDirty(true);
            SetStatus($"Main skill: {summary.MainSkill ?? "none"}");
        }
        catch (EngineException ex)
        {
            SetStatus($"Couldn't change the main skill: {FirstLine(ex.Message)}", error: true);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    /// <summary>The stats currently shown in the sidebar.</summary>
    public BuildSummary? CurrentSummary { get; private set; }

    private void ShowStats(BuildSummary summary)
    {
        // Node power depends on the whole build: redo it shortly after any change.
        if (CharacterPanel.PowerStat is not null)
        {
            _powerVersion++;
            _powerTimer.Stop();
            _powerTimer.Start();
        }
        CurrentSummary = summary;
        _selectedRow = null;
        BuildSidebar(summary);
        UpdateHeader(summary);
    }

    private static readonly HashSet<string> HeadlineStats =
        ["CombinedDPS", "FullDPS", "TotalEHP", "Life", "EnergyShield", "TotalDPS", "TotalDot"];

    private Border? _selectedRow;

    private Control StatRowControl(StatRow stat)
    {
        var headline = HeadlineStats.Contains(stat.Stat);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var label = new TextBlock
        {
            Text = stat.Label ?? stat.Stat,
            Foreground = Palette.Brush(headline ? Palette.Text : Palette.TextQuiet),
            FontWeight = headline ? FontWeight.SemiBold : FontWeight.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Avalonia.Thickness(0, 0, 8, 0),
        };
        var value = new TextBlock
        {
            Text = stat.Display,
            Foreground = Palette.Brush(headline ? Palette.Accent : Palette.Text),
            FontWeight = headline ? FontWeight.SemiBold : FontWeight.Normal,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        Grid.SetColumn(value, 1);
        grid.Children.Add(label);
        grid.Children.Add(value);

        var row = new Border
        {
            Child = grid,
            Padding = new Avalonia.Thickness(6, 2),
            Margin = new Avalonia.Thickness(-6, 0),
            CornerRadius = new Avalonia.CornerRadius(4),
            Background = Brushes.Transparent,
        };
        if (stat.CanBreakDown)
        {
            row.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            Avalonia.Controls.ToolTip.SetTip(row, "Click to see how PoB calculates this");
            row.PointerEntered += (_, _) => { if (row != _selectedRow) row.Background = Palette.Brush(Color.Parse("#1D232B")); };
            row.PointerExited += (_, _) => { if (row != _selectedRow) row.Background = Brushes.Transparent; };
            row.PointerPressed += async (_, _) => await ShowBreakdownAsync(stat, row);
            if (BreakdownPanel.Current is { } current && current.Stat == stat.Stat && current.Actor == stat.Actor)
            {
                Select(row);
            }
        }
        return row;
    }

    private void Select(Border? row)
    {
        if (_selectedRow is not null) _selectedRow.Background = Brushes.Transparent;
        _selectedRow = row;
        if (row is not null) row.Background = Palette.Brush(Palette.AccentSoft);
    }

    /// <summary>Shows PoB's breakdown of a sidebar stat; clicking the same stat again closes it.</summary>
    public async Task ShowBreakdownAsync(StatRow stat, Border? row = null)
    {
        if (_engine is null) return;
        if (row is not null && row == _selectedRow && BreakdownPanel.IsVisible)
        {
            BreakdownPanel.Hide();
            return;
        }
        await _engineLock.WaitAsync();
        try
        {
            var breakdown = await _engine.GetBreakdownAsync(stat.Stat, stat.Actor);
            BreakdownPanel.Show(stat, breakdown);
            Select(row);
        }
        catch (EngineException ex)
        {
            SetStatus($"Couldn't get that breakdown: {FirstLine(ex.Message)}", error: true);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    /// <summary>After the build changes, refresh an open breakdown (or close it if the stat is gone).</summary>
    private async Task RefreshBreakdownAsync(BuildSummary summary)
    {
        if (BreakdownPanel.Current is not { } current || _engine is null) return;
        var stat = summary.Stats.FirstOrDefault(s => s.Stat == current.Stat && s.Actor == current.Actor && s.CanBreakDown);
        if (stat is null)
        {
            BreakdownPanel.Hide();
            return;
        }
        BreakdownPanel.Show(stat, await _engine.GetBreakdownAsync(stat.Stat, stat.Actor));
    }

    private void SetStatus(string text, bool error = false)
    {
        void Apply()
        {
            StatusText.Text = text;
            StatusText.Foreground = Palette.Brush(error ? Color.Parse("#E5736B") : Palette.TextQuiet);
        }
        if (Dispatcher.UIThread.CheckAccess()) Apply();
        else Dispatcher.UIThread.Post(Apply);
    }

    private static string FirstLine(string text) =>
        EngineClient.StripColourCodes(text).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => l != "Error:") ?? text;
}
