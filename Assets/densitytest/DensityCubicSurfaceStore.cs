using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unlimited.DensityTest
{
    // Authoritative surface records live in 16^3 spatial buckets.
    // Column views are detached snapshots; writers must assign them back.
    public sealed class DensityCubicSurfaceStore
    {
        private struct Entry { public int Order; public SurfacePoint Point; }
        private readonly Dictionary<Vector3Int, Dictionary<int,List<Entry>>> blocks = new Dictionary<Vector3Int, Dictionary<int,List<Entry>>>();
        private readonly Dictionary<int,List<int>> columnSections = new Dictionary<int,List<int>>();
        private readonly int depth;
        public int Length { get; }
        public int BlockCount => blocks.Count;
        public DensityCubicSurfaceStore(int width,int depth) { this.depth=depth; Length=checked(width*depth); }
        private Vector3Int Key(int index,int y) => new Vector3Int((index/depth)>>4,y,(index%depth)>>4);
        private void Check(int index) { if(index<0 || index>=Length) throw new IndexOutOfRangeException(); }
        public List<SurfacePoint> this[int index]
        {
            get {
                Check(index);
                if(!columnSections.TryGetValue(index,out var sections)) return null;
                var entries=new List<Entry>();
                foreach(int y in sections) entries.AddRange(blocks[Key(index,y)][index]);
                entries.Sort((a,b)=>a.Order.CompareTo(b.Order));
                var result=new List<SurfacePoint>(entries.Count);
                foreach(var entry in entries) result.Add(entry.Point);
                return result;
            }
            set {
                Check(index);
                if(columnSections.TryGetValue(index,out var previous)) {
                    foreach(int y in previous) { var key=Key(index,y); var block=blocks[key]; block.Remove(index); if(block.Count==0) blocks.Remove(key); }
                    columnSections.Remove(index);
                }
                if(value==null) return;
                var sections=new List<int>(); columnSections.Add(index,sections);
                for(int i=0;i<value.Count;i++) {
                    var point=value[i]; int y=Mathf.FloorToInt(point.y/16f); var key=Key(index,y);
                    if(!blocks.TryGetValue(key,out var block)) { block=new Dictionary<int,List<Entry>>(); blocks.Add(key,block); }
                    if(!block.TryGetValue(index,out var entries)) { entries=new List<Entry>(); block.Add(index,entries); sections.Add(y); }
                    entries.Add(new Entry { Order=i, Point=point });
                }
            }
        }
        public void Clear() { blocks.Clear(); columnSections.Clear(); }
    }
}
