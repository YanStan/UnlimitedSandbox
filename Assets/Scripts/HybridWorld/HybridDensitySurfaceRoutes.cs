using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using Unlimited.Caves;
using Unlimited.DensityTest;

namespace Unlimited.HybridWorld
{
    public sealed partial class HybridDensityPatchProbe
    {
        // A route describes where virgin solid should become air. There is no
        // per-route mesh, collider, material, saved field or chunk registry.
        readonly Dictionary<Vector3Int,UndergroundCaveWorld.SurfaceRoute> unifiedRoutes=new();
        readonly Dictionary<Vector3Int,UndergroundCaveWorld.SurfaceRoute> routeQueue=new();
        UndergroundCaveWorld.SurfaceRoute processingRoute;
        IEnumerator routeWork;
        UndergroundCaveWorld.SurfaceRoute preparingRoute;
        HashSet<Vector2Int> stagedNeighbours;
        readonly HashSet<Vector3Int> appliedRouteSeeds=new();
        float nextRouteUnload;
        int routeWorkFrame=-1;

        static bool RouteComplete(HybridDensityPatchProbe coordinator,UndergroundCaveWorld.SurfaceRoute route)
        {
            foreach(var address in route.bands.Keys) {
                var w=coordinator.FindPatch(new double3(address.x,0,address.y));
                if(!w||!w.patch.activeInHierarchy||!w.ValidTileLease()||!w.appliedRouteSeeds.Contains(route.root))return false;
                foreach(int y in route.bands[address])if(!w.meshBands.Contains(y)||!w.importedBands.Contains(y))return false;
            }
            return true;
        }

        static float RouteDistanceSquared(UndergroundCaveWorld.SurfaceRoute route,Vector3 position)
        {
            float best=float.PositiveInfinity;
            if(route==null)return best;
            foreach(var entry in route.bands)
            {
                float horizontal=RestoreColumnDistance79(entry.Key.x,entry.Key.y,position);
                if(horizontal>=best)continue;
                foreach(int y in entry.Value)
                {
                    float dy=Mathf.Max(0f,Mathf.Max(y-position.y,position.y-y-16));
                    best=Mathf.Min(best,horizontal+dy*dy);
                }
            }
            return best;
        }
        internal static bool PrioritizeCaveGeometry(Vector3 position)
        {
            var c=startupCoordinator;
            if(!c||!c.startupIndexReady||c.shuttingDown)return false;
            if(NearbyRoute79(c.processingRoute,position))return true;
            foreach(var r in c.routeQueue.Values)if(NearbyRoute79(r,position))return true;
            return false;
        }

        // The mouth can be near the player even though the authored root is
        // several modules down. Keep the root for the whole entrance traversal.
        internal static bool KeepSurfaceRoot(UndergroundCaveWorld world,Vector3Int root,Vector3 position)
        {
            var c=startupCoordinator;
            if(!c)return false;
            bool Near(UndergroundCaveWorld.SurfaceRoute r)=>r!=null&&r.world==world&&r.root==root&&
                r.RootAlive&&RouteDistanceSquared(r,position)<=50f*50f;
            if(Near(c.processingRoute))return true;
            if(c.routeQueue.TryGetValue(root,out var queued)&&Near(queued))return true;
            return c.unifiedRoutes.TryGetValue(root,out var ready)&&Near(ready);
        }

        internal static bool TryReuseSurfaceRoute(UndergroundCaveWorld world,GameObject module,Vector3Int root)
        {
            var c=startupCoordinator;
            if(!c||!c.startupIndexReady)return false;
            if(c.processingRoute!=null&&c.processingRoute.root==root&&c.processingRoute.world==world&&c.processingRoute.Current) {
                c.processingRoute.module=module;return true;
            }
            if(c.routeQueue.TryGetValue(root,out var queued)&&queued.world==world&&queued.Current) {
                queued.module=module;return true;
            }
            if(c.unifiedRoutes.TryGetValue(root,out var ready)&&ready.world==world&&ready.Current&&RouteComplete(c,ready)) {
                ready.module=module;return true;
            }
            return false;
        }

        internal static bool QueueSurfaceRoute(UndergroundCaveWorld.SurfaceRoute route)
        {
            var c=startupCoordinator;
            if(!c||!c.startupIndexReady||c.shuttingDown)return false;
            if(TryReuseSurfaceRoute(route.world,route.module,route.root))return true;
            c.routeQueue[route.root]=route;
            return true;
        }

        List<UndergroundCaveWorld.SurfaceRoute> GetDensityRoutes(Vector2Int address)
        {
            var c=worker?owner:this;
            var result=new List<UndergroundCaveWorld.SurfaceRoute>();
            if(!c)return result;
            foreach(var route in c.unifiedRoutes.Values) {
                if(route==null||!route.world||!route.affected.ContainsKey(address))continue;
                if(preparingRoute!=null&&route.root==preparingRoute.root)continue;
                result.Add(route);
            }
            if(preparingRoute!=null&&preparingRoute.affected.ContainsKey(address))result.Add(preparingRoute);
            return result;
        }

