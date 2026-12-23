using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ExileBuilder.Engine;

/// <summary>
/// Starts a LuaJIT engine host process running PoB's engine and talks to it
/// with one JSON request per line over stdin/stdout.
/// </summary>
public sealed class EngineClient : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        // Send non-ASCII characters (item names, notes) as raw UTF-8.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new LenientDictionaryConverter() },
    };

    private readonly Process _process;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly TaskCompletionSource<EngineInfo> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private int _nextId;

    /// <summary>Raised for each line PoB writes to its log (stderr).</summary>
    public event Action<string>? Log;

    public EngineInfo Info { get; private set; } = new(null, null, null);

    private EngineClient(Process process) => _process = process;

    public static async Task<EngineClient> StartAsync(EngineOptions options, CancellationToken cancellationToken = default)
    {
        var hostArgs = options.ToHostArguments();
        var start = new ProcessStartInfo
        {
            FileName = options.ResolveHostExecutable(),
            WorkingDirectory = Path.Combine(hostArgs.PobDirectory, "src"),
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in hostArgs.ToCommandLine())
        {
            start.ArgumentList.Add(arg);
        }

        var process = Process.Start(start) ?? throw new EngineException("The engine host process didn't start.");
        var client = new EngineClient(process);
        client.StartReading();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.StartupTimeout);
        try
        {
            client.Info = await client._ready.Task.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await client.DisposeAsync();
            throw new EngineException($"The engine didn't start within {options.StartupTimeout.TotalSeconds:0} seconds.");
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
        return client;
    }

    public Task<BuildSummary> NewBuildAsync(CancellationToken ct = default) =>
        CallAsync<BuildSummary>("build.new", null, ct);

    /// <summary>
    /// Imports a character into a new build with PoB's own Import tab code, from the three
    /// public-profile downloads (see <see cref="PoeAccountClient"/>).
    /// </summary>
    public Task<BuildSummary> ImportCharacterAsync(string listEntry, string passives, string items, CancellationToken ct = default) =>
        CallAsync<BuildSummary>("build.importCharacter", new { listEntry, passives, items }, ct);

    public Task<BuildSummary> LoadBuildXmlAsync(string xml, string? name = null, CancellationToken ct = default) =>
        CallAsync<BuildSummary>("build.loadXml", new { xml, name }, ct);

    public Task<BuildSummary> LoadBuildCodeAsync(string code, string? name = null, CancellationToken ct = default) =>
        LoadBuildXmlAsync(BuildCode.Decode(code), name, ct);

    public Task<BuildSummary> GetStatsAsync(CancellationToken ct = default) =>
        CallAsync<BuildSummary>("build.stats", null, ct);

    /// <summary>Raw values from PoB's main output table; all numeric values if <paramref name="keys"/> is null.</summary>
    public Task<Dictionary<string, JsonElement>> GetOutputAsync(IEnumerable<string>? keys = null, CancellationToken ct = default) =>
        CallAsync<Dictionary<string, JsonElement>>("build.output", keys is null ? null : new { keys = keys.ToArray() }, ct);

    /// <summary>The passive tree layout for the current build's tree version.</summary>
    public Task<TreeData> GetTreeDataAsync(CancellationToken ct = default) =>
        CallAsync<TreeData>("tree.data", null, ct);

    /// <summary>The current build's allocated passive nodes.</summary>
    public Task<TreeState> GetTreeStateAsync(CancellationToken ct = default) =>
        CallAsync<TreeState>("tree.state", null, ct);

    /// <summary>The current build's equipped items.</summary>
    public Task<BuildItems> GetItemsAsync(CancellationToken ct = default) =>
        CallAsync<BuildItems>("build.items", null, ct);

    /// <summary>The current build's socket groups and gems.</summary>
    public Task<BuildSkills> GetSkillsAsync(CancellationToken ct = default) =>
        CallAsync<BuildSkills>("build.skills", null, ct);

    /// <summary>Makes a socket group (1-based, as in <see cref="SkillGroup.Index"/>) the main skill and returns the new stats.</summary>
    public Task<BuildSummary> SetMainSkillAsync(int group, CancellationToken ct = default) =>
        CallAsync<BuildSummary>("build.setMainSkill", new { group }, ct);

    /// <summary>
    /// Makes a socket group the main skill and picks which of its skills is shown (1-based, e.g.
    /// Blight or Vaal Blight), the skill's part and its stage count. Null leaves a setting as it is.
    /// </summary>
    public Task<BuildSummary> SetMainSkillAsync(int group, int? skill, int? part, int? stages, CancellationToken ct = default) =>
        CallAsync<BuildSummary>("build.setMainSkill", new { group, skill, part, stages }, ct);

    /// <summary>PoB's breakdown of one sidebar stat (<see cref="StatRow.Stat"/>) for the player or minion.</summary>
    public Task<StatBreakdown> GetBreakdownAsync(string stat, string? actor = null, CancellationToken ct = default) =>
        CallAsync<StatBreakdown>("build.breakdown", new { stat, actor }, ct);

    /// <summary>What clicking a node would do (path and stat changes), as PoB's tooltip shows it.</summary>
    public Task<NodePreview> PreviewNodeAsync(int node, CancellationToken ct = default) =>
        CallAsync<NodePreview>("tree.preview", new { node }, ct);

    /// <summary>Allocates a node (with PoB's path to it), or removes it and its dependents. Masteries need an effect id.</summary>
    public Task<TreeChange> ToggleNodeAsync(int node, int? effect = null, CancellationToken ct = default) =>
        CallAsync<TreeChange>("tree.toggle", new { node, effect }, ct);

    /// <summary>The build's level, class and ascendancies, and the choices available.</summary>
    public Task<CharacterInfo> GetCharacterAsync(CancellationToken ct = default) =>
        CallAsync<CharacterInfo>("build.character", null, ct);

    /// <summary>Changes class the way PoB's class dropdown does (see <see cref="ClassChangeMode"/>).</summary>
    public Task<CharacterChange> SetClassAsync(int classId, ClassChangeMode mode = ClassChangeMode.IfConnected, CancellationToken ct = default) =>
        CallAsync<CharacterChange>("build.setClass", new
        {
            classId,
            mode = mode switch { ClassChangeMode.Reset => "reset", ClassChangeMode.Connect => "connect", _ => null },
        }, ct);

    /// <summary>Changes the ascendancy, or with secondary the Bloodline (secondary ascendancy). 0 is none.</summary>
    public Task<CharacterChange> SetAscendancyAsync(int ascendClassId, bool secondary = false, CancellationToken ct = default) =>
        CallAsync<CharacterChange>("build.setAscendancy", new { ascendClassId, secondary }, ct);

    /// <summary>Sets a manual level (1 to 100), or with null lets PoB estimate it from the points used.</summary>
    public Task<CharacterChange> SetLevelAsync(int? level, CancellationToken ct = default) =>
        CallAsync<CharacterChange>("build.setLevel", level is null ? new { auto = true } : (object)new { level }, ct);

    /// <summary>PoB's pictures for the open build's tree version (see <see cref="TreeArt"/>).</summary>
    public Task<TreeArt> GetTreeArtAsync(CancellationToken ct = default) =>
        CallAsync<TreeArt>("tree.art", null, ct);

    /// <summary>PoB's unique item database (about 1,300 items; load it once and keep it).</summary>
    public Task<UniqueDatabase> GetUniqueDatabaseAsync(CancellationToken ct = default) =>
        CallAsync<UniqueDatabase>("items.uniqueDB", null, ct);

    /// <summary>Ranks uniques on a stat for the current build, as PoB's item database sorts.</summary>
    public Task<UniqueRanking> RankUniquesAsync(IEnumerable<string> names, string stat, CancellationToken ct = default) =>
        CallAsync<UniqueRanking>("items.rankUniques", new { names = names.ToArray(), stat }, ct);

    /// <summary>
    /// Works on PoB's node power for about <paramref name="budgetMs"/> ms (start: begin again with this stat;
    /// stat null for PoB's offence/defence score). Call again until Done.
    /// </summary>
    public Task<TreePower> TreePowerAsync(string? stat, bool start, int budgetMs = 300, CancellationToken ct = default) =>
        CallAsync<TreePower>("tree.power", new { stat = stat ?? "", start, budget = budgetMs }, ct);

    /// <summary>PoB's Timeless jewel finder choices (1-based indexes; null keeps the current choice).</summary>
    public Task<TimelessSearch> TimelessOptionsAsync(int? jewelType, int? conqueror, int? socket, CancellationToken ct = default) =>
        CallAsync<TimelessSearch>("timeless.options", new { jewelType, conqueror, socket }, ct);

    /// <summary>Searches seeds for the wanted stats, as PoB's Timeless jewel finder.</summary>
    public Task<TimelessSearch> TimelessSearchAsync(int jewelType, int conqueror, int socket, IEnumerable<TimelessWanted> stats, bool onlyAllocated, int limit = 100, CancellationToken ct = default) =>
        CallAsync<TimelessSearch>("timeless.search", new { jewelType, conqueror, socket, stats = stats.ToArray(), onlyAllocated, limit }, ct);

    /// <summary>PoB's Calcs tab for a socket group and calculation mode (null keeps the current choice).</summary>
    public Task<CalcsPage> GetCalcsAsync(int? group, string? mode, bool minion, CancellationToken ct = default) =>
        CallAsync<CalcsPage>("calcs.sections", new { group, mode, minion }, ct);

    /// <summary>How PoB calculates one value on the Calcs page.</summary>
    public Task<StatBreakdown> GetCalcsBreakdownAsync(int section, int sub, int row, int col, bool minion, CancellationToken ct = default) =>
        CallAsync<StatBreakdown>("calcs.breakdown", new { section, sub, row, col, minion }, ct);

    /// <summary>The item slots a trade search can be made for.</summary>
    public Task<TradeSlots> GetTradeSlotsAsync(CancellationToken ct = default) =>
        CallAsync<TradeSlots>("trade.slots", null, ct);

    /// <summary>Builds PoB's weighted trade search for a slot (and the trade site link that opens it).</summary>
    public Task<TradeQuery> BuildTradeQueryAsync(TradeOptions options, CancellationToken ct = default) =>
        CallAsync<TradeQuery>("trade.query", options, ct);

    /// <summary>The bases, influences and sort stats for crafting a rare.</summary>
    public Task<CraftBases> GetCraftBasesAsync(CancellationToken ct = default) =>
        CallAsync<CraftBases>("craft.bases", null, ct);

    /// <summary>Crafts the recipe's item and lists the affixes that can roll on it.</summary>
    public Task<CraftResult> CraftAsync(CraftRecipe recipe, CancellationToken ct = default) =>
        CallAsync<CraftResult>("craft.mods", recipe, ct);

    /// <summary>What adding each of the mods (ids) to the crafted item would change on a stat.</summary>
    public Task<CraftRanking> RankCraftModsAsync(CraftRecipe recipe, string stat, IEnumerable<string> mods, CancellationToken ct = default) =>
        CallAsync<CraftRanking>("craft.rank", new
        {
            @base = recipe.Base, itemLevel = recipe.ItemLevel, quality = recipe.Quality, title = recipe.Title,
            influences = recipe.Influences, prefixes = recipe.Prefixes, suffixes = recipe.Suffixes,
            clusterSkill = recipe.ClusterSkill, clusterNodeCount = recipe.ClusterNodeCount,
            stat, mods = mods.ToArray(),
        }, ct);

    /// <summary>Loads another build to compare with (its XML), returning its summary.</summary>
    public Task<CompareBuild> CompareLoadAsync(string xml, CancellationToken ct = default) =>
        CallAsync<CompareBuild>("compare.load", new { xml }, ct);

    public Task<CompareTreeDiff> CompareTreeDiffAsync(string xml, CancellationToken ct = default) =>
        CallAsync<CompareTreeDiff>("compare.treeDiff", new { xml }, ct);

    /// <summary>PoB's power report against the other build, ranked by a stat.</summary>
    public Task<CompareReport> CompareReportAsync(string xml, string stat, CancellationToken ct = default) =>
        CallAsync<CompareReport>("compare.report", new { xml, stat }, ct);

    private static string KindName(SetKind kind) => kind.ToString().ToLowerInvariant();

    /// <summary>The build's trees, item, skill and config sets, and loadouts.</summary>
    public Task<BuildSets> GetSetsAsync(CancellationToken ct = default) =>
        CallAsync<BuildSets>("build.sets", null, ct);

    public Task<SetChange> SetActiveSetAsync(SetKind kind, int id, CancellationToken ct = default) =>
        CallAsync<SetChange>("build.setActiveSet", new { kind = KindName(kind), id }, ct);

    public Task<SetChange> SetLoadoutAsync(string name, CancellationToken ct = default) =>
        CallAsync<SetChange>("build.setLoadout", new { name }, ct);

    /// <summary>Adds, copies, renames or deletes a set. New and copied sets become active.</summary>
    public Task<SetChange> ManageSetAsync(SetKind kind, SetAction action, int? id = null, string? title = null, CancellationToken ct = default) =>
        CallAsync<SetChange>("build.manageSet", new { kind = KindName(kind), action = action.ToString().ToLowerInvariant(), id, title }, ct);

    /// <summary>The build's notes, with PoB's colour codes (^1 to ^9, ^xRRGGBB).</summary>
    public Task<BuildNotes> GetNotesAsync(CancellationToken ct = default) =>
        CallAsync<BuildNotes>("build.notes", null, ct);

    public Task<BuildNotes> SetNotesAsync(string text, CancellationToken ct = default) =>
        CallAsync<BuildNotes>("build.setNotes", new { text }, ct);

    public Task<TreeChange> UndoTreeAsync(CancellationToken ct = default) =>
        CallAsync<TreeChange>("tree.undo", null, ct);

    public Task<TreeChange> RedoTreeAsync(CancellationToken ct = default) =>
        CallAsync<TreeChange>("tree.redo", null, ct);

    /// <summary>Every gem PoB knows, sorted by name.</summary>
    public Task<List<GemListEntry>> GetGemListAsync(CancellationToken ct = default) =>
        CallAsync<List<GemListEntry>>("skills.gemList", null, ct);

    /// <summary>Changes a gem (group and gem are 1-based). Null leaves that property as it is.</summary>
    public Task<SkillChange> SetGemAsync(int group, int gem, int? level = null, int? quality = null, bool? enabled = null, CancellationToken ct = default) =>
        CallAsync<SkillChange>("skills.setGem", new { group, gem, level, quality, enabled }, ct);

    public Task<SkillChange> AddGemAsync(int group, string gemId, CancellationToken ct = default) =>
        CallAsync<SkillChange>("skills.addGem", new { group, gemId }, ct);

    public Task<SkillChange> RemoveGemAsync(int group, int gem, CancellationToken ct = default) =>
        CallAsync<SkillChange>("skills.removeGem", new { group, gem }, ct);

    public Task<SkillChange> SetGroupAsync(int group, bool? enabled = null, bool? includeInFullDps = null, string? label = null, CancellationToken ct = default) =>
        CallAsync<SkillChange>("skills.setGroup", new { group, enabled, includeInFullDps, label }, ct);

    public Task<SkillChange> AddGroupAsync(CancellationToken ct = default) =>
        CallAsync<SkillChange>("skills.addGroup", null, ct);

    public Task<SkillChange> RemoveGroupAsync(int group, CancellationToken ct = default) =>
        CallAsync<SkillChange>("skills.removeGroup", new { group }, ct);

    public Task<SkillChange> UndoSkillsAsync(CancellationToken ct = default) =>
        CallAsync<SkillChange>("skills.undo", null, ct);

    public Task<SkillChange> RedoSkillsAsync(CancellationToken ct = default) =>
        CallAsync<SkillChange>("skills.redo", null, ct);

    /// <summary>Parses pasted item text and works out what equipping it would do in each slot it fits.</summary>
    /// <remarks>Exact: take the item as it is (no copying of the equipped item's anoint or Eldritch implicits, as a paste does).</remarks>
    public Task<ItemPreview> PreviewItemAsync(string text, bool exact = false, CancellationToken ct = default) =>
        CallAsync<ItemPreview>("items.preview", new { text, exact }, ct);

    public Task<ItemChange> EquipItemAsync(string text, string slot, bool exact = false, CancellationToken ct = default) =>
        CallAsync<ItemChange>("items.equip", new { text, slot, exact }, ct);

    /// <summary>Puts an item already saved in the build (by its id) into a slot.</summary>
    public Task<ItemChange> EquipSavedItemAsync(int id, string slot, CancellationToken ct = default) =>
        CallAsync<ItemChange>("items.equip", new { id, slot }, ct);

    /// <summary>Applies edits (anoint, enchant, corrupt, add or remove modifiers...) to an item's text.</summary>
    public Task<ItemEditResult> EditItemAsync(string text, IEnumerable<ItemEdit> ops, CancellationToken ct = default) =>
        CallAsync<ItemEditResult>("items.edit", new { text, ops = ops.ToArray() }, ct);

    /// <summary>The choices for one kind of edit: anoint, enchant, corrupt or addMod (with a source).</summary>
    public Task<ItemEditOptions> GetItemEditOptionsAsync(string text, string kind, string? source = null, string? skill = null, CancellationToken ct = default) =>
        CallAsync<ItemEditOptions>("items.editOptions", new { text, kind, source, skill }, ct);

    /// <summary>What each candidate edit would change on a stat, with the item in the slot.</summary>
    public Task<ItemEditRanking> RankItemEditsAsync(string text, string? slot, string stat, IEnumerable<ItemEdit> candidates, CancellationToken ct = default) =>
        CallAsync<ItemEditRanking>("items.editRank", new { text, slot, stat, candidates = candidates.ToArray() }, ct);

    public Task<ItemChange> UnequipItemAsync(string slot, CancellationToken ct = default) =>
        CallAsync<ItemChange>("items.unequip", new { slot }, ct);

    public Task<ItemChange> UndoItemsAsync(CancellationToken ct = default) =>
        CallAsync<ItemChange>("items.undo", null, ct);

    public Task<ItemChange> RedoItemsAsync(CancellationToken ct = default) =>
        CallAsync<ItemChange>("items.redo", null, ct);

    /// <summary>PoB's configuration options relevant to the current build.</summary>
    public Task<ConfigState> GetConfigAsync(CancellationToken ct = default) =>
        CallAsync<ConfigState>("config.list", null, ct);

    /// <summary>Sets a configuration option: a bool, a number (null to clear) or a list value.</summary>
    public Task<ConfigChange> SetConfigAsync(string var, object? value, CancellationToken ct = default) =>
        CallAsync<ConfigChange>("config.set", new { var, value }, ct);

    public Task<ConfigChange> UndoConfigAsync(CancellationToken ct = default) =>
        CallAsync<ConfigChange>("config.undo", null, ct);

    public Task<ConfigChange> RedoConfigAsync(CancellationToken ct = default) =>
        CallAsync<ConfigChange>("config.redo", null, ct);

    /// <summary>The current build as a PoB build code.</summary>
    public async Task<string> ExportCodeAsync(CancellationToken ct = default) =>
        BuildCode.Encode(await ExportXmlAsync(ct));

    public async Task<string> ExportXmlAsync(CancellationToken ct = default) =>
        (await CallAsync<JsonObject>("build.exportXml", null, ct))["xml"]!.GetValue<string>();

    public async Task<T> CallAsync<T>(string method, object? parameters, CancellationToken ct = default)
    {
        var result = await CallRawAsync(method, parameters, ct);
        try
        {
            return result.Deserialize<T>(JsonOptions) ?? throw new EngineException($"Engine returned no result for {method}.");
        }
        catch (JsonException ex)
        {
            // An answer ExileBuilder can't read is reported like any other engine error, never a crash.
            throw new EngineException($"ExileBuilder couldn't read the engine's answer to {method}: {ex.Message}", ex);
        }
    }

    public async Task<JsonElement> CallRawAsync(string method, object? parameters, CancellationToken ct = default)
    {
        if (_process.HasExited)
        {
            throw new EngineException("The engine has stopped.");
        }
        var id = Interlocked.Increment(ref _nextId);
        var pending = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = pending;

        var line = JsonSerializer.Serialize(new { id, method, @params = parameters }, JsonOptions);
        await _writeLock.WaitAsync(ct);
        try
        {
            await _process.StandardInput.WriteAsync(line + "\n");
            await _process.StandardInput.FlushAsync(ct);
        }
        finally
        {
            _writeLock.Release();
        }

        using (ct.Register(() => pending.TrySetCanceled(ct)))
        {
            try
            {
                return await pending.Task;
            }
            finally
            {
                _pending.TryRemove(id, out _);
            }
        }
    }

    private void StartReading()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                while (await _process.StandardOutput.ReadLineAsync() is { } line)
                {
                    HandleLine(line);
                }
            }
            catch (Exception ex)
            {
                Log?.Invoke($"Engine output error: {ex.Message}");
            }
            FailAll(new EngineException("The engine stopped unexpectedly. Check the engine log for details."));
        });

        _ = Task.Run(async () =>
        {
            while (await _process.StandardError.ReadLineAsync() is { } line)
            {
                Log?.Invoke(line);
            }
        });
    }

    private void HandleLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;

        if (root.TryGetProperty("event", out var evt))
        {
            switch (evt.GetString())
            {
                case "ready":
                    _ready.TrySetResult(root.GetProperty("result").Deserialize<EngineInfo>(JsonOptions)!);
                    break;
                case "fatal":
                    _ready.TrySetException(new EngineException("PoB failed to start: " + ErrorText(root)));
                    break;
            }
            return;
        }

        if (!root.TryGetProperty("id", out var idElement) || idElement.ValueKind != JsonValueKind.Number)
        {
            Log?.Invoke("Engine: " + ErrorText(root));
            return;
        }
        if (!_pending.TryGetValue(idElement.GetInt32(), out var pending))
        {
            return;
        }
        if (root.TryGetProperty("error", out _))
        {
            pending.TrySetException(new EngineException(ErrorText(root)));
        }
        else
        {
            pending.TrySetResult(root.GetProperty("result").Clone());
        }
    }

    private static string ErrorText(JsonElement root) =>
        root.TryGetProperty("error", out var error) && error.TryGetProperty("message", out var message)
            ? StripColourCodes(message.GetString() ?? "")
            : root.GetRawText();

    /// <summary>Removes PoB's ^1 / ^xRRGGBB colour codes from a message.</summary>
    public static string StripColourCodes(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"\^(x[0-9A-Fa-f]{6}|[0-9])", "");

    private void FailAll(Exception ex)
    {
        _ready.TrySetException(ex);
        foreach (var pending in _pending.Values)
        {
            pending.TrySetException(ex);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    await CallRawAsync("shutdown", null, cts.Token);
                    await _process.WaitForExitAsync(cts.Token);
                }
                catch
                {
                    // Fall through to kill.
                }
            }
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Process already gone.
        }
        _process.Dispose();
        _writeLock.Dispose();
    }
}
