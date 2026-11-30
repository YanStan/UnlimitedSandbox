using UnityEngine;
namespace Unlimited.Caves {
    public sealed class CaveModuleAsset : ScriptableObject {
        public Mesh mesh;
        [HideInInspector] public string editorData;
        [Tooltip("Bits: +X, -X, +Y, -Y, +Z, -Z")] public int portMask;
        public const float Size = 50f;
        public const float PortDiameter = 6f;
    }
}
