using UnityEngine;
using UnityEngine.Rendering;

namespace Unlimited.HybridWorld
{
    internal static class GridBrushPreview
    {
        static GameObject targetRoot;
        static readonly Color DigColor = new Color(1f, 0.7f, 0.25f, 1);
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() { Hide(); targetRoot = null; }

        internal static void Hide()
        {
            if (targetRoot) targetRoot.SetActive(false);
        }

        static GameObject Make(string name, Color color)
        {
            var shader = Resources.Load<Shader>("UnlimitedGridOutline");
            if (!shader) return null;
            var root = new GameObject(name);
            root.layer = 2; // Ignore Raycast. No collider is created.
            var mesh = new Mesh { name = name + " edges" };
            // A single square in the local XY plane. It follows the same
            // cardinal face used by GridBrush.Targets for block placement.
            mesh.vertices = new Vector3[] {
                new Vector3(-0.5f, -0.5f, 0),
                new Vector3( 0.5f, -0.5f, 0),
                new Vector3( 0.5f,  0.5f, 0),
                new Vector3(-0.5f,  0.5f, 0)
            };
            mesh.SetIndices(new int[] {0,1,1,2,2,3,3,0}, MeshTopology.Lines, 0);
            mesh.RecalculateBounds();
            var material = new Material(shader);
            material.SetColor("_Color", color);
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = root.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            root.AddComponent<BrushPreviewCleanup>().Init(mesh, material);
            return root;
        }

        internal static void Show(Vector3 target, Vector3 face)
        {
            if (!targetRoot) targetRoot = Make("Grid target outline", DigColor);
            if (targetRoot)
            {
                targetRoot.transform.SetPositionAndRotation(
                    target + face * (GridBrush.CellSize * 0.5f),
                    Quaternion.FromToRotation(Vector3.forward, face));
                targetRoot.SetActive(true);
            }
        }
    }
}
