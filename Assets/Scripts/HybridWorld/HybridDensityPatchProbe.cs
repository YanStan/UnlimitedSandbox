using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using Unity.Mathematics;
using UnityEngine.InputSystem;
using Unlimited.DensityTest;

namespace Unlimited.HybridWorld
{
    // Read-only integration test: existing Density mesher, real MapMagic heights.
    public sealed class HybridDensityPatchProbe : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install() {
            var probe = new GameObject("Hybrid Density Patch Probe").AddComponent<HybridDensityPatchProbe>();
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
            public int version = 4;
            public List<SavedPatch> patches = new List<SavedPatch>();
            public string scene;
            public List<SavedStrike> operations = new List<SavedStrike>();
        }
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
        }
        [Serializable] sealed class SavedSection {
            public int y;
            public List<SavedSectionPoint> points = new List<SavedSectionPoint>();
        }
        [Serializable] sealed class SavedSectionPoint {
            public int column, order;
            public SurfacePoint point;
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
            var origin=WorldCoordinates.DensityOrigin(w.activeKey);
            var saved=new SavedPatch { x=(int)origin.x,z=(int)origin.z,baseY=w.activeBaseY,topY=w.activeTopY,sharpCells=w.activeField.CopySharpCells() };
            var cache=w.activeField.surfaceCache;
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
        }
        static List<SurfacePoint>[] DecodeColumns(SavedPatch item) {
            const int count=576;
            var result=new List<SurfacePoint>[count];
            if(item.sections==null) {
                if(item.columns==null || item.columns.Count!=count) throw new Exception("Invalid legacy columns");
                for(int i=0;i<count;i++) { var c=item.columns[i]; result[i]=c.present?new List<SurfacePoint>(c.points ?? throw new Exception("Missing saved points")):null; }
                return result;
            }
            if(item.presentColumns==null || item.presentColumns.Length!=count) throw new Exception("Invalid section column mask");
            var ordered=new List<SavedSectionPoint>[count];
            for(int i=0;i<count;i++) if(item.presentColumns[i]) ordered[i]=new List<SavedSectionPoint>();
            var seen=new HashSet<int>();
            foreach(var section in item.sections) {
                if(section==null || section.points==null || !seen.Add(section.y)) throw new Exception("Invalid saved section");
                foreach(var entry in section.points) {
                    if(entry==null || entry.column<0 || entry.column>=count || ordered[entry.column]==null || Mathf.FloorToInt((item.baseY+entry.point.y)/16f)!=section.y) throw new Exception("Invalid section point");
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
        void LoadIndex() {
            try {
                var folder=Path.Combine(Application.persistentDataPath,"HybridWorld"); Directory.CreateDirectory(folder);
                var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
                saveScene=scene;
                savePath=Path.Combine(folder,"snapshot-v3-"+scene+".json");
                if(!File.Exists(savePath)) return;
                var saved=JsonUtility.FromJson<SavedWorld>(File.ReadAllText(savePath));
                if(saved==null || (saved.version!=3 && saved.version!=4) || saved.scene!=scene || saved.patches==null) throw new Exception("Invalid snapshot");
                foreach(var item in saved.patches) {
                    if(item.topY<=item.baseY) throw new Exception("Invalid saved patch");
                    DecodeColumns(item);
                    pending.Add(new Vector2Int(item.x,item.z),item);
                    savedCache.Add(new Vector2Int(item.x,item.z),item);
                }
                foreach(var op in saved.operations) {
                    if(!Enum.TryParse<DensityBrushShape>(op.shape,out var shape)) throw new Exception("Invalid brush");
                    strikes.Add(op.position); buildStrikes.Add(op.build); shapeStrikes.Add(shape); sizeStrikes.Add(op.size);
                }
                Debug.Log($"[HybridLoad] Indexed {pending.Count} snapshots");
            } catch(Exception e) { loadFailed=true; pending.Clear(); savedCache.Clear(); strikes.Clear(); strikeIndex.Clear(); indexedStrikes=0; buildStrikes.Clear(); shapeStrikes.Clear(); sizeStrikes.Clear(); Debug.LogError("[HybridLoad] Original save protected: "+e); }
        }
        // A tile owns exactly 64 x 64 Density columns. Never round a hole boundary.
        static bool TryHoleBounds(Terrain t, double x, double z, out int hx, out int hz, out int w, out int h) {
            hx=hz=w=h=0;
            if(!t || !t.isActiveAndEnabled || !t.terrainData || !t.drawHeightmap) return false;
            var d=t.terrainData; var a=t.GetPosition();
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
        bool TileReady(SavedPatch item) {
            foreach(var t in Terrain.activeTerrains)
                if(TryHoleBounds(t,item.x,item.z,out _,out _,out _,out _)) return true;
            return false;
        }
        void LoadOne() {
            if(loadFailed || pending.Count==0 || Time.unscaledTime<nextLoad) return;
            nextLoad=Time.unscaledTime+0.15f;
            SavedPatch item=null;
            foreach(var entry in pending) if(TileReady(entry.Value) && (!restoreRetry.TryGetValue(entry.Key,out float retry) || Time.unscaledTime>=retry)) { item=entry.Value; break; }
            if(item==null) return;
            RestoreSavedPatch(item);
        }
        bool RestoreSavedPatch(SavedPatch item) {
            var address=new Vector2Int(item.x,item.z);
            if(loadFailed || !TileReady(item)) return false;
            if(restoreRetry.TryGetValue(address,out float retry) && Time.unscaledTime<retry) return false;
            var go=new GameObject("Hybrid Patch State"); go.transform.SetParent(transform,false);
            var w=go.AddComponent<HybridDensityPatchProbe>(); w.worker=true; w.owner=this;
            w.CreatePatch(false,new Vector3(item.x+8,item.baseY,item.z+8),item);
            if(!w.patch) { Destroy(go); restoreRetry[address]=Time.unscaledTime+2f; return false; }
            patches.Add(w); pending.Remove(address); restoreRetry.Remove(address);
            // Refresh adjacent meshes after their shared boundary becomes internal.
            foreach(var n in patches) {
                var o=WorldCoordinates.DensityOrigin(n.activeKey);
                if(Math.Abs(o.x-item.x)+Math.Abs(o.z-item.z)>16) continue;
                if(n==w) continue;
                var root=new GameObject("Hybrid Density Patch"); root.SetActive(false); root.transform.SetParent(n.transform,false); root.transform.position=n.patch.transform.position;
                var output=new List<Mesh>();
                try { n.BuildGeometry(n.activeField,n.activeKey,n.activeBaseY,n.activeTopY,root,output); n.patch.SetActive(false); Destroy(n.patch); foreach(var m in n.meshes) if(m) Destroy(m); n.meshes.Clear(); n.meshes.AddRange(output); n.patch=root; root.SetActive(true); }
                catch(Exception e) { Destroy(root); foreach(var m in output) if(m) Destroy(m); Debug.LogError("[HybridLoad] Boundary refresh failed: "+e); }
            }
            Physics.SyncTransforms(); Debug.Log($"[HybridLoad] Restored patch {item.x}, {item.z}; pending {pending.Count}");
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
            if(loadFailed || string.IsNullOrEmpty(savePath)) return;
            try {
                if(wait && saveTask!=null) { try { saveTask.GetAwaiter().GetResult(); } catch { saveDirty=true; } saveTask=null; }
                PollSave();
                if(saveTask!=null || !saveDirty) return;
                foreach(var w in new List<HybridDensityPatchProbe>(dirtyPatches)) CachePatch(w);
                dirtyPatches.Clear();
                var snapshot=new SavedWorld { scene=saveScene };
                snapshot.patches.AddRange(savedCache.Values);
                for(int i=0;i<strikes.Count;i++) snapshot.operations.Add(new SavedStrike { position=strikes[i],build=buildStrikes[i],shape=shapeStrikes[i].ToString(),size=sizeStrikes[i] });
                var path=savePath;
                saveDirty=false;
                saveTask=Task.Run(()=> {
                    // JsonUtility supports background serialization of detached plain data.
                    string temp=path+".tmp";
                    File.WriteAllText(temp,JsonUtility.ToJson(snapshot));
                    if(File.Exists(path)) File.Replace(temp,path,path+".bak"); else File.Move(temp,path);
                });
                if(wait) { saveTask.GetAwaiter().GetResult(); PollSave(); }
            } catch(Exception e) { saveDirty=true; Debug.LogError("[HybridSave] Save failed: "+e); }
        }
        void ShutdownSave() {
            if(worker || shuttingDown) return;
            shuttingDown=true;
            SaveWorld(true);
        }
        void OnApplicationQuit() { ShutdownSave(); }
        void OnApplicationPause(bool paused) { if(paused && !worker) SaveWorld(true); }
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
        sealed class TileLease {
            public int count;
            public Material original, material;
            public float pixelError;
            public int maximumLOD;
            public bool holesCompression;
        }
        internal static int ActiveTileCount => leases.Count;
        internal static int ActivePatchCount { get { int n=0; foreach(var l in leases.Values) n+=l.count; return n; } }
        static readonly Dictionary<Terrain,TileLease> leases = new Dictionary<Terrain,TileLease>();
        TileLease lease;
        Terrain terrain;
        TerrainData data;
        bool[,] original;
        int hx, hz, holeResolution;
        readonly List<Mesh> meshes = new List<Mesh>();
        GameObject patch;
        // Only sections with actual replacement geometry may own cave volume.
        GameObject cachedReplacementRoot;
        readonly List<Bounds> cachedReplacementBounds = new List<Bounds>();
        public void CollectCaveReplacementBounds(List<Bounds> result) {
            if (!worker || !patch || !patch.activeInHierarchy || activeField == null) return;
            if (cachedReplacementRoot == patch) { result.AddRange(cachedReplacementBounds); return; }
            cachedReplacementBounds.Clear();
            var o = WorldCoordinates.DensityOrigin(activeKey);
            foreach (Transform child in patch.transform) {
                const string prefix = "Density section ";
                if (!child.name.StartsWith(prefix) || !int.TryParse(child.name.Substring(prefix.Length), out int y)) continue;
                var collider = child.GetComponent<MeshCollider>();
                if (!collider || !collider.enabled || !collider.sharedMesh || collider.sharedMesh.vertexCount == 0) continue;
                var bounds = new Bounds(new Vector3((float)o.x+8, activeBaseY+y+8, (float)o.z+8), Vector3.one*16);
                cachedReplacementBounds.Add(bounds);
            }
            cachedReplacementRoot = patch;
            result.AddRange(cachedReplacementBounds);
        }
        DensitySurfaceField activeField;
        DensityWorldConfig activeConfig;
        WorldChunkKey activeKey;
        int activeBaseY, activeTopY, digCount;
        Material material;
        Material originalTerrainMaterial, testTerrainMaterial;
        void Start() { if(!worker) LoadIndex(); }
        void Update()
        {
            if(worker || shuttingDown) return;
            PollSave();
            if(Time.unscaledTime>=nextSave) { nextSave=Time.unscaledTime+5f; SaveWorld(); }
            if(Keyboard.current!=null && Keyboard.current.f9Key.wasPressedThisFrame) { SaveWorld(); return; }
            var keyboard=Keyboard.current;
            if(keyboard!=null) {
                var nextShape=brushShape;
                if(keyboard.digit1Key.wasPressedThisFrame) nextShape=DensityBrushShape.Hemisphere;
                else if(keyboard.digit2Key.wasPressedThisFrame) nextShape=DensityBrushShape.Sphere;
                else if(keyboard.digit3Key.wasPressedThisFrame) nextShape=DensityBrushShape.SmoothCube;
                else if(keyboard.digit4Key.wasPressedThisFrame) nextShape=DensityBrushShape.SharpCube;
                if(nextShape!=brushShape) { brushShape=nextShape; Debug.Log("[HybridBrush] "+brushShape); }
            }
            for(int i=patches.Count-1;i>=0;i--) {
                var w=patches[i];
                if(!w || !w.patch || !w.terrain || !w.terrain.isActiveAndEnabled || w.terrain.terrainData!=w.data || w.data.holesResolution!=w.holeResolution) {
                    if(w) { if(w.activeField!=null) { var saved=Capture(w); pending[new Vector2Int(saved.x,saved.z)]=saved; savedCache[new Vector2Int(saved.x,saved.z)]=saved; dirtyPatches.Remove(w); saveDirty=true; } w.Restore(); Destroy(w.gameObject); }
                    patches.RemoveAt(i);
                    SaveWorld();
                }
            }
            if(Unlimited.RuntimePerformance.IsOpen) { BrushPreview.Hide(); LoadOne(); return; }
            bool preview=false; // Disable destructive preview/reset hotkey in diagnostic builds.
            var mobileControls = global::MobileTouchControls.Active;
            bool mobileInput = Application.isMobilePlatform || mobileControls != null;
            Vector2? digPosition = null;
            bool dig = mobileInput ? mobileControls != null && mobileControls.ConsumeDig(out digPosition) : Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
            bool build = mobileInput ? mobileControls != null && mobileControls.ConsumeBuild() : Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;
            if (mobileControls != null) {
                switch (mobileControls.ConsumeBrush()) {
                    case 0: brushShape = DensityBrushShape.Hemisphere; break;
                    case 1: brushShape = DensityBrushShape.Sphere; break;
                    case 2: brushShape = DensityBrushShape.SmoothCube; break;
                    case 3: brushShape = DensityBrushShape.SharpCube; break;
                }
            }
            if (build) dig = false;
            if(preview && (patches.Count>0 || strikes.Count>0 || pending.Count>0)) { dirtyPatches.Clear(); ClearPatches(); pending.Clear(); savedCache.Clear(); saveDirty=true; SaveWorld(true); return; }
            if(!preview && !dig && !build) { UpdateBrushPreview(); LoadOne(); return; }
            BrushPreview.Hide();
            var cam=FindPlayerCamera(); if(!cam) { Debug.LogWarning("[HybridDig] No player camera"); return; }
            Vector3? targetPoint=null;
            if(!preview) {
                Ray actionRay = dig && digPosition.HasValue ? cam.ScreenPointToRay(digPosition.Value) : new Ray(cam.transform.position, cam.transform.forward);
                if (!TryBrushTarget(actionRay, out var point, out var tree)) return;
                if (tree != null) { if (dig) tree.Hit(); return; }
                DigAcross(point,build); return;
            }
            var go=new GameObject("Hybrid Patch State"); go.transform.SetParent(transform,false);
            var next=go.AddComponent<HybridDensityPatchProbe>(); next.worker=true; next.owner=this;
            next.CreatePatch(preview,targetPoint);
            if(next.patch) { patches.Add(next); Debug.Log($"[HybridWorld] Active patches: {patches.Count}"); }
            else Destroy(go);
        }
        readonly RaycastHit[] brushHits = new RaycastHit[64];
        bool TryBrushTarget(Ray ray, out Vector3 point, out Unlimited.Vegetation.TreeDamagePreview tree) {
            point=default; tree=null;
            int count=Physics.RaycastNonAlloc(ray,brushHits,12f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            var hits=brushHits;
            if(count==brushHits.Length) { hits=Physics.RaycastAll(ray,12f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore); count=hits.Length; }
            float nearest=float.PositiveInfinity;
            for(int i=0;i<count;i++) {
                var hit=hits[i]; if(hit.distance>=nearest || !hit.collider) continue;
                var candidate=hit.collider.GetComponentInParent<Unlimited.Vegetation.TreeDamagePreview>();
                bool valid=candidate!=null || hit.collider is TerrainCollider || hit.collider.GetComponentInParent<Unlimited.Caves.CaveReplacementClip>() != null;
                if(!valid) foreach(var w in patches) if(w.patch && hit.collider.transform.IsChildOf(w.patch.transform)) { valid=true; break; }
                if(!valid) continue;
                nearest=hit.distance; point=hit.point; tree=candidate;
            }
            return !float.IsPositiveInfinity(nearest);
        }
        void UpdateBrushPreview() {
            var cam=FindPlayerCamera();
            if(!cam || !TryBrushTarget(new Ray(cam.transform.position,cam.transform.forward),out var point,out var tree) || tree!=null) { BrushPreview.Hide(); return; }
            BrushPreview.Show(point,brushShape,BrushSize());
        }
        void ClearPatches() {
            foreach(var w in patches) if(w) { w.Restore(); Destroy(w.gameObject); }
            patches.Clear(); strikes.Clear(); strikeIndex.Clear(); indexedStrikes=0; buildStrikes.Clear(); shapeStrikes.Clear(); sizeStrikes.Clear(); safetyFrames=0;
        }
        void CreatePatch(bool preview, Vector3? targetPoint, SavedPatch snapshot=null)
        {
            try {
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
                foreach(bool solid in saved) if(!solid) throw new Exception("Existing hole in test area");
                if (!TryBuild(key, null, snapshot)) throw new Exception("Missing heights");
                original=saved;
                if(leases.TryGetValue(terrain,out lease)) { lease.count++; }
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
                lease=new TileLease { count=1, original=originalTerrainMaterial, material=testTerrainMaterial, pixelError=terrain.heightmapPixelError, maximumLOD=terrain.heightmapMaximumLOD, holesCompression=data.enableHolesTextureCompression };
                leases.Add(terrain,lease);
                // Preserve original terrain LOD settings.
                data.enableHolesTextureCompression=false;
                }
                patch.SetActive(true);
                data.SetHoles(hx,hz,new bool[h,w]);
                terrain.Flush();
                lease.material.SetTexture("_HybridHoleTexture",data.holesTexture);
                terrain.materialTemplate=lease.material;
                foreach(bool solid in data.GetHoles(hx,hz,w,h)) if(solid) throw new Exception("Hole readback failed");
                Physics.SyncTransforms();
                var center=new Vector3((float)o.x+8, data.size.y+pos.y+100, (float)o.z+8);
                bool hit=false;
                foreach(var r in Physics.RaycastAll(center,Vector3.down,data.size.y+200)) {
                    if(r.collider.transform.IsChildOf(patch.transform)) hit=true;
                    if(r.collider is TerrainCollider) throw new Exception("Terrain collider still present inside hole: "+r.collider.name);
                }
                if(!hit && preview) throw new Exception("Density collider raycast failed");
                Debug.Log($"[HybridTerrainHole] PASS: {w} x {h} hole, density collider hit; F8 restores terrain");
            } catch(Exception e) { Restore(); Debug.LogError("[HybridTerrainHole] FAIL: "+e); }
        }
        HybridDensityPatchProbe FindPatch(double3 o) {
            foreach(var w in patches) if(w && w.patch) {
                var q=WorldCoordinates.DensityOrigin(w.activeKey);
                if(q.x==o.x && q.z==o.z) return w;
            }
            return null;
        }
        void DigAcross(Vector3 p, bool build) {
            using var timing = Unlimited.DigTiming.Strike(p, build, patches.Count, strikes.Count);
            var added=new List<HybridDensityPatchProbe>();
            var affected=new List<HybridDensityPatchProbe>();
            var backups=new List<List<SurfacePoint>[]>();
            var oldFields=new List<DensitySurfaceField>();
            var oldMasks=new List<Vector3Int[]>();
            var oldBases=new List<int>(); var oldTops=new List<int>();
            var roots=new List<GameObject>();
            var outputs=new List<List<Mesh>>();
            var partials=new List<bool>();
            var dirtyMin=new List<float>(); var dirtyMax=new List<float>();
            var debris = new List<Vector3>();
            Material debrisMaterial = null;
            try {
                var size=BrushSize();
                float reach=size.x+1f;
                int x0=Mathf.FloorToInt((p.x-reach)/16), x1=Mathf.FloorToInt((p.x+reach)/16);
                int z0=Mathf.FloorToInt((p.z-reach)/16), z1=Mathf.FloorToInt((p.z+reach)/16);
                // Restore every saved column touched by the brush before starting the edit transaction.
                for(int x=x0;x<=x1;x++) for(int z=z0;z<=z1;z++) {
                    var address=new Vector2Int(x*16,z*16);
                    if(!pending.TryGetValue(address,out var snapshot)) continue;
                    if(RestoreSavedPatch(snapshot)) continue;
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
                    return;
                }
                for(int x=x0;x<=x1;x++) for(int z=z0;z<=z1;z++) {
                    var o=new double3(x*16,0,z*16);
                    if(FindPatch(o)) continue;
                    var go=new GameObject("Hybrid Patch State"); go.transform.SetParent(transform,false);
                    var w=go.AddComponent<HybridDensityPatchProbe>(); w.worker=true; w.owner=this;
                    using (Unlimited.DigTiming.Measure("createPatch")) w.CreatePatch(false,new Vector3(x*16+8,p.y,z*16+8));
                    if(!w.patch) { Destroy(go); throw new Exception("Neighbour patch unavailable"); }
                    patches.Add(w); added.Add(w);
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
                        if(Mathf.Abs(ac.x-c.x)+Mathf.Abs(ac.z-c.z)<=16.01f) { boundaryChanged=true; break; }
                    }
                    if(!boundaryChanged && (Mathf.Abs(p.x-c.x)>12+size.x || Mathf.Abs(p.z-c.z)>12+size.x)) continue;
                    var backupTimer = Unlimited.DigTiming.Measure("backup");
                    var cache=w.activeField.surfaceCache;
                    var backup=new List<SurfacePoint>[cache.Length];
                    for(int i=0;i<cache.Length;i++) if(cache[i]!=null) backup[i]=new List<SurfacePoint>(cache[i]);
                    affected.Add(w); backups.Add(backup);
                    oldMasks.Add(w.activeField.CopySharpCells()); oldFields.Add(w.activeField); oldBases.Add(w.activeBaseY); oldTops.Add(w.activeTopY);
                    backupTimer.Dispose();
                    Unlimited.DigTiming.Count("affected",1);
                    using (Unlimited.DigTiming.Measure("brush")) w.ApplyStrike(p,build,brushShape,size);
                    if (!build && debrisEnabled) {
                        debrisMaterial = w.material;
                        CollectRemoved(w, backup, oldBases[oldBases.Count-1], p, size.x, debris);
                    }
                    var root=new GameObject("Hybrid Density Patch"); root.SetActive(false);
                    root.transform.SetParent(w.transform,false); root.transform.position=new Vector3(c.x,w.activeBaseY,c.z);
                    roots.Add(root); var output=new List<Mesh>(); outputs.Add(output);
                    // Range changes may shift local coordinates or import new cave density: retain full rebuild.
                    bool partial=!boundaryChanged && w.activeBaseY==oldBases[oldBases.Count-1] && w.activeTopY==oldTops[oldTops.Count-1];
                    float margin=size.x*(brushShape==DensityBrushShape.Hemisphere?1.5f:1f)+4f;
                    float lo=p.y-margin-w.activeBaseY, hi=p.y+margin-w.activeBaseY;
                    partials.Add(partial); dirtyMin.Add(lo); dirtyMax.Add(hi);
                    using (Unlimited.DigTiming.Measure("geometry")) w.BuildGeometry(w.activeField,w.activeKey,w.activeBaseY,w.activeTopY,root,output,partial?lo:float.NegativeInfinity,partial?hi:float.PositiveInfinity,partial);
                }
                for(int i=0;i<affected.Count;i++) {
                    var w=affected[i]; var old=w.patch; old.SetActive(false);
                    // Keep untouched section objects and their already cooked colliders.
                    var retained=new HashSet<Mesh>();
                    if(partials[i]) {
                        var keep=new List<Transform>();
                        foreach(Transform child in old.transform) {
                            const string prefix="Density section ";
                            if(child.name.StartsWith(prefix) && int.TryParse(child.name.Substring(prefix.Length),out int y) && !SectionIntersects(y,dirtyMin[i],dirtyMax[i])) keep.Add(child);
                        }
                        foreach(var child in keep) {
                            child.SetParent(roots[i].transform,false);
                            foreach(var filter in child.GetComponentsInChildren<MeshFilter>(true)) if(filter.sharedMesh) retained.Add(filter.sharedMesh);
                        }
                    }
                    w.patch=roots[i]; w.cachedReplacementRoot=null; w.patch.SetActive(true); Destroy(old);
                    foreach(var m in w.meshes) if(m && !retained.Contains(m)) Destroy(m);
                    w.meshes.Clear(); w.meshes.AddRange(retained); w.meshes.AddRange(outputs[i]);
                }
                foreach(var w in affected) dirtyPatches.Add(w);
                saveDirty=true;
                strikes.Add(p); buildStrikes.Add(build); shapeStrikes.Add(brushShape); sizeStrikes.Add(size); using (Unlimited.DigTiming.Measure("physicsSync")) Physics.SyncTransforms();
                if(build) { lastBuildBrush=p; lastBuildExtent=size.x; safetyFrames=3; LiftPlayerAboveBuild(p); }
                if (!build && debrisEnabled && debris.Count > 0) {
                    try { TriangularDigDebris.Emit(debris, p, debrisMaterial, debrisPerHit, debrisPickupDelay, debrisPickupSpeed, FindPlayerCamera()); }
                    catch(Exception effectError) { Debug.LogWarning("[DigDebris] " + effectError.Message); }
                }
                if (!build) {
                    var caveWorld = FindFirstObjectByType<Unlimited.Caves.UndergroundCaveWorld>();
                    if (caveWorld) caveWorld.NotifyDig(p);
                }
                Debug.Log($"[HybridDig] PASS: {(build ? "build" : "dig")} strike {strikes.Count}, active patches {patches.Count}");
            } catch(Exception e) {
                for(int i=0;i<affected.Count;i++) { var w=affected[i]; w.activeField=oldFields[i]; w.activeField.RestoreSharpCells(oldMasks[i],0); w.activeBaseY=oldBases[i]; w.activeTopY=oldTops[i]; w.activeConfig.height=w.activeField.H; var cache=w.activeField.surfaceCache; for(int j=0;j<cache.Length;j++) cache[j]=backups[i][j]; }
                foreach(var root in roots) if(root) Destroy(root);
                foreach(var output in outputs) foreach(var m in output) if(m) Destroy(m);
                foreach(var w in added) { patches.Remove(w); w.Restore(); Destroy(w.gameObject); }
                Debug.LogError("[HybridDig] Cross-boundary rebuild failed: "+e);
            }
        }
        static bool SolidAt(List<SurfacePoint> column, float y) {
            if (column == null) return false;
            float nearest = float.PositiveInfinity;
            bool solid = false;
            foreach (var point in column) {
                if (point.y < y || point.y >= nearest) continue;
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
        void EnsureVerticalRange(float worldY, float extent)
        {
            int bottom=Mathf.Min(activeBaseY, Mathf.FloorToInt((worldY-Mathf.Max(20f,extent+2f))/16f)*16);
            int top=Mathf.Max(activeTopY, Mathf.CeilToInt((worldY+Mathf.Max(20f,extent+2f))/16f)*16);
            if(bottom==activeBaseY && top==activeTopY) return;
            int shift=activeBaseY-bottom;
            var old=activeField;
            activeConfig.height=top-bottom+1;
            var next=new DensitySurfaceField(activeConfig);
            for(int i=0;i<old.surfaceCache.Length;i++) {
                var column=old.surfaceCache[i];
                if(column==null) continue;
                var copy=new List<SurfacePoint>(column.Count);
                foreach(var point in column) {
                    var q=point;
                    // Extend the original solid substrate downward, not an artificial cavity.
                    if(!(q.kind==SurfaceKind.Ceiling && q.y==0f)) q.y+=shift;
                    copy.Add(q);
                }
                next.surfaceCache[i]=copy;
            }
            next.RestoreSharpCells(old.CopySharpCells(),shift);
            int previousBottom=activeBaseY;
            activeField=next; activeBaseY=bottom; activeTopY=top;
            if(bottom<previousBottom) ImportCaveDensity(next,activeKey,bottom,bottom,previousBottom-1);
            Debug.Log($"[HybridDensity] Vertical range expanded: {bottom} .. {top} m");
        }
        void ApplyStrike(Vector3 p, bool build, DensityBrushShape shape, Vector2 size) {
            var center=patch.transform.position;
            if(Mathf.Abs(p.x-center.x)>12+size.x || Mathf.Abs(p.z-center.z)>12+size.x) return;
            EnsureVerticalRange(p.y,size.x*(shape==DensityBrushShape.Hemisphere?1.5f:1f));
            var local=p-new Vector3(center.x,activeBaseY,center.z);
            var operation=new DensityDigOperation(activeField,activeConfig);
            DensityDigResult result;
            if(shape==DensityBrushShape.SmoothCube || shape==DensityBrushShape.SharpCube) {
                var box=new Bounds(local,Vector3.one*(size.x*2f));
                float rounding=shape==DensityBrushShape.SmoothCube?size.y:0f;
                result=build?operation.BuildBox(box,rounding):operation.DigBox(box,rounding);
            } else {
                if(shape==DensityBrushShape.Hemisphere) local.y+=build?-size.x*0.5f:size.x*0.5f;
                result=build?operation.BuildSphere(local,size.x):operation.DigSphere(local,size.x);
            }
            activeField.MarkBrushCells(result,shape==DensityBrushShape.SharpCube);
        }
        static Camera FindPlayerCamera()
        {
            foreach (var player in UnityEngine.Object.FindObjectsByType<global::PlayerController>(FindObjectsSortMode.None))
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
            if(original!=null && data && data.holesResolution==holeResolution) { data.SetHoles(hx,hz,original); if(terrain && terrain.terrainData==data) terrain.Flush(); }
            original=null;
            if(lease!=null) {
                if(--lease.count==0) {
                    if(terrain) {
                        terrain.heightmapPixelError=lease.pixelError; terrain.heightmapMaximumLOD=lease.maximumLOD;
                        if(data && terrain.terrainData==data) data.enableHolesTextureCompression=lease.holesCompression;
                        if(terrain.materialTemplate==lease.material) terrain.materialTemplate=lease.original;
                    }
                    if(!ReferenceEquals(terrain,null)) leases.Remove(terrain);
                    if(lease.material) Destroy(lease.material);
                } else if(terrain && data && terrain.terrainData==data) {
                    terrain.Flush(); lease.material.SetTexture("_HybridHoleTexture",data.holesTexture);
                }
                lease=null;
            } else if(testTerrainMaterial) Destroy(testTerrainMaterial);
            testTerrainMaterial=null; originalTerrainMaterial=null;
            if(patch) { patch.SetActive(false); Destroy(patch); }
            patch=null;
            foreach(var m in meshes) if(m) Destroy(m);
            meshes.Clear();
            if(material) Destroy(material); material=null;
            terrain=null; data=null; activeField=null; activeConfig=null; digCount=0;
        }
        void OnDisable() {
            if(worker) {
                if(owner && owner.dirtyPatches.Contains(this)) owner.CachePatch(this);
                Restore();
            } else { BrushPreview.Hide(); ShutdownSave(); ClearPatches(); }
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
        void OnGUI() {
            if(worker || string.IsNullOrEmpty(seamStatus) || Time.unscaledTime > seamStatusUntil) return;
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
            foreach(var w in FindObjectsByType<HybridDensityPatchProbe>(FindObjectsSortMode.None)) if(!w.worker && !w.shuttingDown) { w.ReportSeam(); return; }
            throw new InvalidOperationException("No active hybrid world controller");
        }
        internal static void DensityRenderers(List<Renderer> result) { foreach(var w in FindObjectsByType<HybridDensityPatchProbe>(FindObjectsSortMode.None))if(w.worker&&w.patch)result.AddRange(w.patch.GetComponentsInChildren<Renderer>()); }
        Mesh ClipAndStitch(Mesh source,double3 origin,int baseY,out Mesh seam)
        {
            seam=null;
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
                    if(vertical && owner.FindPatch(origin+new double3(q.x<0?-16:16,0,0))) vertical=false;
                    if(horizontal && owner.FindPatch(origin+new double3(0,0,q.z<0?-16:16))) horizontal=false;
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
            for(int i=0;i<indices.Length;i+=3) {
                var poly=new List<Vector3>{input[indices[i]],input[indices[i+1]],input[indices[i+2]]};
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
                    if(owner && ((vertical && owner.FindPatch(origin+new double3(a.x<0?-16:16,0,0))) || (horizontal && owner.FindPatch(origin+new double3(0,0,a.z<0?-16:16))))) continue;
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
                    if(outward==Vector3.zero || (owner && owner.FindPatch(origin+new double3(outward.x*16,0,outward.z*16)))) continue;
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
            if(triangles.Count==0)return null;
            // Report the actual outer edge coverage of each generated section.
            float[] coverage=new float[4];
            var edgeCounts=new Dictionary<(int,int),int>();
            for(int i=0;i<triangles.Count;i+=3) for(int j=0;j<3;j++) {
                int a=triangles[i+j], b=triangles[i+(j+1)%3]; var e=(Math.Min(a,b),Math.Max(a,b));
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
            if(st.Count>0){seam=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};seam.SetVertices(sv);seam.SetTriangles(st,0);seam.SetNormals(sn);seam.RecalculateBounds();}
            var mesh=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};mesh.SetVertices(vertices);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
        }
        bool TryBuild(WorldChunkKey key, Vector3? digPoint, SavedPatch snapshot=null)
        {
            const int pad=4, side=24;
            var origin=WorldCoordinates.DensityOrigin(key);
            var heights=new float[side,side];
            float low=float.PositiveInfinity, high=float.NegativeInfinity;
            if(snapshot==null) for(int x=0;x<side;x++) for(int z=0;z<side;z++)
            {
                var a=terrain.GetPosition(); var size=data.size;
                float u=(float)((origin.x+x-pad-a.x)/size.x), v=(float)((origin.z+z-pad-a.z)/size.z);
                float h;
                if(u>=0 && u<=1 && v>=0 && v<=1) h=data.GetInterpolatedHeight(u,v)+a.y;
                else if(!TerrainHeightSource.TrySample(new double3(origin.x+x-pad,0,origin.z+z-pad),default,out h)) return false;
                if(float.IsNaN(h)||float.IsInfinity(h)) return false;
                heights[x,z]=h; low=Mathf.Min(low,h); high=Mathf.Max(high,h);
            }
            int baseY=snapshot!=null?snapshot.baseY:Mathf.FloorToInt(low/16)*16-16;
            int topY=snapshot!=null?snapshot.topY:Mathf.CeilToInt(high/16)*16+16;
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
            activeField=field; activeConfig=config; activeKey=key; activeBaseY=baseY; activeTopY=topY;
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
            Debug.Log("[HybridMaterial] Density uses "+material.shader.name);
            return BuildGeometry(field,key,baseY,topY,patch,meshes);
        }
        // Experimental: only seed virgin density, never overwrite saved/player-edited columns.
        void ImportCaveDensity(DensitySurfaceField field, WorldChunkKey key, int baseY, int fromY, int toY)
        {
            var world=FindFirstObjectByType<Unlimited.Caves.UndergroundCaveWorld>();
            if(!world || !world.experimentalImportCaveDensity || toY<=fromY) return;
            var origin=WorldCoordinates.DensityOrigin(key);
            int runs=0;
            for(int x=0;x<24;x++) for(int z=0;z<24;z++) {
                var column=field.surfaceCache[field.IDX(x,z)];
                if(column==null || column.Count<2) continue;
                float wx=field.GridToWorldX(x), wz=field.GridToWorldZ(z);
                float previous=0, start=0; bool valid=false, open=false;
                for(int y=fromY;y<=toY;y++) {
                    var status=world.SampleWorldDensity(new Vector3((float)origin.x+8+wx,y,(float)origin.z+8+wz),out float d);
                    if(status==Unlimited.Caves.UndergroundCaveWorld.DensityStatus.Outside) d=1;
                    else if(status!=Unlimited.Caves.UndergroundCaveWorld.DensityStatus.Known) { valid=false; open=false; continue; }
                    if(valid && previous>=0 && d<0) { start=y-1+Mathf.Clamp01(previous/(previous-d)); open=true; }
                    if(valid && previous<0 && d>=0 && open) {
                        float end=y-1+Mathf.Clamp01(previous/(previous-d));
                        // Only subtract a fully bounded void from a virgin solid interval.
                        for(int i=0;i+1<column.Count;i++) {
                            var a=column[i]; var b=column[i+1];
                            if(a.kind!=SurfaceKind.Ceiling || b.kind!=SurfaceKind.Top || start-baseY<=a.y || end-baseY>=b.y) continue;
                            column.Insert(i+1,new SurfacePoint{y=start-baseY,kind=SurfaceKind.Top,realX=wx,realZ=wz});
                            column.Insert(i+2,new SurfacePoint{y=end-baseY,kind=SurfaceKind.Ceiling,realX=wx,realZ=wz});
                            runs++; break;
                        }
                        open=false;
                    }
                    previous=d; valid=true;
                }
            }
            if(runs>0) Debug.Log($"[CaveDensity] live import origin={origin}; range={fromY}..{toY}; voidRuns={runs}");
        }
        static bool SectionIntersects(int y,float lo,float hi) => y<=hi && y+16>=lo;
        bool BuildGeometry(DensitySurfaceField field, WorldChunkKey key, int baseY, int topY, GameObject root, List<Mesh> output, float dirtyLo=float.NegativeInfinity, float dirtyHi=float.PositiveInfinity, bool partial=false)
        {
            using var profile = Unlimited.RuntimePerformance.MeasureDensity();
            const int pad=4;
            var origin=WorldCoordinates.DensityOrigin(key);
            int vertices=0, triangles=0, sections=0;
            using(var pipeline=new DensityMeshPipeline(field))
            {
                for(int y=16;y<topY-baseY;y+=16)
                {
                    if(!SectionIntersects(y,dirtyLo,dirtyHi)) continue;
                    Debug.Log($"[HybridDensityPatch] MESH: section y={y}");
                    Unlimited.DigTiming.Count("sections",1);
                    Mesh mesh; using (Unlimited.DigTiming.Measure("mesh")) mesh=pipeline.BuildChunkMesh(pad-2,y,pad-2,pad+18,y+16,pad+18);
                    if(!mesh) continue;
                    Mesh clipped, seam; using (Unlimited.DigTiming.Measure("stitch")) clipped=ClipAndStitch(mesh,origin,baseY,out seam);
                    Destroy(mesh);
                    mesh=clipped;
                    if(!mesh) continue;
                    output.Add(mesh);
                    {
                        foreach(var v in mesh.vertices) if(float.IsNaN(v.x)||float.IsNaN(v.y)||float.IsNaN(v.z)||float.IsInfinity(v.x)||float.IsInfinity(v.y)||float.IsInfinity(v.z)) throw new Exception("Non-finite vertex");
                        vertices+=mesh.vertexCount; triangles+=(int)mesh.GetIndexCount(0)/3; sections++;
                    var child=new GameObject("Density section "+y);
                        child.transform.SetParent(root.transform,false);
                        child.AddComponent<MeshFilter>().sharedMesh=mesh;
                        child.AddComponent<MeshRenderer>().sharedMaterial=material;
                        using (Unlimited.DigTiming.Measure("colliderAssign")) child.AddComponent<MeshCollider>().sharedMesh=mesh;
                        if(seam) {
                            output.Add(seam);
                            var closure=new GameObject("Visual seam closure");
                            closure.transform.SetParent(child.transform,false);
                            closure.AddComponent<MeshFilter>().sharedMesh=seam;
                            var sr=closure.AddComponent<MeshRenderer>(); sr.sharedMaterial=material; sr.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                        }
                    }
                }
            }
            if(!partial && (vertices==0||triangles==0)) throw new Exception("No surface geometry generated");
            Debug.Log($"[HybridDensityPatch] PASS: 16 x 16 footprint, {sections} surface sections, {vertices} vertices, {triangles} triangles; preview mesh prepared");
            return true;
        }
    }
}
