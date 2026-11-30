using UnityEngine;
namespace Unlimited.HybridWorld {
    internal sealed class BrushPreviewCleanup : MonoBehaviour {
        Mesh mesh; Material material;
        internal void Init(Mesh m,Material mat) { mesh=m;material=mat; }
        void OnDestroy() { if(mesh) Destroy(mesh); if(material) Destroy(material); }
    }
}
