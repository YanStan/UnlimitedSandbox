using System.Collections.Generic;
using UnityEngine;

namespace Unlimited.DensityTest
{
    // Each integer lattice point has exactly one owner, including negative coordinates.
    public sealed class DensitySampleCache
    {
        private const int Side = 16;
        private const int Capacity = Side * Side * Side;
        private const int MaxBlocks = 128;
        private sealed class Block
        {
            public readonly float[] Values = new float[Capacity];
            public readonly uint[] Valid = new uint[Capacity / 32];
            public int Count;
        }
        private readonly Dictionary<Vector3Int, Block> blocks = new Dictionary<Vector3Int, Block>();
        private int count;
        public int Count => count;
        public long Hits { get; private set; }
        public long Misses { get; private set; }
        private static int Floor(int n) => n >> 4;
        private static Vector3Int Key(int x,int y,int z) => new Vector3Int(Floor(x),Floor(y),Floor(z));
        private static int Index(int x,int y,int z) => ((x & 15)*Side+(y & 15))*Side+(z & 15);
        public bool TryGet(int x,int y,int z,out float density)
        {
            int i=Index(x,y,z);
            if(blocks.TryGetValue(Key(x,y,z),out var b) && (b.Valid[i>>5] & (1u<<(i&31))) != 0)
            { Hits++; density=b.Values[i]; return true; }
            Misses++; density=0; return false;
        }
        public void Store(int x,int y,int z,float density)
        {
            var key=Key(x,y,z);
            if(!blocks.TryGetValue(key,out var b))
            {
                if(blocks.Count>=MaxBlocks) { blocks.Clear(); count=0; }
                b=new Block(); blocks.Add(key,b);
            }
            int i=Index(x,y,z); uint bit=1u<<(i&31);
            if((b.Valid[i>>5]&bit)==0) { b.Valid[i>>5]|=bit; b.Count++; count++; }
            b.Values[i]=density;
        }
        public void InvalidateRegion(int minX,int minY,int minZ,int maxX,int maxY,int maxZ)
        {
            if(minX>maxX || minY>maxY || minZ>maxZ) return;
            var remove=new List<Vector3Int>();
            foreach(var pair in blocks)
            {
                var k=pair.Key;
                if(k.x<Floor(minX)||k.x>Floor(maxX)||k.y<Floor(minY)||k.y>Floor(maxY)||k.z<Floor(minZ)||k.z>Floor(maxZ)) continue;
                remove.Add(k); count-=pair.Value.Count;
            }
            foreach(var k in remove) blocks.Remove(k);
        }
        public void Clear() { blocks.Clear(); count=0; Hits=0; Misses=0; }
        public float HitRate => Hits+Misses==0 ? 0f : (float)(Hits*100.0/(Hits+Misses));
    }
}
