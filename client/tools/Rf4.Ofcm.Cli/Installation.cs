#if !SDK_TOOL
using System.Diagnostics;
using Rf4.Ofcm.Core;

internal static class Installation
{
    internal const string ConfigPath = "BepInEx/config/community.ofcm.loader.cfg";
    internal static (string Version, OfcmSafetyDecision Policy) ReadConfig(string root)
    {
        var config = Path.Combine(root, ConfigPath);
        var version = RuntimeDoctor.GameVersion;
        var directory = @"Mods\OFCM";
        var enabled = false;
        var general = false;
        foreach (var raw in File.ReadLines(config))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                general = line.Equals("[General]", StringComparison.OrdinalIgnoreCase);
            }
            var pair = line.Split('=', 2, StringSplitOptions.TrimEntries);
            if (!general || pair.Length != 2) continue;
            if (pair[0].Equals("Enabled", StringComparison.OrdinalIgnoreCase)) enabled = bool.Parse(pair[1]);
            if (pair[0].Equals("ModsDirectory", StringComparison.OrdinalIgnoreCase)) directory = pair[1];
            if (pair[0].Equals("GameVersion", StringComparison.OrdinalIgnoreCase)) version = pair[1];
        }
        var policy = OfcmSafetyPolicy.Evaluate(enabled,
            Environment.GetEnvironmentVariable(OfcmSafetyPolicy.PrivateServerAcknowledgementVariable), root, directory);
        return (version, policy);
    }

    public static int Execute(string[] args, Func<string[], int> native)
    {
        if (args[0] == "doctor") return RuntimeDoctor.Execute(args);
        var root = args.Length switch
        {
            1 => DefaultRoot,
            3 when args[1] == "--game-dir" => Path.GetFullPath(args[2]),
            _ => throw new ArgumentException("Expected [--game-dir <game-dir>].")
        };
        var (version, policy) = ReadConfig(root);
        if (!policy.Allowed) throw new InvalidOperationException(policy.Message);
        var mods = policy.ModsDirectory!;
        Console.WriteLine($"Game: {root} ({version})\nMods: {mods}");
        if (!Directory.Exists(mods))
        {
            throw new DirectoryNotFoundException($"Missing ModsDirectory: {mods}. Check the configuration first.");
        }
        return native(["native", "prepare", mods, "--game-dir", root, "--game-version", version]);
    }

    internal static string DefaultRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."));

    public static FileStream? Lock(string root, string action)
    {
        if (action == "verify") return null;
        if (action is "prepare" or "apply" or "restore")
        {
            var processes = Process.GetProcessesByName("rf4_x64");
            foreach (var process in processes) process.Dispose();
            if (processes.Length > 0) throw new InvalidOperationException("Close rf4_x64 before modifying game files.");
        }
        var folder = Directory.CreateDirectory(Path.Combine(root, ".ofcm", "native"));
        return File.Open(Path.Combine(folder.FullName, "operation.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
    }
}
#endif
