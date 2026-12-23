namespace ExileBuilder.Engine;

/// <summary>Which game a build is for. Each runs on its own Path of Building engine.</summary>
public enum Game
{
    /// <summary>Path of Exile 1: Path of Building Community.</summary>
    Poe1,

    /// <summary>Path of Exile 2: Path of Building Community (PoE2).</summary>
    Poe2,
}

public static class GameInfo
{
    public static string Name(this Game game) => game == Game.Poe2 ? "Path of Exile 2" : "Path of Exile 1";

    public static string Short(this Game game) => game == Game.Poe2 ? "PoE2" : "PoE1";

    /// <summary>The engine's folder name inside engine/ (and in local app data once downloaded).</summary>
    public static string EngineFolderName(this Game game) => game == Game.Poe2 ? "PathOfBuilding-PoE2" : "PathOfBuilding";

    /// <summary>The file next to bridge.lua that holds the engine version ExileBuilder is pinned to.</summary>
    public static string PinFileName(this Game game) => game == Game.Poe2 ? "pob2-version.txt" : "pob-version.txt";

    public static string DefaultPinnedVersion(this Game game) => game == Game.Poe2 ? "v0.27.0" : "v2.69.1";

    /// <summary>Path of Building's GitHub repository for the game.</summary>
    public static string Repository(this Game game) =>
        game == Game.Poe2 ? "PathOfBuildingCommunity/PathOfBuilding-PoE2" : "PathOfBuildingCommunity/PathOfBuilding";

    /// <summary>
    /// The game a build is for, from its XML: Path of Building for PoE2 saves builds with a
    /// PathOfBuilding2 root element, PoE1's with PathOfBuilding.
    /// </summary>
    public static Game FromXml(string xml)
    {
        var start = xml.AsSpan(0, Math.Min(xml.Length, 4096));
        var at = start.IndexOf("<PathOfBuilding", StringComparison.Ordinal);
        return at >= 0 && start[(at + 15)..].StartsWith("2") ? Game.Poe2 : Game.Poe1;
    }

    /// <summary>The game an engine reports itself as (bridge.lua's "game" in engine.info).</summary>
    public static Game FromEngineName(string? name) => name == "poe2" ? Game.Poe2 : Game.Poe1;
}
