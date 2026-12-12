using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
namespace Unlimited.Caves {
// Subtract axis-aligned Density ownership boxes from the original cave triangles.
// All clipping is in world space; output vertices retain the original local attributes.
public sealed class CaveReplacementClip : MonoBehaviour {
 public Mesh Source {get;private set;}
 Mesh generated; MeshFilter filter; MeshCollider collider; MeshRenderer renderer;
 readonly List<Bounds> previous=new List<Bounds>();
 // Keep untriangulated polygons, so repeated cuts do not subdivide old fan triangles.
 List<List<V>> cachedPieces;
 Matrix4x4 cachedTransform;
 bool cachedNormals;
 readonly HashSet<Bounds> previousSet=new HashSet<Bounds>();
 struct V { public Vector3 p,n; public Vector2 uv; public static V Lerp(V a,V b,float t)=>new V{p=Vector3.LerpUnclamped(a.p,b.p,t),n=Vector3.LerpUnclamped(a.n,b.n,t),uv=Vector2.LerpUnclamped(a.uv,b.uv,t)}; }
 CaveSourceSnapshots69 sourceSnapshots;
 public void Initialize(Mesh source)=>Initialize(source,null);
 internal void Initialize(Mesh source,CaveSourceSnapshots69 snapshots){sourceSnapshots=snapshots;pending=null;Source=source;cachedPieces=null;previous.Clear();previousSet.Clear();filter=GetComponent<MeshFilter>();collider=GetComponent<MeshCollider>();renderer=GetComponent<MeshRenderer>();}
 static List<V> Half(List<V> poly,int axis,float plane,bool greater){
 if(poly.Count==0)return poly;
 bool allIn=true,allOut=true;
 foreach(var v in poly){float d=(v.p[axis]-plane)*(greater?1:-1);allIn &= d>=0;allOut &= d<0;}
 if(allIn)return poly;
 var result=new List<V>(allOut?0:poly.Count+1);if(allOut)return result;
 V a=poly[poly.Count-1]; float da=(a.p[axis]-plane)*(greater?1:-1);
 foreach(var b in poly){float db=(b.p[axis]-plane)*(greater?1:-1);if((da>=0)!=(db>=0)){var v=V.Lerp(a,b,da/(da-db));v.p[axis]=plane;result.Add(v);}if(db>=0)result.Add(b);a=b;da=db;}return result;
 }
 static void Subtract(List<V> poly,Bounds box,List<List<V>> output){
 var boxMin=box.min;var boxMax=box.max;
 for(int axis=0;axis<3;axis++){bool low=true,high=true;foreach(var v in poly){low &= v.p[axis]<=boxMin[axis];high &= v.p[axis]>=boxMax[axis];}if(low||high){output.Add(poly);return;}}
 // Split off the exterior of each plane, then discard the remaining interior.
 for(int axis=0;axis<3 && poly.Count>=3;axis++){
 float min=boxMin[axis],max=boxMax[axis];
 var low=Half(poly,axis,min,false); if(low.Count>=3)output.Add(low);
 poly=Half(poly,axis,min,true); if(poly.Count<3)break;
 var high=Half(poly,axis,max,true);if(high.Count>=3)output.Add(high);
 poly=Half(poly,axis,max,false);
 }
 }
 // Bounds are on the same 16 m world lattice. Only exposed, unedited faces
 // retain a small piece of the original cave. Interior faces remain fully cut.
 internal static void BuildOverlapCuts(List<Bounds> source, HashSet<Bounds> occupied,
     Dictionary<Bounds,int> guardedFaces, float overlap, List<Bounds> result){
  result.Clear();
  foreach(var box in source){
   var min=box.min; var max=box.max;
   guardedFaces.TryGetValue(box,out int guard);
   for(int axis=0;axis<3;axis++){
    var offset=Vector3.zero; offset[axis]=16f;
    if((guard&(1<<(2*axis)))==0 && !occupied.Contains(new Bounds(box.center-offset,box.size))) min[axis]+=overlap;
    if((guard&(1<<(2*axis+1)))==0 && !occupied.Contains(new Bounds(box.center+offset,box.size))) max[axis]-=overlap;
   }
   var cut=new Bounds(); cut.SetMinMax(min,max); result.Add(cut);
  }
 }
 // Every effective box stays within its original lattice cell. Expanding a
 // cut after a neighbour arrives must not force a replay of older cuts.
 static Vector3Int CellKey(Bounds b)=>Vector3Int.FloorToInt(b.center/16f);
 static bool ContainsBox(Bounds outer,Bounds inner){
  var a=outer.min; var b=outer.max; var c=inner.min; var d=inner.max;
  return a.x<=c.x && a.y<=c.y && a.z<=c.z && b.x>=d.x && b.y>=d.y && b.z>=d.z;
 }
 sealed class ClipResult { public List<List<V>> pieces; public List<Vector3> pos,ns; public List<Vector2> uvs; public List<int> indices; public int inside,skipped,tested,indexedOut; }
 Task<ClipResult> pending; HashSet<Bounds> pendingSet; Matrix4x4 pendingMatrix; Mesh pendingSource;
 static int workers;
 public void Refresh(List<Bounds> boxes){RefreshCore(boxes,false);}
 public bool RefreshDeferred(List<Bounds> boxes)=>RefreshCore(boxes,true);
 bool RefreshCore(List<Bounds> boxes,bool defer){
 using var timing = Unlimited.DigTiming.Measure("caveCheck");
 if(!Source||!filter||!collider)return true;
 var relevant=new List<Bounds>(); var cell=new Bounds(transform.TransformPoint(Vector3.one*25),Vector3.one*50);
 foreach(var b in boxes)if(cell.Intersects(b))relevant.Add(b);
 relevant.Sort((a,b)=>{int c=a.min.x.CompareTo(b.min.x);if(c!=0)return c;c=a.min.y.CompareTo(b.min.y);if(c!=0)return c;c=a.min.z.CompareTo(b.min.z);return c!=0?c:a.max.y.CompareTo(b.max.y);});
 var matrix=transform.localToWorldMatrix;
 bool sameTransform=cachedPieces!=null && cachedTransform.Equals(matrix);
 var currentSet=new HashSet<Bounds>(relevant);
 if(sameTransform && previousSet.SetEquals(currentSet)){pending=null;return true;}
 if(relevant.Count==0){if(generated)Apply(Source);previous.Clear();previousSet.Clear();cachedPieces=null;pending=null;return true;}
 if(!Source.isReadable){Debug.LogWarning("[CaveDensity] clipping skipped: unreadable mesh");return true;}
 using var rebuildTiming = Unlimited.DigTiming.Measure("caveRebuild");
 Unlimited.DigTiming.Count("clipBoxes",relevant.Count);
 bool incremental=sameTransform;
 if(incremental && !previousSet.IsSubsetOf(currentSet)){
  var byCell=new Dictionary<Vector3Int,Bounds>();
  foreach(var box in relevant)byCell[CellKey(box)]=box;
  foreach(var old in previous){
   if(!byCell.TryGetValue(CellKey(old),out var expanded) || !ContainsBox(expanded,old)){incremental=false;break;}
  }
 }
 var cuts=new List<Bounds>();
 foreach(var box in relevant)if(!incremental || !previousSet.Contains(box))cuts.Add(box);
 Unlimited.DigTiming.Count("clipNewBoxes",cuts.Count);
 if(pending!=null){
  if(!defer||pendingSource!=Source||!pendingMatrix.Equals(matrix)||!pendingSet.SetEquals(currentSet)){pending=null;Unlimited.DigTiming.Count("63.stale",1);}
  else if(!pending.IsCompleted)return false;
  else {var ready=pending;pending=null;if(ready.Status==TaskStatus.RanToCompletion){Unlimited.DigTiming.Count("63.ready",1);return Commit(ready.Result,relevant,currentSet,matrix,pendingNormals);} if(ready.Exception!=null)Debug.LogException(ready.Exception);}
 }
 if(defer && System.Threading.Volatile.Read(ref workers)>=2){Unlimited.DigTiming.Count("63.queueWait",1);return false;}
 List<List<V>> seed=incremental?cachedPieces:null;
 bool hasNormals=incremental?cachedNormals:false;
 Vector3[] vertices=null,normals=null;Vector2[] uv=null;int[][] triangles=null;
 if(!incremental){
  using var snap=Unlimited.DigTiming.Measure("63.snapshot");
  if(sourceSnapshots!=null){
   if(!sourceSnapshots.TryGet(Source,defer,out var snapshot))return false;
   vertices=snapshot.Vertices;normals=snapshot.Normals;uv=snapshot.UV;triangles=snapshot.Submeshes;
  }else{
   vertices=Source.vertices;normals=Source.normals;uv=Source.uv;
   triangles=new int[Source.subMeshCount][];for(int sub=0;sub<triangles.Length;sub++)triangles[sub]=Source.GetTriangles(sub);
  }
  hasNormals=normals.Length==vertices.Length;
 }
 var inverse=transform.worldToLocalMatrix;
 if(defer){
 pendingSet=currentSet;pendingMatrix=matrix;pendingSource=Source;pendingNormals=hasNormals;
 System.Threading.Interlocked.Increment(ref workers);
 pending=Task.Run(()=>{try{return Compute(seed,vertices,normals,uv,triangles,hasNormals,matrix,inverse,cuts);}finally{System.Threading.Interlocked.Decrement(ref workers);}});
 // Observe faults even when the owning module is unloaded.
 pending.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
 Unlimited.DigTiming.Count("63.scheduled",1);return false;
 }
 return Commit(Compute(seed,vertices,normals,uv,triangles,hasNormals,matrix,inverse,cuts),relevant,currentSet,matrix,hasNormals);
 }
 // Read-only movement diagnostics: never alter or disable a live collider.
 internal string DescribeMovementClip65() =>
  $"caveClipPending={pending!=null} caveClipReady={(pending!=null&&pending.IsCompleted)} appliedCuts={previousSet.Count} requestedCuts={(pending!=null?pendingSet.Count:previousSet.Count)}";
 bool pendingNormals;
 static ClipResult Compute(List<List<V>> pieces,Vector3[] vertices,Vector3[] normals,Vector2[] uv,int[][] triangles,bool hasNormals,Matrix4x4 matrix,Matrix4x4 inverse,List<Bounds> cuts){
 int skipped=0,tested=0,indexedOut=0,inside=0;
 if(pieces==null){var world=new Vector3[vertices.Length];for(int i=0;i<world.Length;i++)world[i]=matrix.MultiplyPoint3x4(vertices[i]);pieces=new List<List<V>>();foreach(var tri in triangles)for(int i=0;i<tri.Length;i+=3){var poly=new List<V>(3);for(int j=0;j<3;j++){int k=tri[i+j];poly.Add(new V{p=world[k],n=hasNormals?normals[k]:Vector3.zero,uv=uv.Length==vertices.Length?uv[k]:Vector2.zero});}pieces.Add(poly);}}
 // Unchanged polygons are passed by reference; old cuts are not repeated.
 // Process each polygon independently. A descendant cannot leave its original AABB.
 // Preserve the original cut order and the exact Subtract implementation.
 {
 var result=new List<List<V>>(pieces.Count);
 var work=new List<List<V>>();var next=new List<List<V>>();
 var mins=new Vector3[cuts.Count];var maxs=new Vector3[cuts.Count];
 for(int i=0;i<cuts.Count;i++){mins[i]=cuts[i].min;maxs[i]=cuts[i].max;}
 // Index actual bounds (including any overlap), not just box centers.
 var index=new Dictionary<Vector3Int,List<int>>();
 for(int i=0;i<cuts.Count;i++){
  var first=Vector3Int.FloorToInt(mins[i]/16f);var last=Vector3Int.FloorToInt(maxs[i]/16f);
  for(int x=first.x;x<=last.x;x++)for(int y=first.y;y<=last.y;y++)for(int z=first.z;z<=last.z;z++){
   var key=new Vector3Int(x,y,z);if(!index.TryGetValue(key,out var bucket))index[key]=bucket=new List<int>();bucket.Add(i);
  }
 }
 var candidates=new List<int>();var seen=new int[cuts.Count];int stamp=0;

 foreach(var piece in pieces){
  if(piece.Count==0)continue;
  var lo=piece[0].p;var hi=lo;
  foreach(var v in piece){lo=Vector3.Min(lo,v.p);hi=Vector3.Max(hi,v.p);}
  work.Clear();work.Add(piece);
  candidates.Clear();stamp++;
  var first=Vector3Int.FloorToInt(lo/16f);var last=Vector3Int.FloorToInt(hi/16f);
  long volume=((long)last.x-first.x+1)*((long)last.y-first.y+1)*((long)last.z-first.z+1);
  if(volume>Mathf.Max(8,cuts.Count)) {for(int i=0;i<cuts.Count;i++)candidates.Add(i);}
  else {
   for(int x=first.x;x<=last.x;x++)for(int y=first.y;y<=last.y;y++)for(int z=first.z;z<=last.z;z++){
    if(!index.TryGetValue(new Vector3Int(x,y,z),out var bucket))continue;
    foreach(int i in bucket)if(seen[i]!=stamp){seen[i]=stamp;candidates.Add(i);}
   }
   candidates.Sort();
  }
  indexedOut+=cuts.Count-candidates.Count;
  foreach(int i in candidates){
   var a=mins[i];var b=maxs[i];
   if(hi.x<=a.x||lo.x>=b.x||hi.y<=a.y||lo.y>=b.y||hi.z<=a.z||lo.z>=b.z){skipped++;continue;}
   tested++;
   // Strict interior only: preserve the original treatment of coplanar faces.
   if(lo.x>a.x && hi.x<b.x && lo.y>a.y && hi.y<b.y && lo.z>a.z && hi.z<b.z){inside+=work.Count;work.Clear();break;}
   next.Clear();foreach(var p in work)Subtract(p,cuts[i],next);
   var swap=work;work=next;next=swap;if(work.Count==0)break;
  }
  result.AddRange(work);
 }
 pieces=result;

 }
 var pos=new List<Vector3>();var ns=new List<Vector3>();var uvs=new List<Vector2>();var indices=new List<int>();

 foreach(var piece in pieces)for(int j=1;j+1<piece.Count;j++){var a=piece[0];var b=piece[j];var c=piece[j+1];if(Vector3.Cross(b.p-a.p,c.p-a.p).sqrMagnitude<1e-12f)continue;Emit(a);Emit(b);Emit(c);}
 void Emit(V v){indices.Add(pos.Count);pos.Add(inverse.MultiplyPoint3x4(v.p));ns.Add(v.n.normalized);uvs.Add(v.uv);}
 return new ClipResult{pieces=pieces,pos=pos,ns=ns,uvs=uvs,indices=indices,inside=inside,skipped=skipped,tested=tested,indexedOut=indexedOut};
 }
 bool Commit(ClipResult result,List<Bounds> relevant,HashSet<Bounds> currentSet,Matrix4x4 matrix,bool hasNormals){
 Unlimited.DigTiming.Count("58.inside",result.inside);Unlimited.DigTiming.Count("57.indexedOut",result.indexedOut);Unlimited.DigTiming.Count("56.clipSkipped",result.skipped);Unlimited.DigTiming.Count("56.clipTested",result.tested);
 var mesh=new Mesh{name="Cave clipped by Density",indexFormat=IndexFormat.UInt32};using(Unlimited.DigTiming.Measure("56.clipUpload")){mesh.SetVertices(result.pos);mesh.SetUVs(0,result.uvs);mesh.SetTriangles(result.indices,0);if(hasNormals)mesh.SetNormals(result.ns);else mesh.RecalculateNormals();mesh.RecalculateBounds();}Apply(mesh);previous.Clear();previous.AddRange(relevant);previousSet.Clear();previousSet.UnionWith(currentSet);cachedPieces=result.pieces;cachedTransform=matrix;cachedNormals=hasNormals;
 Debug.Log($"[CaveDensity] clip boxes={relevant.Count}; triangles={result.indices.Count/3}");
 return true;
 }
 void Apply(Mesh mesh){using var timing=Unlimited.DigTiming.Measure("caveClipApply");var old=generated;generated=mesh==Source?null:mesh;filter.sharedMesh=mesh;collider.sharedMesh=null;bool visible=mesh.vertexCount>0;renderer.enabled=visible;collider.enabled=visible;if(visible)collider.sharedMesh=mesh;if(old)Destroy(old);}
 void OnDestroy(){pending=null;if(generated)Destroy(generated);}
}
}
