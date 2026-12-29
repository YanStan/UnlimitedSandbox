using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using Unity.Mathematics;
using Unity.Jobs;
using UnityEngine.InputSystem;
using Unlimited.DensityTest;
using Unlimited.Caves;
using Unlimited.Items;

namespace Unlimited.HybridWorld
{
    // Read-only integration test: existing Density mesher, real MapMagic heights.
    [DefaultExecutionOrder(100)]
    public sealed partial class HybridDensityPatchProbe : MonoBehaviour
    {
        static HybridDensityPatchProbe startupCoordinator;
        bool startupIndexReady;
        // Shared by all inactive staging workers during startup. A neighbour
        // build must not start a fresh budget in the same frame.
        static int startupBudgetFrame74=-1;
        static long startupBudgetDeadline74;
        static int startupMeshWaits74,startupBakeWaits74,startupJobYields74,startupBakeYields74,startupBudgetYields74;
        static bool StartupBudgetAvailable74()
        {
            if(!Unlimited.WorldStartupGate.Loading)return false;
            long now=System.Diagnostics.Stopwatch.GetTimestamp();
            if(startupBudgetFrame74!=Time.frameCount)
            {
                startupBudgetFrame74=Time.frameCount;
                startupBudgetDeadline74=now+System.Diagnostics.Stopwatch.Frequency*16L/1000L;
            }
            // Soft budget: completing one already scheduled job may overrun.
            // Recheck before each further wait. No extra job is scheduled.
            return now<startupBudgetDeadline74;
        }
        static int streamingSliceFrame=-1;
        static long streamingSliceDeadline;
        static bool StreamingSliceAvailable()
        {
            if(Unlimited.WorldStartupGate.Loading)return StartupBudgetAvailable74();
            long now=System.Diagnostics.Stopwatch.GetTimestamp();
            if(streamingSliceFrame!=Time.frameCount)
            {
                streamingSliceFrame=Time.frameCount;
                streamingSliceDeadline=now+System.Diagnostics.Stopwatch.Frequency*6L/1000L;
            }
            return now<streamingSliceDeadline;
        }
        internal static string StartupDiagnosticState()
        {
            var r=startupCoordinator;
            return !r?"coordinator missing":
                $"indexReady={r.startupIndexReady} pending={r.pending.Count} active={r.patches.Count} restoreWorking={r.restoreWork70!=null} routeQueue={r.routeQueue.Count} routeWorking={r.routeWork!=null} fastMeshWaits74={startupMeshWaits74} fastBakeWaits74={startupBakeWaits74} jobYields74={startupJobYields74} bakeYields74={startupBakeYields74} budgetYields74={startupBudgetYields74}";
        }

        // Spawn/rejoin requires the final saved floor, including a requested
        // procedural entrance. During walking, a virgin entrance being prepared
        // does NOT invalidate the old live Terrain/Density/cave colliders.
        internal static bool StartupAreaReady(Vector3 feet,float radius) =>
            CheckAreaReady(feet,radius,true,out _);

        internal static bool RuntimeAreaReady(Vector3 feet,float radius,out string reason) =>
            CheckAreaReady(feet,radius,false,out reason);

        // Wait for all work belonging to the initially streamed terrain, not
        // every saved column of an infinite world. Let the normal staged
        // restoration/route pump finish; never publish incomplete geometry.
        internal static bool CriticalStartupReady75(Vector3 position,out string reason)
        {
            var root=startupCoordinator;
            if(!root || !root.startupIndexReady){reason="Indexing density saves";return false;}
            if(CheckAreaReady(position,Unlimited.WorldStartupGate.CriticalRadius75,true,out string detail))
            {reason=null;return true;}
            reason=detail=="saved-column"?"Restoring starting density column":
                detail=="entrance-startup"?"Preparing entrance at starting point":
                detail=="invalid-density-owner"?"Repairing starting geometry":"Preparing starting density";
            return false;
        }
        // Same AABB/sphere overlap as the existing route-pending test, with
        // both horizontal and vertical checks. An entrance at another depth
        // or beyond the spawn safety radius cannot hold up initial loading.
        static bool RouteTouchesStartup75(UndergroundCaveWorld.SurfaceRoute route,Vector3 position)
        {
            if(route==null || !route.RootAlive || !route.Current)return false;
            float radius=Unlimited.WorldStartupGate.CriticalRadius75;
            var center=new Vector2Int(Mathf.FloorToInt(position.x/16f)*16,Mathf.FloorToInt(position.z/16f)*16);
            for(int z=-1;z<=1;z++)for(int x=-1;x<=1;x++)
            {
                var a=center+new Vector2Int(x*16,z*16);
                if(!route.bands.TryGetValue(a,out var bands))continue;
                float dx=Mathf.Max(0f,Mathf.Max(a.x-position.x,position.x-a.x-16f));
                float dz=Mathf.Max(0f,Mathf.Max(a.y-position.z,position.z-a.y-16f));
                if(dx*dx+dz*dz>radius*radius)continue;
                foreach(int y in bands)if(position.y>=y-radius && position.y<=y+16f+radius)return true;
            }
            return false;
        }
        bool CriticalRestore75(SavedPatch item,Vector3 position)
        {
            float radius=Unlimited.WorldStartupGate.CriticalRadius75;
            // Match CheckAreaReady's conservative rectangular footprint,
            // including a column at a boundary or negative coordinate.
            int x0=Mathf.FloorToInt((position.x-radius)/16f),x1=Mathf.FloorToInt((position.x+radius)/16f);
            int z0=Mathf.FloorToInt((position.z-radius)/16f),z1=Mathf.FloorToInt((position.z+radius)/16f);
            if(item.x>=x0*16 && item.x<=x1*16 && item.z>=z0*16 && item.z<=z1*16)return true;
            var address=new Vector2Int(item.x,item.z);
            // BuildRoute cannot commit while any saved route member is still
            // pending. Restore those dependencies too; otherwise a narrow
            // startup filter can deadlock a spawn inside an entrance.
            if(RouteTouchesStartup75(processingRoute,position) && processingRoute.bands.ContainsKey(address))return true;
            foreach(var route in routeQueue.Values)
                if(RouteTouchesStartup75(route,position) && route.bands.ContainsKey(address))return true;
            return false;
        }
        internal static bool InitialSurfacesReady(out string reason)
        {
            var root=startupCoordinator;
            reason=null;
            if(!root || !root.startupIndexReady){reason="Indexing density saves";return false;}
            if(root.restoreWork70!=null){reason="Restoring saved surfaces";return false;}
            foreach(var entry in root.pending)
                if(root.TileReady(entry.Value)){reason="Restoring saved surfaces ("+root.pending.Count+")";return false;}
            if(root.routeWork!=null || root.routeQueue.Count>0){reason="Generating cave entrances";return false;}
            foreach(var route in root.unifiedRoutes.Values)
                if(route.RootAlive && !RouteComplete(root,route)){reason="Completing cave entrances";return false;}
            foreach(var w in root.patches)
                if(!w || !w.patch || !w.ValidTileLease()){reason="Rebinding surface geometry";return false;}
            return true;
        }
        internal static bool InitialRouteReady(Vector3Int key)
        {
            var root=startupCoordinator;
            return root && root.unifiedRoutes.TryGetValue(key,out var route) && RouteComplete(root,route);
        }

        Vector2Int movementPriority65;
        float movementPriorityUntil65=-1f;
        int lastIgnoredRouteFrame65=-1;
        static bool CheckAreaReady(Vector3 feet,float radius,bool startup,out string reason)
        {
            reason=null;
            var root=startupCoordinator;
            if(!root)return true;
            if(!root.startupIndexReady){reason="save-index";return false;}
            if(startup && root.RoutePendingAt(feet,radius)){reason="entrance-startup";return false;}
            int x0=Mathf.FloorToInt((feet.x-radius)/16f),x1=Mathf.FloorToInt((feet.x+radius)/16f);
            int z0=Mathf.FloorToInt((feet.z-radius)/16f),z1=Mathf.FloorToInt((feet.z+radius)/16f);
            for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++) {
                var address=new Vector2Int(x*16,z*16);
                // Pending saved edits or a recycled lease still require protection.
                if(root.pending.ContainsKey(address)){
                    // Spawn/rejoin is urgent too: retain the old direct
                    // restore for any saved column holding the player.
                    root.movementPriority65=address;
                    root.movementPriorityUntil65=Time.unscaledTime+.5f;
                    reason="saved-column";return false;
                }
                if(root.columnOwners.TryGetValue(new WorldChunkKey(x,0,z),out var w) &&
                    (!w || !w.patch || !w.patch.activeInHierarchy || !w.ValidTileLease())){
                    reason="invalid-density-owner";return false;
                }
            }
            // Count old Step64 false movement gates while profiling only.
            // No route scan in the normal, unprofiled hot path.
            if(!startup && Unlimited.DigTiming.Recording &&
                root.lastIgnoredRouteFrame65!=Time.frameCount && root.RoutePendingAt(feet,radius)){
                root.lastIgnoredRouteFrame65=Time.frameCount;
                Unlimited.DigTiming.Count("65.virginRouteGateIgnored",1);
            }
            return true;
        }

