using UnityEngine;

namespace Unlimited.Mobs
{
    // This data is not a texture. It is generated from the already loaded
    // mesh at runtime and follows the skinned vertices through the animation.
    public sealed class NativeMobProceduralCoordinates : MonoBehaviour
    {
        readonly System.Collections.Generic.List<Mesh> owned = new System.Collections.Generic.List<Mesh>();
        internal static void Prepare(GameObject model)
        {
            var storage=model.AddComponent<NativeMobProceduralCoordinates>();
            var skins=model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            SkinnedMeshRenderer body=null;
            foreach(var r in skins)
                if(r.sharedMesh && r.sharedMesh.isReadable && (!body || r.sharedMesh.vertexCount>body.sharedMesh.vertexCount))body=r;
            if(!body)return;
            Matrix4x4 rootInverse=model.transform.worldToLocalMatrix;
            var bodyMatrix=rootInverse*body.transform.localToWorldMatrix;
            var bodyPoints=body.sharedMesh.vertices;
            Vector3 lo=new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
            Vector3 hi=-lo;
            foreach(var v in bodyPoints){var q=bodyMatrix.MultiplyPoint3x4(v);lo=Vector3.Min(lo,q);hi=Vector3.Max(hi,q);}
            float size=Mathf.Max(hi.y-lo.y,.00001f);
            Vector3 origin=new Vector3((lo.x+hi.x)*.5f,lo.y,(lo.z+hi.z)*.5f);
            Mesh Make(Mesh input,Transform tr)
            {
                if(!input || !input.isReadable)return input;
                var mesh=Instantiate(input);mesh.name=input.name+" (runtime 3D surface)";
                storage.owned.Add(mesh);
                var m=rootInverse*tr.localToWorldMatrix;
                var data=new System.Collections.Generic.List<Vector4>(mesh.vertexCount);
                foreach(var v in input.vertices)
                {
                    Vector3 q=(m.MultiplyPoint3x4(v)-origin)/size;
                    data.Add(new Vector4(q.x,q.y,q.z,1f));
                }
                mesh.SetUVs(2,data);
                return mesh;
            }
            foreach(var r in skins)r.sharedMesh=Make(r.sharedMesh,r.transform);
            foreach(var r in model.GetComponentsInChildren<MeshFilter>(true))r.sharedMesh=Make(r.sharedMesh,r.transform);
        }
        void OnDestroy(){foreach(var m in owned)if(m)Destroy(m);}
    }
}
