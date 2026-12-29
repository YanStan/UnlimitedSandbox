using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using Unlimited.Caves;

namespace Unlimited.HybridWorld
{
    public sealed partial class HybridDensityPatchProbe
    {
        // A real missing owner is different from an unpublished mesh inside
        // an existing owner. Import the missing volume from the normal cave
        // source instead of meshing a redundant, stale four-metre halo.
        bool frontierGenerated;
        bool restoreFrontier70;
        float nextFrontierAudit,nextFrontierAim;
        int frontierCursor;
        Vector3Int frontierWitness,frontierCoreWitness;
        bool frontierExpectedAir;
        string frontierLastCheck="none";
        string frontierLast="none";
        readonly Dictionary<Vector2Int,float> frontierRetry=new();
        readonly List<(HybridDensityPatchProbe w,int y,float distance)> frontierScan=new();
        const float FrontierRadius=24f;
        const float FrontierInterval=.35f;

        bool FrontierUnowned(Vector2Int address) =>
            !pending.ContainsKey(address)&&!savedCache.ContainsKey(address)&&
            !FindPatch(new double3(address.x,0,address.y));

        bool TryFrontierSample(int x,int y,int z,out bool air)
        {
            air=false;
            var f=activeField;
            if(f==null||x<0||x>=24||z<0||z>=24||y<activeBaseY||y>activeTopY)return false;
            var col=f.surfaceCache[f.IDX(x,z)];
            if(f.GridSamples.TryGetValue(new Vector3Int(x,y-activeBaseY,z),out bool solid)){
                air=!solid;return true;
            }
            if(col==null)return false;
            air=!SolidAt(col,y-activeBaseY);return true;
        }

        // Both polarities are important. AIR/AIR against baked ROCK has
        // no exit wall; SOLID/SOLID against baked AIR has no entry wall.
        // In either case the old halo cannot represent the true boundary
        // until the missing owner's own data is imported.
        bool FrontierConflict(HybridDensityPatchProbe w,int x,int y,int z,int ox,int oz,
            UndergroundCaveWorld world,out Vector2Int address,out bool expectedAir,out Vector3Int core,bool checkExistingFace=false)
        {
            address=new Vector2Int(Mathf.FloorToInt(x/16f)*16,Mathf.FloorToInt(z/16f)*16);
            expectedAir=false;core=default;
            if(address.x==ox&&address.y==oz)return false;
            int dx=address.x-ox,dz=address.y-oz;
            if(Math.Abs(dx)>16||Math.Abs(dz)>16||!FrontierUnowned(address)||
                (frontierRetry.TryGetValue(address,out float retry)&&Time.unscaledTime<retry))return false;
            int ix=x-ox+4,iz=z-oz+4;
            int cx=Mathf.Clamp(ix,4,19),cz=Mathf.Clamp(iz,4,19);
            if(!w.TryFrontierSample(cx,y,cz,out bool coreAir)||
               !w.TryFrontierSample(ix,y,iz,out bool haloAir))return false;
            // Stay underground. Use exact local terrain height rather than
            // the minimum of an entire 24m footprint on a steep slope.
            if(w.surfaceMinY<y+3&&(!TerrainHeightSource.TrySample(new double3(x,0,z),default,out float height)||height<y+3))return false;
            // Route air and baked air are unioned by the real virgin importer.
            // Unknown data cannot be interpreted as either solid or air.
            if(world.SampleWorldDensity(new Vector3(x,y,z),out float rock)!=
                 UndergroundCaveWorld.DensityStatus.Known||Mathf.Abs(rock)<=.05f)return false;
            expectedAir=rock<0f;
            if(TryUnifiedRouteSample(x,y,z,out float routeAir)&&routeAir>0f)expectedAir=true;
            if(expectedAir==coreAir)return false;
            core=new Vector3Int(ox+cx-4,y,oz+cz-4);
            if(expectedAir!=haloAir)return true;
            // Even a correct redundant halo is insufficient when the
            // interface triangles were clipped to the *unowned* side.
            // Only probe this more expensive case for near aimed samples.
            if(!checkExistingFace)return false;
            Vector3 sample=new Vector3(x,y,z);
            Vector3 air=expectedAir?sample:(Vector3)core;
            Vector3 rockPoint=expectedAir?(Vector3)core:sample;
            Vector3 delta=rockPoint-air;
            if(delta.sqrMagnitude<.01f)return false;
            var section=WorldCoordinates.DensityAt(new double3(core.x,core.y,core.z));
            if(!TryGetDensitySection(section,out var c))return true;
            var dir=delta.normalized;
            return !c.Raycast(new Ray(air-dir*.20f,dir),out var hit,delta.magnitude+.40f)||
                   Vector3.Dot(hit.normal,dir)>=-.01f;
        }

