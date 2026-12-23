using System.IO.Compression;

namespace ExileBuilder.Engine;

/// <summary>
/// Downloads Path of Building Community's pinned release (engine/pob-version.txt) and sets it up
/// as ExileBuilder's engine, as setup.ps1 does, so an installed ExileBuilder needs no script. The
/// engine goes in %LOCALAPPDATA%\ExileBuilder\engine\PathOfBuilding, outside the program folder,
/// so app updates keep it; a marker file records the version.
/// </summary>
public static class EngineSetup
{
    public const string MarkerName = ".keystone-pob-version"; // kept from the app's earlier name, so existing downloads still count

    /// <summary>Where an installed ExileBuilder keeps PoB (for Path of Exile 1).</summary>
    public static string UserEngineDirectory => UserEngineDirectoryFor(Game.Poe1);

    /// <summary>Where an installed ExileBuilder keeps the game's Path of Building.</summary>
    public static string UserEngineDirectoryFor(Game game) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "ExileBuilder", "engine", game.EngineFolderName());

    /// <summary>Where the app kept PoB under its earlier names (used if it's there, to save a download).</summary>
    public static IEnumerable<string> LegacyEngineDirectories =>
        new[] { "Nodewright", "Keystone" }.Select(name =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), name, "engine", "PathOfBuilding"));

    /// <summary>The PoB version ExileBuilder is pinned to (from engine/pob-version.txt next to bridge.lua).</summary>
    public static string PinnedVersion(string engineFolder) => PinnedVersion(engineFolder, Game.Poe1);

    /// <summary>The game's PoB version ExileBuilder is pinned to (engine/pob-version.txt or pob2-version.txt).</summary>
    public static string PinnedVersion(string engineFolder, Game game)
    {
        var pin = Path.Combine(engineFolder, game.PinFileName());
        return File.Exists(pin) ? File.ReadAllText(pin).Trim() : game.DefaultPinnedVersion();
    }

    /// <summary>The version set up in a PoB folder (its marker), or null.</summary>
    public static string? InstalledVersion(string pobDirectory)
    {
        var marker = Path.Combine(pobDirectory, MarkerName);
        return File.Exists(marker) ? File.ReadAllText(marker).Trim() : null;
    }

    public static string DownloadUrl(string version, Game game = Game.Poe1) =>
        Environment.GetEnvironmentVariable(game == Game.Poe2 ? "EXILEBUILDER_POB2_URL" : "EXILEBUILDER_POB_URL") is { Length: > 0 } url
            ? url
            : $"https://github.com/{game.Repository()}/archive/refs/tags/{version}.zip";

    /// <summary>Progress: bytes downloaded, total if known, and what's happening.</summary>
    public readonly record struct Progress(long Bytes, long? Total, string Stage);

    /// <summary>Downloads and unpacks PoB <paramref name="version"/> into <paramref name="destination"/>.</summary>
    public static async Task InstallAsync(string version, string destination, IProgress<Progress>? progress = null, CancellationToken ct = default, HttpMessageHandler? handler = null, Game game = Game.Poe1)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        Directory.CreateDirectory(parent);
        var temp = Path.Combine(parent, ".download-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            var zip = Path.Combine(temp, "pob.zip");
            using (var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false))
            {
                http.Timeout = TimeSpan.FromMinutes(30);
                http.DefaultRequestHeaders.UserAgent.ParseAdd("ExileBuilder/1.0 (Path of Exile build planner using Path of Building's engine)");
                using var response = await http.GetAsync(DownloadUrl(version, game), HttpCompletionOption.ResponseHeadersRead, ct);
                if (!response.IsSuccessStatusCode)
                {
                    throw new EngineException($"Couldn't download Path of Building {(game == Game.Poe2 ? "for Path of Exile 2 " : "")}{version} (the server answered {(int)response.StatusCode}).");
                }
                var total = response.Content.Headers.ContentLength;
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                await using var file = File.Create(zip);
                var buffer = new byte[1 << 16];
                long done = 0;
                var lastReport = DateTime.MinValue;
                int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    if (DateTime.UtcNow - lastReport > TimeSpan.FromMilliseconds(150))
                    {
                        lastReport = DateTime.UtcNow;
                        progress?.Report(new Progress(done, total, "Downloading"));
                    }
                }
                progress?.Report(new Progress(done, total, "Downloading"));
            }

            progress?.Report(new Progress(0, null, "Unpacking"));
            var unpacked = Path.Combine(temp, "unpacked");
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, unpacked), ct);
            var root = Directory.GetDirectories(unpacked).FirstOrDefault(d => File.Exists(Path.Combine(d, "src", "Launch.lua")))
                ?? throw new EngineException("The download doesn't look like Path of Building's source.");

            if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
            Directory.Move(root, destination);
            File.WriteAllText(Path.Combine(destination, MarkerName), version);
            progress?.Report(new Progress(0, null, "Done"));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new EngineException("Couldn't set up Path of Building's engine: " + ex.Message, ex);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
