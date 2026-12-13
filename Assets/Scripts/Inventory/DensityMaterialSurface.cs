using UnityEngine;

namespace Unlimited.Items
{
    // MeshCollider triangle order is the concatenation of the mesh submeshes.
    // Used for the exact selected material on a density surface hit.
    [DisallowMultipleComponent]
    public sealed class DensityMaterialSurface : MonoBehaviour
    {
        internal ItemId[] items;
        internal int[] ends;
        internal Material[] materials;
        internal Material[] renderMaterials;
        internal bool[] painted;
        internal bool PaintedAt(int triangle)
        {
            int index=SubmeshAt(triangle);
            return index>=0 && painted!=null && painted[index];
        }
        internal Material RenderMaterialAt(int triangle)
        {
            int i=SubmeshAt(triangle);
            return i>=0&&renderMaterials!=null?renderMaterials[i]:null;
        }
        internal ItemId ItemAt(int triangle)
        {
            int index=SubmeshAt(triangle);
            return index>=0?items[index]:ItemId.None;
        }
        internal Material MaterialAt(int triangle)
        {
            int index=SubmeshAt(triangle);
            return index>=0?materials[index]:null;
        }
        int SubmeshAt(int triangle)
        {
            if(triangle<0||ends==null)return -1;
            for(int i=0;i<ends.Length;i++)if(triangle<ends[i])return i;
            return -1;
        }
    }
}
