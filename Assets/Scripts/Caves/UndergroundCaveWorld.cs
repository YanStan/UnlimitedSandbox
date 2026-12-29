using System.Collections.Generic;
using UnityEngine;
using Unity.Jobs;
using Unity.Mathematics;
using Unlimited.HybridWorld;
namespace Unlimited.Caves {
public sealed partial class UndergroundCaveWorld : MonoBehaviour {
 public Transform player; public Material material; public Mesh[] meshes; public int[] masks; public int seed=12345; public float roofClearance=10, loadRadius=50, unloadRadius=50; public int maxLoadsPerFrame=4; public bool debugForce; public float debugDepth=100;
 static readonly Vector3Int[] D={Vector3Int.right,Vector3Int.left,Vector3Int.up,Vector3Int.down,new Vector3Int(0,0,1),new Vector3Int(0,0,-1)};
 struct Variant {public Mesh mesh; public Quaternion rotation; public int mask;}
 readonly List<Variant>[] variants=new List<Variant>[64]; readonly Dictionary<Vector3Int,GameObject> active=new Dictionary<Vector3Int,GameObject>(); readonly List<Vector3Int> wanted=new List<Vector3Int>(); readonly List<Vector3Int> remove=new List<Vector3Int>(); float next, report; Material owned; readonly HashSet<Vector3Int> rejected=new HashSet<Vector3Int>(); readonly List<Vector3Int> forget=new List<Vector3Int>(); readonly Dictionary<Vector3Int,float> retry=new Dictionary<Vector3Int,float>(); bool lastDebug; float lastDepth;
 // Step119.3: authored source meshes are immutable during Play Mode.
 // A single global worker avoids cooking the same shared mesh twice, even
 // if more than one UndergroundCaveWorld uses the same library.
 struct SourceColliderBakeJob1193 : IJob {
  public EntityId meshId;
  public void Execute(){Physics.BakeMesh(meshId,false);}
 }
 static readonly HashSet<Mesh> readySourceColliders1193=new HashSet<Mesh>();
 static Mesh sourceBaking1193;
 static JobHandle sourceBakeHandle1193;
 static bool sourceBakeRunning1193;
 static long sourceBakeStart1193;
 static int sourceBakeUsers1193;
 readonly HashSet<Vector3Int> waitingSourceColliders1193=new HashSet<Vector3Int>();

