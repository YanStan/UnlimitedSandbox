using System.Collections.Generic;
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
 public void Initialize(Mesh source){Source=source;cachedPieces=null;previous.Clear();previousSet.Clear();filter=GetComponent<MeshFilter>();collider=GetComponent<MeshCollider>();renderer=GetComponent<MeshRenderer>();}
 static List<V> Half(List<V> poly,int axis,float plane,bool greater){
 var result=new List<V>(); if(poly.Count==0)return result;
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
 public void Refresh(List<Bounds> boxes){
 using var timing = Unlimited.DigTiming.Measure("caveCheck");
 if(!Source||!filter||!collider)return;
 var relevant=new List<Bounds>(); var cell=new Bounds(transform.TransformPoint(Vector3.one*25),Vector3.one*50);
 foreach(var b in boxes)if(cell.Intersects(b))relevant.Add(b);
 relevant.Sort((a,b)=>{int c=a.min.x.CompareTo(b.min.x);if(c!=0)return c;c=a.min.y.CompareTo(b.min.y);if(c!=0)return c;c=a.min.z.CompareTo(b.min.z);return c!=0?c:a.max.y.CompareTo(b.max.y);});
 var matrix=transform.localToWorldMatrix;
 bool sameTransform=cachedPieces!=null && cachedTransform.Equals(matrix);
 var currentSet=new HashSet<Bounds>(relevant);
 if(sameTransform && previousSet.SetEquals(currentSet))return;
 if(relevant.Count==0){if(generated)Apply(Source);previous.Clear();previousSet.Clear();cachedPieces=null;return;}
 if(!Source.isReadable){Debug.LogWarning("[CaveDensity] clipping skipped: unreadable mesh");return;}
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
 List<List<V>> pieces;
 bool hasNormals;
 if(incremental){pieces=cachedPieces;hasNormals=cachedNormals;}
 else {
 var vertices=Source.vertices;var normals=Source.normals;var uv=Source.uv;
 hasNormals=normals.Length==vertices.Length;
 var world=new Vector3[vertices.Length];for(int i=0;i<world.Length;i++)world[i]=matrix.MultiplyPoint3x4(vertices[i]);
 pieces=new List<List<V>>();
 for(int sub=0;sub<Source.subMeshCount;sub++){
 var tri=Source.GetTriangles(sub);for(int i=0;i<tri.Length;i+=3){var poly=new List<V>(3);for(int j=0;j<3;j++){int k=tri[i+j];poly.Add(new V{p=world[k],n=hasNormals?normals[k]:Vector3.zero,uv=uv.Length==vertices.Length?uv[k]:Vector2.zero});}pieces.Add(poly);}}
 }
 // Unchanged polygons are passed by reference; old cuts are not repeated.
 var next=new List<List<V>>(pieces.Count);
 foreach(var box in cuts){foreach(var piece in pieces)Subtract(piece,box,next);pieces=next;next=new List<List<V>>(pieces.Count);if(pieces.Count==0)break;}
 var pos=new List<Vector3>();var ns=new List<Vector3>();var uvs=new List<Vector2>();var indices=new List<int>();
 var inverse=transform.worldToLocalMatrix;
 foreach(var piece in pieces)for(int j=1;j+1<piece.Count;j++){var a=piece[0];var b=piece[j];var c=piece[j+1];if(Vector3.Cross(b.p-a.p,c.p-a.p).sqrMagnitude<1e-12f)continue;Emit(a);Emit(b);Emit(c);}
 void Emit(V v){indices.Add(pos.Count);pos.Add(inverse.MultiplyPoint3x4(v.p));ns.Add(v.n.normalized);uvs.Add(v.uv);}
 var mesh=new Mesh{name="Cave clipped by Density",indexFormat=IndexFormat.UInt32};mesh.SetVertices(pos);mesh.SetUVs(0,uvs);mesh.SetTriangles(indices,0);if(hasNormals)mesh.SetNormals(ns);else mesh.RecalculateNormals();mesh.RecalculateBounds();Apply(mesh);previous.Clear();previous.AddRange(relevant);previousSet.Clear();previousSet.UnionWith(currentSet);cachedPieces=pieces;cachedTransform=matrix;cachedNormals=hasNormals;
 Debug.Log($"[CaveDensity] clip boxes={relevant.Count}; triangles={indices.Count/3}");
 }
 void Apply(Mesh mesh){using var timing=Unlimited.DigTiming.Measure("caveClipApply");var old=generated;generated=mesh==Source?null:mesh;filter.sharedMesh=mesh;collider.sharedMesh=null;bool visible=mesh.vertexCount>0;renderer.enabled=visible;collider.enabled=visible;if(visible)collider.sharedMesh=mesh;if(old)Destroy(old);}
 void OnDestroy(){if(generated)Destroy(generated);}
}
}
