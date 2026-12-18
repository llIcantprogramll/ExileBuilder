using ExileBuilder.Engine;

// ExileBuilder engine host: runs PoB's engine (engine/bridge.lua) inside LuaJIT and
// talks to the ExileBuilder app over stdin/stdout. The app starts this process; it
// isn't meant to be run by hand.
if (!EngineHostArguments.TryParse(args, out var hostArgs))
{
    Console.Error.WriteLine("ExileBuilder engine host. This program is started by ExileBuilder; run ExileBuilder.exe instead.");
    return 1;
}
return LuaHost.Run(hostArgs!);