 [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
 static void ResetSourceBakes1193(){
  ReleaseSourceBakes1193();
  sourceBakeUsers1193=0;
 }
 void OnEnable(){sourceBakeUsers1193++;}
 static void ReleaseSourceBakes1193(){
  // Only scene/component teardown (or play-mode reset) may wait for a
  // running bake. Runtime streaming/teleport/eviction never calls this.
  if(sourceBakeRunning1193){
   using(Unlimited.DigTiming.Measure("1193.sourceBakeDrain"))sourceBakeHandle1193.Complete();
   sourceBakeRunning1193=false;
  }
  sourceBaking1193=null;
  sourceBakeHandle1193=default;
  sourceBakeStart1193=0;
  readySourceColliders1193.Clear();
 }
 static void PollSourceBake1193(){
  using var timing=Unlimited.DigTiming.Measure("1193.sourceBakePoll");
  if(sourceBakeRunning1193 && sourceBakeHandle1193.IsCompleted){
   sourceBakeHandle1193.Complete();
   if(sourceBaking1193)readySourceColliders1193.Add(sourceBaking1193);
   sourceBaking1193=null;
   sourceBakeRunning1193=false;
   sourceBakeHandle1193=default;
   Unlimited.DigTiming.Count("1193.sourceBakeFinished",1);
   // End-to-end queue latency (including the next main-thread poll),
   // not main-thread wall time and not the worker's own CPU measurement.
   if(sourceBakeStart1193!=0){
    long elapsed=System.Diagnostics.Stopwatch.GetTimestamp()-sourceBakeStart1193;
    int ms=(int)(elapsed*1000.0/System.Diagnostics.Stopwatch.Frequency);
    Unlimited.DigTiming.Count("1193.sourceBakeElapsedMs",ms);
   }
   sourceBakeStart1193=0;
  }
  Unlimited.DigTiming.StartupState("1193.sourceBakeInFlight",sourceBakeRunning1193?1:0);
  Unlimited.DigTiming.StartupState("1193.sourceBakeReadyMeshes",readySourceColliders1193.Count);
 }
 static bool SourceColliderReady1193(Mesh mesh){
  // The original collider path supports meshes imported as non-readable.
  // Do not send them to a worker: BakeMesh requires CPU geometry in Player.
  if(!mesh.isReadable){
   Unlimited.DigTiming.Count("1193.sourceBakeUnreadableFallback",1);
   return true;
  }
  if(readySourceColliders1193.Contains(mesh)){
   Unlimited.DigTiming.Count("1193.sourceBakeCacheHit",1);
   return true;
  }
  if(sourceBakeRunning1193)return false;
  using var timing=Unlimited.DigTiming.Measure("1193.sourceBakeSchedule");
  var job=new SourceColliderBakeJob1193{meshId=mesh.GetEntityId()};
  sourceBakeStart1193=System.Diagnostics.Stopwatch.GetTimestamp();
  sourceBakeHandle1193=job.Schedule();
  sourceBaking1193=mesh;
  sourceBakeRunning1193=true;
  JobHandle.ScheduleBatchedJobs();
  Unlimited.DigTiming.Count("1193.sourceBakeScheduled",1);
  Unlimited.DigTiming.StartupState("1193.sourceBakeInFlight",1);
  return false;
 }
 // Publish only after baking. Add MeshCollider BEFORE MeshFilter so Unity
 // cannot implicitly assign/cook a source mesh with different options.
 // The two-argument BakeMesh uses the same default options as this collider.
 void PublishModule1193(Vector3Int c,Variant v){
  using var createTiming=Unlimited.DigTiming.Measure("caveModuleCreate");
  var go=new GameObject("Underground "+c);
  go.SetActive(false);
  go.transform.SetParent(transform,false);
  go.transform.SetPositionAndRotation((Vector3)c*50+Vector3.one*25-v.rotation*(Vector3.one*25),v.rotation);
  using(Unlimited.DigTiming.Measure("caveModuleCollider")){
   var collider=go.AddComponent<MeshCollider>();
   collider.sharedMesh=v.mesh;
  }
  go.AddComponent<MeshFilter>().sharedMesh=v.mesh;
  go.AddComponent<MeshRenderer>().sharedMaterial=material;
  go.AddComponent<CaveReplacementClip>().Initialize(v.mesh,seams.Snapshots);
  using(Unlimited.DigTiming.Measure("1193.sourceColliderActivate"))go.SetActive(true);
  Unlimited.DigTiming.Count("caveModulesCreated",1);
  active.Add(c,go);GeometryRevision++;dirtyModules.Add(c);clipTopologyDirty=true;
  if(v.mask==5 && SurfaceReserved(c))AttachSurfaceMouth(go,c,v);
 }
 public void DescribeModule50(Vector3Int key,System.Text.StringBuilder log){
  active.TryGetValue(key,out var go);
  var mf=go?go.GetComponent<MeshFilter>():null;var mc=go?go.GetComponent<MeshCollider>():null;
  log.AppendLine($"  module={key} status={StreamingStatus} active={(bool)go} pending={wanted.Contains(key)} rejected={rejected.Contains(key)} retry={retry.ContainsKey(key)} verts={(mf&&mf.sharedMesh?mf.sharedMesh.vertexCount:0)} collider={(mc&&mc.enabled&&mc.sharedMesh)}");
 }
 public int ActiveModules => active.Count;
 public int PendingModules => wanted.Count;
 // Incremented after the actual mesh and collision are installed, not when
 // the module is requested. Consumers can immediately retry cave population.
 public int GeometryRevision {get;private set;}
 bool initialScanDone;
 internal bool CriticalSpawnReady75(Vector3 position,out string reason){
  reason=null;
  // A normal surface spawn must not wait for the cave graph, cave prewarm
  // or a far-away entrance. Existing density and floor checks protect holes.
  if(!TerrainHeightSource.TrySample(new double3(position.x,0,position.z),double3.zero,out float h))return true;
  // Surface prewarm is opportunistic. Its 75 m search is wider than the
  // startup route scheduler's safety footprint; waiting here can deadlock.
  // WorldStartupGate still checks the actual terrain/density/floor safety.
  if(position.y>=h-2f)return true;
  // A known module awaiting source collision close to the spawn is not
  // yet playable. Distant modules and ordinary surface spawns never gate.
  foreach(var cell in waitingSourceColliders1193)
   if(ModuleDistance(cell,position)<=5f){reason="Preparing nearby cave collider";return false;}
  // Only already present modules touching the player need finished cuts.
  // If the floor module is absent, PlayerController's actual floor probe
  // will keep the controller disabled until the cooked collider exists.
  foreach(var pair in active){
   if(ModuleDistance(pair.Key,position)>5f)continue;
   var go=pair.Value;
   if(!go||!go.activeInHierarchy){reason="Activating starting cave floor";return false;}
   if(dirtyModules.Contains(pair.Key)||pendingClips63.Contains(pair.Key)){
    reason="Finishing starting cave collision";return false;
   }
   var col=go.GetComponent<MeshCollider>();
   // A replaced module may intentionally have no collider; the player's
   // density floor probe validates its actual replacement in that case.
   if(col && col.enabled && !col.sharedMesh){reason="Preparing starting cave collider";return false;}
  }
  return true;
 }
 internal bool InitialSurfacesReady(out string reason){
  reason=null;
  if(!initialScanDone){reason="Planning cave surfaces";return false;}
  if(wanted.Count>0){reason="Loading cave modules ("+wanted.Count+")";return false;}
  foreach(var item in retry){
   var center=(Vector3)item.Key*50f+Vector3.one*25f;
   // A retry outside the available terrain is not initial playable geometry.
   if(player && ModuleDistance(item.Key,player.position)<=30f &&
    TerrainHeightSource.TrySample(new double3(center.x,0,center.z),double3.zero,out _)){
    reason="Resolving nearby cave modules";return false;
   }
  }
  if(clipTopologyDirty || pendingClips63.Count>0 || (repairModuleSeams && seams.HasPending)){
   reason="Finishing cave surfaces and seams";return false;
  }
  foreach(var pair in active){
   var go=pair.Value;
   if(!go||!go.activeInHierarchy){reason="Activating cave meshes";return false;}
   if(ResolveDensityCell(pair.Key,out var v)==DensityStatus.Known && v.mask==5 &&
      SurfaceReserved(pair.Key) && !HybridDensityPatchProbe.InitialRouteReady(pair.Key)){
    reason="Completing surface entrance";return false;
   }
  }
  return true;
 }
 public int ActiveColliders { get { int count=0; foreach(var go in active.Values) { if(!go || !go.activeInHierarchy) continue; var col=go.GetComponent<MeshCollider>(); if(col && col.enabled && col.sharedMesh) count++; } return count; } }
 public string StreamingStatus { get; private set; } = "Waiting for Play Mode";
 static int Face(Vector3 v){int best=0;for(int i=1;i<6;i++)if(Vector3.Dot(v,D[i])>Vector3.Dot(v,D[best]))best=i;return best;}
 // Dedicated entrances never participate in ordinary underground cell selection.
 internal const string EntranceExpansionPrefix="Expansion_Entrance_", BranchExpansionPrefix="Expansion_Branch_";
 internal static bool IsExpansionEntrance(Mesh m)=>m&&m.name.StartsWith(EntranceExpansionPrefix,System.StringComparison.Ordinal);
 internal static bool IsExpansionBranch(Mesh m)=>m&&m.name.StartsWith(BranchExpansionPrefix,System.StringComparison.Ordinal);
 public bool HasExpandedCaveLibrary { get { if(meshes!=null)foreach(var m in meshes)if(IsExpansionEntrance(m)||IsExpansionBranch(m))return true;return false; } }
 readonly List<Variant>[,] horizontal114=new List<Variant>[64,2];
 readonly List<Variant>[] expandedVariants=new List<Variant>[64];
 readonly List<Variant> dedicatedEntranceVariants=new List<Variant>();
 void Awake(){
  using var startupDiagnostic=Unlimited.StartupDiagnostics.Measure("UndergroundCaveWorld.Awake");
  experimentalImportCaveDensity=true;
  loadRadius=50f; unloadRadius=50f; caveDensityOverlap=.5f; digPrewarmRadius=50f;
  using(Unlimited.StartupDiagnostics.Measure("Caves.ResolveMaterial76"))ResolveCaveRockMaterial();
  using(Unlimited.StartupDiagnostics.Measure("Caves.LoadBakedDensity76"))LoadBakedDensity();
  for(int i=0;i<64;i++){variants[i]=new List<Variant>();expandedVariants[i]=new List<Variant>();horizontal114[i,0]=new List<Variant>();horizontal114[i,1]=new List<Variant>();}
  if(meshes==null||masks==null)return;
  int entryCount=0,branchCount=0;
  for(int i=0;i<Mathf.Min(meshes.Length,masks.Length);i++){
   var mesh=meshes[i];if(!mesh)continue;
   bool entrance=IsExpansionEntrance(mesh),branch=IsExpansionBranch(mesh);
   if(entrance||branch){
    if(!densityCache.ContainsKey(mesh)){Debug.LogError("[CaveExpansion] Missing bake for "+mesh.name+"; excluded from generation.",this);continue;}
    if(entrance)entryCount++;else branchCount++;
   }
   foreach(var f in D)foreach(var u in D){
    if(Vector3.Dot(f,u)!=0)continue;
    // Keep the authored top facing the surface; allow four yaw rotations only.
    if(u!=Vector3Int.up)continue;
    var q=Quaternion.LookRotation(f,u);int m=0;
    for(int k=0;k<6;k++)if((masks[i]&(1<<k))!=0)m|=1<<Face(q*D[k]);
    var v=new Variant{mesh=mesh,rotation=q,mask=m};
    if(entrance){if((m&12)==12)dedicatedEntranceVariants.Add(v);}
    else if(branch)expandedVariants[m].Add(v);
    else variants[m].Add(v);
    if((m&12)==0 && !entrance){int group=mesh.name.StartsWith("Cave114_0_")?0:mesh.name.StartsWith("Cave114_1_")?1:i&1;horizontal114[m,group].Add(v);}
   }
  }
  horizontal114Ready=true;
  for(int m=1;m<64;m++)if((m&12)==0 && (horizontal114[m,0].Count==0 || horizontal114[m,1].Count==0))horizontal114Ready=false;
  if(!horizontal114Ready)Debug.LogWarning("[Cave114] Install 25 modules to enable complete non-repeating horizontal selection.",this);
  var absent=new List<int>();
  for(int m=1;m<64;m++)if(((m&12)==0 || ((m&12)==4 || (m&12)==8) && (m&51)!=0 && ((m&51)&((m&51)-1))==0) && variants[m].Count==0&&expandedVariants[m].Count==0)absent.Add(m);
  if(absent.Count>0)Debug.LogError("[CaveGraph V8] Missing exact port masks: "+string.Join(",",absent)+". A complete library is required for guaranteed connectivity.",this);
  else Debug.Log("[CaveGraph V8] Horizontal and paired bend masks available.",this);
  if(entryCount+branchCount>0)Debug.Log($"[CaveExpansion] Active library: {entryCount} entrance designs, {branchCount} branch designs. Connected V8 topology enabled.",this);
 }
 // The authored cave surface and its port seams share a rock-only material.
 // Keep a custom Rock V13 assignment, but never inherit the terrain slope blend.
 void ResolveCaveRockMaterial(){
  const string shaderName="Unlimited/Rock V13";
  if(material && material.shader && material.shader.name==shaderName && material.shader.isSupported)return;
  var rock=Resources.Load<Material>("UnlimitedCaveRock");
  if(rock && rock.shader && rock.shader.name==shaderName && rock.shader.isSupported){material=rock;return;}
  var shader=Shader.Find(shaderName);
  if(shader && shader.isSupported){material=owned=new Material(shader);return;}
  material=null;
  Debug.LogError("[UndergroundCaves] Rock V13 shader missing or unsupported. Check Assets/Materials/Rock/UnlimitedRockV13.shader and Scripts/Resources/UnlimitedCaveRock.mat.",this);
 }
 bool horizontal114Ready;
 uint Hash(Vector3Int c,int salt){unchecked{uint h=(uint)seed^0x35A17C91u;h=(h^(uint)c.x)*16777619u;h=(h^(uint)c.y)*16777619u;h=(h^(uint)c.z)*16777619u;h=(h^(uint)salt)*16777619u;h^=h>>16;h*=0x7feb352du;h^=h>>15;return h;}}
 public float digPrewarmSeconds=8f;
 public float digPrewarmRadius=50f;
 float prewarmUntil=-1f;
 Vector3 prewarmPosition;
 public bool debugDensityProbe;
 public bool experimentalImportCaveDensity;
 public TextAsset[] bakedDensity;
 readonly Dictionary<Mesh,byte[]> densityCache=new Dictionary<Mesh,byte[]>();
 readonly HashSet<Mesh> reportedMissingBake=new HashSet<Mesh>();
 readonly HashSet<Mesh> reportedInvalidSample=new HashSet<Mesh>();
 const int BakedDensityByteCount=51*51*51*2;
 void LoadBakedDensity(){
  densityCache.Clear();reportedMissingBake.Clear();reportedInvalidSample.Clear();
  if(meshes==null)return;
  for(int i=0;i<meshes.Length;i++){
   if(!meshes[i])continue;
   var asset=bakedDensity!=null&&i<bakedDensity.Length?bakedDensity[i]:null;
   if(!asset)continue;
   var bytes=asset.bytes;
   if(bytes.Length==BakedDensityByteCount)densityCache[meshes[i]]=bytes;
  }
  int missing=0;
  for(int i=0;i<meshes.Length;i++){
   var mesh=meshes[i];if(!mesh||densityCache.ContainsKey(mesh))continue;
   missing++;
   var asset=bakedDensity!=null&&i<bakedDensity.Length?bakedDensity[i]:null;
   Debug.LogWarning($"[CaveDensity] Missing/invalid bake: slot={i}; mesh={mesh.name}; asset={(asset?asset.name:"none")}; bytes={(asset?asset.bytes.Length:0)}; expected={BakedDensityByteCount}. Exit Play Mode and run Unlimited/Caves/Repair density library (safe).",this);
  }
  if(missing>0)Debug.LogWarning($"[CaveDensity] {missing} mesh slots have no usable density. Digging in affected areas is blocked to protect the world.",this);
 }
 public bool TryBakedDensity(Mesh mesh,Vector3 p,out float density){
  density=0;
  if(!mesh||!densityCache.TryGetValue(mesh,out var b)){
   if(mesh&&reportedMissingBake.Add(mesh))Debug.LogError($"[CaveDensity] Unbaked mesh={mesh.name}; slot={System.Array.IndexOf(meshes,mesh)}; local={p}. Repair density library outside Play Mode.",this);
   return false;
  }
  int x=Mathf.RoundToInt(p.x),y=Mathf.RoundToInt(p.y),z=Mathf.RoundToInt(p.z);
  if(x<0||x>50||y<0||y>50||z<0||z>50){
   if(reportedInvalidSample.Add(mesh))Debug.LogError($"[CaveDensity] Invalid local sample: mesh={mesh.name}; local={p}; grid=({x},{y},{z}); expected 0..50. Bake exists; check module transform.",this);
   return false;
  }
  int i=2*(x+51*(y+51*z));density=unchecked((short)(b[i]|(b[i+1]<<8)))/256f;return true;
 }

 // Closed cells share their boundary samples. Snap only near a grid plane.
 public static void CandidateAxis(float p,out int lo,out int hi){
 float q=p/50f; int nearest=Mathf.RoundToInt(q);
 if(Mathf.Abs(p-nearest*50f)<=0.001f){lo=nearest-1;hi=nearest;}
 else lo=hi=Mathf.FloorToInt(q);
 }
 public enum DensityStatus { Known, Outside, Unloaded, Unbaked }
 public DensityStatus SampleWorldDensity(Vector3 p,out float density){
 density=float.PositiveInfinity; bool found=false,missing=false,unbaked=false;
 CandidateAxis(p.x,out int x0,out int x1); CandidateAxis(p.y,out int y0,out int y1); CandidateAxis(p.z,out int z0,out int z1);
 for(int z=z0;z<=z1;z++)for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){
 var c=new Vector3Int(x,y,z);
 var state=ResolveDensityCell(c,out Variant v);
 if(state==DensityStatus.Unloaded){missing=true;continue;}
 if(state==DensityStatus.Outside)continue;
 Vector3 local=Quaternion.Inverse(v.rotation)*(p-((Vector3)c*50+Vector3.one*25))+Vector3.one*25;
 if(!TryBakedDensity(v.mesh,local,out float d)){unbaked=true;continue;}
 found=true; density=Mathf.Min(density,d);
 }
 if(found&&density<0)return DensityStatus.Known;
 if(unbaked)return DensityStatus.Unbaked;
 if(missing)return DensityStatus.Unloaded;
 return found?DensityStatus.Known:DensityStatus.Outside;
 }
 // Bulk equivalent of SampleWorldDensity: resolve candidate module placements
 // only when a vertical lattice segment enters/leaves a 50 m module face.
 struct ColumnDensitySource { public Mesh mesh; public Quaternion inverse; public Vector3 center; }
 public void FillWorldDensityColumn(float x,float z,int fromY,float[] values,DensityStatus[] states) {
  FillWorldDensityColumn(x,z,fromY,values,states,values==null?0:values.Length);
 }
 // Step102: reuse the existing full-size buffers, reading only the requested
 // prefix. Original callers keep the identical full-column behaviour.
 public void FillWorldDensityColumn(float x,float z,int fromY,float[] values,DensityStatus[] states,int sampleCount) {
  if(values==null || states==null || values.Length!=states.Length) throw new System.ArgumentException("Density column buffers must match");
  if(sampleCount<0 || sampleCount>values.Length) throw new System.ArgumentOutOfRangeException(nameof(sampleCount));
  if(sampleCount==0)return;
  CandidateAxis(x,out int x0,out int x1); CandidateAxis(z,out int z0,out int z1);
  var sources=new ColumnDensitySource[8];
  int lastLo=int.MinValue,lastHi=int.MinValue,count=0; bool missing=false;
  for(int i=0;i<sampleCount;i++) {
   float wy=fromY+i; CandidateAxis(wy,out int y0,out int y1);
   if(y0!=lastLo || y1!=lastHi) {
    lastLo=y0;lastHi=y1;count=0;missing=false;
    for(int cz=z0;cz<=z1;cz++)for(int cy=y0;cy<=y1;cy++)for(int cx=x0;cx<=x1;cx++) {
     var c=new Vector3Int(cx,cy,cz);var state=ResolveDensityCell(c,out Variant v);
     if(state==DensityStatus.Unloaded){missing=true;continue;}
     if(state==DensityStatus.Outside)continue;
     sources[count++]=new ColumnDensitySource{mesh=v.mesh,inverse=Quaternion.Inverse(v.rotation),center=(Vector3)c*50+Vector3.one*25};
    }
   }
   var p=new Vector3(x,wy,z);float density=float.PositiveInfinity;bool found=false,unbaked=false;
   for(int k=0;k<count;k++) {
    var source=sources[k];Vector3 local=source.inverse*(p-source.center)+Vector3.one*25;
    if(!TryBakedDensity(source.mesh,local,out float d)){unbaked=true;continue;}
    found=true;density=Mathf.Min(density,d);
   }
   values[i]=density;
   states[i]=found&&density<0?DensityStatus.Known:unbaked?DensityStatus.Unbaked:missing?DensityStatus.Unloaded:found?DensityStatus.Known:DensityStatus.Outside;
  }
 }
 // Logical placement survives renderer eviction. Unknown terrain is never cached.
 readonly Dictionary<Vector3Int,Variant> densityPlacement=new Dictionary<Vector3Int,Variant>();
 readonly HashSet<Vector3Int> densityOutside=new HashSet<Vector3Int>();
 int densitySeed; float densityRoof; bool densityConfigReady;
 void CheckDensityConfig(){if(!densityConfigReady||densitySeed!=seed||densityRoof!=roofClearance){densityPlacement.Clear();densityOutside.Clear();densitySeed=seed;densityRoof=roofClearance;densityConfigReady=true;}}
 public int CachedDensityCells=>densityPlacement.Count;
 DensityStatus ResolveDensityCell(Vector3Int c,out Variant v){
 if(!spawnEntranceReady){v=default;return DensityStatus.Unloaded;}
 CheckDensityConfig();
 if(densityPlacement.TryGetValue(c,out v))return DensityStatus.Known;
 if(densityOutside.Contains(c))return DensityStatus.Outside;
 if(variants[0]==null)return DensityStatus.Unloaded;
 bool previous=terrainMissing; terrainMissing=false; int m=Mask(c); bool missing=terrainMissing; terrainMissing=previous;
 if(missing)return DensityStatus.Unloaded;
 if(m==0||(variants[m].Count==0&&expandedVariants[m].Count==0)){if(densityOutside.Count>=32768)densityOutside.Clear();densityOutside.Add(c);return DensityStatus.Outside;}
 // Retain the old selection for half of eligible cells. New branches only
 // replace a cell with the exact same rotated port mask; no dangling links.
 var pool=expandedVariants[m].Count>0&&(variants[m].Count==0||Hash(c,19391)%100u<50u)?expandedVariants[m]:variants[m];
 if(horizontal114Ready && (m&12)==0)pool=horizontal114[m,(c.x^c.z)&1];
 v=pool[(int)(Hash(c,9)%(uint)pool.Count)];
 if(densityPlacement.Count>=32768)densityPlacement.Clear();densityPlacement[c]=v;return DensityStatus.Known;
 }
 [ContextMenu("Audit cave column conversion")]
 void AuditCaveColumns(){
 if(!Application.isPlaying){Debug.LogWarning("[CaveDensity] Enter Play Mode first");return;}
 int modules=0,air=0,rock=0,failed=0,skipped=0,columns=0;
 var visited=new HashSet<Mesh>();
 foreach(var go in active.Values){
 if(!go)continue;var f=go.GetComponent<MeshFilter>();if(!f||!f.sharedMesh||!visited.Add(f.sharedMesh))continue;
 if(!densityCache.ContainsKey(f.sharedMesh)){skipped++;continue;}modules++;
 for(int z=0;z<=50;z+=2)for(int x=0;x<=50;x+=2){
 var values=new float[51];bool valid=true;
 for(int y=0;y<=50;y++){var p=go.transform.TransformPoint(new Vector3(x,y,z));var state=SampleWorldDensity(p,out float d);if(state!=DensityStatus.Known){valid=false;break;}values[y]=d;}
 if(!valid){skipped++;continue;}
 var col=CaveDensityColumnAudit.Convert(values,x,z);columns++;
 for(int y=1;y<50;y++){if(Mathf.Abs(values[y])<0.00001f)continue;bool expected=values[y]>=0;if(expected)rock++;else air++;if(CaveDensityColumnAudit.SolidAt(col,y)!=expected)failed++;}
 }
 }
 Debug.Log($"[CaveDensity] column audit modules={modules}; columns={columns}; air={air}; rock={rock}; failed={failed}; skipped={skipped}");
 }
 [ContextMenu("Audit density without active meshes")]
 void AuditIndependentDensity(){
 if(!Application.isPlaying){Debug.LogWarning("[CaveDensity] Enter Play Mode first");return;}
 int tested=0,failed=0; foreach(var pair in active){var c=pair.Key;var go=pair.Value;if(!go)continue;var f=go.GetComponent<MeshFilter>();if(!f)continue;
 for(int z=5;z<50;z+=10)for(int y=5;y<50;y+=10)for(int x=5;x<50;x+=10){var local=new Vector3(x,y,z);if(!TryBakedDensity((go.TryGetComponent<CaveReplacementClip>(out var clip)?clip.Source:f.sharedMesh),local,out float expected))continue;var p=go.transform.TransformPoint(local);var status=SampleWorldDensity(p,out float actual);tested++;if(status!=DensityStatus.Known||Mathf.Abs(expected-actual)>0.004f)failed++;}}
 Debug.Log($"[CaveDensity] independent audit tested={tested}; failed={failed}; cached={CachedDensityCells}; active={active.Count}");
 }
 public void NotifyDig(Vector3 position) { if(debugDensityProbe) ProbeDensity(position); prewarmPosition=position; prewarmUntil=Time.unscaledTime+Mathf.Max(0,digPrewarmSeconds); }
 void ProbeDensity(Vector3 position) {
 var origin=Vector3Int.FloorToInt(position/16f)*16;
 int air=0, rock=0, unknown=0, outside=0, unloaded=0, unreadable=0;
 int unbaked=0;
 for(int z=0;z<=16;z++) for(int y=0;y<=16;y++) for(int x=0;x<=16;x++) {
 var p=(Vector3)origin+new Vector3(x,y,z);
 var status=SampleWorldDensity(p,out float density);
 switch(status){case DensityStatus.Known: if(density<0)air++;else rock++;break;
 case DensityStatus.Outside:outside++;break;case DensityStatus.Unloaded:unloaded++;break;case DensityStatus.Unbaked:unbaked++;break;}

 }
 Debug.Log($"[CaveDensity] origin={origin}; air={air}; rock={rock}; unknown={unknown}; outside={outside}; unloaded={unloaded}; unreadable={unreadable}; unbaked={unbaked}; total={air+rock+unknown+outside+unloaded+unreadable+unbaked}");
 }
 bool terrainMissing;
 // V8: deterministic connected topology. Every shaft reaches all lower safe
 // levels. On every third level the entire horizontal backbone is enabled.
 // Other levels have hashed corridors, side loops and extra vertical links.
 // No flood fill of the infinite world, no dependence on streaming order.
 internal const string ConnectedTopologyVersion = "connected-bends-spawn-entrance-v5";
 const uint SideCorridorChance = 65u, SideLoopChance = 45u, ExtraVerticalChance = 65u;
 int topologyFrame = -1;
 Terrain[] topologyTerrains;
 readonly Dictionary<Vector2Int,float> topologyGround = new Dictionary<Vector2Int,float>();
 readonly Dictionary<Vector3Int,int> horizontalTopology = new Dictionary<Vector3Int,int>();
 void BeginTopologyFrame(){
  int frame=Time.frameCount;
  if(topologyFrame==frame)return;
  topologyFrame=frame;topologyTerrains=Terrain.activeTerrains;
  topologyGround.Clear();horizontalTopology.Clear();
 }
 bool Safe(Vector3Int c){
  BeginTopologyFrame();var key=new Vector2Int(c.x,c.z);
  if(!topologyGround.TryGetValue(key,out float ground)){
   ground=float.PositiveInfinity;
   // Use the same final-resolution height source as the surface entrance
   // planner. Draft/absent tiles must not permanently alter graph topology.
   for(int x=0;x<=2;x++)for(int z=0;z<=2;z++){
    if(!TryEntranceHeight(topologyTerrains,c.x*50f+x*25f,c.z*50f+z*25f,out float h)){
     topologyGround[key]=float.NaN;terrainMissing=true;return false;
    }
    ground=Mathf.Min(ground,h);
   }
   topologyGround[key]=ground;
  }
  if(float.IsNaN(ground)){terrainMissing=true;return false;}
  return ground>=c.y*50f+50f+roofClearance;
 }
 bool ShaftX(int x)=>((x^seed)&1)==0;
 bool ShaftZ(int z)=>((z^(seed>>1))&1)==0;
 bool IsShaft(Vector3Int c)=>ShaftX(c.x)&&ShaftZ(c.z);
 bool BackboneLevel(int y)=>((y%3+3)%3)==(int)((uint)seed%3u);
 // A midpoint lies exactly between two shafts. Only open a complete
 // two-edge corridor when *all* of its cells have adequate rock cover.
 bool CorridorOpen(Vector3Int mid){
  bool sx=ShaftX(mid.x),sz=ShaftZ(mid.z);
  if(sx==sz)return false;
  int axis=sx?2:0;
  if(!BackboneLevel(mid.y)&&Hash(mid,20410+axis)%100u>=SideCorridorChance)return false;
  var step=D[axis*2];
  return Safe(mid)&&Safe(mid-step)&&Safe(mid+step);
 }
 bool SideLoop(Vector3Int mid,Vector3Int pocket){
  int axis=mid.x!=pocket.x?0:2;
  var lower=axis==0?(mid.x<pocket.x?mid:pocket):(mid.z<pocket.z?mid:pocket);
  return Hash(lower,20500+axis)%100u<SideLoopChance&&CorridorOpen(mid)&&Safe(pocket);
 }
 int ComputeHorizontalMask(Vector3Int c){
  if(!Safe(c))return 0;
  bool sx=ShaftX(c.x),sz=ShaftZ(c.z);int m=0;
  if(sx&&sz){
   for(int f=0;f<6;f++)if(f!=2&&f!=3&&CorridorOpen(c+D[f]))m|=1<<f;
  }else if(sx||sz){
   if(!CorridorOpen(c))return 0;
   // The two primary links connect to the neighbouring vertical shafts.
   m=sx?48:3;
   int side=sx?0:4;
   for(int f=side;f<=side+1;f++)if(SideLoop(c,c+D[f]))m|=1<<f;
  }else{
   // An extra cell can never form a standalone pocket: each of its links
   // attaches to a complete, already connected horizontal corridor.
   for(int f=0;f<6;f++)if(f!=2&&f!=3&&SideLoop(c+D[f],c))m|=1<<f;
  }
  return m;
 }
 int HorizontalMask(Vector3Int c){
  BeginTopologyFrame();
  if(horizontalTopology.TryGetValue(c,out int cached))return cached;
  bool previous=terrainMissing;terrainMissing=false;
  int m=ComputeHorizontalMask(c);bool missing=terrainMissing;
  terrainMissing=previous||missing;
  if(!missing)horizontalTopology[c]=m;
  return m;
 }
 // Reserve isolated columns for paired bends. Adjacent levels alternate
 // pairing phase between columns, so every level boundary has connections.
 static int Mod2(int n)=>((n%2)+2)%2;
 bool BendColumn(Vector3Int c)=>Mod2(c.x)==Mod2(spawnEntranceRoot.x)&&Mod2(c.z)==Mod2(spawnEntranceRoot.z);
 bool spawnEntranceReady;
 Vector3Int spawnEntranceRoot,spawnEntranceExit;
 Vector3 spawnEntranceHome;
 float spawnEntranceRetry;
 bool EnsureSpawnEntrance(global::PlayerController pc){
  if(spawnEntranceReady)return true;
  if(!pc||Time.unscaledTime<spawnEntranceRetry)return false;
  spawnEntranceRetry=Time.unscaledTime+1f;
  spawnEntranceHome=pc.HomePosition;
  
  var scene=gameObject.scene;
  string key="Unlimited.CaveEntrance."+ConnectedTopologyVersion+"."+scene.path+"."+seed+"."+spawnEntranceHome.x.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"."+spawnEntranceHome.z.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
  if(PlayerPrefs.HasKey(key)){
   var parts=PlayerPrefs.GetString(key).Split(',');
   if(parts.Length==6&&int.TryParse(parts[0],out int rx)&&int.TryParse(parts[1],out int ry)&&int.TryParse(parts[2],out int rz)&&int.TryParse(parts[3],out int ex)&&int.TryParse(parts[4],out int ey)&&int.TryParse(parts[5],out int ez)){
    spawnEntranceRoot=new Vector3Int(rx,ry,rz);spawnEntranceExit=new Vector3Int(ex,ey,ez);spawnEntranceReady=true;
    Debug.Log($"[CaveSurfaceStep35] restored root={spawnEntranceRoot}, exit={spawnEntranceExit}");return true;
   }
  }
  if(!pc.TerrainReadyForStreaming(spawnEntranceHome))return false;
  var terrains=Terrain.activeTerrains;
  var center=Vector3Int.FloorToInt(spawnEntranceHome/50f);
  float best=90f*90f;bool found=false,missing=false;
  bool oldMissing=terrainMissing;
  try{
   for(int x=-3;x<=3;x++)for(int z=-3;z<=3;z++){
    int cx=center.x+x,cz=center.z+z;
    float dx=cx*50f+25f-spawnEntranceHome.x,dz=cz*50f+25f-spawnEntranceHome.z;
    if(dx*dx+dz*dz>150f*150f)continue;
    if(!TryEntranceHeight(terrains,cx*50f+25f,cz*50f+25f,out float h)){missing=true;continue;}
    int top=Mathf.FloorToInt(h/50f);
    for(int y=top;y>=top-8;y--){
     var c=new Vector3Int(cx,y,cz);terrainMissing=false;
     bool eligible=Safe(c)&&Safe(c+D[0])&&!Safe(c+D[2]);
     if(terrainMissing){missing=true;continue;}
     if(!eligible)continue;
     const int mask=5;
     var pool=expandedVariants[mask].Count>0&&(variants[mask].Count==0||Hash(c,19391)%100u<50u)?expandedVariants[mask]:variants[mask];
     if(pool.Count==0)continue;
     var v=pool[(int)(Hash(c,9)%(uint)pool.Count)];
     if(!TryPlanSurfaceChain(c,v,terrains,out var chain,out var exit))continue;
     if(!densityCache.ContainsKey(v.mesh))continue;
     bool baked=true;foreach(var item in chain)if(!densityCache.ContainsKey(item.variant.mesh)){baked=false;break;}
     if(!baked)continue;
     float a=exit.x*50f+25f-spawnEntranceHome.x,b=exit.z*50f+25f-spawnEntranceHome.z;
     float distance=a*a+b*b;
     if(distance>best||(found&&distance==best))continue;
     best=distance;spawnEntranceRoot=c;spawnEntranceExit=exit;found=true;
    }
   }
  }finally{terrainMissing=oldMissing;}
  if(!found){Debug.LogWarning($"[CaveSurfaceStep35] no valid spawn entrance yet; missingTerrain={missing}; retrying");return false;}
  spawnEntranceReady=true;
  PlayerPrefs.SetString(key,$"{spawnEntranceRoot.x},{spawnEntranceRoot.y},{spawnEntranceRoot.z},{spawnEntranceExit.x},{spawnEntranceExit.y},{spawnEntranceExit.z}");PlayerPrefs.Save();
  Debug.Log($"[CaveSurfaceStep35] new layout root={spawnEntranceRoot}, exit={spawnEntranceExit}, distance={Mathf.Sqrt(best):F1}m");return true;
 }
 int BendVertical(Vector3Int c)=>((c.y^(c.x/2)^(c.z/2)^seed)&1)==0?2:3;
 // Surface reservations precede all underground bend pairs.
 // A reserved top cell is an ordinary upward bend; the surface mouth
 // mesh and terrain opening are installed in the next step.
 bool SurfaceReserved(Vector3Int c){
  if(!BendColumn(c)||!Safe(c)||!Safe(c+D[0]))return false;
  return !Safe(c+D[2])&&!terrainMissing;
 }
 bool BendAvailable(Vector3Int c){
  int f=BendVertical(c);var other=c+D[f];
  return Safe(c)&&Safe(other)&&Safe(c+D[0])&&Safe(other+D[0])
   &&!SurfaceReserved(c)&&!SurfaceReserved(other);
 }
 int ReservedBendMask(Vector3Int c){
  if(!BendColumn(c))return 0;
  if(SurfaceReserved(c))return 1|4;
  return BendAvailable(c)?(1|(1<<BendVertical(c))):0;
 }
 // Step103: use every other cross-link between the continuous Z corridors.
 // Stagger along X as well as Z. Half the cross-links remain horizontal.
 // The original surface planners use only BendColumn, never these columns.
 bool StairColumn103(Vector3Int c){
  int x=c.x-spawnEntranceRoot.x,z=c.z-spawnEntranceRoot.z;
  return (x&1)==0 && (z&1)!=0 && ((x^z)&2)==0;
 }
 // Start at the highest floor shared by this column and both of its landings.
 // Safe populated all three height entries this frame. If any is unsafe,
 // keep the original horizontal cell and retry unloaded terrain as usual.
 int StairMask103(Vector3Int c){
  if(!StairColumn103(c)||!Safe(c)||!Safe(c+D[0])||!Safe(c+D[1]))return 0;
  float h=topologyGround[new Vector2Int(c.x,c.z)];
  h=Mathf.Min(h,topologyGround[new Vector2Int(c.x+1,c.z)]);
  h=Mathf.Min(h,topologyGround[new Vector2Int(c.x-1,c.z)]);
  int top=Mathf.FloorToInt((h-roofClearance)/50f)-1;
  // Match Safe's ordering at exact roof thresholds despite float rounding.
  if(h<(top*50f+50f+roofClearance))top--;
  else if(h>=((top+1)*50f+50f+roofClearance))top++;
  // Upper bend opens east and down. Lower bend opens west and up.
  return ((top-c.y)&1)==0 ? (1|8) : (2|4);
 }
 int Mask(Vector3Int c){
  if(!Safe(c))return 0;
  if(BendColumn(c))return ReservedBendMask(c);
  int stair=StairMask103(c);
  if(stair!=0)return stair;
  int m=0;
  for(int f=0;f<6;f++){
   if(f==2||f==3)continue;
   var n=c+D[f];
   if(BendColumn(n)){
    if(f==1&&ReservedBendMask(n)!=0)m|=1<<f;
   }else if(Safe(n)){
    int nextStair=StairMask103(n);
    if(nextStair==0||(nextStair&(1<<(f^1)))!=0)m|=1<<f;
   }
  }
  return m;
 }
 // Stream the reserved surface bend before the player enters it.
 // This uses the same ordinary mesh/collider loading path as underground cells.
 float surfaceWarmNext;
 bool surfaceWarmFound;
 Vector3 surfaceWarmTarget;

