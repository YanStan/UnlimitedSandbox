using UnityEngine;
using System.Collections.Generic;
namespace Unlimited.Caves {
// Diagnostic classifier for inward-facing cave walls, including open ports.
internal sealed class CaveDensitySampler {
 readonly Vector3[] vertices;
 readonly int[] triangles;
 readonly List<int>[][] bins = new List<int>[3][];
 const int Size=50;
 public CaveDensitySampler(Mesh mesh) {
  var verts=new List<Vector3>(mesh.vertices);
  var indices=new List<int>(mesh.triangles);
  // Weld coincident positions for boundary detection only.
  var ids=new Dictionary<Vector3Int,int>(); var canonical=new int[verts.Count];
  for(int i=0;i<verts.Count;i++) { var key=Vector3Int.RoundToInt(verts[i]*10000f); if(!ids.TryGetValue(key,out int id)){id=i;ids.Add(key,id);} canonical[i]=id; }
  var edges=new Dictionary<ulong,int>();
  void Edge(int a,int b){a=canonical[a];b=canonical[b];if(a==b)return;uint lo=(uint)Mathf.Min(a,b),hi=(uint)Mathf.Max(a,b);ulong key=((ulong)lo<<32)|hi;edges.TryGetValue(key,out int count);edges[key]=count+1;}
  for(int i=0;i<indices.Count;i+=3){Edge(indices[i],indices[i+1]);Edge(indices[i+1],indices[i+2]);Edge(indices[i+2],indices[i]);}
  int[] centers={-1,-1,-1,-1,-1,-1}; int uncapped=0;
  foreach(var pair in edges){if(pair.Value!=1)continue;int a=(int)(pair.Key>>32),b=(int)(pair.Key&0xffffffffUL);int face=-1;
   for(int axis=0;axis<3;axis++)for(int side=0;side<2;side++){float plane=side*50f;if(Mathf.Abs(verts[a][axis]-plane)<0.002f&&Mathf.Abs(verts[b][axis]-plane)<0.002f)face=axis*2+side;}
   if(face<0){uncapped++;continue;} if(centers[face]<0){var center=Vector3.one*25;center[face/2]=(face%2)*50;centers[face]=verts.Count;verts.Add(center);}
   indices.Add(a);indices.Add(b);indices.Add(centers[face]);
  }
  if(uncapped>0)Debug.LogWarning($"[CaveDensity] {mesh.name}: {uncapped} non-port boundary edges");
  vertices=verts.ToArray(); triangles=indices.ToArray();
  for(int axis=0;axis<3;axis++) {
   bins[axis]=new List<int>[Size*Size]; int u=(axis+1)%3,v=(axis+2)%3;
   for(int i=0;i<triangles.Length;i+=3) {
    var a=vertices[triangles[i]];var b=vertices[triangles[i+1]];var c=vertices[triangles[i+2]];
    int u0=Bin(Mathf.Min(a[u],b[u],c[u])),u1=Bin(Mathf.Max(a[u],b[u],c[u]));
    int v0=Bin(Mathf.Min(a[v],b[v],c[v])),v1=Bin(Mathf.Max(a[v],b[v],c[v]));
    for(int j=u0;j<=u1;j++)for(int k=v0;k<=v1;k++) {
     int index=j*Size+k; if(bins[axis][index]==null)bins[axis][index]=new List<int>(); bins[axis][index].Add(i);
    }
   }
  }
 }
 static int Bin(float p){return Mathf.Clamp(Mathf.FloorToInt(p),0,Size-1);}
 // Parity of crossings from the sample to outside the closed diagnostic mesh.
 int Vote(Vector3 p,int axis) {
  int u=(axis+1)%3,v=(axis+2)%3;
  p[u]=Mathf.Clamp(p[u]+0.00017f,0.00001f,49.99999f);
  p[v]=Mathf.Clamp(p[v]+0.00031f,0.00001f,49.99999f);
  var list=bins[axis][Bin(p[u])*Size+Bin(p[v])];if(list==null)return 1;
  hits.Clear();
  foreach(int i in list) {
   var a=vertices[triangles[i]];var e=vertices[triangles[i+1]]-a;var f=vertices[triangles[i+2]]-a;
   float n=e[u]*f[v]-e[v]*f[u];if(Mathf.Abs(n)<1e-8f)continue;
   float du=p[u]-a[u],dv=p[v]-a[v];float s=(du*f[v]-dv*f[u])/n,t=(e[u]*dv-e[v]*du)/n;
   if(s<0||t<0||s+t>1)continue;
   float d=a[axis]+s*e[axis]+t*f[axis]-p[axis];
   if(Mathf.Abs(d)<0.00001f)return 3;
   if(d>0)hits.Add(d);
  }
  hits.Sort();int count=0;float last=float.NegativeInfinity;
  foreach(float d in hits){if(d-last>0.00001f){count++;last=d;}}
  return (count&1)==1?2:1;
 }
 readonly List<float> hits=new List<float>();
 public bool TrySample(Vector3 p,out bool air) {
  air=false;for(int i=0;i<3;i++){if(p[i]<-0.001f||p[i]>50.001f)return false;p[i]=Mathf.Clamp(p[i],0,50);}
  // Sample just inside the module at shared faces, not on the artificial cap.
  for(int i=0;i<3;i++)p[i]=Mathf.Clamp(p[i],0.0005f,49.9995f);
  int a=0,r=0,wall=0;
  for(int i=0;i<3;i++){int vote=Vote(p,i);if(vote==2)a++;else if(vote==1)r++;else if(vote==3)wall++;}
  if(a>0&&r>0)return false;
  // Require at least one non-ambiguous axis.
  if(a==0&&r==0)return false;
  air=a>0;return true;
 }
}
}
