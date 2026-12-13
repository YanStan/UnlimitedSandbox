using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Unlimited.Items
{
    // One static body and one moving lid per section; group adjacency changes
    // the variant, not the storage or collider. No per-board GameObjects.
    public sealed class ChestVisual : MonoBehaviour
    {
        ChestGeometry geometry;
        MeshFilter body,lid;
        Transform hinge;
        float angle,target;
        int variant=-1;
        internal void Initialize(ChestGeometry source,bool left,bool right)
        {
            geometry=source;
            body=gameObject.AddComponent<MeshFilter>();
            gameObject.AddComponent<MeshRenderer>().sharedMaterials=source.Materials;
            var top=new GameObject("Hinged lid");
            hinge=top.transform;hinge.SetParent(transform,false);
            hinge.localPosition=new Vector3(0,.105f,-.425f);
            lid=top.AddComponent<MeshFilter>();
            top.AddComponent<MeshRenderer>().sharedMaterials=source.Materials;
            SetJoined(left,right);
            enabled=false;
        }
        internal void SetJoined(bool left,bool right)
        {
            int next=(left?1:0)|(right?2:0);
            if(variant==next)return;
            variant=next;
            geometry.Get(next,out Mesh bottom,out Mesh top);
            body.sharedMesh=bottom;lid.sharedMesh=top;
        }
        internal void SetOpen(bool open)
        {
            target=open?-96f:0f;
            if(Mathf.Abs(angle-target)>.01f)enabled=true;
        }
        void Update()
        {
            angle=Mathf.MoveTowards(angle,target,Time.unscaledDeltaTime*300f);
            hinge.localRotation=Quaternion.Euler(angle,0,0);
            if(angle==target)enabled=false;
        }
    }

    internal sealed class ChestGeometry : IDisposable
    {
        // Original Unlimited dark oak / banded iron storage coffer.
        readonly Mesh[] bases=new Mesh[4], lids=new Mesh[4];
        internal Material[] Materials {get;}
        internal ChestGeometry()
        {
            var lit=Shader.Find("Universal Render Pipeline/Lit");
            if(!lit)throw new InvalidOperationException("No URP Lit shader for chest");
            var wood=Resources.Load<Texture2D>("UnlimitedBuildTextures/Planks");
            Materials=new[]{
                Mat(lit,"Oiled oak",new Color(.62f,.39f,.22f),wood,0,.25f),
                Mat(lit,"Dark oak framing",new Color(.38f,.24f,.13f),wood,0,.21f),
                Mat(lit,"Forged iron straps",new Color(.19f,.20f,.21f),null,.72f,.29f),
                Mat(lit,"Worn bronze hardware",new Color(.61f,.43f,.22f),null,.75f,.38f),
                Mat(lit,"Dark interior",new Color(.22f,.14f,.08f),wood,0,.14f)
            };
        }
        static Material Mat(Shader shader,string name,Color tint,Texture2D wood,float metallic,float smoothness)
        {
            var m=new Material(shader){name="Chest / "+name};
            // Reuse the existing low-value procedural planks. The project
            // already brightens that atlas for placed boards.
            if(wood){
                m.SetTexture("_BaseMap",wood);
                float boost=QualitySettings.activeColorSpace==ColorSpace.Linear?9.5f:2.8f;
                tint=new Color(tint.r*boost,tint.g*boost,tint.b*boost,1);
            }
            m.SetColor("_BaseColor",tint);m.SetFloat("_Metallic",metallic);m.SetFloat("_Smoothness",smoothness);
            return m;
        }
        internal ChestVisual Add(GameObject root,bool left,bool right)
        {
            var visual=root.AddComponent<ChestVisual>();visual.Initialize(this,left,right);return visual;
        }
        internal void Get(int variant,out Mesh body,out Mesh lid)
        {
            if(!bases[variant])Build(variant);
            body=bases[variant];lid=lids[variant];
        }
        void Build(int variant)
        {
            bool left=(variant&1)!=0,right=(variant&2)!=0;
            float lo=left?-.5f:-.455f,hi=right?.5f:.455f;
            var b=new Builder();var t=new Builder();
            // A hollow interior, real wooden floor and front/back walls.
            b.Box(lo,hi,-.476f,-.390f,-.435f,.435f,1);
            b.Box(lo,hi,-.390f,-.355f,-.36f,.36f,4);
            b.Box(lo,hi,-.39f,.102f,.36f,.435f,0);
            b.Box(lo,hi,-.39f,.102f,-.435f,-.36f,0);
            if(!left)b.Box(lo,lo+.075f,-.390f,.102f,-.36f,.36f,0);
            if(!right)b.Box(hi-.075f,hi,-.390f,.102f,-.36f,.36f,0);
            // Wooden rails and recessed panels continue through joined faces.
            foreach(float z in new[]{-.446f,.435f}){
                b.Box(lo,hi,-.474f,-.405f,z,z+.011f,1);
                b.Box(lo,hi,.036f,.102f,z,z+.011f,1);
                b.Box(lo,hi,-.238f,-.225f,z,z+.008f,1);
            }
            // Only the OUTER edges receive corner framing/iron straps.
            if(!left)Corner(b,lo,lo+.083f);
            if(!right)Corner(b,hi-.083f,hi);
            // Bottom of lid is at the hinge pivot (y=.105, z=-.425).
            // Adjacent lids leave only a tiny seam and rise together.
            float lx=left?lo+.003f:lo-.008f,rx=right?hi-.003f:hi+.008f;
            t.Box(lx,rx,.000f,.123f,-.012f,.867f,0);
            t.Box(lx,rx,.123f,.151f,.018f,.838f,1);
            t.Box(lx,rx,.000f,.034f,.847f,.887f,1);
            // Wrought bands at ends and across broad lid. Not a cube painted
            // with another game's texture: all framing is actual geometry.
            if(!left)LidBand(t,lx+.028f);
            if(!right)LidBand(t,rx-.028f);
            LidBand(t,(lx+rx)*.5f);
            // Distinct two small bronze hasps per section. The lower keep
            // stays on the chest, the upper hinged tongue moves with the lid.
            foreach(float x in new[]{-.19f,.19f}){
                b.Box(x-.046f,x+.046f,-.064f,.027f,.438f,.459f,2);
                b.Box(x-.029f,x+.029f,-.035f,.014f,.459f,.477f,3);
                t.Box(x-.025f,x+.025f,-.035f,.073f,.866f,.895f,3);
                // Visible dark groove in the raised hasp.
                b.Box(x-.008f,x+.008f,-.026f,-.004f,.475f,.48f,2);
                b.Box(x-.023f,x+.023f,-.075f,-.045f,-.461f,-.435f,2);
            }
            bases[variant]=b.Mesh("Unlimited chest body "+variant);
            lids[variant]=t.Mesh("Unlimited chest lid "+variant);
        }
        static void Corner(Builder b,float x0,float x1)
        {
            foreach(float z in new[]{-.456f,.436f}){
                b.Box(x0,x1,-.468f,.102f,z,z+.020f,2);
                foreach(float y in new[]{-.414f,.036f})
                    b.Box((x0+x1)*.5f-.012f,(x0+x1)*.5f+.012f,y-.014f,y+.014f,
                        z<0?z-.007f:z+.02f,z<0?z:z+.027f,3);
            }
        }
        static void LidBand(Builder t,float x)
        {
            t.Box(x-.025f,x+.025f,.149f,.169f,.005f,.854f,2);
            t.Box(x-.025f,x+.025f,.027f,.151f,.856f,.879f,2);
        }
        sealed class Builder
        {
            readonly List<Vector3> vertices=new List<Vector3>();
            readonly List<Vector2> uvs=new List<Vector2>();
            readonly List<int>[] tris={new List<int>(),new List<int>(),new List<int>(),new List<int>(),new List<int>()};
            void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,int mat)
            {
                int i=vertices.Count;vertices.Add(a);vertices.Add(b);vertices.Add(c);vertices.Add(d);
                float u=Vector3.Distance(a,b),v=Vector3.Distance(a,d);
                uvs.Add(Vector2.zero);uvs.Add(new Vector2(u,0));uvs.Add(new Vector2(u,v));uvs.Add(new Vector2(0,v));
                tris[mat].Add(i);tris[mat].Add(i+1);tris[mat].Add(i+2);
                tris[mat].Add(i);tris[mat].Add(i+2);tris[mat].Add(i+3);
            }
            public void Box(float x0,float x1,float y0,float y1,float z0,float z1,int mat)
            {
                var a=new Vector3(x0,y0,z0);var b=new Vector3(x1,y0,z0);
                var c=new Vector3(x1,y1,z0);var d=new Vector3(x0,y1,z0);
                var e=new Vector3(x0,y0,z1);var f=new Vector3(x1,y0,z1);
                var g=new Vector3(x1,y1,z1);var h=new Vector3(x0,y1,z1);
                Face(e,f,g,h,mat);Face(b,a,d,c,mat);
                Face(a,e,h,d,mat);Face(f,b,c,g,mat);
                Face(d,h,g,c,mat);Face(a,b,f,e,mat);
            }
            public Mesh Mesh(string name)
            {
                var mesh=new Mesh{name=name};
                mesh.SetVertices(vertices);mesh.SetUVs(0,uvs);mesh.subMeshCount=tris.Length;
                for(int i=0;i<tris.Length;i++)mesh.SetTriangles(tris[i],i);
                mesh.RecalculateNormals();mesh.RecalculateBounds();mesh.UploadMeshData(true);
                return mesh;
            }
        }
        public void Dispose()
        {
            foreach(var mesh in bases)if(mesh)Object.Destroy(mesh);
            foreach(var mesh in lids)if(mesh)Object.Destroy(mesh);
            foreach(var m in Materials)if(m)Object.Destroy(m);
        }
    }
}
