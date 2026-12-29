using System.Collections.Generic;
using UnityEngine;
using System.Threading.Tasks;

namespace Unlimited.Caves {
// A short sleeve across the actual port contours. It overlaps both original
// modules without changing their transforms, source meshes or baked density.
internal sealed class CavePortSeams {
 const float Overlap = 0.25f;
 const float HalfOverlap = Overlap * 0.5f;
 const float RadialInset = 0.015f;
 const float PlaneEpsilon = 0.0001f;
 static readonly Vector3Int[] Axes={Vector3Int.right,Vector3Int.up,new Vector3Int(0,0,1)};
 readonly Dictionary<(Vector3Int,int),GameObject> bridges=new Dictionary<(Vector3Int,int),GameObject>();
 readonly Dictionary<(Vector3Int,int),(GameObject a,GameObject b)> bridgeOwners=new();
 // A deterministic module/rotation pair has identical sleeve geometry at every world address.
 // Bounded lifetime cache: never destroy a shared mesh while a live port uses it.
 const int CacheLimit=256;
 readonly Dictionary<(Mesh,Quaternion,Mesh,Quaternion,int),Mesh> geometryCache=new Dictionary<(Mesh,Quaternion,Mesh,Quaternion,int),Mesh>();
 readonly HashSet<Mesh> cachedMeshes=new HashSet<Mesh>();
 readonly HashSet<(Vector3Int,int)> dirtyPorts=new HashSet<(Vector3Int,int)>();
 readonly HashSet<(Vector3Int,int)> pendingPorts=new();
 internal readonly CaveSourceSnapshots69 Snapshots = new();
 public bool HasPending => pendingPorts.Count>0;
 internal void AppendHolePorts(System.Text.StringBuilder b,HashSet<Vector3Int> cells,Vector3 focus){
  b.AppendLine($"  PORT REGISTRY bridges={bridges.Count} pending={pendingPorts.Count} geometryCache={geometryCache.Count} outlineJobs={outlineJobs.Count}");
  var keys=new HashSet<(Vector3Int,int)>();
  foreach(var cell in cells)for(int axis=0;axis<3;axis++){keys.Add((cell,axis));keys.Add((cell-Axes[axis],axis));}
  foreach(var key in keys){
   var center=(Vector3)key.Item1*50+Vector3.one*25+(Vector3)Axes[key.Item2]*25;
   bool tracked=bridges.TryGetValue(key,out var go),pending=pendingPorts.Contains(key);
   if(!tracked&&!pending&&(center-focus).sqrMagnitude>35*35)continue;
   var f=go?go.GetComponent<MeshFilter>():null;var c=go?go.GetComponent<MeshCollider>():null;
   b.AppendLine($"    port={key.Item1} axis={key.Item2} center={center} pending={pending} tracked={tracked} bridgeAlive={(bool)go} active={(go&&go.activeInHierarchy)} verts={(f&&f.sharedMesh?f.sharedMesh.vertexCount:0)} collider={(c&&c.enabled&&c.sharedMesh)}");
  }
 }