        bool BeginFrontier(Vector2Int address,int band,Vector3Int witness,bool expectedAir,Vector3Int core)
        {
            if(!FrontierUnowned(address))return false;
            var target=new SavedPatch{x=address.x,z=address.y,baseY=band,topY=band+16};
            if(!TileReady(target)) {frontierRetry[address]=Time.unscaledTime+4f;return false;}
            // This descriptor is never inserted into the pending/save index.
            frontierRetry[address]=Time.unscaledTime+5f;
            frontierWitness=witness;frontierCoreWitness=core;frontierExpectedAir=expectedAir;
            frontierLastCheck="waiting for staged collider";
            frontierLast=$"scheduled {address} band={band} witness={witness} expected={(expectedAir?"AIR":"SOLID")} core={core}";
            StartRestore70(target,true,band);
            Unlimited.DigTiming.Count("geometry.frontierScheduled",1);
            return true;
        }

        bool TryScheduleFrontierRepair(bool nearAimOnly=false)
        {
            if(worker||shuttingDown||loadFailed||!startupIndexReady||
                Unlimited.WorldStartupGate.Loading||restoreWork70!=null||routeWork!=null||
                (!nearAimOnly&&Time.unscaledTime<nextFrontierAudit))return false;
            if(nearAimOnly){if(Time.unscaledTime<nextFrontierAim)return false;nextFrontierAim=Time.unscaledTime+.2f;}
            else nextFrontierAudit=Time.unscaledTime+FrontierInterval;
            var cam=FindPlayerCamera();
            var world=FindFirstObjectByType<UndergroundCaveWorld>();
            if(!cam||!world||!world.experimentalImportCaveDensity)return false;
            var focus=WorldFocus(cam);

            // Priority probe along the view ray. It also detects the rounded
            // sample entering a missing column before the ray itself does.
            var ray=new Ray(cam.transform.position,cam.transform.forward);
            HybridDensityPatchProbe previous=null,opened=null;
            try {
                for(float d=0;d<=(nearAimOnly?7f:18f);d+=.5f) {
                    var p=ray.GetPoint(d);
                    int y=Mathf.RoundToInt(p.y),band=Band(y);
                    var key=WorldCoordinates.DensityAt(new double3(p.x,0,p.z));
                    var w=FindPatch(WorldCoordinates.DensityOrigin(key));
                    if(w&&w.activeField!=null&&(!w.frontierGenerated||!w.virginEntrance||nearAimOnly)&&w.ValidTileLease()&&
                        w.meshBands.Contains(band)&&w.publishedGeometryBands.Contains(band))previous=w;
                    if(!previous)continue;
                    var o=WorldCoordinates.DensityOrigin(previous.activeKey);
                    if(!previous.meshBands.Contains(band)||!previous.publishedGeometryBands.Contains(band))continue;
                    if(opened!=previous){
                        if(opened)opened.activeField.ReleaseCubicReadView();
                        opened=null;
                        if(!previous.activeField.HasOpenCubicView)opened=previous;
                    }
                    if(FrontierConflict(previous,Mathf.RoundToInt(p.x),y,Mathf.RoundToInt(p.z),
                        (int)o.x,(int)o.z,world,out var addr,out bool expectedAir,out var core,nearAimOnly)&&
                        BeginFrontier(addr,band,new Vector3Int(Mathf.RoundToInt(p.x),y,Mathf.RoundToInt(p.z)),expectedAir,core))return true;
                }
            } finally {if(opened)opened.activeField.ReleaseCubicReadView();}

            if(nearAimOnly)return false;
            // Also scan one nearby published band each interval, independently
            // of camera direction. Never recursively expand repair-only owners.
            frontierScan.Clear();
            foreach(var w in patches) {
                if(!w||(w.frontierGenerated&&w.virginEntrance)||!w.patch||!w.patch.activeInHierarchy||
                   w.activeField==null||!w.ValidTileLease())continue;
                var o=WorldCoordinates.DensityOrigin(w.activeKey);
                float h=RestoreColumnDistance79((int)o.x,(int)o.z,focus);
                if(h>FrontierRadius*FrontierRadius)continue;
                foreach(int y in w.publishedGeometryBands) {
                    float dy=Mathf.Max(0f,Mathf.Max(y-focus.y,focus.y-y-16f));
                    float dd=h+dy*dy;
                    if(dd<=FrontierRadius*FrontierRadius&&y+3<w.surfaceMinY)frontierScan.Add((w,y,dd));
                }
            }
            if(frontierScan.Count==0)return false;
            frontierScan.Sort((a,b)=>a.distance.CompareTo(b.distance));
            var entry=frontierScan[(frontierCursor++&int.MaxValue)%frontierScan.Count];
            var candidate=entry.w;
            var origin=WorldCoordinates.DensityOrigin(candidate.activeKey);
            int x0=(int)origin.x,z0=(int)origin.z;
            bool wasOpen=candidate.activeField.HasOpenCubicView;
            try {
                for(int dx=-1;dx<=1;dx++)for(int dz=-1;dz<=1;dz++) {
                    if(dx==0&&dz==0)continue;
                    var addr=new Vector2Int(x0+dx*16,z0+dz*16);
                    if(!FrontierUnowned(addr)||(frontierRetry.TryGetValue(addr,out float retry)&&Time.unscaledTime<retry))continue;
                    int xmin=dx<0?x0-1:dx>0?x0+16:x0;
                    int xmax=dx==0?x0+15:xmin;
                    int zmin=dz<0?z0-1:dz>0?z0+16:z0;
                    int zmax=dz==0?z0+15:zmin;
                    for(int x=xmin;x<=xmax;x++)for(int z=zmin;z<=zmax;z++)
                        for(int y=entry.y;y<entry.y+16;y++)
                            if(FrontierConflict(candidate,x,y,z,x0,z0,world,out var target,out bool expectedAir,out var core)&&
                                BeginFrontier(target,entry.y,new Vector3Int(x,y,z),expectedAir,core))
                                return true;
                }
            } finally {if(!wasOpen)candidate.activeField.ReleaseCubicReadView();}
            return false;
        }
        // Probe the repaired interface from its actual air side. Unity's
        // default ray queries reject back faces, exactly like the player.
        // Keep the result in F9. A missed narrow probe is not proof of a hole.
        void VerifyFrontierCollision()
        {
            Vector3 air=frontierExpectedAir?(Vector3)frontierWitness:(Vector3)frontierCoreWitness;
            Vector3 solid=frontierExpectedAir?(Vector3)frontierCoreWitness:(Vector3)frontierWitness;
            Vector3 delta=solid-air;
            if(delta.sqrMagnitude<.01f){frontierLastCheck="invalid witness pair";return;}
            Vector3 direction=delta.normalized;
            Vector3 across=Vector3.Cross(direction,Vector3.up).normalized;
            int tested=0,hitCount=0,frontCount=0;
            float nearest=float.PositiveInfinity;
            // Restrict the test to owner sections on either side, not mobs,
            // furniture or distant geometry behind the hole.
            var owners=new HashSet<MeshCollider>();
            foreach(var sample in new[]{frontierWitness,frontierCoreWitness}){
                var key=WorldCoordinates.DensityAt(new double3(sample.x,sample.y,sample.z));
                if(TryGetDensitySection(key,out var collider)&&collider&&collider.enabled)owners.Add(collider);
            }
            for(int h=-1;h<=1;h++)for(int v=-1;v<=1;v++){
                Vector3 offset=across*(h*.2f)+Vector3.up*(v*.2f);
                var ray=new Ray(air-direction*.20f+offset,direction);
                tested++;bool hit=false,front=false;
                foreach(var collider in owners)
                    if(collider.Raycast(ray,out var result,delta.magnitude+.40f)){
                        hit=true;nearest=Mathf.Min(nearest,result.distance);
                        if(Vector3.Dot(result.normal,direction)<-.01f)front=true;
                    }
                if(hit)hitCount++;
                if(front)frontCount++;
            }
            frontierLastCheck=$"airToSolid hit={hitCount}/{tested} front={frontCount}/{tested} nearest={(float.IsInfinity(nearest)?"none":nearest.ToString("F3"))}";
        }
    }
}
