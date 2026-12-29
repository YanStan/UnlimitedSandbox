using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace Unlimited.HybridWorld
{
    public sealed partial class HybridDensityPatchProbe
    {
        // Background preparation only: the normal Density mesh pipeline and
        // collider-bake scheduler are shared with streamed virgin entrances.
        // Pending snapshot, existing owners and actual Terrain holes stay live
        // until the new column AND its cardinal neighbours are ready.
        IEnumerator restoreWork70;
        SavedPatch restoreTarget70;
        int restoreFrame70 = -1;
        readonly HashSet<Vector2Int> restoreFallback70 = new();
        // Once per startup transaction, report elapsed time versus time spent
        // inside MoveNext. Neither count changes the scheduler or its yields.
        long restoreStarted73, restoreSliceTicks73;
        int restoreSlices73, restoreNeighbours73;
        static long RestoreClock73()=>System.Diagnostics.Stopwatch.GetTimestamp();
        static string RestoreMs73(long ticks)=>(ticks*1000.0/System.Diagnostics.Stopwatch.Frequency)
            .ToString("F1",System.Globalization.CultureInfo.InvariantCulture);


        sealed class RestoreNeighbour70
        {
            public HybridDensityPatchProbe worker;
            public GameObject previous, prepared;
            public readonly List<Mesh> meshes = new();
        }

        void StartRestore70(SavedPatch item,bool frontier=false,int frontierBand=0)
        {
            restoreTarget70 = item;
            restoreFrontier70=frontier;
            restoreStarted73=Unlimited.WorldStartupGate.Loading?RestoreClock73():0;
            restoreSliceTicks73=0;restoreSlices73=0;restoreNeighbours73=0;
            restoreWork70 = BuildSavedPatch70(item,frontier,frontierBand);
            Unlimited.DigTiming.Count("70.restoreScheduled", 1);
        }

        void DisposeRestore70(string outcome)
        {
            var work = restoreWork70;
            var item = restoreTarget70;
            restoreWork70 = null;
            restoreTarget70 = null;
            restoreFrontier70=false;
            try { (work as IDisposable)?.Dispose(); }
            finally
            {
                if(restoreStarted73!=0 && item!=null)
                {
                    Unlimited.StartupDiagnostics.LogLoop("STEP73 RESTORE x="+item.x+" z="+item.z+
                        " result="+outcome+" wallMs="+RestoreMs73(RestoreClock73()-restoreStarted73)+
                        " mainSliceMs="+RestoreMs73(restoreSliceTicks73)+" slices="+restoreSlices73+
                        " neighbours="+restoreNeighbours73+" pending="+pending.Count);
                }
                restoreStarted73=0;
            }
        }

        void CancelRestore70()
        {
            if (restoreWork70 == null) return;
            using var timing = Unlimited.DigTiming.Measure("70.restoreCancel");
            DisposeRestore70("cancelled");
            Unlimited.DigTiming.Count("70.restoreCancelled", 1);
        }

        void PumpRestore70()
        {
            if (restoreWork70 == null || restoreFrame70 == Time.frameCount) return;
            restoreFrame70 = Time.frameCount;
            using var timing = Unlimited.DigTiming.Measure("70.restoreSlice");
            var item = restoreTarget70;
            try
            {
                bool more;
                if(restoreStarted73!=0)
                {
                    long begin=RestoreClock73();
                    try { more=restoreWork70.MoveNext(); }
                    finally {restoreSlices73++;restoreSliceTicks73+=RestoreClock73()-begin;}
                }
                else more=restoreWork70.MoveNext();
                if(more)return;
                DisposeRestore70(restoreFrontier70?
                    (FindPatch(new double3(item.x,0,item.z))?"committed":"notCommitted"):
                    (pending.ContainsKey(new Vector2Int(item.x,item.z))?"notCommitted":"committed"));
            }
            catch (Exception ex)
            {
                // Never repeatedly retry a failed asynchronous path. The next
                // attempt reuses the original synchronous restore transaction.
                var address = new Vector2Int(item.x, item.z);
                bool frontier=restoreFrontier70;
                if(frontier){frontierRetry[address]=Time.unscaledTime+8f;frontierLast="deferred "+address+": "+ex.Message;}
                else {restoreFallback70.Add(address);restoreRetry[address]=Time.unscaledTime+0.15f;}
                try { DisposeRestore70("fallback"); }
                catch (Exception cleanup) { Debug.LogError("[HybridRestore70] Cleanup: " + cleanup); }
                Unlimited.DigTiming.Count("70.restoreFallback", 1);
                Unlimited.DigTiming.Note("[HybridRestore70] " + ex.GetType().Name + ": " + ex.Message.Replace('\r', ' ').Replace('\n', ' '));
                Debug.LogWarning(frontier?"[CaveFrontier] Preparation deferred: "+ex:
                    "[HybridRestore70] Preparation failed; next attempt is synchronous: "+ex);
            }
        }

        IEnumerator BuildSavedPatch70(SavedPatch item,bool frontier,int frontierBand)
        {
            var address = new Vector2Int(item.x, item.z);
            var futureNeighbour = new HashSet<Vector2Int> { address };
            var neighbours = new List<RestoreNeighbour70>(8);
            int topology = columnTopologyRevision;
            int history = strikes.Count;
            HybridDensityPatchProbe staged = null;
            bool committed = false, changedHeight = false, publicationStarted = false;
            var watchedTerrains = new HashSet<Terrain>();
            void OnHeightChanged(Terrain tile, RectInt region, bool synched)
            {
                if (watchedTerrains.Contains(tile)) changedHeight = true;
            }

            bool Valid()
            {
                if (shuttingDown || loadFailed || changedHeight ||
                    columnTopologyRevision != topology || strikes.Count != history ||
                    FindPatch(new double3(item.x, 0, item.z))) return false;
                if(frontier) {if(!FrontierUnowned(address))return false;}
                else if(!pending.TryGetValue(address,out var current)||!ReferenceEquals(current,item))return false;
                if (staged && !staged.PreparedTerrainValid()) return false;
                foreach (var n in neighbours)
                {
                    if (!n.worker || n.worker.patch != n.previous ||
                        !n.previous || !n.worker.ValidTileLease()) return false;
                }
                return true;
            }

            TerrainCallbacks.heightmapChanged += OnHeightChanged;
            try
            {
                if (!TileReady(item) || !Valid()) yield break;
                // Snapshot the exact set used by the synchronous neighbour
                // refresh. Topology/history changes invalidate the transaction.
                foreach (var n in patches)
                {
                    if (!n || !n.patch || !n.ValidTileLease()) continue;
                    var o = WorldCoordinates.DensityOrigin(n.activeKey);
                    if (Math.Max(Math.Abs(o.x - item.x), Math.Abs(o.z - item.z)) > 16) continue;
                    neighbours.Add(new RestoreNeighbour70 { worker = n, previous = n.patch });
                    watchedTerrains.Add(n.terrain);
                }
                restoreNeighbours73=neighbours.Count;
                var go = new GameObject("Hybrid Patch State");
                go.transform.SetParent(transform, false);
                staged = go.AddComponent<HybridDensityPatchProbe>();
                staged.worker = true;
                staged.owner = this;
                using (Unlimited.DigTiming.Measure("70.restorePrepare"))
                    {
                        staged.PreparePatch(false,new Vector3(item.x+8,item.baseY,item.z+8),frontier?null:item);
                        if(frontier){
                            staged.virginEntrance=true;staged.frontierGenerated=true;
                            // Band plus both vertical halo bands must come from the real source.
                            // The initial surface import can skip unavailable samples.
                            // Force a strict local re-import even if a default
                            // surface band happened to be marked imported.
                            for(int y=frontierBand-16;y<=frontierBand+16;y+=16)
                                staged.importedBands.Remove(y);
                            staged.PrepareLocalDensity(new Vector3(item.x+8,frontierBand+8,item.z+8),0f);
                            var sample=frontierWitness;
                            if(!staged.TryFrontierSample(sample.x-item.x+4,sample.y,sample.z-item.z+4,out bool actualAir)||actualAir!=frontierExpectedAir)
                                throw new Exception("Imported source witness does not match expected "+(frontierExpectedAir?"AIR":"SOLID")+" at "+sample+"; no owner published");
                            var pos=staged.patch.transform.position;pos.y=staged.activeBaseY;
                            staged.patch.transform.position=pos;
                        }
                    }
                watchedTerrains.Add(staged.terrain);
                yield return null;

                var futureOwners=new Dictionary<Vector2Int,HybridDensityPatchProbe>{{address,staged}};
                var build = staged.BuildGeometryBudgeted(futureOwners);
                try
                {
                    while (Valid() && build.MoveNext()) yield return build.Current;
                }
                finally { (build as IDisposable)?.Dispose(); }
                if (!Valid()) yield break;

                // Build the neighbours against the future column ownership.
                // Never turn off their current roots during preparation.
                foreach (var entry in neighbours)
                {
                    if (!Valid()) yield break;
                    var n = entry.worker;
                    var root = new GameObject("Hybrid Density Patch");
                    entry.prepared = root;
                    root.SetActive(false);
                    root.transform.SetParent(n.transform, false);
                    root.transform.position = entry.previous.transform.position;
                    var field = n.activeField;
                    bool wasOpen = field.HasOpenCubicView;
                    var oldNeighbours = n.stagedNeighbours;
                    var rebuild = n.BuildGeometryCore(field, n.activeKey, n.activeBaseY,
                        n.activeTopY, root, entry.meshes, null, false, true,futureOwners:futureOwners);
                    try
                    {
                        while (Valid())
                        {
                            bool more;
                            // The temporary ownership view is visible only to
                            // this MoveNext call, not other systems between frames.
                            n.stagedNeighbours = futureNeighbour;
                            try
                            {
                                using (Unlimited.DigTiming.Measure("70.neighbourSlice"))
                                    more = rebuild.MoveNext();
                            }
                            finally { n.stagedNeighbours = oldNeighbours; }
                            if (!more) break;
                            yield return rebuild.Current;
                        }
                    }
                    finally
                    {
                        (rebuild as IDisposable)?.Dispose();
                        n.stagedNeighbours = oldNeighbours;
                        if (!wasOpen) field.ReleaseCubicReadView();
                    }
                    if (!Valid()) yield break;
                }

                // All mesh/bake jobs have completed and all staged colliders
                // have their final sharedMesh. No job survives the publication.
                if (!Valid()) yield break;
                using (Unlimited.DigTiming.Measure("70.restoreCommit"))
                {
                    // The old synchronous activation does the same hole mask,
                    // lease, physics readback and validation.
                    publicationStarted = true;
                    staged.ActivatePreparedPatch(false);
                    RegisterPatch(staged);
                    foreach (var entry in neighbours)
                    {
                        var n = entry.worker;
                        entry.previous.SetActive(false);
                        n.patch = entry.prepared;
                        n.patch.SetActive(true);
                        n.RefreshSectionIndex();
                    }
                    Physics.SyncTransforms();

                    // Only after all live roots/indices were installed do we
                    // remove the saved-pending flag and release old geometry.
                    if(!frontier){
                        pending.Remove(address);restoreRetry.Remove(address);restoreFallback70.Remove(address);
                    }
                    committed = true;
                    // Preserve the ordinary route scheduler’s 150 ms selection
                    // interval when there is route work or gameplay is live.
                    // A completed, fully validated startup transaction can
                    // schedule the next column without an artificial 40 ms
                    // gap. Keep retries and route/gameplay fairness unchanged.
                    nextLoad = Time.unscaledTime + (Unlimited.WorldStartupGate.Loading &&
                        routeWork==null && routeQueue.Count==0 ? 0f : RestoreSelectionInterval71);
                    foreach (var entry in neighbours)
                    {
                        var n = entry.worker;
                        Destroy(entry.previous);
                        foreach (var m in n.meshes) if (m) Destroy(m);
                        n.meshes.Clear();
                        n.meshes.AddRange(entry.meshes);
                    }
                    Unlimited.DigTiming.Count("restoredPatches", 1);
                    Unlimited.DigTiming.Count("70.restoreCommitted", 1);
                    Unlimited.DigTiming.Count("70.neighboursCommitted", neighbours.Count);
                    if(frontier){
                        frontierRetry.Remove(address);frontierLast=$"committed {address} band={frontierBand} witness={frontierWitness} expected={(frontierExpectedAir?"AIR":"SOLID")} core={frontierCoreWitness}";
                        try {VerifyFrontierCollision();}
                        catch(Exception check){frontierLastCheck="probe failed: "+check.Message;}
                        Unlimited.DigTiming.Count("geometry.frontierCommitted",1);
                        Debug.Log($"[CaveFrontier] Built missing owner {item.x},{item.z} band={frontierBand}; rebuilt {neighbours.Count} neighbours");
                        var world=FindFirstObjectByType<Unlimited.Caves.UndergroundCaveWorld>();
                        if(world)world.NotifyUnifiedDensityCommitted();
                    }else Debug.Log($"[HybridLoad] Restored patch {item.x}, {item.z}; pending {pending.Count}");
                }
            }
            finally
            {
                TerrainCallbacks.heightmapChanged -= OnHeightChanged;
                if (!committed)
                {
                    if(frontier)frontierLast=$"abandoned {address} band={frontierBand} witness={frontierWitness}";
                    // Undo a partially published group if activation/indexing
                    // failed. Previous meshes were deliberately not destroyed.
                    foreach (var entry in neighbours)
                    {
                        var n = entry.worker;
                        if (n && n.patch == entry.prepared && entry.prepared)
                        {
                            entry.prepared.SetActive(false);
                            n.patch = entry.previous;
                            if (entry.previous) entry.previous.SetActive(true);
                            n.RefreshSectionIndex();
                        }
                        if (entry.prepared) Destroy(entry.prepared);
                        foreach (var m in entry.meshes) if (m) Destroy(m);
                    }
                    if (staged)
                    {
                        patches.Remove(staged);
                        staged.Restore();
                        Destroy(staged.gameObject);
                    }
                    if (publicationStarted) Physics.SyncTransforms();
                    Unlimited.DigTiming.Count("70.restoreAbandoned", 1);
                }
            }
        }
    }
}