        static HashSet<int> RouteBands(List<UndergroundCaveWorld.SurfaceRoute> routes,Vector2Int address)
        {
            var bands=new HashSet<int>();
            foreach(var route in routes)
                if(route.bands.TryGetValue(address,out var ys))bands.UnionWith(ys);
            return bands;
        }

        // Same virgin-air subtraction used by the normal cave-to-dig conversion.
        // For existing saved data, preserve the entire region influenced by a
        // player operation, including its sampling halo. Never replay a brush
        // on top of a saved field a second time.
        void ImportUnifiedRoutes(List<UndergroundCaveWorld.SurfaceRoute> routes,int fromY,int toY,bool preserveEdits,bool detach=false)
        {
            using var timing=Unlimited.DigTiming.Measure("64.routeVirginImport");
            var o=WorldCoordinates.DensityOrigin(activeKey);
            int length=checked(toY-fromY+1);
            if(length<2)return;
            var merged=new float[checked(24*24*length)];
            for(int i=0;i<merged.Length;i++)merged[i]=128f;
            foreach(var route in routes) {
                var samples=route.SampleColumns((int)o.x-4,(int)o.z-4,fromY,length);
                if(samples==null)continue;
                for(int i=0;i<merged.Length;i++)merged[i]=Mathf.Min(merged[i],samples[i]);
            }
            List<int> history=null;
            if(preserveEdits&&owner) {
                owner.IndexStrikes();
                owner.strikeIndex.TryGetValue(new Vector2Int((int)o.x/16,(int)o.z/16),out history);
            }
            for(int x=0;x<24;x++)for(int z=0;z<24;z++) {
                int index=activeField.IDX(x,z),offset=(x*24+z)*length;
                var column=activeField.surfaceCache[index];
                if(column==null||column.Count==0)continue;
                float lx=activeField.GridToWorldX(x),lz=activeField.GridToWorldZ(z);
                float wx=(float)o.x+8+lx,wz=(float)o.z+8+lz;
                List<Vector2> protectedY=null;
                if(history!=null)foreach(int n in history) {
                    var p=owner.strikes[n];float r=owner.sizeStrikes[n].x+4f;
                    if(Mathf.Abs(p.x-wx)>r||Mathf.Abs(p.z-wz)>r)continue;
                    if(owner.shapeStrikes[n]==DensityBrushShape.Hemisphere)
                        p.y+=owner.buildStrikes[n]?-owner.sizeStrikes[n].x*.5f:owner.sizeStrikes[n].x*.5f;
                    if(protectedY==null)protectedY=new List<Vector2>();
                    protectedY.Add(new Vector2(p.y-r-activeBaseY,p.y+r-activeBaseY));
                }
                if(protectedY!=null)protectedY.Sort((a,b)=>a.x.CompareTo(b.x));
                bool copied=false;
                void Cut(float lo,float hi) {
                    if(hi<=lo)return;
                    if(detach&&!copied){column=activeField.CopyWritableColumn(index);copied=true;}
                    SubtractVirginVoid(column,lo,hi,lx,lz);
                }
                void Virgin(float lo,float hi) {
                    lo=Mathf.Max(0,lo);hi=Mathf.Min(activeTopY-activeBaseY,hi);
                    if(protectedY!=null)foreach(var block in protectedY) {
                        if(block.y<=lo)continue;
                        if(block.x>=hi)break;
                        Cut(lo,Mathf.Min(hi,block.x));
                        lo=Mathf.Max(lo,block.y);
                        if(lo>=hi)return;
                    }
                    Cut(lo,hi);
                }
                bool open=merged[offset]<0;float start=fromY-activeBaseY;
                for(int j=1;j<length;j++) {
                    float a=merged[offset+j-1],b=merged[offset+j];
                    if(a>=0&&b<0){start=fromY+j-1-activeBaseY+Mathf.Clamp01(a/(a-b));open=true;}
                    else if(a<0&&b>=0&&open){Virgin(start,fromY+j-1-activeBaseY+Mathf.Clamp01(a/(a-b)));open=false;}
                }
                if(open)Virgin(start,toY-activeBaseY);
            }
        }

        IEnumerator BuildGeometryBudgeted(Dictionary<Vector2Int,HybridDensityPatchProbe> futureOwners=null) =>
            BuildGeometryCore(activeField,activeKey,activeBaseY,activeTopY,patch,meshes,null,false,true,futureOwners:futureOwners);

        sealed class RouteMember
        {
            public Vector2Int address;
            public HybridDensityPatchProbe previous, prepared;
            public GameObject previousRoot;
        }

