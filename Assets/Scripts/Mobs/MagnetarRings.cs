using UnityEngine;
namespace Unlimited.Mobs {
[DefaultExecutionOrder(100)]
public sealed class MagnetarRings : MonoBehaviour {
Mesh mesh; Renderer[] bodyRenderers; Vector3 speed; Vector3 angles;
public static void Attach(Transform pivot,Transform model,Material material){
var rs=model.GetComponentsInChildren<Renderer>(true); if(rs.Length==0 || !material)return;
var b=rs[0].bounds; foreach(var r in rs)b.Encapsulate(r.bounds);
float scale=Mathf.Abs(pivot.lossyScale.x); if(scale<.00001f)return;
for(int k=0;k<2;k++){
var go=new GameObject("Magnetar Pyramid Ring "+k);go.transform.SetParent(pivot,false);go.transform.position=b.center;
var c=go.AddComponent<MagnetarRings>();c.bodyRenderers=rs;c.speed=k==0?new Vector3(23,47,31):new Vector3(-37,19,-29);c.angles=k==0?Vector3.zero:new Vector3(65,0,25);
float radius=(Mathf.Max(b.size.x,b.size.z)*.5f+1.30f+k*1.10f)/scale;float h=.76f/scale;float w=.40f/scale;
var vertices=new System.Collections.Generic.List<Vector3>();var uv=new System.Collections.Generic.List<Vector2>();var tris=new System.Collections.Generic.List<int>();
for(int i=0;i<8;i++){float a=i*Mathf.PI/4;var rot=Quaternion.Euler(0,-a*Mathf.Rad2Deg,0);var center=new Vector3(Mathf.Cos(a)*radius,0,Mathf.Sin(a)*radius);Vector3[] v={new Vector3(-w,0,-w),new Vector3(w,0,-w),new Vector3(w,0,w),new Vector3(-w,0,w),new Vector3(0,h,0)};int[] faces={0,4,1,1,4,2,2,4,3,3,4,0,0,1,2,0,2,3};for(int f=0;f<faces.Length;f++){tris.Add(vertices.Count);vertices.Add(center+rot*v[faces[f]]);uv.Add(f%3==0?Vector2.zero:f%3==1?new Vector2(.5f,1):Vector2.right);}}
c.mesh=new Mesh{name="Eight pyramids"};c.mesh.SetVertices(vertices);c.mesh.SetUVs(0,uv);c.mesh.SetTriangles(tris,0);c.mesh.RecalculateNormals();c.mesh.RecalculateBounds();go.AddComponent<MeshFilter>().sharedMesh=c.mesh;go.AddComponent<MeshRenderer>().sharedMaterial=material;
}}
void LateUpdate(){using var profile1195=Unlimited.DigTiming.Measure("1195.magnetarRingsLate");if(bodyRenderers!=null && bodyRenderers.Length>0 && bodyRenderers[0]){var bounds=bodyRenderers[0].bounds;foreach(var renderer in bodyRenderers)if(renderer)bounds.Encapsulate(renderer.bounds);transform.position=bounds.center;}angles+=speed*Time.deltaTime;transform.localRotation=Quaternion.Euler(angles);}void OnDestroy(){if(mesh)Destroy(mesh);}
}}
