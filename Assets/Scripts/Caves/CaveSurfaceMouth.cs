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
 Material SurfaceDensityMaterial(MeshFilter f,Terrain[] terrains) {
  using var profile53 = Unlimited.DigTiming.Measure("SurfaceDensityMaterial");
  var mesh=f.sharedMesh; var vertices=mesh.vertices;
  var uv=new List<Vector2>(vertices.Length);
  var weights=new List<Vector2>(vertices.Length);
  float threshold=Mathf.Max(0f,roofClearance)*.5f;
  bool deep=false,shallow=false; Terrain source=null;
  foreach(var v in vertices){
   var w=f.transform.TransformPoint(v); Terrain tile=null;
   foreach(var t in terrains){if(!t||!t.terrainData)continue;var tileOrigin=t.GetPosition();var size=t.terrainData.size;
    if(w.x>=tileOrigin.x&&w.x<=tileOrigin.x+size.x&&w.z>=tileOrigin.z&&w.z<=tileOrigin.z+size.z){tile=t;break;}}
   if(!tile)return material;
   if(!source)source=tile;
   var o=tile.GetPosition(); var d=tile.terrainData;
   float depth=o.y+d.GetInterpolatedHeight(Mathf.Clamp01((w.x-o.x)/d.size.x),Mathf.Clamp01((w.z-o.z)/d.size.z))-w.y;
   deep|=depth>=threshold-1f; shallow|=depth<threshold+1f;
   uv.Add(new Vector2(depth,1f));
   var normal=d.GetInterpolatedNormal(Mathf.Clamp01((w.x-o.x)/d.size.x),Mathf.Clamp01((w.z-o.z)/d.size.z));
   float exposed=Mathf.InverseLerp(.03f,.8f,depth);
   float soil=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.48f,.68f,normal.y));
   weights.Add(new Vector2(exposed*soil,exposed));
  }
  mesh.SetUVs(1,uv);
  if(!shallow||!source||!source.materialTemplate)return material;
  var m=new Material(source.materialTemplate){name="Hybrid Density - "+source.materialTemplate.name};
  var soilTexture=Resources.Load<Texture2D>("UnlimitedBuildTextures/Soil");
  if(soilTexture&&m.HasProperty("_ExcavatedBlend")){m.SetFloat("_ExcavatedBlend",1f);m.SetTexture("_ExcavatedSoil",soilTexture);mesh.SetUVs(2,weights);}
  if(m.HasProperty("_HybridHoleEnabled"))m.SetFloat("_HybridHoleEnabled",0f);
  if(m.HasProperty("_DensityRockEnabled")){
   m.DisableKeyword("UNLIMITED_DENSITY_DEEP_ROCK");m.SetFloat("_DensityRockEnabled",0f);
   if(deep&&material){mesh.SetUVs(1,uv);m.EnableKeyword("UNLIMITED_DENSITY_DEEP_ROCK");m.SetFloat("_DensityRockEnabled",1f);m.SetFloat("_DensityRockDepth",threshold);m.SetFloat("_DensityRockScale",material.GetFloat("_WorldScale"));m.SetFloat("_DensityRockBrightness",material.GetFloat("_Brightness"));}
  }
  f.GetComponent<CaveSurfaceMouthLifetime>().ownedMaterial=m;
  return m;
 }
 // Preview uses only authored library meshes. A down bend receives the
 // lower up port; its side connects to the next up bend in the adjacent cell.
 bool SurfacePortClear(Vector3Int c, Variant v, Terrain[] terrains, out bool clear) {
  clear=false;
  if(!v.mesh || !v.mesh.isReadable)return false;
  var center=(Vector3)c*50f+Vector3.one*25f;
  var top=center+Vector3.up*25f;
  var min=new Vector2(float.PositiveInfinity,float.PositiveInfinity);
  var max=new Vector2(float.NegativeInfinity,float.NegativeInfinity);
  int count=0;
  foreach(var local in v.mesh.vertices){
   var p=center+v.rotation*(local-Vector3.one*25f);
   if(Mathf.Abs(p.y-top.y)>.002f)continue;
   if((new Vector2(p.x-top.x,p.z-top.z)).sqrMagnitude>100f)continue;
   min=Vector2.Min(min,new Vector2(p.x,p.z));max=Vector2.Max(max,new Vector2(p.x,p.z));count++;
  }
  if(count<3)return false;
  int nx=Mathf.Max(1,Mathf.CeilToInt((max.x-min.x)*2));
  int nz=Mathf.Max(1,Mathf.CeilToInt((max.y-min.y)*2));
  clear=true;
  for(int x=0;x<=nx;x++)for(int z=0;z<=nz;z++){
   if(!TryEntranceHeight(terrains,Mathf.Lerp(min.x,max.x,x/(float)nx),Mathf.Lerp(min.y,max.y,z/(float)nz),out float h))return false;
   if(top.y<h+1f)clear=false;
  }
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
  public float expires;
  public Vector3Int exit;
  public List<(Vector3Int cell,Variant variant)> chain;
 }
 readonly Dictionary<(Vector3Int cell,Mesh mesh,Quaternion rotation,int mask),SurfacePlan55Entry> surfacePlans55 = new();
 readonly List<(Terrain terrain,TerrainData data,Vector3 position,Vector3 size)> surfaceTerrain55 = new();
 static uint surfaceHeightRevision55;
 uint surfaceSeenRevision55;
 [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
 static void InstallSurfacePlan55Invalidation(){
  TerrainCallbacks.heightmapChanged -= SurfaceHeightChanged55;
  TerrainCallbacks.heightmapChanged += SurfaceHeightChanged55;
  unchecked { surfaceHeightRevision55++; }
 }
 static void SurfaceHeightChanged55(Terrain terrain,RectInt region,bool synched){unchecked {surfaceHeightRevision55++;}}
 void ValidateSurfacePlan55Terrain(Terrain[] terrains){
  bool changed=surfaceSeenRevision55!=surfaceHeightRevision55 || surfaceTerrain55.Count!=terrains.Length;
  if(!changed)for(int i=0;i<terrains.Length;i++){
   var t=terrains[i];var old=surfaceTerrain55[i];var d=t?t.terrainData:null;
   if(old.terrain!=t||old.data!=d||(t&& !old.position.Equals(t.GetPosition()))||(d&&!old.size.Equals(d.size))){changed=true;break;}
  }
  if(!changed)return;
  surfacePlans55.Clear();surfaceTerrain55.Clear();surfaceSeenRevision55=surfaceHeightRevision55;
  foreach(var t in terrains){var d=t?t.terrainData:null;surfaceTerrain55.Add((t,d,t?t.GetPosition():Vector3.zero,d?d.size:Vector3.zero));}
  Unlimited.DigTiming.Count("55.planInvalidation",1);
 }
 bool TryPlanSurfaceChain(Vector3Int cell, Variant variant,Terrain[] terrains,out List<(Vector3Int cell,Variant variant)> chain,out Vector3Int exit) {
  using var profile55=Unlimited.DigTiming.Measure("55.planLookup");
  ValidateSurfacePlan55Terrain(terrains);
  var key=(cell,variant.mesh,variant.rotation,variant.mask);
  float now=Time.realtimeSinceStartup;
  if(surfacePlans55.TryGetValue(key,out var entry)&&now<entry.expires){
   Unlimited.DigTiming.Count(entry.success?"55.planHit":"55.planNegativeHit",1);
   chain=new List<(Vector3Int cell,Variant variant)>(entry.chain);exit=entry.exit;return entry.success;
  }
  Unlimited.DigTiming.Count("55.planMiss",1);
  bool success=ComputeSurfacePlan55(cell,variant,terrains,out chain,out exit,out bool cacheable);
  if(cacheable){
   if(surfacePlans55.Count>=2048)surfacePlans55.Clear();
   surfacePlans55[key]=new SurfacePlan55Entry{success=success,expires=now+(success?10f:2f),exit=exit,chain=new List<(Vector3Int cell,Variant variant)>(chain)};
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
 void AttachSurfaceMouth(GameObject parent, Vector3Int cell, Variant variant) {
  using var profile53 = Unlimited.DigTiming.Measure("AttachSurfaceMouth");
  var terrains=Terrain.activeTerrains;
  if(!TryPlanSurfaceChain(cell,variant,terrains,out var chain,out var c)){if(surfaceDensityPlanOnly)StartCoroutine(RetrySurfaceDensity(parent,cell,variant));return;}
  if(surfaceDensityPlanOnly){
   PreviewDirectSurfaceDensity(parent,cell,variant,chain,terrains);
   return;
  }
  var surfaceTimer=System.Diagnostics.Stopwatch.StartNew();
  var segments=new List<(Vector3 a,Vector3 b)>();
  var clipped=new List<(Vector3Int cell,Variant variant,Mesh mesh)>();
  foreach(var item in chain){
   if(!ClipSurfaceBend(item.cell,item.variant,terrains,segments,out var mesh)){foreach(var old in clipped)if(old.mesh)Destroy(old.mesh);return;}
   if(mesh)clipped.Add((item.cell,item.variant,mesh));
  }
  double buildMs=surfaceTimer.Elapsed.TotalMilliseconds;
  foreach(var item in clipped){
   var v=item.variant;
   var go=new GameObject("Surface bend "+item.cell);
   go.transform.SetParent(parent.transform,true);
   go.transform.SetPositionAndRotation((Vector3)item.cell*50f+Vector3.one*25f-v.rotation*(Vector3.one*25f),v.rotation);
   go.AddComponent<MeshFilter>().sharedMesh=item.mesh;
   go.AddComponent<CaveSurfaceMouthLifetime>().mesh=item.mesh;
   go.AddComponent<MeshRenderer>().sharedMaterial=material;
   go.layer=parent.layer;
   var collider=go.AddComponent<MeshCollider>();
   collider.convex=false;
   collider.isTrigger=false;
   collider.cookingOptions=MeshColliderCookingOptions.CookForFasterSimulation | MeshColliderCookingOptions.EnableMeshCleaning | MeshColliderCookingOptions.WeldColocatedVertices;
   collider.sharedMesh=item.mesh;
   collider.enabled=true;
   Debug.Log($"[CaveSurfaceMesh] collider={collider.enabled}, mesh={collider.sharedMesh!=null}, triangles={item.mesh.GetIndexCount(0)/3}, bounds={collider.bounds.size}");
  }
  var rings=BuildMouthRings(segments,out int invalid);
  var ringObject=new GameObject("Surface intersection rings");
  ringObject.transform.SetParent(parent.transform,false);
  var preview=ringObject.AddComponent<CaveSurfaceRingPreview>();
  foreach(var ring in rings){
   var local=new Vector3[ring.Count];for(int i=0;i<local.Length;i++)local[i]=ringObject.transform.InverseTransformPoint(ring[i]);
   preview.rings.Add(local);
  }
  if(rings.Count>0) { OpenMouthHoles(rings,terrains,ringObject); }
  else Debug.LogWarning($"[CaveSurfaceHoles] no closed rings; segments={segments.Count}, invalid={invalid}");
  Physics.SyncTransforms();
  Debug.Log($"[CaveSurfaceStep15] {cell}: buildMs={buildMs:F1}, totalMs={surfaceTimer.Elapsed.TotalMilliseconds:F1}, densityRim=false");
  Debug.Log($"[CaveSurfaceRing] {cell}: segments={segments.Count}, closed={rings.Count}, invalidComponents={invalid}");
  Debug.Log($"[CaveSurfaceMesh] {cell}: clipped modular preview, added={clipped.Count}, exit={c}, complete=true");
 }

 // Step 17: build the full extension from baked density, without clipping meshes.
 // Preview only: do not cut Terrain or change the root module's ownership.
 void PreviewDirectSurfaceDensity(GameObject owner,Vector3Int root,Variant rootVariant,List<(Vector3Int cell,Variant variant)> chain,Terrain[] terrains){
  using var profile53 = Unlimited.DigTiming.Measure("PreviewDirectSurfaceDensity");
  var watch=System.Diagnostics.Stopwatch.StartNew();
  var sources=new Dictionary<Vector3Int,Variant>();
  sources[root]=rootVariant;
  foreach(var item in chain)sources[item.cell]=item.variant;
  foreach(var v in sources.Values)if(!v.mesh||!densityCache.ContainsKey(v.mesh)){Debug.LogWarning("[CaveSurfaceStep20] missing bake");return;}
  // Snapshot only the heightmap rectangle needed by the chain and its halos.
  var min=root*50;var max=min+Vector3Int.one*50;
  foreach(var item in chain){min=Vector3Int.Min(min,item.cell*50);max=Vector3Int.Max(max,item.cell*50+Vector3Int.one*50);}
  min-=Vector3Int.one*20;max+=Vector3Int.one*20;
  var heightTiles=new List<SurfaceHeightBlock>();
  foreach(var t in terrains){
   if(!t||!t.isActiveAndEnabled||!t.drawHeightmap||!t.terrainData)continue;
   var d=t.terrainData;var o=t.GetPosition();var size=d.size;
   if(size.x!=WorldCoordinates.TileSize||size.z!=WorldCoordinates.TileSize||d.holesResolution<WorldCoordinates.TileSize||d.heightmapResolution!=d.holesResolution+1)continue;
   if(max.x<o.x||max.z<o.z||min.x>o.x+size.x||min.z>o.z+size.z)continue;
   int r=d.heightmapResolution-1;
   int x0=Mathf.Clamp(Mathf.FloorToInt((min.x-o.x)/size.x*r),0,r),z0=Mathf.Clamp(Mathf.FloorToInt((min.z-o.z)/size.z*r),0,r);
   int x1=Mathf.Clamp(Mathf.CeilToInt((max.x-o.x)/size.x*r)+1,0,r),z1=Mathf.Clamp(Mathf.CeilToInt((max.z-o.z)/size.z*r)+1,0,r);
   heightTiles.Add(new SurfaceHeightBlock{origin=o,size=size,res=r,x0=x0,z0=z0,data=d.GetHeights(x0,z0,x1-x0+1,z1-z0+1)});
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
  foreach(var item in chain){
   var origin=item.cell*50;var center=(Vector3)origin+Vector3.one*25f;
   var block=baked[item.cell];
   for(int x=0;x<=50;x++)for(int z=0;z<=50;z++){
    if(!Height(origin.x+x,origin.z+z,out float h)){missing++;continue;}
    int top=Mathf.Min(50,Mathf.CeilToInt(h-origin.y)+1);
    for(int y=0;y<=top;y++){
     var p=origin+new Vector3Int(x,y,z);
     float d=block.Sample(x,y,z);
     if(d>1f)continue;
     var lo=Vector3Int.FloorToInt(((Vector3)p-Vector3.one*2f)/16f);
     var hi=Vector3Int.FloorToInt(((Vector3)p+Vector3.one*2f)/16f);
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
  Debug.Log($"[CaveSurfaceStep25] surfaceColumns={surfaceColumns.Count}, addedSections={keys.Count-originalCount}");
  double planMs=watch.Elapsed.TotalMilliseconds;
  var fields=new Dictionary<Vector3Int,float[]>();
  var validKeys=new List<Vector3Int>();
  foreach(var key in keys){
   bool valid=true;var origin=key*16;
   for(int x=0;x<20&&valid;x++)for(int z=0;z<20;z++)
    if(!Height(origin.x+x-2,origin.z+z-2,out _)){valid=false;break;}
   if(valid)validKeys.Add(key);else missing++;
  }
  // Never build a partial entrance while MapMagic is still streaming.
  if(missing!=0){
   Debug.Log($"[CaveSurfaceStep20] {root}: waiting for terrain, missing={missing}, planMs={watch.Elapsed.TotalMilliseconds:F1}");
   StartCoroutine(RetrySurfaceDensity(owner,root,rootVariant));
   return;
  }
  var descriptors=new NativeArray<SurfaceDensitySource>(baked.Count,Allocator.TempJob);
  var bytes=new NativeArray<byte>(baked.Count*51*51*51*2,Allocator.TempJob);
  var nativeHeights=new NativeArray<float>(heights,Allocator.TempJob);
  var origins=new NativeArray<int3>(validKeys.Count,Allocator.TempJob);
  var output=new NativeArray<float>(validKeys.Count*8000,Allocator.TempJob);
  try {
   int index=0;
   foreach(var entry in baked){
    var b=entry.Value;int offset=index*51*51*51*2;
    NativeArray<byte>.Copy(b.data,0,bytes,offset,51*51*51*2);
    var c=entry.Key*50;
    descriptors[index++]=new SurfaceDensitySource{origin=new int3(c.x,c.y,c.z),offset=offset+2*b.offset,stride=new int3(2*b.sx,2*b.sy,2*b.sz)};
   }
   for(int i=0;i<validKeys.Count;i++){var o=validKeys[i]*16;origins[i]=new int3(o.x-2,o.y-2,o.z-2);}
   using(Unlimited.DigTiming.Measure("entranceDensityJobComplete")) if(output.Length>0)new SurfaceDensityJob{sources=descriptors,bytes=bytes,heights=nativeHeights,origins=origins,output=output,minX=min.x,minZ=min.z,width=width}.Schedule(output.Length,128).Complete();
   using(Unlimited.DigTiming.Measure("54.copyFieldsManaged")) for(int i=0;i<validKeys.Count;i++){var field=new float[8000];NativeArray<float>.Copy(output,i*8000,field,0,8000);fields.Add(validKeys[i],field);}
  } finally {output.Dispose();origins.Dispose();nativeHeights.Dispose();bytes.Dispose();descriptors.Dispose();}
  double sampleMs=watch.Elapsed.TotalMilliseconds-planMs;
  StartCoroutine(BuildSurfaceMeshes60(owner,root,rootVariant,fields,surfaceColumns,terrains,keys.Count,missing,planMs,sampleMs));
 }
 int surfaceMeshFrame60=-1;
 int surfaceJobs61;
 double surfaceMeshSpent60;
 System.Collections.IEnumerator BuildSurfaceMeshes60(GameObject owner,Vector3Int root,Variant rootVariant,Dictionary<Vector3Int,float[]> fields,HashSet<Vector2Int> surfaceColumns,Terrain[] terrains,int sectionCount,int missing,double planMs,double sampleMs){
  var revision=surfaceHeightRevision55;
  var snapshot=new List<(Terrain terrain,TerrainData data,Vector3 position,Vector3 size)>();
  foreach(var t in terrains)if(t&&t.terrainData)snapshot.Add((t,t.terrainData,t.GetPosition(),t.terrainData.size));
  bool Valid(){
   if(!owner||!owner.activeInHierarchy||!isActiveAndEnabled)return false;
   if(revision!=surfaceHeightRevision55)return false;
   foreach(var t in snapshot)if(!t.terrain||!t.terrain.isActiveAndEnabled||t.terrain.terrainData!=t.data||!t.position.Equals(t.terrain.GetPosition())||!t.size.Equals(t.data.size))return false;
   return true;
  }
  var preview=owner.AddComponent<CaveSurfaceDensityRimPreview>();int built=0,triangles=0,seams=0;
  var builtKeys=new HashSet<Vector3Int>();
  bool committed=false;
  try{
  foreach(var entry in fields){
   while(true){
    if(!Valid())break;
    if(surfaceMeshFrame60!=Time.frameCount){surfaceMeshFrame60=Time.frameCount;surfaceMeshSpent60=0;}
    if(surfaceMeshSpent60<6.0)break;
    Unlimited.DigTiming.Count("60.meshYield",1);yield return null;
   }
   if(!Valid())break;
   while(surfaceJobs61>=2 && Valid()){Unlimited.DigTiming.Count("61.queueWait",1);yield return null;}
   if(!Valid())break;
   surfaceJobs61++;
   DensityMeshPipeline.SampledMeshRequest request=null;
   try {
   using(Unlimited.DigTiming.Measure("61.schedule")) request=new DensityMeshPipeline.SampledMeshRequest(entry.Value);
   Unlimited.DigTiming.Count("61.scheduled",1);
   while(!request.IsCompleted && Valid()){Unlimited.DigTiming.Count("61.jobYield",1);yield return null;}
   if(!Valid())break;
   while(Valid()){
    if(surfaceMeshFrame60!=Time.frameCount){surfaceMeshFrame60=Time.frameCount;surfaceMeshSpent60=0;}
    if(surfaceMeshSpent60<6.0)break;
    yield return null;
   }
   if(!Valid())break;
   var timer=System.Diagnostics.Stopwatch.StartNew();
   using(Unlimited.DigTiming.Measure("60.meshSlice")){
   Mesh mesh; int seam; using(Unlimited.DigTiming.Measure("54.sampledMeshTotal")) mesh=request.Finish(entry.Key,fields,out seam);seams+=seam;if(mesh){
   var stitched=StitchDirectTerrainEdge(mesh,entry.Key,fields,surfaceColumns,terrains);
   if(stitched!=mesh){Destroy(mesh);mesh=stitched;}
   ExtendDensityBoundary(mesh,Vector3.zero,axisDelta => fields.ContainsKey(entry.Key+axisDelta) || CaveSurfaceDigSource.HasClaimedBand(entry.Key+axisDelta));
   var go=new GameObject("Direct density preview "+entry.Key);go.transform.SetParent(owner.transform,true);go.transform.SetPositionAndRotation((Vector3)entry.Key*16f,Quaternion.identity);
   var filter=go.AddComponent<MeshFilter>();filter.sharedMesh=mesh;go.AddComponent<CaveSurfaceMouthLifetime>().mesh=mesh;
   preview.meshes.Add(filter);builtKeys.Add(entry.Key);preview.centers.Add(owner.transform.InverseTransformPoint((Vector3)entry.Key*16f+Vector3.one*8f));built++;triangles+=(int)mesh.GetIndexCount(0)/3;
   }
   }
   surfaceMeshSpent60+=timer.Elapsed.TotalMilliseconds;
   Unlimited.DigTiming.Count("60.meshPrepared",1);
   Unlimited.DigTiming.Count("61.finished",1);
   } finally { try { if(request!=null)request.Dispose(); } finally { surfaceJobs61--; } }
  }
  if(Valid()){
   // Commit on a separate frame, keeping root clipping and terrain holes atomic.
   yield return null;
   if(Valid()){
    ActivateDirectSurfaceDensity(owner,preview,builtKeys,fields,surfaceColumns,terrains);
    committed=true;
    Unlimited.DigTiming.Count("60.meshCommit",1);
   }
  }
  if(!committed&&owner&&owner.activeInHierarchy&&isActiveAndEnabled){
   Unlimited.DigTiming.Count("60.meshRetry",1);
   StartCoroutine(RetrySurfaceDensity(owner,root,rootVariant));
  }
  }finally{
   if(preview){if(!committed)foreach(var f in preview.meshes)if(f)Destroy(f.gameObject);Destroy(preview);}
  }
 }



 // Adapt the normal digging ClipAndStitch: clip at exposed footprint planes,
 // subdivide the boundary on the Terrain lattice and snap surface vertices only.
 // Extend only open mesh edges shared with another sampled cave section.
 // Each side contributes 0.25 m, for a nominal 0.50 m overlap.
 public static void ExtendDensityBoundary(Mesh mesh,Vector3 min, System.Func<Vector3Int,bool> hasNeighbour){
  using var profile54=Unlimited.DigTiming.Measure("54.extendBoundary"); var v=mesh.vertices;var t=mesh.triangles;
  var edges=new Dictionary<(Vector3,Vector3),(int count,int a,int b,int inner)>();
  void Edge(int a,int b,int c){
   var p=v[a];var q=v[b];
   bool swap=p.x>q.x||(p.x==q.x&&(p.y>q.y||(p.y==q.y&&p.z>q.z)));
   var k=swap?(q,p):(p,q);
   if(edges.TryGetValue(k,out var e))edges[k]=(e.count+1,e.a,e.b,e.inner);
   else edges[k]=(1,a,b,c);
  }
  for(int i=0;i<t.Length;i+=3){Edge(t[i],t[i+1],t[i+2]);Edge(t[i+1],t[i+2],t[i]);Edge(t[i+2],t[i],t[i+1]);}
  var shifts=new Dictionary<Vector3,Vector3>();
  foreach(var e in edges.Values){if(e.count!=1)continue;
   var a=v[e.a];var b=v[e.b];var c=v[e.inner];
   for(int axis=0;axis<3;axis++)for(int sign=-1;sign<=1;sign+=2){
    var delta=Vector3Int.zero;delta[axis]=sign;
    if(!hasNeighbour(delta))continue;
    float plane=min[axis]+(sign<0?0f:16f);
    if(Mathf.Abs(a[axis]-plane)>.001f||Mathf.Abs(b[axis]-plane)>.001f)continue;
    var outward=(a+b)*.5f-c;
    if(outward[axis]*sign<=.0001f)continue;
    var move=outward*(.25f/Mathf.Abs(outward[axis]));
    // Preserve the normal component even for a grazing triangle.
    for(int tangent=0;tangent<3;tangent++)if(tangent!=axis)move[tangent]=Mathf.Clamp(move[tangent],-.25f,.25f);
    foreach(var point in new[]{a,b}){if(!shifts.TryGetValue(point,out var old)||move.sqrMagnitude>old.sqrMagnitude)shifts[point]=move;}
   }
  }
  if(shifts.Count==0)return;
  for(int i=0;i<v.Length;i++)if(shifts.TryGetValue(v[i],out var move))v[i]+=move;
  mesh.vertices=v;mesh.RecalculateNormals();mesh.RecalculateBounds();
 }

 Mesh StitchDirectTerrainEdge(Mesh source,Vector3Int key,Dictionary<Vector3Int,float[]> fields,HashSet<Vector2Int> surfaceColumns,Terrain[] terrains){
  using var profile53 = Unlimited.DigTiming.Measure("StitchDirectTerrainEdge");
  if(!surfaceColumns.Contains(new Vector2Int(key.x,key.z)))return source;
  var origin=(Vector3)key*16f;
  bool[] outer={ !surfaceColumns.Contains(new Vector2Int(key.x-1,key.z)), !surfaceColumns.Contains(new Vector2Int(key.x+1,key.z)), !surfaceColumns.Contains(new Vector2Int(key.x,key.z-1)), !surfaceColumns.Contains(new Vector2Int(key.x,key.z+1)) };
  if(!outer[0]&&!outer[1]&&!outer[2]&&!outer[3])return source;
  var input=source.vertices;var indices=source.triangles;var verts=new List<Vector3>();var tris=new List<int>();var map=new Dictionary<Vector3,int>();
  bool Ground(Vector3 p,out float y){
   var w=p+origin;
   foreach(var t in terrains){if(!t||!t.terrainData)continue;var o=t.GetPosition();var d=t.terrainData;
    if(w.x<o.x||w.z<o.z||w.x>o.x+d.size.x||w.z>o.z+d.size.z)continue;
    y=o.y+d.GetInterpolatedHeight((w.x-o.x)/d.size.x,(w.z-o.z)/d.size.z)-origin.y;return true;}
   y=0;return false;
  }
  int Index(Vector3 p){if(!map.TryGetValue(p,out int i)){i=verts.Count;verts.Add(p);map.Add(p,i);}return i;}
  void Tri(Vector3 a,Vector3 b,Vector3 c){if(Vector3.Cross(b-a,c-a).sqrMagnitude<1e-12f)return;tris.Add(Index(a));tris.Add(Index(b));tris.Add(Index(c));}
  bool On(Vector3 p,int side)=>Mathf.Abs(p[side<2?0:2]-(side%2==0?0:16))<.00001f;
  Vector3 Snap(Vector3 p){if(Ground(p,out float h))p.y=h;return p;}
  for(int i=0;i<indices.Length;i+=3){
   var a=input[indices[i]];var b=input[indices[i+1]];var c=input[indices[i+2]];
   bool near=false;for(int j=0;j<4;j++)if(outer[j]){int axis=j<2?0:2;float bound=j%2==0?0:16;if(j%2==0?Mathf.Min(a[axis],Mathf.Min(b[axis],c[axis]))<=bound:Mathf.Max(a[axis],Mathf.Max(b[axis],c[axis]))>=bound){near=true;break;}}
   if(!near){Tri(a,b,c);continue;}
   bool groundTriangle=true;foreach(var p in new[]{a,b,c})if(!Ground(p,out float gh)||Mathf.Abs(p.y-gh)>1.5f){groundTriangle=false;break;}
   if(!groundTriangle){Tri(a,b,c);continue;}
   var poly=new List<Vector3>{a,b,c};
   for(int j=0;j<4;j++)if(outer[j])poly=ClipSurfaceFootprint(poly,j<2?0:2,j%2==0?0:16,j%2==0);
   if(poly.Count<3)continue;
   bool surface=true;foreach(var p in poly)if(!Ground(p,out float h)||Mathf.Abs(p.y-h)>1.5f){surface=false;break;}
   if(!surface){for(int j=1;j+1<poly.Count;j++)Tri(poly[0],poly[j],poly[j+1]);continue;}
   var ring=new List<Vector3>();Vector3 center=Vector3.zero;
   for(int j=0;j<poly.Count;j++){
    var p=poly[j];var q=poly[(j+1)%poly.Count];center+=p;int side=-1;bool edge=false;
    for(int k=0;k<4;k++)if(outer[k]&&On(p,k)){edge=true;if(On(q,k))side=k;}
    ring.Add(edge?Snap(p):p);if(side<0)continue;
    int axis=side<2?2:0;float delta=q[axis]-p[axis];if(Mathf.Abs(delta)<1e-7f)continue;
    var cuts=new List<float>();for(int k=1;k<16;k++){float f=(k-p[axis])/delta;if(f>1e-6f&&f<.999999f)cuts.Add(f);}cuts.Sort();
    foreach(float f in cuts)ring.Add(Snap(Vector3.LerpUnclamped(p,q,f)));
   }
   center/=poly.Count;for(int j=0;j<ring.Count;j++)Tri(center,ring[j],ring[(j+1)%ring.Count]);
  }
  if(tris.Count==0)return source;
  var result=new Mesh{name="Terrain stitched cave density",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};result.SetVertices(verts);result.SetTriangles(tris,0);result.RecalculateNormals();result.RecalculateBounds();return result;
 }
 static List<Vector3> ClipSurfaceFootprint(List<Vector3> input,int axis,float bound,bool greater){
  var output=new List<Vector3>();if(input.Count==0)return output;var a=input[input.Count-1];
  foreach(var b in input){bool ia=greater?a[axis]>=bound:a[axis]<=bound;bool ib=greater?b[axis]>=bound:b[axis]<=bound;
   if(ia!=ib){var v=Vector3.LerpUnclamped(a,b,(bound-a[axis])/(b[axis]-a[axis]));v[axis]=bound;output.Add(v);}if(ib)output.Add(b);a=b;}
  return output;
 }

 void ActivateDirectSurfaceDensity(GameObject owner,CaveSurfaceDensityRimPreview preview,HashSet<Vector3Int> keys,Dictionary<Vector3Int,float[]> fields,HashSet<Vector2Int> surfaceColumns,Terrain[] terrains){
  using var profile53 = Unlimited.DigTiming.Measure("ActivateDirectSurfaceDensity");
  // Preflight whole footprints before enabling any replacement geometry.
  var plans=new Dictionary<Terrain,HashSet<Vector2Int>>();
  int rejected=0; using(Unlimited.DigTiming.Measure("54.activationPreflight")){
  foreach(var c in surfaceColumns){
   float area=0;bool valid=true;
   foreach(var t in terrains){
    if(!t||!t.terrainData||!t.isActiveAndEnabled||!t.drawHeightmap)continue;
    var d=t.terrainData;var o=t.GetPosition();int r=d.holesResolution;
    if(r<1024||d.heightmapResolution!=r+1||d.size.x!=1024f||d.size.z!=1024f)continue;
    float step=1024f/r;
    float lx=c.x*16f,lz=c.y*16f;
    if(lx+16<=o.x||lx>=o.x+1024||lz+16<=o.z||lz>=o.z+1024)continue;
    float fx=(lx-o.x)/step,fz=(lz-o.z)/step;
    if(Mathf.Abs(fx-Mathf.Round(fx))>.001f||Mathf.Abs(fz-Mathf.Round(fz))>.001f||Mathf.Abs(16/step-Mathf.Round(16/step))>.001f){valid=false;break;}
    int n=Mathf.RoundToInt(16/step),ix=Mathf.RoundToInt(fx),iz=Mathf.RoundToInt(fz);
    int x0=Mathf.Max(0,ix),z0=Mathf.Max(0,iz),x1=Mathf.Min(r,ix+n),z1=Mathf.Min(r,iz+n);
    if(x1<=x0||z1<=z0)continue;
    var h=d.GetHeights(x0,z0,x1-x0+1,z1-z0+1);
    float low=float.PositiveInfinity,high=float.NegativeInfinity;
    foreach(float v in h){float y=o.y+v*d.size.y;low=Mathf.Min(low,y);high=Mathf.Max(high,y);}
    // Empty DC sections are valid (all air or all solid); coverage is by sampled fields, not triangle count.
    for(int y=Mathf.FloorToInt((low-1)/16);y<=Mathf.FloorToInt((high+1)/16);y++)
     if(!fields.ContainsKey(new Vector3Int(c.x,y,c.y)))valid=false;
    if(!valid)break;
    if(!plans.TryGetValue(t,out var cells)){cells=new HashSet<Vector2Int>();plans.Add(t,cells);}
    for(int z=z0;z<z1;z++)for(int x=x0;x<x1;x++)cells.Add(new Vector2Int(x,z));
    area+=(x1-x0)*(z1-z0)*step*step;
   }
   if(!valid||Mathf.Abs(area-256f)>.01f)rejected++;
  }
  }
  if(rejected!=0||keys.Count==0||surfaceColumns.Count==0){
   foreach(var f in preview.meshes)if(f)Destroy(f.gameObject);
   Debug.LogWarning($"[CaveSurfaceStep26] activation rejected: columns={surfaceColumns.Count}, rejected={rejected}, meshes={keys.Count}");
   foreach(var pair in active)if(pair.Value==owner && ResolveDensityCell(pair.Key,out var retryVariant)==DensityStatus.Known){StartCoroutine(RetrySurfaceDensity(owner,pair.Key,retryVariant));break;}
   return;
  }
  var lifetime=owner.AddComponent<CaveSurfaceMouthLifetime>();
  var activation=System.Diagnostics.Stopwatch.StartNew();
  foreach(var f in preview.meshes){
   if(!f||!f.sharedMesh)continue;
   f.gameObject.layer=owner.layer;
   f.gameObject.AddComponent<MeshRenderer>().sharedMaterial=SurfaceDensityMaterial(f,terrains);
   MeshCollider col; using(Unlimited.DigTiming.Measure("54.colliderComponent")){col=f.gameObject.AddComponent<MeshCollider>();col.convex=false;col.isTrigger=false;}using(Unlimited.DigTiming.Measure("entranceColliderCook")) col.sharedMesh=f.sharedMesh;using(Unlimited.DigTiming.Measure("54.colliderEnable")) col.enabled=true;
  }
  double colliderMs=activation.Elapsed.TotalMilliseconds;
  // Only the root module is retained in direct-density mode. Cut its replaced
  // volume, preserving 50 cm on exposed faces, never on internal chunk faces.
  var rootClip=owner.GetComponent<CaveReplacementClip>();
  var rootFilter=owner.GetComponent<MeshFilter>();
  var rootCollider=owner.GetComponent<MeshCollider>();
  var clipWatch=System.Diagnostics.Stopwatch.StartNew();
  int rootCuts=0;
  if(rootClip && rootFilter && rootCollider && rootClip.Source){
   var boxes=new List<Bounds>();var occupied=new HashSet<Bounds>();
   foreach(var k in keys){var b=new Bounds((Vector3)k*16f+Vector3.one*8f,Vector3.one*16f);boxes.Add(b);occupied.Add(b);}
   var cuts=new List<Bounds>();
   using(Unlimited.DigTiming.Measure("54.rootCutPlan")) CaveReplacementClip.BuildOverlapCuts(boxes,occupied,new Dictionary<Bounds,int>(),.5f,cuts);
   using(Unlimited.DigTiming.Measure("54.rootClipRefresh")) rootClip.Refresh(cuts);
   rootCuts=cuts.Count;
  }else Debug.LogWarning("[CaveSurfaceStep24] root clip unavailable");
  Debug.Log($"[CaveSurfaceStep24] overlap=0.5, rootCuts={rootCuts}, clipMs={clipWatch.Elapsed.TotalMilliseconds:F1}");
  var watch=System.Diagnostics.Stopwatch.StartNew();
  int removed=0;
  foreach(var plan in plans){
   var t=plan.Key;var d=t.terrainData;int r=d.holesResolution;
   var pendingCells=plan.Value;
   if(pendingCells.Count>0){
    int ax=r,az=r,bx=0,bz=0;foreach(var q in pendingCells){ax=Mathf.Min(ax,q.x);az=Mathf.Min(az,q.y);bx=Mathf.Max(bx,q.x);bz=Mathf.Max(bz,q.y);}
    var mask=d.GetHoles(ax,az,bx-ax+1,bz-az+1);foreach(var q in pendingCells){
     if(mask[q.y-az,q.x-ax]){removed++;lifetime.cells.Add(new CaveSurfaceMouthLifetime.Hole{data=d,x=q.x,z=q.y});}
     mask[q.y-az,q.x-ax]=false;
    }
    using(Unlimited.DigTiming.Measure("entranceSetHoles")) d.SetHoles(ax,az,mask);var binding=t.GetComponent<CaveSurfaceHoleMaterialBinding>();if(!binding)binding=t.gameObject.AddComponent<CaveSurfaceHoleMaterialBinding>();binding.BindNow();
   }
  }
  var registration=owner.AddComponent<CaveSurfaceDigSource>();
  using(Unlimited.DigTiming.Measure("54.registerFields")) registration.Initialize(fields,surfaceColumns);
  using(Unlimited.DigTiming.Measure("54.registerSections")) registration.SetReplacementSections(keys);
  clipTopologyDirty=true;
  if(spawnEntranceReady&&active.TryGetValue(spawnEntranceRoot,out var spawnOwner)&&spawnOwner==owner)Debug.Log($"[CaveSurfaceStep35] spawn entrance activated root={spawnEntranceRoot}, exit={spawnEntranceExit}");
  Debug.Log($"[CaveSurfaceStep26] columns={surfaceColumns.Count}, removed={removed}, rejected={rejected}, wholeFootprints=true");
  Debug.Log($"[CaveSurfaceStep22Active] sections={keys.Count}, terrainCells={removed}, colliderMs={colliderMs:F1}, terrainMs={watch.Elapsed.TotalMilliseconds:F1}, rootRetained=true");
 }

 System.Collections.IEnumerator RetrySurfaceDensity(GameObject owner,Vector3Int root,Variant variant){
  yield return new WaitForSecondsRealtime(1f);
  if(owner && owner.activeInHierarchy && isActiveAndEnabled && surfaceDensityPlanOnly)
   AttachSurfaceMouth(owner,root,variant);
 }

 struct SurfaceDensitySource {public int3 origin,stride;public int offset;}
 [BurstCompile]
 struct SurfaceDensityJob : IJobParallelFor {
  [ReadOnly] public NativeArray<SurfaceDensitySource> sources;
  [ReadOnly] public NativeArray<byte> bytes;
  [ReadOnly] public NativeArray<float> heights;
  [ReadOnly] public NativeArray<int3> origins;
  [WriteOnly] public NativeArray<float> output;
  public int minX,minZ,width;
  public void Execute(int i){
   int j=i%8000;
   int3 p=origins[i/8000]+new int3(j/400,(j/20)%20,j%20);
   float value=heights[(p.z-minZ)*width+p.x-minX]-p.y;
   for(int k=0;k<sources.Length;k++){
    var s=sources[k];int3 q=p-s.origin;
    if(math.any(q<0)||math.any(q>50))continue;
    int a=s.offset+q.x*s.stride.x+q.y*s.stride.y+q.z*s.stride.z;
    float d=unchecked((short)(bytes[a]|(bytes[a+1]<<8)))/256f;
    value=math.min(value,d);
   }
   output[i]=-value;
  }
 }
 sealed class SurfaceHeightBlock {
  public Vector3 origin,size;public int res,x0,z0;public float[,] data;
  public float Sample(int x,int z){
   float u=Mathf.Clamp((x-origin.x)/size.x*res,0,res),v=Mathf.Clamp((z-origin.z)/size.z*res,0,res);
   int a=Mathf.FloorToInt(u),b=Mathf.FloorToInt(v),c=Mathf.Min(a+1,res),d=Mathf.Min(b+1,res);
   return origin.y+size.y*Mathf.Lerp(Mathf.Lerp(data[b-z0,a-x0],data[b-z0,c-x0],u-a),Mathf.Lerp(data[d-z0,a-x0],data[d-z0,c-x0],u-a),v-b);
  }
 }
 sealed class SurfaceBakeBlock {
  public readonly byte[] data;public readonly int offset,sx,sy,sz;
  static int Index(Vector3 p)=>Mathf.RoundToInt(p.x)+51*(Mathf.RoundToInt(p.y)+51*Mathf.RoundToInt(p.z));
  public SurfaceBakeBlock(Quaternion rotation,byte[] bytes){
   data=bytes;var inv=Quaternion.Inverse(rotation);var center=Vector3.one*25f;
   offset=Index(center-inv*center);sx=Index(inv*Vector3.right);sy=Index(inv*Vector3.up);sz=Index(inv*Vector3.forward);
  }
  public float Sample(int x,int y,int z){int i=2*(offset+x*sx+y*sy+z*sz);return unchecked((short)(data[i]|(data[i+1]<<8)))/256f;}
 }

 [SerializeField] bool surfaceDensityPlanOnly=true;
 // Diagnostic only: find the surface footprint directly in the baked fields.
 // No triangle clipping, terrain holes or colliders are created here.
 void AuditDirectSurfaceDensity(Vector3Int root,Variant rootVariant,List<(Vector3Int cell,Variant variant)> chain,Terrain[] terrains){
  var timer=System.Diagnostics.Stopwatch.StartNew();
  var sources=new List<(Vector3Int cell,Variant variant)>(chain);
  sources.Add((root,rootVariant));
  var heights=new Dictionary<Vector2Int,float>();
  var footprints=new HashSet<Vector2Int>();
  int missing=0,airColumns=0,samples=0;
  foreach(var source in sources){
   if(!source.variant.mesh || !densityCache.ContainsKey(source.variant.mesh)){missing++;continue;}
   var origin=source.cell*50;
   var center=(Vector3)origin+Vector3.one*25f;
   var inverse=Quaternion.Inverse(source.variant.rotation);
   for(int x=0;x<=50;x++)for(int z=0;z<=50;z++){
    var key=new Vector2Int(origin.x+x,origin.z+z);
    if(!heights.TryGetValue(key,out float h)){
     if(!TryEntranceHeight(terrains,key.x,key.y,out h)){missing++;continue;}
     heights.Add(key,h);
    }
    // Sample the two integer planes bracketing the surface, interpolating
    // only when both belong to this authored module.
    if(h<origin.y || h>origin.y+50)continue;
    int y0=Mathf.FloorToInt(h),y1=Mathf.Min(y0+1,origin.y+50);
    var p0=inverse*(new Vector3(key.x,y0,key.y)-center)+Vector3.one*25f;
    var p1=inverse*(new Vector3(key.x,y1,key.y)-center)+Vector3.one*25f;
    if(!TryBakedDensity(source.variant.mesh,p0,out float a)||!TryBakedDensity(source.variant.mesh,p1,out float b)){missing++;continue;}
    samples+=2;
    if(Mathf.Lerp(a,b,h-y0)>=0f)continue;
    airColumns++;
    footprints.Add(new Vector2Int(Mathf.FloorToInt(key.x/16f),Mathf.FloorToInt(key.y/16f)));
   }
  }
  Debug.Log($"[CaveSurfaceStep16] {root}: modules={sources.Count}, heights={heights.Count}, samples={samples}, airColumns={airColumns}, footprints={footprints.Count}, missing={missing}, planMs={timer.Elapsed.TotalMilliseconds:F1}, previewOnly=true");
 }

 // Plan only the cubic density sections intersected by the seam.
 // No terrain or cave geometry is modified by this diagnostic step.
 static bool RimSegmentInBox(Vector3 a,Vector3 b,Vector3 lo,Vector3 hi){
  float enter=0f,exit=1f;var delta=b-a;
  for(int axis=0;axis<3;axis++){
   if(Mathf.Abs(delta[axis])<1e-7f){if(a[axis]<lo[axis]||a[axis]>hi[axis])return false;continue;}
   float t0=(lo[axis]-a[axis])/delta[axis],t1=(hi[axis]-a[axis])/delta[axis];
   if(t0>t1){float tmp=t0;t0=t1;t1=tmp;}
   enter=Mathf.Max(enter,t0);exit=Mathf.Min(exit,t1);if(enter>exit)return false;
  }
  return true;
 }
 void PlanMouthDensityRim(List<List<Vector3>> rings,GameObject owner,Vector3Int cell,List<(Vector3Int cell,Variant variant)> chain,Variant root,Terrain[] terrains){
  const float size=16f, margin=.25f;
  var pad=Vector3.one*margin;var sections=new HashSet<Vector3Int>();
  foreach(var ring in rings)for(int i=0;i<ring.Count;i++){
   var a=ring[i];var b=ring[(i+1)%ring.Count];
   var lo=Vector3Int.FloorToInt((Vector3.Min(a,b)-pad)/size);
   var hi=Vector3Int.FloorToInt((Vector3.Max(a,b)+pad)/size);
   for(int x=lo.x;x<=hi.x;x++)for(int y=lo.y;y<=hi.y;y++)for(int z=lo.z;z<=hi.z;z++){
    var key=new Vector3Int(x,y,z);var origin=(Vector3)key*size;
    if(RimSegmentInBox(a,b,origin-pad,origin+Vector3.one*size+pad))sections.Add(key);
   }
  }
  var preview=owner.AddComponent<CaveSurfaceDensityRimPreview>();
  var sorted=new List<Vector3Int>(sections);sorted.Sort((a,b)=>{int c=a.x.CompareTo(b.x);if(c!=0)return c;c=a.y.CompareTo(b.y);return c!=0?c:a.z.CompareTo(b.z);});
  foreach(var key in sorted)preview.centers.Add(owner.transform.InverseTransformPoint((Vector3)key*size+Vector3.one*(size*.5f)));
  Debug.Log($"[CaveSurfaceMesh] [CaveSurfaceRim] {cell}: sections={sorted.Count}, size=16, margin={margin}, previewOnly=true; keys={string.Join(";",sorted)}");
  // Import the original (unclipped) baked cave field and terrain field.
  // Positive = solid; negative = air. No mesh replacement in this step.
  var sources=new List<(Vector3Int cell,Variant variant)>(chain);
  sources.Add((cell,root));
  int ready=0,missing=0,mixed=0;
  foreach(var key in sorted){
   var samples=new float[17*17*17];bool valid=true;int air=0,solid=0;
   var origin=(Vector3)key*16f;
   for(int z=0;z<=16 && valid;z++)for(int x=0;x<=16 && valid;x++){
    if(!TryEntranceHeight(terrains,origin.x+x,origin.z+z,out float height)){valid=false;break;}
    for(int y=0;y<=16;y++){
     var p=origin+new Vector3(x,y,z);float value=height-p.y;
     foreach(var source in sources){
      var local=Quaternion.Inverse(source.variant.rotation)*(p-((Vector3)source.cell*50f+Vector3.one*25f))+Vector3.one*25f;
      if(local.x<-.001f||local.y<-.001f||local.z<-.001f||local.x>50.001f||local.y>50.001f||local.z>50.001f)continue;
      if(!TryBakedDensity(source.variant.mesh,local,out float cave)){valid=false;break;}
      value=Mathf.Min(value,cave);
     }
     if(!valid)break;
     samples[x+17*(y+17*z)]=value;if(value<0)air++;else solid++;
    }
   }
   if(!valid){missing++;continue;}
   preview.fields[key]=samples;ready++;if(air>0&&solid>0)mixed++;
  }
  Debug.Log($"[CaveSurfaceMesh] [CaveSurfaceRimImport] {cell}: ready={ready}, missing={missing}, mixed={mixed}, samplesPerSection=4913, previewOnly=true");
  // Shared world-space samples, including the real gradient halo.
  var sampleCache=new Dictionary<Vector3Int,float>();
  var heightCache=new Dictionary<Vector2Int,float>();
  bool SampleWorld(Vector3Int p,out float value){
   if(sampleCache.TryGetValue(p,out value))return true;
   var hkey=new Vector2Int(p.x,p.z);
   if(!heightCache.TryGetValue(hkey,out float height)){
    if(!TryEntranceHeight(terrains,p.x,p.z,out height))return false;
    heightCache.Add(hkey,height);
   }
   value=height-p.y;
   foreach(var source in sources){
    var local=Quaternion.Inverse(source.variant.rotation)*((Vector3)p-((Vector3)source.cell*50f+Vector3.one*25f))+Vector3.one*25f;
    if(local.x<-.001f||local.y<-.001f||local.z<-.001f||local.x>50.001f||local.y>50.001f||local.z>50.001f)continue;
    if(!TryBakedDensity(source.variant.mesh,local,out float cave))return false;
    value=Mathf.Min(value,cave);
   }
   value=-value;sampleCache.Add(p,value);return true;
  }
  var halos=new Dictionary<Vector3Int,float[]>();int haloMissing=0;
  foreach(var entry in preview.fields){
   var data=new float[8000];bool valid=true;var origin=entry.Key*16;
   for(int x=0;x<20&&valid;x++)for(int y=0;y<20&&valid;y++)for(int z=0;z<20;z++){
    if(!SampleWorld(origin+new Vector3Int(x-2,y-2,z-2),out float value)){valid=false;break;}
    data[(x*20+y)*20+z]=value;
   }
   if(valid)halos.Add(entry.Key,data);else haloMissing++;
  }
  int built=0,totalTriangles=0,seamQuads=0;
  var builtKeys=new HashSet<Vector3Int>();
  foreach(var entry in halos){
   var mesh=BuildRimPreviewMesh(entry.Value,entry.Key,halos,out int seams);
   seamQuads+=seams;
   if(!mesh)continue;
   var go=new GameObject("Density rim preview "+entry.Key);
   go.transform.SetParent(owner.transform,true);
   go.transform.SetPositionAndRotation((Vector3)entry.Key*16f,Quaternion.identity);
   go.AddComponent<MeshFilter>().sharedMesh=mesh;
   go.AddComponent<CaveSurfaceMouthLifetime>().mesh=mesh;
   preview.meshes.Add(go.GetComponent<MeshFilter>());
   builtKeys.Add(entry.Key);built++;totalTriangles+=(int)mesh.GetIndexCount(0)/3;
  }
  ActivateMouthRim(owner,preview,builtKeys,cell,terrains);
  Debug.Log($"[CaveSurfaceMesh] [CaveSurfaceRimMesh] {cell}: built={built}, triangles={totalTriangles}, seamQuads={seamQuads}, haloMissing={haloMissing}, sharedSamples={sampleCache.Count}, activationAttempted=true");
 }

 // Replace only successfully meshed sections. Retain original geometry in missing sections.
 void ActivateMouthRim(GameObject owner,CaveSurfaceDensityRimPreview preview,HashSet<Vector3Int> keys,Vector3Int rootCell,Terrain[] terrains){
  if(keys.Count==0)return;
  var boxes=new List<Bounds>();var occupied=new HashSet<Bounds>();
  foreach(var k in keys){var b=new Bounds((Vector3)k*16f+Vector3.one*8f,Vector3.one*16f);boxes.Add(b);occupied.Add(b);}
  var rootBounds=new Bounds((Vector3)rootCell*50f+Vector3.one*25f,Vector3.one*50f);
  // Root is managed by the ordinary digging clipper; do not overwrite its ownership.
  foreach(var b in boxes)if(b.Intersects(rootBounds)){Debug.LogWarning("[CaveSurfaceRimActive] deferred: rim intersects root module");return;}
  var cuts=new List<Bounds>();CaveReplacementClip.BuildOverlapCuts(boxes,occupied,new Dictionary<Bounds,int>(),.5f,cuts);
  var lifetime=owner.GetComponent<CaveSurfaceMouthLifetime>();if(!lifetime)return;
  // Prepare terrain cells before touching existing cave meshes. Only remove whole raster cells
  // whose four terrain corners lie within a successfully meshed section.
  var watch=System.Diagnostics.Stopwatch.StartNew();
  int removed=0;
  foreach(var t in terrains){
   if(!t||!t.terrainData||!t.isActiveAndEnabled)continue;
   var d=t.terrainData;var o=t.GetPosition();int r=d.holesResolution;
   if(r<1024||d.heightmapResolution!=r+1||d.size.x!=1024f||d.size.z!=1024f)continue;
   float dx=d.size.x/r,dz=d.size.z/r;bool touched=false;
   var pendingCells=new HashSet<Vector2Int>();
   foreach(var b in cuts){var lo=b.min;var hi=b.max;
    if(hi.x<=o.x||lo.x>=o.x+d.size.x||hi.z<=o.z||lo.z>=o.z+d.size.z)continue;
    int x0=Mathf.Max(0,Mathf.CeilToInt((lo.x-o.x)/dx)),x1=Mathf.Min(r-1,Mathf.FloorToInt((hi.x-o.x)/dx)-1);
    int z0=Mathf.Max(0,Mathf.CeilToInt((lo.z-o.z)/dz)),z1=Mathf.Min(r-1,Mathf.FloorToInt((hi.z-o.z)/dz)-1);
    if(x1<x0||z1<z0)continue;
    var h=d.GetHoles(x0,z0,x1-x0+1,z1-z0+1);bool changed=false;
    for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++){
     if(!h[z-z0,x-x0]||pendingCells.Contains(new Vector2Int(x,z)))continue;bool inside=true;
     for(int a=0;a<=1;a++)for(int c=0;c<=1;c++){float y=o.y+d.GetHeight(x+a,z+c);if(y<lo.y||y>hi.y)inside=false;}
     if(!inside)continue;pendingCells.Add(new Vector2Int(x,z));changed=true;removed++;lifetime.cells.Add(new CaveSurfaceMouthLifetime.Hole{data=d,x=x,z=z});
    }
    if(changed)touched=true;
   }
   if(touched){
    int ax=r,az=r,bx=0,bz=0;foreach(var q in pendingCells){ax=Mathf.Min(ax,q.x);az=Mathf.Min(az,q.y);bx=Mathf.Max(bx,q.x);bz=Mathf.Max(bz,q.y);}
    var mask=d.GetHoles(ax,az,bx-ax+1,bz-az+1);foreach(var q in pendingCells)mask[q.y-az,q.x-ax]=false;
    using(Unlimited.DigTiming.Measure("entranceSetHoles")) d.SetHoles(ax,az,mask);var binding=t.GetComponent<CaveSurfaceHoleMaterialBinding>();if(!binding)binding=t.gameObject.AddComponent<CaveSurfaceHoleMaterialBinding>();binding.BindNow();}
  }
  double terrainMs=watch.Elapsed.TotalMilliseconds;watch.Restart();
  var parent=owner.transform.parent;
  foreach(Transform child in parent){if(!child.name.StartsWith("Surface bend "))continue;var f=child.GetComponent<MeshFilter>();if(!f||!f.sharedMesh)continue;var clip=child.gameObject.AddComponent<CaveReplacementClip>();clip.Initialize(f.sharedMesh);clip.Refresh(cuts);}
  double clipMs=watch.Elapsed.TotalMilliseconds;watch.Restart();
  foreach(var f in preview.meshes){if(!f||!f.sharedMesh)continue;f.gameObject.layer=parent.gameObject.layer;f.gameObject.AddComponent<MeshRenderer>().sharedMaterial=material;var col=f.gameObject.AddComponent<MeshCollider>();col.convex=false;col.isTrigger=false;using(Unlimited.DigTiming.Measure("entranceColliderCook")) col.sharedMesh=f.sharedMesh;col.enabled=true;}
  Physics.SyncTransforms();Debug.Log($"[CaveSurfacePerf] terrainMs={terrainMs:F1}, clipMs={clipMs:F1}, colliderMs={watch.Elapsed.TotalMilliseconds:F1}");Debug.Log($"[CaveSurfaceRimActive] sections={keys.Count}, terrainCells={removed}, caveOverlap=0.5, active=true");
 }

 // One negative-side cell halo. Each primal edge is owned by its core section.
 // The existing faces job emits six indices per quad, with the owner cell first.
 static Mesh BuildRimPreviewMesh(float[] field,Vector3Int key,Dictionary<Vector3Int,float[]> sections,out int seamQuads,bool surfaceHalo=false){
  using var profile53 = Unlimited.DigTiming.Measure("BuildRimPreviewMesh");
  seamQuads=0;
  using(var samples=new NativeArray<float>(field,Allocator.TempJob))
  using(var vertices=new NativeArray<float3>(surfaceHalo?5832:4913,Allocator.TempJob))
  using(var active=new NativeArray<byte>(surfaceHalo?5832:4913,Allocator.TempJob))
  using(var indices=new NativeList<int>(4096,Allocator.TempJob)){
   var origin=new int3(-2);var size=new int3(20);int n=surfaceHalo?18:17;var cells=new int3(n);var cellOrigin=new int3(-1);
   var vertexHandle=new DualContouringJob{Samples=samples,SampleOrigin=origin,SampleSize=size,CellOrigin=cellOrigin,CellSize=cells,Vertices=vertices,Active=active}.Schedule(n*n*n,64);
   new DualContouringFacesJob{Samples=samples,SampleOrigin=origin,SampleSize=size,CellOrigin=cellOrigin,CellSize=cells,Active=active,Indices=indices}.Schedule(vertexHandle).Complete();
   var pos=new List<Vector3>();var tris=new List<int>(indices.Length);var remap=new int[n*n*n];
   Vector3Int Cell(int i)=>new Vector3Int(i/(n*n)-1,i/n%n-1,i%n-1);
   for(int i=0;i+5<indices.Length;i+=6){
    var a=Cell(indices[i]);if(a.x<0||a.y<0||a.z<0)continue;
    if(surfaceHalo && (a.x>=16||a.y>=16||a.z>=16)){
     var next=key+new Vector3Int(a.x>=16?1:0,a.y>=16?1:0,a.z>=16?1:0);
     if(sections.ContainsKey(next))continue;
    }
    bool seam=false;
    for(int j=0;j<6;j++){
     var c=Cell(indices[i+j]);var neighbor=key+new Vector3Int(c.x<0?-1:0,c.y<0?-1:0,c.z<0?-1:0);
     if(neighbor!=key){seam=true;}
    }
    if(seam)seamQuads++;
    for(int j=0;j<6;j++){
     int old=indices[i+j];int id=remap[old]-1;if(id<0){
      id=pos.Count;remap[old]=id+1;var v=vertices[old];pos.Add(new Vector3(v.x-1,v.y-1,v.z-1));
     }tris.Add(id);
    }
   }
   if(tris.Count==0)return null;
   var mesh=new Mesh{name="Surface rim DC preview"};mesh.SetVertices(pos);mesh.SetTriangles(tris,0);mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
  }
 }

 // Rasterize by cell center; the transition rim is not final.
 static bool MouthInside(List<Vector3> ring,float x,float z){
  bool inside=false;
  for(int i=0,j=ring.Count-1;i<ring.Count;j=i++){
   var a=ring[i];var b=ring[j];
   if((a.z>z)!=(b.z>z) && x<(b.x-a.x)*(z-a.z)/(b.z-a.z)+a.x)inside=!inside;
  }
  return inside;
 }
 void OpenMouthHoles(List<List<Vector3>> rings,Terrain[] terrains,GameObject owner){
  var lifetime=owner.AddComponent<CaveSurfaceMouthLifetime>();int opened=0;
  foreach(var t in terrains){
   if(!t||!t.isActiveAndEnabled||!t.terrainData)continue;
   var d=t.terrainData;var o=t.GetPosition();int r=d.holesResolution;
   if(r<1024||d.heightmapResolution!=r+1||d.size.x!=1024f||d.size.z!=1024f)continue;
   float dx=d.size.x/r,dz=d.size.z/r;
   foreach(var ring in rings){
    var lo=ring[0];var hi=lo;foreach(var p in ring){lo=Vector3.Min(lo,p);hi=Vector3.Max(hi,p);}
    if(hi.x<=o.x||lo.x>=o.x+d.size.x||hi.z<=o.z||lo.z>=o.z+d.size.z)continue;
    int x0=Mathf.Clamp(Mathf.FloorToInt((lo.x-o.x)/dx),0,r-1),x1=Mathf.Clamp(Mathf.FloorToInt((hi.x-o.x)/dx),0,r-1);
    int z0=Mathf.Clamp(Mathf.FloorToInt((lo.z-o.z)/dz),0,r-1),z1=Mathf.Clamp(Mathf.FloorToInt((hi.z-o.z)/dz),0,r-1);
    var holes=d.GetHoles(x0,z0,x1-x0+1,z1-z0+1);bool changed=false;
    for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++){
     float px=o.x+x*dx,pz=o.z+z*dz;
     if(!holes[z-z0,x-x0]||!MouthInside(ring,px+dx*.5f,pz+dz*.5f))continue;
     holes[z-z0,x-x0]=false;changed=true;opened++;
     lifetime.cells.Add(new CaveSurfaceMouthLifetime.Hole{data=d,x=x,z=z});
    }
    if(changed){if(d.enableHolesTextureCompression)d.enableHolesTextureCompression=false;d.SetHoles(x0,z0,holes);var binding=t.GetComponent<CaveSurfaceHoleMaterialBinding>();if(!binding)binding=t.gameObject.AddComponent<CaveSurfaceHoleMaterialBinding>();binding.BindNow();var tc=t.GetComponent<TerrainCollider>();var check=d.GetHoles(x0,z0,x1-x0+1,z1-z0+1);int actual=0;foreach(bool solid in check)if(!solid)actual++;Debug.Log($"[CaveSurfaceHoles] tile={t.name}, actualEmpty={actual}, terrainCollider={tc!=null}");}
   }
  }
  Debug.Log($"[CaveSurfaceHoles] opened={opened}; center ring raster; transition pending");
 }

 // Clip in world XZ against each heightfield triangle, then against its plane.
 // Keep interpolated attributes; no changes to the shared library mesh.
 struct MouthVertex {
  public Vector3 p,n; public Vector2 uv;
  public static MouthVertex Lerp(MouthVertex a,MouthVertex b,float t)=>new MouthVertex{p=Vector3.LerpUnclamped(a.p,b.p,t),n=Vector3.LerpUnclamped(a.n,b.n,t),uv=Vector2.LerpUnclamped(a.uv,b.uv,t)};
 }
 static List<MouthVertex> MouthClip(List<MouthVertex> src,System.Func<Vector3,float> distance){
  var dst=new List<MouthVertex>(src.Count+1);if(src.Count==0)return dst;
  var a=src[src.Count-1];float da=distance(a.p);
  foreach(var b in src){float db=distance(b.p);if((da>=0)!=(db>=0))dst.Add(MouthVertex.Lerp(a,b,da/(da-db)));if(db>=0)dst.Add(b);a=b;da=db;}
  return dst;
 }
 bool ClipSurfaceBend(Vector3Int cell,Variant v,Terrain[] terrains,List<(Vector3 a,Vector3 b)> segments,out Mesh result){
  result=null;var src=v.mesh;var vertices=src.vertices;var normals=src.normals;var uv=src.uv;var tris=src.triangles;
  var origin=(Vector3)cell*50f+Vector3.one*25f-v.rotation*(Vector3.one*25f);var inverse=Quaternion.Inverse(v.rotation);
  var pos=new List<Vector3>();var nor=new List<Vector3>();var tex=new List<Vector2>();var indices=new List<int>();
  var world=new MouthVertex[vertices.Length];
  for(int i=0;i<vertices.Length;i++)world[i]=new MouthVertex{p=origin+v.rotation*vertices[i],n=normals.Length==vertices.Length?normals[i]:Vector3.up,uv=uv.Length==vertices.Length?uv[i]:Vector2.zero};
  // Cache height samples for each terrain once per module, only as needed.
  var heights=new Dictionary<TerrainData,Dictionary<Vector2Int,float>>();
  float H(Terrain t,int x,int z){var d=t.terrainData;if(!heights.TryGetValue(d,out var cache)){cache=new Dictionary<Vector2Int,float>();heights.Add(d,cache);}var key=new Vector2Int(x,z);if(!cache.TryGetValue(key,out float h)){h=d.GetHeight(x,z);cache.Add(key,h);}return t.GetPosition().y+h;}
  void Emit(List<MouthVertex> poly){for(int k=1;k+1<poly.Count;k++){var a=poly[0];var b=poly[k];var c=poly[k+1];if(Vector3.Cross(b.p-a.p,c.p-a.p).sqrMagnitude<1e-12f)continue;foreach(var q in new[]{a,b,c}){indices.Add(pos.Count);pos.Add(inverse*(q.p-origin));nor.Add(q.n.normalized);tex.Add(q.uv);}}}
  void Cut(List<MouthVertex> poly,System.Func<Vector3,float> distance){
   if(poly.Count<3)return;
   var points=new List<Vector3>();bool above=false,below=false;
   void Add(Vector3 p){foreach(var q in points)if((p-q).sqrMagnitude<1e-8f)return;points.Add(p);}
   var a=poly[poly.Count-1];float da=distance(a.p);
   foreach(var b in poly){float db=distance(b.p);above|=db< -1e-5f;below|=db>1e-5f;
    if(Mathf.Abs(db)<=1e-5f)Add(b.p);
    if((da<0&&db>0)||(da>0&&db<0))Add(Vector3.LerpUnclamped(a.p,b.p,da/(da-db)));
    a=b;da=db;
   }
   if((above||below)&&points.Count>=2){float best=0;Vector3 p=default,q=default;
    for(int i=0;i<points.Count;i++)for(int j=i+1;j<points.Count;j++){float d=(points[i]-points[j]).sqrMagnitude;if(d>best){best=d;p=points[i];q=points[j];}}
    if(best>1e-8f)segments.Add((p,q));
   }
   Emit(MouthClip(poly,distance));
  }
  for(int i=0;i<tris.Length;i+=3){
   var a=world[tris[i]];var b=world[tris[i+1]];var c=world[tris[i+2]];var tri=new List<MouthVertex>{a,b,c};
   var lo=Vector3.Min(a.p,Vector3.Min(b.p,c.p));var hi=Vector3.Max(a.p,Vector3.Max(b.p,c.p));
   bool covered=false;
   foreach(var t in terrains){if(!t||!t.isActiveAndEnabled||!t.drawHeightmap||!t.terrainData)continue;var d=t.terrainData;var o=t.GetPosition();var size=d.size;int r=d.heightmapResolution-1;
    if(r<1024||size.x!=1024f||size.z!=1024f||r!=d.holesResolution)continue;
    if(hi.x<o.x||lo.x>=o.x+size.x||hi.z<o.z||lo.z>=o.z+size.z)continue;
    covered=true;float dx=size.x/r,dz=size.z/r;
    int x0=Mathf.Clamp(Mathf.FloorToInt((lo.x-o.x)/dx),0,r-1),x1=Mathf.Clamp(Mathf.FloorToInt((hi.x-o.x)/dx),0,r-1);
    int z0=Mathf.Clamp(Mathf.FloorToInt((lo.z-o.z)/dz),0,r-1),z1=Mathf.Clamp(Mathf.FloorToInt((hi.z-o.z)/dz),0,r-1);
    if(lo.x>=o.x&&hi.x<o.x+size.x&&lo.z>=o.z&&hi.z<o.z+size.z){
     bool buried=true, exposed=true;
     for(int zz=z0;zz<=z1+1&&(buried||exposed);zz++)for(int xx=x0;xx<=x1+1;xx++){
      float h=H(t,xx,zz);if(h<hi.y)buried=false;if(h>=lo.y)exposed=false;
     }
     if(buried){Emit(tri);break;}
     if(exposed)break;
    }
    for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++){
     float px=o.x+x*dx,pz=o.z+z*dz;float h00=H(t,x,z),h10=H(t,x+1,z),h01=H(t,x,z+1),h11=H(t,x+1,z+1);
     if(lo.y>Mathf.Max(Mathf.Max(h00,h10),Mathf.Max(h01,h11)))continue;
     var p=MouthClip(tri,q=>q.x-px);p=MouthClip(p,q=>px+dx-q.x);p=MouthClip(p,q=>q.z-pz);p=MouthClip(p,q=>pz+dz-q.z);if(p.Count<3)continue;
     if(hi.y<=Mathf.Min(Mathf.Min(h00,h10),Mathf.Min(h01,h11))){Emit(p);continue;}
     float U(Vector3 q)=>(q.x-px)/dx;float V(Vector3 q)=>(q.z-pz)/dz;
     var lower=MouthClip(p,q=>U(q)-V(q));var upper=MouthClip(p,q=>V(q)-U(q));
     Cut(lower,q=>h00+(h10-h00)*U(q)+(h11-h10)*V(q)-q.y);
     Cut(upper,q=>h00+(h11-h01)*U(q)+(h01-h00)*V(q)-q.y);
    }
   }
   if(!covered)return false;
  }
  if(indices.Count==0)return true;
  result=new Mesh{name="Clipped surface bend",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};result.SetVertices(pos);result.SetNormals(nor);result.SetUVs(0,tex);result.SetTriangles(indices,0);result.RecalculateBounds();return true;
 }

 // Weld endpoints across terrain triangles and module boundaries; reject open or branched components.
 static List<List<Vector3>> BuildMouthRings(List<(Vector3 a,Vector3 b)> segments,out int invalid){
  const float eps=.005f;
  var nodes=new List<Vector3>();var edges=new List<HashSet<int>>();
  var buckets=new Dictionary<Vector3Int,List<int>>();
  int Weld(Vector3 p){var k=Vector3Int.FloorToInt(p/eps);
   for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++)
    if(buckets.TryGetValue(k+new Vector3Int(x,y,z),out var ids))foreach(int id in ids)if((nodes[id]-p).sqrMagnitude<=eps*eps)return id;
   int n=nodes.Count;nodes.Add(p);edges.Add(new HashSet<int>());
   if(!buckets.TryGetValue(k,out var list)){list=new List<int>();buckets.Add(k,list);}list.Add(n);return n;
  }
  foreach(var seg in segments){int a=Weld(seg.a),b=Weld(seg.b);if(a==b)continue;edges[a].Add(b);edges[b].Add(a);}
  var seen=new HashSet<int>();var rings=new List<List<Vector3>>();invalid=0;
  for(int i=0;i<nodes.Count;i++){if(edges[i].Count==0||!seen.Add(i))continue;
   var queue=new Queue<int>();queue.Enqueue(i);int count=0;bool valid=true;
   while(queue.Count>0){int a=queue.Dequeue();count++;if(edges[a].Count!=2)valid=false;foreach(int b in edges[a])if(seen.Add(b))queue.Enqueue(b);}
   if(!valid||count<3){invalid++;continue;}
   var ring=new List<Vector3>();int prev=-1,cur=i;
   do{ring.Add(nodes[cur]);int next=-1;foreach(int b in edges[cur])if(b!=prev){next=b;break;}prev=cur;cur=next;}while(cur!=i&&cur>=0&&ring.Count<=count);
   if(cur==i&&ring.Count==count)rings.Add(ring);else invalid++;
  }
  return rings;
 }

}
public sealed class CaveSurfaceDensityRimPreview : MonoBehaviour {
 public readonly List<Vector3> centers=new List<Vector3>();
 public readonly Dictionary<Vector3Int,float[]> fields=new Dictionary<Vector3Int,float[]>();
 public readonly List<MeshFilter> meshes=new List<MeshFilter>();
 void OnDrawGizmos(){Gizmos.color=Color.yellow;foreach(var center in centers)Gizmos.DrawWireCube(transform.TransformPoint(center),Vector3.one*16f);Gizmos.color=Color.magenta;foreach(var f in meshes)if(f&&f.sharedMesh)Gizmos.DrawWireMesh(f.sharedMesh,f.transform.position,f.transform.rotation,f.transform.lossyScale);}
}
public sealed class CaveSurfaceRingPreview : MonoBehaviour {
 public readonly List<Vector3[]> rings=new List<Vector3[]>();
 void OnDrawGizmos(){Gizmos.color=Color.cyan;foreach(var ring in rings)for(int i=0;i<ring.Length;i++)Gizmos.DrawLine(transform.TransformPoint(ring[i])+Vector3.up*.03f,transform.TransformPoint(ring[(i+1)%ring.Length])+Vector3.up*.03f);}
}
// Keep the existing GrassRock hole shader supplied with the current tile mask.
// Per-terrain property block: do not mutate shared material or density leases.
public sealed class CaveSurfaceHoleMaterialBinding : MonoBehaviour {
 Terrain tile;
 TerrainData boundData;
 MaterialPropertyBlock block;
 Texture2D stableMask;
 bool dirty=true;
 float nextRefresh;
 void OnEnable(){TerrainCallbacks.textureChanged+=OnTerrainTextureChanged;dirty=true;}
 void OnDisable(){TerrainCallbacks.textureChanged-=OnTerrainTextureChanged;}
 void OnTerrainTextureChanged(Terrain changed,string textureName,RectInt region,bool synched){
  if(tile && changed && changed.terrainData==tile.terrainData && textureName=="holes")dirty=true;
 }
 public void BindNow(){dirty=true;RefreshMask();}
 void RefreshMask(){
  using var profile53 = Unlimited.DigTiming.Measure("RefreshMask");
  if(!tile)tile=GetComponent<Terrain>();
  if(!tile||!tile.terrainData||!tile.materialTemplate)return;
  if(!tile.materialTemplate.HasProperty("_HybridHoleEnabled")||!tile.materialTemplate.HasProperty("_HybridHoleTexture"))return;
  var d=tile.terrainData;int r=d.holesResolution;
  if(r<=0)return;
  if(dirty||boundData!=d||!stableMask||stableMask.width!=r){
   var holes=d.GetHoles(0,0,r,r);var pixels=new byte[r*r];int empty=0;
   for(int z=0;z<r;z++)for(int x=0;x<r;x++){bool solid=holes[z,x];pixels[z*r+x]=solid?(byte)255:(byte)0;if(!solid)empty++;}
   // Keep the last valid mask if a terrain update exposes a completely empty tile.
   if(empty==pixels.Length){Debug.LogWarning($"[CaveSurfaceStep23] rejected empty mask tile={tile.name}");return;}
   if(!stableMask||stableMask.width!=r){if(stableMask)Destroy(stableMask);stableMask=new Texture2D(r,r,TextureFormat.R8,false,true);stableMask.filterMode=FilterMode.Point;stableMask.wrapMode=TextureWrapMode.Clamp;}
   stableMask.LoadRawTextureData(pixels);stableMask.Apply(false,false);boundData=d;dirty=false;
  }
  if(block==null)block=new MaterialPropertyBlock();
  tile.GetSplatMaterialPropertyBlock(block);var p=tile.GetPosition();
  block.SetFloat("_HybridHoleEnabled",1f);
  block.SetVector("_HybridHoleRect",new Vector4(p.x,p.z,d.size.x,d.size.z));
  block.SetFloat("_HybridHoleResolution",r);
  block.SetTexture("_HybridHoleTexture",stableMask);
  tile.SetSplatMaterialPropertyBlock(block);
 }
 void LateUpdate(){if(Time.unscaledTime<nextRefresh)return;nextRefresh=Time.unscaledTime+.25f;RefreshMask();}
 void OnDestroy(){if(stableMask)Destroy(stableMask);}

}
// Retain the exact generated density, including empty sections and halo samples.
// Registration is scoped to the lifetime of the original entrance.
public sealed class CaveSurfaceDigSource : MonoBehaviour {
 static readonly HashSet<CaveSurfaceDigSource> active=new HashSet<CaveSurfaceDigSource>();
 static readonly Dictionary<Vector2Int,MonoBehaviour> columnClaims=new Dictionary<Vector2Int,MonoBehaviour>();
 public static bool IsClaimed(int x,int z){
  var key=new Vector2Int(x,z);
  if(!columnClaims.TryGetValue(key,out var claimant))return false;
  if(claimant)return true;
  columnClaims.Remove(key);return false;
 }
 public static void ClaimColumn(int x,int z,MonoBehaviour claimant){
  var key=new Vector2Int(x,z);
  if(IsClaimed(x,z)&&columnClaims[key]!=claimant)throw new System.InvalidOperationException("Duplicate density column owner: "+key);
  columnClaims[key]=claimant;
  var hidden=HideColumn(x,z);
  Debug.Log($"[CaveSurfaceStep32] claim={key}, hidden={hidden.Count}");
 }
 public static void ReleaseColumn(int x,int z,MonoBehaviour claimant){
  var key=new Vector2Int(x,z);
  if(!columnClaims.TryGetValue(key,out var current)||current!=claimant)return;
  columnClaims.Remove(key);
  foreach(var source in active)if(source)source.ApplyClaims();
 }
 static bool IsBandClaimed(int x,int y,int z){
  if(!IsClaimed(x,z))return false;
  var claimant=columnClaims[new Vector2Int(x,z)];
  if(claimant is HybridDensityPatchProbe worker)return worker.OwnsSurfaceRenderBand(y*16);
  return true;
 }
 float nextBandVisibilityCheck;
 void LateUpdate(){
  if(Time.unscaledTime<nextBandVisibilityCheck)return;
  nextBandVisibilityCheck=Time.unscaledTime+1f;
  ApplyClaims();
 }
 void ApplyClaims(){
  using var profile53 = Unlimited.DigTiming.Measure("ApplyClaims");
  foreach(Transform t in transform){
   if(!t.name.StartsWith("Direct density preview "))continue;
   var p=t.position;bool visible=!IsBandClaimed(Mathf.RoundToInt(p.x/16f),Mathf.RoundToInt(p.y/16f),Mathf.RoundToInt(p.z/16f));
   if(t.gameObject.activeSelf!=visible)t.gameObject.SetActive(visible);
  }
 }

 readonly HashSet<Vector3Int> replacementSections=new HashSet<Vector3Int>();
 public void SetReplacementSections(IEnumerable<Vector3Int> keys){replacementSections.Clear();replacementSections.UnionWith(keys);}
 public static void CollectReplacementBounds(List<Bounds> result){
  var seen=new HashSet<Bounds>(result);
  foreach(var source in active){
   if(!source||!source.isActiveAndEnabled)continue;
   foreach(var k in source.replacementSections){
    // Claimed columns no longer render their original preview meshes.
    // The hybrid owner publishes its actual replacement sections separately.
    if(IsBandClaimed(k.x,k.y,k.z)) continue;
    var b=new Bounds((Vector3)k*16f+Vector3.one*8f,Vector3.one*16f);
    if(seen.Add(b))result.Add(b);
   }
  }
 }
 Dictionary<Vector3Int,float[]> fields;
 HashSet<Vector2Int> columns;
 public void Initialize(Dictionary<Vector3Int,float[]> source,HashSet<Vector2Int> footprints){
  fields=source;columns=new HashSet<Vector2Int>(footprints);active.Add(this);ApplyClaims();
  Debug.Log($"[CaveSurfaceStep28] registered columns={columns.Count}, sections={fields.Count}");
 }
 public static bool TryColumn(int x,int z,out Dictionary<int,float[]> bands){
  bands=new Dictionary<int,float[]>(); CaveSurfaceDigSource found=null;
  foreach(var s in active){
   if(!s||!s.isActiveAndEnabled||s.fields==null)continue;
   foreach(var e in s.fields){if(e.Key.x!=x||e.Key.z!=z)continue;
    if(found!=null&&found!=s){bands.Clear();return false;} found=s;bands.Add(e.Key.y*16,e.Value);
   }
  }
  return bands.Count>0;
 }
 public static bool TrySample(int x,int y,int z,out float value){
  value=0;
  var k=new Vector3Int(Mathf.FloorToInt(x/16f),Mathf.FloorToInt(y/16f),Mathf.FloorToInt(z/16f));
  // Prefer the canonical section, then its halo. Never depend on HashSet order.
  for(int pass=0;pass<2;pass++){
   bool found=false;float best=float.NegativeInfinity;
   foreach(var s in active){if(!s||!s.isActiveAndEnabled||s.fields==null)continue;
    for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++)for(int c=-1;c<=1;c++){
     bool core=a==0&&b==0&&c==0;if(core!=(pass==0))continue;
     var q=k+new Vector3Int(a,b,c);int ix=x-q.x*16+2,iy=y-q.y*16+2,iz=z-q.z*16+2;
     if(ix<0||ix>=20||iy<0||iy>=20||iz<0||iz>=20)continue;
     if(s.fields.TryGetValue(q,out var f)){best=Mathf.Max(best,f[ix*400+iy*20+iz]);found=true;}
    }
   }
   if(found){value=best;return true;}
  }
  return false;
 }
 public static List<GameObject> HideColumn(int x,int z){
  var result=new List<GameObject>();foreach(var s in active){if(!s||!s.isActiveAndEnabled)continue;
   foreach(Transform t in s.transform){if(!t.name.StartsWith("Direct density preview ")||!t.gameObject.activeSelf)continue;
    var p=t.position;if(Mathf.RoundToInt(p.x/16f)!=x||Mathf.RoundToInt(p.z/16f)!=z)continue;
    if(!IsBandClaimed(x,Mathf.RoundToInt(p.y/16f),z))continue;
    result.Add(t.gameObject);t.gameObject.SetActive(false);
   }
  }return result;
 }
 // Only footprints whose Terrain surface was actually replaced qualify as
 // heightfield neighbours. Deep sampled sections alone do not qualify.
 public static bool HasSurfaceFootprint(int x,int z){
  var key=new Vector2Int(x,z);
  foreach(var s in active)
   if(s&&s.isActiveAndEnabled&&s.columns!=null&&s.columns.Contains(key))return true;
  return false;
 }
 public static void DescribeSection50(Vector3Int key,System.Text.StringBuilder log){
  int sources=0;
  foreach(var s in active){if(!s||s.fields==null||!s.fields.TryGetValue(key,out var f))continue;
   sources++;int air=0,solid=0;for(int x=2;x<=18;x++)for(int y=2;y<=18;y++)for(int z=2;z<=18;z++){if(f[x*400+y*20+z]>0)air++;else solid++;}
   log.AppendLine($"  source={s.name} enabled={s.isActiveAndEnabled} air={air} solid={solid} replacement={s.replacementSections.Contains(key)}");
   bool found=false;foreach(Transform child in s.transform){if(!child.name.StartsWith("Direct density preview ")||Vector3Int.RoundToInt(child.position/16f)!=key)continue;found=true;
    var mf=child.GetComponent<MeshFilter>();var mr=child.GetComponent<MeshRenderer>();var mc=child.GetComponent<MeshCollider>();
    log.AppendLine($"  mesh active={child.gameObject.activeInHierarchy} verts={(mf&&mf.sharedMesh?mf.sharedMesh.vertexCount:0)} renderer={(mr&&mr.enabled)} collider={(mc&&mc.enabled&&mc.sharedMesh)}");}
   if(!found)log.AppendLine("  mesh ABSENT");
  }
  log.AppendLine($"  sources={sources} claimed={IsBandClaimed(key.x,key.y,key.z)} footprint={HasSurfaceFootprint(key.x,key.z)}");
 }
 public static bool HasClaimedBand(Vector3Int key)=>IsBandClaimed(key.x,key.y,key.z);
 public static bool HasSampledBand(Vector3Int key){
  foreach(var s in active)if(s&&s.isActiveAndEnabled&&s.fields!=null&&s.fields.ContainsKey(key))return true;
  return false;
 }
 public static int CountSections(int x,int z){
  int count=0;
  foreach(var s in active){
   if(!s||!s.isActiveAndEnabled||s.fields==null)continue;
   foreach(var k in s.fields.Keys)if(k.x==x&&k.z==z)count++;
  }
  return count;
 }
 public static bool TryCopySection(Vector3Int key,out float[] samples){
  samples=null;
  foreach(var s in active){
   if(!s||!s.isActiveAndEnabled||s.fields==null||!s.fields.TryGetValue(key,out var f))continue;
   // Refuse ambiguous ownership rather than silently selecting an entrance.
   if(samples!=null){samples=null;return false;}
   samples=f;
  }
  if(samples==null)return false;
  samples=(float[])samples.Clone();return true;
 }
 void OnDestroy(){active.Remove(this);fields=null;columns=null;}
}
public sealed class CaveSurfaceMouthLifetime : MonoBehaviour {
 public Mesh mesh;
 public Material ownedMaterial;
 public struct Hole {public TerrainData data;public int x,z;}
 public readonly List<Hole> cells=new List<Hole>();
 void OnDestroy(){
  var groups=new Dictionary<TerrainData,List<Hole>>();
  foreach(var h in cells)if(h.data){if(!groups.TryGetValue(h.data,out var list)){list=new List<Hole>();groups.Add(h.data,list);}list.Add(h);}
  foreach(var entry in groups){var d=entry.Key;if(!d)continue;int r=d.holesResolution;int ax=r,az=r,bx=-1,bz=-1;
   foreach(var h in entry.Value){if(h.x<0||h.z<0||h.x>=r||h.z>=r)continue;ax=Mathf.Min(ax,h.x);az=Mathf.Min(az,h.z);bx=Mathf.Max(bx,h.x);bz=Mathf.Max(bz,h.z);}
   if(bx<ax||bz<az)continue;var mask=d.GetHoles(ax,az,bx-ax+1,bz-az+1);
   foreach(var h in entry.Value)if(h.x>=ax&&h.x<=bx&&h.z>=az&&h.z<=bz)mask[h.z-az,h.x-ax]=true;
   using(Unlimited.DigTiming.Measure("entranceSetHoles")) d.SetHoles(ax,az,mask);
  }
  if(mesh)Destroy(mesh);
  if(ownedMaterial)Destroy(ownedMaterial);
 }
}
}
