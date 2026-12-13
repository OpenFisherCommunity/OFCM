using Rf4.Ofcm.Api;

namespace Starter;

public sealed class Mod : Rf4ModBase
{
    public override void OnLoad(IModContext context)
    {
        context.Logger.Info($"Loaded {context.ModId}");
    }
}
