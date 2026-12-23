using System.Text.Json;
using ExileBuilder.Engine;

namespace ExileBuilder.Engine.Tests;

public class BuildCodeTests
{
    private const string Xml = "<PathOfBuilding><Build level=\"90\" className=\"Witch\"/><Notes>Ünïcödé notes ✓</Notes></PathOfBuilding>";

    [Fact]
    public void EncodeThenDecode_ReturnsOriginalXml()
    {
        var code = BuildCode.Encode(Xml);

        Assert.DoesNotContain('+', code);
        Assert.DoesNotContain('/', code);
        Assert.Equal(Xml, BuildCode.Decode(code));
    }

    [Fact]
    public void Decode_IgnoresSurroundingWhitespaceAndMissingPadding()
    {
        var code = BuildCode.Encode(Xml).TrimEnd('=');

        Assert.Equal(Xml, BuildCode.Decode("  " + code + "\r\n"));
    }

    [Theory]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<PathOfBuilding2>\n\t<Build level=\"90\"/>", Game.Poe2)]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<PathOfBuilding>\n\t<Build level=\"90\"/>", Game.Poe1)]
    [InlineData("<PathOfBuilding><Build/></PathOfBuilding>", Game.Poe1)]
    public void Game_FromBuildXml(string xml, Game expected)
    {
        Assert.Equal(expected, GameInfo.FromXml(xml));
    }

    [Fact]
    public void Game_EnginePinsAndFolders()
    {
        Assert.Equal("PathOfBuilding-PoE2", Game.Poe2.EngineFolderName());
        Assert.Equal("https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2/archive/refs/tags/v0.27.0.zip", EngineSetup.DownloadUrl("v0.27.0", Game.Poe2));
        Assert.Equal("https://github.com/PathOfBuildingCommunity/PathOfBuilding/archive/refs/tags/v2.69.1.zip", EngineSetup.DownloadUrl("v2.69.1"));
        Assert.EndsWith(Path.Combine("ExileBuilder", "engine", "PathOfBuilding-PoE2"), EngineSetup.UserEngineDirectoryFor(Game.Poe2));
    }

    [Fact]
    public void Decode_RejectsNonsense()
    {
        Assert.Throws<FormatException>(() => BuildCode.Decode("not a build code!"));
    }

    [Theory]
    [InlineData("https://pobb.in/abc123", "https://pobb.in/abc123/raw")]
    [InlineData("https://pobb.in/abc123/", "https://pobb.in/abc123/raw")]
    [InlineData("https://pastebin.com/XyZ987", "https://pastebin.com/raw/XyZ987")]
    [InlineData("https://poe.ninja/poe2/pob/1a2b", "https://poe.ninja/poe2/pob/raw/1a2b")]
    [InlineData("https://poe2.ninja/pob/1a2b", "https://poe.ninja/poe2/pob/raw/1a2b")]
    [InlineData("https://poe.ninja/pob/9z", "https://poe.ninja/pob/raw/9z")]
    [InlineData("https://pob.codes/b/Ab_c-1", "https://api.pob.codes/Ab_c-1/raw")]
    [InlineData("https://maxroll.gg/poe2/pob/xy12", "https://maxroll.gg/poe2/api/pob/xy12")]
    [InlineData("https://poe2db.tw/pob/77", "https://poe2db.tw/pob/77/raw")]
    public void RawLinkFor_SupportedSites(string link, string expected)
    {
        Assert.Equal(new Uri(expected), BuildCode.RawLinkFor(link));
    }

    [Theory]
    [InlineData("eNrtfQ")]
    [InlineData("https://example.com/build")]
    [InlineData("https://poe.ninja/builds")]
    [InlineData("C:\\builds\\my build.xml")]
    public void RawLinkFor_OtherInput_ReturnsNull(string input)
    {
        Assert.Null(BuildCode.RawLinkFor(input));
    }
}

public class StatFormatterTests
{
    [Theory]
    [InlineData(1234.56, "d", "1,235")]
    [InlineData(2.666666, ".2f", "2.67")]
    [InlineData(75, "d%%", "75%")]
    [InlineData(12, "+d%%", "+12%")]
    [InlineData(-53, "d%%", "-53%")]
    public void Format_PobStyles(double value, string format, string expected)
    {
        Assert.Equal(expected, StatFormatter.Format(value, format));
    }

    [Fact]
    public void Format_Infinity_IsImmune()
    {
        Assert.Equal("Immune", StatFormatter.Format(double.PositiveInfinity, "d"));
    }

    [Fact]
    public void StatRow_PrefersPobsOwnDisplayText()
    {
        var row = new StatRow("CritMultiplier", "Crit Multiplier", JsonSerializer.SerializeToElement(6.25), "d%%", "625%");

        Assert.Equal("625%", row.Display);
        Assert.Equal(6.25, row.Number);
    }

    [Fact]
    public void StatRow_InfinityString_IsPositiveInfinity()
    {
        var row = new StatRow("PhysicalMaximumHitTaken", "Phys Max Hit", JsonSerializer.SerializeToElement("Infinity"), "d");

        Assert.True(double.IsPositiveInfinity(row.Number));
        Assert.Equal("Immune", row.Display);
    }
}