        IEnumerator BuildRoute(UndergroundCaveWorld.SurfaceRoute route)
        {
            var members=new List<RouteMember>();
            var addresses=new HashSet<Vector2Int>(route.bands.Keys);
            foreach(var a in route.affected.Keys)
                if(FindPatch(new double3(a.x,0,a.y)))addresses.Add(a);
            Unlimited.DigTiming.Count("92.routeStart",1);
            Unlimited.DigTiming.Count("92.routePlannedColumns",addresses.Count);
            var ordered=new List<Vector2Int>(addresses);
            var focus=WorldFocus(FindPlayerCamera());
            ordered.Sort((a,b)=>(new Vector2(a.x+8-focus.x,a.y+8-focus.z)).sqrMagnitude.CompareTo((new Vector2(b.x+8-focus.x,b.y+8-focus.z)).sqrMagnitude));
            int originalStrikeCount=strikes.Count;
            bool committed=false,clipPrepared=false,clipStarted=false;
            // Step92 diagnostics only: record why the EXISTING transaction
            // rejects a route, without changing any guard or its order.
            string abortReason92="DisposedOrException";
            int preparedColumns92=0,sealedColumns92=0;
            bool Abort92(string reason){abortReason92=reason;return false;}
            bool Valid() {
                if(shuttingDown)return Abort92("Shutdown");
                if(!route.Current)return Abort92("TerrainRevisionOrWorld");
                if(!route.RootAlive)return Abort92("RootUnloaded");
                if(strikes.Count!=originalStrikeCount)return Abort92("PlayerEdit");
                foreach(var a in addresses)if(pending.ContainsKey(a))return Abort92("SavedColumnPending");
                foreach(var m in members) {
                    if(FindPatch(new double3(m.address.x,0,m.address.y))!=m.previous)return Abort92("ColumnOwnerChanged");
                    if(m.previous&&(!m.previous.ValidTileLease()||m.previous.patch!=m.previousRoot))return Abort92("PreviousTerrainOrRootChanged");
                    if(m.prepared&&!m.prepared.PreparedTerrainValid())return Abort92("PreparedTerrainChanged");
                }
                return true;
            }
            try {
                if(!Valid())yield break;
                route.BeginSampling();
                foreach(var a in ordered) {
                    var old=FindPatch(new double3(a.x,0,a.y));
                    members.Add(new RouteMember{address=a,previous=old,previousRoot=old?old.patch:null});
                }
                foreach(var m in members) {
                    if(!Valid())yield break;
                    var go=new GameObject("Hybrid Patch State");go.transform.SetParent(transform,false);
                    var w=go.AddComponent<HybridDensityPatchProbe>();w.worker=true;w.owner=this;
                    m.prepared=w;w.virginEntrance=!m.previous||m.previous.virginEntrance;
                    w.preparingRoute=route;w.stagedNeighbours=addresses;
                    // Existing edits are captured exactly as the autosave would.
                    // They are not erased, and virgin members remain unsaved.
                    var snapshot=m.previous?Capture(m.previous):null;
                    StreamingSliceAvailable();
                    using(Unlimited.DigTiming.Measure("64.prepareColumn"))
                        w.PreparePatch(false,new Vector3(m.address.x+8,0,m.address.y+8),snapshot);
                    preparedColumns92++;
                    w.SealCubicField();
                    if(!StreamingSliceAvailable())yield return null;
                }
                // Prepare every future authoritative field before scheduling
                // any mesh. Both sides of a seam now see the SAME owners,
                // independent of the nearest-first build order.
                var futureOwners=new Dictionary<Vector2Int,HybridDensityPatchProbe>();
                foreach(var m in members)futureOwners.Add(m.address,m.prepared);
                foreach(var m in members) {
                    if(!Valid())yield break;
                    var w=m.prepared;
                    var e=w.BuildGeometryBudgeted(futureOwners);
                    try {while(Valid()&&e.MoveNext())yield return e.Current;}
                    finally {(e as IDisposable)?.Dispose();}
                    if(!Valid())yield break;
                    w.SealCubicField();
                    sealedColumns92++;
                }
                if(!Valid())yield break;
                if(!StreamingSliceAvailable())yield return null;
                if(!Valid())yield break;
                foreach(var a in route.affected.Keys)
                    if(!addresses.Contains(a)&&FindPatch(new double3(a.x,0,a.y))){abortReason92="NewAffectedColumn";yield break;}
                // Precompute the root-module cuts with Step63's ordinary clipper.
                // Old module geometry stays live while its background job runs.
                // RefreshDeferred applies the ready mesh on this same frame.
                var replace=new HashSet<HybridDensityPatchProbe>();
                foreach(var m in members)if(m.previous)replace.Add(m.previous);
                var bounds=new List<Bounds>();var guards=new Dictionary<Bounds,int>();
                var futureCuts=new List<Bounds>();
                int topology=-1;
                while(Valid()) {
                    if(topology!=columnTopologyRevision){
                        foreach(var a in route.affected.Keys)
                            if(!addresses.Contains(a)&&FindPatch(new double3(a.x,0,a.y))){abortReason92="NewAffectedColumn";yield break;}
                        topology=columnTopologyRevision;
                        bounds.Clear();guards.Clear();
                        foreach(var w in patches)if(w&&!replace.Contains(w))w.CollectCaveReplacementBounds(bounds,guards);
                        foreach(var m in members)m.prepared.CollectPreparedBounds(bounds,guards);
                        CaveReplacementClip.BuildOverlapCuts(bounds,new HashSet<Bounds>(bounds),guards,Mathf.Clamp(route.world.caveDensityOverlap,0f,1f),futureCuts);
                    }
                    clipStarted=true;
                    using(Unlimited.DigTiming.Measure("54.rootClipRefresh"))
                        clipPrepared=route.world.PrepareUnifiedOwnership(route.root,futureCuts);
                    if(clipPrepared)break;
                    Unlimited.DigTiming.Count("64.rootClipYield",1);
                    yield return null;
                }
                if(!clipPrepared||!Valid()){
                    if(abortReason92=="DisposedOrException")abortReason92="RootClipNotPrepared";
                    yield break;
                }
                // Keep old meshes/ordinary terrain live until every new column
                // is ready. The common activation method owns the Terrain lease.
                using(Unlimited.DigTiming.Measure("64.commitRoute")) {
                    var prepared=new List<HybridDensityPatchProbe>(members.Count);
                    foreach(var m in members)prepared.Add(m.prepared);
                    ActivatePreparedPatches(prepared,false);
                    // Commit: transfer the original terrain mask from a replaced
                    // owner, then install the new owner in the one ordinary index.
                    foreach(var m in members) {
                        var w=m.prepared;
                        if(m.previous) {
                            using var retireTiming=Unlimited.DigTiming.Measure("65.retireOldWorker");
                            w.original=m.previous.original;
                            m.previous.original=null;
                            dirtyPatches.Remove(m.previous);
                            patches.Remove(m.previous);
                            m.previous.Restore();Destroy(m.previous.gameObject);
                        }
                        w.stagedNeighbours=null;w.preparingRoute=null;
                        using(Unlimited.DigTiming.Measure("65.registerColumn"))RegisterPatch(w);
                        if(!w.virginEntrance){dirtyPatches.Add(w);saveDirty=true;}
                    }
                    unifiedRoutes[route.root]=route;
                    committed=true;
                    Physics.SyncTransforms();
                    route.world.NotifyUnifiedDensityCommitted();
                    Unlimited.DigTiming.Count("60.meshCommit",1);
                    Debug.Log($"[CaveUnifiedDensity64] COMMIT root={route.root} columns={members.Count} registry={columnOwners.Count} sections={sectionOwners.Count}");
                }
            } finally {
                if(!committed&&Unlimited.DigTiming.Recording){
                    Unlimited.DigTiming.Count("92.routeAbort."+abortReason92,1);
                    Unlimited.DigTiming.Count("92.routeDiscardPrepared",preparedColumns92);
                    Unlimited.DigTiming.Count("92.routeDiscardSealed",sealedColumns92);
                    Unlimited.DigTiming.Note($"[Route92] abort={abortReason92} root={route.root} planned={addresses.Count} prepared={preparedColumns92} sealed={sealedColumns92}");
                }
                route.EndSampling();
                if(!committed) {
                    // No old patch was discarded during preparation. A failed
                    // activation restores exactly the terrain mask it observed.
                    foreach(var m in members)if(m.prepared){m.prepared.Restore();Destroy(m.prepared.gameObject);}
                }
                if(clipStarted&&route.world)route.world.EndUnifiedOwnership(route.root,clipPrepared,committed);
            }
        }

