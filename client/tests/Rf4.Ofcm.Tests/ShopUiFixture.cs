using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

// Drive the production shop adapter without loading the Unity canvas.
internal sealed class OfcmOverlayUi
{
    public Action<string>? PurchaseRequested { get; set; }
    public bool IsAvailable => true;
    public void ShowShop(string payload) { }
    public void ShowNotification(string message, float seconds = 0) { }
    public void ShowInteractionPrompt(OfcmInteractionPresentation prompt) { }
    public void ShowDemo() { }
    public void ClearPanels() { }
}
