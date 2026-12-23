using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using ExileBuilder.App;

// Renders the ExileBuilder window offscreen to a PNG, for checking the UI without a screen.
//   ExileBuilder.Snapshot <build code | link | file> <out.png> [--search text] [--whole] [--zoom f] [--hover x,y] [--size WxH]
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: ExileBuilder.Snapshot <build> <out.png> [--search text] [--whole] [--zoom factor] [--hover x,y] [--size WxH]");
    return 1;
}
string input = args[0], output = args[1];
string? search = null, hover = null, sizeArg = null, tab = null, breakdown = null;
int mainSkill = 0;
var showChooser = false;
var clickNodes = new List<int>();
int hoverNode = 0;
string? savePath = null;
var skillOps = new List<string>();
var showDialog = false;
var engineDownload = false;
var whole = false;
double zoom = 0;
for (var i = 2; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--search": search = args[++i]; break;
        case "--whole": whole = true; break;
        case "--zoom": zoom = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
        case "--hover": hover = args[++i]; break;
        case "--size": sizeArg = args[++i]; break;
        case "--tab": tab = args[++i]; break;
        case "--breakdown": breakdown = args[++i]; break;
        case "--main-skill": mainSkill = int.Parse(args[++i]); break;
        case "--click-node": clickNodes.Add(int.Parse(args[++i])); break;
        case "--hover-node": hoverNode = int.Parse(args[++i]); break;
        case "--hover-sweep": skillOps.Add("hoversweep:" + args[++i]); break;   // number of moves
        case "--skill-choice": skillOps.Add("skillchoice:" + args[++i]); break; // group,skill,part,stages (0 = leave)
        case "--builds-game": skillOps.Add("buildsgame:" + args[++i]); break;  // 1 or 2: the Builds page's game
        case "--show-chooser": showChooser = true; break;                   // show the start screen (Path of Exile 1 or 2)
        case "--zoom-node": skillOps.Add("zoomnode:" + args[++i]); break;      // id,steps: zoom in around a node
        case "--save": savePath = args[++i]; break;
        case "--set-gem": skillOps.Add("set:" + args[++i]); break;
        case "--add-gem": skillOps.Add("add:" + args[++i]); break;
        case "--add-group": skillOps.Add("group:"); break;
        case "--paste-item": skillOps.Add("paste:" + args[++i]); break;
        case "--equip-item": skillOps.Add("equip:" + args[++i]); break;
        case "--set-config": skillOps.Add("config:" + args[++i]); break;
        case "--scroll-items": skillOps.Add("scrollitems:"); break;
        case "--class": skillOps.Add("class:" + args[++i]); break;            // id or id,connect|reset
        case "--compare": skillOps.Add("compare:" + args[++i]); break;          // build file or code
        case "--compare-apply": skillOps.Add("compareapply:" + args[++i]); break; // category: Tree, Item, Support gem, Config
        case "--compare-scroll": skillOps.Add("comparescroll:" + args[++i]); break;
        case "--compare-tree": skillOps.Add("comparetree:"); break;
        case "--compare-tree-diff": skillOps.Add("comparetree:diff"); break;
        case "--fast-pan": skillOps.Add("fastpan:" + args[++i]); break;       // dx,dy: a quick drag, captured before redrawing
        case "--power": skillOps.Add("power:" + args[++i]); break;            // stat, or "offdef"
        case "--edit": skillOps.Add("edit:" + args[++i]); break;              // slot;kind;stat;pick
        case "--timeless": skillOps.Add("timeless:" + args[++i]); break;      // jewelType;word,word
        case "--trade": skillOps.Add("trade:" + args[++i]); break;            // slot
        case "--craft": skillOps.Add("craft:" + args[++i]); break;            // base;stat;Prefix=text;Suffix=text...
        case "--uniques": skillOps.Add("uniques:" + args[++i]); break;        // slot,stat,search,pick
        case "--set-op": skillOps.Add("setop:" + args[++i]); break;          // kind,action,id|active,title
        case "--loadout": skillOps.Add("loadout:" + args[++i]); break;
        case "--notes": skillOps.Add("notes:" + args[++i]); break;
        case "--import-find": skillOps.Add("importfind:" + args[++i]); break;  // account name
        case "--import": skillOps.Add("import:" + args[++i]); break;           // character name
        case "--class-dialog": skillOps.Add("classdialog:" + args[++i]); break;
        case "--ascend": skillOps.Add("ascend:" + args[++i]); break;          // id, or s<id> for a Bloodline
        case "--level": skillOps.Add("level:" + args[++i]); break;            // number or auto
        case "--show-save-dialog": showDialog = true; break;
        case "--engine-download": engineDownload = true; break;
    }
}

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