        void AbortRouteForUrgentRestore()
        {
            if(routeWork==null)return;
            var route=processingRoute;
            (routeWork as IDisposable)?.Dispose();
            routeWork=null;processingRoute=null;
            if(route!=null&&route.RootAlive&&route.Current)routeQueue[route.root]=route;
            else if(route!=null&&route.RootAlive&&route.world)route.world.RetryUnifiedSurfaceRoute(route.module,route.root);
        }
        void CancelUnifiedRoutes()
        {
            if(routeWork is IDisposable disposable)disposable.Dispose();
            routeWork=null;processingRoute=null;routeQueue.Clear();unifiedRoutes.Clear();
        }

        // Step97: observe the first existing guard that prevented an
        // unload. No extra scan, retry, allocation or change to the guard.
        static bool UnloadBlocked97(string reason)
        {
            if(Unlimited.DigTiming.Recording)Unlimited.DigTiming.Count(reason,1);
            return false;
        }

        bool CanUnloadRoute(UndergroundCaveWorld.SurfaceRoute route,Vector3 focus)
        {
            if(route.RootAlive)return UnloadBlocked97("97.unloadRootAlive");
            bool any=false;
            foreach(var a in route.bands.Keys) {
                var w=FindPatch(new double3(a.x,0,a.y));
                if(!w)continue;
                any=true;
                if(!w.virginEntrance)return UnloadBlocked97("97.unloadEditedColumn");
                // Keep a complete walkable entrance while the player is nearby.
                float dx=Mathf.Max(0,Mathf.Max(a.x-focus.x,focus.x-a.x-16));
                float dz=Mathf.Max(0,Mathf.Max(a.y-focus.z,focus.z-a.y-16));
                if(dx*dx+dz*dz<=50f*50f)return UnloadBlocked97("97.unloadPlayerNear");
                foreach(var other in unifiedRoutes.Values)
                    if(other!=route&&other.bands.ContainsKey(a))return UnloadBlocked97("97.unloadSharedRoute");
                for(int x=-1;x<=1;x++)for(int z=-1;z<=1;z++) {
                    var neighbour=a+new Vector2Int(x*16,z*16);
                    if(route.bands.ContainsKey(neighbour))continue;
                    if(FindPatch(new double3(neighbour.x,0,neighbour.y)))return UnloadBlocked97("97.unloadLiveNeighbour");
                    if(pending.ContainsKey(neighbour))return UnloadBlocked97("97.unloadSavedNeighbour");
                }
            }
            return !any||!route.RootAlive;
        }

