using UnityEngine;
using Unlimited.DensityTest;
namespace Unlimited.HybridWorld {
    internal static class BrushPreview {
        static readonly int Center=Shader.PropertyToID("_UnlimitedBrushCenter"), Params=Shader.PropertyToID("_UnlimitedBrushParams");
        static GameObject volume;
        static Mesh mesh;
        static Material material;
        static float lastRound=-1;
        static bool lastBox;
        internal static void Hide() { Shader.SetGlobalVector(Center,Vector4.zero); if(volume) volume.SetActive(false); }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() { Hide(); volume=null; mesh=null; material=null; lastRound=-1; }
        internal static void Show(Vector3 p,DensityBrushShape shape,Vector2 size) {
            bool box=shape==DensityBrushShape.SmoothCube || shape==DensityBrushShape.SharpCube;
            if(shape==DensityBrushShape.Hemisphere) p.y+=size.x*0.5f;
            float rounding=box && shape==DensityBrushShape.SmoothCube ? size.y : 0f;
            Shader.SetGlobalVector(Center,new Vector4(p.x,p.y,p.z,1));
            Shader.SetGlobalVector(Params,new Vector4(size.x,rounding,box?1:0,0));
            if(!volume) {
                var shader=Resources.Load<Shader>("UnlimitedBrushVolume"); if(!shader) return;
                volume=new GameObject("Brush Preview Volume");
                material=new Material(shader); mesh=new Mesh { name="Brush Preview Mesh" };
                volume.AddComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=volume.AddComponent<MeshRenderer>(); renderer.sharedMaterial=material;
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off; renderer.receiveShadows=false;
                volume.AddComponent<BrushPreviewCleanup>().Init(mesh,material);
                lastRound=-1;
            }
            float ratio=box?rounding/size.x:1f;
            if(lastBox!=box || !Mathf.Approximately(lastRound,ratio)) { Rebuild(box,ratio); lastBox=box; lastRound=ratio; }
            volume.transform.SetPositionAndRotation(p,Quaternion.identity); volume.transform.localScale=Vector3.one*size.x; volume.SetActive(true);
        }
        static void Rebuild(bool box,float rounding) {
            const int n=16; var vertices=new System.Collections.Generic.List<Vector3>(); var indices=new System.Collections.Generic.List<int>();
            Vector3[] normals={Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back};
            foreach(var normal in normals) {
                Vector3 u=Vector3.Cross(Mathf.Abs(normal.y)>0.5f?Vector3.forward:Vector3.up,normal).normalized;
                Vector3 v=Vector3.Cross(normal,u); int start=vertices.Count;
                for(int y=0;y<=n;y++) for(int x=0;x<=n;x++) {
                    Vector3 q=normal+u*(2f*x/n-1)+v*(2f*y/n-1);
                    if(!box) q=q.normalized;
                    else if(rounding>0) { float a=1-rounding; Vector3 c=new Vector3(Mathf.Clamp(q.x,-a,a),Mathf.Clamp(q.y,-a,a),Mathf.Clamp(q.z,-a,a)); q=c+(q-c).normalized*rounding; }
                    vertices.Add(q);
                }
                for(int y=0;y<n;y++) for(int x=0;x<n;x++) { int a=start+y*(n+1)+x,b=a+1,c=a+n+1,d=c+1; indices.Add(a);indices.Add(b);indices.Add(c);indices.Add(b);indices.Add(d);indices.Add(c); }
            }
            mesh.Clear(); mesh.SetVertices(vertices); mesh.SetTriangles(indices,0); mesh.RecalculateBounds();
        }
    }
}
