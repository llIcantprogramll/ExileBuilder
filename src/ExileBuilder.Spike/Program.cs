using ExileBuilder.Engine;

// ExileBuilder Phase 0 spike: load a build through PoB's engine and print its stats.
//
//   ExileBuilder.Spike <build code | pobb.in or pastebin link | build.xml | file with a code>
//   ExileBuilder.Spike --regression        check PoB's own regression builds
//   ExileBuilder.Spike --log ...           also print PoB's log lines
//   ExileBuilder.Spike --poe2 ...          use Path of Building for Path of Exile 2 (and tests/builds-poe2)

if (EngineHostArguments.TryParse(args, out var hostArgs))
{
    return LuaHost.Run(hostArgs!);
}

var showLog = args.Contains("--log");
var game = args.Contains("--poe2") ? Game.Poe2 : Game.Poe1;
var rest = args.Where(a => a is not "--log" and not "--poe2").ToArray();

if (rest.Length == 0 || rest[0] is "-h" or "--help")
{
    Console.WriteLine("""
        ExileBuilder spike: load a Path of Exile build through Path of Building's engine.

        Usage:
          ExileBuilder.Spike <build code | pobb.in link | pastebin link | build.xml | file.txt>
          ExileBuilder.Spike --regression     check PoB's own regression builds
          ExileBuilder.Spike --log ...        also show PoB's log output
          ExileBuilder.Spike --poe2 ...       Path of Exile 2: PoB for PoE2's engine and tests/builds-poe2

        Tip: wrap build codes and paths in quotes.
        """);
    return rest.Length == 0 ? 1 : 0;
}

EngineOptions options;
try
{
    options = EngineOptions.Locate(null, game);
}
catch (EngineException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

var started = System.Diagnostics.Stopwatch.StartNew();
EngineClient startedEngine;
try
{
    startedEngine = await EngineClient.StartAsync(options);
}
catch (EngineException ex)
{
    Console.Error.WriteLine(EngineClient.StripColourCodes(ex.Message));
    return 1;
}
await using var engine = startedEngine;
if (showLog)
{
    engine.Log += line => Console.Error.WriteLine($"  [pob] {line}");
}
Console.WriteLine($"Path of Building {(game == Game.Poe2 ? "for Path of Exile 2 " : "")}engine v{engine.Info.PobVersion?.TrimStart('v')} ready in {started.Elapsed.TotalSeconds:0.0}s");
Console.WriteLine();

if (rest[0] == "--regression")
{
    // PoB's sample builds plus anything in tests/builds (XML files or .txt files holding a build code).
    var testBuilds = Path.Combine(Path.GetDirectoryName(options.BridgePath)!, "..", "tests", game == Game.Poe2 ? "builds-poe2" : "builds");
    var builds = await RegressionCheck.CollectBuildsAsync(options.PobDirectory, testBuilds, Console.WriteLine);
    if (builds.Count == 0)
    {
        Console.Error.WriteLine("No builds to check.");
        return 1;
    }

    Console.WriteLine($"Running {builds.Count} builds through PoB's unmodified headless harness...");
    Dictionary<string, RegressionCheck.ReferenceResult> reference;
    try
    {
        reference = await RegressionCheck.RunReferenceAsync(options, builds);
    }
    catch (EngineException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
    Console.WriteLine("Comparing with ExileBuilder's bridge:");
    Console.WriteLine();

    int passed = 0, failed = 0, skipped = 0;
    foreach (var file in builds)
    {
        var buildName = Path.GetFileNameWithoutExtension(file);
        var expected = reference[Path.GetFullPath(file)];
        if (expected.Output is null)
        {
            Console.WriteLine($"SKIP  {buildName}  (PoB itself can't load this build: {FirstLine(expected.Error)})");
            skipped++;
            continue;
        }
        RegressionCheck.BuildResult result;
        try
        {
            result = await RegressionCheck.CompareAsync(engine, file, expected.Output);
        }
        catch (EngineException ex)
        {
            Console.WriteLine($"FAIL  {buildName}  (ExileBuilder couldn't load it: {FirstLine(ex.Message)})");
            failed++;
            continue;
        }
        Console.WriteLine($"{(result.Passed ? "PASS" : "FAIL")}  {result.Name}  ({result.ValuesChecked} values)");
        foreach (var m in result.Mismatches.Take(10))
        {
            Console.WriteLine($"        {m.Key}: PoB {m.Expected}, ExileBuilder {m.Actual}");
        }
        if (result.Passed) passed++; else failed++;
    }
    Console.WriteLine();
    Console.WriteLine($"{passed} passed, {failed} failed, {skipped} skipped (PoB couldn't load them either).");
    Console.WriteLine(failed == 0
        ? "Every build ExileBuilder checked matches Path of Building exactly."
        : "Some builds differ from Path of Building. Send the FAIL lines above to investigate.");
    return failed == 0 ? 0 : 1;
}

var input = rest[0];
string xml;
string name;
try
{
    (xml, name) = await BuildInput.ReadAsync(input);
}
catch (Exception ex) when (ex is FormatException or HttpRequestException or IOException or InvalidDataException)
{
    Console.Error.WriteLine($"Couldn't read that build: {ex.Message}");
    return 1;
}

var timer = System.Diagnostics.Stopwatch.StartNew();
BuildSummary build;
try
{
    build = await engine.LoadBuildXmlAsync(xml, name);
}
catch (EngineException ex)
{
    Console.Error.WriteLine($"Path of Building couldn't load that build: {ex.Message}");
    return 1;
}

Console.WriteLine($"{build.Ascendancy ?? build.ClassName}, level {build.Level}, main skill: {build.MainSkill ?? "none"}  (tree {build.TreeVersion?.Replace('_', '.')}, calculated in {timer.ElapsedMilliseconds} ms)");
Console.WriteLine(new string('-', 60));
var labelWidth = Math.Max(20, build.Stats.Max(s => s.Label?.Length ?? 0) + 2);
string? section = null;
foreach (var stat in build.Stats)
{
    if (build.Stats.Any(s => s.IsMinion) && stat.Actor != section)
    {
        section = stat.Actor;
        Console.WriteLine(stat.IsMinion ? "Minion:" : (section is null ? "" : "\nPlayer:"));
    }
    Console.WriteLine(((stat.Label ?? stat.Stat) + ":").PadRight(labelWidth) + stat.Display.PadLeft(20));
}
return 0;

static string FirstLine(string? text) =>
    (EngineClient.StripColourCodes(text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .FirstOrDefault(l => l != "Error:") ?? "unknown error");
