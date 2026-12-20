namespace Rf4.Ofcm.BepInEx;

// The scene component and level catalogue use distinct enums in 4.0.25034.
// Scene values: level_001_lake (fshop_trigger, shop_trigger, hshop_interact,
// door_interact); catalogue values: shop_kind_defs, fields of ffnjofkofke.
internal readonly record struct NativeCounter(lcjoplghgif Scene, dfmdijhehod Catalogue)
{
    internal static NativeCounter For(string? channel) => channel switch
    {
        "fishing" => new((lcjoplghgif)0, (dfmdijhehod)0),
        "food" => new((lcjoplghgif)1, (dfmdijhehod)1),
        "tools" => new((lcjoplghgif)7, (dfmdijhehod)6),
        "administration" => new((lcjoplghgif)5, (dfmdijhehod)3),
        // Native RF4 BoatStation is a Shop with scene/catalogue enum value 4.
        "boatstation" => new((lcjoplghgif)4, (dfmdijhehod)4),
        _ => throw new InvalidDataException("未知的水域商店类型："+channel)
    };
}
