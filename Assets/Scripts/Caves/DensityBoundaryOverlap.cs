using System.Collections.Generic;
using UnityEngine;
namespace Unlimited.Caves {
// Non-coplanar seam skirts: extend only open mesh edges near a section face.
// Do not duplicate the original surface or change density samples.
internal static class DensityBoundaryOverlap {
 internal const float Width=.5f;
 struct Edge { public int a,b,count; public Vector3 normal; }
 internal static void Apply(Mesh mesh,Vector3 min,Vector3 max) {
  if(!mesh)return;
  var vertices=new List<Vector3>(mesh.vertices);var triangles=new List<int>(mesh.triangles);
  var edges=new Dictionary<(int,int),Edge>();
  void Add(int a,int b,Vector3 n){var key=(Mathf.Min(a,b),Mathf.Max(a,b));if(edges.TryGetValue(key,out var e)){e.count++;edges[key]=e;}else edges.Add(key,new Edge{a=a,b=b,count=1,normal=n});}
  for(int i=0;i<triangles.Count;i+=3){int a=triangles[i],b=triangles[i+1],c=triangles[i+2];var n=Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]).normalized;Add(a,b,n);Add(b,c,n);Add(c,a,n);}
  foreach(var e in edges.Values){if(e.count!=1||e.normal.sqrMagnitude<.5f)continue;var a=vertices[e.a];var b=vertices[e.b];if((a-b).sqrMagnitude<1e-10f)continue;
   int axis=-1;float sign=0,best=1.05f;
   for(int k=0;k<3;k++)for(int side=0;side<2;side++){float plane=side==0?min[k]:max[k];float d=Mathf.Max(Mathf.Abs(a[k]-plane),Mathf.Abs(b[k]-plane));if(d>best||Mathf.Abs(e.normal[k])>.85f)continue;axis=k;sign=side==0?-1:1;best=d;}
   if(axis<0)continue;var outward=Vector3.zero;outward[axis]=sign;
   var tangent=outward-e.normal*Vector3.Dot(outward,e.normal);if(tangent.sqrMagnitude<.01f)continue;
   var delta=tangent*(Width/Mathf.Abs(tangent[axis]))-e.normal*.06f;
   int j=vertices.Count;vertices.Add(a+delta);vertices.Add(b+delta);
   triangles.Add(e.b);triangles.Add(e.a);triangles.Add(j);triangles.Add(e.b);triangles.Add(j);triangles.Add(j+1);
  }
  if(vertices.Count==mesh.vertexCount)return;
  mesh.Clear();mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;mesh.SetVertices(vertices);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
 }
}
}
