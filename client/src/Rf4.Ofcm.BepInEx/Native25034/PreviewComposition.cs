using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rf4.Ofcm.BepInEx
{
    // This file also runs in a clean Unity Editor project, without RF4.
    // Never change a shared prefab, the live tackle or the camera owner.
    internal static class PreviewComposition
    {
        internal static void Attach(GameObject preview, GameObject prefab, bool replace)
        {
            if (!preview || !preview.scene.IsValid() || !prefab || prefab.scene.IsValid())
                throw new InvalidOperationException("Expected a preview instance and an asset prefab.");
            Validate(prefab);
            var originals = new List<Renderer>();
            if (replace)
                foreach (var renderer in preview.GetComponentsInChildren<Renderer>(true))
                    if (renderer && renderer.enabled) originals.Add(renderer);

            var instance = Object.Instantiate(prefab, preview.transform, false);
            try
            {
                foreach (var node in instance.GetComponentsInChildren<Transform>(true))
                    node.gameObject.layer = preview.layer;
                // The item can be inactive while RF4 computes the framing.
                // Only hide the template after the replacement is ready.
                foreach (var renderer in originals) renderer.enabled = false;
            }
            catch
            {
                foreach (var renderer in originals)
                    if (renderer) renderer.enabled = true;
                instance.SetActive(false);
                Object.Destroy(instance);
                throw;
            }
        }

        internal static void Validate(GameObject root)
        {
            if (!root || root.scene.IsValid()) throw new InvalidOperationException("Expected a preview asset prefab.");
            if (!root.activeSelf) throw new InvalidOperationException("Inactive preview root.");
            int meshes = 0;
            foreach (var component in root.GetComponentsInChildren<Component>(true))
            {
                if (!component) throw new InvalidOperationException("Missing preview component.");
#if UNITY_EDITOR
                if (component is Transform || component is MeshFilter) continue;
                var renderer = component as MeshRenderer;
#else
                if (component.TryCast<Transform>() != null || component.TryCast<MeshFilter>() != null) continue;
                var renderer = component.TryCast<MeshRenderer>();
#endif
                if (renderer == null) throw new InvalidOperationException("Only static preview meshes are supported.");
                if (!renderer.enabled) continue;
                for (var node = renderer.transform; node; node = node.parent)
                    if (!node.gameObject.activeSelf) throw new InvalidOperationException("Inactive preview mesh.");
                var filter = renderer.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh || filter.sharedMesh.vertexCount == 0 ||
                    !(filter.sharedMesh.bounds.size.sqrMagnitude > 0) || renderer.sharedMaterials.Length == 0)
                    throw new InvalidOperationException("Empty preview mesh.");
                foreach (var material in renderer.sharedMaterials)
                    if (!material || !material.shader || !material.shader.isSupported)
                        throw new InvalidOperationException("Invalid preview material.");
                meshes++;
            }
            if (meshes == 0) throw new InvalidOperationException("No visible preview mesh.");
        }
    }
}
