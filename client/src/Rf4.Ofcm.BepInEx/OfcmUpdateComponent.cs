using UnityEngine;

namespace Rf4.Ofcm.BepInEx;

public sealed class OfcmUpdateComponent : MonoBehaviour
{
    internal static Action? Tick { get; set; }
#if OFCM_RF4_25034
    private void OnApplicationFocus(bool focused)
    {
        if (!focused) WaterFleet.SuspendInput();
    }

    private void FixedUpdate() => WaterFleet.Step();
    private void LateUpdate() => WaterFleet.Seat();
#endif

    private void Update()
    {
        Tick?.Invoke();
    }
}
