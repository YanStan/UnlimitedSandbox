using Unity.Burst;
using System.Collections.Generic;
using UnityEngine;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unlimited.DensityTest;
using Unlimited.HybridWorld;
namespace Unlimited.Caves {
public sealed partial class UndergroundCaveWorld {
 // Preview uses only authored library meshes. A down bend receives the
 // lower up port; its side connects to the next up bend in the adjacent cell.
 // Step89: the authored port is fixed; only the heights below it depend on
 // the live Terrain snapshot. Reuse both, including between vertical cells.
 readonly Dictionary<(Mesh mesh,Quaternion rotation),(Vector2 min,Vector2 max)> surfacePortBounds89=new();
 readonly Dictionary<(int x,int z,Mesh mesh,Quaternion rotation),float> surfacePortHeights89=new();
 readonly List<Vector3> surfacePortVertices89=new();
 bool TrySurfacePortBounds89(Variant v,out (Vector2 min,Vector2 max) bounds){
  bounds=default;
  if(!v.mesh||!v.mesh.isReadable)return false;
  var key=(v.mesh,v.rotation);
  if(surfacePortBounds89.TryGetValue(key,out bounds))return true;
  var min=new Vector2(float.PositiveInfinity,float.PositiveInfinity);
  var max=new Vector2(float.NegativeInfinity,float.NegativeInfinity);
  int count=0;
  v.mesh.GetVertices(surfacePortVertices89);
  foreach(var local in surfacePortVertices89){
   var p=v.rotation*(local-Vector3.one*25f);
   if(Mathf.Abs(p.y-25f)>.002f||p.x*p.x+p.z*p.z>100f)continue;
   var xz=new Vector2(p.x,p.z);
   min=Vector2.Min(min,xz);max=Vector2.Max(max,xz);count++;
  }
  surfacePortVertices89.Clear();
  if(count<3)return false;
  bounds=(min,max);
  if(surfacePortBounds89.Count>=512)surfacePortBounds89.Clear();
  surfacePortBounds89[key]=bounds;return true;
 }
 bool TrySurfacePortHeight89(float x,float z,out float height){
  int best=-1, resolution=-1;
  height=0;
  for(int i=0;i<surfaceTerrain55.Count;i++){
   var t=surfaceTerrain55[i];if(!t.usable)continue;
   var p=t.position;var s=t.size;
   if(x<p.x||z<p.z||x>p.x+s.x||z>p.z+s.z)continue;
   if(t.heightRes>resolution){best=i;resolution=t.heightRes;}
  }
  if(best<0)return false;
  var tile=surfaceTerrain55[best];
  height=tile.position.y+tile.data.GetInterpolatedHeight(
   (x-tile.position.x)/tile.size.x,(z-tile.position.z)/tile.size.z);
  return !float.IsNaN(height)&&!float.IsInfinity(height);
 }
 bool SurfacePortClear(Vector3Int c,Variant v,Terrain[] terrains,out bool clear){
  clear=false;
  if(!TrySurfacePortBounds89(v,out var bounds))return false;
  var key=(c.x,c.z,v.mesh,v.rotation);
  if(!surfacePortHeights89.TryGetValue(key,out float highest)){
   var center=new Vector2(c.x*50f+25f,c.z*50f+25f);
   var min=center+bounds.min;var max=center+bounds.max;
   int nx=Mathf.Max(1,Mathf.CeilToInt((max.x-min.x)*2));
   int nz=Mathf.Max(1,Mathf.CeilToInt((max.y-min.y)*2));
   highest=float.NegativeInfinity;
   for(int x=0;x<=nx;x++)for(int z=0;z<=nz;z++){
    if(!TrySurfacePortHeight89(Mathf.Lerp(min.x,max.x,x/(float)nx),
        Mathf.Lerp(min.y,max.y,z/(float)nz),out float h))return false;
    highest=Mathf.Max(highest,h);
   }
   // Never cache incomplete terrain coverage.
   if(surfacePortHeights89.Count>=4096)surfacePortHeights89.Clear();
   surfacePortHeights89[key]=highest;
   Unlimited.DigTiming.Count("89.portHeightMiss",1);
  }else Unlimited.DigTiming.Count("89.portHeightHit",1);
  clear=c.y*50f+50f>=highest+1f;
  return true;
 }
 bool PickSurfaceBend(Vector3Int c,int mask,Quaternion rotation,out Variant result){
  result=default;
  var pool=variants[mask];if(pool==null||pool.Count==0)return false;
  int first=(int)(Hash(c,19391)% (uint)pool.Count);
  for(int i=0;i<pool.Count;i++){
   var v=pool[(first+i)%pool.Count];
   if(v.mesh && Quaternion.Angle(v.rotation,rotation)<.1f){result=v;return true;}
  }
  return false;
 }
 // Step55: cache only route plans, never geometry or ownership state.
 struct SurfacePlan55Entry {
  public bool success;
  public Vector3Int exit;
  public List<(Vector3Int cell,Variant variant)> chain;
 }
 readonly Dictionary<(Vector3Int cell,Mesh mesh,Quaternion rotation,int mask),SurfacePlan55Entry> surfacePlans55 = new();
 readonly List<(Terrain terrain,TerrainData data,Vector3 position,Vector3 size,bool usable,int heightRes,int holesRes)> surfaceTerrain55 = new();
 int surfaceSeed89;
 // A conservative periodic fallback also covers edits by tools that fail to
 // publish TerrainCallbacks; ordinary movement never expires plans.
 float surfaceValidateFallback89;
 static uint surfaceHeightRevision55;
 static readonly Dictionary<Terrain,uint> routeTileRevisions=new();
 uint surfaceSeenRevision55;
 [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
 static void InstallSurfacePlan55Invalidation(){
  TerrainCallbacks.heightmapChanged -= SurfaceHeightChanged55;
  TerrainCallbacks.heightmapChanged += SurfaceHeightChanged55;
  routeTileRevisions.Clear();
  unchecked { surfaceHeightRevision55++; }
 }
 static void SurfaceHeightChanged55(Terrain terrain,RectInt region,bool synched){
  unchecked {surfaceHeightRevision55++; if(terrain)routeTileRevisions[terrain]=surfaceHeightRevision55;}
  if(routeTileRevisions.Count>128 && surfaceHeightRevision55%32==0){
   var dead=new List<Terrain>();
   foreach(var t in routeTileRevisions.Keys)if(!t)dead.Add(t);
   foreach(var t in dead)routeTileRevisions.Remove(t);
  }
 }
 static uint RouteTileRevision(Terrain t)=>routeTileRevisions.TryGetValue(t,out uint revision)?revision:0;
 static (Terrain terrain,TerrainData data,Vector3 position,Vector3 size,bool usable,int heightRes,int holesRes)
 ReadSurfaceTerrain89(Terrain t){
  var d=t?t.terrainData:null;
  var p=t?t.GetPosition():Vector3.zero;
  var s=d?d.size:Vector3.zero;
  int hr=d?d.heightmapResolution:0, holes=d?d.holesResolution:0;
  bool usable=t&&t.isActiveAndEnabled&&t.drawHeightmap&&d
   &&s.x==WorldCoordinates.TileSize&&s.z==WorldCoordinates.TileSize
   &&holes>=WorldCoordinates.TileSize&&hr==holes+1;
  return (t,d,p,s,usable,hr,holes);
 }
 void ValidateSurfacePlan55Terrain(Terrain[] terrains){
  float now=Time.realtimeSinceStartup;
  bool changed=surfaceSeenRevision55!=surfaceHeightRevision55||surfaceSeed89!=seed
   ||surfaceTerrain55.Count!=terrains.Length||now>=surfaceValidateFallback89;
  if(!changed)for(int i=0;i<terrains.Length;i++){
   if(!surfaceTerrain55[i].Equals(ReadSurfaceTerrain89(terrains[i]))){changed=true;break;}
  }
  if(!changed)return;
  surfacePlans55.Clear();surfacePortHeights89.Clear();surfaceTerrain55.Clear();
  surfaceSeenRevision55=surfaceHeightRevision55;surfaceSeed89=seed;
  surfaceValidateFallback89=now+60f;
  foreach(var t in terrains)surfaceTerrain55.Add(ReadSurfaceTerrain89(t));
  Unlimited.DigTiming.Count("55.planInvalidation",1);
 }
 bool TryPlanSurfaceChain(Vector3Int cell, Variant variant,Terrain[] terrains,out List<(Vector3Int cell,Variant variant)> chain,out Vector3Int exit) {
  using var profile55=Unlimited.DigTiming.Measure("55.planLookup");
  ValidateSurfacePlan55Terrain(terrains);
  var key=(cell,variant.mesh,variant.rotation,variant.mask);
  if(surfacePlans55.TryGetValue(key,out var entry)){
   Unlimited.DigTiming.Count(entry.success?"55.planHit":"55.planNegativeHit",1);
   chain=new List<(Vector3Int cell,Variant variant)>(entry.chain);exit=entry.exit;return entry.success;
  }
  Unlimited.DigTiming.Count("55.planMiss",1);
  bool success=ComputeSurfacePlan55(cell,variant,terrains,out chain,out exit,out bool cacheable);
  if(cacheable){
   if(surfacePlans55.Count>=2048)surfacePlans55.Clear();
   surfacePlans55[key]=new SurfacePlan55Entry{success=success,exit=exit,chain=new List<(Vector3Int cell,Variant variant)>(chain)};
  }else Unlimited.DigTiming.Count("55.planUnready",1);
  return success;
 }
 bool ComputeSurfacePlan55(Vector3Int cell, Variant variant,Terrain[] terrains,out List<(Vector3Int cell,Variant variant)> chain,out Vector3Int exit,out bool cacheable) {
  using var profile53 = Unlimited.DigTiming.Measure("TryPlanSurfaceChain");
  cacheable=true;
  chain=new List<(Vector3Int cell,Variant variant)>();exit=cell;
  var c=cell;var up=variant;
  bool complete=false;
  for(int level=0;level<=8;level++){
   if(!SurfacePortClear(c,up,terrains,out bool clear)){cacheable=false;return false;}
   if(clear){complete=true;break;}
   if(level==8)break;
   int side=Face(up.rotation*Vector3.right);
   var downCell=c+Vector3Int.up;
   if(!PickSurfaceBend(downCell,(1<<side)|8,up.rotation,out var down))return false;
   var nextCell=downCell+D[side];
   var nextRotation=Quaternion.AngleAxis(180f,Vector3.up)*up.rotation;
   int opposite=Face(nextRotation*Vector3.right);
   if(!PickSurfaceBend(nextCell,(1<<opposite)|4,nextRotation,out var next))return false;
   chain.Add((downCell,down));chain.Add((nextCell,next));
   c=nextCell;up=next;
  }
  exit=c;return complete;
 }

 // The route is an immutable recipe for virgin air, not a Density chunk.
 // Ownership, materials, stitching, colliders and edits belong to HybridDensityPatchProbe.
 internal sealed class SurfaceRoute {
  public Vector3Int root;
  public GameObject module;
  public UndergroundCaveWorld world;
  public uint revision;
  public Dictionary<Vector3Int,SurfaceBakeBlock> baked;
  public readonly Dictionary<Vector2Int,HashSet<int>> bands=new();
  public readonly Dictionary<Vector2Int,HashSet<int>> affected=new();
  public readonly HashSet<Vector2Int> surfaceColumns=new();
  internal readonly List<((Terrain terrain,TerrainData data,Vector3 position,Vector3 size,bool usable,int heightRes,int holesRes) state,uint revision)> terrainStamps=new();
  int currentFrame=-1;
  uint currentRevision;
  bool currentResult;
  public bool Current {
   get {
    if(!world||!world.isActiveAndEnabled)return false;
    if(currentFrame==Time.frameCount&&currentRevision==surfaceHeightRevision55)return currentResult;
    currentFrame=Time.frameCount;currentRevision=surfaceHeightRevision55;
    currentResult=false;
    foreach(var stamp in terrainStamps){
     var t=stamp.state.terrain;
     if(!t || !stamp.state.Equals(ReadSurfaceTerrain89(t)) || RouteTileRevision(t)!=stamp.revision)return false;
    }
    return currentResult=terrainStamps.Count>0;
   }
  }
  public bool RootAlive => module && module.activeInHierarchy;
  public bool TrySample(int x,int y,int z,out float value){
   value=float.PositiveInfinity;
   foreach(var b in baked){
    var p=new Vector3Int(x,y,z)-b.Key*50;
    if(p.x<0||p.x>50||p.y<0||p.y>50||p.z<0||p.z>50)continue;
    value=Mathf.Min(value,b.Value.Sample(p.x,p.y,p.z));
   }
   return !float.IsInfinity(value);
  }
  // Reuse one uploaded descriptor/bake buffer during the whole entrance
  // transaction (Step54). The immutable bytes still belong to module assets.
  NativeArray<SurfaceDensitySource> sharedDescriptors;
  NativeArray<byte> sharedBytes;
  public void BeginSampling(){
   if(sharedDescriptors.IsCreated)return;
   const int stride=51*51*51*2;
   try{
    sharedDescriptors=new NativeArray<SurfaceDensitySource>(baked.Count,Allocator.Persistent);
    sharedBytes=new NativeArray<byte>(baked.Count*stride,Allocator.Persistent);
    int i=0;
    foreach(var entry in baked){
     var b=entry.Value;var o=entry.Key*50;
     NativeArray<byte>.Copy(b.data,0,sharedBytes,i*stride,stride);
     sharedDescriptors[i]=new SurfaceDensitySource{origin=new int3(o.x,o.y,o.z),offset=i*stride+2*b.offset,stride=new int3(2*b.sx,2*b.sy,2*b.sz)};
     i++;
    }
   }catch{EndSampling();throw;}
  }
  public void EndSampling(){
   if(sharedBytes.IsCreated)sharedBytes.Dispose();
   if(sharedDescriptors.IsCreated)sharedDescriptors.Dispose();
   sharedBytes=default;sharedDescriptors=default;
  }
  // Only a source of virgin-air samples, never a second chunk/mesh path.
  public float[] SampleColumns(int wx,int wz,int fromY,int length){
   using var timing=Unlimited.DigTiming.Measure("entranceDensityJobComplete");
   bool overlap=false;
   foreach(var b in baked){
    var o=b.Key*50;
    if(o.x>wx+23||o.x+50<wx||o.z>wz+23||o.z+50<wz||o.y>fromY+length-1||o.y+50<fromY)continue;
    overlap=true;break;
   }
   if(!overlap)return null;
   bool temporary=!sharedDescriptors.IsCreated;
   try{
    BeginSampling();
    using var output=new NativeArray<float>(24*24*length,Allocator.TempJob);
    new SurfaceDensityJob{sources=sharedDescriptors,bytes=sharedBytes,origin=new int3(wx,fromY,wz),length=length,output=output}.Schedule(output.Length,128).Complete();
    return output.ToArray();
   }finally{if(temporary)EndSampling();}
  }

 }
 struct SurfaceDensitySource {public int3 origin,stride;public int offset;}
 [BurstCompile]
 struct SurfaceDensityJob : IJobParallelFor {
  [ReadOnly] public NativeArray<SurfaceDensitySource> sources;
  [ReadOnly] public NativeArray<byte> bytes;
  [WriteOnly] public NativeArray<float> output;
  public int3 origin;public int length;
  public void Execute(int i){
   int j=i/length;
   int3 p=origin+new int3(j/24,i%length,j%24);
   float value=128f;
   for(int k=0;k<sources.Length;k++){
    var s=sources[k];int3 q=p-s.origin;
    if(math.any(q<0)||math.any(q>50))continue;
    int a=s.offset+q.x*s.stride.x+q.y*s.stride.y+q.z*s.stride.z;
    float d=unchecked((short)(bytes[a]|(bytes[a+1]<<8)))/256f;
    value=math.min(value,d);
   }
   output[i]=value;
  }
 }

 void AttachSurfaceMouth(GameObject owner,Vector3Int root,Variant rootVariant){
  using var timing=Unlimited.DigTiming.Measure("AttachSurfaceMouth");
  if(!owner||!owner.activeInHierarchy)return;
  if(HybridDensityPatchProbe.TryReuseSurfaceRoute(this,owner,root))return;
  var terrains=Terrain.activeTerrains;
  if(!TryPlanSurfaceChain(root,rootVariant,terrains,out var chain,out _)){
   ScheduleSurfaceDensityRetry(owner,root,rootVariant);return;
  }
  PlanSurfaceDensity(owner,root,rootVariant,chain,terrains);
 }
 void PlanSurfaceDensity(GameObject owner,Vector3Int root,Variant rootVariant,List<(Vector3Int cell,Variant variant)> chain,Terrain[] terrains){
  using var profile=Unlimited.DigTiming.Measure("64.planRoute");
  var watch=System.Diagnostics.Stopwatch.StartNew();
  var sources=new Dictionary<Vector3Int,Variant>{{root,rootVariant}};
  foreach(var item in chain)sources[item.cell]=item.variant;
  foreach(var v in sources.Values)if(!v.mesh||!densityCache.ContainsKey(v.mesh)){Debug.LogWarning("[CaveUnifiedDensity64] missing bake; repair the density library in Edit Mode");return;}
  // Snapshot only the heightmap rectangle needed by the chain and its halos.
  var min=root*50;var max=min+Vector3Int.one*50;
  foreach(var item in chain){min=Vector3Int.Min(min,item.cell*50);max=Vector3Int.Max(max,item.cell*50+Vector3Int.one*50);}
  min-=Vector3Int.one*20;max+=Vector3Int.one*20;
  var heightTiles=new List<SurfaceHeightBlock>();
  var routeTerrains=new List<Terrain>();
  foreach(var t in terrains){
   if(!t||!t.isActiveAndEnabled||!t.drawHeightmap||!t.terrainData)continue;
   var d=t.terrainData;var o=t.GetPosition();var size=d.size;
   if(size.x!=WorldCoordinates.TileSize||size.z!=WorldCoordinates.TileSize||d.holesResolution<WorldCoordinates.TileSize||d.heightmapResolution!=d.holesResolution+1)continue;
   if(max.x<o.x||max.z<o.z||min.x>o.x+size.x||min.z>o.z+size.z)continue;
   int r=d.heightmapResolution-1;
   int x0=Mathf.Clamp(Mathf.FloorToInt((min.x-o.x)/size.x*r),0,r),z0=Mathf.Clamp(Mathf.FloorToInt((min.z-o.z)/size.z*r),0,r);
   int x1=Mathf.Clamp(Mathf.CeilToInt((max.x-o.x)/size.x*r)+1,0,r),z1=Mathf.Clamp(Mathf.CeilToInt((max.z-o.z)/size.z*r)+1,0,r);
   heightTiles.Add(new SurfaceHeightBlock{origin=o,size=size,res=r,x0=x0,z0=z0,data=d.GetHeights(x0,z0,x1-x0+1,z1-z0+1)});
   routeTerrains.Add(t);
  }
  int width=max.x-min.x+1,depth=max.z-min.z+1;
  var heights=new float[width*depth];var heightState=new byte[heights.Length];
  bool Height(int x,int z,out float h){
   h=0;if(x<min.x||x>max.x||z<min.z||z>max.z)return false;
   int i=(z-min.z)*width+x-min.x;
   if(heightState[i]!=0){h=heights[i];return heightState[i]==1;}
   SurfaceHeightBlock best=null;
   foreach(var t in heightTiles)if(x>=t.origin.x&&z>=t.origin.z&&x<=t.origin.x+t.size.x&&z<=t.origin.z+t.size.z&&(best==null||t.res>best.res))best=t;
   if(best==null){heightState[i]=2;return false;}
   h=best.Sample(x,z);heights[i]=h;heightState[i]=1;return true;
  }
  var baked=new Dictionary<Vector3Int,SurfaceBakeBlock>();
  foreach(var item in sources)baked.Add(item.Key,new SurfaceBakeBlock(item.Value.rotation,densityCache[item.Value.mesh]));
  var keys=new HashSet<Vector3Int>();int missing=0; using(Unlimited.DigTiming.Measure("54.scanCandidateSections")){
  // The route imports the baked air of BOTH the root bend and the upper
  // chain. Its render coverage must use exactly the same source set.
  // Previously an entrance with a nonempty chain omitted the root here.
  // A neighbouring surface-only Density column could therefore have no
  // underground band even though it received route samples in its halo.
  foreach(var item in baked){
   var origin=item.Key*50;
   var block=item.Value;
   for(int x=0;x<=50;x++)for(int z=0;z<=50;z++){
    if(!Height(origin.x+x,origin.z+z,out float h)){missing++;continue;}
    int top=Mathf.Min(50,Mathf.CeilToInt(h-origin.y)+1);
    for(int y=0;y<=top;y++){
     var p=origin+new Vector3Int(x,y,z);
     float d=block.Sample(x,y,z);
     if(d>1f)continue;
     var lo=Vector3Int.FloorToInt(((Vector3)p-Vector3.one*4f)/16f);
     var hi=Vector3Int.FloorToInt(((Vector3)p+Vector3.one*4f)/16f);
     for(int a=lo.x;a<=hi.x;a++)for(int b=lo.y;b<=hi.y;b++)for(int c=lo.z;c<=hi.z;c++)keys.Add(new Vector3Int(a,b,c));
    }
   }
  }
  }
  // Complete the entire surface band of each affected 16m footprint.
  // A steep slope can cross several vertical sections, even outside the cave void.
  var surfaceColumns=new HashSet<Vector2Int>(); int originalCount=0; using(Unlimited.DigTiming.Measure("54.surfaceBandCoverage")){
  foreach(var k in keys){
   bool touches=false;
   for(int x=0;x<=16&&!touches;x++)for(int z=0;z<=16;z++)
    if(Height(k.x*16+x,k.z*16+z,out float h)&&h>=k.y*16-2&&h<=(k.y+1)*16+2){touches=true;break;}
   if(touches)surfaceColumns.Add(new Vector2Int(k.x,k.z));
  }
  originalCount=keys.Count;
  foreach(var c in surfaceColumns){
   float low=float.PositiveInfinity,high=float.NegativeInfinity;
   for(int x=0;x<=16;x++)for(int z=0;z<=16;z++){
    if(!Height(c.x*16+x,c.y*16+z,out float h)){missing++;continue;}
    low=Mathf.Min(low,h);high=Mathf.Max(high,h);
   }
   if(float.IsInfinity(low))continue;
   for(int y=Mathf.FloorToInt((low-2)/16);y<=Mathf.FloorToInt((high+2)/16);y++)keys.Add(new Vector3Int(c.x,y,c.y));
  }
  }
  Unlimited.DigTiming.Count("64.plannedBands",keys.Count);
  double planMs=watch.Elapsed.TotalMilliseconds;

  if(missing!=0||surfaceColumns.Count==0||keys.Count==0){
   ScheduleSurfaceDensityRetry(owner,root,rootVariant);return;
  }
  var route=new SurfaceRoute{root=root,module=owner,world=this,revision=surfaceHeightRevision55,baked=baked};
  foreach(var t in routeTerrains)route.terrainStamps.Add((ReadSurfaceTerrain89(t),RouteTileRevision(t)));
  foreach(var k in keys){
   var address=new Vector2Int(k.x*16,k.z*16);
   if(!route.bands.TryGetValue(address,out var ys)){ys=new HashSet<int>();route.bands.Add(address,ys);}
   ys.Add(k.y*16);
  }
  foreach(var c in surfaceColumns)route.surfaceColumns.Add(c*16);
  // Every column whose ordinary 4m halo overlaps a route gets the same source.
  foreach(var entry in route.bands)for(int x=-1;x<=1;x++)for(int z=-1;z<=1;z++){
   var address=entry.Key+new Vector2Int(x*16,z*16);
   if(!route.affected.TryGetValue(address,out var ys)){ys=new HashSet<int>();route.affected.Add(address,ys);}
   ys.UnionWith(entry.Value);
  }
  if(!HybridDensityPatchProbe.QueueSurfaceRoute(route)){
   ScheduleSurfaceDensityRetry(owner,root,rootVariant);return;
  }
  Debug.Log($"[CaveUnifiedDensity64] planned root={root} columns={route.bands.Count} bands={keys.Count} planMs={planMs:F1}");
 }
 internal void RetryUnifiedSurfaceRoute(GameObject owner,Vector3Int root){
  if(owner&&owner.activeInHierarchy&&ResolveDensityCell(root,out var v)==DensityStatus.Known)ScheduleSurfaceDensityRetry(owner,root,v);
 }
 readonly HashSet<GameObject> retryingSurfaceRoots=new();
 void ScheduleSurfaceDensityRetry(GameObject owner,Vector3Int root,Variant variant){
  if(owner&&retryingSurfaceRoots.Add(owner))StartCoroutine(RetrySurfaceDensity(owner,root,variant));
 }
 System.Collections.IEnumerator RetrySurfaceDensity(GameObject owner,Vector3Int root,Variant variant){
  yield return new WaitForSecondsRealtime(.25f);
  retryingSurfaceRoots.Remove(owner);
  if(owner&&owner.activeInHierarchy&&isActiveAndEnabled)AttachSurfaceMouth(owner,root,variant);
 }
 sealed class SurfaceHeightBlock {
  public Vector3 origin,size;public int res,x0,z0;public float[,] data;
  public float Sample(int x,int z){
   float u=Mathf.Clamp((x-origin.x)/size.x*res,0,res),v=Mathf.Clamp((z-origin.z)/size.z*res,0,res);
   int a=Mathf.FloorToInt(u),b=Mathf.FloorToInt(v),c=Mathf.Min(a+1,res),d=Mathf.Min(b+1,res);
   return origin.y+size.y*Mathf.Lerp(Mathf.Lerp(data[b-z0,a-x0],data[b-z0,c-x0],u-a),Mathf.Lerp(data[d-z0,a-x0],data[d-z0,c-x0],u-a),v-b);
  }
 }
 internal sealed class SurfaceBakeBlock {
  public readonly byte[] data;public readonly int offset,sx,sy,sz;
  static int Index(Vector3 p)=>Mathf.RoundToInt(p.x)+51*(Mathf.RoundToInt(p.y)+51*Mathf.RoundToInt(p.z));
  public SurfaceBakeBlock(Quaternion rotation,byte[] bytes){
   data=bytes;var inv=Quaternion.Inverse(rotation);var center=Vector3.one*25f;
   offset=Index(center-inv*center);sx=Index(inv*Vector3.right);sy=Index(inv*Vector3.up);sz=Index(inv*Vector3.forward);
  }
  public float Sample(int x,int y,int z){int i=2*(offset+x*sx+y*sy+z*sz);return unchecked((short)(data[i]|(data[i+1]<<8)))/256f;}
 }

 }
}