var exitCode = 0;
var done = new CancellationTokenSource();
Dispatcher.UIThread.Post(async () =>
{
    try
    {
        var size = (sizeArg ?? "1440x900").Split('x').Select(double.Parse).ToArray();
        var window = new MainWindow { Width = size[0], Height = size[1], AskGameAtStart = showChooser };
        window.Show();
        if (engineDownload)
        {
            _ = Task.Run(async () =>
            {
                for (var i = 0; i < 100; i++)
                {
                    await Task.Delay(200);
                    var shown = await Dispatcher.UIThread.InvokeAsync(() => window.EngineSetupPanel.IsVisible);
                    if (shown)
                    {
                        Console.WriteLine("  first-run overlay shown; downloading");
                        await Dispatcher.UIThread.InvokeAsync(() => window.EngineSetupPanel.DownloadForTestAsync());
                        return;
                    }
                }
            });
        }
        if (showChooser)
        {
            // Picture the start screen, then pick the game given as the build argument ("poe1"/"poe2").
            await Pump(1200);
            window.CaptureRenderedFrame()?.Save(output.Replace(".png", "-chooser.png"));
            window.ChooseGameForTest(input == "poe2" ? ExileBuilder.Engine.Game.Poe2 : ExileBuilder.Engine.Game.Poe1);
            input = "none";
        }
        await window.WhenEngineReady();
        if (input == "new") await window.NewBuildAsync();
        else if (input != "none") await window.LoadAsync(input);
        var artTimer = System.Diagnostics.Stopwatch.StartNew();
        await window.WhenTreeArtLoaded();
        if (!args.Contains("--no-art-wait")) Console.WriteLine($"Tree art ready {artTimer.ElapsedMilliseconds} ms after the build ({(window.TreeView.HasArt ? "shown" : "not shown")})");
        if (args.Contains("--plain-tree")) window.CharacterPanel.SetShowArt(false);
        if (search is not null) window.SearchBox.Text = search;
        if (mainSkill > 0) await window.SetMainSkillAsync(mainSkill);
        if (breakdown is not null && window.CurrentSummary?.Stats.FirstOrDefault(s => s.Stat == breakdown) is { } stat)
        {
            await window.ShowBreakdownAsync(stat);
        }
        if (tab is not null) window.MainTabs.SelectedIndex = tab switch { "builds" => 0, "items" => 2, "skills" => 3, "config" => 4, "notes" => 5, "compare" => 6, "calcs" => 7, "settings" => 8, _ => 1 };
        if (whole) window.TreeView.FitWholeTree();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        async Task Pump(int ms)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < until) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); await Task.Delay(20); }
        }
        Point WindowPointOf(int id) =>
            window.TreeView.TranslatePoint(window.TreeView.ScreenPointOf(id) ?? default, window) ?? default;
        foreach (var id in clickNodes)
        {
            var p = WindowPointOf(id);
            window.MouseMove(p);
            await Pump(250);
            window.MouseDown(p, Avalonia.Input.MouseButton.Left);
            window.MouseUp(p, Avalonia.Input.MouseButton.Left);
            await Pump(900);
            Console.WriteLine($"Clicked node {id}: {window.StatusText.Text} | {window.PointsText.Text}");
        }
        foreach (var op in skillOps)
        {
            var parts = op.Split(':', 2);
            var a = parts[1].Split(',');
            switch (parts[0])
            {
                case "set": await window.SetGemAsync(int.Parse(a[0]), int.Parse(a[1]), level: int.Parse(a[2])); break;
                case "add":
                    var gem = window.GemList.First(g => g.Name == a[1]);
                    await window.AddGemAsync(int.Parse(a[0]), gem.Id);
                    break;
                case "group": await window.AddGroupAsync(); break;
                case "paste":
                    window.ItemsPanel.SetPasteText(File.ReadAllText(parts[1]));
                    await window.ItemsPanel.RunPreviewAsync();
                    break;
                case "scrollitems":
                    window.MainTabs.SelectedIndex = 2;
                    await Pump(300);
                    Console.WriteLine($"Items view: viewport {window.ItemsPanel.Viewport}, extent {window.ItemsPanel.Extent}, bounds {window.ItemsPanel.Bounds}");
                    window.ItemsPanel.Offset = new Vector(0, 100000);
                    await Pump(300);
                    Console.WriteLine($"After scrolling to the end: offset {window.ItemsPanel.Offset}");
                    window.MainTabs.SelectedIndex = 3;
                    await Pump(300);
                    Console.WriteLine($"Skills view: viewport {window.SkillsPanel.Viewport}, extent {window.SkillsPanel.Extent}");
                    window.MainTabs.SelectedIndex = 2;
                    await Pump(200);
                    break;
                case "config":
                    var kv = parts[1].Split('=', 2);
                    object? cv = kv[1] switch { "true" => true, "false" => false, var v when double.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out var d) => d, var v => v };
                    await window.SetConfigAsync(kv[0], cv);
                    break;
                case "class":
                    if (a.Length == 1) await window.ChangeClassAsync(int.Parse(a[0]));
                    else await window.ApplyCharacterChangeAsync(e => e.SetClassAsync(int.Parse(a[0]),
                        a[1] == "connect" ? ExileBuilder.Engine.ClassChangeMode.Connect : ExileBuilder.Engine.ClassChangeMode.Reset), "Class changed");
                    break;
                case "compare":
                    window.MainTabs.SelectedIndex = 6;
                    await Pump(300);
                    await window.ComparePanel.LoadForTestAsync(parts[1]);
                    await Pump(300);
                    foreach (var line in window.ComparePanel.ShownSuggestions.Take(8)) Console.WriteLine($"    {line}");
                    break;
                case "compareapply":
                    await window.ComparePanel.ApplyFirstAsync(parts[1]);
                    await Pump(500);
                    foreach (var line in window.ComparePanel.ShownSuggestions.Take(4)) Console.WriteLine($"    after: {line}");
                    break;
                case "comparescroll":
                    window.ComparePanel.Offset = new Avalonia.Vector(0, double.Parse(parts[1]));
                    await Pump(300);
                    break;
                case "comparetree":
                    window.ShowTreeComparison();
                    if (parts[1] == "diff") window.DiffToggle.IsChecked = true;
                    await Pump(500);
                    break;
                case "hoversweep":
                {
                    // Moves the pointer across the tree in small steps, like a user, and reports
                    // anything that would show as a flicker: tree redraws and slow frames.
                    window.MainTabs.SelectedIndex = 1;
                    await Pump(800);
                    var b = window.TreeView.Bounds;
                    var rebuilds = 0; var last = window.TreeView.LastCacheRebuild; var slow = 0; double worst = 0;
                    var hoverChanges = 0; ExileBuilder.Engine.TreeNode? lastHover = null;
                    var steps = int.Parse(parts[1]);
                    for (var step = 0; step < steps; step++)
                    {
                        var t = step / (double)steps;
                        var at = window.TreeView.TranslatePoint(new Point(b.Width * (0.1 + 0.8 * t), b.Height * (0.3 + 0.4 * Math.Sin(t * 20))), window) ?? default;
                        var (ms0, c0) = window.TreeView.RenderStats;
                        window.MouseMove(at);
                        Dispatcher.UIThread.RunJobs();
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        await Task.Delay(16);
                        Dispatcher.UIThread.RunJobs();
                        var (ms1, c1) = window.TreeView.RenderStats;
                        if (c1 > c0) { var per = (ms1 - ms0) / (c1 - c0); worst = Math.Max(worst, per); if (per > 30) slow++; }
                        if (window.TreeView.LastCacheRebuild != last) { rebuilds++; last = window.TreeView.LastCacheRebuild; }
                        if (window.TreeView.HoveredNode != lastHover) { hoverChanges++; lastHover = window.TreeView.HoveredNode; }
                    }
                    Console.WriteLine($"  sweep: {steps} moves, {hoverChanges} hover changes, {rebuilds} tree redraws, {slow} slow frames, worst {worst:F1} ms");
                    break;
                }
                case "skillchoice":
                {
                    var v = parts[1].Split(',').Select(int.Parse).ToArray();
                    int? Opt(int i) => i < v.Length && v[i] > 0 ? v[i] : null;
                    await window.SetMainSkillAsync(v[0], Opt(1), Opt(2), Opt(3));
                    await Pump(500);
                    break;
                }
                case "buildsgame":
                {
                    window.BuildsPanel.ShowGame(parts[1] == "2" ? ExileBuilder.Engine.Game.Poe2 : ExileBuilder.Engine.Game.Poe1);
                    window.MainTabs.SelectedIndex = 0;
                    await Pump(400);
                    break;
                }
                case "zoomnode":
                {
                    var z = parts[1].Split(',');
                    window.MainTabs.SelectedIndex = 1;
                    await Pump(800);
                    {
                        // Drag the node to the middle of the tree first.
                        var b = window.TreeView.Bounds;
                        var centre = window.TreeView.TranslatePoint(new Point(b.Width / 2, b.Height / 2), window) ?? default;
                        var nodeAt = window.TreeView.TranslatePoint(window.TreeView.ScreenPointOf(int.Parse(z[0])) ?? default, window) ?? default;
                        var d = centre - nodeAt;
                        window.MouseDown(centre, Avalonia.Input.MouseButton.Left);
                        for (var step = 1; step <= 6; step++) window.MouseMove(centre + d * step / 6);
                        window.MouseUp(centre + d, Avalonia.Input.MouseButton.Left);
                        await Pump(400);
                    }
                    for (var step = 0; step < int.Parse(z[1]); step++)
                    {
                        var at = window.TreeView.TranslatePoint(window.TreeView.ScreenPointOf(int.Parse(z[0])) ?? default, window) ?? default;
                        window.MouseWheel(at, new Vector(0, 1));
                        await Pump(150);
                    }
                    window.MouseMove(new Point(2, 2));
                    await Pump(800);
                    break;
                }
                case "fastpan":
                {
                    var d = parts[1].Split(',').Select(double.Parse).ToArray();
                    var b = window.TreeView.Bounds;
                    var from = window.TreeView.TranslatePoint(new Point(b.Width / 2, b.Height / 2), window) ?? default;
                    window.MouseDown(from, Avalonia.Input.MouseButton.Left);
                    for (var step = 1; step <= 6; step++) window.MouseMove(from + new Vector(d[0] * step / 6, d[1] * step / 6));
                    window.MouseUp(from + new Vector(d[0], d[1]), Avalonia.Input.MouseButton.Left);
                    Dispatcher.UIThread.RunJobs();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    break;
                }
                case "power":
                {
                    window.MainTabs.SelectedIndex = 1;
                    await Pump(1500);
                    window.CharacterPanel.ChoosePowerForTest(parts[1] == "offdef" ? "" : parts[1]);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    for (var wait = 0; wait < 1200 && !window.NodePowerReady; wait++) await Pump(100);
                    Console.WriteLine($"  node power ready={window.NodePowerReady} after {sw.Elapsed.TotalSeconds:0.0} s");
                    await Pump(800);
                    break;
                }
                case "edit":
                {
                    var c = parts[1].Split(';');
                    window.MainTabs.SelectedIndex = 2;
                    await Pump(500);
                    if (window.ItemsPanel.Items?.Slots.FirstOrDefault(x => x.Slot == c[0]) is { } equipped)
                    {
                        window.ItemsPanel.EditEquipped(equipped);
                        for (var wait = 0; wait < 50; wait++) await Pump(100);
                        await window.ItemsPanel.Editor.ChooseForTestAsync(c[1], c.Length > 2 ? c[2] : null, c.Length > 3 ? c[3] : null);
                        await Pump(1500);
                        Console.WriteLine($"  editor: {window.ItemsPanel.Editor.StatusText}");
                    }
                    else Console.WriteLine("  no item in " + c[0]);
                    break;
                }
                case "timeless":
                {
                    var c = parts[1].Split(';');
                    window.MainTabs.SelectedIndex = 1;
                    await Pump(800);
                    window.TimelessFinder.IsVisible = true;
                    await window.TimelessFinder.OpenAsync(window);
                    await window.TimelessFinder.SearchForTestAsync(int.Parse(c[0]), c[1].Split(','));
                    await Pump(800);
                    Console.WriteLine($"  timeless: {window.TimelessFinder.StatusText}");
                    break;
                }
                case "trade":
                {
                    window.MainTabs.SelectedIndex = 2;
                    await Pump(400);
                    await window.ItemsPanel.ShowTradeAsync();
                    await window.ItemsPanel.Trade.BuildForTestAsync(parts[1]);
                    await Pump(600);
                    Console.WriteLine($"  trade: {window.ItemsPanel.Trade.StatusText}");
                    break;
                }
                case "craft":
                {
                    var c = parts[1].Split(';');
                    window.MainTabs.SelectedIndex = 2;
                    await window.ItemsPanel.ShowCrafterAsync();
                    await Pump(500);
                    await window.ItemsPanel.Crafter.ChooseBaseForTestAsync(c[0]);
                    await Pump(300);
                    if (c.Length > 1 && c[1].Length > 0) await window.ItemsPanel.Crafter.SortForTestAsync(c[1]);
                    foreach (var pick in c.Skip(2))
                    {
                        var pv = pick.Split('=', 2);
                        await window.ItemsPanel.Crafter.PickForTestAsync(pv[0], pv[1]);
                        await Pump(200);
                    }
                    await Pump(800);
                    break;
                }
                case "uniques":
                {
                    var u = parts[1].Split(',', 4);
                    window.MainTabs.SelectedIndex = 2;
                    await window.ItemsPanel.ShowUniquesAsync();
                    await window.ItemsPanel.Uniques.SetFiltersAsync(u[0], u.Length > 1 && u[1].Length > 0 ? u[1] : null, u.Length > 2 ? u[2] : "");
                    await Pump(300);
                    for (var wait = 0; wait < 100 && window.ItemsPanel.Uniques.IsBusy; wait++) await Pump(100);
                    Console.WriteLine($"  uniques: {window.ItemsPanel.Uniques.StatusText}");
                    foreach (var row in window.ItemsPanel.Uniques.ShownRows.Take(6)) Console.WriteLine($"    {row}");
                    if (u.Length > 3 && int.TryParse(u[3], out var pick))
                    {
                        window.ItemsPanel.Uniques.PickRow(pick);
                        await Pump(1500);
                    }
                    break;
                }
                case "setop":
                {
                    var bits4 = parts[1].Split(',', 4);
                    var kind = Enum.Parse<ExileBuilder.Engine.SetKind>(bits4[0], true);
                    var action = Enum.Parse<ExileBuilder.Engine.SetAction>(bits4[1], true);
                    var group = window.CurrentSets!.Of(kind);
                    var entry = bits4.Length > 2 && bits4[2].Length > 0
                        ? group.List.First(e => e.Id == (bits4[2] == "active" ? group.Active : int.Parse(bits4[2])))
                        : null;
                    if (action == ExileBuilder.Engine.SetAction.Copy && bits4.Length < 4) throw new ArgumentException("copy needs a title");
                    var title = bits4.Length > 3 ? bits4[3] : action == ExileBuilder.Engine.SetAction.Delete ? "" : null;
                    if (action == ExileBuilder.Engine.SetAction.New && title is null) title = "New";
                    await window.ManageSetAsync(kind, action, entry, title);
                    var sets = window.CurrentSets!;
                    Console.WriteLine($"  sets: tree {sets.Tree.Active}/{string.Join("|", sets.Tree.List.Select(x => x.Title))}  items {sets.Item.Active}/{string.Join("|", sets.Item.List.Select(x => x.Title))}  skills {string.Join("|", sets.Skill.List.Select(x => x.Title))}  config {string.Join("|", sets.Config.List.Select(x => x.Title))}  loadouts {string.Join("|", sets.Loadouts.Select(l => l.Name + (l.Active ? "*" : "")))}");
                    break;
                }
                case "loadout":
                    await window.ApplySetChangeAsync(e => e.SetLoadoutAsync(parts[1]), true, "Loadout " + parts[1]);
                    break;
                case "notes":
                    window.NotesPanel.Show(parts[1].Replace("\\n", "\n"));
                    break;
                case "importfind":
                    window.ImportPanel.Open();
                    await window.ImportPanel.FindAsync(parts[1]);
                    Console.WriteLine($"Import window: {window.ImportPanel.StatusText}");
                    break;
                case "import":
                    await window.ImportPanel.ImportByNameAsync(parts[1]);
                    await window.WhenTreeArtLoaded();
                    Console.WriteLine($"Import window open: {window.ImportPanel.IsVisible} {window.ImportPanel.StatusText}");
                    break;
                case "classdialog":
                    _ = window.ChangeClassAsync(int.Parse(a[0]));
                    await Pump(800);
                    break;
                case "ascend":
                    var secondary = a[0].StartsWith('s');
                    var ascId = int.Parse(a[0].TrimStart('s'));
                    await window.ApplyCharacterChangeAsync(e => e.SetAscendancyAsync(ascId, secondary), "Ascendancy changed");
                    break;
                case "level":
                    int? lv = a[0] == "auto" ? null : int.Parse(a[0]);
                    await window.ApplyCharacterChangeAsync(e => e.SetLevelAsync(lv), "Level changed");
                    break;
                case "equip":
                    var bits = parts[1].Split(',', 2);
                    await window.EquipItemAsync(File.ReadAllText(bits[1]), bits[0]);
                    break;
            }
            Console.WriteLine($"{op}: {window.StatusText.Text} | DPS {window.CurrentSummary?.Stats.FirstOrDefault(x => x.Stat is "CombinedDPS" or "TotalDPS")?.Display} | Life {window.CurrentSummary?.Stats.FirstOrDefault(x => x.Stat == "Life")?.Display} | {window.PointsText.Text}");
        }
        if (savePath is not null)
        {
            var ok = await window.SaveToAsync(savePath);
            Console.WriteLine($"Saved build: {ok} | title: {window.Title} | {window.StatusText.Text}");
        }
        if (showDialog)
        {
            _ = window.SaveAsAsync();
            await Pump(200);
        }
        if (hoverNode != 0)
        {
            var p = WindowPointOf(hoverNode);
            window.MouseMove(p + new Vector(1, 0));
            await Pump(600);
        }
        if (zoom != 0)
        {
            var bounds = window.TreeView.Bounds;
            window.MouseWheel(new Point(bounds.Width / 2, bounds.Height / 2 + 60), new Vector(0, zoom));
            await Pump(400); // let the view settle so the tree is redrawn sharply
        }
        if (hover is not null)
        {
            var xy = hover.Split(',').Select(double.Parse).ToArray();
            window.MouseMove(new Point(xy[0], xy[1]));
        }
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        if (args.Contains("--measure"))
        {
            var times = Enumerable.Range(0, 5).Select(_ => window.TreeView.MeasureRedraw().TotalMilliseconds).ToList();
            Console.WriteLine($"Full tree redraw: {string.Join(", ", times.Select(t => t.ToString("0")))} ms");
            // Simulate a drag: 30 pointer moves; each frame only moves the cached image.
            var b = window.TreeView.Bounds;
            var start = new Point(b.Width / 2, b.Height / 2 + 60);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var before = window.TreeView.LastCacheRebuild;
            var statsBefore = window.TreeView.RenderStats;
            window.MouseDown(start, Avalonia.Input.MouseButton.Left);
            for (var i = 1; i <= 30; i++)
            {
                window.MouseMove(start + new Vector(i * 8, i * 4));
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            }
            var statsAfter = window.TreeView.RenderStats;
            Console.WriteLine($"Tree Render calls during drag: {statsAfter.Calls - statsBefore.Calls}, avg {(statsAfter.TotalMs - statsBefore.TotalMs) / Math.Max(1, statsAfter.Calls - statsBefore.Calls):0.00} ms (recording draw commands)");
            window.MouseUp(start + new Vector(240, 120), Avalonia.Input.MouseButton.Left);
            Console.WriteLine($"30 drag frames: {sw.ElapsedMilliseconds} ms total ({sw.ElapsedMilliseconds / 30.0:0.0} ms per frame), redraws during drag: {(window.TreeView.LastCacheRebuild != before ? "yes" : "none")}");
        }
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered.");
        frame.Save(output);
        Console.WriteLine($"Saved {output}  status: {window.StatusText.Text}");
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex);
        exitCode = 1;
    }
    finally
    {
        done.Cancel();
    }
});
Dispatcher.UIThread.MainLoop(done.Token);
return exitCode;
