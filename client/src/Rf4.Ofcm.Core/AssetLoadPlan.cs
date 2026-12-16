using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public enum AssetLoadType { Untyped, Sprite, Texture2D, AudioClip, GameObject }

/// <summary>Unity load request shared by content preflight and the bundle loader.</summary>
public static class AssetLoadPlan
{
    // A single container path can expose both a Sprite and its Texture2D.
    public static AssetLoadType For(AssetContentKind kind, string path) => kind switch
    {
        AssetContentKind.UiSprite => AssetLoadType.Sprite,
        AssetContentKind.UiTexture or AssetContentKind.ItemTexture => AssetLoadType.Texture2D,
        AssetContentKind.AudioClip => AssetLoadType.AudioClip,
        _ when path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) => AssetLoadType.GameObject,
        _ => AssetLoadType.Untyped
    };
}
