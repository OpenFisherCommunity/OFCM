using System.IO;
using UnityEngine;

namespace Ofcm.Water
{
    // The same bounded, script-free authoring convention for the Unity
    // survey and the native client. Use numeric enum values on 25034.
    internal static class WaterFixtures
    {
        internal const string Quay = "OFCM_Lamps";
        internal const string Vehicle = "OFCM_DriveLamps";

        internal static void Check(Transform group, bool mobile)
        {
            if (!group) return;
            // An optional passive lens mesh follows the driver's lamp group.
            int components = group.GetComponents<Component>().Length;
            bool lenses = mobile && components == 3 &&
                          group.GetComponent<MeshFilter>() && group.GetComponent<MeshRenderer>();
            if (group.gameObject.activeSelf || group.childCount < 1 ||
                group.childCount > (mobile ? 4 : 32) ||
                (components != 1 && !lenses))
                throw new InvalidDataException("请检查灯组初始状态和数量：" + group.name);

            int beams = 0;
            for (int i = 0; i < group.childCount; i++)
            {
                var node = group.GetChild(i);
                var light = node.GetComponent<Light>();
                bool beam = light && (int)light.type == 0; // Spot
                if (!light || node.childCount != 0 || !node.gameObject.activeSelf ||
                    node.GetComponents<Component>().Length != 2 || light.cookie ||
                    (mobile && !((node.position - group.parent.position).sqrMagnitude <= 16f)) ||
                    !(light.intensity > 0 && light.intensity <= (beam ? 8f : 3f)) ||
                    !(light.range >= 1 && light.range <= (beam ? 36f : 12f)) ||
                    (beam ? !mobile || ++beams > 2 || !(light.spotAngle >= 12 && light.spotAngle <= 85)
                          : (int)light.type != 2)) // Point
                    throw new InvalidDataException("无效灯位：" + group.name + "/" + node.name);
            }
        }
    }
}