 public void Clear(){pendingPorts.Clear();foreach(var go in bridges.Values) Dispose(go);bridges.Clear();bridgeOwners.Clear();}
 public void ReleaseCache(){Clear();foreach(var mesh in cachedMeshes)if(mesh)Object.Destroy(mesh);cachedMeshes.Clear();geometryCache.Clear();outlineCache.Clear();outlineJobs.Clear();Snapshots.Release();}
 void Dispose(GameObject go){if(!go)return;go.SetActive(false);var f=go.GetComponent<MeshFilter>();if(f&&f.sharedMesh&&!cachedMeshes.Contains(f.sharedMesh))Object.Destroy(f.sharedMesh);Object.Destroy(go);}
 static Mesh SourceMesh(GameObject go){var clip=go.GetComponent<CaveReplacementClip>();return clip?clip.Source:go.GetComponent<MeshFilter>().sharedMesh;}
 public void RefreshLocal(Dictionary<Vector3Int,GameObject> active,HashSet<Vector3Int> dirty,System.Func<Bounds,bool> blocked,Material mat,Transform parent){
  dirtyPorts.Clear();dirtyPorts.UnionWith(pendingPorts);pendingPorts.Clear();
  CollectOutlines();
  foreach(var cell in dirty)for(int axis=0;axis<3;axis++){dirtyPorts.Add((cell,axis));dirtyPorts.Add((cell-Axes[axis],axis));}
  int builds=0,hits=0;
  foreach(var key in dirtyPorts){
   var cell=key.Item1;int axis=key.Item2;
   var center=(Vector3)cell*50+Vector3.one*25+(Vector3)Axes[axis]*25;
   var size=Vector3.one*10;size[axis]=Overlap+0.004f;var bounds=new Bounds(center,size);
   if(!active.TryGetValue(cell,out var a)||!a||!active.TryGetValue(cell+Axes[axis],out var b)||!b||blocked(bounds)){
    if(bridges.TryGetValue(key,out var old)){Dispose(old);bridges.Remove(key);}bridgeOwners.Remove(key);continue;
   }
   if(bridges.TryGetValue(key,out var existing)){
    if(bridgeOwners.TryGetValue(key,out var live)&&live.a==a&&live.b==b){
     if(existing){var renderer=existing.GetComponent<MeshRenderer>();if(renderer&&renderer.sharedMaterial!=mat)renderer.sharedMaterial=mat;}
     continue;
    }
    Dispose(existing);bridges.Remove(key);bridgeOwners.Remove(key);
   }
   var cacheKey=(SourceMesh(a),a.transform.rotation,SourceMesh(b),b.transform.rotation,axis);
   if(!geometryCache.TryGetValue(cacheKey,out var mesh)){
    if(!TryOutline(cacheKey.Item1,cacheKey.Item2,axis,true,out var oa) | !TryOutline(cacheKey.Item3,cacheKey.Item4,axis,false,out var ob)){
     pendingPorts.Add(key);Unlimited.DigTiming.Count("62.portDeferred",1);continue;
    }
    using(Unlimited.DigTiming.Measure("cavePortGeometry"))mesh=BuildMesh(oa,ob,axis);
    builds++;
    if(geometryCache.Count<CacheLimit){geometryCache.Add(cacheKey,mesh);if(mesh)cachedMeshes.Add(mesh);}
   }else hits++;
   GameObject go=null;
   if(mesh){
    using var timing=Unlimited.DigTiming.Measure("cavePortAttach");
    go=new GameObject(mesh.name);go.transform.SetParent(parent,false);go.transform.position=center;go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=mat;go.AddComponent<MeshCollider>().sharedMesh=mesh;
   }
   bridges[key]=go;bridgeOwners[key]=(a,b);
  }
  Unlimited.DigTiming.Count("caveDirtyPorts",dirtyPorts.Count);
  Unlimited.DigTiming.Count("cavePortBuilds",builds);
  Unlimited.DigTiming.Count("cavePortCacheHits",hits);
 }
 struct Edge {public Vector2 a,b;}
 static Vector2 Project(Vector3 p,int u,int w)=>new Vector2(p[u],p[w]);
 static void AddEdge(List<Edge> result,Vector2 a,Vector2 b){
  if(a.sqrMagnitude>25f||b.sqrMagnitude>25f||a.sqrMagnitude<1f||b.sqrMagnitude<1f||(a-b).sqrMagnitude<1e-10f)return;
  result.Add(new Edge{a=a,b=b});
 }
 static void Hit(Vector2 p,ref int count,ref Vector2 first,ref Vector2 second){
  if(count==0){first=p;count=1;}
  else if(count==1&&(p-first).sqrMagnitude>1e-10f){second=p;count=2;}
 }
 static void IntersectEdge(Vector3 a,Vector3 b,int axis,int u,int w,float plane,ref int count,ref Vector2 first,ref Vector2 second){
  float da=a[axis]-plane,db=b[axis]-plane;
  if(Mathf.Abs(da)<=PlaneEpsilon)Hit(Project(a,u,w),ref count,ref first,ref second);
  if(Mathf.Abs(db)<=PlaneEpsilon)Hit(Project(b,u,w),ref count,ref first,ref second);
  if((da<-PlaneEpsilon&&db>PlaneEpsilon)||(da>PlaneEpsilon&&db<-PlaneEpsilon))
   Hit(Project(Vector3.LerpUnclamped(a,b,da/(da-db)),u,w),ref count,ref first,ref second);
 }
 static void Outlines(Vector3[] v,int[] tri,Quaternion rotation,int axis,float offset,float innerPlane,List<Edge> boundary,List<Edge> inner){
  int u=(axis+1)%3,w=(axis+2)%3;
  var points=new Vector3[v.Length];var faceOffset=(Vector3)Axes[axis]*offset;for(int i=0;i<v.Length;i++)points[i]=rotation*(v[i]-Vector3.one*25)+faceOffset;
  for(int i=0;i<tri.Length;i+=3){
   var a=points[tri[i]];var b=points[tri[i+1]];var c=points[tri[i+2]];
   // Retain the existing boundary tolerance, including rotated modules.
   if(Mathf.Abs(a[axis])<=0.002f&&Mathf.Abs(b[axis])<=0.002f)AddEdge(boundary,Project(a,u,w),Project(b,u,w));
   if(Mathf.Abs(b[axis])<=0.002f&&Mathf.Abs(c[axis])<=0.002f)AddEdge(boundary,Project(b,u,w),Project(c,u,w));
   if(Mathf.Abs(c[axis])<=0.002f&&Mathf.Abs(a[axis])<=0.002f)AddEdge(boundary,Project(c,u,w),Project(a,u,w));
   float min=Mathf.Min(a[axis],Mathf.Min(b[axis],c[axis])),max=Mathf.Max(a[axis],Mathf.Max(b[axis],c[axis]));
   if(innerPlane<min-PlaneEpsilon||innerPlane>max+PlaneEpsilon)continue;
   if(max-min<=PlaneEpsilon&&Mathf.Abs(min-innerPlane)<=PlaneEpsilon)continue;
   int count=0;Vector2 first=default,second=default;
   IntersectEdge(a,b,axis,u,w,innerPlane,ref count,ref first,ref second);
   IntersectEdge(b,c,axis,u,w,innerPlane,ref count,ref first,ref second);
   IntersectEdge(c,a,axis,u,w,innerPlane,ref count,ref first,ref second);
   if(count==2)AddEdge(inner,first,second);
  }
 }
 static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
 static bool Radius(List<Edge> edges,float angle,out float radius){
  var d=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));radius=float.PositiveInfinity;
  foreach(var e in edges){var s=e.b-e.a;float den=Cross(d,s);if(Mathf.Abs(den)<1e-7f)continue;float r=Cross(e.a,s)/den,t=Cross(e.a,d)/den;if(r>0&&t>=-0.0001f&&t<=1.0001f)radius=Mathf.Min(radius,r);}
  return !float.IsInfinity(radius);
 }
 static List<float> Angles(params List<Edge>[] outlines){
  var angles=new List<float>();foreach(var list in outlines)foreach(var e in list){angles.Add(Mathf.Atan2(e.a.y,e.a.x));angles.Add(Mathf.Atan2(e.b.y,e.b.x));}
  angles.Sort();for(int i=angles.Count-1;i>0;i--)if(angles[i]-angles[i-1]<1e-5f)angles.RemoveAt(i);
  if(angles.Count>1&&angles[0]+2*Mathf.PI-angles[angles.Count-1]<1e-5f)angles.RemoveAt(angles.Count-1);
  return angles;
 }
 static Vector3 Point(float angle,float radius,float axial,int axis){
  var p=Vector3.zero;p[axis]=axial;p[(axis+1)%3]=Mathf.Cos(angle)*radius;p[(axis+2)%3]=Mathf.Sin(angle)*radius;return p;
 }
 // Cache individual module faces independently of the neighbouring module.
 const int OutlineLimit=512;
 readonly Dictionary<(Mesh,Quaternion,int,bool),(List<Edge>,List<Edge>)> outlineCache=new();
 readonly Dictionary<(Mesh,Quaternion,int,bool),Task<(List<Edge>,List<Edge>)>> outlineJobs=new();
 readonly List<(Mesh,Quaternion,int,bool)> completedOutlines=new();
 void CollectOutlines(){
  completedOutlines.Clear();
  foreach(var entry in outlineJobs){
   if(!entry.Value.IsCompleted)continue;
   completedOutlines.Add(entry.Key);
   if(entry.Value.Status==TaskStatus.RanToCompletion){
    if(outlineCache.Count>=OutlineLimit)outlineCache.Clear();
    outlineCache[entry.Key]=entry.Value.Result;
    Unlimited.DigTiming.Count("62.outlineReady",1);
   }else{Debug.LogWarning("[CavePort62] Outline worker failed: "+entry.Value.Exception);}
  }
  foreach(var key in completedOutlines)outlineJobs.Remove(key);
 }
 bool TryOutline(Mesh mesh,Quaternion rotation,int axis,bool positive,out (List<Edge>,List<Edge>) result){
  var key=(mesh,rotation,axis,positive);
  if(outlineCache.TryGetValue(key,out result)){Unlimited.DigTiming.Count("59.outlineHit",1);return true;}
  if(!mesh||!mesh.isReadable){result=(new List<Edge>(),new List<Edge>());return true;}
  if(outlineJobs.ContainsKey(key))return false;
  if(outlineJobs.Count>=2){Unlimited.DigTiming.Count("62.queueWait",1);return false;}
  CaveSourceSnapshots69.Snapshot snapshot;
  using(Unlimited.DigTiming.Measure("62.snapshot"))
   if(!Snapshots.TryGet(mesh,true,out snapshot))return false;
  var vertices=snapshot.Vertices;var triangles=snapshot.Triangles;
  outlineJobs[key]=Task.Run(()=>{
   var boundary=new List<Edge>();var inner=new List<Edge>();
   Outlines(vertices,triangles,rotation,axis,positive?-25f:25f,positive?-HalfOverlap:HalfOverlap,boundary,inner);
   return (boundary,inner);
  });
  Unlimited.DigTiming.Count("62.outlineScheduled",1);return false;
 }
 Mesh BuildMesh((List<Edge>,List<Edge>) oa,(List<Edge>,List<Edge>) ob,int axis){
  var (ea,ia)=oa;var (eb,ib)=ob;
  if(ea.Count<3||eb.Count<3)return null;
  var verts=new List<Vector3>();var tris=new List<int>();
  // Use all four real cross sections. The sleeve sits just inside the cave
  // wall so coincident port triangles do not fight in the depth buffer.
  bool sleeve=ia.Count>=3&&ib.Count>=3;
  if(sleeve){
   var angles=Angles(ea,eb,ia,ib);sleeve=angles.Count>=3;
   foreach(float angle in angles){
    if(!Radius(ea,angle,out float ra)||!Radius(eb,angle,out float rb)||!Radius(ia,angle,out float ria)||!Radius(ib,angle,out float rib)){sleeve=false;break;}
    float radius=Mathf.Min(Mathf.Min(ra,rb),Mathf.Min(ria,rib))-RadialInset;
    verts.Add(Point(angle,radius,-HalfOverlap,axis));verts.Add(Point(angle,radius,HalfOverlap,axis));
   }
   if(sleeve){
    for(int i=0;i<angles.Count;i++){int j=(i+1)%angles.Count;AddInward(2*i,2*j,2*i+1);AddInward(2*i+1,2*j,2*j+1);}
    if(tris.Count==0)sleeve=false;
   }
  }
  // Nonstandard legacy ports may not have a valid inner cross section.
  // In that case preserve the old flat bridge rather than invent a wall.
  if(!sleeve){
   verts.Clear();tris.Clear();var angles=Angles(ea,eb);
   foreach(float angle in angles){if(!Radius(ea,angle,out float ra)||!Radius(eb,angle,out float rb))return null;verts.Add(Point(angle,ra,0,axis));verts.Add(Point(angle,rb,0,axis));}
   for(int i=0;i<angles.Count;i++){int j=(i+1)%angles.Count;AddFlat(2*i,2*j,2*i+1);AddFlat(2*i+1,2*j,2*j+1);}
  }
  if(tris.Count==0)return null;
  var mesh=new Mesh{name=sleeve?"Cave port overlap 25 cm":"Cave port seam"};mesh.SetVertices(verts);mesh.SetTriangles(tris,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
  return mesh;
  void AddInward(int i,int j,int k){
   var n=Vector3.Cross(verts[j]-verts[i],verts[k]-verts[i]);if(n.sqrMagnitude<1e-14f)return;
   var radial=verts[i]+verts[j]+verts[k];radial[axis]=0;
   if(Vector3.Dot(n,radial)>0){int swap=j;j=k;k=swap;}
   tris.Add(i);tris.Add(j);tris.Add(k);
  }
  void AddFlat(int i,int j,int k){if(Vector3.Cross(verts[j]-verts[i],verts[k]-verts[i]).sqrMagnitude<1e-14f)return;tris.Add(i);tris.Add(j);tris.Add(k);tris.Add(k);tris.Add(j);tris.Add(i);}
 }
}
}
