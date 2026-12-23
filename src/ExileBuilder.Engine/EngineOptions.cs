namespace ExileBuilder.Engine;

/// <summary>Where to find PoB, the bridge script and LuaJIT, and how to start a host process.</summary>
public sealed class EngineOptions
{
    /// <summary>Folder holding PoB Community's source (contains src/ and runtime/).</summary>
    public required string PobDirectory { get; init; }

    /// <summary>Path to ExileBuilder's bridge.lua.</summary>
    public required string BridgePath { get; init; }

    /// <summary>LuaJIT native library. Defaults to PoB's runtime/lua51.dll on Windows.</summary>
    public string? LuaLibraryPath { get; init; }

    /// <summary>Extra Lua package.cpath entries (for native modules such as lua-utf8 off Windows).</summary>
    public string? ExtraCPath { get; init; }

    /// <summary>Executable that runs <see cref="LuaHost"/> when given <see cref="EngineHostArguments.Flag"/>. Defaults to the current process.</summary>
    public string? HostExecutable { get; init; }

    /// <summary>How long to wait for the engine to start.</summary>
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>Host arguments for running <paramref name="scriptPath"/> (default: the bridge).</summary>
    public EngineHostArguments ToHostArguments(string? scriptPath = null, IReadOnlyDictionary<string, string>? globals = null) => new(
        Path.GetFullPath(PobDirectory),
        Path.GetFullPath(scriptPath ?? BridgePath),
        LuaLibraryPath ?? DefaultLuaLibrary(PobDirectory),
        ExtraCPath,
        globals);

    /// <summary>Path to reference.lua, which runs PoB's unmodified headless harness.</summary>
    public string ReferenceScriptPath => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(BridgePath))!, "reference.lua");

    /// <summary>The executable that will run engine host processes.</summary>
    public string ResolveHostExecutable() => HostExecutable ?? Environment.ProcessPath
        ?? throw new EngineException("Can't tell which program to run as the engine host.");

    private static string DefaultLuaLibrary(string pobDirectory)
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.GetFullPath(Path.Combine(pobDirectory, "runtime", "lua51.dll"));
        }
        return Environment.GetEnvironmentVariable("EXILEBUILDER_LUAJIT_LIB") ?? "libluajit-5.1.so.2";
    }

    /// <summary>
    /// Finds the ExileBuilder folder layout (engine/bridge.lua and engine/PathOfBuilding)
    /// by walking up from <paramref name="startDirectory"/>, or from EXILEBUILDER_ROOT if set.
    /// </summary>
    public static EngineOptions Locate(string? startDirectory = null) => Locate(startDirectory, Game.Poe1);

    /// <summary>As <see cref="Locate(string?)"/>, for the game's Path of Building.</summary>
    public static EngineOptions Locate(string? startDirectory, Game game)
    {
        var root = Environment.GetEnvironmentVariable("EXILEBUILDER_ROOT");
        if (string.IsNullOrEmpty(root))
        {
            var dir = new DirectoryInfo(startDirectory ?? AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "engine", "bridge.lua")))
            {
                dir = dir.Parent;
            }
            root = dir?.FullName ?? throw new EngineException(
                "Couldn't find the ExileBuilder folder (engine/bridge.lua). Run from inside the ExileBuilder folder or set EXILEBUILDER_ROOT.");
        }

        // PoB's engine is normally in this folder's engine\PathOfBuilding. If an update was
        // extracted into a new folder inside the old one, the engine may only be in a
        // folder further up, so look there too.
        string? pob = null;
        for (var dir = new DirectoryInfo(root); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "engine", game.EngineFolderName());
            if (Directory.Exists(Path.Combine(candidate, "src")))
            {
                pob = candidate;
                break;
            }
        }
        // An installed ExileBuilder keeps PoB in the user's local app data (EngineSetup).
        var pinned = EngineSetup.PinnedVersion(Path.Combine(root, "engine"), game);
        if (pob is null)
        {
            var places = new[] { EngineSetup.UserEngineDirectoryFor(game) }.AsEnumerable();
            if (game == Game.Poe1) places = places.Concat(EngineSetup.LegacyEngineDirectories);
            foreach (var user in places)
            {
                if (pob is null && Directory.Exists(Path.Combine(user, "src")) && EngineSetup.InstalledVersion(user) == pinned) pob = user;
            }
        }
        if (pob is null)
        {
            throw new EngineMissingException(pinned, Path.Combine(root, "engine"),
                game == Game.Poe2
                    ? $"Path of Building for Path of Exile 2 ({pinned}) isn't downloaded yet."
                    : $"Path of Building's engine ({pinned}) isn't downloaded yet.", game);
        }

        return new EngineOptions
        {
            PobDirectory = pob,
            BridgePath = Path.Combine(root, "engine", "bridge.lua"),
            ExtraCPath = Environment.GetEnvironmentVariable("EXILEBUILDER_LUA_CPATH"),
        };
    }
}

/// <summary>PoB isn't set up yet: ExileBuilder can download it (EngineSetup).</summary>
public sealed class EngineMissingException(string version, string engineFolder, string message, Game game = Game.Poe1) : EngineException(message)
{
    public Game Game { get; } = game;
    public string Version { get; } = version;
    public string EngineFolder { get; } = engineFolder;
}

public class EngineException : Exception
{
    public EngineException(string message) : base(message) { }
    public EngineException(string message, Exception inner) : base(message, inner) { }
}
