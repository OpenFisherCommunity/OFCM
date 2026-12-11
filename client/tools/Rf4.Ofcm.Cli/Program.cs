using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

return CliMain(args);

static int CliMain(string[] args)
{
    if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
    {
        PrintUsage();
        return args.Length == 0 ? 1 : 0;
    }

    var command = args[0];
    if (string.Equals(command, "native", StringComparison.OrdinalIgnoreCase))
    {
        return Native(args);
    }

    if (args.Length < 2)
    {
        Console.Error.WriteLine("Missing mods directory.");
        PrintUsage();
        return 2;
    }

    var modsDirectory = Path.GetFullPath(args[1]);
    var gameVersion = ReadOption(args, "--game-version") ?? "4.0.25034";

    return command switch
    {
        "list" => ListMods(modsDirectory, gameVersion),
        "enable" => SetModEnabled(modsDirectory, args, enabled: true),
        "disable" => SetModEnabled(modsDirectory, args, enabled: false),
        "validate" => Validate(modsDirectory, gameVersion),
        "manifest" => WriteContentManifest(modsDirectory, gameVersion),
        "run" => Run(modsDirectory, gameVersion),
        _ => Unknown(command)
    };
}


static int Native(string[] args)
{
    if (args.Length < 2)
    {
        Console.Error.WriteLine("Usage: native <plan|apply|verify|restore> [mods-dir] --game-dir <game-dir>");
        return 2;
    }

    var action = args[1].ToLowerInvariant();
    var gameVersion = ReadOption(args, "--game-version") ?? "4.0.25034";
    var gameDirectory = ReadOption(args, "--game-dir") ?? Environment.GetEnvironmentVariable("RF4_GAME_DIR");
    if (string.IsNullOrWhiteSpace(gameDirectory))
    {
        Console.Error.WriteLine("Missing --game-dir (or RF4_GAME_DIR).");
        return 2;
    }

    if (action == "verify")
    {
        var messages = NativeClientPatchService.Verify(gameDirectory);
        foreach (var message in messages)
        {
            Console.WriteLine($"  {message}");
        }
        return messages.All(message => message.StartsWith("ok ", StringComparison.Ordinal)) ? 0 : 1;
    }

    if (action == "restore")
    {
        var result = NativeClientPatchService.Restore(gameDirectory);
        foreach (var message in result.Messages)
        {
            Console.WriteLine($"  {message}");
        }
        Console.WriteLine(result.Ok ? "NATIVE PATCH RESTORED" : "NATIVE PATCH RESTORE FAILED");
        return result.Ok ? 0 : 1;
    }

    if (action is not ("plan" or "apply") || args.Length < 3)
    {
        Console.Error.WriteLine($"Unknown or incomplete native action: {action}");
        return 2;
    }

    var modsDirectory = Path.GetFullPath(args[2]);
    var plan = NativeClientPatchService.Plan(
        modsDirectory,
        gameDirectory,
        gameVersion,
        OfcmApi.ParsedVersion);
    if (plan.HasBlockingIssues)
    {
        PrintNativePlan(plan);
        return 1;
    }

    var python = ReadOption(args, "--python") ??
                 Environment.GetEnvironmentVariable("OFCM_PYTHON") ??
                 "python";
    var sceneTool = ReadOption(args, "--scene-tool") ??
                    Environment.GetEnvironmentVariable("OFCM_SCENE_TOOL") ??
                    FindDefaultSceneTool();
    var prepared = NativeSceneMergeService.Prepare(
        plan,
        gameDirectory,
        python,
        sceneTool,
        persistBindings: action == "apply");
    foreach (var message in prepared.Messages)
    {
        Console.WriteLine($"  {message}");
    }
    if (!prepared.Ok)
    {
        return 1;
    }
    plan = prepared.Plan;
    PrintNativePlan(plan);
    if (action == "plan")
    {
        return 0;
    }

    var apply = NativeClientPatchService.Apply(plan, gameDirectory);
    foreach (var message in apply.Messages)
    {
        Console.WriteLine($"  {message}");
    }
    Console.WriteLine(apply.Ok
        ? apply.Changed ? "NATIVE PATCH APPLIED" : "NATIVE PATCH ALREADY CURRENT"
        : "NATIVE PATCH FAILED");
    return apply.Ok ? 0 : 1;
}

