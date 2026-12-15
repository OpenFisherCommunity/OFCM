namespace Rf4.Ofcm.BepInEx;

// IL2CPP can share a native implementation between closed generic methods.
// Patching one concrete type can therefore affect unrelated asset requests.
internal readonly record struct AssetLoaderPlan(bool Metadata, bool Minimap, bool Generic, bool Resources)
{
    internal static AssetLoaderPlan Create(bool hasOverrides, bool hasMinimap, bool hasMapOverrides,
        bool enableLegacyGeneric = false) =>
        new(hasOverrides || hasMinimap, hasMinimap,
            enableLegacyGeneric && hasOverrides, enableLegacyGeneric && (hasMapOverrides || hasMinimap));
}