        // Step99: a second, conservative eviction path for completely
        // distant routes that contain ALREADY SAVED edits or an inactive
        // saved neighbour. Keep the ordinary virgin-route unload unchanged.
        // Do not create a new snapshot, write to disk, or delete a save.
        const float SavedRouteOffloadRadius99=100f;
        const float SavedRouteOffloadRadiusSquared99=SavedRouteOffloadRadius99*SavedRouteOffloadRadius99;
        float nextSavedRouteOffload99;
        readonly List<(Vector2Int address,HybridDensityPatchProbe worker,SavedPatch snapshot)> offloadMembers99=new();

        static bool OffloadBlocked99(string reason)
        {
            if(Unlimited.DigTiming.Recording)Unlimited.DigTiming.Count(reason,1);
            return false;
        }

        bool SavedDependencyReady99(Vector2Int address,SavedPatch item)
        {
            // A pending snapshot must still belong to the ordinary save index.
            return item!=null&&item.x==address.x&&item.z==address.y&&
                savedCache.TryGetValue(address,out var cached)&&ReferenceEquals(cached,item);
        }

        bool CollectOffloadRoute99(UndergroundCaveWorld.SurfaceRoute route,Vector3 focus)
        {
            offloadMembers99.Clear();
            if(route==null||route.RootAlive||!route.world)return false;
            bool reasonForFallback=false;
            // Check the entire route footprint, including already absent
            // members, before retiring any member of this transaction.
            foreach(var a in route.bands.Keys) {
                if(RestoreColumnDistance79(a.x,a.y,focus)<=SavedRouteOffloadRadiusSquared99)
                    return OffloadBlocked99("99.offloadNear");
                var w=FindPatch(new double3(a.x,0,a.y));
                if(!w) {
                    if(pending.TryGetValue(a,out var absent)&&!SavedDependencyReady99(a,absent))
                        return OffloadBlocked99("99.offloadUncached");
                    continue;
                }
                if(!w.ValidTileLease()||w.activeField==null||!w.patch||!w.worker||w.owner!=this||
                    pending.ContainsKey(a))
                    return OffloadBlocked99("99.offloadInvalidOwner");
                if(dirtyPatches.Contains(w))return OffloadBlocked99("99.offloadDirty");
                SavedPatch snapshot=null;
                if(!w.virginEntrance) {
                    if(!savedCache.TryGetValue(a,out snapshot)||snapshot==null||
                        snapshot.x!=a.x||snapshot.z!=a.y)
                        return OffloadBlocked99("99.offloadUncached");
                    reasonForFallback=true;
                }
                // Never disassemble a shared live route or touch a column
                // required by a queued route transaction.
                foreach(var other in unifiedRoutes.Values)
                    if(other!=route&&(other.bands.ContainsKey(a)||other.affected.ContainsKey(a)))
                        return OffloadBlocked99("99.offloadShared");
                foreach(var queued in routeQueue.Values)
                    if(queued.RootAlive&&queued.Current&&(queued.bands.ContainsKey(a)||queued.affected.ContainsKey(a)))
                        return OffloadBlocked99("99.offloadQueued");
                for(int x=-1;x<=1;x++)for(int z=-1;z<=1;z++) {
                    var neighbour=a+new Vector2Int(x*16,z*16);
                    if(route.bands.ContainsKey(neighbour))continue;
                    // The original live-neighbour guard is preserved.
                    if(FindPatch(new double3(neighbour.x,0,neighbour.y)))
                        return OffloadBlocked99("99.offloadLiveNeighbour");
                    if(pending.TryGetValue(neighbour,out var item)) {
                        // An already-unloaded saved neighbour has no live
                        // geometry. It may remain pending only when far and
                        // safely indexed; never remove or modify its snapshot.
                        if(RestoreColumnDistance79(neighbour.x,neighbour.y,focus)<=RuntimeRestoreRadiusSquared79)
                            return OffloadBlocked99("99.offloadNearSaved");
                        if(!SavedDependencyReady99(neighbour,item))
                            return OffloadBlocked99("99.offloadUncached");
                        reasonForFallback=true;
                    }
                }
                offloadMembers99.Add((a,w,snapshot));
            }
            return reasonForFallback&&offloadMembers99.Count>0;
        }