static void PrintNativePlan(NativeClientPatchPlan plan)
{
    Console.WriteLine(
        $"Native plan: files={plan.Files.Count}, legacyScenes={plan.BuildScenes.Count}, " +
        $"managedScenes={plan.ManagedScenes.Count}, region={plan.Region ?? "<none>"}");
    foreach (var file in plan.Files)
    {
        Console.WriteLine($"  {file.Status,-14} {file.OwnerModId} {file.TargetRelativePath}");
        if (!string.IsNullOrWhiteSpace(file.Message))
        {
            Console.WriteLine($"    {file.Message}");
        }
    }
    foreach (var scene in plan.BuildScenes)
    {
        Console.WriteLine(
            $"  SCENE          {scene.OwnerModId} index={scene.SceneBuildIndex} " +
            $"{scene.SceneName} <- {scene.SceneFile}");
    }
    foreach (var scene in plan.ManagedScenes.OrderBy(scene => scene.BuildIndex))
    {
        Console.WriteLine(
            $"  MANAGED-SCENE  {scene.OwnerModId} index={scene.BuildIndex} " +
            $"{scene.SceneName} -> {scene.TargetRelativePath}");
    }
    foreach (var issue in plan.Issues)
    {
        Console.WriteLine($"  ISSUE {issue}");
    }
}

static string FindDefaultSceneTool()
{
    var fromBuild = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory,
        "..",
        "..",
        "..",
        "..",
        "native",
        "ofcm_native_scene.py"));
    if (File.Exists(fromBuild))
    {
        return fromBuild;
    }
    return Path.GetFullPath(Path.Combine(
        Environment.CurrentDirectory,
        "client",
        "tools",
        "native",
        "ofcm_native_scene.py"));
}

static int ListMods(string modsDirectory, string gameVersion)
{
    var discovery = ModDiscovery.Discover(modsDirectory);
    var disabled = ModControlFile.LoadDisabledModIds(modsDirectory);
    foreach (var manifest in discovery.Manifests.OrderBy(manifest => manifest.Id, StringComparer.Ordinal))
    {
        var effectiveEnabled = manifest.Enabled && !disabled.Contains(manifest.Id);
        Console.WriteLine(
            $"{(effectiveEnabled ? "ENABLED " : "DISABLED")} {manifest.Id} {manifest.Version} " +
            $"game={manifest.GameVersion} api={manifest.ApiVersion}");
    }

    foreach (var issue in discovery.Issues)
    {
        Console.WriteLine($"ISSUE {issue}");
    }

    if (discovery.Manifests.Count == 0)
    {
        Console.WriteLine("No mod manifests found.");
    }

    return discovery.Issues.Count == 0 ? 0 : 1;
}

static int SetModEnabled(string modsDirectory, string[] args, bool enabled)
{
    if (args.Length < 3)
    {
        Console.Error.WriteLine("Missing mod id.");
        return 2;
    }

    var modId = args[2];
    var discovery = ModDiscovery.Discover(modsDirectory);
    if (!discovery.Manifests.Any(manifest => string.Equals(manifest.Id, modId, StringComparison.Ordinal)))
    {
        Console.Error.WriteLine($"Mod not found: {modId}");
        return 1;
    }

    ModControlFile.SetEnabled(modsDirectory, modId, enabled);
    Console.WriteLine($"{(enabled ? "Enabled" : "Disabled")} {modId}");
    return 0;
}

static int Validate(string modsDirectory, string gameVersion)
{
    var discovery = ModDiscovery.Discover(modsDirectory);
    var disabled = ModControlFile.LoadDisabledModIds(modsDirectory);
    var effectiveManifests = discovery.Manifests
        .Select(manifest => disabled.Contains(manifest.Id) ? manifest.WithEnabled(false) : manifest)
        .ToList();
    var resolution = new DependencyResolver().Resolve(
        effectiveManifests,
        gameVersion,
        OfcmApi.ParsedVersion);

    Console.WriteLine($"Manifests: {discovery.Manifests.Count}");
    Console.WriteLine($"Disabled:  {disabled.Count}");
    Console.WriteLine($"Loadable:  {resolution.Ordered.Count}");
    foreach (var manifest in resolution.Ordered)
    {
        Console.WriteLine($"  ORDER {manifest.Id} {manifest.Version}");
    }

    var issues = discovery.Issues.Concat(resolution.Issues).ToList();
    foreach (var issue in issues)
    {
        Console.WriteLine($"  ISSUE {issue}");
    }

    return issues.Count == 0 ? 0 : 1;
}

