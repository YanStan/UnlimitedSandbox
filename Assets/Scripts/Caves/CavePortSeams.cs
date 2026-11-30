using System.Collections.Generic;
using UnityEngine;
namespace Unlimited.Caves {
// Bridge the actual polygonal port outlines, not an assumed circular outline.
internal sealed class CavePortSeams {
 static readonly Vector3Int[] Axes={Vector3Int.right,Vector3Int.up,new Vector3Int(0,0,1)};
 readonly Dictionary<(Vector3Int,int),GameObject> bridges=new Dictionary<(Vector3Int,int),GameObject>();
 readonly HashSet<(Vector3Int,int)> keep=new HashSet<(Vector3Int,int)>();
 readonly List<(Vector3Int,int)> remove=new List<(Vector3Int,int)>();
 public void Clear(){foreach(var go in bridges.Values) Dispose(go);bridges.Clear();}
 static void Dispose(GameObject go){if(!go)return;var f=go.GetComponent<MeshFilter>();if(f&&f.sharedMesh)Object.Destroy(f.sharedMesh);Object.Destroy(go);}
 public void Refresh(Dictionary<Vector3Int,GameObject> active,List<Bounds> replaced,Material mat,Transform parent){
 keep.Clear();foreach(var pair in active)for(int axis=0;axis<3;axis++){
 if(!pair.Value||!active.TryGetValue(pair.Key+Axes[axis],out var other)||!other)continue;
 var center=(Vector3)pair.Key*50+Vector3.one*25+(Vector3)Axes[axis]*25;
 var size=Vector3.one*10;size[axis]=0.1f;var bounds=new Bounds(center,size);bool blocked=false;foreach(var b in replaced)if(b.Intersects(bounds)){blocked=true;break;}if(blocked)continue;
 var key=(pair.Key,axis);keep.Add(key);if(bridges.ContainsKey(key))continue;
 bridges[key]=Build(pair.Value,other,center,axis,mat,parent);
 }
 remove.Clear();foreach(var pair in bridges)if(!keep.Contains(pair.Key)){Dispose(pair.Value);remove.Add(pair.Key);}foreach(var k in remove)bridges.Remove(k);
 }
 struct Edge {public Vector2 a,b;}
 static List<Edge> Outline(GameObject go,Vector3 center,int axis){
 var result=new List<Edge>();var clip=go.GetComponent<CaveReplacementClip>();var mesh=clip?clip.Source:go.GetComponent<MeshFilter>().sharedMesh;if(!mesh||!mesh.isReadable)return result;
 var v=mesh.vertices;var tri=mesh.triangles;int u=(axis+1)%3,w=(axis+2)%3;
 var points=new Vector3[v.Length];for(int i=0;i<v.Length;i++)points[i]=go.transform.TransformPoint(v[i])-center;
 for(int i=0;i<tri.Length;i+=3)for(int j=0;j<3;j++){
 var a=points[tri[i+j]];var b=points[tri[i+(j+1)%3]];if(Mathf.Abs(a[axis])>0.002f||Mathf.Abs(b[axis])>0.002f)continue;
 var p=new Vector2(a[u],a[w]);var q=new Vector2(b[u],b[w]);if(p.magnitude>5||q.magnitude>5||p.magnitude<1||q.magnitude<1||(p-q).sqrMagnitude<1e-10f)continue;result.Add(new Edge{a=p,b=q});}
 return result;
 }
 static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
 static bool Radius(List<Edge> edges,float angle,out float radius){var d=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));radius=float.PositiveInfinity;foreach(var e in edges){var s=e.b-e.a;float den=Cross(d,s);if(Mathf.Abs(den)<1e-7f)continue;float r=Cross(e.a,s)/den,t=Cross(e.a,d)/den;if(r>0&&t>=-0.0001f&&t<=1.0001f)radius=Mathf.Min(radius,r);}return !float.IsInfinity(radius);}
 static GameObject Build(GameObject a,GameObject b,Vector3 center,int axis,Material mat,Transform parent){
 var ea=Outline(a,center,axis);var eb=Outline(b,center,axis);if(ea.Count<3||eb.Count<3)return null;
 var angles=new List<float>();foreach(var list in new[]{ea,eb})foreach(var e in list){angles.Add(Mathf.Atan2(e.a.y,e.a.x));angles.Add(Mathf.Atan2(e.b.y,e.b.x));}angles.Sort();for(int i=angles.Count-1;i>0;i--)if(angles[i]-angles[i-1]<1e-6f)angles.RemoveAt(i);
 var verts=new List<Vector3>();var tris=new List<int>();int u=(axis+1)%3,w=(axis+2)%3;
 foreach(float angle in angles){if(!Radius(ea,angle,out float ra)||!Radius(eb,angle,out float rb))return null;foreach(float r in new[]{ra,rb}){var p=Vector3.zero;p[u]=Mathf.Cos(angle)*r;p[w]=Mathf.Sin(angle)*r;verts.Add(p);}}
 for(int i=0;i<angles.Count;i++){int j=(i+1)%angles.Count;Add(2*i,2*j,2*i+1);Add(2*i+1,2*j,2*j+1);}
 void Add(int i,int j,int k){if(Vector3.Cross(verts[j]-verts[i],verts[k]-verts[i]).sqrMagnitude<1e-14f)return;tris.Add(i);tris.Add(j);tris.Add(k);tris.Add(k);tris.Add(j);tris.Add(i);}
 if(tris.Count==0)return null;var mesh=new Mesh{name="Cave port seam"};mesh.SetVertices(verts);mesh.SetTriangles(tris,0);mesh.RecalculateNormals();mesh.RecalculateBounds();var go=new GameObject("Cave port seam");go.transform.SetParent(parent,false);go.transform.position=center;go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=mat;go.AddComponent<MeshCollider>().sharedMesh=mesh;return go;
 }
}
}
