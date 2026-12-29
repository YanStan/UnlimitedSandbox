using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;
using Unlimited.DensityTest;

namespace Unlimited.HybridWorld
{
    public sealed partial class HybridDensityPatchProbe
    {
        // Each 24x24 field contains a 16x16 authoritative interior and a
        // redundant four-metre halo. Saved and virgin fields can legitimately
        // disagree in those redundant samples. Only the owner of a world
        // lattice point may supply its sign to the mesher.
        // This view is temporary: it never overwrites either saved field,
        // never replays a brush and never changes the ownership or save index.
        sealed class CanonicalMeshingView : IDisposable
        {
            sealed class Donor
            {
                public int dx,dz,baseY,topY;
                public List<SurfacePoint>[] columns;
                public KeyValuePair<Vector3Int,bool>[] sharp;
                public HashSet<int> imported;
                public bool Covers(int y) =>
                    baseY<=y-2 && topY>=y+17 &&
                    imported.Contains(y-16)&&imported.Contains(y)&&imported.Contains(y+16);
            }
            sealed class Entry
            {
                public DensitySurfaceField field;
                public DensityMeshPipeline pipeline;
                public bool hasPipeline;
            }
            readonly DensitySurfaceField original;
            readonly HybridDensityPatchProbe worker;
            readonly int baseY,topY;
            readonly Donor[] donors=new Donor[8];
            readonly int[,] haloOwner=new int[24,24];
            readonly Dictionary<int,Entry> cache=new();
            readonly int originX,originZ;
            bool disposed;
            public CanonicalMeshingView(HybridDensityPatchProbe w,DensitySurfaceField field,
                WorldChunkKey key,int bottom,int top,Dictionary<Vector2Int,HybridDensityPatchProbe> future)
            {
                worker=w;original=field;baseY=bottom;topY=top;
                var o=WorldCoordinates.DensityOrigin(key);
                originX=(int)o.x;originZ=(int)o.z;
                for(int x=0;x<24;x++)for(int z=0;z<24;z++)haloOwner[x,z]=-1;
                if(!w.owner||field.W!=24||field.D!=24)return;
                int n=0;
                for(int dx=-1;dx<=1;dx++)for(int dz=-1;dz<=1;dz++) {
                    if(dx==0&&dz==0)continue;
                    int i=n++;
                    var address=new Vector2Int(originX+dx*16,originZ+dz*16);
                    HybridDensityPatchProbe neighbour=null;
                    // A staged owner overrides its old live version. Never
                    // choose an arbitrary inactive preview in the hierarchy.
                    if(future==null||!future.TryGetValue(address,out neighbour))
                        neighbour=w.owner.FindPatch(new double3(address.x,0,address.y));
                    if(!neighbour||neighbour==w||neighbour.activeField==null)continue;
                    var f=neighbour.activeField;
                    if(f.W!=24||f.D!=24)continue;
                    bool wasOpen=f.HasOpenCubicView;
                    try {
                        var sharp=new List<KeyValuePair<Vector3Int,bool>>();
                        foreach(var sample in f.GridSamples)sharp.Add(sample);
                        donors[i]=new Donor{dx=dx,dz=dz,baseY=neighbour.activeBaseY,
                            topY=neighbour.activeTopY,columns=f.SnapshotColumnReferences(),
                            sharp=sharp.ToArray(),imported=new HashSet<int>(neighbour.importedBands)};
                    } finally {if(!wasOpen)f.ReleaseCubicReadView();}
                    for(int x=0;x<24;x++)for(int z=0;z<24;z++) {
                        int ox=x<4?-1:x>=20?1:0,oz=z<4?-1:z>=20?1:0;
                        if(ox==dx&&oz==dz)haloOwner[x,z]=i;
                    }
                }
            }
            int Mask(int worldY) {
                int mask=0;
                for(int i=0;i<donors.Length;i++)if(donors[i]!=null&&donors[i].Covers(worldY))mask|=1<<i;
                return mask;
            }
            bool Borrow(int x,int z,int mask,out Donor d) {
                d=null;
                if(x<0||x>=24||z<0||z>=24)return false;
                int i=haloOwner[x,z];
                if(i<0||(mask&(1<<i))==0)return false;
                d=donors[i];return true;
            }
            // Preserve the exact ordered points and sharp horizontal offsets.
            // Only rebase coordinates, clipping at the receiving field limits
            // (which are at least two samples beyond this section's window).
            List<SurfacePoint> Rebased(List<SurfacePoint> source,Donor donor,int x,int z) {
                if(source==null)return null;
                float dy=donor.baseY-baseY,limit=topY-baseY;
                float dx=donor.dx*16,dz=donor.dz*16;
                var result=new List<SurfacePoint>(source.Count+2);
                float wx=original.GridToWorldX(x),wz=original.GridToWorldZ(z);
                bool crossesBottom=SolidAt(source,-dy-.0001f)&&SolidAt(source,-dy+.0001f);
                bool crossesTop=SolidAt(source,limit-dy-.0001f)&&SolidAt(source,limit-dy+.0001f);
                if(crossesBottom)result.Add(new SurfacePoint{y=0,kind=SurfaceKind.Ceiling,realX=wx,realZ=wz});
                foreach(var point in source) {
                    var q=point;q.y+=dy;
                    if(q.y<0||q.y>limit)continue;
                    q.realX+=dx;q.realZ+=dz;
                    result.Add(q);
                }
                if(crossesTop)result.Add(new SurfacePoint{y=limit,kind=SurfaceKind.Top,realX=wx,realZ=wz});
                return result;
            }
            Entry ForBand(int worldY) {
                int mask=Mask(worldY);
                if(cache.TryGetValue(mask,out var entry))return entry;
                var field=original;
                if(mask!=0) {
                    // Both fields use the same config/lattice; the copy is
                    // CPU-only. Deep-copy local lists too: even if a future
                    // mesher/grid setter mutates its input, saved data is safe.
                    field=new DensitySurfaceField(worker.activeConfig);
                    var src=original.surfaceCache;
                    var dst=field.surfaceCache;
                    for(int x=0;x<24;x++)for(int z=0;z<24;z++) {
                        int index=original.IDX(x,z);
                        if(Borrow(x,z,mask,out var d)) {
                            int sx=x-d.dx*16,sz=z-d.dz*16;
                            dst[index]=Rebased(d.columns[original.IDX(sx,sz)],d,x,z);
                        }else dst[index]=src[index]==null?null:new List<SurfacePoint>(src[index]);
                    }
                    // Sharp edits are also owned by the world lattice point;
                    // never copy a stale grid override from a redundant halo.
                    foreach(var sample in original.GridSamples) {
                        var p=sample.Key;
                        if(!Borrow(p.x,p.z,mask,out _))field.MarkGridSample(p.x,p.y,p.z,sample.Value);
                    }
                    for(int i=0;i<donors.Length;i++)if((mask&(1<<i))!=0) {
                        var d=donors[i];
                        foreach(var sample in d.sharp) {
                            var p=sample.Key;
                            // Only use the donor's authoritative 16x16 interior.
                            if(p.x<4||p.x>=20||p.z<4||p.z>=20)continue;
                            int x=p.x+d.dx*16,z=p.z+d.dz*16,y=p.y+d.baseY-baseY;
                            if(y<0||y>topY-baseY||!Borrow(x,z,mask,out var actual)||actual!=d)continue;
                            field.MarkGridSample(x,y,z,sample.Value);
                        }
                    }
                    Unlimited.DigTiming.Count("geometry.canonicalHaloFields",1);
                }
                entry=new Entry{field=field};
                cache.Add(mask,entry);return entry;
            }
            public DensitySurfaceField Field(int worldY)=>ForBand(worldY).field;
            public DensityMeshPipeline Pipeline(int worldY) {
                var e=ForBand(worldY);
                if(!e.hasPipeline){e.pipeline=new DensityMeshPipeline(e.field,localSections:true);e.hasPipeline=true;}
                return e.pipeline;
            }
            public void Dispose() {
                if(disposed)return;disposed=true;
                foreach(var e in cache.Values)if(e.hasPipeline)((IDisposable)e.pipeline).Dispose();
                cache.Clear();
            }
        }
    }
}
