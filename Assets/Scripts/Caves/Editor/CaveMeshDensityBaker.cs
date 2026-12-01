using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Unlimited.Caves {
// Editor-only fallback for mesh-only modules. Port caps are used for parity,
// never for distance: an open tunnel stays open at a shared module face.
internal static class CaveMeshDensityBaker {
 const int N=51, Count=N*N*N;
 const float Range=3f, Weld=10000f, FaceTolerance=.002f;
 struct Tri {
  public Vector3 a,b,c;
  public Tri(Vector3 a,Vector3 b,Vector3 c){this.a=a;this.b=b;this.c=c;}
 }
 static int Id(int x,int y,int z)=>x+N*(y+N*z);
 static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
 static bool Finite(Vector3 v)=>Finite(v.x)&&Finite(v.y)&&Finite(v.z);
 static int Low(float p)=>Mathf.Clamp(Mathf.FloorToInt(p),0,50);
 static int High(float p)=>Mathf.Clamp(Mathf.CeilToInt(p),0,50);
 static int Face(Vector3 a,Vector3 b) {
  for(int axis=0;axis<3;axis++)for(int side=0;side<2;side++){
   float plane=side*50f;
   if(Mathf.Abs(a[axis]-plane)<=FaceTolerance&&Mathf.Abs(b[axis]-plane)<=FaceTolerance)
    return axis*2+(side==1?0:1); // +X,-X,+Y,-Y,+Z,-Z
  }
  return -1;
 }
 static float DistanceSquared(Vector3 p,Tri t) {
  var ab=t.b-t.a;var ac=t.c-t.a;var ap=p-t.a;
  float d1=Vector3.Dot(ab,ap),d2=Vector3.Dot(ac,ap);
  if(d1<=0&&d2<=0)return ap.sqrMagnitude;
  var bp=p-t.b;float d3=Vector3.Dot(ab,bp),d4=Vector3.Dot(ac,bp);
  if(d3>=0&&d4<=d3)return bp.sqrMagnitude;
  float vc=d1*d4-d3*d2;
  if(vc<=0&&d1>=0&&d3<=0)return (p-(t.a+ab*(d1/(d1-d3)))).sqrMagnitude;
  var cp=p-t.c;float d5=Vector3.Dot(ab,cp),d6=Vector3.Dot(ac,cp);
  if(d6>=0&&d5<=d6)return cp.sqrMagnitude;
  float vb=d5*d2-d1*d6;
  if(vb<=0&&d2>=0&&d6<=0)return (p-(t.a+ac*(d2/(d2-d6)))).sqrMagnitude;
  float va=d3*d6-d5*d4;
  if(va<=0&&(d4-d3)>=0&&(d5-d6)>=0)
   return (p-(t.b+(t.c-t.b)*((d4-d3)/((d4-d3)+(d5-d6))))).sqrMagnitude;
  float sum=va+vb+vc;
  if(sum<=0)return Mathf.Min(ap.sqrMagnitude,Mathf.Min(bp.sqrMagnitude,cp.sqrMagnitude));
  return (p-(t.a+ab*(vb/sum)+ac*(vc/sum))).sqrMagnitude;
 }
 // Each axis projects triangles into scanline bins, then casts one ray per
 // integer pair. Parity is independent of winding and triangle normals.
 static void VoteAxis(List<Tri> tris,int axis,byte[] votes) {
  int u=(axis+1)%3,v=(axis+2)%3;
  var bins=new List<int>[N*N];
  for(int i=0;i<tris.Count;i++){
   var t=tris[i];
   int u0=Low(Mathf.Min(t.a[u],Mathf.Min(t.b[u],t.c[u]))),u1=High(Mathf.Max(t.a[u],Mathf.Max(t.b[u],t.c[u])));
   int v0=Low(Mathf.Min(t.a[v],Mathf.Min(t.b[v],t.c[v]))),v1=High(Mathf.Max(t.a[v],Mathf.Max(t.b[v],t.c[v])));
   for(int j=u0;j<=u1;j++)for(int k=v0;k<=v1;k++){
    int key=j+N*k;if(bins[key]==null)bins[key]=new List<int>();bins[key].Add(i);
   }
  }
  var hits=new List<double>();
  for(int k=0;k<N;k++)for(int j=0;j<N;j++){
   var list=bins[j+N*k];if(list==null)continue;
   double pu=Math.Max(.00031,Math.Min(49.99969,j+.00031));
   double pv=Math.Max(.00073,Math.Min(49.99927,k+.00073));
   hits.Clear();
   foreach(int i in list){
    var t=tris[i];var e=t.b-t.a;var f=t.c-t.a;
    double det=(double)e[u]*f[v]-(double)e[v]*f[u];if(Math.Abs(det)<1e-12)continue;
    double du=pu-t.a[u],dv=pv-t.a[v];
    double s=(du*f[v]-dv*f[u])/det,w=(e[u]*dv-e[v]*du)/det;
    if(s<0||w<0||s+w>1)continue;
    hits.Add(t.a[axis]+s*e[axis]+w*f[axis]);
   }
   hits.Sort();int n=0;
   for(int i=0;i<hits.Count;i++)if(n==0||hits[i]-hits[n-1]>1e-6){hits[n++]=hits[i];}
   int p=n-1;
   for(int r=50;r>=0;r--){
    double q=Math.Max(.0005,Math.Min(49.9995,r+.0005));
    while(p>=0&&hits[p]>q)p--;
    if(((n-1-p)&1)==0)continue;
    var coord=new Vector3Int();coord[axis]=r;coord[u]=j;coord[v]=k;
    votes[Id(coord.x,coord.y,coord.z)]++;
   }
  }
 }
 [MenuItem("Unlimited/Caves/Test mesh-only density baker")]
 static void SelfTest(){
  // 6x6m straight open tunnel running from x=0 to x=50.
  var mesh=new Mesh{name="Mesh-only density test"};
  try{
   mesh.vertices=new[]{new Vector3(0,22,22),new Vector3(0,28,22),new Vector3(0,28,28),new Vector3(0,22,28),new Vector3(50,22,22),new Vector3(50,28,22),new Vector3(50,28,28),new Vector3(50,22,28)};
   mesh.triangles=new[]{0,1,5,0,5,4,1,2,6,1,6,5,2,3,7,2,7,6,3,0,4,3,4,7};
   var b=Bake(mesh,3,out int air);
   int Read(int x,int y,int z){int i=2*Id(x,y,z);return unchecked((short)(b[i]|(b[i+1]<<8)));}
   if(air!=51*5*5||Read(0,25,25)!=-768||Read(50,25,25)!=-768||Read(25,25,25)!=-768||Read(25,22,25)!=0||Read(25,21,25)!=256||Read(25,23,25)!=-256)
    throw new Exception("Open tunnel density or sign mismatch; air="+air);
   Debug.Log("[CaveDensity] MESH SELF TEST PASS: open faces, rock/air sign and 1m wall distances");
  }catch(Exception e){Debug.LogError("[CaveDensity] MESH SELF TEST FAILED: "+e);}
  finally{EditorUtility.ClearProgressBar();UnityEngine.Object.DestroyImmediate(mesh);}
 }
 internal static byte[] Bake(Mesh mesh,int expectedMask,out int air) {
  air=0;
  if(!mesh||!mesh.isReadable)throw new Exception("Mesh-only source is not readable: "+(mesh?mesh.name:"null"));
  var vertices=mesh.vertices;var ids=new int[vertices.Length];
  var welded=new Dictionary<Vector3Int,int>();
  for(int i=0;i<vertices.Length;i++){
   var p=vertices[i];if(!Finite(p)||p.x<-.01f||p.y<-.01f||p.z<-.01f||p.x>50.01f||p.y>50.01f||p.z>50.01f)
    throw new Exception("Mesh-only vertices outside 0..50m module: "+p);
   var key=Vector3Int.RoundToInt(p*Weld);
   if(!welded.TryGetValue(key,out int id)){id=i;welded.Add(key,id);}ids[i]=id;
  }
  var walls=new List<Tri>();var edges=new Dictionary<ulong,int>();
  void Edge(int a,int b){uint lo=(uint)Mathf.Min(a,b),hi=(uint)Mathf.Max(a,b);ulong key=((ulong)lo<<32)|hi;edges.TryGetValue(key,out int count);edges[key]=count+1;}
  for(int s=0;s<mesh.subMeshCount;s++){
   if(mesh.GetTopology(s)!=MeshTopology.Triangles)throw new Exception("Mesh-only source must contain triangles");
   var indices=mesh.GetTriangles(s);
   for(int i=0;i+2<indices.Length;i+=3){
    int a=ids[indices[i]],b=ids[indices[i+1]],c=ids[indices[i+2]];
    if(a==b||a==c||b==c)continue;
    var t=new Tri(vertices[a],vertices[b],vertices[c]);
    if(Vector3.Cross(t.b-t.a,t.c-t.a).sqrMagnitude<1e-16f)continue;
    walls.Add(t);Edge(a,b);Edge(b,c);Edge(c,a);
   }
  }
  if(walls.Count==0)throw new Exception("Empty mesh-only source");
  var closed=new List<Tri>(walls);int detectedMask=0,openEdges=0,nonManifold=0;
  var degree=new Dictionary<int,int>();
  foreach(var e in edges){
   if(e.Value>2){nonManifold++;continue;}
   if(e.Value!=1)continue;
   int a=(int)(e.Key>>32),b=(int)(e.Key&0xffffffffUL);
   int face=Face(vertices[a],vertices[b]);
   if(face<0){openEdges++;continue;}
   detectedMask|=1<<face;
   degree.TryGetValue(a,out int da);degree[a]=da+1;degree.TryGetValue(b,out int db);degree[b]=db+1;
   var center=Vector3.one*25;center[face/2]=(face%2==0)?50:0;
   closed.Add(new Tri(vertices[a],vertices[b],center));
  }
  int badRim=0;foreach(var d in degree)if(d.Value!=2)badRim++;
  if(openEdges!=0||nonManifold!=0||badRim!=0|| (expectedMask>=0&&detectedMask!=(expectedMask&63)))
   throw new Exception($"Unsafe mesh-only topology: non-port edges={openEdges}, non-manifold={nonManifold}, broken rim vertices={badRim}, detected ports={detectedMask}, expected={expectedMask}. Original geometry must be inspected.");
  var dist=new float[Count];for(int i=0;i<Count;i++)dist[i]=Range*Range;
  for(int i=0;i<walls.Count;i++){
   if((i&4095)==0&&EditorUtility.DisplayCancelableProgressBar("Bake mesh-only cave density",$"{mesh.name}: wall distances {i}/{walls.Count}",.65f*i/walls.Count))throw new OperationCanceledException();
   var t=walls[i];var lo=Vector3.Min(t.a,Vector3.Min(t.b,t.c))-Vector3.one*Range;var hi=Vector3.Max(t.a,Vector3.Max(t.b,t.c))+Vector3.one*Range;
   for(int z=Low(lo.z);z<=High(hi.z);z++)for(int y=Low(lo.y);y<=High(hi.y);y++)for(int x=Low(lo.x);x<=High(hi.x);x++){
    int id=Id(x,y,z);float d=DistanceSquared(new Vector3(x,y,z),t);if(d<dist[id])dist[id]=d;
   }
  }
  var votes=new byte[Count];
  for(int axis=0;axis<3;axis++){
   if(EditorUtility.DisplayCancelableProgressBar("Bake mesh-only cave density",$"{mesh.name}: classify axis {axis+1}/3",.65f+.1f*axis))throw new OperationCanceledException();
   VoteAxis(closed,axis,votes);
  }
  var bytes=new byte[Count*2];int rock=0,uncertain=0;Vector3Int firstUncertain=default;
  for(int i=0;i<Count;i++){
   float d=Mathf.Sqrt(dist[i]);
   if(votes[i]!=0&&votes[i]!=3&&d>.02f){if(uncertain++==0)firstUncertain=new Vector3Int(i%N,(i/N)%N,i/(N*N));}
   int value=Mathf.RoundToInt(d*256f);if(votes[i]>=2)value=-value;
   if(value<0)air++;else if(value>0)rock++;
   bytes[2*i]=(byte)(value&255);bytes[2*i+1]=(byte)((value>>8)&255);
  }
  if(uncertain!=0)throw new Exception($"Mesh-only density ambiguous at {uncertain} samples away from walls; first={firstUncertain}. Old data kept.");
  if(air==0||rock==0)throw new Exception("Mesh-only bake has no air or rock");
  Debug.Log($"[CaveDensity] MESH BAKE PASS: {mesh.name}; triangles={walls.Count}; ports={detectedMask}; air={air}; rock={rock}");
  return bytes;
 }
}
}
