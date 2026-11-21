using UnityEngine;

namespace Rf4.Ofcm.BepInEx;

public sealed class OfcmUpdateComponent : MonoBehaviour
{
    internal static Action? Tick { get; set; }

    private void Update()
    {
        Tick?.Invoke();
    }
}
