using System.Runtime.InteropServices;
using System.Text;

namespace ExileBuilder.Engine;

/// <summary>
/// Runs bridge.lua inside LuaJIT loaded from a native library (PoB's own
/// runtime/lua51.dll on Windows). Called from an engine host process, which the
/// <see cref="EngineClient"/> starts and talks to over stdin/stdout.
/// </summary>
public static unsafe class LuaHost
{
    private const int LuaGlobalsIndex = -10002; // LUA_GLOBALSINDEX in Lua 5.1 / LuaJIT

    /// <summary>Runs the bridge until it exits. Returns a process exit code.</summary>
    public static int Run(EngineHostArguments args)
    {
        var libraryDirectory = Path.GetDirectoryName(args.LuaLibraryPath);
        if (OperatingSystem.IsWindows() && !string.IsNullOrEmpty(libraryDirectory))
        {
            // lua51.dll depends on the VC++ runtime DLLs that sit next to it.
            SetDllDirectoryW(libraryDirectory);
        }

        if (!NativeLibrary.TryLoad(args.LuaLibraryPath, out var library))
        {
            Console.Error.WriteLine($"ExileBuilder engine host: could not load LuaJIT from '{args.LuaLibraryPath}'.");
            return 2;
        }

        var newState = (delegate* unmanaged[Cdecl]<nint>)NativeLibrary.GetExport(library, "luaL_newstate");
        var openLibs = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(library, "luaL_openlibs");
        var loadFile = (delegate* unmanaged[Cdecl]<nint, byte*, int>)NativeLibrary.GetExport(library, "luaL_loadfile");
        var pcall = (delegate* unmanaged[Cdecl]<nint, int, int, int, int>)NativeLibrary.GetExport(library, "lua_pcall");
        var toLString = (delegate* unmanaged[Cdecl]<nint, int, nuint*, byte*>)NativeLibrary.GetExport(library, "lua_tolstring");
        var pushString = (delegate* unmanaged[Cdecl]<nint, byte*, void>)NativeLibrary.GetExport(library, "lua_pushstring");
        var setField = (delegate* unmanaged[Cdecl]<nint, int, byte*, void>)NativeLibrary.GetExport(library, "lua_setfield");
        var close = (delegate* unmanaged[Cdecl]<nint, void>)NativeLibrary.GetExport(library, "lua_close");

        Directory.SetCurrentDirectory(Path.Combine(args.PobDirectory, "src"));

        var state = newState();
        if (state == 0)
        {
            Console.Error.WriteLine("ExileBuilder engine host: LuaJIT could not create a Lua state.");
            return 3;
        }

        try
        {
            openLibs(state);

            void SetGlobal(string name, string value)
            {
                fixed (byte* valueBytes = Utf8Z(value))
                fixed (byte* nameBytes = Utf8Z(name))
                {
                    pushString(state, valueBytes);
                    setField(state, LuaGlobalsIndex, nameBytes);
                }
            }

            SetGlobal("EXILEBUILDER_POB_RUNTIME", Path.Combine(args.PobDirectory, "runtime").Replace('\\', '/'));
            if (!string.IsNullOrEmpty(args.ExtraCPath))
            {
                SetGlobal("EXILEBUILDER_LUA_CPATH", args.ExtraCPath);
            }
            foreach (var (name, value) in args.Globals ?? new Dictionary<string, string>())
            {
                SetGlobal(name, value);
            }

            int status;
            fixed (byte* scriptPath = Utf8Z(args.ScriptPath))
            {
                status = loadFile(state, scriptPath);
            }
            if (status == 0)
            {
                status = pcall(state, 0, 0, 0);
            }
            if (status != 0)
            {
                nuint length;
                var message = toLString(state, -1, &length);
                var text = message == null ? "unknown error" : Encoding.UTF8.GetString(message, (int)length);
                Console.Error.WriteLine($"ExileBuilder engine host: Lua error: {text}");
                return 4;
            }
            return 0;
        }
        finally
        {
            close(state);
        }
    }

    private static byte[] Utf8Z(string value) => Encoding.UTF8.GetBytes(value + "\0");

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectoryW(string path);
}

/// <summary>Command-line arguments for an engine host process.</summary>
public sealed record EngineHostArguments(
    string PobDirectory,
    string ScriptPath,
    string LuaLibraryPath,
    string? ExtraCPath,
    IReadOnlyDictionary<string, string>? Globals = null)
{
    public const string Flag = "--engine-host";

    public IEnumerable<string> ToCommandLine()
    {
        yield return Flag;
        yield return "--pob";
        yield return PobDirectory;
        yield return "--script";
        yield return ScriptPath;
        yield return "--lua-lib";
        yield return LuaLibraryPath;
        if (!string.IsNullOrEmpty(ExtraCPath))
        {
            yield return "--cpath";
            yield return ExtraCPath;
        }
        foreach (var (name, value) in Globals ?? new Dictionary<string, string>())
        {
            yield return "--global";
            yield return $"{name}={value}";
        }
    }

    /// <summary>Parses host arguments if <paramref name="args"/> starts with <see cref="Flag"/>.</summary>
    public static bool TryParse(string[] args, out EngineHostArguments? result)
    {
        result = null;
        if (args.Length == 0 || args[0] != Flag)
        {
            return false;
        }
        string? pob = null, script = null, lua = null, cpath = null;
        var globals = new Dictionary<string, string>();
        for (var i = 1; i + 1 < args.Length; i += 2)
        {
            switch (args[i])
            {
                case "--pob": pob = args[i + 1]; break;
                case "--script": script = args[i + 1]; break;
                case "--lua-lib": lua = args[i + 1]; break;
                case "--cpath": cpath = args[i + 1]; break;
                case "--global":
                    var parts = args[i + 1].Split('=', 2);
                    globals[parts[0]] = parts.Length > 1 ? parts[1] : "";
                    break;
            }
        }
        if (pob is null || script is null || lua is null)
        {
            throw new ArgumentException("Engine host needs --pob, --script and --lua-lib.");
        }
        result = new EngineHostArguments(pob, script, lua, cpath, globals);
        return true;
    }
}