        internal static string DescribeMovementArea65(Vector3 p,Collider hit)
        {
            var root=startupCoordinator;
            if(!root)return "densityRegistry=absent";
            var address=new Vector2Int(Mathf.FloorToInt(p.x/16f)*16,Mathf.FloorToInt(p.z/16f)*16);
            var key=WorldCoordinates.DensityAt(new double3(p.x,p.y,p.z));
            var w=root.FindPatch(new double3(address.x,0,address.y));
            bool indexed=hit && root.sectionColliders.Contains(hit);
            bool section=root.TryGetDensitySection(key,out var col);
            return $"column={address} savedPending={root.pending.ContainsKey(address)} routePending={root.RoutePendingAt(p,.65f)} owner={(bool)w}"+
                $" validLease={(w&&w.ValidTileLease())} section={section} hitIndexed={indexed}"+
                $" indexedCollider={(section?col.GetEntityId().ToString():"none")} routeQueue={root.routeQueue.Count} routeWorking={root.routeWork!=null}";
        }

#if UNITY_EDITOR
        [UnityEditor.MenuItem("Unlimited/Diagnostics/Run density regression tests (Play Mode)")]
        static void RunDensityRegressionTests76()
        {
            if(!Application.isPlaying || Unlimited.WorldStartupGate.Loading)
            {Debug.LogWarning("[STEP76] Run density regression tests after entering the world.");return;}
            TestSectionAddresses();
            TestLocalDensityBands();
            TestLocalMeshWindow();
            TestCubicSnapshot();
            TestCubicRuntimeStorage();
            TestLocalBrushWindow();
            try { GridBrush.TestTargets(); TestGridDensity(); Debug.Log("[GridBrush] PASS: targeting, density and saved grid masks"); }
            catch(Exception e) { Debug.LogError("[GridBrush] FAIL: "+e); }
        }
#endif
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install() {
            using var diagnostic=Unlimited.StartupDiagnostics.Measure("HybridDensityPatchProbe.Install STEP76");
            var caveWorldForOre=FindFirstObjectByType<UndergroundCaveWorld>();
            WorldOre.Initialize(caveWorldForOre?caveWorldForOre.seed:12345);
            var probe = new GameObject("Hybrid Density Patch Probe").AddComponent<HybridDensityPatchProbe>();
            startupCoordinator=probe;
            // Begin I/O at the earliest point at which scene identity is available.
            probe.BeginIndexLoad76();
            startupBudgetFrame74=-1;startupBudgetDeadline74=0;
            startupMeshWaits74=startupBakeWaits74=startupJobYields74=startupBakeYields74=startupBudgetYields74=0;
            Unlimited.StartupDiagnostics.Mark("STEP74 startup mesh scheduling: shared 16 ms soft budget; ordinary gameplay unchanged");
            if (!FindFirstObjectByType<SurfaceDensityRockStreamer>()) probe.gameObject.AddComponent<SurfaceDensityRockStreamer>();
            var settings = UnityEngine.Object.FindFirstObjectByType<HybridWorldSettings>();
            if (settings != null) {
                probe.debrisEnabled = settings.debrisEnabled;
                probe.debrisPerHit = settings.debrisPerHit;
                probe.debrisPickupDelay = settings.debrisPickupDelay;
                probe.debrisPickupSpeed = settings.debrisPickupSpeed;
                probe.sphereRadius = settings.sphereRadius;
                probe.hemisphereRadius = settings.hemisphereRadius;
                probe.smoothCubeSize = settings.smoothCubeSize;
                probe.sharpCubeSize = settings.sharpCubeSize;
                probe.smoothCubeRounding = settings.smoothCubeRounding;
            } else Debug.LogWarning("[HybridBrush] No Hybrid World Settings in scene; using defaults.");
        }
        [Header("Brush sizes (metres)")]
        [Min(0.5f)] public float sphereRadius = 3f;
        [Min(0.5f)] public float hemisphereRadius = 3f;
        [Min(1f)] public float smoothCubeSize = 2f;
        [Min(1f)] public float sharpCubeSize = 2f;
        [Min(0f)] public float smoothCubeRounding = 0.5f;
        public bool debrisEnabled = true;
        [Range(1,64)] public int debrisPerHit = 24;
        [Min(0f)] public float debrisPickupDelay = 0.7f;
        [Min(0.1f)] public float debrisPickupSpeed = 5f;
        readonly List<Vector2> sizeStrikes = new List<Vector2>();
        Vector2 BrushSize() {
            switch(brushShape) {
                case DensityBrushShape.Hemisphere: return new Vector2(Mathf.Max(0.5f,hemisphereRadius),0);
                case DensityBrushShape.SmoothCube: return new Vector2(Mathf.Max(1f,smoothCubeSize)*0.5f,Mathf.Clamp(smoothCubeRounding,0,Mathf.Max(1f,smoothCubeSize)*0.5f));
                case DensityBrushShape.SharpCube: return new Vector2(Mathf.Max(1f,sharpCubeSize)*0.5f,0);
                default: return new Vector2(Mathf.Max(0.5f,sphereRadius),0);
            }
        }
        [Serializable] sealed class SavedStrike {
            public Vector3 position;
            public bool build;
            public string shape;
            public Vector2 size;
        }
        [Serializable] sealed class SavedWorld {
            public int version = 6;
            public List<SavedPatch> patches = new List<SavedPatch>();
            public List<SavedFootprint> footprints = new List<SavedFootprint>();
            public List<SavedCube> cubes = new List<SavedCube>();
            public string scene;
            public List<SavedStrike> operations = new List<SavedStrike>();
            public List<PaintedCell> paintedCells = new List<PaintedCell>();
        }
        [Serializable] sealed class PaintedCell {
            public Vector3Int position;
            public ItemId item;
        }
        readonly Dictionary<Vector3Int,ItemId> paintCells=new Dictionary<Vector3Int,ItemId>();
        readonly Dictionary<Vector3Int,int> paintSections=new Dictionary<Vector3Int,int>();
        [Serializable] sealed class SavedColumn {
            public bool present;
            public List<SurfacePoint> points;
        }
        [Serializable] sealed class SavedPatch {
            public int x, z, baseY, topY;
            public List<SavedColumn> columns = new List<SavedColumn>();
            public Vector3Int[] sharpCells;
            public List<SavedSection> sections;
            public bool[] presentColumns;
            public bool localBands;
            public int[] importedBands, meshBands;
        }
        [Serializable] sealed class SavedSection {
            public int y;
            public List<SavedSectionPoint> points = new List<SavedSectionPoint>();
        }
        [Serializable] sealed class SavedSectionPoint {
            public int column, order;
            public SurfacePoint point;
        }
        // v6: XYZ-addressed payload. The XZ footprint is only the terrain-hole lease
        // and lossless coordinate frame for the existing interval editor. No point or
        // sharp-cell data is duplicated in the footprint record.
        [Serializable] sealed class SavedFootprint {
            public int x,z,baseY,topY;
            public int pointCount,sharpCount,importCount,renderCount;
            public bool[] presentColumns;
        }
        [Serializable] sealed class SavedCube {
            public int x,y,z; // chunk indices, not metres
            public bool imported, rendered;
            public List<SavedSectionPoint> points = new List<SavedSectionPoint>();
            public List<Vector3Int> sharp = new List<Vector3Int>();
        }
        static SavedWorld EncodeCubicSnapshot(string scene, IEnumerable<SavedPatch> source) {
            var world=new SavedWorld { scene=scene };
            var footprints=new HashSet<Vector2Int>();
            foreach(var item in source) {
                if(item==null || item.x%16!=0 || item.z%16!=0 || item.baseY%16!=0 || item.topY%16!=0 || item.topY<=item.baseY || !footprints.Add(new Vector2Int(item.x,item.z)))
                    throw new Exception("Invalid cubic snapshot footprint");
                ValidateBands(item);
                var columns=DecodeColumns(item);
                var footprint=new SavedFootprint { x=item.x,z=item.z,baseY=item.baseY,topY=item.topY,presentColumns=new bool[columns.Length] };
                world.footprints.Add(footprint);
                var cubes=new SortedDictionary<int,SavedCube>();
                SavedCube Cube(int y) {
                    if(!cubes.TryGetValue(y,out var cube)) { cube=new SavedCube { x=item.x/16,y=y,z=item.z/16 }; cubes.Add(y,cube); }
                    return cube;
                }
                for(int i=0;i<columns.Length;i++) {
                    var column=columns[i]; footprint.presentColumns[i]=column!=null;
                    if(column==null) continue;
                    for(int j=0;j<column.Count;j++) {
                        var point=column[j];
                        if(float.IsNaN(point.y)||float.IsInfinity(point.y)) throw new Exception("Non-finite saved density point");
                        // Preserve exact old coordinates, ordering and WallCut offsets.
                        Cube((int)Math.Floor((item.baseY+point.y)/16f)).points.Add(new SavedSectionPoint { column=i,order=j,point=point });
                    }
                }
                foreach(var cell in item.sharpCells ?? Array.Empty<Vector3Int>())
                    Cube(checked((int)WorldCoordinates.FloorDiv(checked(item.baseY+cell.y),16))).sharp.Add(cell);
                if(item.localBands) {
                    foreach(int y in item.importedBands) Cube(y/16).imported=true;
                    foreach(int y in item.meshBands) Cube(y/16).rendered=true;
                } else {
                    // v3/v4 used every band within the saved field. Preserve that
                    // interpretation on migration rather than regenerate old caves.
                    for(long y=item.baseY;y<item.topY;y+=16) {
                        var cube=Cube(checked((int)(y/16))); cube.imported=true; cube.rendered=y>item.baseY;
                    }
                }
                foreach(var cube in cubes.Values) {
                    footprint.pointCount+=cube.points.Count; footprint.sharpCount+=cube.sharp.Count;
                    if(cube.imported) footprint.importCount++; if(cube.rendered) footprint.renderCount++;
                }
                world.cubes.AddRange(cubes.Values);
            }
            return world;
        }
        static List<SavedPatch> DecodeCubicSnapshot(SavedWorld world) {
            if(world.footprints==null || world.cubes==null || (world.patches!=null && world.patches.Count!=0)) throw new Exception("Invalid v6 snapshot layout");
            var patches=new Dictionary<Vector2Int,SavedPatch>();
            var headers=new Dictionary<Vector2Int,SavedFootprint>();
            var imports=new Dictionary<Vector2Int,List<int>>();
            var renders=new Dictionary<Vector2Int,List<int>>();
            var sharp=new Dictionary<Vector2Int,List<Vector3Int>>();
            foreach(var h in world.footprints) {
                if(h==null || h.x%16!=0 || h.z%16!=0 || h.baseY%16!=0 || h.topY%16!=0 || h.topY<=h.baseY || h.presentColumns==null || h.presentColumns.Length!=576)
                    throw new Exception("Invalid v6 footprint");
                var k=new Vector2Int(h.x/16,h.z/16);
                patches.Add(k,new SavedPatch { x=h.x,z=h.z,baseY=h.baseY,topY=h.topY,presentColumns=h.presentColumns,localBands=true,sections=new List<SavedSection>() });
                headers.Add(k,h); imports.Add(k,new List<int>()); renders.Add(k,new List<int>()); sharp.Add(k,new List<Vector3Int>());
            }
            var seen=new HashSet<WorldChunkKey>();
            foreach(var cube in world.cubes) {
                if(cube==null || cube.points==null || cube.sharp==null || !seen.Add(new WorldChunkKey(cube.x,cube.y,cube.z))) throw new Exception("Invalid or duplicate v6 cube");
                var k=new Vector2Int(cube.x,cube.z);
                if(!patches.TryGetValue(k,out var item)) throw new Exception("Orphan v6 cube");
                int y=checked(cube.y*16);
                if(cube.imported) imports[k].Add(y);
                if(cube.rendered) renders[k].Add(y);
                if(cube.points.Count!=0) item.sections.Add(new SavedSection { y=cube.y,points=cube.points });
                foreach(var cell in cube.sharp) {
                    if(WorldCoordinates.FloorDiv(checked(item.baseY+cell.y),16)!=cube.y) throw new Exception("Misplaced v6 sharp cell");
                    sharp[k].Add(cell);
                }
            }
            foreach(var entry in patches) {
                var k=entry.Key; var item=entry.Value;
                item.importedBands=imports[k].ToArray(); item.meshBands=renders[k].ToArray(); item.sharpCells=sharp[k].ToArray();
                var header=headers[k]; int pointCount=0;
                foreach(var section in item.sections) pointCount+=section.points.Count;
                if(pointCount!=header.pointCount || item.sharpCells.Length!=header.sharpCount || item.importedBands.Length!=header.importCount || item.meshBands.Length!=header.renderCount)
                    throw new Exception("Incomplete v6 cube payload");
                ValidateBands(item); DecodeColumns(item);
            }
            return new List<SavedPatch>(patches.Values);
        }
        static void TestCubicSnapshot() {
            try {
                var item=new SavedPatch { x=-32,z=48,baseY=-100032,topY=128,localBands=true,
                    importedBands=new[]{-100032,-100016,96,112},meshBands=new[]{-100016,96},
                    sharpCells=new[]{new Vector3Int(1,16,2),new Vector3Int(3,100129,4)} };
                for(int i=0;i<576;i++) item.columns.Add(new SavedColumn { present=i!=1,points=new List<SurfacePoint>() });
                item.columns[0].points.AddRange(new[]{new SurfacePoint { y=0,kind=SurfaceKind.Ceiling },new SurfacePoint { y=17.25f,kind=SurfaceKind.Top },new SurfacePoint { y=17.25f,kind=SurfaceKind.WallCut,realX=-11.75f },new SurfacePoint { y=100130.5f,kind=SurfaceKind.Ceiling },new SurfacePoint { y=100150,kind=SurfaceKind.Top }});
                var world=EncodeCubicSnapshot("test",new[]{item});
                if(world.patches.Count!=0 || world.cubes.Count>8) throw new Exception("Unexpected vertical gap allocation");
                var copy=JsonUtility.FromJson<SavedWorld>(JsonUtility.ToJson(world));
                var restored=DecodeCubicSnapshot(copy)[0];
                var a=DecodeColumns(item); var b=DecodeColumns(restored);
                for(int i=0;i<a.Length;i++) {
                    if((a[i]==null)!=(b[i]==null)) throw new Exception("Null column changed");
                    if(a[i]==null) continue;
                    if(a[i].Count!=b[i].Count) throw new Exception("Column length changed");
                    for(int j=0;j<a[i].Count;j++) if(!a[i][j].Equals(b[i][j])) throw new Exception("Point changed");
                }
                if(!new HashSet<int>(item.importedBands).SetEquals(restored.importedBands) || !new HashSet<int>(item.meshBands).SetEquals(restored.meshBands) || !new HashSet<Vector3Int>(item.sharpCells).SetEquals(restored.sharpCells)) throw new Exception("Band or sharp data changed");
                var removed=copy.cubes[0]; copy.cubes.RemoveAt(0); bool missingRejected=false;
                try { DecodeCubicSnapshot(copy); } catch(Exception) { missingRejected=true; }
                if(!missingRejected) throw new Exception("Missing cube accepted");
                copy.cubes.Add(removed); copy.cubes.Add(removed); bool rejected=false;
                try { DecodeCubicSnapshot(copy); } catch(Exception) { rejected=true; }
                if(!rejected) throw new Exception("Duplicate cube accepted");
                Debug.Log("[CaveDensityCubicSave] PASS: sparse XYZ, exact legacy roundtrip, negative coordinates, missing/duplicate rejection");
            } catch(Exception e) { Debug.LogError("[CaveDensityCubicSave] FAIL: "+e); }
        }
        string savePath;
        readonly Dictionary<Vector2Int,SavedPatch> pending = new Dictionary<Vector2Int,SavedPatch>();
        readonly Dictionary<Vector2Int,SavedPatch> savedCache = new Dictionary<Vector2Int,SavedPatch>();
        readonly HashSet<HybridDensityPatchProbe> dirtyPatches = new HashSet<HybridDensityPatchProbe>();
        Task saveTask;
        bool saveDirty;
        float nextSave;
        string saveScene;
        bool shuttingDown;
        bool loadFailed;
        float nextLoad;
        readonly Dictionary<Vector2Int,float> restoreRetry = new Dictionary<Vector2Int,float>();
        float nextRestoreDiagnostic;
        SavedPatch Capture(HybridDensityPatchProbe w) {
            bool wasOpen=w.activeField.HasOpenCubicView;
            try {
                var origin=WorldCoordinates.DensityOrigin(w.activeKey);
                var saved=new SavedPatch { x=(int)origin.x,z=(int)origin.z,baseY=w.activeBaseY,topY=w.activeTopY,sharpCells=w.activeField.CopySharpCells() };
                var cache=w.activeField.surfaceCache;
                saved.localBands=true;
                saved.importedBands=SortedBands(w.importedBands);
                saved.meshBands=SortedBands(w.meshBands);
                saved.presentColumns=new bool[cache.Length];
                var sections=new SortedDictionary<int,SavedSection>();
                for(int i=0;i<cache.Length;i++) {
                    var column=cache[i]; saved.presentColumns[i]=column!=null;
                    if(column==null) continue;
                    for(int j=0;j<column.Count;j++) {
                        var point=column[j];
                        int y=Mathf.FloorToInt((saved.baseY+point.y)/16f);
                        if(!sections.TryGetValue(y,out var section)) { section=new SavedSection { y=y }; sections.Add(y,section); }
                        section.points.Add(new SavedSectionPoint { column=i,order=j,point=point });
                    }
                }
                saved.sections=new List<SavedSection>(sections.Values);
                return saved;
            } finally { if(!wasOpen) w.activeField.ReleaseCubicReadView(); }
        }
        static List<SurfacePoint>[] DecodeColumns(SavedPatch item) {
            const int count=576;
            var result=new List<SurfacePoint>[count];
            // JsonUtility may deserialize absent lists/arrays as empty collections.
            // Decide by the actual payload, never by a null-list check alone.
            bool validMask=item.presentColumns!=null && item.presentColumns.Length==count;
            bool hasSections=item.sections!=null && item.sections.Count!=0;
            if(!validMask && !hasSections && item.columns!=null && item.columns.Count==count) {
                for(int i=0;i<count;i++) {
                    var c=item.columns[i];
                    if(c==null) throw new Exception($"Missing legacy column {i}");
                    result[i]=c.present?new List<SurfacePoint>(c.points ?? throw new Exception("Missing saved points")):null;
                }
                return result;
            }
            if(!validMask || item.sections==null)
                throw new Exception($"Invalid section column mask at ({item.x},{item.z}): mask={item.presentColumns?.Length ?? -1}, sections={item.sections?.Count ?? -1}, legacyColumns={item.columns?.Count ?? -1}; expected {count}");
            var ordered=new List<SavedSectionPoint>[count];
            for(int i=0;i<count;i++) if(item.presentColumns[i]) ordered[i]=new List<SavedSectionPoint>();
            var seen=new HashSet<int>();
            foreach(var section in item.sections) {
                if(section==null || section.points==null || !seen.Add(section.y)) throw new Exception("Invalid saved section");
                foreach(var entry in section.points) {
                    if(entry==null || entry.column<0 || entry.column>=count || ordered[entry.column]==null || (int)Math.Floor((item.baseY+entry.point.y)/16f)!=section.y) throw new Exception("Invalid section point");
                    ordered[entry.column].Add(entry);
                }
            }
            for(int i=0;i<count;i++) if(ordered[i]!=null) {
                ordered[i].Sort((a,b)=>a.order.CompareTo(b.order));
                result[i]=new List<SurfacePoint>(ordered[i].Count);
                for(int j=0;j<ordered[i].Count;j++) { if(ordered[i][j].order!=j) throw new Exception("Missing or duplicate section point"); result[i].Add(ordered[i][j].point); }
            }
            return result;
        }
        sealed class IndexLoad76
        {
            internal int version=6;
            internal List<SavedPatch> patches=new List<SavedPatch>();
            internal List<SavedStrike> operations=new List<SavedStrike>();
            internal List<PaintedCell> paint=new List<PaintedCell>();
            internal long bytes;
            internal string recoveredFrom;
            internal double readMs,parseMs,decodeMs,validateMs;
        }
        Task<IndexLoad76> indexTask76;
        System.Threading.CancellationTokenSource indexCancel76;
        static double IndexElapsed76(long start) =>
            (System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
        internal static bool StartupIndexReady76 => startupCoordinator && startupCoordinator.startupIndexReady;

        // No scene, Transform, Terrain, MonoBehaviour, logging or live dictionary
        // access on this worker. JsonUtility supports plain-data background parsing
        // (the existing SaveWorld worker already uses the same API).
        static IndexLoad76 ReadIndex76(string path,string scene,System.Threading.CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var result=Unlimited.ProgressSaveFile.ReadValidated(path,
                candidate=>ReadIndexCandidate(candidate,scene,token),out string recoveredFrom);
            if(result==null)return new IndexLoad76();
            result.recoveredFrom=recoveredFrom;
            return result;
        }
        static IndexLoad76 ReadIndexCandidate(string path,string scene,System.Threading.CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var result=new IndexLoad76();
            result.bytes=new FileInfo(path).Length;
            long tick=System.Diagnostics.Stopwatch.GetTimestamp();
            string json=File.ReadAllText(path);result.readMs=IndexElapsed76(tick);
            token.ThrowIfCancellationRequested();
            tick=System.Diagnostics.Stopwatch.GetTimestamp();
            var saved=JsonUtility.FromJson<SavedWorld>(json);json=null;
            result.parseMs=IndexElapsed76(tick);
            token.ThrowIfCancellationRequested();
            if(saved==null || (saved.version!=3 && saved.version!=4 && saved.version!=5 && saved.version!=6) || saved.scene!=scene || saved.operations==null || (saved.version<6 && saved.patches==null))
                throw new Exception("Invalid snapshot");
            tick=System.Diagnostics.Stopwatch.GetTimestamp();
            result.version=saved.version;
            result.patches=saved.version==6?DecodeCubicSnapshot(saved):saved.patches;
            result.decodeMs=IndexElapsed76(tick);
            tick=System.Diagnostics.Stopwatch.GetTimestamp();
            var addresses=new HashSet<Vector2Int>();
            foreach(var item in result.patches)
            {
                token.ThrowIfCancellationRequested();
                if(item==null || item.topY<=item.baseY || !addresses.Add(new Vector2Int(item.x,item.z)))throw new Exception("Invalid/duplicate saved patch");
                if(saved.version<6){ValidateBands(item);DecodeColumns(item);}
            }
            // Preserve exact JSON content and old validation semantics.
            // Validate what the main-thread publication would reject, before
            // deciding that a primary or backup save is usable.
            foreach(var op in saved.operations)
            {
                token.ThrowIfCancellationRequested();
                if(op==null || !Enum.TryParse<DensityBrushShape>(op.shape,out _))throw new Exception("Invalid saved brush");
            }
            if(saved.paintedCells!=null)
            {
                var cells=new HashSet<Vector3Int>();
                foreach(var cell in saved.paintedCells)
                {
                    token.ThrowIfCancellationRequested();
                    if(cell==null || !ItemCatalog.Placeable(cell.item) || !cells.Add(cell.position))
                        throw new Exception("Invalid painted density cell");
                }
            }
            result.operations=saved.operations;
            result.paint=saved.paintedCells;
            result.validateMs=IndexElapsed76(tick);
            return result;
        }
        void ProtectFailedIndex76(Exception e)
        {
            loadFailed=true;paintCells.Clear();paintSections.Clear();pending.Clear();savedCache.Clear();
            strikes.Clear();strikeIndex.Clear();indexedStrikes=0;buildStrikes.Clear();shapeStrikes.Clear();sizeStrikes.Clear();
            Debug.LogError("[HybridLoad] Original save protected: "+e);
        }
        void BeginIndexLoad76()
        {
            if(worker || shuttingDown || startupIndexReady || indexTask76!=null)return;
            using var diagnostic=Unlimited.StartupDiagnostics.Measure("HybridDensityPatchProbe.BeginIndexLoad76");
            try
            {
                var folder=Path.Combine(Application.persistentDataPath,"HybridWorld");
                saveScene=UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
                var caveLibrary=FindFirstObjectByType<UndergroundCaveWorld>();
                savePath=Path.Combine(folder,"snapshot-v3-"+saveScene+(caveLibrary?".cave-connected-bends-v11.json":".modular-entrances-v6.json"));
                string path=savePath,scene=saveScene;
                // Capture only strings into the job, not this component.
                indexCancel76=new System.Threading.CancellationTokenSource();
                var token=indexCancel76.Token;
                indexTask76=Task.Run(()=>ReadIndex76(path,scene,token),token);
                Unlimited.StartupDiagnostics.Mark("STEP76 background index dispatched");
                Debug.Log("[CaveEntrances] Gameplay snapshot: "+savePath+". Legacy snapshots are not loaded or modified.");
            }
            catch(Exception e){indexCancel76?.Dispose();indexCancel76=null;ProtectFailedIndex76(e);startupIndexReady=true;}
        }
        bool PollIndex76()
        {
            if(startupIndexReady)return true;
            if(indexTask76==null){BeginIndexLoad76();return startupIndexReady;}
            if(!indexTask76.IsCompleted)return false; // never wait for worker from Update
            using var timing=Unlimited.StartupDiagnostics.Measure("HybridDensityPatchProbe.PublishIndex76");
            try
            {
                var data=indexTask76.GetAwaiter().GetResult(); // already completed
                if(data.recoveredFrom!=null)Debug.LogWarning("[HybridLoad] Recovered progress from "+data.recoveredFrom);
                Unlimited.StartupDiagnostics.Mark("STEP76 background index bytes="+data.bytes+
                    " readMs="+data.readMs.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+
                    " parseMs="+data.parseMs.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+
                    " decodeMs="+data.decodeMs.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+
                    " validateMs="+data.validateMs.ToString("F1",System.Globalization.CultureInfo.InvariantCulture));
                // Legacy-copy I/O remains on the owner before migration becomes writable.
                // Current v6 snapshots do not take this path.
                if(data.version<5)
                {
                    string oldPath=savePath+".pre-local-bands";
                    if(!File.Exists(oldPath))File.Copy(savePath,oldPath,false);
                }
                if(data.version<6)
                {
                    string oldPath=savePath+".pre-cubic-v6";
                    if(!File.Exists(oldPath))File.Copy(savePath,oldPath,false);
                }
                foreach(var item in data.patches)
                {
                    if((item.presentColumns==null || item.presentColumns.Length!=576) && item.columns!=null && item.columns.Count==576 && (item.sections==null || item.sections.Count==0))
                    {
                        string originalPath=savePath+".pre-column-migration";
                        if(!File.Exists(originalPath))File.Copy(savePath,originalPath,false);
                    }
                    var address=new Vector2Int(item.x,item.z);
                    pending.Add(address,item);savedCache.Add(address,item);
                }
                foreach(var op in data.operations)
                {
                    if(!Enum.TryParse<DensityBrushShape>(op.shape,out var shape))throw new Exception("Invalid brush");
                    strikes.Add(op.position);buildStrikes.Add(op.build);shapeStrikes.Add(shape);sizeStrikes.Add(op.size);
                }
                if(data.paint!=null)foreach(var cell in data.paint)
                {
                    if(cell==null || !ItemCatalog.Placeable(cell.item) || paintCells.ContainsKey(cell.position))
                        throw new Exception("Invalid painted density cell");
                    SetPaint(cell.position,cell.item);
                }
                if(data.version<6)saveDirty=true;
                Debug.Log($"[HybridLoad] Indexed {pending.Count} snapshots, version={data.version}");
            }
            catch(Exception e){ProtectFailedIndex76(e);}
            finally
            {
                indexTask76=null;indexCancel76?.Dispose();indexCancel76=null;
                // Publish only after ALL dictionaries are populated or the old
                // protected failure path has completed. No partial edit registry.
                startupIndexReady=true;
            }
            return true;
        }
        // A tile owns exactly 64 x 64 Density columns. Never round a hole boundary.
        static bool TryHoleBounds(Terrain t, double x, double z, out int hx, out int hz, out int w, out int h) {
            hx=hz=w=h=0;
            if(!t || !t.isActiveAndEnabled || !t.terrainData || !t.drawHeightmap) return false;
            var d=t.terrainData; var a=t.GetPosition();
            var collider=t.GetComponent<TerrainCollider>();
            if(!collider || !collider.enabled || collider.terrainData!=d)return false;
            var key=WorldCoordinates.DensityAt(new double3(x,0,z));
            var origin=WorldCoordinates.DensityOrigin(key);
            var tile=WorldCoordinates.TileOrigin(WorldCoordinates.TileOf(key));
            if(x!=origin.x || z!=origin.z || a.x!=tile.x || a.z!=tile.z) return false;
            if(d.size.x!=WorldCoordinates.TileSize || d.size.z!=WorldCoordinates.TileSize) return false;
            int resolution=d.holesResolution;
            // Accept metre or finer power-of-two Unity grids; reject coarse draft tiles.
            if(resolution<WorldCoordinates.TileSize || resolution%WorldCoordinates.TileSize!=0 || d.heightmapResolution!=resolution+1) return false;
            int cellsPerMetre=resolution/WorldCoordinates.TileSize;
            var local=WorldCoordinates.ChunkInTile(key);
            w=h=WorldCoordinates.DensitySize*cellsPerMetre;
            hx=local.x*w; hz=local.y*h;
            return hx>=0 && hz>=0 && hx+w<=resolution && hz+h<=resolution;
        }
        bool TileReady(SavedPatch item) => TileReady(item,Terrain.activeTerrains);
        bool TileReady(SavedPatch item,Terrain[] terrains) {
            foreach(var t in terrains)
                if(TryHoleBounds(t,item.x,item.z,out _,out _,out _,out _)) return true;
            return false;
        }
        float RestoreSelectionInterval71 => .04f;
        // STEP79: a loaded MapMagic tile can span 1024 metres; that is not
        // permission to rebuild every saved Density column on it during play.
        const float RuntimeRestoreRadius79=50f;
        const float RuntimeRestoreRadiusSquared79=RuntimeRestoreRadius79*RuntimeRestoreRadius79;
        static float RestoreColumnDistance79(int x,int z,Vector3 position)
        {
            float dx=Mathf.Max(0f,Mathf.Max(x-position.x,position.x-x-16f));
            float dz=Mathf.Max(0f,Mathf.Max(z-position.z,position.z-z-16f));
            return dx*dx+dz*dz;
        }

        static bool NearbyRoute79(UndergroundCaveWorld.SurfaceRoute route,Vector3 position)
        {
            if(route==null||!route.RootAlive||!route.Current)return false;
            // A route is an atomic transaction. Only a live route whose actual
            // 3-D bands approach the player may request distant dependencies.
            foreach(var entry in route.bands)
            {
                float horizontal=RestoreColumnDistance79(entry.Key.x,entry.Key.y,position);
                if(horizontal>RuntimeRestoreRadiusSquared79)continue;
                foreach(int y in entry.Value)
                {
                    float dy=Mathf.Max(0f,Mathf.Max(y-position.y,position.y-y-16f));
                    if(horizontal+dy*dy<=RuntimeRestoreRadiusSquared79)return true;
                }
            }
            return false;
        }

        // BuildRoute refuses to publish while any of its saved members are
        // pending. Do not strand a nearby entrance at the streaming boundary.
        // Only called once there are no ready ordinary local columns.
        SavedPatch NearbyRouteDependency79(Vector3 position,Terrain[] terrains)
        {
            SavedPatch selected=null;
            float best=float.PositiveInfinity;
            void Consider(UndergroundCaveWorld.SurfaceRoute route)
            {
                if(!NearbyRoute79(route,position))return;
                foreach(var address in route.bands.Keys)
                {
                    if(!pending.TryGetValue(address,out var candidate))continue;
                    float distance=RestoreColumnDistance79(candidate.x,candidate.z,position);
                    if(distance>=best)continue;
                    if(restoreRetry.TryGetValue(address,out float retry)&&Time.unscaledTime<retry)continue;
                    if(!TileReady(candidate,terrains))continue;
                    selected=candidate;best=distance;
                }
            }
            // Complete the already-preparing route before servicing another.
            Consider(processingRoute);
            if(selected!=null)return selected;
            foreach(var route in routeQueue.Values)Consider(route);
            return selected;
        }

        void LoadOne() {
            if(loadFailed || pending.Count==0 || Time.unscaledTime<nextLoad) return;
            nextLoad=Time.unscaledTime+RestoreSelectionInterval71;
            using var timing=Unlimited.DigTiming.Measure("restoreQueue");
            SavedPatch item=null;
            // Restore the column containing the player first, then the nearest ready columns.
            var cam=FindPlayerCamera();
            var position=WorldFocus(cam);
            float best=float.PositiveInfinity;
            // A saved column actually blocking the capsule gets first pick,
            // but never violates the normal restore retry/backoff interval.
            if(Time.unscaledTime<=movementPriorityUntil65 &&
               pending.TryGetValue(movementPriority65,out var priority) &&
               (!restoreRetry.TryGetValue(movementPriority65,out float waitUntil)||Time.unscaledTime>=waitUntil) &&
               TileReady(priority)){
                Unlimited.DigTiming.Count("65.restorePriority",1);
                Unlimited.DigTiming.Count("70.restoreUrgent",1);
                // The synchronous critical restore must not race a staged
                // route over the same live ownership and terrain masks.
                AbortRouteForUrgentRestore();
                CancelRestore70();
                RestoreSavedPatch(priority);
                return;
            }
            // Only one staged restore at a time. Its iterator is pumped each
            // Update independently of the 150 ms selection interval.
            if(restoreWork70!=null||routeWork!=null)return;
            bool startup=Unlimited.WorldStartupGate.Loading;
            // Without a player/camera focus, do not restore arbitrary columns
            // around world zero. The urgent path above remains unchanged.
            if(!startup&&!cam)return;
            Terrain[] terrains=startup?null:Terrain.activeTerrains;
            int far=0;
            foreach(var entry in pending) {
                if(restoreRetry.TryGetValue(entry.Key,out float retry) && Time.unscaledTime<retry) continue;
                var candidate=entry.Value;
                if(startup) {
                    if(!CriticalRestore75(candidate,position))continue;
                } else if(RestoreColumnDistance79(candidate.x,candidate.z,position)>RuntimeRestoreRadiusSquared79) {
                    far++;
                    continue; // Keep pending AND savedCache intact.
                }
                float dx=position.x-(candidate.x+8), dz=position.z-(candidate.z+8);
                float distance=dx*dx+dz*dz;
                if(cam && distance>=best) continue;
                if(!(startup?TileReady(candidate):TileReady(candidate,terrains))) continue;
                item=candidate; best=distance;
                if(!cam) break;
            }
            if(!startup) {
                if(far>0)Unlimited.DigTiming.Count("79.deferredFar",far);
                var dependency=NearbyRouteDependency79(position,terrains);
                if(dependency!=null){item=dependency;Unlimited.DigTiming.Count("79.routeDependencySelected",1);}
                else if(item!=null)Unlimited.DigTiming.Count("79.nearSelected",1);
                else Unlimited.DigTiming.Count("79.noNearbyRestore",1);
            }
            if(item==null) return;
            var address=new Vector2Int(item.x,item.z);
            if(restoreFallback70.Contains(address)){
                Unlimited.DigTiming.Count("70.restoreSyncFallback",1);
                if(RestoreSavedPatch(item))restoreFallback70.Remove(address);
            }else StartRestore70(item);
        }
        bool RestoreSavedPatch(SavedPatch item) {
            CancelRestore70();
            using var timing=Unlimited.DigTiming.Measure("restorePatch");
            var address=new Vector2Int(item.x,item.z);
            if(loadFailed || !TileReady(item)) return false;
            if(restoreRetry.TryGetValue(address,out float retry) && Time.unscaledTime<retry) return false;
            var go=new GameObject("Hybrid Patch State"); go.transform.SetParent(transform,false);
            var w=go.AddComponent<HybridDensityPatchProbe>(); w.worker=true; w.owner=this;
            using(Unlimited.DigTiming.Measure("restoreCreatePatch")) w.CreatePatch(false,new Vector3(item.x+8,item.baseY,item.z+8),item);
            if(!w.patch) { Destroy(go); restoreRetry[address]=Time.unscaledTime+2f; return false; }
            RegisterPatch(w); pending.Remove(address); restoreRetry.Remove(address); restoreFallback70.Remove(address);
            // Refresh adjacent meshes after their shared boundary becomes internal.
            using(Unlimited.DigTiming.Measure("restoreNeighbours")) foreach(var n in patches) {
                var o=WorldCoordinates.DensityOrigin(n.activeKey);
                if(Math.Max(Math.Abs(o.x-item.x),Math.Abs(o.z-item.z))>16) continue;
                if(n==w) continue;
                var root=new GameObject("Hybrid Density Patch"); root.SetActive(false); root.transform.SetParent(n.transform,false); root.transform.position=n.patch.transform.position;
                var output=new List<Mesh>();
                bool wasOpen=n.activeField.HasOpenCubicView;
                try { n.BuildGeometry(n.activeField,n.activeKey,n.activeBaseY,n.activeTopY,root,output); n.patch.SetActive(false); Destroy(n.patch); foreach(var m in n.meshes) if(m) Destroy(m); n.meshes.Clear(); n.meshes.AddRange(output); n.patch=root; root.SetActive(true); n.RefreshSectionIndex(); }
                catch(Exception e) { Destroy(root); foreach(var m in output) if(m) Destroy(m); Debug.LogError("[HybridLoad] Boundary refresh failed: "+e); }
                finally { if(!wasOpen) n.activeField.ReleaseCubicReadView(); }
            }
            using(Unlimited.DigTiming.Measure("restoreSync")) Physics.SyncTransforms();
            Unlimited.DigTiming.Count("restoredPatches",1);
            Debug.Log($"[HybridLoad] Restored patch {item.x}, {item.z}; pending {pending.Count}");
            return true;
        }
        void PollSave() {
            if(saveTask==null || !saveTask.IsCompleted) return;
            try { saveTask.GetAwaiter().GetResult(); Debug.Log("[HybridSave] Autosave completed"); }
            catch(Exception e) { saveDirty=true; Debug.LogError("[HybridSave] Save failed: "+e); }
            saveTask=null;
        }
        void CachePatch(HybridDensityPatchProbe w) {
            if(!w || w.activeField==null) return;
            var item=Capture(w);
            savedCache[new Vector2Int(item.x,item.z)]=item;
            dirtyPatches.Remove(w);
        }
        void SaveWorld(bool wait=false) {
            using var timing = Unlimited.DigTiming.Measure("saveMain");
            if(!startupIndexReady || loadFailed || string.IsNullOrEmpty(savePath)) return;
            try {
                if(wait && saveTask!=null) { try { saveTask.GetAwaiter().GetResult(); } catch { saveDirty=true; } saveTask=null; }
                PollSave();
                if(saveTask!=null || !saveDirty) return;
                foreach(var w in new List<HybridDensityPatchProbe>(dirtyPatches)) CachePatch(w);
                dirtyPatches.Clear();
                // Freeze the references on the main thread. SavedPatch instances are
                // detached copies and are replaced, never mutated, by CachePatch.
                var frozen=new List<SavedPatch>(savedCache.Values);
                var operations=new List<SavedStrike>(strikes.Count);
                for(int i=0;i<strikes.Count;i++) operations.Add(new SavedStrike { position=strikes[i],build=buildStrikes[i],shape=shapeStrikes[i].ToString(),size=sizeStrikes[i] });
                var paint=new List<PaintedCell>(paintCells.Count);
                foreach(var cell in paintCells)paint.Add(new PaintedCell{position=cell.Key,item=cell.Value});
                var path=savePath; var scene=saveScene;
                saveDirty=false;
                saveTask=Task.Run(()=> {
                    // JsonUtility supports background serialization of detached plain data.
                    var snapshot=EncodeCubicSnapshot(scene,frozen);
                    snapshot.operations=operations; snapshot.paintedCells=paint;
                    // Verify the migrated payload before replacing the previous file.
                    string json=JsonUtility.ToJson(snapshot);
                    var roundtrip=JsonUtility.FromJson<SavedWorld>(json);
                    if(roundtrip==null || roundtrip.version!=6 || roundtrip.scene!=scene || roundtrip.operations==null || roundtrip.operations.Count!=operations.Count || roundtrip.cubes==null || roundtrip.cubes.Count!=snapshot.cubes.Count || roundtrip.paintedCells==null || roundtrip.paintedCells.Count!=paint.Count) throw new Exception("v6 serialization verification failed");
                    DecodeCubicSnapshot(roundtrip);
                    Unlimited.ProgressSaveFile.Write(path,json);
                });
                if(wait) { saveTask.GetAwaiter().GetResult(); PollSave(); }
            } catch(Exception e) { saveDirty=true; Debug.LogError("[HybridSave] Save failed: "+e); }
        }
        void ShutdownSave() {
            if(worker || shuttingDown) return;
            shuttingDown=true;
            // Read-only job may finish during teardown; never wait or commit
            // its result into a disabled/destroyed world. Observe faults.
            if(indexTask76!=null)
            {
                var abandoned=indexTask76;indexTask76=null;
                var cancellation=indexCancel76;indexCancel76=null;
                cancellation?.Cancel();
                _=abandoned.ContinueWith(t=>{var ignored=t.Exception;cancellation?.Dispose();},
                    TaskScheduler.Default);
            }
            SaveWorld(true);
        }
        void OnApplicationQuit() { ShutdownSave(); }
        void OnApplicationPause(bool paused) { if(paused && !worker) SaveWorld(true); }
        void OnApplicationFocus(bool focused) { if(!focused && Application.isMobilePlatform && !worker) SaveWorld(true); }
        bool worker;
        HybridDensityPatchProbe owner;
        readonly List<Vector3> strikes = new List<Vector3>();
        readonly Dictionary<Vector2Int,List<int>> strikeIndex = new Dictionary<Vector2Int,List<int>>();
        int indexedStrikes;
        void IndexStrikes() {
            if (indexedStrikes > strikes.Count) { strikeIndex.Clear(); indexedStrikes=0; }
            for (; indexedStrikes < strikes.Count; indexedStrikes++) {
                var p=strikes[indexedStrikes]; float reach=12+sizeStrikes[indexedStrikes].x;
                int x0=Mathf.CeilToInt((p.x-reach-8)/16), x1=Mathf.FloorToInt((p.x+reach-8)/16);
                int z0=Mathf.CeilToInt((p.z-reach-8)/16), z1=Mathf.FloorToInt((p.z+reach-8)/16);
                for(int x=x0;x<=x1;x++) for(int z=z0;z<=z1;z++) {
                    var key=new Vector2Int(x,z);
                    if(!strikeIndex.TryGetValue(key,out var list)) strikeIndex[key]=list=new List<int>();
                    list.Add(indexedStrikes);
                }
            }
        }
        DensityBrushShape brushShape = DensityBrushShape.Sphere;
        readonly List<DensityBrushShape> shapeStrikes = new List<DensityBrushShape>();
        readonly List<bool> buildStrikes = new List<bool>();
        readonly List<HybridDensityPatchProbe> patches = new List<HybridDensityPatchProbe>();
        // Stage 1: legacy XZ data ownership and independent XYZ mesh ownership.
        // All keys use world chunk indices, not local section offsets.
        readonly Dictionary<WorldChunkKey,HybridDensityPatchProbe> columnOwners = new Dictionary<WorldChunkKey,HybridDensityPatchProbe>();
        readonly Dictionary<WorldChunkKey,MeshCollider> sectionOwners = new Dictionary<WorldChunkKey,MeshCollider>();
        readonly HashSet<Collider> sectionColliders = new HashSet<Collider>();
        readonly List<WorldChunkKey> ownedSectionKeys = new List<WorldChunkKey>();
        static WorldChunkKey ColumnKey(WorldChunkKey k) => new WorldChunkKey(k.X,0,k.Z);
        internal static WorldChunkKey SectionKey(WorldChunkKey column,int worldY) =>
            new WorldChunkKey(column.X,WorldCoordinates.FloorDiv(worldY,WorldCoordinates.DensitySize),column.Z);
        static void TestSectionAddresses() {
            try {
                var column=new WorldChunkKey(-3,0,7);
                int[] positions={-160000,-160001,-32,-17,-16,-1,0,15,16,160000};
                long[] expected={-10000,-10001,-2,-2,-1,-1,0,0,1,10000};
                for(int i=0;i<positions.Length;i++) {
                    var key=SectionKey(column,positions[i]);
                    if(key.X!=column.X || key.Y!=expected[i] || key.Z!=column.Z) throw new Exception("XYZ address mismatch: "+key);
                }
                var oldKey=SectionKey(column,-480+32);
                var newKey=SectionKey(column,-960+512);
                var map=new Dictionary<WorldChunkKey,int> {{oldKey,1},{SectionKey(column,-432),2}};
                if(!oldKey.Equals(newKey) || !map.TryGetValue(newKey,out int value) || value!=1 || map.Count!=2)
                    throw new Exception("XYZ address changed on vertical rebase");
                Debug.Log("[CaveDensityXYZ] PASS: 10 address cases, negative boundaries, independent Y keys and vertical rebase");
            } catch(Exception e) { Debug.LogError("[CaveDensityXYZ] FAIL: "+e); }
        }
        internal bool TryGetDensitySection(WorldChunkKey key,out MeshCollider collider) {
            var registry=worker?owner:this;
            if(registry && registry.sectionOwners.TryGetValue(key,out collider) && collider && collider.enabled && collider.gameObject.activeInHierarchy) return true;
            collider=null; return false;
        }
        int columnTopologyRevision;
        int geometryOwnershipRevision;
        internal static int GeometryOwnershipRevision => startupCoordinator?startupCoordinator.geometryOwnershipRevision:0;
        void RegisterPatch(HybridDensityPatchProbe w) {
            columnTopologyRevision++;
            patches.Add(w);
            columnOwners.Add(ColumnKey(w.activeKey),w);
            w.RefreshSectionIndex();
        }
        void UnregisterSectionIndex() {
            if(owner&&ownedSectionKeys.Count>0)owner.geometryOwnershipRevision++;
            if(owner) foreach(var key in ownedSectionKeys) {
                if(owner.sectionOwners.TryGetValue(key,out var collider)) {
                    owner.sectionColliders.Remove(collider);
                    owner.sectionOwners.Remove(key);
                }
            }
            ownedSectionKeys.Clear(); cachedReplacementBounds.Clear();
        }
        // The same XYZ ownership enumeration is used for registered and staged
        // (inactive) ordinary chunks. No route-specific collision geometry.
        IEnumerable<(WorldChunkKey key,MeshCollider collider,Bounds bounds)> EnumerateDensitySections()
        {
            if(!patch||activeField==null)yield break;
            foreach(Transform child in patch.transform) {
                const string prefix="Density section ";
                if(!child.name.StartsWith(prefix)||!int.TryParse(child.name.Substring(prefix.Length),out int localY))continue;
                var collider=child.GetComponent<MeshCollider>();
                if(!collider||!collider.enabled||!collider.sharedMesh||collider.sharedMesh.vertexCount==0)continue;
                var key=SectionKey(activeKey,activeBaseY+localY);
                var origin=WorldCoordinates.DensityOrigin(key);
                yield return (key,collider,new Bounds(new Vector3((float)origin.x+8,activeBaseY+localY+8,(float)origin.z+8),Vector3.one*16));
            }
        }
        void RefreshSectionIndex() {
            using var timing=Unlimited.DigTiming.Measure("xyzIndex");
            UnregisterSectionIndex();
            if(!owner||!patch||activeField==null)return;
            owner.geometryOwnershipRevision++;
            publishedGeometryBands.Clear();
            foreach(var section in EnumerateDensitySections()){
                owner.sectionOwners.Add(section.key,section.collider);
                owner.sectionColliders.Add(section.collider);
                ownedSectionKeys.Add(section.key);
                cachedReplacementBounds.Add(section.bounds);
                publishedGeometryBands.Add(Mathf.RoundToInt(section.bounds.min.y));
            }
            // The index now describes the committed root. Retain masks only
            // for its live sections, not for every old mesh from mining.
            var deadMasks=new List<Mesh>();
            var liveMeshes=new HashSet<Mesh>();
            foreach(var section in EnumerateDensitySections())liveMeshes.Add(section.collider.sharedMesh);
            foreach(var m in boundaryBuildMasks.Keys)if(!m||!liveMeshes.Contains(m))deadMasks.Add(m);
            foreach(var m in deadMasks)boundaryBuildMasks.Remove(m);
            Unlimited.DigTiming.Count("xyzSections",ownedSectionKeys.Count);
        }
        void CollectPreparedBounds(List<Bounds> result,Dictionary<Bounds,int> guards) {
            RefreshCaveGuards();
            foreach(var section in EnumerateDensitySections()){
                result.Add(section.bounds);
                if(caveGuardBySection.TryGetValue(Mathf.RoundToInt(section.bounds.min.y),out int mask))guards[section.bounds]=mask;
            }
        }
        void PruneDestroyedSectionOwners() {
            var deadColumns=new List<WorldChunkKey>();
            foreach(var entry in columnOwners) if(!entry.Value) deadColumns.Add(entry.Key);
            foreach(var key in deadColumns) columnOwners.Remove(key);
            var deadSections=new List<WorldChunkKey>();
            foreach(var entry in sectionOwners) if(!entry.Value) deadSections.Add(entry.Key);
            foreach(var key in deadSections) { sectionColliders.Remove(sectionOwners[key]); sectionOwners.Remove(key); }
        }
        void UnregisterColumn() {
            if(owner && owner.columnOwners.TryGetValue(ColumnKey(activeKey),out var registered) && ReferenceEquals(registered,this)){
                owner.columnOwners.Remove(ColumnKey(activeKey));
                owner.columnTopologyRevision++;
            }
        }
        sealed class TileLease {
            public int count;
            public TerrainData data;
            public Vector3 origin;
            public Material original, material;
            public float pixelError;
            public int maximumLOD;
            public bool holesCompression;
        }
        internal static int ActiveTileCount => leases.Count;
        internal static int ActivePatchCount { get { int n=0; foreach(var l in leases.Values) n+=l.count; return n; } }
        static readonly Dictionary<Terrain,TileLease> leases = new Dictionary<Terrain,TileLease>();
        TileLease lease;
        bool ValidTileLease() {
            return terrain && terrain.isActiveAndEnabled && data && terrain.terrainData==data &&
                data.holesResolution==holeResolution && lease!=null && lease.data==data &&
                (terrain.GetPosition()-lease.origin).sqrMagnitude<.0001f;
        }
        float nextLeaseAudit;
        // A tile is sometimes regenerated/recycled without destroying the
        // Terrain component. Never leave a hole material sampling an old
        // tile's holes texture or using an old world rectangle.
        void RefreshTerrainLeaseMaterials() {
            if(leases.Count==0 || Time.unscaledTime<nextLeaseAudit)return;
            nextLeaseAudit=Time.unscaledTime+.2f;
            foreach(var pair in leases) {
                var t=pair.Key;var l=pair.Value;
                if(!t || !t.isActiveAndEnabled || !l.data || t.terrainData!=l.data ||
                    (t.GetPosition()-l.origin).sqrMagnitude>=.0001f || !l.material)continue;
                var source=t.materialTemplate;
                if(source && source!=l.material && source.shader==l.material.shader &&
                    !IsLeaseMaterial(source)) {
                    l.original=source;l.material.CopyPropertiesFromMaterial(source);
                }
                BindHoleMaterial(t,l);
            }
            // Recycled/duplicated Terrain components may inherit a runtime
            // material from another tile. Only its owner may use it.
            foreach(var t in Terrain.activeTerrains) {
                if(!t || leases.ContainsKey(t))continue;
                foreach(var pair in leases) {
                    if(t.materialTemplate!=pair.Value.material)continue;
                    t.materialTemplate=pair.Value.original;break;
                }
            }
        }
        static bool IsLeaseMaterial(Material material) {
            foreach(var l in leases.Values)if(l.material==material)return true;
            return false;
        }
        static void BindHoleMaterial(Terrain t,TileLease l) {
            if(!t || !l.material || !l.data)return;
            var d=l.data;var pos=t.GetPosition();
            if(d.enableHolesTextureCompression)d.enableHolesTextureCompression=false;
            l.material.SetFloat("_HybridHoleEnabled",1f);
            l.material.SetVector("_HybridHoleRect",new Vector4(pos.x,pos.z,d.size.x,d.size.z));
            l.material.SetFloat("_HybridHoleResolution",d.holesResolution);
            l.material.SetTexture("_HybridHoleTexture",d.holesTexture);
            if(t.materialTemplate!=l.material)t.materialTemplate=l.material;
        }
        Terrain terrain;
        TerrainData data;
        bool[,] original;
        int hx, hz, holeResolution;
        readonly List<Mesh> meshes = new List<Mesh>();
        GameObject patch;
        // Untouched procedural entrances are streamed, not stored in player saves.
        bool virginEntrance;
        // Only sections with actual replacement geometry may own cave volume.
        readonly List<Bounds> cachedReplacementBounds = new List<Bounds>();
        // Track edited faces using the existing spatial history. Each strike is
        // processed once per nearby patch; saved strikes restore the same guards.
        readonly Dictionary<int,int> caveGuardBySection = new Dictionary<int,int>();
        int caveGuardHistoryCount;
        void RefreshCaveGuards() {
            if (!owner) return;
            owner.IndexStrikes();
            var origin=WorldCoordinates.DensityOrigin(activeKey);
            int x0=(int)origin.x, z0=(int)origin.z;
            if(!owner.strikeIndex.TryGetValue(new Vector2Int(x0/16,z0/16),out var history)) return;
            if(caveGuardHistoryCount>history.Count){caveGuardHistoryCount=0;caveGuardBySection.Clear();}
            for(;caveGuardHistoryCount<history.Count;caveGuardHistoryCount++){
                int i=history[caveGuardHistoryCount];
                float radius=owner.sizeStrikes[i].x;
                var center=owner.strikes[i];
                if(owner.shapeStrikes[i]==DensityBrushShape.Hemisphere) center.y+=owner.buildStrikes[i]?-radius*0.5f:radius*0.5f;
                // One extra metre covers the density cell halo. Guard the full
                // possible one-metre overlap, including Inspector changes.
                var lo=center-Vector3.one*(radius+1f);
                var hi=center+Vector3.one*(radius+1f);
                if(hi.x<x0 || lo.x>x0+16 || hi.z<z0 || lo.z>z0+16) continue;
                int y0=Mathf.FloorToInt((lo.y-0.001f)/16f)*16;
                int y1=Mathf.FloorToInt(hi.y/16f)*16;
                for(int y=y0;y<=y1;y+=16){
                    var min=new Vector3(x0,y,z0); var max=min+Vector3.one*16f;
                    int mask=0;
                    for(int axis=0;axis<3;axis++){
                        if(lo[axis]<=min[axis]+1f) mask|=1<<(2*axis);
                        if(hi[axis]>=max[axis]-1f) mask|=1<<(2*axis+1);
                    }
                    if(mask!=0){caveGuardBySection.TryGetValue(y,out int old);caveGuardBySection[y]=old|mask;}
                }
            }
        }
        void AppendCaveBounds(List<Bounds> result, Dictionary<Bounds,int> guardedFaces){
            if(guardedFaces!=null)RefreshCaveGuards();
            // A cached ownership box is not proof of live geometry. If a
            // tile/section loses its actual renderer or collider, keep the
            // original cave covering that region until repair publishes it.
            foreach(var b in cachedReplacementBounds)
            {
                int y=Mathf.RoundToInt(b.min.y);
                if(!TryGetDensitySection(SectionKey(activeKey,y),out var collider)||!collider.sharedMesh)continue;
                var f=collider.GetComponent<MeshFilter>();var r=collider.GetComponent<MeshRenderer>();
                if(!f||!r||!r.enabled||f.sharedMesh!=collider.sharedMesh)continue;
                result.Add(b);
                if(guardedFaces!=null&&caveGuardBySection.TryGetValue(y,out int mask))guardedFaces[b]=mask;
            }
        }
        public void CollectCaveReplacementBounds(List<Bounds> result, Dictionary<Bounds,int> guardedFaces=null) {
            if (!worker || !patch || !patch.activeInHierarchy || activeField == null) return;
            AppendCaveBounds(result,guardedFaces);
        }
        // Keys are world-space section bottoms (multiples of 16), never local offsets.
        // Each worker owns one XZ footprint; together these keys address independent XYZ bands.
        readonly HashSet<int> importedBands=new HashSet<int>();
        readonly HashSet<int> meshBands=new HashSet<int>();
        // A scheduled empty band is still owned: do not resurrect excavated rock.
        public bool OwnsSurfaceRenderBand(int worldY) {
            if(!patch || !patch.activeInHierarchy || activeField==null || !meshBands.Contains(worldY))return false;
            if(TryGetDensitySection(SectionKey(activeKey,worldY),out var collider) && collider.sharedMesh)return true;
            // An explicitly uniform band needs no renderer; a failed nonuniform build must retain its source.
            return !SectionCouldContainSurface(activeField,worldY-activeBaseY);
        }

        static int Band(float y) => Mathf.FloorToInt(y/16f)*16;
        static int[] SortedBands(HashSet<int> bands) { var a=new int[bands.Count]; bands.CopyTo(a); Array.Sort(a); return a; }
        static void ValidateBands(SavedPatch item) {
            if(!item.localBands) return;
            if(item.importedBands==null || item.meshBands==null) throw new Exception("Missing local density bands");
            var imported=new HashSet<int>();
            foreach(int y in item.importedBands) if(y%16!=0 || y<item.baseY || y>item.topY-16 || !imported.Add(y)) throw new Exception("Invalid imported density band");
            var rendered=new HashSet<int>();
            foreach(int y in item.meshBands) if(y%16!=0 || y<item.baseY+16 || y>item.topY-16 || !imported.Contains(y) || !rendered.Add(y)) throw new Exception("Invalid mesh density band");
        }
        void RestoreBandIndex(SavedPatch snapshot,int bottom,int top) {
            importedBands.Clear(); meshBands.Clear();
            if(snapshot!=null && snapshot.localBands) {
                ValidateBands(snapshot); importedBands.UnionWith(snapshot.importedBands); meshBands.UnionWith(snapshot.meshBands); return;
            }
            // A legacy snapshot already contains the entire imported range. Never reseed edited data.
            for(int y=bottom;y<top;y+=16) importedBands.Add(y);
            for(int y=bottom+16;y<top;y+=16) meshBands.Add(y);
        }
        DensitySurfaceField activeField;
        DensityWorldConfig activeConfig;
        WorldChunkKey activeKey;
        int activeBaseY, activeTopY, digCount;
        float surfaceMinY, surfaceMaxY;
        Material material;
        Material originalTerrainMaterial, testTerrainMaterial;
        // Only sections crossing the depth threshold need an interpolated UV.
        const string DeepRockKeyword="UNLIMITED_DENSITY_DEEP_ROCK";
        float[,] rockDepthHeights;
        float rockDepthTerrainY, rockDepthHeightScale, rockDepthMin, rockDepthMax, rockDepthThreshold;
        Material pureRockMaterial, transitionMaterial;
        static Material ResolvePureRock() {
            var caves=FindFirstObjectByType<Unlimited.Caves.UndergroundCaveWorld>();
            if(caves && caves.material && caves.material.shader.name=="Unlimited/Rock V13") return caves.material;
            return Resources.Load<Material>("UnlimitedCaveRock");
        }
        void ConfigureDensityRockDepth() {
            using var timing=Unlimited.DigTiming.Measure("rockSetup");
            if(!material.HasProperty("_DensityRockEnabled")) return;
            material.DisableKeyword(DeepRockKeyword);
            material.SetFloat("_DensityRockEnabled",0f);
            pureRockMaterial=ResolvePureRock();
            if(!pureRockMaterial) return;
            var caves=FindFirstObjectByType<Unlimited.Caves.UndergroundCaveWorld>();
            rockDepthThreshold=caves?Mathf.Max(0f,caves.roofClearance)*.5f:5f;
            int cells=WorldCoordinates.DensitySize*(holeResolution/WorldCoordinates.TileSize);
            rockDepthHeights=data.GetHeights(hx,hz,cells+1,cells+1);
            rockDepthTerrainY=terrain.GetPosition().y;
            rockDepthHeightScale=data.size.y;
            rockDepthMin=float.PositiveInfinity; rockDepthMax=float.NegativeInfinity;
            foreach(float h in rockDepthHeights) {
                float ground=rockDepthTerrainY+h*rockDepthHeightScale;
                rockDepthMin=Mathf.Min(rockDepthMin,ground); rockDepthMax=Mathf.Max(rockDepthMax,ground);
            }
        }
        float OriginalGround(Vector3 local) {
            int cells=rockDepthHeights.GetLength(0)-1;
            float samplesPerMetre=cells/(float)WorldCoordinates.DensitySize;
            float halfSize=WorldCoordinates.DensitySize*0.5f;
            float gx=Mathf.Clamp((local.x+halfSize)*samplesPerMetre,0,cells);
            float gz=Mathf.Clamp((local.z+halfSize)*samplesPerMetre,0,cells);
            int x=Mathf.Min(Mathf.FloorToInt(gx),cells-1), z=Mathf.Min(Mathf.FloorToInt(gz),cells-1);
            float a=Mathf.Lerp(rockDepthHeights[z,x],rockDepthHeights[z,x+1],gx-x);
            float b=Mathf.Lerp(rockDepthHeights[z+1,x],rockDepthHeights[z+1,x+1],gx-x);
            return rockDepthTerrainY+Mathf.Lerp(a,b,gz-z)*rockDepthHeightScale;
        }
        Material RockMaterialForMesh(Mesh mesh,List<Vector3> vertices,int baseY) {
            using var timing=Unlimited.DigTiming.Measure("rockMesh");
            if(rockDepthHeights==null || !pureRockMaterial) return material;
            // These conservative bounds avoid walking vertices in wholly deep/shallow sections.
            if(rockDepthMin-(baseY+mesh.bounds.max.y)>=rockDepthThreshold+1f) return pureRockMaterial;
            if(rockDepthMax-(baseY+mesh.bounds.min.y)<rockDepthThreshold-1f) return material;
            var uv=new List<Vector2>(vertices.Count);
            bool deep=false, shallow=false;
            foreach(var v in vertices) {
                float depth=OriginalGround(v)-(baseY+v.y);
                deep|=depth>=rockDepthThreshold-1f; shallow|=depth<rockDepthThreshold+1f;
                uv.Add(new Vector2(depth,1f));
            }
            if(!shallow) return pureRockMaterial;
            if(!deep) return material;
            // UV2 is also available on a MeshCollider hit through RaycastHit.textureCoord2.
            mesh.SetUVs(1,uv);
            if(!transitionMaterial) {
                transitionMaterial=new Material(material) {name="Hybrid Density - depth transition"};
                transitionMaterial.EnableKeyword(DeepRockKeyword);
                transitionMaterial.SetFloat("_DensityRockEnabled",1f);
                transitionMaterial.SetFloat("_DensityRockDepth",rockDepthThreshold);
                transitionMaterial.SetFloat("_DensityRockScale",pureRockMaterial.GetFloat("_WorldScale"));
                transitionMaterial.SetFloat("_DensityRockBrightness",pureRockMaterial.GetFloat("_Brightness"));
            }
            return transitionMaterial;
        }
        static Material HitSurfaceMaterial(RaycastHit hit) {
            if(hit.collider is TerrainCollider terrainCollider) {
                var t=terrainCollider.GetComponent<Terrain>();
                return t?t.materialTemplate:null;
            }
            var painted=hit.collider.GetComponent<DensityMaterialSurface>();
            if(painted && painted.ItemAt(hit.triangleIndex)!=ItemId.None) {
                var mat=painted.MaterialAt(hit.triangleIndex);if(mat)return mat;
            }
            var renderer=hit.collider.GetComponent<Renderer>();
            if(!renderer) renderer=hit.collider.GetComponentInParent<Renderer>();
            if(!renderer) return null;
            var source=renderer.sharedMaterial;
            if(source && source.IsKeywordEnabled(DeepRockKeyword) && TryHitUv2(hit,out Vector2 depth)) {
                if(depth.y>0.5f && depth.x>=source.GetFloat("_DensityRockDepth")) {
                    var rock=ResolvePureRock(); if(rock) return rock;
                }
            }
            return source;
        }
        void Start()
        {
            if(worker)return;
            using var diagnostic=Unlimited.StartupDiagnostics.Measure("HybridDensityPatchProbe.Start");
            CancelMining(); BeginIndexLoad76();
            // Only the world coordinator owns the IMGUI callback. Density
            // workers must not register Unity's OnGUI message at all.
            var panel=GetComponent<HybridDensityGui68>();
            if(!panel)panel=gameObject.AddComponent<HybridDensityGui68>();
            panel.Bind(this);
        }
        bool combatGesture;
        // On-demand diagnostic only: no per-frame mesh scans.
        void ReportCaveZFighting()
        {
            var cam=FindPlayerCamera(); if(!cam) return;
            var player=cam.GetComponentInParent<global::PlayerController>();
            var pos=player?player.transform.position:cam.transform.position;
            int cx=Mathf.FloorToInt(pos.x/16f), cz=Mathf.FloorToInt(pos.z/16f);
            var report=new System.Text.StringBuilder();
            report.AppendLine($"[CaveZFighting] player={pos}, column=({cx},{cz}), registeredSections={CountUnifiedSections(cx,cz)}");
            foreach(var t in Terrain.activeTerrains) {
                if(!t || !t.terrainData) continue;
                var d=t.terrainData; var o=t.GetPosition();
                float u=(pos.x-o.x)/d.size.x,v=(pos.z-o.z)/d.size.z;
                if(u<0||u>=1||v<0||v>=1) continue;
                int x=Mathf.FloorToInt(u*d.holesResolution),z=Mathf.FloorToInt(v*d.holesResolution);
                report.AppendLine($"Terrain {t.name} id={t.GetEntityId()} draw={t.drawHeightmap} hole={d.IsHole(x,z)} height={o.y+d.GetInterpolatedHeight(u,v):F3}");
            }
            int count=0;
            foreach(var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>()) {
                if(!r.enabled||!r.gameObject.activeInHierarchy) continue;
                var b=r.bounds;
                if(b.max.x<cx*16f||b.min.x>(cx+1)*16f||b.max.z<cz*16f||b.min.z>(cz+1)*16f||b.max.y<pos.y-24f||b.min.y>pos.y+24f) continue;
                var f=r.GetComponent<MeshFilter>(); if(!f||!f.sharedMesh) continue;
                var c=r.GetComponent<MeshCollider>(); var m=r.sharedMaterial;
                report.AppendLine($"Mesh {r.name} parent={(r.transform.parent?r.transform.parent.name:"-")} id={r.GetEntityId()} mesh={f.sharedMesh.GetEntityId()} verts={f.sharedMesh.vertexCount} bounds={b} collider={(c&&c.enabled)} material={(m?m.name:"-")}");
                count++;
            }
            report.AppendLine($"Candidate renderers={count}; bounds overlap is not proof of coincident triangles.");
            for(int a=-1;a<=1;a++) for(int b=-1;b<=1;b++) {
                var origin=pos+new Vector3(a*.35f,3f,b*.35f);
                var hits=Physics.RaycastAll(origin,Vector3.down,12f,~0,QueryTriggerInteraction.Ignore);
                Array.Sort(hits,(h1,h2)=>h1.distance.CompareTo(h2.distance));
                foreach(var h in hits) {
                    if(h.collider.GetComponentInParent<global::PlayerController>()) continue;
                    report.AppendLine($"Ray({a},{b}) y={h.point.y:F4} collider={h.collider.name} id={h.collider.GetEntityId()}");
                }
            }
            Debug.Log(report.ToString());
        }

        void ReportFloor52() {
            var cam=FindPlayerCamera();if(!cam)return;
            var log=new System.Text.StringBuilder("[CaveFloor52] camera="+cam.transform.position+"\n");
            Physics.SyncTransforms();
            bool old=Physics.queriesHitBackfaces;
            try {
                for(int mode=0;mode<2;mode++) {
                    Physics.queriesHitBackfaces=mode==1;
                    for(int d=0;d<=12;d+=2) {
                        var p=cam.transform.position+cam.transform.forward*d;
                        foreach(var dir in new[]{Vector3.down,cam.transform.forward}) {
                            var hits=Physics.RaycastAll(p,dir,20f,~0,QueryTriggerInteraction.Ignore);
                            Array.Sort(hits,(a,b)=>a.distance.CompareTo(b.distance));
                            log.AppendLine($"backfaces={mode} origin={p} dir={dir} hits={hits.Length}");
                            foreach(var h in hits) {
                                if(h.collider.GetComponentInParent<global::PlayerController>())continue;
                                var mc=h.collider as MeshCollider;var mf=h.collider.GetComponent<MeshFilter>();
                                log.AppendLine($"  {h.collider.name} point={h.point} normal={h.normal} layer={h.collider.gameObject.layer} sameMesh={(mc&&mf&&mc.sharedMesh==mf.sharedMesh)}");
                            }
                        }
                    }
                }
            } finally { Physics.queriesHitBackfaces=old; }
            Debug.Log(log.ToString());
        }
        void ReportMissingCave50(){
            var cam=FindPlayerCamera();if(!cam)return;
            var log=new System.Text.StringBuilder("[CaveMissing50] camera="+cam.transform.position+" forward="+cam.transform.forward+"\n");
            var world=FindFirstObjectByType<UndergroundCaveWorld>();
            var seen=new HashSet<Vector3Int>();
            for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++){
                var dir=(cam.transform.forward+cam.transform.right*a*.15f+cam.transform.up*b*.15f).normalized;
                for(float d=0;d<=64;d+=2){var point=cam.transform.position+dir*d;var key=Vector3Int.FloorToInt(point/16f);if(!seen.Add(key))continue;
                    log.AppendLine($"section={key} distance={d:F1} point={point}");
                    DescribeUnifiedSection(key,log);
                    if(world)world.DescribeModule50(Vector3Int.FloorToInt(point/50f),log);
                    var wk=new WorldChunkKey(key.x,0,key.z);
                    if(columnOwners.TryGetValue(wk,out var w)&&w)log.AppendLine($"  hybrid base={w.activeBaseY} top={w.activeTopY} ownsBand={w.OwnsSurfaceRenderBand(key.y*16)}");
                }
            }
            Debug.Log(log.ToString());
        }
        void ReportCaveGaps()
        {
            var cam=FindPlayerCamera(); if(!cam) return;
            var player=cam.GetComponentInParent<global::PlayerController>();
            var pos=player?player.transform.position:cam.transform.position;
            var report=new System.Text.StringBuilder();
            report.AppendLine($"[CaveGap39] player={pos} camera={cam.transform.position} forward={cam.transform.forward} radius=25");
            var area=new Bounds(pos,Vector3.one*50f);
            var cuts=new List<Bounds>(); foreach(var w in patches) if(w)w.CollectCaveReplacementBounds(cuts);
            foreach(var b in cuts) if(b.Intersects(area)) report.AppendLine($"Cave cut {b}");
            for(int x=Mathf.FloorToInt((pos.x-25)/16);x<=Mathf.FloorToInt((pos.x+25)/16);x++)
            for(int z=Mathf.FloorToInt((pos.z-25)/16);z<=Mathf.FloorToInt((pos.z+25)/16);z++) {
                var key=new WorldChunkKey(x,0,z);
                columnOwners.TryGetValue(key,out var w);
                report.AppendLine($"Column ({x},{z}) unifiedOwner={(bool)w} sections={CountUnifiedSections(x,z)}");
                if(w) report.AppendLine($"  base={w.activeBaseY} top={w.activeTopY} imported={string.Join(",",w.importedBands)} meshBands={string.Join(",",w.meshBands)} patchActive={(w.patch&&w.patch.activeInHierarchy)}");
                for(int y=Mathf.FloorToInt((pos.y-25)/16);y<=Mathf.FloorToInt((pos.y+25)/16);y++) {
                    var k=new WorldChunkKey(x,y,z);
                    if(sectionOwners.TryGetValue(k,out var c)) report.AppendLine($"  Hybrid section y={y*16} active={(c&&c.enabled&&c.gameObject.activeInHierarchy)}");
                }
            }
            foreach(var f in UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include)) {
                if(!f.sharedMesh) continue;
                if(!f.name.StartsWith("Density section ")&&!f.name.StartsWith("Underground")&&!(f.transform.parent&&f.transform.parent.name.StartsWith("Underground"))) continue;
                var r=f.GetComponent<MeshRenderer>(); var c=f.GetComponent<MeshCollider>();
                var b=r&&r.gameObject.activeInHierarchy?r.bounds:new Bounds(f.transform.position,Vector3.one*16);
                if(!area.Intersects(b)) continue;
                report.AppendLine($"Mesh {f.name} pos={f.transform.position} active={f.gameObject.activeInHierarchy} render={(r&&r.enabled)} collider={(c&&c.enabled)} verts={f.sharedMesh.vertexCount} bounds={b}");
            }
            for(int a=-1;a<=1;a++) for(int b=-1;b<=1;b++) {
                var dir=(cam.transform.forward+cam.transform.right*a*.08f+cam.transform.up*b*.08f).normalized;
                var hits=Physics.RaycastAll(cam.transform.position,dir,25f,~0,QueryTriggerInteraction.Ignore);
                Array.Sort(hits,(h1,h2)=>h1.distance.CompareTo(h2.distance));
                int n=0;
                foreach(var h in hits) {
                    if(h.collider.GetComponentInParent<global::PlayerController>()) continue;
                    if(a==0 && b==0 && n==0 && h.collider.name.StartsWith("Density section ")) ReportPlateSamples(report,h.point);
                    report.AppendLine($"Ray ({a},{b}) hit={h.collider.name} point={h.point} distance={h.distance:F3} normal={h.normal}"); n++;
                }
                if(n==0) report.AppendLine($"Ray ({a},{b}) NO HIT within 25m");
            }
            Debug.Log(report.ToString());
        }

        // Explicit local repair of old saved density. Only subtract known baked air;
        // never fill a player-dug void. A deliberate repair may remove player-built
        // stone inside the selected original cave, so do not run automatically.
        void RepairBakedCaveAtAim() {
            CancelRestore70();
            var cam=FindPlayerCamera(); var world=FindFirstObjectByType<UndergroundCaveWorld>();
            if(!cam || !world || InventoryRuntime.BlocksWorldInput) return;
            var hits=Physics.RaycastAll(cam.transform.position,cam.transform.forward,12f,~0,QueryTriggerInteraction.Ignore);
            Array.Sort(hits,(a,b)=>a.distance.CompareTo(b.distance));
            Vector3 p=default; bool found=false;
            foreach(var h in hits) {
                if(h.collider.GetComponentInParent<global::PlayerController>()) continue;
                if(h.collider.name.StartsWith("Density section ")) { p=h.point; found=true; }
                break;
            }
            if(!found) { Debug.LogWarning("[CaveSurface46] Aim at the density plate first"); return; }
            const int radius=4;
            int cx=Mathf.RoundToInt(p.x),cy=Mathf.RoundToInt(p.y),cz=Mathf.RoundToInt(p.z);
            var affected=new List<HybridDensityPatchProbe>();
            var backups=new List<List<SurfacePoint>[]>();
            var roots=new List<GameObject>(); var outputs=new List<List<Mesh>>();
            int changed=0;
            try {
                foreach(var w in patches) {
                    if(!w || !w.patch || w.activeField==null || !w.ValidTileLease()) continue;
                    var f=w.activeField; var o=WorldCoordinates.DensityOrigin(w.activeKey);
                    if(Mathf.Abs((float)o.x+8-cx)>12+radius || Mathf.Abs((float)o.z+8-cz)>12+radius) continue;
                    int lo=Mathf.Max(w.activeBaseY,cy-radius),hi=Mathf.Min(w.activeTopY,cy+radius);
                    if(hi<=lo) continue;
                    var backup=f.SnapshotColumnReferences();
                    affected.Add(w); backups.Add(backup);
                    var values=new float[hi-lo+1]; var states=new UndergroundCaveWorld.DensityStatus[values.Length];
                    for(int x=0;x<24;x++) for(int z=0;z<24;z++) {
                        float lx=f.GridToWorldX(x),lz=f.GridToWorldZ(z);
                        float wx=(float)o.x+8+lx,wz=(float)o.z+8+lz;
                        if(Mathf.Abs(wx-cx)>radius || Mathf.Abs(wz-cz)>radius) continue;
                        world.FillWorldDensityColumn(wx,wz,lo,values,states);
                        int idx=f.IDX(x,z); var column=f.surfaceCache[idx];
                        if(column==null) continue;
                        bool detached=false;
                        for(int j=0;j<values.Length-1;j++) {
                            if(states[j]!=UndergroundCaveWorld.DensityStatus.Known || states[j+1]!=UndergroundCaveWorld.DensityStatus.Known) continue;
                            float a=values[j],b=values[j+1];
                            if(a>=0 && b>=0) continue;
                            float low=lo+j-w.activeBaseY,high=low+1;
                            if(a>=0) low+=Mathf.Clamp01(a/(a-b));
                            if(b>=0) high=lo+j-w.activeBaseY+Mathf.Clamp01(a/(a-b));
                            if(high<=low) continue;
                            if(!detached) { column=f.CopyWritableColumn(idx); detached=true; }
                            SubtractVirginVoid(column,low,high,lx,lz);
                        }
                        if(detached) changed++;
                    }
                }
                if(changed==0) { Debug.LogWarning("[CaveSurface46] No known baked air in repair region"); return; }
                foreach(var w in affected) {
                    var root=new GameObject("Hybrid Density Patch"); root.SetActive(false);
                    root.transform.SetParent(w.transform,false); root.transform.position=w.patch.transform.position;
                    roots.Add(root); var output=new List<Mesh>(); outputs.Add(output);
                    w.BuildGeometry(w.activeField,w.activeKey,w.activeBaseY,w.activeTopY,root,output);
                }
                foreach(var w in affected) w.SealCubicField();
            } catch(Exception e) {
                for(int i=0;i<affected.Count;i++) {
                    var w=affected[i]; var cache=w.activeField.surfaceCache;
                    for(int j=0;j<cache.Length;j++) cache[j]=backups[i][j];
                    w.SealCubicField();
                }
                foreach(var root in roots) if(root) Destroy(root);
                foreach(var output in outputs) foreach(var m in output) if(m) Destroy(m);
                Debug.LogError("[CaveSurface46] Repair failed: "+e); return;
            }
            for(int i=0;i<affected.Count;i++) {
                var w=affected[i]; var old=w.patch; old.SetActive(false);
                w.patch=roots[i]; w.patch.SetActive(true); w.RefreshSectionIndex(); Destroy(old);
                foreach(var m in w.meshes) if(m) Destroy(m);
                w.meshes.Clear(); w.meshes.AddRange(outputs[i]);
                w.virginEntrance=false; dirtyPatches.Add(w);
            }
            saveDirty=true; Physics.SyncTransforms();
            Debug.Log($"[CaveSurface46] Local baked air restored at {cx},{cy},{cz}; columns={changed}; patches={affected.Count}");
        }

        void ReportPlateSamples(System.Text.StringBuilder report,Vector3 point) {
            var world=FindFirstObjectByType<UndergroundCaveWorld>();
            int cx=Mathf.RoundToInt(point.x), cy=Mathf.RoundToInt(point.y), cz=Mathf.RoundToInt(point.z);
            var values=new float[5]; var states=new UndergroundCaveWorld.DensityStatus[5];
            report.AppendLine($"[CaveSurface44] plate sample centre={cx},{cy},{cz}; saved S=solid A=air; source positive=air; baked negative=air");
            for(int x=cx-2;x<=cx+2;x++) for(int z=cz-2;z<=cz+2;z++) {
                var key=new WorldChunkKey(Mathf.FloorToInt(x/16f),0,Mathf.FloorToInt(z/16f));
                columnOwners.TryGetValue(key,out var w);
                if(world) world.FillWorldDensityColumn(x,z,cy-2,values,states);
                for(int j=0;j<5;j++) {
                    int y=cy-2+j; string saved="missing";
                    if(w && w.activeField!=null) {
                        var o=WorldCoordinates.DensityOrigin(w.activeKey);
                        int ix=Mathf.RoundToInt(x-(float)o.x-8-w.activeField.GridToWorldX(0));
                        int iz=Mathf.RoundToInt(z-(float)o.z-8-w.activeField.GridToWorldZ(0));
                        if(ix>=0&&ix<24&&iz>=0&&iz<24&&y>=w.activeBaseY&&y<=w.activeTopY)
                            saved=SolidAt(w.activeField.surfaceCache[w.activeField.IDX(ix,iz)],y-w.activeBaseY)?"S":"A";
                    }
                    string source=TryUnifiedRouteSample(x,y,z,out float d)?d.ToString("F3"):"missing";
                    string baked=world?states[j]+":"+values[j].ToString("F3"):"missing";
                    report.AppendLine($"[CaveSurface44] ({x},{y},{z}) saved={saved} source={source} baked={baked}");
                }
            }
        }

        // Common Density update, including queued virgin entrance columns.
        void Update()
        {
            if(worker || shuttingDown) return;
            using var startupDiagnostic=Unlimited.WorldStartupGate.Loading?Unlimited.StartupDiagnostics.Measure("HybridDensityPatchProbe.Update",false):default;
            // Allow MapMagic and the player loop to advance while saved data is
            // loading. Never restore/dig/save against a partial registry.
            if(!PollIndex76())return;
            using var timing=Unlimited.DigTiming.Measure("hybridUpdate");
            Unlimited.DigTiming.StartupState("pendingDensity",pending.Count);
            Unlimited.DigTiming.StartupState("activeDensity",patches.Count);
            Unlimited.DigTiming.StartupState("64.routeQueue",routeQueue.Count);
            Unlimited.DigTiming.StartupState("64.routeWorking",routeWork!=null?1:0);
            Unlimited.DigTiming.StartupState("64.routesCommitted",unifiedRoutes.Count);
            PollSave();
            if(Time.unscaledTime>=nextSave) { nextSave=Time.unscaledTime+5f; SaveWorld(); }
            if(Keyboard.current!=null && Keyboard.current.f9Key.wasPressedThisFrame && (Keyboard.current.leftCtrlKey.isPressed || Keyboard.current.rightCtrlKey.isPressed)) { SaveWorld(); return; }
            var keyboard=Keyboard.current;
            if(keyboard!=null && !InventoryRuntime.BlocksWorldInput) {
                if(keyboard.gKey.wasPressedThisFrame && !Unlimited.RuntimePerformance.IsOpen && global::MobileTouchControls.Active == null) GridBrush.Enabled = !GridBrush.Enabled;
                var nextShape=brushShape;
                if(InventoryRuntime.BrushModifier && keyboard.digit1Key.wasPressedThisFrame) nextShape=DensityBrushShape.Hemisphere;
                else if(InventoryRuntime.BrushModifier && keyboard.digit2Key.wasPressedThisFrame) nextShape=DensityBrushShape.Sphere;
                else if(InventoryRuntime.BrushModifier && keyboard.digit3Key.wasPressedThisFrame) nextShape=DensityBrushShape.SmoothCube;
                else if(InventoryRuntime.BrushModifier && keyboard.digit4Key.wasPressedThisFrame) nextShape=DensityBrushShape.SharpCube;
                if(nextShape!=brushShape) { brushShape=nextShape; Debug.Log("[HybridBrush] "+brushShape); }
            }
            for(int i=patches.Count-1;i>=0;i--) {
                var w=patches[i];
                if(!w || !w.patch || !w.ValidTileLease()) {
                    CancelRestore70();
                    if(w) { if(w.activeField!=null && !w.virginEntrance) { var saved=Capture(w); pending[new Vector2Int(saved.x,saved.z)]=saved; savedCache[new Vector2Int(saved.x,saved.z)]=saved; dirtyPatches.Remove(w); saveDirty=true; } w.Restore(); Destroy(w.gameObject); }
                    patches.RemoveAt(i);
                    if(!w) PruneDestroyedSectionOwners();
                    SaveWorld();
                }
            }
            RefreshTerrainLeaseMaterials();
            Unlimited.DigTiming.StartupState("70.restoreWorking",restoreWork70!=null?1:0);
            PumpRestore70();
            // An actual boundary within seven metres can take the next idle
            // transaction slot. Never abort an entrance already being built.
            TryScheduleFrontierRepair(true);
            TickUnifiedSurfaceRoutes();
            // Run AFTER transaction pumps, before LoadOne can schedule the
            // next restore. A ready entrance still gets priority, and we
            // never mutate a root owned by an in-flight transaction.
            // At most one synchronous geometry repair on this frame.
            if(!TryScheduleFrontierRepair()&&!AuditMissingDensityBand())AuditNearbyGeometry();
            if(Unlimited.WorldStartupGate.Loading || InventoryRuntime.BlocksWorldInput) {
                ReportDigInput("Blocked by inventory/HUD");
                combatGesture=false;
                CancelMining(); BrushPreview.Hide(); GridBrushPreview.Hide();
                var controls=global::MobileTouchControls.Active;
                if(controls!=null) { controls.ConsumeDig(out _); controls.ConsumeBuild(out _); controls.ConsumeBrush(); }
                int before=pending.Count; LoadOne(); if(before==pending.Count) TickUnifiedSurfaceRoutes(); return;
            }
            if(Unlimited.RuntimePerformance.IsOpen) { ReportDigInput("Blocked by performance menu"); combatGesture=false;CancelMining(); BrushPreview.Hide(); GridBrushPreview.Hide(); LoadOne(); return; }
            var mobileControls=global::MobileTouchControls.Active;
            bool mobileInput=Application.isMobilePlatform || mobileControls!=null;
            Vector2? digPosition=null,buildPosition=null;
            var mouse=Mouse.current;
            bool request=mobileInput?mobileControls!=null && mobileControls.ConsumeDig(out digPosition):
                mouse!=null && mouse.leftButton.wasPressedThisFrame && !GridBrush.BlocksDesktopClick();
            bool build=mobileInput?mobileControls!=null && mobileControls.ConsumeBuild(out buildPosition):
                mouse!=null && mouse.rightButton.wasPressedThisFrame && !GridBrush.BlocksDesktopClick();
            if(mobileControls!=null) {
                switch(mobileControls.ConsumeBrush()) {
                    case 0: brushShape=DensityBrushShape.Hemisphere; break;
                    case 1: brushShape=DensityBrushShape.Sphere; break;
                    case 2: brushShape=DensityBrushShape.SmoothCube; break;
                    case 3: brushShape=DensityBrushShape.SharpCube; break;
                }
            }
            if(mobileControls!=null && mobileControls.ConsumeActionModeChanged())
            {
                CancelMining();
                combatGesture=false;
            }
            if(mobileInput && request && digPosition.HasValue) {
                CancelMining(); miningTap=digPosition;
            }
            // Mode buttons only select the action. Switching to BUILD must
            // also stop a previous tap's timed mining, even without a new tap.
            if(mobileControls!=null && mobileControls.BuildMode)
            {
                if(miningTap.HasValue || miningActive)CancelMining();
                request=false;
            }
            bool dig=request || (mobileInput?miningTap.HasValue || (mobileControls!=null && mobileControls.DigHeld):
                mouse!=null && mouse.leftButton.isPressed && !GridBrush.BlocksDesktopClick());
            if(request||!dig||build)combatGesture=false;
            if(build) { Unlimited.Mobs.PlayerCombat.ClearHeldAttackTarget();CancelMining(); dig=false; }
            if(!dig && !build) {
                Unlimited.Mobs.PlayerCombat.ClearHeldAttackTarget();
                ReportDigInput("No dig request (check mobile input / grid button)");
                CancelMining(); UpdateBrushPreview(); IdleWorld(); return;
            }
            BrushPreview.Hide(); GridBrushPreview.Hide();
            var cam=FindPlayerCamera(); if(!cam) { ReportDigInput("No camera"); CancelMining(); return; }
            Vector2? actionPosition=build?buildPosition:miningTap;
            var visual=cam.GetComponentInParent<global::LionGuardianPlayerVisual>();
            Ray ray=BrushAimRay(cam,actionPosition);
            var selected=InventoryRuntime.SelectedItem;
            // Every fresh mobile tap first resolves the object on the actual
            // screen ray, irrespective of the selected terrain tool/mode.
            // The same prepared result drives outline, attack and interaction.
            if(mobileInput && actionPosition.HasValue && (request || build))
            {
                var tapCombat=cam.GetComponentInParent<Unlimited.Mobs.PlayerCombat>();
                if(tapCombat)
                {
                    Ray tapRay=cam.ScreenPointToRay(actionPosition.Value);
                    // BUILD never redirects an empty terrain tap to an old
                    // lock, but a newly tapped mob (or near miss) still attacks.
                    var mechanism=tapCombat.PrepareMobileTap(tapRay,actionPosition.Value,request);
                    if(mechanism)
                    {
                        CancelMining();combatGesture=false;
                        InventoryRuntime.OpenInteractiveMechanism(mechanism);
                        IdleWorld();return;
                    }
                    var enemy=tapCombat.ResolveAttackTarget(ray,tapRay,true,null);
                    if(enemy)
                    {
                        CancelMining();combatGesture=false;
                        if(ItemCatalog.IsStaff(selected))
                        {
                            if(tapCombat.TryFireStaff(tapRay) && visual)visual.RequestAttack("Ophanim staff");
                        }
                        else if(visual)visual.QueueMobAttack(enemy,true);
                        else Unlimited.Mobs.PlayerCombat.RequireWeapon();
                        IdleWorld();return;
                    }
                }
            }
            if(selected==ItemId.HealSlice && (build || (mobileInput && request)))
            {
                InventoryRuntime.TryEatHealSlice();
                CancelMining();IdleWorld();return;
            }
            if(ItemCatalog.IsStaff(selected) && dig)
            {
                var combat=cam.GetComponentInParent<Unlimited.Mobs.PlayerCombat>();
                if(combat && combat.TryFireStaff(ray) && visual)visual.RequestAttack("Ophanim staff");
                CancelMining();IdleWorld();return;
            }
            bool hasTarget=TryBrushTarget(ray,out var point,out var tree,out var hit);
            // Route all presses through one explicit policy. Swords always
            // attack, including when the ray hits terrain or nothing.
            if(dig && visual)
            {
                var equipped=InventoryRuntime.SelectedItem;
                var combat=visual.GetComponent<Unlimited.Mobs.PlayerCombat>();
                var direct=hasTarget?hit.collider.GetComponentInParent<Unlimited.Mobs.TestMonster>():null;
                Ray screenRay=actionPosition.HasValue?cam.ScreenPointToRay(actionPosition.Value):
                    cam.ViewportPointToRay(new Vector3(.5f,.5f,0f));
                var enemy=combat?combat.ResolveAttackTarget(ray,screenRay,request,direct):direct;
                bool liveEnemy=enemy&&enemy.Health>0;
                bool resource=hasTarget&&!direct || (miningActive&&Time.unscaledTime-miningLastSeen<=.35f);
                var action=global::PlayerActionRouting.Resolve(equipped,liveEnemy,combatGesture,resource);
                if(action==global::PlayerActionRouting.Kind.Combat)
                {
                    if(liveEnemy)
                    {
                        combatGesture=true;
                        visual.QueueMobAttack(enemy,request);
                    }
                    else visual.RequestAttack(global::PlayerActionRouting.IsSword(equipped)?"sword":"air / combat hold");
                    CancelMining();
                    IdleWorld();
                    return;
                }
            }
            if(!hasTarget) {
                ReportDigInput("No target: "+ray.origin+" direction="+ray.direction);
                if(miningActive && Time.unscaledTime-miningLastSeen<=.35f) {
                    if(dig && visual)visual.RequestWork();
                } else {
                    CancelMining();
                    if(dig && visual)visual.RequestAttack();
                }
                IdleWorld(); return;
            }
            var placed=hit.collider.GetComponentInParent<InventoryPlacedBlock>();
            var mob=hit.collider.GetComponentInParent<Unlimited.Mobs.TestMonster>();
            if(mob) {
                if(dig && visual){combatGesture=true;visual.QueueMobAttack(mob,request);}
                else if(dig)Unlimited.Mobs.PlayerCombat.RequireWeapon();
                // No direct damage fallback: combat hits must come from an animated swing.
                CancelMining();return;
            }
            // Mobile mechanisms have already been handled by the exact
            // interaction ray. Never let a timed mine or a secondary brush
            // hit break/place against one instead (e.g. an occluded click).
            if(mobileInput && InventoryRuntime.IsInteractiveMechanism(placed))
            {
                CancelMining();IdleWorld();return;
            }
            if(build && placed && placed.Item==ItemId.WoodenChest){
                bool shiftBuild=keyboard!=null&&(keyboard.leftShiftKey.isPressed||keyboard.rightShiftKey.isPressed);
                if(!shiftBuild){InventoryRuntime.OpenChest(placed);return;}
            }
            if(build && placed && ItemCatalog.IsFurnace(placed.Item)) { InventoryRuntime.OpenFurnace(placed); return; }
            if(build && placed && placed.Item==ItemId.Workbench) { InventoryRuntime.OpenWorkbench(placed); return; }
            var shape=brushShape; var size=BrushSize();
            if(GridBrush.Enabled) {
                GridBrush.Targets(hit.point,hit.normal,ray.direction,out var digCell,out var buildCell);
                point=build?buildCell:digCell;
                if(build && !placed && !tree && !hit.collider.GetComponentInParent<SurfaceDensityRock>())
                {
                    var owner=cam.GetComponentInParent<global::PlayerController>();
                    var capsule=owner?owner.GetComponent<CharacterController>():null;
                    // On a non-grid terrain surface the upper adjacent cell can
                    // be higher than the entire jump. Underfoot only, choose a
                    // vertical cell whose top is reachable in this jump.
                    Vector3 above=GridBrush.Cell(hit.point-Vector3.up*.01f)+Vector3.up;
                    if(owner && owner.IsJumping && ray.direction.y<-.5f && GridBrush.IsUnderfoot(capsule,above))
                    {
                        point=above;
                        if(point.y+.5f-hit.point.y>Mathf.Max(.5f,owner.jumpHeight-.06f))point-=Vector3.up;
                    }
                }
                shape=DensityBrushShape.SharpCube;size=GridBrush.Size;
            }
            if(dig) {
                // Never dig using a sword, even before the visual is ready.
                if(global::PlayerActionRouting.IsSword(InventoryRuntime.SelectedItem))
                {if(visual)visual.RequestAttack("sword fallback");CancelMining();return;}
                if(visual)visual.RequestWork("resource hit");
                // A separately placed grid block is exactly one metre, even with a larger selected brush.
                if(placed){point=placed.Cell;shape=DensityBrushShape.SharpCube;size=GridBrush.Size;}
                Vector3 center=point;
                if(shape==DensityBrushShape.Hemisphere)center.y+=size.x*.5f;
                var rock=hit.collider.GetComponentInParent<SurfaceDensityRock>();
                var hitMaterial=HitSurfaceMaterial(hit);
                ItemId resource=placed?placed.Item:tree?ItemId.Log:rock?rock.Resource:
                    InventoryRuntime.ResourceFromHit(hit,hitMaterial);
                ItemId equipped=InventoryRuntime.SelectedItem;
                if(!ItemCatalog.CanMine(resource,equipped)) {
                    ReportDigInput("Wrong tool: "+equipped+" for "+resource);
                    CancelMining();InventoryRuntime.BuildMessage(ItemCatalog.IsNaturalOre(resource)?ItemCatalog.Name(resource)+" requires a pickaxe":"Miststone requires a pickaxe");IdleWorld();return;
                }
                if(!AdvanceMining(hit,point,center,shape,size,resource,equipped)) {ReportDigInput("Mining "+resource+" with "+equipped+" elapsed="+(Time.unscaledTime-miningStarted).ToString("F1")+"/"+miningDuration+"s");LoadOne();return;}
                ReportDigInput("Mining complete: "+resource, true);
                point=miningPoint;
                if(placed){CancelMining();if(InventoryRuntime.BreakBlock(placed))InventoryRuntime.WearSelectedTool();return;}
                if(tree){
                    CancelMining();
                    byte old=tree.State;tree.Hit();
                    if(old==0 && tree.State==1) {
                        InventoryRuntime.Collect(ItemId.Stick,2,hit.point);
                        InventoryRuntime.Collect(ItemId.DryLeaves,2,hit.point);
                    }
                    else if(old==1 && tree.State==2) InventoryRuntime.Collect(ItemId.Log,4,hit.point);
                    if(old!=tree.State)InventoryRuntime.WearSelectedTool();
                    return;
                }
                if(rock){
                    CancelMining();
                    if(!rock.Dig(point,shape,size,debrisEnabled,debrisPerHit,debrisPickupDelay,debrisPickupSpeed,cam)) {
                        WriteFailedDigReport("Surface resource: "+rock.LastDigFailure,cam,hit,point,shape,size,resource,equipped,null);
                        InventoryRuntime.BuildMessage("Surface rock edit failed - diagnostic saved");
                    }
                    return;
                }
                if(DigAcross(point,false,debrisEnabled?WorldOre.DebrisMaterial(resource,hitMaterial):null,shape,size,resource,WorldOre.CellAtHit(hit),hit.collider.GetComponentInParent<UndergroundCaveWorld>()!=null)) CancelMining();
                else {
                    WriteFailedDigReport(lastDigRejection??"Terrain edit returned false",cam,hit,point,shape,size,resource,equipped,lastDigTrace?.ToString());
                    if(string.IsNullOrEmpty(lastDigRejection))InventoryRuntime.BuildMessage("Terrain edit failed - diagnostic saved"); CancelMining();
                }
                return;
            }
            if(tree)return;
            if(!InventoryRuntime.HasSelectedBlock){InventoryRuntime.BuildMessage("Select a building material");return;}
            if(GridBrush.Enabled || InventoryRuntime.SelectedItem==ItemId.WoodenChest || InventoryRuntime.SelectedItem==ItemId.Workbench || ItemCatalog.IsFurnace(InventoryRuntime.SelectedItem)) {
                if(placed && placed.Item==ItemId.WoodenChest)
                    point=(Vector3)placed.Cell+GridBrush.Face(hit.normal);
                else if(!GridBrush.Enabled){GridBrush.Targets(hit.point,hit.normal,ray.direction,out _,out var adjacent);point=adjacent;}
                InventoryRuntime.TryPlaceSelected(point,cam);
                return;
            }
            // A freeform brush edits the same density geometry as before, but only
            // adds the selected material, with a transactionally checked item cost.
            if(placed || hit.collider.GetComponentInParent<SurfaceDensityRock>()) {
                // A separate solid is not part of the terrain density. Attach
                // the new brush outside its hit face instead of overlapping it.
                float extent=size.x;
                if(shape==DensityBrushShape.SharpCube||shape==DensityBrushShape.SmoothCube) {
                    Vector3 n=hit.normal;
                    float rounding=shape==DensityBrushShape.SmoothCube?Mathf.Clamp(size.y,0,size.x):0;
                    extent=(size.x-rounding)*(Mathf.Abs(n.x)+Mathf.Abs(n.y)+Mathf.Abs(n.z))+rounding;
                }
                point=hit.point+hit.normal*(extent+.005f);
                if(shape==DensityBrushShape.Hemisphere)point.y+=size.x*.5f;
            }
            DigAcross(point,true,null,shape,size,InventoryRuntime.SelectedItem);
        }
        void ReportDigInput(string message,bool force=false){if(Unlimited.DigTiming.Recording)Unlimited.DigTiming.Note(message);}
        void IdleWorld(){int before=pending.Count;LoadOne();if(before==pending.Count)TickUnifiedSurfaceRoutes();}
        ItemId miningResource,miningEquipped;
        float miningDuration;
        Collider miningCollider;
        bool miningActive;
        float miningLastSeen;
        Vector3 miningPoint,miningOrigin;
        DensityBrushShape miningShape;
        Vector2 miningSize;
        float miningStarted;
        Vector2? miningTap;
        void CancelMining(){
            miningCollider=null;miningTap=null;miningActive=false;
            Shader.SetGlobalVector("_UnlimitedDamageCenter",Vector4.zero);
        }
        bool AdvanceMining(RaycastHit hit,Vector3 point,Vector3 center,DensityBrushShape shape,Vector2 size,ItemId resource,ItemId equipped){
            float tolerance=size.y<0?.01f:Mathf.Clamp(size.x*.35f,.35f,1f);
            miningLastSeen=Time.unscaledTime;
            bool changed=miningActive && ( miningShape!=shape || miningSize!=size || miningResource!=resource || miningEquipped!=equipped ||
                (point-miningPoint).sqrMagnitude>tolerance*tolerance);
            
            if(!miningActive || changed) {
                miningActive=true;
                miningCollider=hit.collider; miningPoint=point; miningShape=shape;miningSize=size;
                miningStarted=Time.unscaledTime;miningOrigin=hit.point;
                miningResource=resource;miningEquipped=equipped;miningDuration=ItemCatalog.MiningSeconds(resource,equipped);
            }
            miningCollider=hit.collider;
            center=miningPoint;
            if(shape==DensityBrushShape.Hemisphere)center.y+=size.x*.5f;
            float elapsed=Time.unscaledTime-miningStarted;
            bool box=shape==DensityBrushShape.SharpCube||shape==DensityBrushShape.SmoothCube;
            Shader.SetGlobalVector("_UnlimitedDamageCenter",new Vector4(center.x,center.y,center.z,1));
            Shader.SetGlobalVector("_UnlimitedDamageParams",new Vector4(size.x,shape==DensityBrushShape.SmoothCube?Mathf.Max(0,size.y):0,box?1:0,Mathf.Clamp01(elapsed/miningDuration)));
            Shader.SetGlobalVector("_UnlimitedDamageOrigin",new Vector4(miningOrigin.x,miningOrigin.y,miningOrigin.z,0));
            return elapsed>=miningDuration;
        }
        static Ray BrushAimRay(Camera cam, Vector2? position)
        {
            var visual=cam.GetComponentInParent<global::LionGuardianPlayerVisual>();
            return visual ? visual.WorldAimRay(cam,position) :
                position.HasValue ? cam.ScreenPointToRay(position.Value) : new Ray(cam.transform.position,cam.transform.forward);
        }
        readonly RaycastHit[] brushHits = new RaycastHit[64];
        bool TryBrushTarget(Ray ray, out Vector3 point, out Unlimited.Vegetation.TreeDamagePreview tree, out RaycastHit surfaceHit) {
            point=default; tree=null; surfaceHit=default;
            int count=Physics.RaycastNonAlloc(ray,brushHits,12f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            var hits=brushHits;
            if(count==brushHits.Length) { hits=Physics.RaycastAll(ray,12f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore); count=hits.Length; }
            float nearest=float.PositiveInfinity;
            for(int i=0;i<count;i++) {
                var hit=hits[i]; if(hit.distance>=nearest || !hit.collider) continue;
                if(hit.collider.GetComponentInParent<global::PlayerController>()) continue;
                var candidate=hit.collider.GetComponentInParent<Unlimited.Vegetation.TreeDamagePreview>();
                bool valid=hit.collider.GetComponentInParent<InventoryPlacedBlock>() != null || hit.collider.GetComponentInParent<SurfaceDensityRock>() != null || hit.collider.GetComponentInParent<Unlimited.Mobs.TestMonster>() != null || candidate!=null || hit.collider is TerrainCollider || hit.collider.GetComponentInParent<Unlimited.Caves.CaveReplacementClip>() != null;
                if(!valid && hit.collider.GetComponentInParent<Unlimited.Caves.UndergroundCaveWorld>() && hit.collider.GetComponent<MeshRenderer>()) valid=true;
                if(!valid) valid=sectionColliders.Contains(hit.collider);
                if(!valid) continue;
                nearest=hit.distance; point=hit.point; tree=candidate; surfaceHit=hit;
            }
            return !float.IsPositiveInfinity(nearest);
        }
        void UpdateBrushPreview() {
            using var timing=Unlimited.DigTiming.Measure("brushPreview");
            var cam=FindPlayerCamera();
            var mobile = global::MobileTouchControls.Active;
            bool chestPlacement=InventoryRuntime.SelectedItem==ItemId.WoodenChest;
            bool gridPreview=GridBrush.Enabled||chestPlacement;
            Vector2? touch = gridPreview && mobile != null ? mobile.GridAimPosition : null;
            if(!cam) { BrushPreview.Hide(); GridBrushPreview.Hide(); return; }
            Ray ray = BrushAimRay(cam,touch);
            if(!TryBrushTarget(ray,out var point,out var tree,out var hit) || tree!=null || hit.collider.GetComponentInParent<Unlimited.Mobs.TestMonster>() != null) { BrushPreview.Hide(); GridBrushPreview.Hide(); return; }
            if (gridPreview) {
                BrushPreview.Hide();
                GridBrush.Targets(hit.point,hit.normal,ray.direction,out var digCell,out var adjacentCell);
                var chest=hit.collider.GetComponentInParent<InventoryPlacedBlock>();
                if(chest && chest.Item==ItemId.WoodenChest){
                    digCell=chest.Cell;adjacentCell=digCell+GridBrush.Face(hit.normal);
                }
                GridBrushPreview.Show(digCell,adjacentCell-digCell);
            } else {
                GridBrushPreview.Hide();
                BrushPreview.Show(point,brushShape,BrushSize());
            }
        }
        void ClearPatches() {
            CancelRestore70();
            restoreFallback70.Clear();
            CancelUnifiedRoutes();
            foreach(var w in patches) if(w) { w.Restore(); Destroy(w.gameObject); }
            patches.Clear(); columnOwners.Clear(); sectionOwners.Clear(); sectionColliders.Clear(); strikes.Clear(); strikeIndex.Clear(); indexedStrikes=0; buildStrikes.Clear(); shapeStrikes.Clear(); sizeStrikes.Clear(); safetyFrames=0;
        }
        void CreatePatch(bool preview, Vector3? targetPoint, SavedPatch snapshot=null)
        {
            try {
                PreparePatch(preview,targetPoint,snapshot);
                BuildGeometry(activeField,activeKey,activeBaseY,activeTopY,patch,meshes);
                ActivatePreparedPatch(preview);
            } catch(Exception e) { Restore(); Debug.LogError("[HybridTerrainHole] FAIL: "+e); }
        }
        bool[,] preparedHoles;
        Vector3 preparedTerrainPosition;
        void PreparePatch(bool preview,Vector3? targetPoint,SavedPatch snapshot)
        {
                var cam = FindPlayerCamera();
                if (!cam) throw new Exception("No active camera found on PlayerController or in scene");
                Debug.Log($"[HybridTerrainHole] CAMERA: {cam.name}, position={cam.transform.position}");
                var p = cam.transform.position;
                if (!preview) {
                    if (!targetPoint.HasValue) throw new Exception("Missing terrain hit");
                    p = targetPoint.Value;
                }
                var key = WorldCoordinates.DensityAt(new double3(p.x,0,p.z));
                var o = WorldCoordinates.DensityOrigin(key);
                Terrain best = null;
                foreach (var t in Terrain.activeTerrains) {
                    if (!TryHoleBounds(t,o.x,o.z,out _,out _,out _,out _)) continue;
                    if (!best || t.terrainData.heightmapResolution>best.terrainData.heightmapResolution) best=t;
                }
                if (!best) throw new Exception("No loaded tile with compatible 16 m hole grid contains the patch");
                terrain=best; data=best.terrainData; holeResolution=data.holesResolution;
                var pos=best.GetPosition();
                if(!TryHoleBounds(best,o.x,o.z,out hx,out hz,out int w,out int h)) throw new Exception("Terrain hole grid changed before patch creation");
                Debug.Log($"[HybridTerrainHole] TILE: resolution={data.heightmapResolution}, holes={holeResolution}, patch={w} x {h}");
                var saved=data.GetHoles(hx,hz,w,h);
                var previous=owner?owner.FindPatch(o):null;
                if(!previous && !preview && EntireColumnIsHole(saved))
                {
                    // Only an exact, fully punched 16m cell can be a legacy
                    // hybrid hole. Restore its heightfield while a new mesh
                    // is prepared; a partial/native hole is never overwritten.
                    RepairOrphanTerrainColumn(best,hx,hz,saved);
                    saved=data.GetHoles(hx,hz,w,h);
                }
                foreach(bool solid in saved) if(!solid && !previous) throw new Exception("Existing partial/native hole in test area");
                using(Unlimited.DigTiming.Measure("restoreTryBuild")) if (!PrepareField(key, null, snapshot)) throw new Exception("Missing heights");
                preparedHoles=saved; preparedTerrainPosition=pos;
        }
        bool PreparedTerrainValid() {
            if(!terrain||!data||terrain.terrainData!=data||!terrain.GetPosition().Equals(preparedTerrainPosition))return false;
            var o=WorldCoordinates.DensityOrigin(activeKey);
            return TryHoleBounds(terrain,o.x,o.z,out int x,out int z,out int w,out int h)&&x==hx&&z==hz&&preparedHoles!=null&&preparedHoles.GetLength(0)==h&&preparedHoles.GetLength(1)==w;
        }
        void AcquirePreparedLease()
        {
                if(!PreparedTerrainValid())throw new Exception("Terrain changed during Density preparation");
                var o=WorldCoordinates.DensityOrigin(activeKey);
                var pos=terrain.GetPosition();
                int h=preparedHoles.GetLength(0),w=preparedHoles.GetLength(1);
                if(leases.TryGetValue(terrain,out var existing)) {
                    if(existing.data!=data || (existing.origin-pos).sqrMagnitude>=.0001f)
                        throw new Exception("Terrain is being recycled; retry after its old patch lease is released");
                    lease=existing;lease.count++;
                }
                else {
                originalTerrainMaterial=terrain.materialTemplate;
                if(!originalTerrainMaterial) throw new Exception("Terrain has no material template");
                string shaderName=originalTerrainMaterial.shader.name;
                if(shaderName != "Unlimited/Grass Rock Slope Blend" && shaderName != "Unlimited/TriplanarGrass")
                    throw new Exception("Unsupported terrain shader: "+shaderName);
                var holeShader=originalTerrainMaterial.shader;
                if(!holeShader.isSupported || holeShader.FindPropertyIndex("_HybridHoleEnabled") < 0 || !originalTerrainMaterial.HasProperty("_HybridHoleTexture"))
                    throw new Exception("Original shader missing hybrid properties: "+shaderName+". Reimport the shader in Assets/Materials and check shader compilation errors.");
                testTerrainMaterial=new Material(originalTerrainMaterial);
                Debug.Log($"[HybridTerrainHole] MATERIAL: {shaderName}; original shader, no Resources");
                testTerrainMaterial.SetFloat("_HybridHoleEnabled",1);
                testTerrainMaterial.SetVector("_HybridHoleRect",new Vector4(pos.x,pos.z,data.size.x,data.size.z));
                testTerrainMaterial.SetFloat("_HybridHoleResolution",holeResolution);
                lease=new TileLease { count=1, data=data, origin=pos, original=originalTerrainMaterial, material=testTerrainMaterial, pixelError=terrain.heightmapPixelError, maximumLOD=terrain.heightmapMaximumLOD, holesCompression=data.enableHolesTextureCompression };
                leases.Add(terrain,lease);
                // Preserve original terrain LOD settings.
                data.enableHolesTextureCompression=false;
                }
                original=data.GetHoles(hx,hz,w,h);
        }
        void ActivatePreparedPatch(bool preview) => ActivatePreparedPatches(new[]{this},preview);

        // Digging a single column and opening a complete route use the same
        // terrain-hole lease. Batch by tile to retain the Step54 optimization:
        // one SetHoles/Flush and one physics sync for the entire transaction.
        static void ActivatePreparedPatches(IList<HybridDensityPatchProbe> workers,bool preview)
        {
            var groups=new Dictionary<Terrain,List<HybridDensityPatchProbe>>();
            foreach(var w in workers) {
                using(Unlimited.DigTiming.Measure("65.acquireLease"))w.AcquirePreparedLease();
                if(!groups.TryGetValue(w.terrain,out var list)){list=new List<HybridDensityPatchProbe>();groups.Add(w.terrain,list);}
                list.Add(w);
            }
            using(Unlimited.DigTiming.Measure("restoreActivate"))
                foreach(var w in workers)w.patch.SetActive(true);
            foreach(var pair in groups) {
                var t=pair.Key;var d=t.terrainData;
                int ax=int.MaxValue,az=int.MaxValue,bx=0,bz=0;
                foreach(var w in pair.Value) {
                    ax=Mathf.Min(ax,w.hx);az=Mathf.Min(az,w.hz);
                    bx=Mathf.Max(bx,w.hx+w.preparedHoles.GetLength(1));
                    bz=Mathf.Max(bz,w.hz+w.preparedHoles.GetLength(0));
                }
                var mask=d.GetHoles(ax,az,bx-ax,bz-az);
                foreach(var w in pair.Value)
                    for(int z=0;z<w.preparedHoles.GetLength(0);z++)
                    for(int x=0;x<w.preparedHoles.GetLength(1);x++)
                        mask[w.hz-az+z,w.hx-ax+x]=false;
                using(Unlimited.DigTiming.Measure("restoreTerrainHoles"))
                using(Unlimited.DigTiming.Measure("entranceSetHoles")) {d.SetHoles(ax,az,mask);t.Flush();}
                using(Unlimited.DigTiming.Measure("65.bindHoles"))BindHoleMaterial(t,pair.Value[0].lease);
                bool[,] check;
                using(Unlimited.DigTiming.Measure("65.holeReadback"))check=d.GetHoles(ax,az,bx-ax,bz-az);
                foreach(var w in pair.Value)
                    for(int z=0;z<w.preparedHoles.GetLength(0);z++)
                    for(int x=0;x<w.preparedHoles.GetLength(1);x++)
                        if(check[w.hz-az+z,w.hx-ax+x])throw new Exception("Hole readback failed");
            }
            using(Unlimited.DigTiming.Measure("restoreCreateSync"))Physics.SyncTransforms();
            using(Unlimited.DigTiming.Measure("65.verifyActivated"))
            foreach(var w in workers) {
                var o=WorldCoordinates.DensityOrigin(w.activeKey);
                var pos=w.terrain.GetPosition();
                var center=new Vector3((float)o.x+8,w.data.size.y+pos.y+100,(float)o.z+8);
                bool hit=false;
                foreach(var r in Physics.RaycastAll(center,Vector3.down,w.data.size.y+200)) {
                    if(r.collider.transform.IsChildOf(w.patch.transform))hit=true;
                    if(r.collider is TerrainCollider)throw new Exception("Terrain collider still present inside hole: "+r.collider.name);
                }
                if(!hit&&preview)throw new Exception("Density collider raycast failed");
                w.SealCubicField();w.preparedHoles=null;
            }
        }
        HybridDensityPatchProbe FindPatch(double3 o) {
            var key=ColumnKey(WorldCoordinates.DensityAt(o));
            return columnOwners.TryGetValue(key,out var w) && w && w.patch ? w : null;
        }
        string lastDigRejection;
        System.Text.StringBuilder lastDigTrace;
        // A separate bounded file per Play session; no logging in the ordinary
        // per-frame mining animation loop. Auto on failed removal, manual Ctrl+F11.
        internal static bool TryHitUv2(RaycastHit hit,out Vector2 uv)
        {
            uv=default;
            if(!(hit.collider is MeshCollider mc) || !mc.sharedMesh || hit.triangleIndex<0 ||
               !mc.sharedMesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1))return false;
            uv=hit.textureCoord2;
            return true;
        }
        string failedDigPath;
        void WriteFailedDigReport(string reason,Camera cam,RaycastHit hit,Vector3 point,DensityBrushShape shape,Vector2 size,ItemId resource,ItemId tool,string transaction)
        {
            if(!Unlimited.DigTiming.Recording)return;
            try {
                var report=new System.Text.StringBuilder(4096);
                report.AppendLine($"==== FAILED DIG / AIM SNAPSHOT {DateTime.Now:O} frame={Time.frameCount} ====");
                report.AppendLine("reason="+reason);
                var player=cam.GetComponentInParent<global::PlayerController>();
                report.AppendLine($"camera={cam.transform.position.ToString("F4")} forward={cam.transform.forward.ToString("F4")} player={(player?player.transform.position:cam.transform.root.position).ToString("F4")}");
                report.AppendLine($"point={point.ToString("F4")} hit={hit.point.ToString("F4")} normal={hit.normal.ToString("F4")} rayDistance={hit.distance:F4} triangle={hit.triangleIndex}");
                report.AppendLine($"shape={shape} size={size.ToString("F4")} grid={GridBrush.Enabled} resource={resource} tool={tool} hitCell={WorldOre.CellAtHit(hit)}");
                var collider=hit.collider;
                if(collider) {
                    var path=collider.name;for(var t=collider.transform.parent;t;t=t.parent)path=t.name+"/"+path;
                    var mat=HitSurfaceMaterial(hit);
                    report.AppendLine($"collider={path} type={collider.GetType().Name} id={collider.GetEntityId()} bounds={collider.bounds} enabled={collider.enabled} layer={collider.gameObject.layer}");
                    report.AppendLine($"shader={(mat&&mat.shader?mat.shader.name:"none")} material={(mat?mat.name:"none")} uv2={(TryHitUv2(hit,out var uv2)?uv2.ToString("F4"):"not present")} registeredSection={sectionColliders.Contains(collider)} cave={(bool)collider.GetComponentInParent<UndergroundCaveWorld>()}");
                    if(collider is MeshCollider mesh && mesh.sharedMesh)report.AppendLine($"mesh={mesh.sharedMesh.name} vertices={mesh.sharedMesh.vertexCount} submeshes={mesh.sharedMesh.subMeshCount}");
                }
                if(transaction!=null)report.AppendLine("TRANSACTION BEFORE ROLLBACK:\n"+transaction);
                try {
                int cx=Mathf.FloorToInt(point.x/16f),cz=Mathf.FloorToInt(point.z/16f);
                report.AppendLine($"column=({cx},{cz}) patches={patches.Count} pending={pending.Count} routes={unifiedRoutes.Count} queuedRoutes={routeQueue.Count}");
                for(int x=cx-1;x<=cx+1;x++)for(int z=cz-1;z<=cz+1;z++) {
                    var w=FindPatch(new double3(x*16,0,z*16));
                    report.AppendLine($"column=({x},{z}) owner={(bool)w} pending={pending.ContainsKey(new Vector2Int(x*16,z*16))} sections={CountUnifiedSections(x,z)}");
                    if(w && w.activeField!=null)report.AppendLine($"  validLease={w.ValidTileLease()} base={w.activeBaseY} top={w.activeTopY} imported={string.Join(",",w.importedBands)} meshBands={string.Join(",",w.meshBands)} mask={SolidMask(w,Vector3Int.RoundToInt(point))}");
                    foreach(var terrainTile in Terrain.activeTerrains) {
                        if(!terrainTile || !terrainTile.terrainData || !TryHoleBounds(terrainTile,x*16,z*16,out int px,out int pz,out int pw,out int ph))continue;
                        int holes=0;foreach(bool solid in terrainTile.terrainData.GetHoles(px,pz,pw,ph))if(!solid)holes++;
                        report.AppendLine($"  terrain={terrainTile.name} holes={holes}/{pw*ph} origin={terrainTile.GetPosition()}");
                    }
                }
                } catch(Exception e) {report.AppendLine("column snapshot error: "+e);}
                // Saved density / unified route / authored baked cave comparison,
                // the same read-only probe used by existing cave diagnostics.
                try {ReportPlateSamples(report,point);}catch(Exception e){report.AppendLine("sample exception: "+e);}
                string folder=Application.isMobilePlatform?Application.persistentDataPath:Path.GetDirectoryName(Application.dataPath);
                if(string.IsNullOrEmpty(failedDigPath) || (File.Exists(failedDigPath) && new FileInfo(failedDigPath).Length>2*1024*1024))
                    failedDigPath=Path.Combine(folder,"UnlimitedFailedDig_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+".txt");
                File.AppendAllText(failedDigPath,report.ToString()+Environment.NewLine);
                Debug.Log("[FailedDig] "+reason+" | "+point+" | "+failedDigPath);
                if(reason=="manual Ctrl+F11")InventoryRuntime.BuildMessage("Dig diagnostic saved: "+Path.GetFileName(failedDigPath));
            } catch(Exception ex) { Debug.LogWarning("[FailedDig] Could not save diagnostic: "+ex); }
        }
        bool DigAcross(Vector3 p, bool build, Material debrisMaterial, DensityBrushShape shape, Vector2 size, ItemId resource,Vector3Int? oreHitCell=null,bool caveHit=false) {
            lastDigRejection=null;
            lastDigTrace=build||!Unlimited.DigTiming.Recording?null:new System.Text.StringBuilder(512);
            CancelRestore70();
            using var timing = Unlimited.DigTiming.Strike(p, build, patches.Count, strikes.Count);
            var added=new List<HybridDensityPatchProbe>();
            var affected=new List<HybridDensityPatchProbe>();
            var backups=new List<List<SurfacePoint>[]>();
            var oldFields=new List<DensitySurfaceField>();
            var oldMasks=new List<Vector3Int[]>();
            var oldImported=new List<int[]>(); var oldMeshBands=new List<int[]>();
            var oldBases=new List<int>(); var oldTops=new List<int>();
            var roots=new List<GameObject>();
            var outputs=new List<List<Mesh>>();
            var rebuildSections=new List<Func<int,bool>>();
            var debris = new List<Vector3>();
            var paintUndo=new Dictionary<Vector3Int,ItemId>();
            var loot=new Dictionary<ItemId,int>();
            int naturalRemoved=0, buildCost=0, spent=0;
            bool committed=false, removedMatter=false;
            bool gridDig=!build && shape==DensityBrushShape.SharpCube && size.y<0f;
            Vector3Int gridCell=Vector3Int.RoundToInt(p);
            try {
                float reach=size.x+1f;
                int x0=Mathf.FloorToInt((p.x-reach)/16), x1=Mathf.FloorToInt((p.x+reach)/16);
                int z0=Mathf.FloorToInt((p.z-reach)/16), z1=Mathf.FloorToInt((p.z+reach)/16);
                // Keep unknown holes protected, but do not veto an edit in a
                // valid column just because the neighbour padding overlaps one.
                var protectedColumns=new HashSet<Vector2Int>();
                var targetColumn=new Vector2Int(Mathf.FloorToInt(p.x/16f),Mathf.FloorToInt(p.z/16f));
                for(int x=x0;x<=x1;x++) for(int z=z0;z<=z1;z++) {
                    if(FindPatch(new double3(x*16,0,z*16))) continue;
                    foreach(var t in Terrain.activeTerrains) {
                        if(!TryHoleBounds(t,x*16,z*16,out int px,out int pz,out int pw,out int ph)) continue;
                        var mask=t.terrainData.GetHoles(px,pz,pw,ph);
                        bool hole=false;
                        foreach(bool solid in mask) if(!solid){hole=true;break;}
                        if(!hole)continue;
                        var column=new Vector2Int(x,z);
                        protectedColumns.Add(column);
                        int sections=CountUnifiedSections(x,z);
                        Debug.Log($"[CaveSurfaceStep30] protected column={column}, target={targetColumn}, registeredSections={sections}");
                        break;
                    }
                }
                if(protectedColumns.Contains(targetColumn)) {
                    lastDigRejection="Target has no unambiguous density source";
                    lastDigTrace?.AppendLine($"Protected target={targetColumn}");
                    Debug.Log($"[CaveSurfaceStep30] rejected: target has no unambiguous density source; point={p}");
                    if(!build)InventoryRuntime.BuildMessage(lastDigRejection);
                    return false;
                }
                // Do not cut across a protected column: only ignore padding-only neighbours.
                foreach(var column in protectedColumns) {
                    float dx=Mathf.Max(0f,Mathf.Max(column.x*16f-p.x,p.x-(column.x+1)*16f));
                    float dz=Mathf.Max(0f,Mathf.Max(column.y*16f-p.z,p.z-(column.y+1)*16f));
                    if(dx<=size.x && dz<=size.x) {
                        lastDigRejection="Brush overlaps protected column "+column;
                        lastDigTrace?.AppendLine(lastDigRejection);
                        Debug.Log($"[CaveSurfaceStep30] rejected: brush overlaps protected column={column}; point={p}");
                        if(!build)InventoryRuntime.BuildMessage(lastDigRejection);
                        return false;
                    }
                }
                // Restore every saved column touched by the brush before starting the edit transaction.
                for(int x=x0;x<=x1;x++) for(int z=z0;z<=z1;z++) {
                    if(protectedColumns.Contains(new Vector2Int(x,z))) continue;
                    var address=new Vector2Int(x*16,z*16);
                    if(!pending.TryGetValue(address,out var snapshot)) continue;
                    if(RestoreSavedPatch(snapshot)) continue;
                    lastDigRejection="Saved column not ready: "+address;
                    lastDigTrace?.AppendLine(lastDigRejection);
                    if(!build)InventoryRuntime.BuildMessage(lastDigRejection);
                    if(Time.unscaledTime>=nextRestoreDiagnostic) {
                        nextRestoreDiagnostic=Time.unscaledTime+5f;
                        var details=new System.Text.StringBuilder();
                        foreach(var t in Terrain.activeTerrains) {
                            if(!t || !t.terrainData) continue;
                            var a=t.GetPosition(); var d=t.terrainData;
                            if(address.x<a.x-0.01f || address.y<a.z-0.01f || address.x>=a.x+d.size.x || address.y>=a.z+d.size.z) continue;
                            details.Append($" tile={t.name} origin={a} size={d.size} heights={d.heightmapResolution} holes={d.holesResolution} draw={t.drawHeightmap} compatible={TryHoleBounds(t,address.x,address.y,out _,out _,out _,out _)};");
                        }
                        Debug.LogError($"[HybridRestore] Brush waiting at {address}; ready={TileReady(snapshot)}; candidates:{details}");
                    }
                    return false;
                }
                for(int x=x0;x<=x1;x++) for(int z=z0;z<=z1;z++) {
                    if(protectedColumns.Contains(new Vector2Int(x,z))) continue;
                    var o=new double3(x*16,0,z*16);
                    if(FindPatch(o)) continue;
                    var go=new GameObject("Hybrid Patch State"); go.transform.SetParent(transform,false);
                    var w=go.AddComponent<HybridDensityPatchProbe>(); w.worker=true; w.owner=this;
                    using (Unlimited.DigTiming.Measure("createPatch")) w.CreatePatch(false,new Vector3(x*16+8,p.y,z*16+8));
                    if(!w.patch) { Destroy(go); throw new Exception($"[CaveSurfaceStep30] Neighbour patch unavailable: ({x},{z}), point={p}"); }
                    RegisterPatch(w); added.Add(w);
                    IndexStrikes();
                    if(strikeIndex.TryGetValue(new Vector2Int(x,z),out var history))
                        foreach(int i in history) w.ApplyStrike(strikes[i],buildStrikes[i],shapeStrikes[i],sizeStrikes[i]);
                }
                foreach(var w in patches) {
                    var c=w.patch.transform.position;
                    // Rebuild neighbours too, since their boundary policy may change.
                    if(Mathf.Abs(c.x-p.x)>reach+28 || Mathf.Abs(c.z-p.z)>reach+28) continue;
                    // New patch boundaries can change the terrain stitching policy at every height.
                    bool boundaryChanged=false;
                    foreach(var a in added) {
                        var ac=a.patch.transform.position;
                        if(Mathf.Max(Mathf.Abs(ac.x-c.x),Mathf.Abs(ac.z-c.z))<=16.01f) { boundaryChanged=true; break; }
                    }
                    if(!boundaryChanged && (Mathf.Abs(p.x-c.x)>12+size.x || Mathf.Abs(p.z-c.z)>12+size.x)) continue;
                    var backupTimer = Unlimited.DigTiming.Measure("backup");
                    // Local brushes and cave import detach lists before writing.
                    var backup=w.activeField.SnapshotColumnReferences();
                    affected.Add(w); backups.Add(backup);
                    oldMasks.Add(w.activeField.CopySharpCells()); oldFields.Add(w.activeField); oldBases.Add(w.activeBaseY); oldTops.Add(w.activeTopY);
                    oldImported.Add(SortedBands(w.importedBands)); oldMeshBands.Add(SortedBands(w.meshBands));
                    backupTimer.Dispose();
                    Unlimited.DigTiming.Count("affected",1);
                    // Import virgin cave density before comparing removed matter. The rollback
                    // copy above must remain from before the import, in case the transaction fails.
                    bool touchesBrush=Mathf.Abs(p.x-c.x)<=12+size.x && Mathf.Abs(p.z-c.z)<=12+size.x;
                    bool seeded=touchesBrush && w.PrepareLocalDensity(p,size.x*(shape==DensityBrushShape.Hemisphere?1.5f:1f));
                    var occupiedBefore=touchesBrush?SampleBrushCells(w,p,shape,size,build):null;
                    // Grid targeting comes from a real ray hit, not the centre
                    // of a smooth solid. A sloping face or cave WallCut can
                    // intersect the voxel without hitting any of five samples.
                    bool gridTarget=gridDig && occupiedBefore!=null && occupiedBefore.ContainsKey(gridCell);
                    bool alreadyGridAir=gridTarget && IsExplicitGridAir(w,gridCell);
                    var debrisBefore=backup; int debrisBase=oldBases[oldBases.Count-1];
                    if(seeded && !build) {
                        debrisBefore=w.activeField.SnapshotColumnReferences();
                        debrisBase=w.activeBaseY;
                    }
                    int beforeMask=0;
                    if(lastDigTrace!=null && occupiedBefore!=null)occupiedBefore.TryGetValue(gridCell,out beforeMask);
                    bool edited;
                    using (Unlimited.DigTiming.Measure("brush")) edited=w.ApplyStrike(p,build,shape,size,false);
                    if(lastDigTrace!=null)
                        lastDigTrace.AppendLine($"worker={c} base={w.activeBaseY} top={w.activeTopY} touches={touchesBrush} seeded={seeded} edited={edited} sampled={occupiedBefore?.Count??0} gridTarget={gridTarget} alreadyGridAir={alreadyGridAir} beforeMask={beforeMask} afterMask={(gridTarget?SolidMask(w,gridCell):-1)}");
                    if(!build && !gridDig && edited)removedMatter=true;
                    if(occupiedBefore!=null) {
                        foreach(var sample in occupiedBefore) {
                            int current=SolidMask(w,sample.Key);
                            int previous=sample.Value;
                            if(gridDig && sample.Key!=gridCell)continue;
                            paintCells.TryGetValue(sample.Key,out var oldItem);
                            if(build && (current & ~previous)!=0 && oldItem==ItemId.None) {
                                paintUndo[sample.Key]=oldItem;
                                SetPaint(sample.Key,resource);buildCost++;
                            } else if(!build && (gridDig
                                ? GridLootEligible(gridTarget,alreadyGridAir,current)
                                : previous!=0 && current==0)) {
                                removedMatter=true;
                                if(oldItem!=ItemId.None) {
                                    paintUndo[sample.Key]=oldItem;
                                    SetPaint(sample.Key,ItemId.None);
                                    loot.TryGetValue(oldItem,out int n);loot[oldItem]=n+1;
                                } else {
                                    // Natural resources are classified by each destroyed cell, not
                                    // by the first hit material. A smooth brush can cross several veins.
                                    // The grid target uses its actual rendered material, including
                                    // authored cave surfaces at a shallow entrance.
                                    ItemId ore=gridDig?(ItemCatalog.IsNaturalOre(resource)?resource:ItemId.None):
                                        (oreHitCell.HasValue && sample.Key==oreHitCell.Value && ItemCatalog.IsNaturalOre(resource)?
                                            resource:w.NaturalOreAtCell(sample.Key,caveHit));
                                    if(ItemCatalog.IsNaturalOre(ore)) {
                                        if(!ItemCatalog.CanMine(ore,InventoryRuntime.SelectedItem))
                                            throw new BuildRejected("Brush intersects "+ItemCatalog.Name(ore)+": use a pickaxe");
                                        var drop=ItemCatalog.OreDrop(ore);
                                        loot.TryGetValue(drop,out int n);loot[drop]=n+1;
                                    } else naturalRemoved++;
                                }
                            }
                        }
                    }
                    if(!build && debrisEnabled) {
                        using (Unlimited.DigTiming.Measure("debrisCollect")) CollectRemoved(w,debrisBefore,debrisBase,p,size.x,debris);
                    }
                }
                if(!build && !removedMatter) throw new BuildRejected("No solid terrain removed");
                // Geometry generation is a second pass, so every shared section
                // sees the complete material map (including its neighbours).
                if(build && (buildCost==0 || !InventoryRuntime.CanSpend(resource,buildCost))) {
                    throw new BuildRejected(buildCost==0?"No new density cells":"Not enough "+ItemCatalog.Name(resource)+" ("+buildCost+" required)");
                }
                for(int ai=0;ai<affected.Count;ai++) {
                    var w=affected[ai];
                    var c=w.patch.transform.position;
                    bool boundaryChanged=false;
                    foreach(var a in added) {
                        var ac=a.patch.transform.position;
                        if(Mathf.Max(Mathf.Abs(ac.x-c.x),Mathf.Abs(ac.z-c.z))<=16.01f){boundaryChanged=true;break;}
                    }
                    var root=new GameObject("Hybrid Density Patch"); root.SetActive(false);
                    root.transform.SetParent(w.transform,false); root.transform.position=new Vector3(c.x,w.activeBaseY,c.z);
                    roots.Add(root); var output=new List<Mesh>(); outputs.Add(output);
                    // Selection is in WORLD section coordinates, even when the patch's base shifts.
                    // A new neighbour also supplies authoritative cave halo samples.
                    int oldBase=oldBases[ai], oldTop=oldTops[ai];
                    float margin=size.x*(shape==DensityBrushShape.Hemisphere?1.5f:1f)+4f;
                    float lo=p.y-margin, hi=p.y+margin;
                    bool lower=w.activeBaseY<oldBase, upper=w.activeTopY>oldTop;
                    float groundLo=w.rockDepthHeights!=null?Mathf.Min(w.surfaceMinY,w.rockDepthMin):w.terrain.GetPosition().y;
                    float groundHi=w.rockDepthHeights!=null?Mathf.Max(w.surfaceMaxY,w.rockDepthMax):w.terrain.GetPosition().y+w.data.size.y;
                    var previousBands=new HashSet<int>(oldMeshBands[ai]);
                    bool newWorker=added.Contains(w);
                    bool NewHaloCovers(int y) {
                        foreach(var a in added) {
                            if(a==w)continue;
                            var ac=a.patch.transform.position;
                            if(Mathf.Max(Mathf.Abs(ac.x-c.x),Mathf.Abs(ac.z-c.z))>16.01f)continue;
                            if(a.activeBaseY<=y-2&&a.activeTopY>=y+17&&a.importedBands.Contains(y-16)&&
                               a.importedBands.Contains(y)&&a.importedBands.Contains(y+16))return true;
                        }
                        return false;
                    }
                    Func<int,bool> rebuild=y=>newWorker || !previousBands.Contains(y) || SectionIntersects(y,lo,hi)
                        || (lower && y<=oldBase+16)
                        || (upper && y+16>=oldTop-16)
                        || (boundaryChanged && (SectionIntersects(y,groundLo-4f,groundHi+4f)||NewHaloCovers(y)));
                    rebuildSections.Add(rebuild);
                    using (Unlimited.DigTiming.Measure("geometry")) w.BuildGeometry(w.activeField,w.activeKey,w.activeBaseY,w.activeTopY,root,output,rebuild,true);
                }
                foreach(var w in affected) w.SealCubicField();
                if(build) {
                    if(!InventoryRuntime.Spend(resource,buildCost))throw new BuildRejected("Not enough material");
                    spent=buildCost;
                }
                for(int i=0;i<affected.Count;i++) {
                    var w=affected[i]; var old=w.patch; old.SetActive(false);
                    // Keep untouched section objects and their already cooked colliders.
                    var retained=new HashSet<Mesh>();
                    {
                        var keep=new List<Transform>();
                        const string prefix="Density section ";
                        foreach(Transform child in old.transform) {
                            if(child.name.StartsWith(prefix) && int.TryParse(child.name.Substring(prefix.Length),out int y) && !rebuildSections[i](oldBases[i]+y)) keep.Add(child);
                        }
                        foreach(var child in keep) {
                            int oldY=int.Parse(child.name.Substring(prefix.Length));
                            child.name=prefix+(oldBases[i]+oldY-w.activeBaseY);
                            // Mesh vertices retain their original local Y; preserve world position and collider.
                            child.SetParent(roots[i].transform,true);
                            foreach(var filter in child.GetComponentsInChildren<MeshFilter>(true)) if(filter.sharedMesh) retained.Add(filter.sharedMesh);
                        }
                        Unlimited.DigTiming.Count("retainedSections",keep.Count);
                    }
                    w.patch=roots[i]; w.patch.SetActive(true); w.RefreshSectionIndex(); Destroy(old);
                    foreach(var m in w.meshes) if(m && !retained.Contains(m)) Destroy(m);
                    w.meshes.Clear(); w.meshes.AddRange(retained); w.meshes.AddRange(outputs[i]);
                }
                foreach(var w in affected) { w.virginEntrance=false; dirtyPatches.Add(w); }
                saveDirty=true;
                committed=true;
                strikes.Add(p); buildStrikes.Add(build); shapeStrikes.Add(shape); sizeStrikes.Add(size); using (Unlimited.DigTiming.Measure("physicsSync")) Physics.SyncTransforms();
                if(build && size.y>=0f) { lastBuildBrush=p; lastBuildExtent=size.x; safetyFrames=3; LiftPlayerAboveBuild(p); }
                if(gridDig && removedMatter && debrisEnabled && debris.Count==0)debris.Add(p);
                if (!build && debrisEnabled && debris.Count > 0) {
                    try { using var debrisTiming=Unlimited.DigTiming.Measure("debrisEmit"); TriangularDigDebris.Emit(debris, p, debrisMaterial, debrisPerHit, debrisPickupDelay, debrisPickupSpeed, FindPlayerCamera()); }
                    catch(Exception effectError) { Debug.LogWarning("[DigDebris] " + effectError.Message); }
                }
                if (!build) {
                    try {
                        foreach(var entry in loot)InventoryRuntime.Collect(entry.Key,entry.Value,p);
                        int amount=size.y<0f?Mathf.Min(naturalRemoved,1):
                            Mathf.Clamp(Mathf.CeilToInt(naturalRemoved/3f),0,32);
                        if(amount>0) {
                            if(resource==ItemId.Gravel)InventoryRuntime.CollectMinedGravel(amount,p);
                            else InventoryRuntime.Collect(resource==ItemId.Soil?ItemId.Soil:ItemId.Stone,amount,p);
                        }
                    } catch(Exception itemError) { Debug.LogWarning("[Inventory] "+itemError.Message); }
                    if(removedMatter)InventoryRuntime.WearSelectedTool();
                    var caveWorld = FindFirstObjectByType<Unlimited.Caves.UndergroundCaveWorld>();
                    if (caveWorld) caveWorld.NotifyDig(p);
                }
                Debug.Log($"[HybridDig] PASS: {(build ? "build" : "dig")} strike {strikes.Count}, active patches {patches.Count}");
            } catch(Exception e) {
                if(committed){Debug.LogWarning("[HybridDig] Post-commit: "+e);return true;}
                lastDigTrace?.AppendLine($"affected={affected.Count} added={added.Count} removedMatter={removedMatter} naturalRemoved={naturalRemoved} exception={e}");
                if(!build)lastDigRejection=e.Message;
                foreach(var changed in paintUndo)SetPaint(changed.Key,changed.Value);
                if(spent>0)InventoryRuntime.Collect(resource,spent,p);
                for(int i=0;i<affected.Count;i++) { var w=affected[i]; w.activeField=oldFields[i]; w.activeField.RestoreSharpCells(oldMasks[i],0); w.activeBaseY=oldBases[i]; w.activeTopY=oldTops[i]; w.activeConfig.height=w.activeField.H; w.importedBands.Clear(); w.importedBands.UnionWith(oldImported[i]); w.meshBands.Clear(); w.meshBands.UnionWith(oldMeshBands[i]); var cache=w.activeField.surfaceCache; for(int j=0;j<cache.Length;j++) cache[j]=backups[i][j]; w.SealCubicField(); }
                foreach(var root in roots) if(root) Destroy(root);
                foreach(var output in outputs) foreach(var m in output) if(m) Destroy(m);
                foreach(var w in added) { patches.Remove(w); w.Restore(); Destroy(w.gameObject); }
                if(e is BuildRejected){lastDigRejection=e.Message;Debug.Log($"[CaveSurfaceStep30] rejected: {e.Message}; point={p}");InventoryRuntime.BuildMessage(e.Message);}
                else {Debug.LogError("[HybridDig] Cross-boundary rebuild failed: "+e); if(!build)InventoryRuntime.BuildMessage("Terrain edit failed - diagnostic saved");}
                return false;
            }
            return true;
        }
        sealed class BuildRejected:Exception {public BuildRejected(string message):base(message){}}
        static Vector3Int PaintSection(Vector3Int p) => new Vector3Int(
            Mathf.FloorToInt(p.x/16f),Mathf.FloorToInt(p.y/16f),Mathf.FloorToInt(p.z/16f));
        void SetPaint(Vector3Int position,ItemId item) {
            var section=PaintSection(position);
            bool had=paintCells.ContainsKey(position);
            if(item==ItemId.None) {
                if(!had)return;
                paintCells.Remove(position);
                if(paintSections.TryGetValue(section,out int n)){
                    if(n<=1)paintSections.Remove(section);else paintSections[section]=n-1;
                }
            } else {
                paintCells[position]=item;
                if(!had){paintSections.TryGetValue(section,out int n);paintSections[section]=n+1;}
            }
        }
        // Density columns are one metre apart. Sample five heights per cell to
        // account for curved brush boundaries, not just whole cubes.
        static bool GridLootEligible(bool targeted,bool previouslyAir,int currentMask)
            =>targeted && !previouslyAir && currentMask==0;
        static bool IsExplicitGridAir(HybridDensityPatchProbe w,Vector3Int world) {
            var f=w.activeField;var c=w.patch.transform.position;
            var local=new Vector3Int(f.WorldToGridX(world.x-c.x),world.y-w.activeBaseY,f.WorldToGridZ(world.z-c.z));
            return f.GridSamples.TryGetValue(local,out bool solid) && !solid;
        }
        static int SolidMask(HybridDensityPatchProbe w,Vector3Int world) {
            var f=w.activeField;
            var c=w.patch.transform.position;
            int x=f.WorldToGridX(world.x-c.x),z=f.WorldToGridZ(world.z-c.z);
            int y=world.y-w.activeBaseY;
            if(x<0||x>=f.W||z<0||z>=f.D)return 0;
            if(f.GridSamples.TryGetValue(new Vector3Int(x,y,z),out bool sharp))return sharp?31:0;
            var column=f.surfaceCache[f.IDX(x,z)];
            int mask=0;
            for(int i=0;i<5;i++)if(SolidAt(column,y+(i-2)*.2f))mask|=1<<i;
            return mask;
        }
        static Dictionary<Vector3Int,int> SampleBrushCells(HybridDensityPatchProbe w,Vector3 point,DensityBrushShape shape,Vector2 size,bool build) {
            var origin=WorldCoordinates.DensityOrigin(w.activeKey);
            Vector3 center=point;
            if(shape==DensityBrushShape.Hemisphere)center.y+=(build?-1:1)*size.x*.5f;
            float radius=size.x+.6f;
            int minX=Mathf.Max((int)origin.x,Mathf.CeilToInt(center.x-radius)),maxX=Mathf.Min((int)origin.x+15,Mathf.FloorToInt(center.x+radius));
            int minZ=Mathf.Max((int)origin.z,Mathf.CeilToInt(center.z-radius)),maxZ=Mathf.Min((int)origin.z+15,Mathf.FloorToInt(center.z+radius));
            int minY=Mathf.CeilToInt(center.y-radius),maxY=Mathf.FloorToInt(center.y+radius);
            var samples=new Dictionary<Vector3Int,int>();
            for(int x=minX;x<=maxX;x++)for(int z=minZ;z<=maxZ;z++)for(int y=minY;y<=maxY;y++){
                var key=new Vector3Int(x,y,z);samples.Add(key,SolidMask(w,key));
            }
            return samples;
        }
        ItemId NaturalOreAtCell(Vector3Int cell,bool caveHit) {
            var ore=WorldOre.At(cell);
            if(ore==ItemId.None || !terrain || !data)return ItemId.None;
            // Evaluate original ground, not the cut normal. Keep veins in rock,
            // with no ore appearing in fresh soil or player-painted cells.
            var t=terrain.GetPosition();
            float u=Mathf.Clamp01((cell.x-t.x)/data.size.x),v=Mathf.Clamp01((cell.z-t.z)/data.size.z);
            float depth=t.y+data.GetInterpolatedHeight(u,v)-cell.y;
            float threshold=rockDepthThreshold>0f?rockDepthThreshold:5f;
            return depth>=(caveHit?0f:threshold)?ore:ItemId.None;
        }
        ItemId PaintAtSurface(Vector3 point,Vector3 normal) {
            // The mesh lies on the zero isosurface; choose the occupied cell
            // just inside it, not the air-side cell.
            var store=owner?owner:this;
            foreach(float step in PaintProbeOffsets) {
                var p=point-normal*step;
                var cell=new Vector3Int(Mathf.FloorToInt(p.x+.5f),Mathf.FloorToInt(p.y+.5f),Mathf.FloorToInt(p.z+.5f));
                if(store.paintCells.TryGetValue(cell,out var item))return item;
            }
            return ItemId.None;
        }
        static readonly float[] PaintProbeOffsets={.20f,.42f,0f};
        void AssignPaint(Mesh mesh,MeshRenderer renderer,Vector3 offset,int sectionY,bool collision) {
            var store=owner?owner:this;
            if(store.paintSections.Count==0 && !data)return;
            var section=PaintSection(new Vector3Int(Mathf.FloorToInt(offset.x),sectionY,Mathf.FloorToInt(offset.z)));
            bool near=false;
            for(int x=-1;x<=1&&!near;x++)for(int y=-1;y<=1&&!near;y++)for(int z=-1;z<=1;z++)
                if(store.paintSections.ContainsKey(section+new Vector3Int(x,y,z))){near=true;break;}
            if(!near && !data)return;
            var vertices=mesh.vertices;var normals=mesh.normals;var triangles=mesh.GetTriangles(0);
            var baseMaterial=renderer.sharedMaterial;
            var soilTexture=Resources.Load<Texture2D>("UnlimitedBuildTextures/Soil");
            bool blend=data && terrain && baseMaterial && baseMaterial.HasProperty("_ExcavatedBlend") && soilTexture;
            if(blend) {
                baseMaterial.SetFloat("_ExcavatedBlend",1f);
                baseMaterial.SetTexture("_ExcavatedSoil",soilTexture);
                var weights=new List<Vector2>(vertices.Length);
                var t=terrain.GetPosition();
                for(int i=0;i<vertices.Length;i++) {
                    var p=vertices[i]+offset;
                    float u=Mathf.Clamp01((p.x-t.x)/data.size.x),v=Mathf.Clamp01((p.z-t.z)/data.size.z);
                    float depth=t.y+data.GetInterpolatedHeight(u,v)-p.y;
                    var original=data.GetInterpolatedNormal(u,v);
                    float exposed=Mathf.InverseLerp(.03f,.8f,depth);
                    float soil=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.48f,.68f,original.y));
                    weights.Add(new Vector2(exposed*soil,exposed));
                }
                mesh.SetUVs(2,weights);
            }
            var groups=new SortedDictionary<(ItemId id,bool painted,bool deepRock),List<int>>();
            for(int i=0;i<triangles.Length;i+=3) {
                int a=triangles[i],b=triangles[i+1],c=triangles[i+2];
                Vector3 normal=normals.Length==vertices.Length?(normals[a]+normals[b]+normals[c]).normalized:
                    Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]).normalized;
                var local=(vertices[a]+vertices[b]+vertices[c])/3f;
                var world=local+offset;
                var id=near?PaintAtSurface(world,normal):ItemId.None;
                bool painted=id!=ItemId.None,deepRock=false;
                if(id==ItemId.None && data && terrain) {
                    var t=terrain.GetPosition();
                    float u=Mathf.Clamp01((world.x-t.x)/data.size.x);
                    float v=Mathf.Clamp01((world.z-t.z)/data.size.z);
                    float depth=t.y+data.GetInterpolatedHeight(u,v)-world.y;
                    var originalNormal=data.GetInterpolatedNormal(u,v);
                    float threshold=rockDepthThreshold>0f?rockDepthThreshold:5f;
                    // Classify by original terrain, never the newly cut face angle.
                    if(depth>=threshold || originalNormal.y<.58f) {id=ItemId.Stone;deepRock=depth>=threshold;}
                    else if(depth>.12f || Vector3.Dot(normal,originalNormal)<.85f) id=ItemId.Soil;
                }
                if(id!=ItemId.None && !InventoryRuntime.SharedMaterial(id))id=ItemId.None;
                var key=(id,painted,!blend && baseMaterial==transitionMaterial && deepRock);
                if(!groups.TryGetValue(key,out var list)){list=new List<int>();groups[key]=list;}
                list.Add(a);list.Add(b);list.Add(c);
            }
            if(groups.Count==0 || groups.Count==1 && groups.ContainsKey((ItemId.None,false,false)))return;
            var ids=new ItemId[groups.Count];var ends=new int[groups.Count];var materials=new Material[groups.Count];var natural=new bool[groups.Count];
            int submesh=0,end=0;
            mesh.subMeshCount=groups.Count;
            foreach(var group in groups) {
                ids[submesh]=group.Key.id;natural[submesh]=!group.Key.painted;
                materials[submesh]=group.Key.id==ItemId.None?baseMaterial:InventoryRuntime.SharedMaterial(group.Key.id);
                // Natural deep rock keeps the procedural geology. Inventory stone
                // intentionally uses an ore-disabled clone (including rebuilt blocks).
                if(natural[submesh] && group.Key.id==ItemId.Stone && baseMaterial &&
                    baseMaterial==pureRockMaterial)
                    materials[submesh]=baseMaterial;
                else if(group.Key.deepRock && pureRockMaterial)materials[submesh]=pureRockMaterial;
                mesh.SetTriangles(group.Value,submesh,false);end+=group.Value.Count/3;ends[submesh]=end;submesh++;
            }
            var renderMaterials=(Material[])materials.Clone();
            if(blend) {
                for(int i=0;i<ids.Length;i++)if(natural[i])renderMaterials[i]=baseMaterial;
            }
            renderer.sharedMaterials=renderMaterials;
            if(collision) {
                var marker=renderer.gameObject.AddComponent<DensityMaterialSurface>();
                marker.items=ids;marker.ends=ends;marker.materials=materials;marker.renderMaterials=renderMaterials;
                marker.painted=new bool[natural.Length];for(int i=0;i<natural.Length;i++)marker.painted[i]=!natural[i];
            }
        }
        static bool SolidAt(List<SurfacePoint> column, float y) {
            if (column == null) return false;
            float nearest = float.PositiveInfinity;
            bool solid = false;
            foreach (var point in column) {
                if (point.kind==SurfaceKind.WallCut || point.y < y || point.y >= nearest) continue;
                nearest = point.y;
                solid = point.kind == SurfaceKind.Top;
            }
            return solid;
        }
        static void CollectRemoved(HybridDensityPatchProbe w, List<SurfacePoint>[] before, int oldBase, Vector3 p, float radius, List<Vector3> result) {
            var origin = WorldCoordinates.DensityOrigin(w.activeKey);
            float extent = radius * 1.5f + 1f;
            float step = Mathf.Max(0.5f, radius / 6f);
            for (int x=4; x<20; x++) for (int z=4; z<20; z++) {
                float wx=(float)origin.x+x-4, wz=(float)origin.z+z-4;
                if (Mathf.Abs(wx-p.x)>extent || Mathf.Abs(wz-p.z)>extent) continue;
                int index=w.activeField.IDX(x,z);
                for(float y=p.y-extent+step*0.5f; y<p.y+extent; y+=step) {
                    if (SolidAt(before[index],y-oldBase) && !SolidAt(w.activeField.surfaceCache[index],y-w.activeBaseY))
                        result.Add(new Vector3(wx,y,wz));
                }
            }
        }
        Vector3 lastBuildBrush;
        float lastBuildExtent=3f;
        int safetyFrames;
        void LateUpdate()
        {
        using var startupPhase72=Unlimited.WorldStartupGate.Loading?Unlimited.StartupDiagnostics.Measure("HybridDensityPatchProbe.LateUpdate",false):default;

            if(worker || safetyFrames <= 0) return;
            safetyFrames--;
            LiftPlayerAboveBuild(lastBuildBrush);
        }
        void LiftPlayerAboveBuild(Vector3 brush)
        {
            var cam=FindPlayerCamera();
            if(!cam) return;
            var controller=cam.GetComponentInParent<CharacterController>();
            if(!controller || !controller.enabled) return;
            var bounds=controller.bounds;
            float feet=bounds.min.y;
            if(brush.y>bounds.max.y+0.35f || brush.y+lastBuildExtent+0.25f<feet-0.2f) return;
            float radius=Mathf.Max(bounds.extents.x,bounds.extents.z);
            var center=bounds.center;
            if(Mathf.Abs(center.x-brush.x)>lastBuildExtent+radius || Mathf.Abs(center.z-brush.z)>lastBuildExtent+radius) return;
            float highest=feet;
            // Sample the actual cooked collision surface, not the ideal sphere.
            for(int i=0;i<33;i++) {
                float angle=(i-1)*Mathf.PI/8f;
                float r=i==0?0f:radius*(i<=16?0.5f:1f);
                var sample=new Vector3(center.x+Mathf.Cos(angle)*r,brush.y+lastBuildExtent+0.5f,center.z+Mathf.Sin(angle)*r);
                foreach(var hit in Physics.RaycastAll(sample,Vector3.down,Mathf.Max(0.1f,sample.y-feet+0.2f),Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) {
                    if(hit.normal.y<=0.05f || hit.point.y>brush.y+lastBuildExtent+0.25f) continue;
                    foreach(var w in patches) if(w.patch && hit.collider.transform.IsChildOf(w.patch.transform)) {
                        highest=Mathf.Max(highest,hit.point.y); break;
                    }
                }
            }
            if(highest<=feet+0.01f) return;
            float lift=highest-feet+Mathf.Max(0.05f,controller.skinWidth);
            controller.enabled=false;
            controller.transform.position+=Vector3.up*lift;
            controller.enabled=true;
            var player=controller.GetComponent<global::PlayerController>();
            if(player) player.ResetVerticalVelocityAfterBuild();
            Physics.SyncTransforms();
            Debug.Log($"[HybridBuild] Player lifted {lift:F3} m above new collision surface");
        }
        void SealCubicField() {
            if(activeField==null) return;
            using var scope=Unlimited.DigTiming.Measure("cubicCommit");
            activeField.CommitCubicStorage(activeKey,activeBaseY,4);
            Unlimited.DigTiming.Count("cubicBlocks",activeField.StoredCubicBlocks);
        }
        static void TestCubicRuntimeStorage() {
            var go=new GameObject("Cubic runtime self test");
            try {
                var config=go.AddComponent<DensityWorldConfig>();
                config.width=24; config.depth=24; config.height=100081;
                var field=new DensitySurfaceField(config);
                var points=new List<SurfacePoint> {
                    new SurfacePoint { y=0,kind=SurfaceKind.Ceiling,realX=-12,realZ=-12 },
                    new SurfacePoint { y=15.75f,kind=SurfaceKind.Top,realX=-12,realZ=-12 },
                    new SurfacePoint { y=16,kind=SurfaceKind.WallCut,realX=-11.75f,realZ=-12 },
                    new SurfacePoint { y=16,kind=SurfaceKind.Ceiling,realX=-12,realZ=-12 },
                    new SurfacePoint { y=100063.5f,kind=SurfaceKind.Top,realX=-12,realZ=-12 }
                };
                field.surfaceCache[0]=new List<SurfacePoint>(points);
                field.surfaceCache[1]=new List<SurfacePoint>();
                field.surfaceCache[575]=new List<SurfacePoint>(points);
                var key=new WorldChunkKey(-2,0,3);
                field.CommitCubicStorage(key,-100064,4);
                if(field.HasOpenCubicView || field.StoredCubicBlocks!=6) throw new Exception("Sparse cube count");
                var c=field.surfaceCache;
                if(c[1]==null || c[1].Count!=0 || c[2]!=null || c[0].Count!=points.Count || c[575].Count!=points.Count) throw new Exception("Column presence");
                for(int j=0;j<points.Count;j++) {
                    if(!c[0][j].Equals(points[j]) || !c[575][j].Equals(points[j])) throw new Exception("Point roundtrip");
                }
                field.ReleaseCubicReadView();
                if(field.HasOpenCubicView) throw new Exception("Read view release");
                var original=field.SnapshotColumnReferences();
                var edited=field.CopyWritableColumn(0);
                edited.RemoveAt(1);
                if(original[0].Count!=5) throw new Exception("Snapshot mutation");
                field.CommitCubicStorage(key,-100064,4);
                if(field.surfaceCache[0].Count!=4 || !field.surfaceCache[0][1].Equals(points[2]) || field.surfaceCache[575].Count!=5) throw new Exception("Edit isolation");
                if(!ReferenceEquals(original[575],field.surfaceCache[575])) throw new Exception("Unchanged list copied");
                field.CommitCubicStorage(key,-100064,4); // no-op
                if(field.StoredCubicBlocks!=6) throw new Exception("Incremental cube count");
                // Roll back after a commit, exactly as the hybrid transaction does.
                var rollback=field.surfaceCache;
                Array.Copy(original,rollback,original.Length);
                field.CommitCubicStorage(key,-100064,4);
                if(field.StoredCubicBlocks!=6 || !ReferenceEquals(field.surfaceCache[0],original[0])) throw new Exception("Incremental rollback");
                field.CopyWritableColumn(0).Clear();
                field.CommitCubicStorage(key,-100064,4);
                if(field.StoredCubicBlocks!=3 || field.surfaceCache[0].Count!=0) throw new Exception("Empty cube removal");
                field.ReleaseCubicReadView();
                Debug.Log("[CaveDensityIncremental] PASS: reference snapshot, copy-on-write, untouched reuse, no-op, rollback and cube removal");
                Debug.Log("[CaveDensityCubicRuntime] PASS: sparse XYZ blocks, exact point order, null/empty, edit isolation and read release");
            } catch(Exception e) { Debug.LogError("[CaveDensityCubicRuntime] FAIL: "+e); }
            finally { Destroy(go); }
        }
        static void TestLocalBrushWindow() {
            var go=new GameObject("Local brush window self test");
            try {
                var cfg=go.AddComponent<DensityWorldConfig>();
                cfg.width=3; cfg.depth=3; cfg.height=12000; cfg.noDigBorderVoxels=0;
                for(int mode=0;mode<6;mode++) {
                    var full=new DensitySurfaceField(cfg); var local=new DensitySurfaceField(cfg);
                    for(int i=0;i<9;i++) {
                        var c=new List<SurfacePoint>();
                        for(int k=0;k<80;k++) {
                            float y=k*20f;
                            c.Add(new SurfacePoint{y=y,kind=SurfaceKind.Ceiling,realX=full.GridToWorldX(i/3),realZ=full.GridToWorldZ(i%3)});
                            c.Add(new SurfacePoint{y=y+12,kind=SurfaceKind.Top,realX=full.GridToWorldX(i/3),realZ=full.GridToWorldZ(i%3)});
                            c.Add(new SurfacePoint{y=y+16,kind=SurfaceKind.WallCut,realX=0.125f,realZ=0.25f});
                        }
                        full.surfaceCache[i]=new List<SurfacePoint>(c); local.surfaceCache[i]=c;
                    }
                    var a=new DensityDigOperation(full,cfg); var b=new DensityDigOperation(local,cfg,true);
                    var center=new Vector3(-0.5f,mode>=3?814:806,-0.5f);
                    var bounds=new Bounds(center,Vector3.one*6);
                    switch(mode) {
                        case 0: a.DigSphere(center,3); b.DigSphere(center,3); break;
                        case 1: a.DigBox(bounds,1); b.DigBox(bounds,1); break;
                        case 2: a.DigBox(bounds); b.DigBox(bounds); break;
                        case 3: a.BuildSphere(center,3); b.BuildSphere(center,3); break;
                        case 4: a.BuildBox(bounds,1); b.BuildBox(bounds,1); break;
                        case 5: a.BuildBox(bounds); b.BuildBox(bounds); break;
                    }
                    for(int i=0;i<9;i++) {
                        var aa=DensitySolidIntervals.ColumnToIntervals(full.surfaceCache[i]);
                        var bb=DensitySolidIntervals.ColumnToIntervals(local.surfaceCache[i]);
                        if(DensitySolidIntervals.IntervalsDiffer(aa,bb)) throw new Exception("Solid intervals differ, mode "+mode);
                        if(!local.surfaceCache[i].Exists(q=>q.kind==SurfaceKind.WallCut && q.y==16)) throw new Exception("Remote wall removed");
                        var c=local.surfaceCache[i];
                        for(int j=1;j<c.Count;j++) if(c[j].y<c[j-1].y) throw new Exception("Column order changed");
                    }
                }
                var deep=new DensitySurfaceField(cfg);
                deep.surfaceCache[4]=new List<SurfacePoint>{new SurfacePoint{y=0,kind=SurfaceKind.Ceiling},new SurfacePoint{y=11999,kind=SurfaceKind.Top}};
                new DensityDigOperation(deep,cfg,true).DigBox(new Bounds(new Vector3(-.5f,6000,-.5f),Vector3.one*4));
                var spans=DensitySolidIntervals.ColumnToIntervals(deep.surfaceCache[4]);
                if(spans.Count!=2 || spans[0].bottom!=0 || spans[0].top!=5998 || spans[1].bottom!=6002 || spans[1].top!=11999) throw new Exception("Long solid span lost");
                var original=deep.surfaceCache[4];
                using(var w=deep.OpenBrushColumn(4,5999,6001,cfg,true)) { deep.surfaceCache[4].Clear(); }
                if(!ReferenceEquals(original,deep.surfaceCache[4])) throw new Exception("Window rollback failed");
                Debug.Log("[CaveDensityLocalBrush] PASS: six edit modes, distant walls, long solid interval and rollback");
            } catch(Exception e) { Debug.LogError("[CaveDensityLocalBrush] FAIL: "+e); }
            finally { Destroy(go); }
        }
        static void TestGridDensity() {
            if(!GridLootEligible(true,false,0) || GridLootEligible(true,true,0) ||
                GridLootEligible(false,false,0) || GridLootEligible(true,false,1))
                throw new Exception("Grid loot: ray hit, empty marker, no duplicate");
            var go = new GameObject("Grid density self-test");
            try {
                var cfg=go.AddComponent<DensityWorldConfig>();
                cfg.width=8; cfg.depth=8; cfg.height=32; cfg.noDigBorderVoxels=0;
                var field=new DensitySurfaceField(cfg);
                var center=new Vector3(0,8,0);
                var box=new Bounds(center,Vector3.one);
                var op=new DensityDigOperation(field,cfg,true);
                var built=op.BuildBox(box);
                if(built.TouchedColumns.Count!=1) throw new Exception("Grid build must touch exactly one column");
                field.MarkGridSample(4,8,4,true);
                using (var pipeline = new DensityMeshPipeline(field)) {
                    var mesh = pipeline.BuildChunkMesh(2,6,2,6,10,6);
                    try {
                        if (!mesh || mesh.vertexCount!=8 || mesh.GetIndexCount(0)!=36) throw new Exception("Grid cube mesh topology");
                        foreach(var v in mesh.vertices)
                            if(Mathf.Abs(Mathf.Abs(v.x)-0.5f)>0.001f || Mathf.Abs(Mathf.Abs(v.y-8f)-0.5f)>0.001f || Mathf.Abs(Mathf.Abs(v.z)-0.5f)>0.001f)
                                throw new Exception("Grid vertex not on lattice: "+v);
                    } finally { if(mesh) Destroy(mesh); }
                }
                var restored=new DensitySurfaceField(cfg);
                restored.RestoreSharpCells(field.CopySharpCells(),1);
                if(!restored.GridSamples.TryGetValue(new Vector3Int(4,9,4),out bool solid) || !solid) throw new Exception("Grid snapshot/shift");
                var dug=op.DigBox(box);
                if(dug.TouchedColumns.Count!=1) throw new Exception("Grid dig must touch exactly one column");
                field.MarkGridSample(4,8,4,false);
                if(field.GridSamples[new Vector3Int(4,8,4)]) throw new Exception("Grid removal sign");
                field.MarkBrushCells(dug,false);
                if(field.GridSamples.Count!=0) throw new Exception("Freeform must release grid sample");
            } finally { Destroy(go); }
        }
        void EnsureVerticalRange(float worldY, float extent)
        {
            int bottom=Mathf.Min(activeBaseY, Mathf.FloorToInt((worldY-Mathf.Max(48f,extent+48f))/16f)*16);
            int top=Mathf.Max(activeTopY, Mathf.CeilToInt((worldY+Mathf.Max(48f,extent+48f))/16f)*16);
            if(bottom==activeBaseY && top==activeTopY) return;
            int shift=activeBaseY-bottom;
            var old=activeField;
            activeConfig.height=top-bottom+1;
            var next=new DensitySurfaceField(activeConfig);
            for(int i=0;i<old.surfaceCache.Length;i++) {
                var column=old.surfaceCache[i];
                if(column==null) continue;
                var copy=new List<SurfacePoint>(column.Count+2);
                if(shift>0 && (column.Count==0 || column[0].kind!=SurfaceKind.Ceiling || column[0].y!=0f)) {
                    float wx=old.GridToWorldX(i/old.D), wz=old.GridToWorldZ(i%old.D);
                    copy.Add(new SurfacePoint{y=0,kind=SurfaceKind.Ceiling,realX=wx,realZ=wz});
                    copy.Add(new SurfacePoint{y=shift,kind=SurfaceKind.Top,realX=wx,realZ=wz});
                }
                foreach(var point in column) {
                    var q=point;
                    // Extend the original solid substrate downward, not an artificial cavity.
                    if(!(q.kind==SurfaceKind.Ceiling && q.y==0f)) q.y+=shift;
                    copy.Add(q);
                }
                next.surfaceCache[i]=copy;
            }
            next.RestoreSharpCells(old.CopySharpCells(),shift);
            activeField=next; activeBaseY=bottom; activeTopY=top;
            Debug.Log($"[HybridDensity] Vertical range expanded: {bottom} .. {top} m");
        }
        bool ApplyStrike(Vector3 p, bool build, DensityBrushShape shape, Vector2 size, bool prepare=true) {
            var center=patch.transform.position;
            if(Mathf.Abs(p.x-center.x)>12+size.x || Mathf.Abs(p.z-center.z)>12+size.x) return false;
            if(prepare) PrepareLocalDensity(p,size.x*(shape==DensityBrushShape.Hemisphere?1.5f:1f));
            var local=p-new Vector3(center.x,activeBaseY,center.z);
            var operation=new DensityDigOperation(activeField,activeConfig,true);
            DensityDigResult result;
            if(shape==DensityBrushShape.SmoothCube || shape==DensityBrushShape.SharpCube) {
                var box=new Bounds(local,Vector3.one*(size.x*2f));
                float rounding=shape==DensityBrushShape.SmoothCube?size.y:0f;
                result=build?operation.BuildBox(box,rounding):operation.DigBox(box,rounding);
            } else {
                if(shape==DensityBrushShape.Hemisphere) local.y+=build?-size.x*0.5f:size.x*0.5f;
                result=build?operation.BuildSphere(local,size.x):operation.DigSphere(local,size.x);
            }
            if(shape==DensityBrushShape.SharpCube && size.y<0f) {
                // Record this sample even if the column interval was already empty/solid:
                // cave wall cuts can otherwise override the sign in the density sampler.
                activeField.MarkGridSample(activeField.WorldToGridX(local.x),Mathf.RoundToInt(local.y),activeField.WorldToGridZ(local.z),build);
            } else activeField.MarkBrushCells(result,shape==DensityBrushShape.SharpCube);
            return result.Changed;
        }
        static Vector3 WorldFocus(Camera cam)
        {
            var player=cam?cam.GetComponentInParent<global::PlayerController>():null;
            return player?player.transform.position:cam?cam.transform.position:Vector3.zero;
        }
        static Camera FindPlayerCamera()
        {
            foreach (var player in UnityEngine.Object.FindObjectsByType<global::PlayerController>())
            {
                if (!player.isActiveAndEnabled) continue;
                foreach (var camera in player.GetComponentsInChildren<Camera>())
                    if (camera.isActiveAndEnabled) return camera;
            }
            if (Camera.main && Camera.main.isActiveAndEnabled) return Camera.main;
            foreach (var camera in Camera.allCameras)
                if (camera.isActiveAndEnabled && camera.cameraType == CameraType.Game) return camera;
            return null;
        }
        void Restore()
        {
            UnregisterSectionIndex();
            UnregisterColumn();
            if(original!=null && data && data.holesResolution==holeResolution) { data.SetHoles(hx,hz,original); if(terrain && terrain.terrainData==data) terrain.Flush(); }
            original=null; preparedHoles=null;
            
            if(lease!=null) {
                if(--lease.count==0) {
                    if(terrain) {
                        terrain.heightmapPixelError=lease.pixelError; terrain.heightmapMaximumLOD=lease.maximumLOD;
                        if(lease.data) lease.data.enableHolesTextureCompression=lease.holesCompression;
                        if(terrain.materialTemplate==lease.material) terrain.materialTemplate=lease.original;
                    }
                    if(!ReferenceEquals(terrain,null) && leases.TryGetValue(terrain,out var registered) && registered==lease) leases.Remove(terrain);
                    if(lease.material) {
                        foreach(var tile in Terrain.activeTerrains)
                            if(tile && tile.materialTemplate==lease.material)tile.materialTemplate=lease.original;
                        Destroy(lease.material);
                    }
                } else if(terrain && data && terrain.terrainData==data) {
                    terrain.Flush(); BindHoleMaterial(terrain,lease);
                }
                lease=null;
            } else if(testTerrainMaterial) Destroy(testTerrainMaterial);
            testTerrainMaterial=null; originalTerrainMaterial=null;
            if(patch) { patch.SetActive(false); Destroy(patch); }
            patch=null;
            foreach(var m in meshes) if(m) Destroy(m);
            meshes.Clear();
            if(material) Destroy(material); material=null;
            rockDepthHeights=null;
            if(transitionMaterial) Destroy(transitionMaterial); transitionMaterial=null; pureRockMaterial=null;
            importedBands.Clear(); meshBands.Clear(); appliedRouteSeeds.Clear(); boundaryBuildMasks.Clear();publishedGeometryBands.Clear();
            terrain=null; data=null; activeField=null; activeConfig=null; digCount=0;
        }
        void OnDisable() {
            if(worker) {
                if(owner && owner.dirtyPatches.Contains(this)) owner.CachePatch(this);
                Restore();
            } else { CancelMining(); BrushPreview.Hide(); GridBrushPreview.Hide(); ShutdownSave(); ClearPatches(); }
        }
        static List<Vector3> Clip(List<Vector3> input,int axis,float bound,bool greater)
        {
            var output=new List<Vector3>();
            if(input.Count==0) return output;
            Vector3 a=input[input.Count-1];
            foreach(var b in input) {
                bool ia=greater?a[axis]>=bound:a[axis]<=bound;
                bool ib=greater?b[axis]>=bound:b[axis]<=bound;
                if(ia!=ib) { var v=Vector3.LerpUnclamped(a,b,(bound-a[axis])/(b[axis]-a[axis])); v[axis]=bound; output.Add(v); }
                if(ib) output.Add(b);
                a=b;
            }
            return output;
        }
        string seamStatus = "";
        float seamStatusUntil;
        internal void DrawGui68() {
            if(worker) return;
            if(!Application.isMobilePlatform && global::MobileTouchControls.Active==null && !Unlimited.RuntimePerformance.IsOpen) {
                GridBrush.Enabled = GUI.Toggle(GridBrush.DesktopRect,GridBrush.Enabled,"Grid (G)");
            }
            if(string.IsNullOrEmpty(seamStatus) || Time.unscaledTime > seamStatusUntil) return;
            GUI.Box(new Rect(10, 10, Mathf.Min(Screen.width-20, 850), 65), seamStatus);
        }
        void ReportSeam() {
            var path = Path.Combine(Application.isMobilePlatform ? Application.persistentDataPath : Path.GetDirectoryName(Application.dataPath), "UnlimitedSeams.txt");
            var log = new System.Text.StringBuilder();
            try {
                log.AppendLine("=== " + DateTime.Now.ToString("O") + " ===");
                var cam = FindPlayerCamera();
                if(!cam) throw new Exception("No player camera");
                var ray = new Ray(cam.transform.position, cam.transform.forward);
                log.AppendLine("Platform="+Application.platform+" editor="+Application.isEditor+" Unity="+Application.unityVersion+" GPU="+SystemInfo.graphicsDeviceName+" API="+SystemInfo.graphicsDeviceType+" quality="+QualitySettings.names[QualitySettings.GetQualityLevel()]+" pipeline="+UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline+" resolution="+Screen.width+"x"+Screen.height);
                log.AppendLine("Camera: " + ray.origin.ToString("F5") + " direction: " + ray.direction.ToString("F5"));
                HybridDensityPatchProbe best = null;
                Vector3 aimPoint = Vector3.zero;
                float bestScore = float.PositiveInfinity;
                foreach(var w in patches) {
                    if(!w || !w.patch || !w.terrain || w.original == null) continue;
                    var p=w.terrain.GetPosition(); var d=w.data;
                    float dx=d.size.x/w.holeResolution, dz=d.size.z/w.holeResolution;
                    float x0=p.x+w.hx*dx, x1=x0+w.original.GetLength(1)*dx;
                    float z0=p.z+w.hz*dz, z1=z0+w.original.GetLength(0)*dz;
                    for(int i=0;i<=32;i++) for(int side=0;side<4;side++) {
                        float f=i/32f;
                        float x=side<2 ? (side==0?x0:x1) : Mathf.Lerp(x0,x1,f);
                        float z=side>=2 ? (side==2?z0:z1) : Mathf.Lerp(z0,z1,f);
                        var q=new Vector3(x,w.terrain.SampleHeight(new Vector3(x,0,z))+p.y,z);
                        float t=Vector3.Dot(q-ray.origin,ray.direction);
                        if(t<0 || t>40) continue;
                        float score=Vector3.Distance(q,ray.GetPoint(t))+t*0.005f;
                        if(score<bestScore) { bestScore=score; best=w; aimPoint=q; }
                    }
                }
                if(best == null || bestScore>2f) throw new Exception("No seam near aim within 40 m; move closer and aim at seam");
                var terrain=best.terrain; var data=best.data; var pos=terrain.GetPosition();
                float sx=data.size.x/best.holeResolution, sz=data.size.z/best.holeResolution;
                int width=best.original.GetLength(1), height=best.original.GetLength(0);
                float minX=pos.x+best.hx*sx,maxX=minX+width*sx,minZ=pos.z+best.hz*sz,maxZ=minZ+height*sz;
                log.AppendLine($"Terrain={terrain.name} origin={pos.ToString("F5")} heightResolution={data.heightmapResolution} holesResolution={data.holesResolution} pixelError={terrain.heightmapPixelError} maximumLOD={terrain.heightmapMaximumLOD}");
                log.AppendLine($"Hole bounds X={minX:F5}..{maxX:F5} Z={minZ:F5}..{maxZ:F5}");
                var holes=data.GetHoles(best.hx,best.hz,width,height);
                for(int z=0;z<height;z++) { for(int x=0;x<width;x++) log.Append(holes[z,x]?'1':'0'); log.AppendLine(); }
                log.AppendLine("Terrain material="+terrain.materialTemplate.shader.name+" keywords="+string.Join(",",terrain.materialTemplate.shaderKeywords)+" holesCompression="+data.enableHolesTextureCompression+" instanced="+terrain.drawInstanced);
                var ht=terrain.materialTemplate.GetTexture("_HybridHoleTexture");
                log.AppendLine("Hole texture="+(ht?ht.width+"x"+ht.height+" format="+ht.graphicsFormat+" filter="+ht.filterMode+" sameTexture="+(ht==data.holesTexture):"NULL"));
                foreach(var wp in patches) {
                    if(!wp || !wp.patch || !wp.terrain || wp.original==null) continue;
                    if(Vector3.Distance(wp.patch.transform.position,aimPoint)>45f) continue;
                    var mask=wp.data.GetHoles(wp.hx,wp.hz,wp.original.GetLength(1),wp.original.GetLength(0));
                    using(var stream=new MemoryStream()) using(var bw=new BinaryWriter(stream)) {
                        foreach(bool bit in mask) bw.Write(bit);
                        log.AppendLine("MASK "+wp.patch.transform.position.ToString("F5")+" "+HashBytes(stream.ToArray()));
                    }
                    foreach(var mf in wp.patch.GetComponentsInChildren<MeshFilter>()) {
                        if(!mf.sharedMesh) continue;
                        var m=mf.sharedMesh; var renderer=mf.GetComponent<Renderer>();
                        using(var stream=new MemoryStream()) using(var bw=new BinaryWriter(stream)) {
                            foreach(var v in m.vertices) {var q=mf.transform.TransformPoint(v); bw.Write(q.x);bw.Write(q.y);bw.Write(q.z);}
                            log.AppendLine("VERTICES "+wp.patch.transform.position.ToString("F5")+" "+mf.name+" count="+m.vertexCount+" SHA256="+HashBytes(stream.ToArray()));
                        }
                        using(var stream=new MemoryStream()) using(var bw=new BinaryWriter(stream)) {
                            foreach(int i in m.triangles) bw.Write(i);
                            log.AppendLine("INDICES "+wp.patch.transform.position.ToString("F5")+" "+mf.name+" SHA256="+HashBytes(stream.ToArray()));
                        }
                        if(renderer) log.AppendLine("RENDERER "+mf.name+" enabled="+renderer.enabled+" forceOff="+renderer.forceRenderingOff+" shader="+(renderer.sharedMaterial?renderer.sharedMaterial.shader.name:"NULL"));
                    }
                }
                int count=0;
                foreach(var mf in best.patch.GetComponentsInChildren<MeshFilter>()) {
                    if(!mf.sharedMesh) continue;
                    log.AppendLine("Mesh: "+mf.name);
                    foreach(var v in mf.sharedMesh.vertices) {
                        var q=mf.transform.TransformPoint(v);
                        float edge=Mathf.Min(Mathf.Abs(q.x-minX),Mathf.Abs(q.x-maxX),Mathf.Abs(q.z-minZ),Mathf.Abs(q.z-maxZ));
                        if(edge>0.15f) continue;
                        float y=terrain.SampleHeight(q)+pos.y;
                        log.AppendLine($"vertex={q.ToString("F6")} edgeDistance_mm={edge*1000:F3} heightDelta_mm={(q.y-y)*1000:F3}"); count++;
                    }
                }
                log.AppendLine("=== Actual triangle coverage around aim ===");
                log.AppendLine("Aim point: "+aimPoint.ToString("F6"));
                var filters = new List<MeshFilter>();
                foreach(var workerPatch in patches) {
                    if(!workerPatch || !workerPatch.patch) continue;
                    if(Vector3.Distance(workerPatch.patch.transform.position,aimPoint)>45f) continue;
                    filters.AddRange(workerPatch.patch.GetComponentsInChildren<MeshFilter>());
                }
                var tris = new List<(Vector3 a, Vector3 b, Vector3 c, bool closure)>();
                foreach(var mf in filters) {
                    if(!mf.sharedMesh) continue;
                    var vv=mf.sharedMesh.vertices; var ii=mf.sharedMesh.triangles;
                    for(int i=0;i<ii.Length;i+=3) {
                        var a=mf.transform.TransformPoint(vv[ii[i]]); var b=mf.transform.TransformPoint(vv[ii[i+1]]); var c=mf.transform.TransformPoint(vv[ii[i+2]]);
                        if(Mathf.Min(a.x,b.x,c.x)>aimPoint.x+2 || Mathf.Max(a.x,b.x,c.x)<aimPoint.x-2 || Mathf.Min(a.z,b.z,c.z)>aimPoint.z+2 || Mathf.Max(a.z,b.z,c.z)<aimPoint.z-2) continue;
                        tris.Add((a,b,c,mf.name=="Visual seam closure"));
                    }
                }
                var terrains=Terrain.activeTerrains;
                int missing=0, tested=0;
                for(int iz=-40;iz<=40;iz++) for(int ix=-40;ix<=40;ix++) {
                    float x=aimPoint.x+ix*0.025f,z=aimPoint.z+iz*0.025f;
                    bool solid=false, known=false; float ty=float.NaN;
                    foreach(var tile in terrains) {
                        var tp=tile.GetPosition(); var td=tile.terrainData;
                        float u=(x-tp.x)/td.size.x,v=(z-tp.z)/td.size.z;
                        if(u<0||u>=1||v<0||v>=1) continue;
                        known=true; solid=!td.IsHole(Mathf.FloorToInt(u*td.holesResolution),Mathf.FloorToInt(v*td.holesResolution));
                        ty=tile.SampleHeight(new Vector3(x,0,z))+tp.y; break;
                    }
                    float dy=float.NegativeInfinity,cy=float.NegativeInfinity;
                    foreach(var tr in tris) {
                        var a=tr.a; var b=tr.b; var c=tr.c;
                        float det=(b.z-c.z)*(a.x-c.x)+(c.x-b.x)*(a.z-c.z);
                        if(Mathf.Abs(det)<1e-10f) continue;
                        float u=((b.z-c.z)*(x-c.x)+(c.x-b.x)*(z-c.z))/det;
                        float v=((c.z-a.z)*(x-c.x)+(a.x-c.x)*(z-c.z))/det;
                        if(u< -0.00001f||v< -0.00001f||u+v>1.00001f) continue;
                        float y=u*a.y+v*b.y+(1-u-v)*c.y;
                        if(tr.closure) cy=Mathf.Max(cy,y); else dy=Mathf.Max(dy,y);
                    }
                    if(!known) continue;
                    tested++;
                    bool gap=!solid && float.IsNegativeInfinity(dy) && float.IsNegativeInfinity(cy);
                    if(gap) missing++;
                    log.AppendLine($"sample X={x:F5} Z={z:F5} terrainSolid={solid} terrainY={ty:F5} densityY={dy:F5} closureY={cy:F5} uncovered={gap}");
                }
                log.AppendLine($"Coverage summary: tested={tested} uncovered={missing} triangles={tris.Count}; CPU projected mesh coverage, not shader clipping or GPU rasterization");
                log.AppendLine("Boundary candidates: "+count+"; CPU heightfield reference, not rendered GPU LOD");
                seamStatus="Seam report saved: "+path;
            } catch(Exception e) { log.AppendLine("ERROR: "+e); seamStatus="Seam report error: "+e.Message; }
            try { File.AppendAllText(path,log.ToString()+Environment.NewLine); }
            catch(Exception e) { seamStatus="Cannot write seam report: "+e.Message; }
            seamStatusUntil=Time.unscaledTime+12f;
            Debug.Log(seamStatus);
        }
        static string HashBytes(byte[] bytes) { using(var sha=System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", ""); }
        internal static void InspectSeams(System.Text.StringBuilder log) {
            foreach(var w in FindObjectsByType<HybridDensityPatchProbe>()) if(!w.worker && !w.shuttingDown) { w.ReportSeam(); return; }
            throw new InvalidOperationException("No active hybrid world controller");
        }
        internal static void DensityRenderers(List<Renderer> result) { foreach(var w in FindObjectsByType<HybridDensityPatchProbe>())if(w.worker&&w.patch)result.AddRange(w.patch.GetComponentsInChildren<Renderer>()); }
        readonly Dictionary<Mesh,int> boundaryBuildMasks=new();
        readonly HashSet<int> publishedGeometryBands=new();
        float nextGeometryAudit,nextSectionRepair;
        int geometryAuditCursor;
        static bool EntireColumnIsHole(bool[,] mask)
        {
            if(mask==null||mask.Length==0)return false;
            foreach(bool solid in mask)if(solid)return false;
            return true;
        }
        static void RepairOrphanTerrainColumn(Terrain tile,int x,int z,bool[,] holes)
        {
            if(!tile||!tile.terrainData||!EntireColumnIsHole(holes))return;
            for(int a=0;a<holes.GetLength(0);a++)for(int b=0;b<holes.GetLength(1);b++)holes[a,b]=true;
            tile.terrainData.SetHoles(x,z,holes);tile.Flush();
            if(leases.TryGetValue(tile,out var l))BindHoleMaterial(tile,l);
            Unlimited.DigTiming.Count("geometry.orphanHoleRecovered",1);
            Debug.Log("[CaveGeometry] Restored ownerless 16m terrain mask at "+tile.GetPosition()+" local "+x+","+z);
        }
        int BoundaryMask(double3 o)
        {
            int mask=0;
            if(HasDensityNeighbour(o+new double3(-16,0,0)))mask|=1;
            if(HasDensityNeighbour(o+new double3(16,0,0)))mask|=2;
            if(HasDensityNeighbour(o+new double3(0,0,-16)))mask|=4;
            if(HasDensityNeighbour(o+new double3(0,0,16)))mask|=8;
            return mask;
        }
        // Rebuild just the stale surface section from its existing density.
        // No brush, new void, new strike, loot or save mutation is involved.
        bool RepairSurfaceSection(int worldY,Transform oldSection)
            =>RepairSurfaceSection(worldY,oldSection,false,out _);

        bool RepairSurfaceSection(int worldY,Transform oldSection,bool verifyMissing,out MissingBandVerdict verdict)
        {
            verdict=MissingBandVerdict.Failed;
            if(!patch||activeField==null)return false;
            var staged=new GameObject("Density boundary repair");
            staged.SetActive(false);staged.transform.SetParent(transform,false);
            staged.transform.position=patch.transform.position;
            var output=new List<Mesh>();
            bool wasOpen=activeField.HasOpenCubicView;
            try
            {
                MissingBandVerdict observed=MissingBandVerdict.Failed;
                BuildGeometry(activeField,activeKey,activeBaseY,activeTopY,staged,output,y=>y==worldY,true,
                    verifyMissing,verifyMissing?(Action<MissingBandVerdict>)(v=>observed=v):null);
                if(staged.transform.childCount==0){
                    verdict=observed; // a verified empty band is not a failed job
                    return false; // preserve last usable section, if any
                }
                var oldMeshes=new List<Mesh>();
                if(oldSection)foreach(var f in oldSection.GetComponentsInChildren<MeshFilter>(true))
                    if(f.sharedMesh)oldMeshes.Add(f.sharedMesh);
                if(oldSection){oldSection.gameObject.SetActive(false);oldSection.SetParent(staged.transform.parent,true);}
                while(staged.transform.childCount>0)staged.transform.GetChild(0).SetParent(patch.transform,true);
                foreach(var m in oldMeshes){meshes.Remove(m);boundaryBuildMasks.Remove(m);Destroy(m);}
                if(oldSection)Destroy(oldSection.gameObject);
                meshes.AddRange(output);output.Clear();RefreshSectionIndex();
                Physics.SyncTransforms();
                Unlimited.DigTiming.Count("geometry.seamRecovered",1);
                verdict=MissingBandVerdict.Recovered;
                return true;
            }
            catch(Exception e){Debug.LogWarning("[CaveGeometry] Boundary repair retry: "+e.Message);return false;}
            finally
            {
                if(!wasOpen)activeField.ReleaseCubicReadView();
                foreach(var m in output)if(m){boundaryBuildMasks.Remove(m);Destroy(m);}
                Destroy(staged);
            }
        }
        void AuditNearbyGeometry()
        {
            if(worker||shuttingDown||!startupIndexReady||Time.unscaledTime<nextGeometryAudit)return;
            nextGeometryAudit=Time.unscaledTime+.2f;
            var cam=FindPlayerCamera();if(!cam)return;
            var focus=WorldFocus(cam);
            var center=new Vector2Int(Mathf.FloorToInt(focus.x/16f)*16,Mathf.FloorToInt(focus.z/16f)*16);
            // Scan a small rolling neighbourhood, not the whole infinite world.
            // Terrain holes in this project are allocated in full 16m columns.
            // Leave every partial/non-grid terrain hole alone.
            var terrains=Terrain.activeTerrains;
            for(int i=0;i<4;i++)
            {
                int n=geometryAuditCursor++%25;
                if(geometryAuditCursor>=25)geometryAuditCursor=0;
                var address=center+new Vector2Int((n%5-2)*16,(n/5-2)*16);
                // Even an invalid owner must be retired by the ordinary
                // transaction first; never overwrite its terrain here.
                if(columnOwners.ContainsKey(new WorldChunkKey(address.x/16,0,address.y/16)))continue;
                foreach(var t in terrains)
                {
                    if(!TryHoleBounds(t,address.x,address.y,out int x,out int z,out int width,out int height))continue;
                    if(!t.terrainData.IsHole(x,z))break;
                    var hole=t.terrainData.GetHoles(x,z,width,height);
                    if(EntireColumnIsHole(hole))RepairOrphanTerrainColumn(t,x,z,hole);
                    break;
                }
            }
            // Do not touch a live root while a route/save is preparing a
            // replacement for it, nor steal the entrance generation budget.
            if(routeWork!=null||restoreWork70!=null)return;
            foreach(var w in patches)
            {
                if(!w||!w.patch||!w.ValidTileLease()||w.activeField==null||Time.unscaledTime<w.nextSectionRepair)continue;
                var o=WorldCoordinates.DensityOrigin(w.activeKey);
                if(RestoreColumnDistance79((int)o.x,(int)o.z,focus)>40f*40f)continue;
                int mask=w.BoundaryMask(o);
                // If a previously published section disappeared entirely,
                // rebuild it from the saved/live density, not from a new dig.
                foreach(int y in w.publishedGeometryBands)
                {
                    var key=SectionKey(w.activeKey,y);
                    if(w.TryGetDensitySection(key,out _))continue;
                    if(w.MissingBandVerifiedEmpty(y))continue;
                    Transform child=w.patch.transform.Find("Density section "+(y-w.activeBaseY));
                    if(!w.RepairSurfaceSection(y,child))w.nextSectionRepair=Time.unscaledTime+1f;return;
                }
                foreach(Transform child in w.patch.transform)
                {
                    const string prefix="Density section ";
                    if(!child.name.StartsWith(prefix)||!int.TryParse(child.name.Substring(prefix.Length),out int y))continue;
                    var f=child.GetComponent<MeshFilter>();var r=child.GetComponent<MeshRenderer>();var c=child.GetComponent<MeshCollider>();
                    int worldY=w.activeBaseY+y;
                    if(f&&f.sharedMesh&&r&&c)
                    {
                        if(!r.enabled||!c.enabled||c.sharedMesh!=f.sharedMesh)
                        {
                            r.enabled=true;c.sharedMesh=f.sharedMesh;c.enabled=true;w.RefreshSectionIndex();
                            Physics.SyncTransforms();return;
                        }
                        bool surface=SectionIntersects(worldY,w.surfaceMinY-2f,w.surfaceMaxY+2f);
                        if(!surface||!w.boundaryBuildMasks.TryGetValue(f.sharedMesh,out int built)||built==mask)continue;
                    }
                    if(w.MissingBandVerifiedEmpty(worldY)&&(!f||!f.sharedMesh||f.sharedMesh.vertexCount<3))continue;
                    if(!w.RepairSurfaceSection(worldY,child))w.nextSectionRepair=Time.unscaledTime+1f;return;
                }
            }
        }
        bool HasDensityNeighbour(double3 origin) {
            if(!owner)return false;
            if(owner.FindPatch(origin))return true;
            return stagedNeighbours!=null && stagedNeighbours.Contains(new Vector2Int((int)origin.x,(int)origin.z));
        }
        Mesh ClipAndStitch(Mesh source,double3 origin,int baseY,out Mesh seam,out Material sectionMaterial,out Material seamMaterial)
        {
            seam=null; sectionMaterial=material; seamMaterial=material;
            var vertices=new List<Vector3>(); var triangles=new List<int>();
            var map=new Dictionary<Vector3,int>();
            var sv=new List<Vector3>(); var sn=new List<Vector3>(); var st=new List<int>();
            var input=source.vertices; var indices=source.triangles;
            var pos=terrain.GetPosition();
            float dx=data.size.x/holeResolution, dz=data.size.z/holeResolution;
            int w=WorldCoordinates.DensitySize*(holeResolution/WorldCoordinates.TileSize), h=w;
            // Use the same heightmap lattice as the actual Terrain hole, in mesh-local space.
            float minX=-WorldCoordinates.DensitySize*0.5f;
            float maxX=WorldCoordinates.DensitySize*0.5f;
            float minZ=minX;
            float maxZ=maxX;
            bool On(float x,float b) => Mathf.Abs(x-b)<0.00001f;
            // Terrain stitching belongs exclusively to the exposed heightfield surface.
            // Cave floors and ceilings must retain their original vertical coordinates.
            bool NearTerrainSurface(Vector3 q) {
                float wy=baseY+q.y;
                if(rockDepthHeights!=null && (wy<rockDepthMin-1.5f || wy>rockDepthMax+1.5f)) return false;
                float u=Mathf.Clamp01((float)((origin.x+8+q.x-pos.x)/data.size.x));
                float v=Mathf.Clamp01((float)((origin.z+8+q.z-pos.z)/data.size.z));
                float ground=data.GetInterpolatedHeight(u,v)+pos.y-baseY;
                return Mathf.Abs(q.y-ground)<=1.5f;
            }
            Vector3 Ground(Vector3 q) {
                if(!NearTerrainSurface(q)) return q;
                bool vertical=On(q.x,minX)||On(q.x,maxX);
                bool horizontal=On(q.z,minZ)||On(q.z,maxZ);
                if(!vertical&&!horizontal)return q;
                if(owner) {
                    if(vertical && HasDensityNeighbour(origin+new double3(q.x<0?-16:16,0,0))) vertical=false;
                    if(horizontal && HasDensityNeighbour(origin+new double3(0,0,q.z<0?-16:16))) horizontal=false;
                    if(!vertical && !horizontal) return q;
                }
                if(vertical) {
                    q.x=q.x<0?minX:maxX;
                    int x=hx+(q.x<0?0:w);
                    float g=Mathf.Clamp((q.z-minZ)/dz,0,h);
                    int k=Mathf.Min(Mathf.FloorToInt(g),h-1);
                    q.y=Mathf.Lerp(data.GetHeight(x,hz+k),data.GetHeight(x,hz+k+1),g-k)+pos.y-baseY;
                } else {
                    q.z=q.z<0?minZ:maxZ;
                    int z=hz+(q.z<0?0:h);
                    float g=Mathf.Clamp((q.x-minX)/dx,0,w);
                    int k=Mathf.Min(Mathf.FloorToInt(g),w-1);
                    q.y=Mathf.Lerp(data.GetHeight(hx+k,z),data.GetHeight(hx+k+1,z),g-k)+pos.y-baseY;
                }
                return q;
            }
            int Index(Vector3 q) {
                if(!map.TryGetValue(q,out int i)){i=vertices.Count;map.Add(q,i);vertices.Add(q);}return i;
            }
            void Tri(Vector3 a,Vector3 b,Vector3 c) {
                if(Vector3.Cross(b-a,c-a).sqrMagnitude<1e-12f)return;
                triangles.Add(Index(a));triangles.Add(Index(b));triangles.Add(Index(c));
            }
            // A triangle strictly within the hole cannot be changed by any
            // clipping plane, terrain-edge snap or seam strip. Preserve order,
            // shared vertex indexing and degeneracy filtering via Tri().
            bool StrictInterior(Vector3 q) =>
                q.x>minX+0.00002f && q.x<maxX-0.00002f &&
                q.z>minZ+0.00002f && q.z<maxZ-0.00002f;
            int fastInside=0,fastOutside=0,boundaryWork=0;
            for(int i=0;i<indices.Length;i+=3) {
                var va=input[indices[i]];var vb=input[indices[i+1]];var vc=input[indices[i+2]];
                if(StrictInterior(va)&&StrictInterior(vb)&&StrictInterior(vc)) {
                    Tri(va,vb,vc);fastInside++;continue;
                }
                if((va.x<minX&&vb.x<minX&&vc.x<minX)||(va.x>maxX&&vb.x>maxX&&vc.x>maxX)||
                   (va.z<minZ&&vb.z<minZ&&vc.z<minZ)||(va.z>maxZ&&vb.z>maxZ&&vc.z>maxZ)) {
                    fastOutside++;continue;
                }
                boundaryWork++;
                var poly=new List<Vector3>{va,vb,vc};
                poly=Clip(poly,0,minX,true);poly=Clip(poly,0,maxX,false);poly=Clip(poly,2,minZ,true);poly=Clip(poly,2,maxZ,false);
                if(poly.Count<3)continue;
                var ring=new List<Vector3>(); bool boundary=false;
                bool surfaceTriangle=true;
                foreach(var q in poly) if(!NearTerrainSurface(q)) { surfaceTriangle=false; break; }
                for(int j=0;j<poly.Count;j++) {
                    var a=poly[j];var b=poly[(j+1)%poly.Count];
                    var snapped=surfaceTriangle?Ground(a):a;ring.Add(snapped);
                    boundary|=On(a.x,minX)||On(a.x,maxX)||On(a.z,minZ)||On(a.z,maxZ);
                    bool vertical=(On(a.x,minX)&&On(b.x,minX))||(On(a.x,maxX)&&On(b.x,maxX));
                    bool horizontal=(On(a.z,minZ)&&On(b.z,minZ))||(On(a.z,maxZ)&&On(b.z,maxZ));
                    if(!vertical&&!horizontal)continue;
                    if(!surfaceTriangle || !NearTerrainSurface(a)||!NearTerrainSurface(b))continue;
                    if(owner && ((vertical && HasDensityNeighbour(origin+new double3(a.x<0?-16:16,0,0))) || (horizontal && HasDensityNeighbour(origin+new double3(0,0,a.z<0?-16:16))))) continue;
                    int axis=vertical?2:0;float step=vertical?dz:dx;int count=vertical?h:w;
                    float delta=b[axis]-a[axis];if(Mathf.Abs(delta)<1e-7f)continue;
                    var cuts=new List<float>();
                    for(int k=1;k<count;k++){float f=((vertical?minZ:minX)+k*step-a[axis])/delta;if(f>0.000001f&&f<0.999999f)cuts.Add(f);}
                    cuts.Sort();foreach(float f in cuts)ring.Add(Ground(Vector3.LerpUnclamped(a,b,f)));
                }
                if(!boundary){for(int j=1;j+1<ring.Count;j++)Tri(ring[0],ring[j],ring[j+1]);continue;}
                Vector3 center=Vector3.zero;foreach(var q in poly)center+=q;center/=poly.Count;
                for(int j=0;j<ring.Count;j++) {
                    var a=ring[j]; var b=ring[(j+1)%ring.Count]; Tri(center,a,b);
                    Vector3 outward=Vector3.zero;
                    if(On(a.x,minX)&&On(b.x,minX)) outward=Vector3.left;
                    else if(On(a.x,maxX)&&On(b.x,maxX)) outward=Vector3.right;
                    else if(On(a.z,minZ)&&On(b.z,minZ)) outward=Vector3.back;
                    else if(On(a.z,maxZ)&&On(b.z,maxZ)) outward=Vector3.forward;
                    if(outward==Vector3.zero || (owner && HasDensityNeighbour(origin+new double3(outward.x*16,0,outward.z*16)))) continue;
                    if((a-b).sqrMagnitude<1e-10f) continue;
                    if(!surfaceTriangle || !NearTerrainSurface(a)||!NearTerrainSurface(b)) continue;
                    // Render-only terrain-following transition, with terrain shading normals.
                    // No vertical faces; the collision mesh remains unchanged.
                    Vector2 TerrainUV(Vector3 v) => new Vector2(
                        Mathf.Clamp01((float)((origin.x+8+v.x-pos.x)/data.size.x)),
                        Mathf.Clamp01((float)((origin.z+8+v.z-pos.z)/data.size.z)));
                    Vector3 StripPoint(Vector3 v, float distance, float lift) {
                        v+=outward*distance;
                        var uv=TerrainUV(v);
                        v.y=data.GetInterpolatedHeight(uv.x,uv.y)+pos.y-baseY+lift;
                        return v;
                    }
                    void AddStripVertex(Vector3 v) {
                        sv.Add(v);
                        var uv=TerrainUV(v);
                        sn.Add(data.GetInterpolatedNormal(uv.x,uv.y).normalized);
                    }
                    int k=sv.Count;
                    AddStripVertex(a); AddStripVertex(b);
                    AddStripVertex(StripPoint(a,0.12f,0.025f));
                    AddStripVertex(StripPoint(b,0.12f,0.025f));
                    AddStripVertex(StripPoint(a,0.50f,-0.015f));
                    AddStripVertex(StripPoint(b,0.50f,-0.015f));
                    for(int r=0;r<2;r++) {
                        int i0=k+r*2;
                        st.AddRange(new[]{i0,i0+1,i0+3,i0,i0+3,i0+2,
                            i0+3,i0+1,i0,i0+2,i0+3,i0});
                    }
                }
            }
            Unlimited.DigTiming.Count("66.stitchInterior",fastInside);
            Unlimited.DigTiming.Count("66.stitchOutside",fastOutside);
            Unlimited.DigTiming.Count("66.stitchBoundary",boundaryWork);
            if(triangles.Count==0)return null;
            // Report the actual outer edge coverage of each generated section.
            float[] coverage=new float[4];
            var edgeCounts=new Dictionary<(int,int),int>();
            for(int i=0;i<triangles.Count;i+=3) for(int j=0;j<3;j++) {
                int a=triangles[i+j], b=triangles[i+(j+1)%3];
                var va=vertices[a];var vb=vertices[b];
                if(!((On(va.x,minX)&&On(vb.x,minX))||(On(va.x,maxX)&&On(vb.x,maxX))||
                     (On(va.z,minZ)&&On(vb.z,minZ))||(On(va.z,maxZ)&&On(vb.z,maxZ))))continue;
                var e=(Math.Min(a,b),Math.Max(a,b));
                edgeCounts.TryGetValue(e,out int c); edgeCounts[e]=c+1;
            }
            foreach(var e in edgeCounts) if(e.Value==1) {
                var a=vertices[e.Key.Item1]; var b=vertices[e.Key.Item2];
                if(On(a.x,minX)&&On(b.x,minX))coverage[0]+=Mathf.Abs(a.z-b.z);
                if(On(a.x,maxX)&&On(b.x,maxX))coverage[1]+=Mathf.Abs(a.z-b.z);
                if(On(a.z,minZ)&&On(b.z,minZ))coverage[2]+=Mathf.Abs(a.x-b.x);
                if(On(a.z,maxZ)&&On(b.z,maxZ))coverage[3]+=Mathf.Abs(a.x-b.x);
            }
            Debug.Log($"[DensitySeam] origin={origin} baseY={baseY} edge lengths W/E/S/N={coverage[0]:F4}/{coverage[1]:F4}/{coverage[2]:F4}/{coverage[3]:F4}; expected total per outer side=16m; grid={dx:F5}x{dz:F5}; pixelError={terrain.heightmapPixelError}");
            if(st.Count>0){seam=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};seam.SetVertices(sv);seam.SetTriangles(st,0);seam.SetNormals(sn);seam.RecalculateBounds();seamMaterial=RockMaterialForMesh(seam,sv,baseY);}
            var mesh=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.SetVertices(vertices);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();sectionMaterial=RockMaterialForMesh(mesh,vertices,baseY);return mesh;
        }
        bool PrepareField(WorldChunkKey key, Vector3? digPoint, SavedPatch snapshot=null)
        {
            const int pad=4, side=24;
            var origin=WorldCoordinates.DensityOrigin(key);
            var heights=new float[side,side];
            float low=float.PositiveInfinity, high=float.NegativeInfinity;
            var a=terrain.GetPosition(); var size=data.size;
            for(int x=0;x<side;x++) for(int z=0;z<side;z++)
            {
                float u=(float)((origin.x+x-pad-a.x)/size.x), v=(float)((origin.z+z-pad-a.z)/size.z);
                float h;
                if(u>=0 && u<=1 && v>=0 && v<=1) h=data.GetInterpolatedHeight(u,v)+a.y;
                else if(!TerrainHeightSource.TrySample(new double3(origin.x+x-pad,0,origin.z+z-pad),default,out h)) {
                    if(snapshot==null) return false;
                    h=data.GetInterpolatedHeight(Mathf.Clamp01(u),Mathf.Clamp01(v))+a.y;
                }
                if(float.IsNaN(h)||float.IsInfinity(h)) return false;
                heights[x,z]=h; low=Mathf.Min(low,h); high=Mathf.Max(high,h);
            }
            surfaceMinY=low; surfaceMaxY=high;
            int baseY=snapshot!=null?snapshot.baseY:Mathf.FloorToInt(low/16)*16-16;
            int topY=snapshot!=null?snapshot.topY:Mathf.CeilToInt(high/16)*16+16;
            var routes=GetDensityRoutes(new Vector2Int((int)origin.x,(int)origin.z));
            var needed=RouteBands(routes,new Vector2Int((int)origin.x,(int)origin.z));
            if(snapshot==null)foreach(int y in needed){baseY=Mathf.Min(baseY,y-16);topY=Mathf.Max(topY,y+32);}
            Debug.Log($"[HybridDensityPatch] HEIGHTS: {low:F3} .. {high:F3}, base {baseY}, top {topY}");
            var config=GetComponent<DensityWorldConfig>(); if(!config) config=gameObject.AddComponent<DensityWorldConfig>();
            config.width=side; config.depth=side; config.height=topY-baseY+1; config.noDigBorderVoxels=0;
            var field=new DensitySurfaceField(config);
            if(snapshot==null) for(int x=0;x<side;x++) for(int z=0;z<side;z++)
            {
                float wx=field.GridToWorldX(x), wz=field.GridToWorldZ(z);
                field.surfaceCache[field.IDX(x,z)]=new List<SurfacePoint>(2){
                    new SurfacePoint{y=0,kind=SurfaceKind.Ceiling,realX=wx,realZ=wz},
                    new SurfacePoint{y=heights[x,z]-baseY,kind=SurfaceKind.Top,realX=wx,realZ=wz}};
            }
            if(snapshot!=null) {
                var decoded=DecodeColumns(snapshot);
                if(decoded.Length!=field.surfaceCache.Length) throw new Exception("Snapshot column count mismatch");
                for(int i=0;i<decoded.Length;i++) field.surfaceCache[i]=decoded[i];
                field.RestoreSharpCells(snapshot.sharpCells ?? Array.Empty<Vector3Int>(),0);
            }
            if(snapshot==null) ImportCaveDensity(field,key,baseY,baseY,topY);
            RestoreBandIndex(snapshot,baseY,topY);
            activeField=field; activeConfig=config; activeKey=key; activeBaseY=baseY; activeTopY=topY;
            if(snapshot!=null && needed.Count>0) {
                int lo=int.MaxValue,hi=int.MinValue;
                foreach(int y in needed){lo=Mathf.Min(lo,y);hi=Mathf.Max(hi,y+16);}
                if(lo<baseY+16||hi>topY) {
                    EnsureVerticalRange((lo+hi)*.5f,(hi-lo)*.5f);
                    field=activeField; baseY=activeBaseY;topY=activeTopY;
                    // Copy only newly allocated virgin volume. Existing snapshot
                    // intervals are authoritative, including player-built rock.
                    if(baseY<snapshot.baseY)ImportCaveDensity(field,key,baseY,baseY,snapshot.baseY);
                    if(topY>snapshot.topY)ImportCaveDensity(field,key,baseY,snapshot.topY,topY);
                    for(int y=baseY;y<snapshot.baseY;y+=16)importedBands.Add(y);
                    for(int y=snapshot.topY;y<topY;y+=16)importedBands.Add(y);
                }
            }
            if(routes.Count>0) {
                // A restored, locally meshed column can overlap a new route
                // without having imported ordinary cave density in the newly
                // claimed Y band. Import that virgin band and its sampling halo
                // BEFORE marking it rendered. Existing imported (and thus any
                // player-edited) bands are authoritative and are not reseeded.
                if(snapshot!=null) {
                    var requiredImports=new HashSet<int>();
                    foreach(int y in needed)
                        for(int adjacent=y-16;adjacent<=y+16;adjacent+=16)
                            if(adjacent>=baseY&&adjacent+16<=topY&&!importedBands.Contains(adjacent))
                                requiredImports.Add(adjacent);
                    foreach(int y in SortedBands(requiredImports)) {
                        ImportLocalBand(y,false);
                        importedBands.Add(y);
                    }
                }
                ImportUnifiedRoutes(routes,baseY,topY,snapshot!=null);
                var address=new Vector2Int((int)origin.x,(int)origin.z);
                foreach(var route in routes)if(route.bands.ContainsKey(address))appliedRouteSeeds.Add(route.root);
                foreach(int y in needed) {
                    if(y>=baseY&&y+16<=topY)importedBands.Add(y);
                    if(y>=baseY+16&&y+16<=topY)meshBands.Add(y);
                }
            }
            if(digPoint.HasValue) {
                var p=digPoint.Value-new Vector3((float)origin.x+8,baseY,(float)origin.z+8);
                var result=new DensityDigOperation(field,config).DigSphere(p,3f);
                if(!result.Changed) throw new Exception("Brush did not change density");
                digCount=1; Debug.Log($"[HybridDig] Changed columns: {result.TouchedColumns.Count}");
            }
            patch=new GameObject("Hybrid Density Preview");
            patch.transform.SetParent(transform,false);
            patch.transform.position=new Vector3((float)origin.x+8,baseY,(float)origin.z+8);
            patch.SetActive(false);
            var sourceMaterial=terrain.materialTemplate;
            if(!sourceMaterial || !sourceMaterial.shader || !sourceMaterial.shader.isSupported)
                throw new Exception("Terrain material unavailable for Density");
            material=new Material(sourceMaterial);
            material.name="Hybrid Density - "+sourceMaterial.name;
            // The terrain hole mask must never clip the replacement mesh.
            if(material.HasProperty("_HybridHoleEnabled")) material.SetFloat("_HybridHoleEnabled",0f);
            ConfigureDensityRockDepth();
            Debug.Log("[HybridMaterial] Density uses "+material.shader.name);
            return true;
        }
        // Experimental: only seed virgin density, never overwrite saved/player-edited columns.
        void ImportCaveDensity(DensitySurfaceField field, WorldChunkKey key, int baseY, int fromY, int toY)
        {
            var world=FindFirstObjectByType<Unlimited.Caves.UndergroundCaveWorld>();
            if(!world || !world.experimentalImportCaveDensity || toY<=fromY) return;
            using var timing=Unlimited.DigTiming.Measure("caveImport");
            var origin=WorldCoordinates.DensityOrigin(key);
            int length=checked(toY-fromY+1);
            Unlimited.DigTiming.Count("importMetres",length);
            var densities=new float[length];
            var statuses=new Unlimited.Caves.UndergroundCaveWorld.DensityStatus[length];
            int runs=0,cuts=0,samples=0,skippedSamples=0,fastColumns=0,fallbackColumns=0;
            for(int x=0;x<24;x++) for(int z=0;z<24;z++) {
                var column=field.surfaceCache[field.IDX(x,z)];
                if(column==null || column.Count<2) continue;
                // Only clean, strictly ordered solid pairs can take the fast
                // path. Saved/player columns with wall cuts or unusual points
                // keep the exact previous import, including their full range.
                int first=0,last=length-1;
                bool fast=TryImportBounds102(column,baseY,fromY,length,out first,out last);
                if(fast)fastColumns++;else fallbackColumns++;
                int count=last>first?last-first+1:0;
                skippedSamples+=length-count;
                if(count==0)continue;
                float wx=field.GridToWorldX(x), wz=field.GridToWorldZ(z);
                int sampleFrom=fromY+first;
                world.FillWorldDensityColumn((float)origin.x+8+wx,(float)origin.z+8+wz,sampleFrom,densities,statuses,count);
                samples+=count;
                // Only merge touching known-air intervals. Never bridge a
                // missing sample or a positive-density gap. Existing edited
                // columns with special points use the old per-interval cuts.
                ApplyImportedDensity102(column,baseY,sampleFrom,densities,statuses,count,wx,wz,fast,ref runs,ref cuts);
            }
            Unlimited.DigTiming.Count("importSamples",samples);
            Unlimited.DigTiming.Count("102.importSamplesSkipped",skippedSamples);
            Unlimited.DigTiming.Count("102.importCuts",cuts);
            Unlimited.DigTiming.Count("102.importCutsMerged",runs-cuts);
            Unlimited.DigTiming.Count("102.importFastColumns",fastColumns);
            Unlimited.DigTiming.Count("102.importFallbackColumns",fallbackColumns);
            if(runs>0) Debug.Log($"[CaveDensity] live import origin={origin}; range={fromY}..{toY}; voidRuns={runs}; cuts={cuts}");
        }
        // The legacy operation subtracts intervals only from existing solid
        // pairs. Anything entirely beyond that solid extent cannot change a
        // canonical column. Retain the sample on either side of its bounds so
        // zero crossings at the surface retain exactly the same interpolation.
        static bool TryImportBounds102(List<SurfacePoint> column,int baseY,int fromY,int length,out int first,out int last) {
            first=0;last=length-1;
            if(column.Count<2 || (column.Count&1)!=0)return false;
            long localFrom=(long)fromY-baseY,localTo=localFrom+length-1L;
            // Exact integer float coordinates in the usual world range.
            if(localFrom < -1000000 || localTo > 1000000)return false;
            float previous=float.NegativeInfinity;
            for(int i=0;i<column.Count;i++) {
                var p=column[i];
                if(p.kind!=((i&1)==0?SurfaceKind.Ceiling:SurfaceKind.Top) ||
                   !(p.y>previous) || float.IsInfinity(p.y) || Mathf.Abs(p.y)>1000000f)return false;
                previous=p.y;
            }
            first=Mathf.Max(0,Mathf.FloorToInt(column[0].y)-(int)localFrom);
            last=Mathf.Min(length-1,Mathf.CeilToInt(column[column.Count-1].y)-(int)localFrom);
            return true;
        }
        static void ApplyImportedDensity102(List<SurfacePoint> column,int baseY,int fromY,float[] densities,
                Unlimited.Caves.UndergroundCaveWorld.DensityStatus[] statuses,int length,float wx,float wz,bool merge,
                ref int runs,ref int cuts) {
            bool pending=false;float start=0f,end=0f;
            for(int j=0;j<length-1;j++) {
                if(statuses[j]!=UndergroundCaveWorld.DensityStatus.Known ||
                   statuses[j+1]!=UndergroundCaveWorld.DensityStatus.Known) continue;
                float a=densities[j], b=densities[j+1];
                if(a>=0f && b>=0f) continue;
                float lo=fromY+j-baseY, hi=lo+1f;
                if(a>=0f) lo+=Mathf.Clamp01(a/(a-b));
                if(b>=0f) hi=fromY+j-baseY+Mathf.Clamp01(a/(a-b));
                if(!(hi>lo))continue;
                runs++;
                if(!merge) { SubtractVirginVoid(column,lo,hi,wx,wz); cuts++; continue; }
                if(pending && lo<=end) { end=Mathf.Max(end,hi); continue; }
                if(pending) { SubtractVirginVoid(column,start,end,wx,wz); cuts++; }
                pending=true;start=lo;end=hi;
            }
            if(pending) { SubtractVirginVoid(column,start,end,wx,wz); cuts++; }
        }
        bool PrepareLocalDensity(Vector3 p,float extent) {
            var center=patch.transform.position;
            if(Mathf.Abs(p.x-center.x)>12+extent || Mathf.Abs(p.z-center.z)>12+extent) return false;
            int before=activeBaseY;
            EnsureVerticalRange(p.y,extent);
            int lo=Band(p.y-extent-4f-0.001f), hi=Band(p.y+extent+4f);
            bool seeded=false;
            // One complete extra band on either side protects the Dual Contouring sampling halo.
            for(int y=lo-16;y<=hi+16;y+=16) {
                if(importedBands.Contains(y)) continue;
                ImportLocalBand(y);
                importedBands.Add(y); seeded=true;
                Unlimited.DigTiming.Count("localImportedBands",1);
            }
            for(int y=lo;y<=hi;y+=16) meshBands.Add(y);
            return seeded || before!=activeBaseY;
        }
        void ImportLocalBand(int y0,bool includeRoutes=true) {
            if(y0<activeBaseY || y0+16>activeTopY) throw new Exception("Local density band outside field");
            if(y0>=surfaceMaxY) return; // entirely above the sampled terrain
            var world=FindFirstObjectByType<Unlimited.Caves.UndergroundCaveWorld>();
            if(!world || !world.experimentalImportCaveDensity) return;
            using var timing=Unlimited.DigTiming.Measure("caveImport");
            var origin=WorldCoordinates.DensityOrigin(activeKey);
            const int length=17;
            var values=new float[length];
            var states=new Unlimited.Caves.UndergroundCaveWorld.DensityStatus[length];
            Unlimited.DigTiming.Count("importMetres",length);
            for(int x=0;x<24;x++) for(int z=0;z<24;z++) {
                float wx=activeField.GridToWorldX(x), wz=activeField.GridToWorldZ(z);
                var column=activeField.surfaceCache[activeField.IDX(x,z)];
                if(column==null) continue;
                world.FillWorldDensityColumn((float)origin.x+8+wx,(float)origin.z+8+wz,y0,values,states);
                Unlimited.DigTiming.Count("importSamples",length);
                bool open=false, detached=false; float start=0;
                void Cut(float lo,float hi) {
                    if(hi<=lo) return;
                    if(!detached) { column=activeField.CopyWritableColumn(activeField.IDX(x,z)); detached=true; }
                    SubtractVirginVoid(column,lo,hi,wx,wz);
                }
                for(int j=0;j<length;j++) {
                    var state=states[j];
                    if(state==Unlimited.Caves.UndergroundCaveWorld.DensityStatus.Outside) values[j]=1f;
                    else if(state!=Unlimited.Caves.UndergroundCaveWorld.DensityStatus.Known) {
                        // Never permanently mark missing/unbaked cave data as solid.
                        throw new Exception($"Local cave density unavailable at band {y0}, column {x},{z}, sample {j}: {state}");
                    }
                    float d=values[j];
                    if(j==0) { if(d<0){open=true;start=y0-activeBaseY;} continue; }
                    float previous=values[j-1];
                    if(previous>=0 && d<0) { start=y0+j-1-activeBaseY+Mathf.Clamp01(previous/(previous-d)); open=true; }
                    if(previous<0 && d>=0 && open) {
                        float end=y0+j-1-activeBaseY+Mathf.Clamp01(previous/(previous-d));
                        Cut(start,end); open=false;
                    }
                }
                // A void crossing a band boundary is clipped exactly at the shared sample.
                // When the adjacent band is loaded its subtraction joins the same void.
                if(open) Cut(start,y0+16-activeBaseY);
            }
            if(includeRoutes) {
                var routes=GetDensityRoutes(new Vector2Int((int)origin.x,(int)origin.z));
                if(routes.Count>0)ImportUnifiedRoutes(routes,y0,y0+16,false,true);
            }
        }
        static void SubtractVirginVoid(List<SurfacePoint> column,float lo,float hi,float wx,float wz) {
            if(hi<=lo) return;
            var result=new List<SurfacePoint>(column.Count+2);
            int bottom=-1;
            for(int i=0;i<column.Count;i++) {
                var q=column[i];
                if(q.kind==SurfaceKind.WallCut) { if(q.y<=lo || q.y>=hi) result.Add(q); continue; }
                if(q.kind==SurfaceKind.Ceiling) { if(bottom>=0) result.Add(column[bottom]); bottom=i; continue; }
                if(q.kind!=SurfaceKind.Top || bottom<0) { result.Add(q); continue; }
                var a=column[bottom]; bottom=-1;
                if(hi<=a.y || lo>=q.y) { result.Add(a); result.Add(q); continue; }
                if(lo>a.y) { result.Add(a); result.Add(new SurfacePoint{y=lo,kind=SurfaceKind.Top,realX=wx,realZ=wz}); }
                if(hi<q.y) { result.Add(new SurfacePoint{y=hi,kind=SurfaceKind.Ceiling,realX=wx,realZ=wz}); result.Add(q); }
            }
            if(bottom>=0) result.Add(column[bottom]);
            DensityWallCuts.SortColumn(result);
            column.Clear(); column.AddRange(result);
        }
        static void TestLocalDensityBands() {
            try {
                if(Band(-0.01f)!=-16 || Band(-16)!=-16 || Band(-16.01f)!=-32 || Band(100000)!=100000) throw new Exception("Band address");
                var c=new List<SurfacePoint>{new SurfacePoint{y=0,kind=SurfaceKind.Ceiling},new SurfacePoint{y=100,kind=SurfaceKind.Top}};
                SubtractVirginVoid(c,30,48,0,0); SubtractVirginVoid(c,16,30,0,0);
                if(c.Count!=4 || c[1].y!=16 || c[2].y!=48) throw new Exception("Adjacent void join");
                SubtractVirginVoid(c,16,48,0,0);
                if(c.Count!=4 || c[1].y!=16 || c[2].y!=48) throw new Exception("Idempotent subtraction");
                SubtractVirginVoid(c,0,16,0,0);
                if(c.Count!=2 || c[0].y!=48 || c[1].y!=100) throw new Exception("Open lower boundary");
                // A surface entrance removes an open-ended solid interval; it
                // must not leave an artificial roof at the original height.
                var mouth=new List<SurfacePoint>{new SurfacePoint{y=0,kind=SurfaceKind.Ceiling},new SurfacePoint{y=100,kind=SurfaceKind.Top}};
                SubtractVirginVoid(mouth,30,112,0,0);
                if(mouth.Count!=2||mouth[1].kind!=SurfaceKind.Top||mouth[1].y!=30) throw new Exception("Open surface entrance subtraction");
                var e=new SurfaceEntrance(new Vector2Int(-1,-1),new Vector3(-8,20,-8),80,0x13579u);
                if(e.footprint!=new Vector2Int(-16,-16)||UndergroundCaveWorld.EntranceRegion(-8,-8)!=new Vector2Int(-1,-1)) throw new Exception("Entrance negative coordinates");
                // Synthetic baked test module with a curved centreline, not
                // used by the runtime library selection or world generation.
                var bytes=new byte[51*51*51*2];
                for(int z=0;z<=50;z++)for(int y=0;y<=50;y++)for(int x=0;x<=50;x++) {
                    float shift=-12f*Mathf.Sin(y*Mathf.PI/50f);
                    float dx=x-25f-shift,dz=z-25f;
                    int d=Mathf.RoundToInt((Mathf.Sqrt(dx*dx+dz*dz)-3f)*256f);
                    int i=2*(x+51*(y+51*z));bytes[i]=(byte)(d&255);bytes[i+1]=(byte)((d>>8)&255);
                }
                var m=new SurfaceEntrance.Module(null,Quaternion.identity,bytes);
                e.Configure(new[]{m});
                if(!e.WorldPathConnected())throw new Exception("Entrance world grid path");
                if(e.WorldPathConnected(true))throw new Exception("Narrow curved tunnel accepted as a wide chamber");
                if(e.Density(-8,20,-8)>=0||e.Density(-8,80,-8)>=0||e.Density(-8,100,-8)>=0||e.Density(-8,17,-8)<=0) throw new Exception("Entrance port overlap");
                if(e.Density(-8,50,-8)<=0||e.Density(-17.6f,50,-8)>=0) throw new Exception("Entrance did not retain baked module curvature");
                if(!e.ContainsFootprint(new Vector2Int(-32,-16))||e.footprints[e.footprints.Count-1]!=e.footprint) throw new Exception("Entrance footprint coverage or build order");
                foreach(var address in e.footprints)if(UndergroundCaveWorld.EntranceRegion(address.x+8,address.y+8)!=e.region)throw new Exception("Entrance crosses region ownership");
                // Same endpoints, but a wide off-axis chamber in the baked module.
                var hallBytes=new byte[51*51*51*2];
                for(int z=0;z<=50;z++)for(int y=0;y<=50;y++)for(int x=0;x<=50;x++) {
                    float dx=x-25f,dz=z-25f,dy=y-25f;
                    float shaft=Mathf.Sqrt(dx*dx+dz*dz)-3f;
                    float hall=Mathf.Sqrt((dx+4f)*(dx+4f)+dy*dy+dz*dz)-13f;
                    int d=Mathf.RoundToInt(Mathf.Min(shaft,hall)*256f);
                    int i=2*(x+51*(y+51*z));hallBytes[i]=(byte)(d&255);hallBytes[i+1]=(byte)((d>>8)&255);
                }
                e.SetModules(new[]{new SurfaceEntrance.Module(null,Quaternion.identity,hallBytes)});
                if(!e.WorldPathConnected(true))throw new Exception("Connected wide module rejected");
                if(e.VerifyBlockedShaft())throw new Exception("Straight shaft plus hall accepted as bent passage");
                e.EnableBend();
                if(!e.VerifyBlockedShaft()||!e.WorldPathConnected(true))throw new Exception("Bent hall failed connected detour test");
                Debug.Log("[CaveEntrances V4] PASS: baked curvature, narrow path rejection, connected wide chamber, footprint coverage, negative coordinates");
                Debug.Log("[CaveDensityLocal] PASS: band addresses, adjacent voids, repeated and open cuts");
            } catch(Exception e) { Debug.LogError("[CaveDensityLocal] FAIL: "+e); }
        }
        static void TestLocalMeshWindow() {
            GameObject go=null;
            try {
                go=new GameObject("Density local window test");
                var config=go.AddComponent<DensityWorldConfig>();
                config.width=3; config.depth=3; config.height=100128;
                var field=new DensitySurfaceField(config);
                for(int x=0;x<3;x++) for(int z=0;z<3;z++) {
                    float wx=field.GridToWorldX(x), wz=field.GridToWorldZ(z);
                    SurfacePoint P(float y,SurfaceKind kind,float offset=0f) => new SurfacePoint { y=y,kind=kind,realX=wx+offset,realZ=wz };
                    field.surfaceCache[field.IDX(x,z)]=new List<SurfacePoint> {
                        P(0,SurfaceKind.Ceiling), P(10.25f,SurfaceKind.Top), P(12,SurfaceKind.WallCut,.6f),
                        P(14,SurfaceKind.Ceiling), P(50000,SurfaceKind.WallCut,.4f), P(99999.5f,SurfaceKind.Top),
                        P(100001,SurfaceKind.WallCut,.8f), P(100007,SurfaceKind.Ceiling),P(100100,SurfaceKind.Top)
                    };
                }
                var index=new DensityNativeData.WindowIndex(field);
                using var full=new DensityNativeData(field,Unity.Collections.Allocator.TempJob);
                foreach(int y in new[]{0,49984,99984}) {
                    using var local=index.Build(y,y+47,Unity.Collections.Allocator.TempJob);
                    using var a=new Unity.Collections.NativeArray<float>(3*3*48,Unity.Collections.Allocator.TempJob);
                    using var b=new Unity.Collections.NativeArray<float>(a.Length,Unity.Collections.Allocator.TempJob);
                    var reference=new DensitySamplingJob { Columns=full.Columns,Points=full.Points,Densities=a,WorldWidth=3,WorldDepth=3,WorldHeight=field.H,GridOrigin=new int3(0,y,0),GridSize=new int3(3,48,3) };
                    var window=reference; window.Columns=local.Columns;window.Points=local.Points;window.Densities=b;
                    for(int i=0;i<a.Length;i++) { reference.Execute(i);window.Execute(i); if(a[i]!=b[i]) throw new Exception($"Sample mismatch y={y}, i={i}: {a[i]} != {b[i]}"); }
                }
                Debug.Log("[CaveDensityWindow] PASS: 1296 samples, original and local sampling match");
            } catch(Exception e) { Debug.LogError("[CaveDensityWindow] FAIL: "+e); }
            finally { if(go) Destroy(go); }
        }
        static bool SectionIntersects(int y,float lo,float hi) => y<=hi && y+16>=lo;
        // The sampling job takes min(self, neighbouring signed distances). If all
        // columns are solid for the full lattice window, all signs are negative;
        // if no column has any solid interval in it, all signs are positive.
        // Mixed/uncertain windows still go through the unmodified mesher.
        static bool SectionCouldContainSurface(DensitySurfaceField field,int y) {
            int lo=y-2, hi=y+17; // exact halo used by DensityMeshPipeline
            if(field.HasGridSamplesInBand(lo,hi)) return true;
            bool allSolid=lo>=0 && hi<field.H, allAir=true;
            foreach(var column in field.surfaceCache) {
                bool solid=false, intersects=false, hasBottom=false;
                float bottom=0;
                if(column!=null) foreach(var point in column) {
                    if(point.kind==SurfaceKind.Ceiling) {bottom=point.y;hasBottom=true;continue;}
                    if(point.kind!=SurfaceKind.Top || !hasBottom) continue;
                    hasBottom=false;
                    if(point.y<=bottom+0.000001) continue;
                    if(bottom<=lo && point.y>=hi) solid=true;
                    if(bottom<=hi && point.y>=lo) intersects=true;
                }
                allSolid &= solid;
                allAir &= !intersects;
                if(!allSolid && !allAir) return true;
            }
            return !allSolid && !allAir;
        }
        // Physics.BakeMesh is thread-safe in Unity 6000.6. No Unity object
        // reference is passed to the worker: the final Mesh's EntityId and
        // the collider's exact cooking options are captured on the main thread.
        struct BakeColliderJob66 : IJob
        {
            public EntityId id;
            public MeshColliderCookingOptions options;
            public void Execute() { Physics.BakeMesh(id,false,options); }
        }

        // Only inactive, staged patches use this queue. Each mesh is baked once,
        // after clipping and all material/submesh changes. It is never modified
        // or destroyed while its bake is in flight. Ordinary digging is unchanged.
        sealed class PendingColliderBakes66 : IDisposable
        {
            sealed class Entry
            {
                public MeshCollider collider;
                public Mesh mesh;
                public JobHandle handle;
            }
            readonly List<Entry> entries=new List<Entry>(2);
            public int Count => entries.Count;
            public void Schedule(MeshCollider collider,Mesh mesh)
            {
                if(entries.Count>=2 || collider.gameObject.activeInHierarchy)
                    throw new InvalidOperationException("Invalid staged collider bake");
                using var timing=Unlimited.DigTiming.Measure("66.bakeSchedule");
                var entry=new Entry{collider=collider,mesh=mesh};
                var job=new BakeColliderJob66{id=mesh.GetEntityId(),options=collider.cookingOptions};
                entry.handle=job.Schedule();
                entries.Add(entry);
                JobHandle.ScheduleBatchedJobs();
                Unlimited.DigTiming.Count("66.bakeScheduled",1);
            }
            public void PumpCompleted(bool waitForOne74=false)
            {
                for(int i=entries.Count-1;i>=0;i--) {
                    var e=entries[i];
                    if(!e.handle.IsCompleted)
                    {
                        // Only the startup caller opts in; the regular path
                        // remains non-blocking. Finish at most one unfinished
                        // bake in this call, and only before the budget expires.
                        if(!waitForOne74 || !StartupBudgetAvailable74())continue;
                        waitForOne74=false;
                        startupBakeWaits74++;
                    }
                    using var timing=Unlimited.DigTiming.Measure("66.bakeAssign");
                    e.handle.Complete();
                    e.collider.sharedMesh=e.mesh;
                    e.collider.enabled=true;
                    entries.RemoveAt(i);
                    Unlimited.DigTiming.Count("66.bakeFinished",1);
                }
            }
            public void Dispose()
            {
                // BuildRoute disposes this iterator before destroying the staged
                // patch on cancellation. Finish outstanding jobs, but never
                // assign or activate abandoned colliders.
                using var timing=Unlimited.DigTiming.Measure("66.bakeCancelDrain");
                foreach(var e in entries)e.handle.Complete();
                entries.Clear();
            }
        }

        // Both synchronous edits and streamed entrances call this exact method.
        bool AttachDensitySection(Mesh mesh,double3 origin,int baseY,int worldY,GameObject root,List<Mesh> output,PendingColliderBakes66 bakes)
        {
            if(!mesh)return false;
            int y=worldY-baseY;
                    Mesh clipped,seam;Material sectionMaterial,seamMaterial;
            try {using(Unlimited.DigTiming.Measure("stitch"))clipped=ClipAndStitch(mesh,origin,baseY,out seam,out sectionMaterial,out seamMaterial);}
            finally {Destroy(mesh);}
                    mesh=clipped;
                    if(!mesh){if(seam)Destroy(seam);return false;}
                    output.Add(mesh);
                    boundaryBuildMasks[mesh]=BoundaryMask(origin);
                        foreach(var v in mesh.vertices) if(float.IsNaN(v.x)||float.IsNaN(v.y)||float.IsNaN(v.z)||float.IsInfinity(v.x)||float.IsInfinity(v.y)||float.IsInfinity(v.z)) throw new Exception("Non-finite vertex");

                    var child=new GameObject("Density section "+y);
                        child.transform.SetParent(root.transform,false);
                        MeshCollider stagedCollider=null;
                        if(bakes!=null) {
                            // Add before the MeshFilter to avoid auto-cooking its
                            // shared mesh. The parent remains inactive until commit.
                            stagedCollider=child.AddComponent<MeshCollider>();
                            stagedCollider.enabled=false;
                            stagedCollider.convex=false;stagedCollider.isTrigger=false;
                        }
                        child.AddComponent<MeshFilter>().sharedMesh=mesh;
                        var sectionRenderer=child.AddComponent<MeshRenderer>();sectionRenderer.sharedMaterial=sectionMaterial;
                        using(Unlimited.DigTiming.Measure("66.paint"))AssignPaint(mesh,sectionRenderer,root.transform.position,worldY,true);
                        if(bakes!=null) {
                            if(stagedCollider.sharedMesh)stagedCollider.sharedMesh=null;
                            bakes.Schedule(stagedCollider,mesh);
                        } else using (Unlimited.DigTiming.Measure("colliderAssign")) {
                            var col=child.AddComponent<MeshCollider>();col.convex=false;col.isTrigger=false;col.sharedMesh=mesh;col.enabled=true;
                        }
                        if(seam) {
                            output.Add(seam);
                            var closure=new GameObject("Visual seam closure");
                            closure.transform.SetParent(child.transform,false);
                            closure.AddComponent<MeshFilter>().sharedMesh=seam;
                            var sr=closure.AddComponent<MeshRenderer>(); sr.sharedMaterial=seamMaterial;
                            AssignPaint(seam,sr,root.transform.position,worldY,false);
                            sr.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                        }
            return true;
        }
        bool BuildGeometry(DensitySurfaceField field, WorldChunkKey key, int baseY, int topY, GameObject root, List<Mesh> output, Func<int,bool> rebuild=null, bool partial=false,
            bool verifyMissing=false,Action<MissingBandVerdict> report=null)
        {
            using var profile=Unlimited.RuntimePerformance.MeasureDensity();
            var e=BuildGeometryCore(field,key,baseY,topY,root,output,rebuild,partial,false,verifyMissing,report);
            try {while(e.MoveNext()){}}
            finally {(e as IDisposable)?.Dispose();}
            return true;
        }

        // One mesh-generation loop for both initial generation and digging.
        // The scheduler chooses whether to wait or yield; nothing about the
        // generated density, vertices, face ownership or stitching changes.
        IEnumerator BuildGeometryCore(DensitySurfaceField field,WorldChunkKey key,int baseY,int topY,GameObject root,List<Mesh> output,Func<int,bool> rebuild,bool partial,bool budgeted,
            bool verifyMissing=false,Action<MissingBandVerdict> report=null,
            Dictionary<Vector2Int,HybridDensityPatchProbe> futureOwners=null)
        {
            var origin=WorldCoordinates.DensityOrigin(key);
            int sections=0;
            using(var bakes=budgeted?new PendingColliderBakes66():null) {
            using(var canonical=new CanonicalMeshingView(this,field,key,baseY,topY,futureOwners))
            foreach(int worldY in SortedBands(meshBands)) {
                if(budgeted)StreamingSliceAvailable(); // establish shared frame deadline
                if(bakes!=null) {
                    bakes.PumpCompleted();
                    while(bakes.Count>=2) {
                        // Free one slot rather than waiting for another rendered
                        // frame while the player is behind the loading screen.
                        if(StartupBudgetAvailable74())bakes.PumpCompleted(true);
                        if(bakes.Count<2)break;
                        if(Unlimited.WorldStartupGate.Loading)startupBakeYields74++;
                        Unlimited.DigTiming.Count("66.bakeYield",1);yield return null;
                        bakes.PumpCompleted();
                    }
                }
                int y=worldY-baseY;
                if(y<16||y>=topY-baseY||rebuild!=null&&!rebuild(worldY))continue;
                // Only the rate-limited missing-band verification bypasses
                // this shortcut. The usual streaming and digging paths do
                // not change their meshing budget or empty-section policy.
                // The empty-band test must see the same authoritative
                // neighbouring samples as the actual mesher, including corners.
                if(!verifyMissing&&!SectionCouldContainSurface(canonical.Field(worldY),y)){Unlimited.DigTiming.Count("uniformSectionsSkipped",1);continue;}
                Unlimited.DigTiming.Count("sections",1);
                var pipeline=canonical.Pipeline(worldY);
                DensityMeshPipeline.ChunkMeshRequest request;
                using(Unlimited.DigTiming.Measure(budgeted?"61.schedule":"meshSchedule"))
                    request=pipeline.ScheduleChunkMesh(2,y,2,22,y+16,22,budgeted);
                using(request) {
                    if(budgeted) {
                        Unlimited.DigTiming.Count("61.scheduled",1);
                        while(!request.IsCompleted){
                            // Finish() below completes the scheduled request
                            // itself (as on the synchronous path). During normal
                            // gameplay we still yield until it is ready.
                            if(StartupBudgetAvailable74()){startupMeshWaits74++;break;}
                            if(Unlimited.WorldStartupGate.Loading)startupJobYields74++;
                            Unlimited.DigTiming.Count("61.jobYield",1);yield return null;
                            bakes.PumpCompleted();
                        }
                    }
                    using(Unlimited.DigTiming.Measure(budgeted?"60.meshSlice":"mesh")) {
                        var generated=request.Finish();
                        if(verifyMissing&&(!generated||generated.vertexCount<3||generated.subMeshCount==0||generated.GetIndexCount(0)<3)){
                            // The real sampler/mesher produced no surface,
                            // even with the fast uniform-band skip bypassed.
                            if(generated)Destroy(generated);
                            report?.Invoke(MissingBandVerdict.NoIsoSurface);
                        }else{
                            bool attached=AttachDensitySection(generated,origin,baseY,worldY,root,output,bakes);
                            if(attached)sections++;
                            report?.Invoke(attached?MissingBandVerdict.Recovered:MissingBandVerdict.ClippedOut);
                        }
                    }
                    if(budgeted)Unlimited.DigTiming.Count("61.finished",1);
                }
                // During gameplay preserve one section per slice. Startup can
                // consume another section only while the shared budget remains.
                // No collider or mesh is published early.
                if(budgeted && !StreamingSliceAvailable())
                {
                    if(Unlimited.WorldStartupGate.Loading)startupBudgetYields74++;
                    yield return null;
                }
            }
            if(bakes!=null) {
                bakes.PumpCompleted();
                while(bakes.Count>0) {
                    if(StartupBudgetAvailable74())bakes.PumpCompleted(true);
                    if(bakes.Count==0)break;
                    if(Unlimited.WorldStartupGate.Loading)startupBakeYields74++;
                    Unlimited.DigTiming.Count("66.bakeYield",1);yield return null;
                    bakes.PumpCompleted();
                }
            }
            } // all staged colliders are ready before terrain holes can change
            if(!partial&&sections==0)throw new Exception("No surface geometry generated");
        }
    }
}