static int WriteContentManifest(string modsDirectory, string gameVersion)
{
    using var host = new OfcmHost(new OfcmHostOptions(modsDirectory) { GameVersion = gameVersion });
    var result = host.Load();
    if (result.HasIssues)
    {
        foreach (var issue in result.Issues)
        {
            Console.Error.WriteLine(issue);
        }
    }

    var manifest = host.CreateContentManifest();
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(
        new
        {
            manifest.ApiVersion,
            manifest.Sha256,
            Mods = manifest.Mods.Select(mod => new
            {
                mod.Id,
                mod.Version
            }),
            Capabilities = manifest.Capabilities,
            Items = manifest.Items.Select(item => new
            {
                item.Id,
                item.SystemId,
                item.DisplayName,
                item.CategoryId,
                item.NumericId,
                item.ConfigType,
                item.ConfigFields,
                item.ServerAttributesJson
            }),
            Content = manifest.Content.Select(entry => new
            {
                entry.Id,
                entry.OwnerModId,
                entry.Kind,
                entry.DisplayName,
                entry.Properties
            }),
            ChatCommands = manifest.ChatCommands.Select(command => new
            {
                command.Name,
                command.Description,
                command.Aliases,
                command.Usage,
                command.OwnerModId
            })
        },
        new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    return result.HasIssues ? 1 : 0;
}

static int Run(string modsDirectory, string gameVersion)
{
    var logDirectory = Path.Combine(modsDirectory, ".ofcm");
    Directory.CreateDirectory(logDirectory);

    using var logger = new OfcmLogger(
        Console.Out,
        Path.Combine(logDirectory, "ofcm.log"),
        OfcmLogLevel.Debug);

    var options = new OfcmHostOptions(modsDirectory)
    {
        GameVersion = gameVersion
    };

    using var host = new OfcmHost(options, logger);
    var result = host.Load();

    Console.WriteLine();
    Console.WriteLine("Load order:");
    foreach (var id in result.LoadOrder)
    {
        Console.WriteLine($"  {id}");
    }

    var contentManifest = host.CreateContentManifest();
    Console.WriteLine($"Content SHA256: {contentManifest.Sha256}");
    Console.WriteLine($"Registered content: {host.Content.All.Count}");
    Console.WriteLine(
        $"Typed content: items={host.Content.Items.Count}, gears={host.Content.Gears.Count}, " +
        $"maps={host.Content.Maps.Count}, assets={host.Content.Assets.Count}");
    foreach (var content in host.Content.All)
    {
        Console.WriteLine($"  {content.Id} [{content.Kind}] {content.DisplayName}");
    }

    foreach (var issue in result.Issues)
    {
        Console.WriteLine($"  ISSUE {issue}");
    }

    if (result.LoadedMods.Count == 0)
    {
        Console.Error.WriteLine("No mods were loaded.");
        return 1;
    }

    host.NotifyGameReady();
    host.StartSession(new DemoSession());
    if (host.TryExecuteChatCommand("!sample cli", out var command, out var commandResult))
    {
        Console.WriteLine($"Chat command: {command!.CommandName} -> {commandResult!.Response}");
    }
    host.EndSession();
    host.Shutdown();
    return result.HasIssues ? 1 : 0;
}

static string? ReadOption(string[] args, string name)
{
    for (var index = 2; index < args.Length - 1; index++)
    {
        if (string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase))
        {
            return args[index + 1];
        }
    }

    return null;
}

static int Unknown(string command)
{
    Console.Error.WriteLine($"Unknown command: {command}");
    PrintUsage();
    return 2;
}

static void PrintUsage()
{
    Console.WriteLine("OFCM CLI");
    Console.WriteLine("  list    <mods-dir>");
    Console.WriteLine("  enable  <mods-dir> <mod-id>");
    Console.WriteLine("  disable <mods-dir> <mod-id>");
    Console.WriteLine("  validate <mods-dir> [--game-version 4.0.25034]");
    Console.WriteLine("  manifest <mods-dir> [--game-version 4.0.25034]");
    Console.WriteLine("  run      <mods-dir> [--game-version 4.0.25034]");
    Console.WriteLine("  native plan    <mods-dir> --game-dir <game-dir> [--python <python-exe>]");
    Console.WriteLine("  native apply   <mods-dir> --game-dir <game-dir> [--python <python-exe>]");
    Console.WriteLine("  native verify  --game-dir <game-dir>");
    Console.WriteLine("  native restore --game-dir <game-dir>");
}

internal sealed class DemoSession : ISessionContext
{
    public string SessionId => "ofcm-demo-session";
    public string PlayerId => "local-player";
    public string ServerEndpoint => "127.0.0.1:mock";
    public bool IsPrivateServer => true;
}