        void TryOffloadSavedRoute99(Camera cam)
        {
            // At most one extra unload attempt every two seconds, only when
            // no normal unload was possible and no other transaction is active.
            if(Time.unscaledTime<nextSavedRouteOffload99||unifiedRoutes.Count==0)return;
            nextSavedRouteOffload99=Time.unscaledTime+2f;
            if(Unlimited.WorldStartupGate.Loading||!cam||routeWork!=null||restoreWork70!=null)return;
            // PollSave/SaveWorld own the durable save lifecycle. A completely
            // clean index and no write in flight are required for this path.
            if(loadFailed||saveDirty||saveTask!=null||dirtyPatches.Count!=0||string.IsNullOrEmpty(savePath)) {
                OffloadBlocked99("99.offloadWaitSave");return;
            }
            var player=cam.GetComponentInParent<global::PlayerController>();
            if(!player)player=FindFirstObjectByType<global::PlayerController>();
            if(!player)return;
            Vector3 focus=player.transform.position;
            if(Unlimited.DigTiming.Recording)Unlimited.DigTiming.Count("99.offloadSweep",1);
            UndergroundCaveWorld.SurfaceRoute selected=null;
            foreach(var r in unifiedRoutes.Values)
                if(CollectOffloadRoute99(r,focus)){selected=r;break;}
            if(selected==null){
                offloadMembers99.Clear();OffloadBlocked99("99.offloadNoCandidate");return;
            }
            int saved=0,virgin=0;
            using var timing=Unlimited.DigTiming.Measure("99.offloadRoute");
            try {
                // All members have been validated in this same frame. Reuse
                // the exact detached snapshots already present in savedCache.
                // The ordinary runtime restore queue will rebuild them when
                // the player returns; virgin geometry will be regenerated.
                foreach(var member in offloadMembers99) {
                    var w=member.worker;
                    if(member.snapshot!=null) {
                        pending[member.address]=member.snapshot;
                        restoreRetry.Remove(member.address);
                        restoreFallback70.Remove(member.address);
                        saved++;
                    }else virgin++;
                    patches.Remove(w);
                    try {w.Restore();}finally{Destroy(w.gameObject);}
                }
                unifiedRoutes.Remove(selected.root);
                Unlimited.DigTiming.Count("64.routeUnloaded",1);
                Unlimited.DigTiming.Count("99.routeOffloaded",1);
            }catch(Exception e){
                // If a Unity render/terrain call fails, keep the route
                // registered for normal recovery. Saved snapshots already
                // queued above remain intact and unprocessed workers remain live.
                Unlimited.DigTiming.Count("99.offloadException",1);
                Debug.LogWarning("[SavedRoute99] offload interrupted: "+e);
            }finally{
                offloadMembers99.Clear();
                Unlimited.DigTiming.Count("99.savedColumnsQueued",saved);
                Unlimited.DigTiming.Count("99.virginColumnsRetired",virgin);
                Physics.SyncTransforms();
                if(selected.world)selected.world.NotifyUnifiedDensityCommitted();
            }
        }

        // Step94: test exactly the saved-column dependency that BuildRoute
        // would reject before preparing anything. Keep the immutable plan
        // queued while these saves are pending, rather than starting a
        // transaction only to abort it and replan the same entrance.
        bool RouteWaitsForSave94(UndergroundCaveWorld.SurfaceRoute route)
        {
            if(pending.Count==0)return false;
            foreach(var a in route.bands.Keys)
                if(pending.ContainsKey(a))return true;
            // BuildRoute also includes affected columns that have a live
            // patch at the moment the transaction starts.
            foreach(var a in route.affected.Keys)
                if(pending.ContainsKey(a)&&FindPatch(new double3(a.x,0,a.y)))return true;
            return false;
        }