public class EngineHostArgumentsTests
{
    [Fact]
    public void CommandLine_RoundTrips()
    {
        var original = new EngineHostArguments(
            "C:\\ExileBuilder\\engine\\PathOfBuilding",
            "C:\\ExileBuilder\\engine\\bridge.lua",
            "C:\\ExileBuilder\\engine\\PathOfBuilding\\runtime\\lua51.dll",
            null,
            new Dictionary<string, string> { ["EXILEBUILDER_REFERENCE_LIST"] = "C:/Temp/a b.txt" });

        Assert.True(EngineHostArguments.TryParse(original.ToCommandLine().ToArray(), out var parsed));
        Assert.Equal(original.PobDirectory, parsed!.PobDirectory);
        Assert.Equal(original.ScriptPath, parsed.ScriptPath);
        Assert.Equal(original.LuaLibraryPath, parsed.LuaLibraryPath);
        Assert.Equal("C:/Temp/a b.txt", parsed.Globals!["EXILEBUILDER_REFERENCE_LIST"]);
    }

    [Fact]
    public void TryParse_NormalArguments_ReturnsFalse()
    {
        Assert.False(EngineHostArguments.TryParse(["--regression"], out _));
    }

    [Fact]
    public void StripColourCodes_RemovesPobCodes()
    {
        Assert.Equal("Error: bad", EngineClient.StripColourCodes("^1Error: ^xFF0000bad^7"));
    }
}

public class BuildLibraryTests
{
    [Fact]
    public void SaveThenList_ReadsClassAscendancyAndLevel()
    {
        var folder = Directory.CreateTempSubdirectory("exilebuilder-lib-").FullName;
        try
        {
            BuildLibrary.Save(Path.Combine(folder, "Sub", "My Slayer.xml"),
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<PathOfBuilding><Build level=\"96\" className=\"Duelist\" ascendClassName=\"Slayer\"/></PathOfBuilding>");
            BuildLibrary.Save(Path.Combine(folder, "Fresh.xml"),
                "<PathOfBuilding><Build level=\"1\" className=\"Witch\" ascendClassName=\"None\"/></PathOfBuilding>");

            var builds = BuildLibrary.ListBuilds(folder);

            var slayer = Assert.Single(builds, b => b.Name == "My Slayer");
            Assert.Equal(("Duelist", "Slayer", 96), (slayer.ClassName, slayer.Ascendancy, slayer.Level));
            Assert.Equal("Sub", slayer.Folder);
            var witch = Assert.Single(builds, b => b.Name == "Fresh");
            Assert.Null(witch.Ascendancy);
            Assert.Empty(Directory.GetFiles(folder, "*.exilebuilder-tmp", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData("My build", "My build")]
    [InlineData("  RF / Jugg: v2?  ", "RF   Jugg  v2")]
    [InlineData("...", "Unnamed build")]
    public void SafeFileName_RemovesCharactersWindowsRejects(string name, string expected)
    {
        Assert.Equal(expected, BuildLibrary.SafeFileName(name));
    }
}

public class EngineLocateTests
{
    [Fact]
    public void Locate_FindsEngineInOuterFolder_WhenUpdateWasExtractedInsideOldFolder()
    {
        var outer = Directory.CreateTempSubdirectory("exilebuilder-nested-").FullName;
        try
        {
            // Old copy with PoB's engine downloaded; new copy extracted inside it without the engine.
            Directory.CreateDirectory(Path.Combine(outer, "engine", "PathOfBuilding", "src"));
            var inner = Path.Combine(outer, "ExileBuilder");
            Directory.CreateDirectory(Path.Combine(inner, "engine"));
            File.WriteAllText(Path.Combine(inner, "engine", "bridge.lua"), "-- bridge");
            var app = Directory.CreateDirectory(Path.Combine(inner, "dist", "app")).FullName;

            var options = EngineOptions.Locate(app);

            Assert.Equal(Path.Combine(outer, "engine", "PathOfBuilding"), options.PobDirectory);
            Assert.Equal(Path.Combine(inner, "engine", "bridge.lua"), options.BridgePath);
        }
        finally
        {
            Directory.Delete(outer, true);
        }
    }

    [Fact]
    public void Locate_ExplainsWhenEngineIsMissing()
    {
        var root = Directory.CreateTempSubdirectory("exilebuilder-noengine-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "engine"));
            File.WriteAllText(Path.Combine(root, "engine", "bridge.lua"), "-- bridge");

            File.WriteAllText(Path.Combine(root, "engine", "pob-version.txt"), "v0.0.0-test");
            var ex = Assert.Throws<EngineMissingException>(() => EngineOptions.Locate(root));
            Assert.Equal("v0.0.0-test", ex.Version);
            Assert.Contains("isn't downloaded", ex.Message);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}

public class LenientDictionaryConverterTests
{
    private static readonly System.Text.Json.JsonSerializerOptions Options = new() { Converters = { new LenientDictionaryConverter() } };

    private sealed record Holder(IReadOnlyDictionary<string, string>? Jewels);

    [Theory]
    [InlineData("""{"Jewels":{"1":"a"}}""", 1)]
    [InlineData("""{"Jewels":{}}""", 0)]
    [InlineData("""{"Jewels":[]}""", 0)]   // an empty Lua table, as the bridge's JSON library writes it
    public void ReadsObjectsAndEmptyArrays(string json, int count) =>
        Assert.Equal(count, System.Text.Json.JsonSerializer.Deserialize<Holder>(json, Options)!.Jewels!.Count);

    [Fact]
    public void RejectsNonEmptyArrays() =>
        Assert.Throws<System.Text.Json.JsonException>(() => System.Text.Json.JsonSerializer.Deserialize<Holder>("""{"Jewels":["a"]}""", Options));
}
