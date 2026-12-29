using System;
using UnityEngine;

namespace Unlimited.Mobs
{
    // Generated once in Edit Mode. References the unchanged imported meshes
    // and separate, shared mesh assets. No runtime decimation or mesh cloning.
    public sealed class MobLodCatalog1198 : ScriptableObject
    {
        [Serializable] public sealed class Entry
        {
            public Mesh source, lod1, lod2, lod3;
            public int sourceVertices,sourceSubmeshes,sourceTriangles,triangles1,triangles2,triangles3;
            public string dependencyHash;
            internal Mesh MeshFor(int level)=>level==1?lod1:level==2?lod2:level==3?lod3:source;
            internal int TrianglesFor(int level)=>level==1?triangles1:level==2?triangles2:level==3?triangles3:sourceTriangles;
        }
        public Entry[] entries=Array.Empty<Entry>();
    }
}
