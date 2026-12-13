using UnityEngine;

namespace Unlimited.Mobs
{
    // One small procedural mesh per ignited mob, no physics or particles.
    // Four crossed vertical flame ribbons are visible from any direction.
    [DisallowMultipleComponent]
    public sealed class CaveMobFire : MonoBehaviour
    {
        GameObject effect;
        Mesh mesh;
        Material material;

        internal void SetBurning(bool burning, CharacterController body)
        {
            if(burning && !effect)Create(body);
            if(effect)effect.SetActive(burning);
        }

        void Create(CharacterController body)
        {
            var shader=Resources.Load<Shader>("UnlimitedCaveMobFire");
            if(!shader || !shader.isSupported)return;
            float radius=Mathf.Max(.2f,body.radius);
            float height=Mathf.Max(.5f,body.height);
            effect=new GameObject("Cave mob flames");
            effect.transform.SetParent(transform,false);
            effect.transform.localPosition=body.center-Vector3.up*(height*.5f+.07f);
            const int planes=4;
            var vertices=new Vector3[planes*4];
            var uv=new Vector2[vertices.Length];
            var triangles=new int[planes*6];
            for(int i=0;i<planes;i++)
            {
                var rotation=Quaternion.Euler(0f,i*45f,0f);
                float w=radius*1.6f;
                float h=height*1.20f;
                Vector3 offset=rotation*(Vector3.forward*radius*.24f);
                int v=i*4,t=i*6;
                vertices[v]=offset+rotation*new Vector3(-w,0,0);
                vertices[v+1]=offset+rotation*new Vector3(w,0,0);
                vertices[v+2]=offset+rotation*new Vector3(-w,h,0);
                vertices[v+3]=offset+rotation*new Vector3(w,h,0);
                uv[v]=new Vector2(0,0);uv[v+1]=new Vector2(1,0);
                uv[v+2]=new Vector2(0,1);uv[v+3]=new Vector2(1,1);
                triangles[t]=v;triangles[t+1]=v+2;triangles[t+2]=v+1;
                triangles[t+3]=v+1;triangles[t+4]=v+2;triangles[t+5]=v+3;
            }
            mesh=new Mesh{name="Cave mob flame ribbons"};
            mesh.vertices=vertices;mesh.uv=uv;mesh.triangles=triangles;mesh.RecalculateBounds();
            effect.AddComponent<MeshFilter>().sharedMesh=mesh;
            material=new Material(shader){name="Cave mob fire"};
            material.SetFloat("_Phase",Random.value*21f);
            var renderer=effect.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows=false;
        }

        void OnDestroy()
        {
            if(effect)Destroy(effect);
            if(mesh)Destroy(mesh);
            if(material)Destroy(material);
        }
    }
}
