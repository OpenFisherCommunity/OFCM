using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

try
{
    return CliMain(args);
}
catch (Exception error)
{
    Console.Error.WriteLine($"OFCM: {error.Message}");
    return 1;
}

static int CliMain(string[] args)
{
    if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
    {
        PrintUsage();
        return args.Length == 0 ? 1 : 0;
    }

    var command = args[0];
#if !PLAYER
    if (command is "pack" or "new" or "check" or "build")
    {
        return AuthorTools.Execute(args);
    }
#endif
#if !SDK_TOOL
    if (command is "doctor" or "prepare")
    {
        return Installation.Execute(args, Native);
    }
    if (string.Equals(command, "native", StringComparison.OrdinalIgnoreCase) &&
        !(args.Length > 1 && args[1].Equals("prepare", StringComparison.OrdinalIgnoreCase)))
    {
        return Native(args);
    }
#endif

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
#if !SDK_TOOL
        "enable" => SetModEnabled(modsDirectory, args, enabled: true),
        "disable" => SetModEnabled(modsDirectory, args, enabled: false),
#endif
        "validate" => Validate(modsDirectory, gameVersion, args.Contains("--json")),
#if !PLAYER
        "manifest" => WriteContentManifest(modsDirectory, gameVersion),
        "run" => Run(modsDirectory, gameVersion),
#endif
        _ => Unknown(command)
    };
}


#if !SDK_TOOL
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

    if (!Directory.Exists(gameDirectory))
    {
        throw new DirectoryNotFoundException(gameDirectory);
    }
    using var baseline = action is "prepare" or "apply" ? GameBaseline.OpenVerified(gameDirectory, gameVersion) : null;
    using var operation = Installation.Lock(gameDirectory, action);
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

    if (action is not ("plan" or "apply" or "prepare") || args.Length < 3)
    {
        Console.Error.WriteLine($"Unknown or incomplete native action: {action}");
        return 2;
    }

    var modsDirectory = Path.GetFullPath(args[2]);
    var plan = NativeClientPatchService.Plan(
        modsDirectory,
        gameDirectory,
        gameVersion,
        OfcmApi.ParsedVersion,
        againstOriginal: action == "prepare");
    if (plan.HasBlockingIssues)
    {
        PrintNativePlan(plan);
        return 1;
    }

    var scene = Path.Combine(AppContext.BaseDirectory, "scene");
#if PLAYER
    var python = Path.Combine(scene, "python.exe");
    var sceneTool = Path.Combine(scene, "ofcm_native_scene.py");
#else
    var python = ReadOption(args, "--python") ?? Environment.GetEnvironmentVariable("OFCM_PYTHON") ??
                 (File.Exists(Path.Combine(scene, "python.exe")) ? Path.Combine(scene, "python.exe") : "python");
    var sceneTool = ReadOption(args, "--scene-tool") ?? Environment.GetEnvironmentVariable("OFCM_SCENE_TOOL") ??
                    (File.Exists(Path.Combine(scene, "ofcm_native_scene.py"))
                        ? Path.Combine(scene, "ofcm_native_scene.py") : FindDefaultSceneTool());
#endif
    var bundleTool = Path.Combine(scene, "ofcm_rebase.py");
#if !PLAYER
    if (!File.Exists(bundleTool))
        bundleTool = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(FindDefaultSceneTool())!, "..", "bundle", "ofcm_rebase.py"));
#endif
    if (action == "prepare" && NativeBundleMergeService.IsCurrent(plan, gameDirectory))
    {
        PrintNativePlan(plan);
        Console.WriteLine("NATIVE PATCH ALREADY CURRENT");
        return 0;
    }
    using var bundles = NativeBundleMergeService.Prepare(plan, gameDirectory, python, bundleTool);
    plan = bundles.Plan;
    var prepared = NativeSceneMergeService.Prepare(
        plan,
        gameDirectory,
        python,
        sceneTool,
        persistBindings: action != "plan");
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

    var apply = action == "prepare"
        ? NativeClientPatchService.Reconcile(plan, gameDirectory)
        : NativeClientPatchService.Apply(plan, gameDirectory);
    foreach (var message in apply.Messages)
    {
        Console.WriteLine($"  {message}");
    }
    Console.WriteLine(!apply.Ok ? "NATIVE PATCH FAILED"
        : !apply.Changed ? "NATIVE PATCH ALREADY CURRENT"
        : plan.Files.All(file => file.Status != NativePatchStatuses.Pending) ? "NATIVE PATCH RESTORED"
        : "NATIVE PATCH APPLIED");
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

#if !PLAYER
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

#endif
#endif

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

#if !SDK_TOOL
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

#endif

static int Validate(string modsDirectory, string gameVersion, bool json)
{
    var checks = ModValidation.Inspect(modsDirectory, gameVersion);
    checks.Print(json);
    return checks.Issues.Count == 0 ? 0 : 1;
}

#if !PLAYER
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

#endif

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
    Console.WriteLine("OFCM - offline simulator only");
    Console.WriteLine("  list <mods-dir> [--game-version <version>]");
    Console.WriteLine("  validate <mods-dir> [--game-version <version>] [--json]");
#if !SDK_TOOL
    Console.WriteLine("  doctor [--game-dir <game-dir>] [--runtime-only] [--json]");
    Console.WriteLine("  prepare [--game-dir <game-dir>]");
    Console.WriteLine("  enable | disable <mods-dir> <mod-id>");
    Console.WriteLine("  native plan | apply <mods-dir> --game-dir <game-dir>");
    Console.WriteLine("  native verify | restore --game-dir <game-dir>");
#endif
#if !PLAYER
    Console.WriteLine("  new <mod-id> <empty-directory> [--template managed|declarative]");
    Console.WriteLine("  check <staged-mod-directory|mod.zip> [--sha256 <zip-hash>] [--json]");
    Console.WriteLine("  build <project-directory|project.csproj> <output.zip> [--hub-compatible] [--json] (trusted projects only)");
    Console.WriteLine("  pack <staged-mod-directory> <output.zip> [--hub-compatible] [--json]");
    Console.WriteLine("  manifest | run <mods-dir> (executes trusted mod code)");
#endif
}

#if !PLAYER
internal sealed class DemoSession : ISessionContext
{
    public string SessionId => "ofcm-demo-session";
    public string PlayerId => "local-player";
    public string ServerEndpoint => "127.0.0.1:mock";
    public bool IsPrivateServer => true;
}

#endif
