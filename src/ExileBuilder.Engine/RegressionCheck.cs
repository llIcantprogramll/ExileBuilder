using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace ExileBuilder.Engine;

/// <summary>
/// Proves ExileBuilder's bridge gives exactly PoB's numbers: each build is loaded
/// once through PoB's own, unmodified headless harness (reference.lua) and once
/// through bridge.lua, and every output value is compared using the same
/// 4-decimal rounding as PoB's test suite.
/// </summary>
public static class RegressionCheck
{
    public sealed record Mismatch(string Key, string Expected, string Actual);

    public sealed record BuildResult(string Name, int ValuesChecked, IReadOnlyList<Mismatch> Mismatches)
    {
        public bool Passed => Mismatches.Count == 0;
    }

    /// <summary>What PoB's unmodified harness produced for one build: its output values, or the error PoB hit.</summary>
    public sealed record ReferenceResult(Dictionary<string, JsonElement>? Output, string? Error);

    /// <summary>
    /// The builds to check: PoB's sample builds in spec/TestBuilds plus everything in
    /// <paramref name="extraDirectory"/>: build .xml files, and .txt files holding build
    /// codes or pobb.in / pastebin links, one per line. Codes and links are turned into
    /// XML files in a temporary folder.
    /// </summary>
    public static async Task<IReadOnlyList<string>> CollectBuildsAsync(
        string pobDirectory, string? extraDirectory, Action<string>? report = null, CancellationToken ct = default)
    {
        var files = new List<string>();
        var specDir = Path.Combine(pobDirectory, "spec", "TestBuilds");
        if (Directory.Exists(specDir))
        {
            files.AddRange(Directory.GetFiles(specDir, "*.xml", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
        }
        if (extraDirectory is null || !Directory.Exists(extraDirectory))
        {
            return files;
        }

        var temp = Directory.CreateTempSubdirectory("exilebuilder-builds-").FullName;
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ExileBuilder/0.1");

        foreach (var file in Directory.GetFiles(extraDirectory).Order(StringComparer.Ordinal))
        {
            var extension = Path.GetExtension(file).ToLowerInvariant();
            if (extension == ".xml")
            {
                files.Add(Path.GetFullPath(file));
                continue;
            }
            if (extension != ".txt")
            {
                continue;
            }

            var baseName = Path.GetFileNameWithoutExtension(file);
            var entries = File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            for (var i = 0; i < entries.Count; i++)
            {
                var label = entries.Count == 1 ? baseName : $"{baseName} line {i + 1}";
                try
                {
                    var code = BuildCode.RawLinkFor(entries[i]) is { } raw
                        ? await http.GetStringAsync(raw, ct)
                        : entries[i];
                    var xml = BuildCode.Decode(code);
                    var name = entries.Count == 1 ? baseName : $"{baseName}-{i + 1:00}-{DescribeBuild(xml)}";
                    var xmlPath = Path.Combine(temp, name + ".xml");
                    File.WriteAllText(xmlPath, xml, new UTF8Encoding(false));
                    files.Add(xmlPath);
                }
                catch (Exception ex) when (ex is FormatException or InvalidDataException or HttpRequestException)
                {
                    report?.Invoke($"Skipping {label}: {ex.Message}");
                }
            }
        }
        return files;
    }

    /// <summary>A short file-name-safe description of a build, such as "Slayer-L96".</summary>
    private static string DescribeBuild(string xml)
    {
        var ascendancy = System.Text.RegularExpressions.Regex.Match(xml, "ascendClassName=\"([^\"]*)\"").Groups[1].Value;
        var className = System.Text.RegularExpressions.Regex.Match(xml, "className=\"([^\"]*)\"").Groups[1].Value;
        var level = System.Text.RegularExpressions.Regex.Match(xml, "<Build[^>]*\\slevel=\"(\\d+)\"").Groups[1].Value;
        var who = ascendancy is "" or "None" ? className : ascendancy;
        var text = string.IsNullOrEmpty(level) ? who : $"{who}-L{level}";
        return string.Concat(text.Where(c => char.IsLetterOrDigit(c) || c == '-')) is { Length: > 0 } safe ? safe : "build";
    }

    /// <summary>Runs PoB's unmodified headless harness over <paramref name="xmlFiles"/>.</summary>
    public static async Task<Dictionary<string, ReferenceResult>> RunReferenceAsync(
        EngineOptions options, IReadOnlyList<string> xmlFiles, CancellationToken ct = default)
    {
        var listFile = Path.GetTempFileName();
        await File.WriteAllLinesAsync(listFile, xmlFiles.Select(f => Path.GetFullPath(f).Replace('\\', '/')), new UTF8Encoding(false), ct);
        try
        {
            var hostArgs = options.ToHostArguments(options.ReferenceScriptPath,
                new Dictionary<string, string> { ["EXILEBUILDER_REFERENCE_LIST"] = listFile.Replace('\\', '/') });
            var start = new ProcessStartInfo
            {
                FileName = options.ResolveHostExecutable(),
                WorkingDirectory = Path.Combine(hostArgs.PobDirectory, "src"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var arg in hostArgs.ToCommandLine())
            {
                start.ArgumentList.Add(arg);
            }

            using var process = Process.Start(start) ?? throw new EngineException("The reference run didn't start.");
            var errors = process.StandardError.ReadToEndAsync(ct);
            var results = new Dictionary<string, ReferenceResult>(StringComparer.OrdinalIgnoreCase);
            while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var file = Path.GetFullPath(root.GetProperty("file").GetString()!);
                if (root.TryGetProperty("error", out var error))
                {
                    results[file] = new ReferenceResult(null, EngineClient.StripColourCodes(error.GetString() ?? "unknown error"));
                }
                else
                {
                    var output = root.GetProperty("output").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
                    results[file] = new ReferenceResult(output, null);
                }
            }
            await process.WaitForExitAsync(ct);
            if (process.ExitCode != 0 || results.Count != xmlFiles.Count)
            {
                var log = await errors;
                var tail = string.Join('\n', log.Split('\n').TakeLast(15));
                throw new EngineException($"The reference run of PoB failed (exit code {process.ExitCode}).\n{EngineClient.StripColourCodes(tail)}");
            }
            return results;
        }
        finally
        {
            File.Delete(listFile);
        }
    }

    /// <summary>Loads one build through the bridge and compares it with the reference values.</summary>
    public static async Task<BuildResult> CompareAsync(
        EngineClient engine, string xmlFile, IReadOnlyDictionary<string, JsonElement> reference, CancellationToken ct = default)
    {
        var name = Path.GetFileNameWithoutExtension(xmlFile);
        await engine.LoadBuildXmlAsync(await File.ReadAllTextAsync(xmlFile, ct), name, ct);
        var actual = await engine.GetOutputAsync(reference.Keys, ct);

        var mismatches = new List<Mismatch>();
        foreach (var (key, expected) in reference)
        {
            actual.TryGetValue(key, out var value);
            if (!Matches(expected, value))
            {
                mismatches.Add(new Mismatch(key, Describe(expected), Describe(value)));
            }
        }
        return new BuildResult(name, reference.Count, mismatches);
    }

    private static bool Matches(JsonElement expected, JsonElement actual)
    {
        if (expected.ValueKind == JsonValueKind.Number && actual.ValueKind == JsonValueKind.Number)
        {
            return Round4(expected.GetDouble()) == Round4(actual.GetDouble());
        }
        return expected.ValueKind == actual.ValueKind && expected.GetRawText() == actual.GetRawText();
    }

    // Same as PoB's round(): floor(x * 10^4 + 0.5) / 10^4
    private static double Round4(double value) => Math.Floor(value * 10000 + 0.5) / 10000;

    private static string Describe(JsonElement value) =>
        value.ValueKind == JsonValueKind.Undefined ? "(missing)" : value.GetRawText();
}
