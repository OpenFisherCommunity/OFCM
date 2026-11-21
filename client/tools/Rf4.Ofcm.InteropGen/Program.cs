using AssetRipper.Primitives;
using Cpp2IL.Core;
using Cpp2IL.Core.Api;
using Cpp2IL.Core.InstructionSets;
using Cpp2IL.Core.OutputFormats;
using Cpp2IL.Core.ProcessingLayers;
using Il2CppInterop.Common;
using Il2CppInterop.Generator;
using Il2CppInterop.Generator.Runners;
using LibCpp2IL;
using Microsoft.Extensions.Logging;

if (args.Length < 4)
{
    Console.Error.WriteLine("Usage: Rf4.Ofcm.InteropGen <GameAssembly.dll> <global-metadata.dat> <unity-libs-dir> <output-dir> [unity-version]");
    return 2;
}

var gameAssembly = Path.GetFullPath(args[0]);
var metadata = Path.GetFullPath(args[1]);
var unityLibs = Path.GetFullPath(args[2]);
var output = Path.GetFullPath(args[3]);
var unityVersionText = args.Length > 4 ? args[4] : "2022.3.62f3";

if (!File.Exists(gameAssembly))
{
    Console.Error.WriteLine($"GameAssembly not found: {gameAssembly}");
    return 2;
}

if (!File.Exists(metadata))
{
    Console.Error.WriteLine($"Metadata not found: {metadata}");
    return 2;
}

if (!Directory.Exists(unityLibs))
{
    Console.Error.WriteLine($"Unity libs directory not found: {unityLibs}");
    return 2;
}

Directory.CreateDirectory(output);

try
{
    var unityVersion = UnityVersion.Parse(unityVersionText);
    InstructionSetRegistry.RegisterInstructionSet<X86InstructionSet>(DefaultInstructionSets.X86_64);
    Console.WriteLine($"Loading Cpp2IL: unity={unityVersion}, game={gameAssembly}");
    Cpp2IlApi.InitializeLibCpp2Il(gameAssembly, metadata, unityVersion);

    var layers = new List<Cpp2IlProcessingLayer>
    {
        new AttributeInjectorProcessingLayer()
    };

    foreach (var layer in layers)
    {
        layer.PreProcess(Cpp2IlApi.CurrentAppContext, layers);
    }

    foreach (var layer in layers)
    {
        layer.Process(Cpp2IlApi.CurrentAppContext);
    }

    Console.WriteLine("Building dummy assemblies...");
    var sourceAssemblies = new AsmResolverDllOutputFormatDefault()
        .BuildAssemblies(Cpp2IlApi.CurrentAppContext);
    Console.WriteLine($"Built {sourceAssemblies.Count} source assemblies.");

    Cpp2IlApi.ResetInternalState();

    using var loggerFactory = LoggerFactory.Create(_ => { });
    var options = new GeneratorOptions
    {
        Source = sourceAssemblies,
        OutputDir = output,
        UnityBaseLibsDir = unityLibs,
        GameAssemblyPath = null,
        Parallel = true,
        NoXrefCache = true
    };

    Console.WriteLine($"Generating interop into {output}");
    Il2CppInteropGenerator.Create(options)
        .AddLogger(loggerFactory.CreateLogger("InteropGen"))
        .AddInteropAssemblyGenerator()
        .Run();

    Console.WriteLine("Interop generation completed.");
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception);
    return 1;
}
