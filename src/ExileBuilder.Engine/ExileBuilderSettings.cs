using System.Text.Json;

namespace ExileBuilder.Engine;

/// <summary>
/// ExileBuilder's own small settings (not PoB's), kept in %APPDATA%\ExileBuilder\settings.json:
/// the last account, realm and league used to import a character.
/// </summary>
public sealed class ExileBuilderSettings
{
    public string? ImportAccount { get; set; }
    public string? ImportRealm { get; set; }
    public string? ImportLeague { get; set; }
    public string? TradeLeague { get; set; }

    /// <summary>Where builds are listed and saved (null: the folder PoB uses).</summary>
    public string? BuildsFolder { get; set; }

    /// <summary>The game to open with ("poe1" or "poe2") without asking; null: ask each time ExileBuilder starts.</summary>
    public string? StartGame { get; set; }

    /// <summary>The game chosen last time ("poe1" or "poe2"), highlighted on the start screen.</summary>
    public string? LastGame { get; set; }

    /// <summary>Show PoB's passive tree pictures when a build opens (off: plain circles).</summary>
    public bool ShowTreeArt { get; set; } = true;

    /// <summary>Look for a new ExileBuilder version when ExileBuilder starts.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Where ExileBuilder's releases are published (a GitHub repository or a web folder); null: the default.</summary>
    public string? UpdateFeed { get; set; }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "ExileBuilder", "settings.json");

    /// <summary>Where the app kept its settings under its earlier names (Nodewright, then Keystone).</summary>
    public static IEnumerable<string> LegacyPaths =>
        new[] { "Nodewright", "Keystone" }.Select(name =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), name, "settings.json"));

    public static ExileBuilderSettings Load(string? path = null)
    {
        try
        {
            var file = path ?? DefaultPath;
            // The app had other names before: carry their settings over once.
            if (path is null && !File.Exists(file)) file = LegacyPaths.FirstOrDefault(File.Exists) ?? file;
            if (File.Exists(file)) return JsonSerializer.Deserialize<ExileBuilderSettings>(File.ReadAllText(file)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A missing or damaged settings file just means defaults.
        }
        return new();
    }

    public void Save(string? path = null)
    {
        try
        {
            var file = path ?? DefaultPath;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not worth bothering the user about.
        }
    }
}
