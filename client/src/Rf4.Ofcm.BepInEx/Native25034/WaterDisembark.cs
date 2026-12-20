namespace Rf4.Ofcm.BepInEx;

// Standing on a hull and standing beside it are distinct interactions.
// Keep the limits tied to NativeSkiff's hull, bow and transom colliders.
internal static class WaterDisembark
{
    internal enum Action { Look, Helm, Ashore }

    internal static bool OnDeck(bool large, float x, float y, float z)
    {
        if (y < .08f || y > .89f) return false;
        if (!large) return Math.Abs(x) <= .96f && z >= -2.16f && z <= 1.96f;
        if (z < -3.84f || z > 3.47f) return false;
        return Math.Abs(x) <= (z < -3.42f || z > 2.32f ? .76f : 1.13f);
    }

    // Looking down at the helm must still allow driving when moored stern
    // first. Looking across it at the walkway lets the fisher step ashore.
    internal static Action Choose(bool landing, float helmDot, float pitch)
    {
        bool helm = helmDot >= .74f;
        if (helm && pitch < -.55f) return Action.Helm;
        if (landing) return Action.Ashore;
        return helm ? Action.Helm : Action.Look;
    }
}
