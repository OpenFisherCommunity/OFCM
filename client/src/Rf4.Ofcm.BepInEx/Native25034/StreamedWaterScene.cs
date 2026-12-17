using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

// A private derived scene, not a native patch: the installed pack, the game's
// BuildSettings and every other destination stay read-only. Only launch the
// framework's own tool; the author supplies data, never a command or script.
internal static class StreamedWaterScene
{
    private static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }

    internal static string Prepare(MapContentDefinition map, string verifiedSource, Action<string> log)
    {
        var game = global::BepInEx.Paths.GameRootPath;
        var tools = Path.Combine(game, "tools", "ofcm", "scene");
        var python = Path.Combine(tools, "python.exe");
        var compiler = Path.Combine(tools, "ofcm_water_scene.py");
        if (!File.Exists(python) || !File.Exists(compiler))
            throw new FileNotFoundException("未安装 OFCM 独立场景工具，请检查客户端框架。");

        var zone = WaterRoutes.Describe(map);
        using var json = JsonDocument.Parse(map.DataJson);
        var input = new
        {
            compiler = Hash(compiler),
            dependencies = Hash(Path.Combine(tools, "requirements-win-x64.txt")),
            scripts = Hash(Path.Combine(UnityEngine.Application.dataPath, "globalgamemanagers.assets")),
            layout = Hash(Path.Combine(UnityEngine.Application.dataPath, "level5")),
            runtime = UnityEngine.Application.unityVersion,
            key = map.MapKey,
            path = map.SceneAssetPath,
            sha256 = map.BundleMetadata.Sha256!.ToLowerInvariant(),
            bounds = new[] { zone.X, zone.Z, zone.Width, zone.Height },
            spawn = json.RootElement.GetProperty("spawn").GetProperty("position")
                .EnumerateArray().Select(n => n.GetDouble()).ToArray()
        };
        var payload = JsonSerializer.SerializeToUtf8Bytes(input);
        var id = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var directory = Path.Combine(global::BepInEx.Paths.BepInExRootPath, "cache", "OFCM", "water", id);
        Directory.CreateDirectory(directory);
        var scene = Path.Combine(directory, "scene.bundle");
        var receipt = Path.Combine(directory, "scene.sha256");
        if (File.Exists(scene) && File.Exists(receipt) &&
            new FileInfo(receipt).Length == 64 && File.ReadAllText(receipt) == Hash(scene))
        {
            log($"Ready from water cache: {map.MapKey}.");
            return scene;
        }

        var draft = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        var request = new
        {
            input.key, input.path, input.sha256, input.bounds, input.spawn,
            player = UnityEngine.Application.dataPath,
            source = verifiedSource, output = draft
        };
        try
        {
            var start = new ProcessStartInfo(python)
            {
                WorkingDirectory = tools, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                ArgumentList = { "-I", "-B", compiler }
            };
            using var process = Process.Start(start) ?? throw new IOException("无法启动 OFCM 场景工具。");
            var result = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(JsonSerializer.Serialize(request));
            process.StandardInput.Close();
            if (!process.WaitForExit(90_000))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                throw new TimeoutException("准备独立场景超时。");
            }
            if (process.ExitCode != 0)
                throw new InvalidDataException(errors.GetAwaiter().GetResult().Trim().Split('\n').Last());
            var hash = result.GetAwaiter().GetResult().Trim();
            if (hash.Length != 64 || hash != Hash(draft))
                throw new InvalidDataException("独立场景校验失败。");
            File.Move(draft, scene, true);
            File.WriteAllText(receipt, hash);
            log($"Prepared streamed water: {map.MapKey}, {id}.");
            return scene;
        }
        finally
        {
            File.Delete(draft);
        }
    }
}
