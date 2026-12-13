#if !SDK_TOOL
using System.Diagnostics;
using Rf4.Ofcm.Core;

internal static class Installation
{
    public static int Execute(string[] args, Func<string[], int> native, Func<string, string, int> validate)
    {
        var root = args.Length switch
        {
            1 => Path.Combine(AppContext.BaseDirectory, "..", ".."),
            3 when args[1] == "--game-dir" => args[2],
            _ => throw new ArgumentException("Expected [--game-dir <game-dir>].")
        };
        root = Path.GetFullPath(root);
        var config = Path.Combine(root, "BepInEx", "config", "community.ofcm.loader.cfg");
        var version = "4.0.25034";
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
        if (!policy.Allowed) throw new InvalidOperationException(policy.Message);
        var mods = policy.ModsDirectory!;
        Console.WriteLine($"Game: {root} ({version})\nMods: {mods}");
        if (!Directory.Exists(mods))
        {
            throw new DirectoryNotFoundException($"Missing ModsDirectory: {mods}. Check the configuration first.");
        }
        if (args[0] == "prepare")
        {
            return native(["native", "prepare", mods, "--game-dir", root, "--game-version", version]);
        }

        var missing = false;
        foreach (var file in new[]
        {
            "rf4_x64.exe", "winhttp.dll", "doorstop_config.ini", "BepInEx/core/BepInEx.Unity.IL2CPP.dll",
            "BepInEx/interop/UnityEngine.CoreModule.dll", "BepInEx/interop/Assembly-CSharp.dll",
            "BepInEx/interop/Il2Cppmscorlib.dll", "BepInEx/plugins/OFCM/Rf4.Ofcm.Api.dll",
            "BepInEx/plugins/OFCM/Rf4.Ofcm.Core.dll", "BepInEx/plugins/OFCM/Rf4.Ofcm.BepInEx.dll",
            "tools/ofcm/scene/python.exe", "tools/ofcm/scene/ofcm_native_scene.py"
        })
        {
            if (File.Exists(Path.Combine(root, file))) continue;
            Console.Error.WriteLine($"Missing: {file}");
            missing = true;
        }
        return validate(mods, version) == 0 && !missing ? 0 : 1;
    }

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
