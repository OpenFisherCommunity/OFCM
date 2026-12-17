#if !SDK_TOOL
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

internal static class RuntimeDoctor
{
    private sealed record Requirements(string GameVersion, string[] RequiredInterop);
    private sealed record Finding(string Code, string Message, string? Path = null, string? ModId = null);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Requirements Required = LoadRequirements();
    internal static string GameVersion => Required.GameVersion;

    private static Requirements LoadRequirements()
    {
        using var input = typeof(RuntimeDoctor).Assembly.GetManifestResourceStream("runtime-requirements.json")!;
        return JsonSerializer.Deserialize<Requirements>(input, Json)!;
    }

    private const string ApiPath = "BepInEx/plugins/OFCM/Rf4.Ofcm.Api.dll";

    // Inspect the target copy without binding it into the tool's load context.
    private static string? ReadInstalledApi(string path)
    {
        using var file = File.OpenRead(path);
        using var pe = new PEReader(file);
        if (!pe.HasMetadata) return null;
        var metadata = pe.GetMetadataReader();
        if (!metadata.IsAssembly || metadata.GetString(metadata.GetAssemblyDefinition().Name) != "Rf4.Ofcm.Api")
            return null;
        foreach (var handle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(handle);
            if (metadata.GetString(type.Namespace) != "Rf4.Ofcm.Api" || metadata.GetString(type.Name) != nameof(OfcmApi))
                continue;
            foreach (var fieldHandle in type.GetFields())
            {
                var field = metadata.GetFieldDefinition(fieldHandle);
                if (metadata.GetString(field.Name) != nameof(OfcmApi.CurrentVersion) || field.GetDefaultValue().IsNil)
                    continue;
                var constant = metadata.GetConstant(field.GetDefaultValue());
                if (constant.TypeCode != ConstantTypeCode.String) return null;
                var blob = metadata.GetBlobReader(constant.Value);
                if (blob.Length is 0 or > 128 || blob.Length % 2 != 0) return null;
                var value = blob.ReadUTF16(blob.Length);
                return Version.TryParse(value, out _) ? value : null;
            }
        }
        return null;
    }

    public static int Execute(string[] args)
    {
        var json = args.Contains("--json");
        var runtimeOnly = args.Contains("--runtime-only");
        var findings = new List<Finding>();
        string? version = null;
        string? installedApiVersion = null;
        ModValidation? mods = null;
        int Finish(int status)
        {
            if (json)
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    schema = 1, ok = status == 0, apiVersion = OfcmApi.CurrentVersion, installedApiVersion,
                    supportedGameVersion = GameVersion, gameVersion = version, runtimeOnly,
                    mods = mods == null ? null : new
                    {
                        mods.Manifests, mods.Disabled,
                        order = mods.Ordered.Select(m => new { m.Id, m.Version })
                    },
                    issues = findings
                }, Json));
            }
            else
            {
                foreach (var f in findings) Console.Error.WriteLine(f.Message);
                mods?.Print();
            }
            return status;
        }

        string? directory = null;
        var flags = new HashSet<string>();
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] is "--json" or "--runtime-only" && flags.Add(args[i])) continue;
            if (args[i] == "--game-dir" && directory == null && i + 1 < args.Length &&
                !string.IsNullOrWhiteSpace(args[i + 1]) && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                directory = args[++i];
                continue;
            }
            findings.Add(new("usage", "Expected doctor [--game-dir <game-dir>] [--runtime-only] [--json]."));
            return Finish(2);
        }

        string root;
        try { root = directory == null ? Installation.DefaultRoot : Path.GetFullPath(directory); }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
        {
            findings.Add(new("game.directory", "Invalid game directory."));
            return Finish(1);
        }
        if (!Directory.Exists(root))
        {
            findings.Add(new("game.directory", "Game directory not found."));
            return Finish(1);
        }

        void Check(string code, string file)
        {
            if (!File.Exists(Path.Combine(root, file))) findings.Add(new(code, $"Missing: {file}", file));
        }
        Check("game.missing", "rf4_x64.exe");
        try { using var baseline = GameBaseline.OpenVerified(root, GameVersion); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            findings.Add(new("game.assembly", $"Cannot verify GameAssembly.dll: {e.Message}", GameBaseline.AssemblyName));
        }
        foreach (var file in new[] { "winhttp.dll", "doorstop_config.ini", "dotnet/coreclr.dll",
            "BepInEx/core/BepInEx.Unity.IL2CPP.dll", ApiPath,
            "BepInEx/plugins/OFCM/Rf4.Ofcm.Core.dll", "BepInEx/plugins/OFCM/Rf4.Ofcm.BepInEx.dll" })
            Check("framework.missing", file);
        var apiFile = Path.Combine(root, ApiPath);
        if (File.Exists(apiFile))
        {
            try { installedApiVersion = ReadInstalledApi(apiFile); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException
                or ArgumentException or InvalidOperationException)
            {
                // An unreadable assembly and a missing constant both prevent version verification.
                installedApiVersion = null;
            }
            if (installedApiVersion == null)
                findings.Add(new("framework.api.invalid", $"Cannot verify the installed API: {ApiPath}", ApiPath));
            else if (installedApiVersion != OfcmApi.CurrentVersion)
                findings.Add(new("framework.api.version",
                    $"Installed API {installedApiVersion} differs from the tool API {OfcmApi.CurrentVersion}.", ApiPath));
        }
        foreach (var dll in Required.RequiredInterop)
            Check("interop.missing", "BepInEx/interop/" + dll);
        if (!runtimeOnly)
        {
            Check("playerTools.missing", "tools/ofcm/scene/python.exe");
            Check("playerTools.missing", "tools/ofcm/scene/ofcm_native_scene.py");
            Check("playerTools.missing", "tools/ofcm/scene/ofcm_rebase.py");
            Check("playerTools.missing", "tools/ofcm/scene/ofcm_water_scene.py");
            Check("playerTools.missing", "tools/ofcm/scene/requirements-win-x64.txt");
        }

        OfcmSafetyDecision policy;
        try
        {
            (version, policy) = Installation.ReadConfig(root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            var missing = e is FileNotFoundException or DirectoryNotFoundException;
            findings.Add(new(missing ? "config.missing" : "config.invalid",
                $"Cannot read loader configuration: {Installation.ConfigPath}", Installation.ConfigPath));
            return Finish(1);
        }
        if (!policy.Allowed)
        {
            var code = policy.Failure switch
            {
                OfcmSafetyFailure.Disabled => "config.disabled",
                OfcmSafetyFailure.MissingPrivateServerAcknowledgement => "policy.acknowledgement",
                _ => "mods.directory"
            };
            findings.Add(new(code, policy.Message));
            return Finish(1);
        }
        if (!json) Console.WriteLine($"Game: {root} ({version})\nMods: {policy.ModsDirectory}");
        if (version != GameVersion)
            findings.Add(new("game.version", $"Expected configured GameVersion {GameVersion}, found '{version}'."));
        if (!Directory.Exists(policy.ModsDirectory))
            findings.Add(new("mods.directory", "Missing ModsDirectory. Check the configuration first."));
        else if (!string.IsNullOrWhiteSpace(version))
        {
            try
            {
                mods = ModValidation.Inspect(policy.ModsDirectory, version);
                if (json)
                    foreach (var issue in mods.Issues)
                        findings.Add(new("mods." + issue.Stage, issue.Message, ModId: issue.ModId));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                findings.Add(new("mods.read", "Cannot read the mods directory or control file."));
            }
        }
        return Finish(findings.Count == 0 && mods is { Issues.Count: 0 } ? 0 : 1);
    }
}
#endif