        void TickUnifiedSurfaceRoutes()
        {
            // Pause the route transaction during the saved-column transaction.
            // Both use the same live column registry; do not publish either
            // geometry change while its other transaction is preparing.
            if(worker||shuttingDown||loadFailed||!startupIndexReady||restoreWork70!=null||routeWorkFrame==Time.frameCount)return;
            routeWorkFrame=Time.frameCount;
            if(routeWork!=null) {
                // If the player has moved away, a newly reached entrance
                // must not wait behind a distant multi-column transaction.
                var focus=WorldFocus(FindPlayerCamera());
                bool preempt=false;
                if(!Unlimited.WorldStartupGate.Loading && RouteDistanceSquared(processingRoute,focus)>50f*50f)
                    foreach(var queued in routeQueue.Values)
                        if(queued.RootAlive&&queued.Current&&!RouteWaitsForSave94(queued)&&RouteDistanceSquared(queued,focus)<20f*20f)
                        {preempt=true;break;}
                if(preempt){AbortRouteForUrgentRestore();return;}
                bool more=false;
                try {more=routeWork.MoveNext();}
                catch(Exception e){Unlimited.DigTiming.Count("92.routeException",1);Debug.LogWarning("[CaveUnifiedDensity64] preparation failed: "+e);}
                if(more)return;
                if(routeWork is IDisposable disposable)disposable.Dispose();
                var finished=processingRoute;processingRoute=null;routeWork=null;
                if(finished!=null&&finished.RootAlive&&(!unifiedRoutes.TryGetValue(finished.root,out var done)||done!=finished))
                    finished.world.RetryUnifiedSurfaceRoute(finished.module,finished.root);
                return;
            }
            if(routeQueue.Count>0) {
                var focus=WorldFocus(FindPlayerCamera());
                UndergroundCaveWorld.SurfaceRoute next=null;
                List<Vector3Int> dead=null;float best=float.PositiveInfinity;
                int waitingForSave94=0;
                foreach(var entry in routeQueue) {
                    var r=entry.Value;
                    if(!r.RootAlive||!r.Current){
                        if(Unlimited.DigTiming.Recording)
                            Unlimited.DigTiming.Count(!r.RootAlive?"92.queuedRootUnloaded":"92.queuedTerrainRevisionOrWorld",1);
                        if(dead==null)dead=new List<Vector3Int>();
                        dead.Add(entry.Key);if(r.RootAlive&&r.world)r.world.RetryUnifiedSurfaceRoute(r.module,r.root);continue;
                    }
                    if(Unlimited.WorldStartupGate.Loading && !RouteTouchesStartup75(r,focus))continue;
                    // Leave this plan in the queue so startup/restore can
                    // see its dependencies and TryReuseSurfaceRoute can
                    // reuse it. Other ready routes still use the old ranking.
                    if(RouteWaitsForSave94(r)){waitingForSave94++;continue;}
                    // Rank by the actual entrance chain, not its potentially deep root.
                    float d=RouteDistanceSquared(r,focus);
                    // Stable tie-break toward the closest root.
                    d+=.00001f*((Vector3)r.root*50+Vector3.one*25-focus).sqrMagnitude;
                    if(d>=best)continue;next=r;best=d;
                }
                if(dead!=null)foreach(var key in dead)routeQueue.Remove(key);
                if(waitingForSave94>0&&Unlimited.DigTiming.Recording)
                    Unlimited.DigTiming.Count("94.routeWaitSaved",waitingForSave94);
                if(next!=null) {
                    routeQueue.Remove(next.root);processingRoute=next;routeWork=BuildRoute(next);
                    return;
                }
            }
            if(Time.unscaledTime<nextRouteUnload)return;
            nextRouteUnload=Time.unscaledTime+.5f;
            var unloadCamera99=FindPlayerCamera();
            var pos=WorldFocus(unloadCamera99);
            foreach(var r in unifiedRoutes.Values)
                if(r.RootAlive&&(!r.Current||!RouteComplete(this,r))&&!routeQueue.ContainsKey(r.root)){
                    if(r.world)r.world.RetryUnifiedSurfaceRoute(r.module,r.root);
                    // The retry coroutine will replan against current MapMagic tiles.
                    nextRouteUnload=Time.unscaledTime+2f;return;
                }
            UndergroundCaveWorld.SurfaceRoute remove=null;
            if(Unlimited.DigTiming.Recording)Unlimited.DigTiming.Count("97.unloadSweep",1);
            foreach(var r in unifiedRoutes.Values)if(CanUnloadRoute(r,pos)){remove=r;break;}
            if(remove==null){
                if(unifiedRoutes.Count>0&&Unlimited.DigTiming.Recording)
                    Unlimited.DigTiming.Count("97.unloadNoCandidate",1);
                TryOffloadSavedRoute99(unloadCamera99);
                return;
            }
            if(Unlimited.DigTiming.Recording)Unlimited.DigTiming.Count("97.unloadEligible",1);
            foreach(var a in remove.bands.Keys) {
                var w=FindPatch(new double3(a.x,0,a.y));
                if(!w||!w.virginEntrance)continue;
                patches.Remove(w);w.Restore();Destroy(w.gameObject);
            }
            unifiedRoutes.Remove(remove.root);
            Physics.SyncTransforms();
            if(remove.world)remove.world.NotifyUnifiedDensityCommitted();
            Unlimited.DigTiming.Count("64.routeUnloaded",1);
        }