 // STEP80: time-slice only the ordinary runtime search. Keep the original
 // synchronous critical startup path and exact surface-chain planner.
 Vector3 surfaceWarmExit80;
 bool surfaceWarmRuntime80;
 IEnumerator<int> surfaceWarmScan80;
 Vector3 surfaceWarmScanOrigin80;
 uint surfaceWarmRevision80;
 readonly List<(Terrain terrain,TerrainData data,Vector3 position,Vector3 size,bool usable,int heightRes,int holesRes)> surfaceWarmTerrains80=new();
 bool surfaceWarmComplete89;
 Vector3 surfaceWarmOrigin89;
 int surfaceWarmSeed89;
 float surfaceWarmRoof89;
 float surfaceWarmRefresh89;
 const float SurfaceWarmRestartDistance80=25f;
 const float SurfaceWarmRadius80=75f;
 static long SurfaceWarmClock80()=>System.Diagnostics.Stopwatch.GetTimestamp();
 static bool SurfaceWarmBudgetSpent80(long start)=>
  SurfaceWarmClock80()-start>=System.Diagnostics.Stopwatch.Frequency*5L/1000L;
 static float WarmDistanceSquared80(Vector3 a,Vector3 b){
  float dx=a.x-b.x,dz=a.z-b.z;return dx*dx+dz*dz;
 }
 void CancelSurfaceWarmScan80(){
  var scan=surfaceWarmScan80;surfaceWarmScan80=null;scan?.Dispose();
 }
 bool SurfaceWarmTerrainCurrent80(Terrain[] terrains){
  if(surfaceWarmRevision80!=surfaceHeightRevision55||surfaceWarmTerrains80.Count!=terrains.Length
     ||surfaceWarmSeed89!=seed||surfaceWarmRoof89!=roofClearance)return false;
  for(int i=0;i<terrains.Length;i++){
   if(!surfaceWarmTerrains80[i].Equals(ReadSurfaceTerrain89(terrains[i])))return false;
  }
  return true;
 }
 void CaptureSurfaceWarmTerrain80(Terrain[] terrains){
  surfaceWarmRevision80=surfaceHeightRevision55;surfaceWarmTerrains80.Clear();
  surfaceWarmSeed89=seed;surfaceWarmRoof89=roofClearance;
  surfaceWarmComplete89=false;
  foreach(var t in terrains)surfaceWarmTerrains80.Add(ReadSurfaceTerrain89(t));
 }
 IEnumerator<int> ScanSurfaceWarm80(Vector3 position,Terrain[] terrains){
  // The same search bounds, order, eligibility, exit distance and tie rule
  // as Step76. Publish only the final winner, not partially scanned results.
  float best=SurfaceWarmRadius80*SurfaceWarmRadius80;
  bool found=false;Vector3 result=default,resultExit=default;
  var center=Vector3Int.FloorToInt(position/50f);
  long sliceStart=SurfaceWarmClock80();
  for(int x=-2;x<=2;x++)for(int z=-2;z<=2;z++){
   if(SurfaceWarmBudgetSpent80(sliceStart)){
    Unlimited.DigTiming.Count("80.prewarmYield",1);yield return 0;sliceStart=SurfaceWarmClock80();
   }
   int cx=center.x+x,cz=center.z+z;
   if(!TryEntranceHeight(terrains,cx*50f+25f,cz*50f+25f,out float h))continue;
   int top=Mathf.FloorToInt(h/50f);
   for(int y=top;y>=top-8;y--){
    if(SurfaceWarmBudgetSpent80(sliceStart)){
     Unlimited.DigTiming.Count("80.prewarmYield",1);yield return 0;sliceStart=SurfaceWarmClock80();
    }
    var c=new Vector3Int(cx,y,cz);terrainMissing=false;
    if(!SurfaceReserved(c)||terrainMissing)continue;
    if(ResolveDensityCell(c,out var v)!=DensityStatus.Known||v.mask!=5)continue;
    Unlimited.DigTiming.Count("80.prewarmPlanCalls",1);
    if(!TryPlanSurfaceChain(c,v,terrains,out var chain,out var exit))continue;
    var e=(Vector3)exit*50f+Vector3.one*25f;
    float d=WarmDistanceSquared80(e,position);
    if(d>=best)continue;
    best=d;result=(Vector3)c*50f+Vector3.one*25f;resultExit=e;found=true;
   }
  }
  surfaceWarmFound=found;
  surfaceWarmComplete89=true;surfaceWarmOrigin89=position;
  // Same search radius/route; do not rescan a stationary player's neighborhood
  // twice per second. A slow fallback retries newly ready terrain.
  surfaceWarmRefresh89=Time.unscaledTime+(found?4f:2f);
  if(found){surfaceWarmTarget=result;surfaceWarmExit80=resultExit;}
  Unlimited.DigTiming.Count("80.prewarmComplete",1);
 }
 bool TryReservedSurfacePrewarm(Vector3 position,out Vector3 target){
  if(Unlimited.WorldStartupGate.Loading){
   if(surfaceWarmRuntime80){
    CancelSurfaceWarmScan80();surfaceWarmRuntime80=false;surfaceWarmNext=0;surfaceWarmFound=false;surfaceWarmComplete89=false;
   }
   return TryReservedSurfacePrewarmImmediate80(position,out target);
  }
  // Snapshot Unity Terrain identities/positions as well as the revision:
  // tile recycling can invalidate the search even without a height callback.
  var terrains=Terrain.activeTerrains;
  if(!surfaceWarmRuntime80){
   surfaceWarmRuntime80=true;surfaceWarmNext=0;
   CaptureSurfaceWarmTerrain80(terrains);
  }else if(!SurfaceWarmTerrainCurrent80(terrains)){
   CancelSurfaceWarmScan80();surfaceWarmNext=0;
   // Keep the last valid nearby mouth while refreshing a search invalidated
   // by unrelated MapMagic tile generation. The route validates its own tiles.
   CaptureSurfaceWarmTerrain80(terrains);
   Unlimited.DigTiming.Count("80.prewarmTerrainRestart",1);
  }
  if(surfaceWarmScan80!=null&&WarmDistanceSquared80(position,surfaceWarmScanOrigin80)>
      SurfaceWarmRestartDistance80*SurfaceWarmRestartDistance80){
   CancelSurfaceWarmScan80();surfaceWarmNext=0;
   Unlimited.DigTiming.Count("80.prewarmMoveRestart",1);
  }
  bool searchNeeded=!surfaceWarmComplete89
    ||WarmDistanceSquared80(position,surfaceWarmOrigin89)>=16f
    ||Time.unscaledTime>=surfaceWarmRefresh89
    ||(surfaceWarmFound&&WarmDistanceSquared80(position,surfaceWarmExit80)>=SurfaceWarmRadius80*SurfaceWarmRadius80);
  if(surfaceWarmScan80==null&&searchNeeded&&Time.unscaledTime>=surfaceWarmNext){
   surfaceWarmScanOrigin80=position;surfaceWarmNext=Time.unscaledTime+.5f;
   surfaceWarmScan80=ScanSurfaceWarm80(position,terrains);
  }
  if(surfaceWarmScan80!=null){
   // terrainMissing is shared by the cave graph and must never leak across
   // frames. No Unity terrain or mesh API runs on a worker thread.
   bool previousMissing=terrainMissing;
   using var slice=Unlimited.DigTiming.Measure("80.prewarmSlice");
   try{
    if(!surfaceWarmScan80.MoveNext())CancelSurfaceWarmScan80();
   }catch(System.Exception e){
    CancelSurfaceWarmScan80();surfaceWarmNext=Time.unscaledTime+.5f;
    Debug.LogWarning("[CaveSurface80] Search failed; retry: "+e.Message);
   }finally{terrainMissing=previousMissing;}
  }
  target=surfaceWarmTarget;
  // A previous complete result stays live during the partial search while
  // its actual exit is still nearby. No speculative geometry is published.
  return surfaceWarmFound&&WarmDistanceSquared80(position,surfaceWarmExit80)<
   SurfaceWarmRadius80*SurfaceWarmRadius80;
 }
 bool TryReservedSurfacePrewarmImmediate80(Vector3 position,out Vector3 target){
  if(Time.unscaledTime>=surfaceWarmNext){
   surfaceWarmNext=Time.unscaledTime+.5f;surfaceWarmFound=false;
   float best=75f*75f;var terrains=Terrain.activeTerrains;
   var center=Vector3Int.FloorToInt(position/50f);bool previousMissing=terrainMissing;
   try{
    for(int x=-2;x<=2;x++)for(int z=-2;z<=2;z++){
     int cx=center.x+x,cz=center.z+z;
     if(!TryEntranceHeight(terrains,cx*50f+25f,cz*50f+25f,out float h))continue;
     int top=Mathf.FloorToInt(h/50f);
     for(int y=top;y>=top-8;y--){
      var c=new Vector3Int(cx,y,cz);terrainMissing=false;
      if(!SurfaceReserved(c)||terrainMissing)continue;
      if(ResolveDensityCell(c,out var v)!=DensityStatus.Known||v.mask!=5)continue;
      if(!TryPlanSurfaceChain(c,v,terrains,out var chain,out var exit))continue;
      var e=(Vector3)exit*50f+Vector3.one*25f;
      float dx=e.x-position.x,dz=e.z-position.z,d=dx*dx+dz*dz;
      
      if(d>=best)continue;
      best=d;surfaceWarmTarget=(Vector3)c*50f+Vector3.one*25f;surfaceWarmExit80=e;surfaceWarmFound=true;
     }
    }
   }finally{terrainMissing=previousMissing;}
  }
  target=surfaceWarmTarget;return surfaceWarmFound;
 }
 internal bool PrioritizeNearbyGeometry(Vector3 p)
 {
  foreach(var c in wanted)if(ModuleDistance(c,p)<=20f)return true;
  foreach(var c in pendingClips63)if(ModuleDistance(c,p)<=12f)return true;
  return false;
 }
 static float ModuleDistance(Vector3Int c,Vector3 p){
  var b=new Bounds((Vector3)c*50f+Vector3.one*25f,Vector3.one*50f);
  return Mathf.Sqrt(b.SqrDistance(p));
 }
 void Update(){using var startupDiagnostic=Unlimited.WorldStartupGate.Loading?Unlimited.StartupDiagnostics.Measure("UndergroundCaveWorld.Update",false):default;using var timing=Unlimited.DigTiming.Measure("caveUpdate");PollSourceBake1193();waitingSourceColliders1193.Clear();Unlimited.DigTiming.StartupState("1193.sourceBakeWaitingCells",0);Unlimited.DigTiming.StartupState("caveActive",active.Count);Unlimited.DigTiming.StartupState("cavePending",wanted.Count);if(!player){var p=FindFirstObjectByType<global::PlayerController>();if(p)player=p.transform;}if(!player||!material){StreamingStatus=!player?"Waiting for player":"Missing material";return;}if(Unlimited.WorldStartupGate.Loading && !HybridDensityPatchProbe.StartupIndexReady76){StreamingStatus="Waiting for saved density index";return;}WorldOre.UpdateGround(player.position);if(!EnsureSpawnEntrance(player.GetComponent<global::PlayerController>())){StreamingStatus="Planning spawn cave entrance";return;}Vector3 pos=player.position;// A missing MapMagic tile is not proof that the player left the caves.
 bool heightReady=TerrainHeightSource.TrySample(new double3(pos.x,0,pos.z),double3.zero,out float h);
 if(!debugForce && !heightReady){StreamingStatus="Waiting for terrain; keeping loaded cave colliders";return;}
 bool below=heightReady&&pos.y<h-2; if(lastDebug!=debugForce||lastDepth!=debugDepth){Clear();lastDebug=debugForce;lastDepth=debugDepth;}if(debugForce)pos.y-=debugDepth;
 Unlimited.DigTiming.StartupState("underground",below?1:0);
 bool prewarm=!below&&!debugForce&&Time.unscaledTime<prewarmUntil; if(prewarm)pos=prewarmPosition; bool entranceWarm=false; Vector3 entranceTarget=pos; if(!below&&!debugForce&&!prewarm&&TryReservedSurfacePrewarm(player.position,out entranceTarget)){entranceWarm=true;} float radius=entranceWarm?loadRadius:prewarm?Mathf.Min(loadRadius,Mathf.Max(0,digPrewarmRadius)):loadRadius;
 if(Unlimited.WorldStartupGate.Loading && !debugForce)radius=Mathf.Min(radius,5f);
 if(!below&&!debugForce&&!prewarm&&!entranceWarm){
 // A partial search is not evidence that the entrance disappeared. Keep
 // existing roots/colliders and do not start a new unload/load cycle.
 if(surfaceWarmScan80!=null){initialScanDone=true;StreamingStatus="Searching nearby cave entrances";Unlimited.DigTiming.Count("80.prewarmHold",1);return;}
 // Do not tear down a committed/pending route just because a new surface
 // search failed to produce a winner. Its actual mouth or chain can be nearby.
 bool hold=false;
 foreach(var pair in active)if(HybridDensityPatchProbe.KeepSurfaceRoot(this,pair.Key,player.position)){hold=true;break;}
 if(!hold){
  if(active.Count>0||wanted.Count>0||retry.Count>0)Clear();
  initialScanDone=true;StreamingStatus="Inactive (above ground or terrain unavailable)";return;
 }
 // Keep processing real pending modules; never leave a stale wanted list
 // stranded just because the surface prewarm search has no new winner.
 }StreamingStatus=debugForce?"Debug Force":entranceWarm?"Entrance prewarm":prewarm?"Dig prewarm":"Underground";if(Time.unscaledTime>=next){using var scanTiming=Unlimited.DigTiming.Measure("caveScan");next=Time.unscaledTime+.1f;wanted.Clear();remove.Clear();forget.Clear();foreach(var pair in retry)if(pair.Value<=Time.unscaledTime||ModuleDistance(pair.Key,pos)>unloadRadius && (!entranceWarm || ModuleDistance(pair.Key,entranceTarget)>0f))forget.Add(pair.Key);foreach(var c in forget)retry.Remove(c);forget.Clear();foreach(var c in rejected)if(ModuleDistance(c,pos)>unloadRadius)forget.Add(c);foreach(var c in forget)rejected.Remove(c);foreach(var pair in active)if(ModuleDistance(pair.Key,pos)>Mathf.Max(unloadRadius,loadRadius+25f) &&
 (!entranceWarm || ModuleDistance(pair.Key,entranceTarget)>0f) &&
 !HybridDensityPatchProbe.KeepSurfaceRoot(this,pair.Key,player.position))remove.Add(pair.Key);foreach(var c in remove){active[c].SetActive(false);Destroy(active[c]);active.Remove(c); GeometryRevision++; dirtyModules.Add(c); clipTopologyDirty=true;}var center=Vector3Int.FloorToInt(pos/50);int r=Mathf.CeilToInt(radius/50)+1;for(int x=-r;x<=r;x++)for(int y=-r;y<=r;y++)for(int z=-r;z<=r;z++){var c=center+new Vector3Int(x,y,z);if(!active.ContainsKey(c)&&!rejected.Contains(c)&&!retry.ContainsKey(c)&&ModuleDistance(c,pos)<=radius)wanted.Add(c);}if(entranceWarm){var e=Vector3Int.FloorToInt(entranceTarget/50f);if(!active.ContainsKey(e)&&!retry.ContainsKey(e)&&!rejected.Contains(e)&&!wanted.Contains(e))wanted.Add(e);}initialScanDone=true;wanted.Sort((a,b)=>{if(a==b)return 0;if(below){if(a==center)return -1;if(b==center)return 1;}if(entranceWarm){var root=Vector3Int.FloorToInt(entranceTarget/50f);if(a==root)return -1;if(b==root)return 1;}if(a==center)return -1;if(b==center)return 1;int cmp=ModuleDistance(a,pos).CompareTo(ModuleDistance(b,pos));return cmp!=0?cmp:((Vector3)a*50+Vector3.one*25-pos).sqrMagnitude.CompareTo(((Vector3)b*50+Vector3.one*25-pos).sqrMagnitude);});}
 // Preserve nearest-first order, leaving pending jobs in wanted. Each
 // frame visits more nearby candidates within a bounded time slice.
 // A ready neighbour can publish while the nearest new mesh is cooking.
 int budget1193=Mathf.Max(1,Mathf.Max(maxLoadsPerFrame,below||entranceWarm?8:4));
 long moduleSliceStart=System.Diagnostics.Stopwatch.GetTimestamp();
 for(int index=0,visited=0;index<wanted.Count&&visited<budget1193;visited++){
  if(visited>0 && System.Diagnostics.Stopwatch.GetTimestamp()-moduleSliceStart>=System.Diagnostics.Stopwatch.Frequency*5L/1000L)break;
  var c=wanted[index];Variant v;DensityStatus state;
  using(Unlimited.DigTiming.Measure("caveResolve"))state=ResolveDensityCell(c,out v);
  if(state==DensityStatus.Unloaded){wanted.RemoveAt(index);retry[c]=Time.unscaledTime+.5f;continue;}
  if(state==DensityStatus.Outside){wanted.RemoveAt(index);rejected.Add(c);continue;}
  if(active.ContainsKey(c)){wanted.RemoveAt(index);continue;}
  if(!v.mesh){wanted.RemoveAt(index);retry[c]=Time.unscaledTime+.5f;continue;}
  if(!SourceColliderReady1193(v.mesh)){
   waitingSourceColliders1193.Add(c);
   index++;continue;
  }
  wanted.RemoveAt(index);
  PublishModule1193(c,v);
  if(c==Vector3Int.FloorToInt(pos/50f)&&below)Unlimited.DigTiming.Count("geometry.playerModulePublished",1);
 }
 Unlimited.DigTiming.StartupState("1193.sourceBakeWaitingCells",waitingSourceColliders1193.Count);
 if(debugForce && Time.unscaledTime>=report){report=Time.unscaledTime+5;Debug.Log($"[UndergroundCaves] active={active.Count}; pending={wanted.Count}; debug={debugForce}");}}
 float nextClip;
 int lastDensityOwnershipRevision=-1;
 readonly CavePortSeams seams = new CavePortSeams();
 public bool repairModuleSeams = true;
 [Tooltip("Metres of cave mesh retained inside exposed Density faces. Set 0 to restore exact clipping.")]
 [Range(0f,1f)] public float caveDensityOverlap = 0.5f;
 readonly List<Bounds> overlapCuts=new List<Bounds>();
 readonly HashSet<Bounds> replacementSet=new HashSet<Bounds>();
 readonly Dictionary<Bounds,int> guardedFaces=new Dictionary<Bounds,int>();
 readonly Dictionary<Bounds,int> lastGuardedFaces=new Dictionary<Bounds,int>();
 float lastOverlap=-1f;
 bool SameGuards(){
  if(guardedFaces.Count!=lastGuardedFaces.Count)return false;
  foreach(var entry in guardedFaces)if(!lastGuardedFaces.TryGetValue(entry.Key,out int mask)||mask!=entry.Value)return false;
  return true;
 }
 readonly List<Bounds> replacementBounds=new List<Bounds>();
 readonly HashSet<Bounds> lastReplacementBounds=new HashSet<Bounds>();
 readonly HashSet<Bounds> lastCuts=new HashSet<Bounds>();
 readonly HashSet<Bounds> currentCuts=new HashSet<Bounds>();
 readonly HashSet<Vector3Int> dirtyModules=new HashSet<Vector3Int>();
 readonly Dictionary<Vector3Int,List<Bounds>> cutsByModule=new Dictionary<Vector3Int,List<Bounds>>();
 readonly Dictionary<Vector3Int,List<Bounds>> ownershipByModule=new Dictionary<Vector3Int,List<Bounds>>();
 readonly List<Bounds> emptyCuts=new List<Bounds>();
 readonly HashSet<Vector3Int> pendingClips63=new HashSet<Vector3Int>();
 bool clipTopologyDirty=true;
 bool lastRepair;
 Material lastClipMaterial;
 // Closed bounds: include both modules at an exact 50 m face, including negative coordinates.
 internal static void ModuleRange(Bounds bounds,out Vector3Int lo,out Vector3Int hi){
  var min=bounds.min/50f;var max=bounds.max/50f;
  lo=new Vector3Int(Mathf.CeilToInt(min.x)-1,Mathf.CeilToInt(min.y)-1,Mathf.CeilToInt(min.z)-1);
  hi=Vector3Int.FloorToInt(max);
 }
 static void IndexBounds(Bounds bounds,Dictionary<Vector3Int,List<Bounds>> index,HashSet<Vector3Int> dirty){
  ModuleRange(bounds,out var lo,out var hi);
  for(int z=lo.z;z<=hi.z;z++)for(int y=lo.y;y<=hi.y;y++)for(int x=lo.x;x<=hi.x;x++){
   var key=new Vector3Int(x,y,z);
   if(dirty!=null)dirty.Add(key);
   if(index==null)continue;
   if(!index.TryGetValue(key,out var list)){list=new List<Bounds>();index.Add(key,list);}
   list.Add(bounds);
  }
 }
 static void MarkDifference(HashSet<Bounds> before,HashSet<Bounds> after,HashSet<Vector3Int> dirty){
  foreach(var b in before)if(!after.Contains(b))IndexBounds(b,null,dirty);
  foreach(var b in after)if(!before.Contains(b))IndexBounds(b,null,dirty);
 }
 bool IsPortBlocked(Bounds port){
  ModuleRange(port,out var lo,out var hi);
  for(int z=lo.z;z<=hi.z;z++)for(int y=lo.y;y<=hi.y;y++)for(int x=lo.x;x<=hi.x;x++){
   if(!ownershipByModule.TryGetValue(new Vector3Int(x,y,z),out var list))continue;
   foreach(var b in list)if(b.Intersects(port))return true;
  }
  return false;
 }
 // A future ownership cut is prepared using the SAME Step63 background
 // clipper. While it is pending, don't let the regular old-ownership
 // refresh cancel it. Its mesh is applied only on the frame we commit.
 Vector3Int? preparedOwnershipRoot;
 internal bool PrepareUnifiedOwnership(Vector3Int root,List<Bounds> futureCuts){
  if(!active.TryGetValue(root,out var go)||!go||!go.activeInHierarchy)return false;
  if(!go.TryGetComponent<CaveReplacementClip>(out var clip))throw new System.InvalidOperationException("Root clip unavailable");
  preparedOwnershipRoot=root;
  return clip.RefreshDeferred(futureCuts);
 }
 internal void EndUnifiedOwnership(Vector3Int root,bool applied,bool committed){
  if(preparedOwnershipRoot!=root)return;
  preparedOwnershipRoot=null;
  if(applied&&!committed&&active.TryGetValue(root,out var go)&&go&&go.TryGetComponent<CaveReplacementClip>(out var clip)){
   // Only an exceptional failed activation needs to restore the old cut
   // synchronously; the old Density/terrain geometry is again authoritative.
   clip.Refresh(cutsByModule.TryGetValue(root,out var cuts)?cuts:emptyCuts);
  }
  clipTopologyDirty=true;dirtyModules.Add(root);nextClip=0f;
 }
 internal void NotifyUnifiedDensityCommitted(){GeometryRevision++;clipTopologyDirty=true;nextClip=0f;}
 void LateUpdate(){
  seams.Snapshots.PollCompleted(); // Step82: release completed native views on the main thread
        using var startupPhase72=Unlimited.WorldStartupGate.Loading?Unlimited.StartupDiagnostics.Measure("UndergroundCaveWorld.LateUpdate",false):default;

  // Poll in-flight clips/seams every frame against the last published cuts.
  // Re-index ownership on topology events or the ordinary short interval.
  int ownershipRevision=HybridDensityPatchProbe.GeometryOwnershipRevision;
  bool ownershipChanged=ownershipRevision!=lastDensityOwnershipRevision;
  if(ownershipChanged){clipTopologyDirty=true;lastDensityOwnershipRevision=ownershipRevision;}
  if(!ownershipChanged && Time.unscaledTime<nextClip)
  {
   if(pendingClips63.Count>0)
   {
    var ready=new List<Vector3Int>();
    foreach(var key in pendingClips63)
    {
     if(preparedOwnershipRoot.HasValue&&preparedOwnershipRoot.Value==key)continue;
     if(!active.TryGetValue(key,out var go)||!go||!go.TryGetComponent<CaveReplacementClip>(out var clip) ||
       clip.RefreshDeferred(cutsByModule.TryGetValue(key,out var cuts)?cuts:emptyCuts))ready.Add(key);
    }
    foreach(var key in ready)pendingClips63.Remove(key);
   }
   if(repairModuleSeams&&seams.HasPending)seams.RefreshLocal(active,dirtyModules,IsPortBlocked,material,transform);
   return;
  }
  nextClip=Time.unscaledTime+.2f; // the fast pending path above still polls every frame
  using var timing = Unlimited.DigTiming.Measure("caveLate");
  replacementBounds.Clear(); guardedFaces.Clear();
  float overlap=Mathf.Clamp(caveDensityOverlap,0f,1f);
  using(Unlimited.DigTiming.Measure("caveOwnershipCollect"))
   if(experimentalImportCaveDensity) foreach(var p in FindObjectsByType<HybridDensityPatchProbe>(FindObjectsSortMode.None)) p.CollectCaveReplacementBounds(replacementBounds,overlap>0f?guardedFaces:null);
  bool boundsChanged=!lastReplacementBounds.SetEquals(replacementBounds);
  bool cutsChanged=boundsChanged||lastOverlap!=overlap||!SameGuards();
  bool seamSettingsChanged=lastRepair!=repairModuleSeams||lastClipMaterial!=material;
  if(!clipTopologyDirty&&!cutsChanged&&!seamSettingsChanged&&pendingClips63.Count==0){
   if(repairModuleSeams&&seams.HasPending)using(Unlimited.DigTiming.Measure("62.pendingSeams"))seams.RefreshLocal(active,dirtyModules,IsPortBlocked,material,transform);
   return;
  }
  using(Unlimited.DigTiming.Measure("caveOwnershipIndex")){
   if(boundsChanged){
    replacementSet.Clear();replacementSet.UnionWith(replacementBounds);
    MarkDifference(lastReplacementBounds,replacementSet,dirtyModules);
    ownershipByModule.Clear();foreach(var box in replacementSet)IndexBounds(box,ownershipByModule,null);
    lastReplacementBounds.Clear();lastReplacementBounds.UnionWith(replacementSet);
   }
   if(cutsChanged){
    CaveReplacementClip.BuildOverlapCuts(replacementBounds,replacementSet,guardedFaces,overlap,overlapCuts);
    currentCuts.Clear();currentCuts.UnionWith(overlapCuts);
    MarkDifference(lastCuts,currentCuts,dirtyModules);
    cutsByModule.Clear();foreach(var box in currentCuts)IndexBounds(box,cutsByModule,null);
    lastCuts.Clear();lastCuts.UnionWith(currentCuts);
    lastGuardedFaces.Clear();foreach(var entry in guardedFaces)lastGuardedFaces.Add(entry.Key,entry.Value);
   }
   if(seamSettingsChanged)foreach(var key in active.Keys)dirtyModules.Add(key);
  }
  dirtyModules.UnionWith(pendingClips63);pendingClips63.Clear();
  int refreshed=0;
  using(Unlimited.DigTiming.Measure("caveClipRefresh"))foreach(var key in dirtyModules){
   if(!active.TryGetValue(key,out var go)||!go||!go.TryGetComponent<CaveReplacementClip>(out var clip))continue;
   if(preparedOwnershipRoot.HasValue&&preparedOwnershipRoot.Value==key){pendingClips63.Add(key);continue;}
   if(!clip.RefreshDeferred(cutsByModule.TryGetValue(key,out var cuts)?cuts:emptyCuts))pendingClips63.Add(key);refreshed++;
  }
  Unlimited.DigTiming.Count("caveDirtyModules",refreshed);
  using(Unlimited.DigTiming.Measure("caveSeams")) { if(repairModuleSeams) seams.RefreshLocal(active,dirtyModules,IsPortBlocked,material,transform); else seams.Clear(); }
  dirtyModules.Clear();lastOverlap=overlap;clipTopologyDirty=false;lastRepair=repairModuleSeams;lastClipMaterial=material;
 }
 void Clear(){
  using var timing=Unlimited.DigTiming.Measure("caveClear");
  CancelSurfaceWarmScan80();surfaceWarmRuntime80=false;surfaceWarmComplete89=false;surfaceWarmTerrains80.Clear();
  clipTopologyDirty=true;preparedOwnershipRoot=null;dirtyModules.Clear();pendingClips63.Clear();seams.Clear();
  foreach(var go in active.Values)if(go){go.SetActive(false);Destroy(go);}
  if(active.Count>0)GeometryRevision++;active.Clear();wanted.Clear();waitingSourceColliders1193.Clear();rejected.Clear();retry.Clear();next=0;surfaceWarmNext=0;surfaceWarmFound=false;
 }
 void OnDisable(){
  seams.Snapshots.DrainPending();Clear();StreamingStatus="Disabled";
  sourceBakeUsers1193=Mathf.Max(0,sourceBakeUsers1193-1);
  if(sourceBakeUsers1193==0)ReleaseSourceBakes1193();
 }
 void OnDestroy(){seams.ReleaseCache();if(owned)Destroy(owned);}

}
}
