using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Logging;
using Il2CppInterop.Runtime;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal sealed class BepInExGameReadOnlyApi : IGameReadOnlyApi
{
    private readonly ReflectionSceneReader _sceneReader;
    private readonly ReflectionPlayerStateReader _playerStateReader;
    private readonly ReflectionPlayerProfileReader _playerProfileReader;
    private readonly ReflectionRigStateReader _rigStateReader;

    public BepInExGameReadOnlyApi(ManualLogSource log)
    {
        PreloadInteropAssembly(log, "Assembly-CSharp.dll");
        PreloadInteropAssembly(log, "UnityEngine.CoreModule.dll");

        _sceneReader = new ReflectionSceneReader(
            exception => log.LogWarning($"Failed to read active Unity scene through reflection: {exception}"));
        _playerStateReader = new ReflectionPlayerStateReader(
            exception => log.LogWarning($"Failed to read player state through reflection: {exception}"));
        _playerProfileReader = new ReflectionPlayerProfileReader(
            exception => log.LogWarning($"Failed to read player profile through reflection: {exception}"));
        _rigStateReader = new ReflectionRigStateReader(
            exception => log.LogWarning($"Failed to read rig state through reflection: {exception}"),
            GetNativeTypeName);
    }

    public GameApiState State =>
        Capabilities == OfcmGameCapabilities.None
            ? GameApiState.Unavailable
            : GameApiState.Available;

    public OfcmGameCapabilities Capabilities
    {
        get
        {
            var capabilities = OfcmGameCapabilities.None;
            if (_sceneReader.IsAvailable)
            {
                capabilities |= OfcmGameCapabilities.Scene;
            }

            if (_playerStateReader.IsAvailable)
            {
                capabilities |= OfcmGameCapabilities.PlayerState;
            }

            if (_playerProfileReader.IsAvailable)
            {
                capabilities |= OfcmGameCapabilities.PlayerProfile;
            }

            if (_sceneReader.IsAvailable && _playerProfileReader.IsAvailable)
            {
                capabilities |= OfcmGameCapabilities.Session;
            }

            if (_rigStateReader.IsAvailable)
            {
                capabilities |= OfcmGameCapabilities.RigState;
            }

            if (_rigStateReader.SupportsFishingPhase)
            {
                capabilities |= OfcmGameCapabilities.FishingEvents;
            }

            return capabilities;
        }
    }

    public string StatusMessage
    {
        get
        {
            var scene = _sceneReader.IsAvailable ? "scene=yes" : "scene=no";
            var player = _playerStateReader.IsAvailable ? "player=yes" : "player=no";
            var profile = _playerProfileReader.IsAvailable ? "profile=yes" : "profile=no";
            var rig = _rigStateReader.IsAvailable ? "rig=yes" : "rig=no";
            var session = _sceneReader.IsAvailable && _playerProfileReader.IsAvailable
                ? "session=yes"
                : "session=no";
            var fishing = _rigStateReader.SupportsFishingPhase ? "fishing=yes" : "fishing=no";
            return $"{scene}, {player}, {profile}, {rig}, {session}, {fishing}.";
        }
    }

    public bool TryGetPlayerState(out PlayerStateSnapshot? snapshot) =>
        _playerStateReader.TryRead(out snapshot);

    public bool TryGetPlayerProfile(out PlayerProfileSnapshot? snapshot) =>
        _playerProfileReader.TryRead(out snapshot);

    public bool TryGetRigState(out RigStateSnapshot? snapshot) =>
        _rigStateReader.TryRead(out snapshot);

    public bool TryGetScene(out SceneSnapshot? snapshot) => _sceneReader.TryRead(out snapshot);

    private static string? GetNativeTypeName(object value)
    {
        if (value is not Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase interop)
        {
            return null;
        }

        try
        {
            var classPointer = IL2CPP.il2cpp_object_get_class(interop.Pointer);
            var namePointer = IL2CPP.il2cpp_class_get_name(classPointer);
            return Marshal.PtrToStringAnsi(namePointer);
        }
        catch
        {
            return null;
        }
    }

    private static void PreloadInteropAssembly(ManualLogSource log, string fileName)
    {
        var assemblyName = Path.GetFileNameWithoutExtension(fileName);
        if (AppDomain.CurrentDomain.GetAssemblies().Any(
                assembly => string.Equals(assembly.GetName().Name, assemblyName, StringComparison.Ordinal)))
        {
            return;
        }

        var path = Path.Combine(Paths.BepInExRootPath, "interop", fileName);
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            Assembly.LoadFrom(path);
        }
        catch (Exception exception)
        {
            log.LogWarning($"Unable to preload interop assembly '{fileName}': {exception.Message}");
        }
    }
}
