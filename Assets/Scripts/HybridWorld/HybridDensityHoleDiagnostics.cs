using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Unity.Mathematics;
using Unlimited.Caves;

namespace Unlimited.HybridWorld {
    public sealed partial class HybridDensityPatchProbe {
        internal static Camera CaveDiagnosticCamera()=>FindPlayerCamera();
        // Read only: temporarily inspect existing sparse columns, never request
        // routes, cook meshes, change terrain masks or call repair APIs.
        internal static void AppendCaveHoleState(StringBuilder log,HashSet<Vector3Int> keys,Vector3 focus,Ray ray) {
            var root=startupCoordinator;
            log.AppendLine("=== DENSITY REGISTRY / ROUTE OWNERSHIP (16m) ===");
            log.AppendLine(StartupDiagnosticState());
            if(!root){log.AppendLine("NO COORDINATOR");return;}
            log.AppendLine($"columnRegistry={root.columnOwners.Count} sectionRegistry={root.sectionOwners.Count} geometryRevision={root.geometryOwnershipRevision} topologyRevision={root.columnTopologyRevision} committedRoutes={root.unifiedRoutes.Count} processingRoot={(root.processingRoute!=null?root.processingRoute.root.ToString():"none")} saveDirty={root.saveDirty}");
            log.AppendLine($"frontierWork={root.restoreFrontier70} lastFrontier={root.frontierLast} frontierCollision={root.frontierLastCheck}");
            var sorted=new List<Vector3Int>(keys);
            sorted.Sort((a,b)=>((Vector3)a*16+Vector3.one*8-focus).sqrMagnitude.CompareTo(((Vector3)b*16+Vector3.one*8-focus).sqrMagnitude));
            foreach(var key in sorted) {
                int y=key.y*16;
                var wk=new WorldChunkKey(key.x,key.y,key.z);
                var col=new WorldChunkKey(key.x,0,key.z);
                var addr=new Vector2Int(key.x*16,key.z*16);
                bool rawOwner=root.columnOwners.TryGetValue(col,out var w);
                bool rawSection=root.sectionOwners.TryGetValue(wk,out var mc);
                bool liveSection=root.TryGetDensitySection(wk,out _);
                log.AppendLine($"SECTION {key} min={key*16} columnRegistered={rawOwner} ownerAlive={(bool)w} sectionRegistered={rawSection} sectionAlive={(bool)mc} sectionLive={liveSection} pendingRestore={root.pending.ContainsKey(addr)} savedCache={root.savedCache.ContainsKey(addr)} retryRestore={root.restoreRetry.TryGetValue(addr,out float retry)} retryAt={retry:F3}");
                if(root.frontierRetry.TryGetValue(addr,out float frontierRetryAt))log.AppendLine($"  frontierRetryIn={Mathf.Max(0,frontierRetryAt-Time.unscaledTime):F2}s");
                if(w){
                    bool band=w.meshBands.Contains(y),imported=w.importedBands.Contains(y),published=w.publishedGeometryBands.Contains(y);
                    log.AppendLine($"  activePatch={(w.patch&&w.patch.activeInHierarchy)} leaseValid={w.ValidTileLease()} worker={w.worker} virginEntrance={w.virginEntrance} frontierGenerated={w.frontierGenerated} fieldPresent={w.activeField!=null} openView={(w.activeField!=null&&w.activeField.HasOpenCubicView)} base={w.activeBaseY} top={w.activeTopY} imported={imported} meshBand={band} published={published} ownedKey={w.ownedSectionKeys.Contains(wk)}");
                    if(band)log.AppendLine("  missingBandAudit="+w.DescribeMissingBandAudit(y));
                    if(band&&!liveSection&&!w.MissingBandVerifiedEmpty(y))
                        log.AppendLine("  CHECK: declared band without live mesh; automatic exact verification pending or retrying.");
                    else if(band&&!liveSection&&w.MissingBandVerifiedEmpty(y))
                        log.AppendLine("  VERIFIED: real mesher returned no owned triangles for this band; no geometry fabricated.");
                    if(published&&!liveSection)log.AppendLine("  SUSPECT: published geometry band without live section registry.");
                    if(mc&&mc.sharedMesh){
                        bool built=w.boundaryBuildMasks.TryGetValue(mc.sharedMesh,out int mask);
                        int expected=w.BoundaryMask(WorldCoordinates.DensityOrigin(w.activeKey));
                        var f=mc.GetComponent<MeshFilter>();var r=mc.GetComponent<MeshRenderer>();
                        log.AppendLine($"  mesh={mc.sharedMesh.name} verts={mc.sharedMesh.vertexCount} bounds={mc.bounds} colliderEnabled={mc.enabled} rendererEnabled={(r&&r.enabled)} rendererMeshMatches={(f&&f.sharedMesh==mc.sharedMesh)} boundaryMaskRecorded={built} builtMask={mask} expectedMask={expected}");
                        if(built&&mask!=expected)log.AppendLine("  SUSPECT: stale boundary build mask.");
                    }
                }
                foreach(var pair in root.unifiedRoutes)AppendRoute(log,"committed",pair.Value,addr,y);
                foreach(var pair in root.routeQueue)AppendRoute(log,"queued",pair.Value,addr,y);
                AppendRoute(log,"processing",root.processingRoute,addr,y);
            }
            log.AppendLine("=== DENSITY AIM SAMPLES (only already-open live density views; no materialization) ===");
            for(int i=-8;i<=8;i++){
                var p=focus+ray.direction*(i*.5f);
                int x=Mathf.RoundToInt(p.x),y=Mathf.RoundToInt(p.y),z=Mathf.RoundToInt(p.z);
                var key=new WorldChunkKey(Mathf.FloorToInt(x/16f),0,Mathf.FloorToInt(z/16f));
                root.columnOwners.TryGetValue(key,out var w);
                string solid="no open view";
                if(w&&w.activeField!=null&&w.activeField.HasOpenCubicView){
                    var o=WorldCoordinates.DensityOrigin(w.activeKey);
                    int ix=Mathf.RoundToInt(x-(float)o.x-8-w.activeField.GridToWorldX(0));
                    int iz=Mathf.RoundToInt(z-(float)o.z-8-w.activeField.GridToWorldZ(0));
                    if(ix>=0&&ix<24&&iz>=0&&iz<24&&y>=w.activeBaseY&&y<=w.activeTopY)
                        solid=SolidAt(w.activeField.surfaceCache[w.activeField.IDX(ix,iz)],y-w.activeBaseY)?"SOLID":"AIR";
                    else solid="outside field";
                }
                string route=root.TryUnifiedRouteSample(x,y,z,out float d)?d.ToString("F4"):"none";
                log.AppendLine($"  {p.ToString("F3")} sample=({x},{y},{z}) live={solid} committedRouteDensity={route}");
            }
        }
        // A ray can travel through many metres of missing geometry before
        // hitting the opposite wall. A single estimated focus cannot locate
        // the first air-to-rock transition. Inspect the actual existing field
        // even when its cubic read view was sealed, then release that view.
        internal static void AppendCaveRayCoverage(StringBuilder log,Ray ray) {
            var root=startupCoordinator;
            if(!root)return;
            var world=FindFirstObjectByType<UndergroundCaveWorld>();
            var opened=new HashSet<HybridDensityPatchProbe>();
            log.AppendLine("=== FIXED RAY FULL COVERAGE / 0.5m samples / routePositive=AIR / bakedPositive=ROCK ===");
            log.AppendLine("Live interval occupancy ignores sharp-cell overrides; nearest lattice sample, not a triangle intersection.");
            string previous=null;
            HybridDensityPatchProbe previousOwner=null;
            Vector3Int previousSample=default;
            string RawAt(HybridDensityPatchProbe w,Vector3Int sample) {
                if(!w||w.activeField==null)return "no owner";
                var f=w.activeField;
                var o=WorldCoordinates.DensityOrigin(w.activeKey);
                int ix=Mathf.RoundToInt(sample.x-(float)o.x-8-f.GridToWorldX(0));
                int iz=Mathf.RoundToInt(sample.z-(float)o.z-8-f.GridToWorldZ(0));
                int y=sample.y-w.activeBaseY;
                if(ix<0||ix>=24||iz<0||iz>=24||y<0||y>=f.H)return "outside halo";
                if(!f.HasOpenCubicView)opened.Add(w);
                var cache=f.surfaceCache;
                if(f.GridSamples.TryGetValue(new Vector3Int(ix,y,iz),out bool sharp))return sharp?"SOLID(sharp)":"AIR(sharp)";
                return SolidAt(cache[f.IDX(ix,iz)],y)?"SOLID":"AIR";
            }
            try {
                for(float d=0;d<=120;d+=.5f) {
                    var p=ray.GetPoint(d);
                    int x=Mathf.RoundToInt(p.x),y=Mathf.RoundToInt(p.y),z=Mathf.RoundToInt(p.z);
                    var k=Vector3Int.FloorToInt(p/16f);
                    int band=k.y*16;
                    var addr=new Vector2Int(k.x*16,k.z*16);
                    root.columnOwners.TryGetValue(new WorldChunkKey(k.x,0,k.z),out var w);
                    var wk=new WorldChunkKey(k.x,k.y,k.z);
                    bool published=root.TryGetDensitySection(wk,out _);
                    bool scheduled=w&&w.meshBands.Contains(band), imported=w&&w.importedBands.Contains(band);
                    string occ="NO_LIVE_FIELD";
                    if(w&&w.activeField!=null) {
                        var o=WorldCoordinates.DensityOrigin(w.activeKey);
                        int ix=Mathf.RoundToInt(x-(float)o.x-8-w.activeField.GridToWorldX(0));
                        int iz=Mathf.RoundToInt(z-(float)o.z-8-w.activeField.GridToWorldZ(0));
                        if(ix<0||ix>=24||iz<0||iz>=24||y<w.activeBaseY||y>w.activeTopY)occ="OUTSIDE_FIELD";
                        else {
                            if(!w.activeField.HasOpenCubicView)opened.Add(w);
                            var cache=w.activeField.surfaceCache;
                            occ=SolidAt(cache[w.activeField.IDX(ix,iz)],y-w.activeBaseY)?"SOLID":"AIR";
                        }
                    }
                    string route=root.TryUnifiedRouteSample(x,y,z,out float r)?r.ToString("F4"):"none";
                    string baked="none";
                    if(world) {
                        var status=world.SampleWorldDensity(new Vector3(x,y,z),out float v);
                        baked=status==UndergroundCaveWorld.DensityStatus.Known?v.ToString("F4"):status.ToString();
                    }
                    string transition=previous!=null&&previous!=occ?$" TRANSITION {previous}->{occ}":"";
                    var sample=new Vector3Int(x,y,z);
                    if(previousOwner&&w&&previousOwner!=w) {
                        log.AppendLine($"  HALO CROSSING d={d:F1} oldPoint={previousSample} oldField={RawAt(previousOwner,previousSample)} newField={RawAt(w,previousSample)} newPoint={sample} newField={RawAt(w,sample)} oldField={RawAt(previousOwner,sample)}; raw saved/virgin samples, rounded point may be in halo");
                    }
                    previous=occ;previousOwner=w;previousSample=sample;
                    int sx=Mathf.FloorToInt(x/16f),sz=Mathf.FloorToInt(z/16f);
                    root.columnOwners.TryGetValue(new WorldChunkKey(sx,0,sz),out var sampleOwner);
                    log.AppendLine($"  d={d:F1} p={p.ToString("F3")} section={k} live={occ} owner={(bool)w} base={(w?w.activeBaseY:0)} imported={imported} scheduled={scheduled} meshCollider={published} savedPending={root.pending.ContainsKey(addr)} routePositiveAir={route} bakedPositiveRock={baked} sample={sample} sampleOwner=({sx},{sz}) canonicalSample={RawAt(sampleOwner,sample)}{transition}");
                }
            } finally {
                foreach(var w in opened)if(w&&w.activeField!=null)w.activeField.ReleaseCubicReadView();
            }
        }
        static void AppendRoute(StringBuilder b,string state,UndergroundCaveWorld.SurfaceRoute r,Vector2Int addr,int y){
            if(r==null||!r.bands.TryGetValue(addr,out var bands)||!bands.Contains(y))return;
            b.AppendLine($"  ROUTE {state} root={r.root} revision={r.revision} rootAlive={r.RootAlive} surfaceColumn={r.surfaceColumns.Contains(addr)} band={y}");
        }
    }
}