        [ContextMenu("Audit unified Density mesh path (Step64)")]
        void AuditUnifiedDensityMesh64()
        {
            // Run manually while in Play Mode, so this is not a startup stall.
            if(!Application.isPlaying)return;
            var go=new GameObject("Unified Density audit");
            Mesh immediate=null,deferred=null;
            try {
                var cfg=go.AddComponent<DensityWorldConfig>();
                cfg.width=24;cfg.depth=24;cfg.height=65;cfg.noDigBorderVoxels=0;
                var f=new DensitySurfaceField(cfg);
                for(int x=0;x<24;x++)for(int z=0;z<24;z++){
                    float wx=f.GridToWorldX(x),wz=f.GridToWorldZ(z);
                    var col=new List<SurfacePoint>{
                        new SurfacePoint{y=0,kind=SurfaceKind.Ceiling,realX=wx,realZ=wz},
                        new SurfacePoint{y=31.25f+Mathf.Sin(wx*.2f),kind=SurfaceKind.Top,realX=wx,realZ=wz}};
                    f.surfaceCache[f.IDX(x,z)]=col;
                    if(wx*wx+wz*wz<36f)SubtractVirginVoid(col,18.2f+Mathf.Sin(wz*.3f),25.8f,wx,wz);
                }
                f.MarkGridSample(12,22,12,true);
                using(var pipeline=new DensityMeshPipeline(f,localSections:true)){
                    immediate=pipeline.BuildChunkMesh(2,16,2,22,32,22);
                    using(var job=pipeline.ScheduleChunkMesh(2,16,2,22,32,22,true))deferred=job.Finish();
                }
                if(!immediate||!deferred)throw new Exception("Missing audit geometry");
                var a=immediate.vertices;var b=deferred.vertices;
                var ta=immediate.triangles;var tb=deferred.triangles;
                if(a.Length!=b.Length||ta.Length!=tb.Length)throw new Exception("Different mesh dimensions");
                for(int j=0;j<a.Length;j++)if(!a[j].Equals(b[j]))throw new Exception("Vertex mismatch "+j);
                for(int j=0;j<ta.Length;j++)if(ta[j]!=tb[j])throw new Exception("Index mismatch "+j);
                Debug.Log($"[CaveUnifiedDensity64] AUDIT PASS: identical {a.Length} vertices and {ta.Length/3} triangles, including sharp grid sample");
            }catch(Exception e){Debug.LogError("[CaveUnifiedDensity64] AUDIT FAIL: "+e);}
            finally{if(immediate)Destroy(immediate);if(deferred)Destroy(deferred);Destroy(go);}
        }

        bool RoutePendingAt(Vector3 feet,float radius)
        {
            var address=new Vector2Int(Mathf.FloorToInt(feet.x/16f)*16,Mathf.FloorToInt(feet.z/16f)*16);
            bool Near(UndergroundCaveWorld.SurfaceRoute route){
                if(route==null||!route.RootAlive||!route.Current)return false;
                for(int x=-1;x<=1;x++)for(int z=-1;z<=1;z++) {
                    var a=address+new Vector2Int(x*16,z*16);
                    if(!route.bands.TryGetValue(a,out var bands))continue;
                    float dx=Mathf.Max(0,Mathf.Max(a.x-feet.x,feet.x-a.x-16));
                    float dz=Mathf.Max(0,Mathf.Max(a.y-feet.z,feet.z-a.y-16));
                    if(dx*dx+dz*dz>radius*radius)continue;
                    foreach(int y in bands)if(feet.y>=y-radius&&feet.y<=y+16+radius)return true;
                }
                return false;
            }
            if(Near(processingRoute))return true;
            foreach(var route in routeQueue.Values)if(Near(route))return true;
            return false;
        }
        bool TryUnifiedRouteSample(int x,int y,int z,out float value)
        {
            value=0;bool found=false;
            foreach(var route in unifiedRoutes.Values)
                if(route.TrySample(x,y,z,out var d)){value=found?Mathf.Max(value,-d):-d;found=true;}
            return found;
        }
        int CountUnifiedSections(int x,int z)
        {
            var w=FindPatch(new double3(x*16,0,z*16));
            return w?w.ownedSectionKeys.Count:0;
        }
        void DescribeUnifiedSection(Vector3Int key,System.Text.StringBuilder log)
        {
            var wk=new WorldChunkKey(key.x,key.y,key.z);
            var w=FindPatch(new double3(key.x*16,0,key.z*16));
            var address=new Vector2Int(key.x*16,key.z*16);
            bool scheduled=false;
            if(processingRoute!=null)scheduled=processingRoute.bands.ContainsKey(address);
            foreach(var r in routeQueue.Values)if(r.bands.ContainsKey(address))scheduled=true;
            log.AppendLine($"  unified owner={(bool)w} queued={scheduled} imported={(w&&w.importedBands.Contains(key.y*16))} renderBand={(w&&w.meshBands.Contains(key.y*16))}");
            if(TryGetDensitySection(wk,out var collider)){
                var f=collider.GetComponent<MeshFilter>();var r=collider.GetComponent<MeshRenderer>();
                log.AppendLine($"  mesh={collider.name} verts={collider.sharedMesh.vertexCount} sameMesh={(f&&f.sharedMesh==collider.sharedMesh)} renderer={(r&&r.enabled)} collider={collider.enabled}");
            }else log.AppendLine("  no indexed mesh (uniform or unbuilt section)");
        }
    }
}
