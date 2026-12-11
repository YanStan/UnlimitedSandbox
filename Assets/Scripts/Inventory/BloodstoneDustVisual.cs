using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unlimited.Items
{
    // Shared, UV-mapped mineral mounds for the hand and world pickups.
    // No camera-facing sprite, world-space texture sampling, or per-grain objects.
    internal static class BloodstoneDustVisual
    {
        internal static bool IsDust(ItemId item) =>
            item==ItemId.BloodstoneDustPile || item==ItemId.BloodstoneDust;

        static string ResourceName(ItemId item,string suffix) =>
            "UnlimitedBloodstone/"+(item==ItemId.BloodstoneDustPile?"DustPile":"Dust")+suffix;

        internal static Sprite CreateIcon(ItemId item)
        {
            var source=Resources.Load<Texture2D>(ResourceName(item,"Icon"));
            if(!source)return null;
            // The imported resource may be non-readable (Android/desktop import
            // optimization). Copy its GPU image to an owned RGBA32 texture;
            // do not Instantiate the source or require Read/Write in its importer.
            var previous=RenderTexture.active;
            bool previousSrgb=GL.sRGBWrite;
            RenderTexture temporary=null;
            Texture2D tex=null;
            try
            {
                temporary=RenderTexture.GetTemporary(source.width,source.height,0,
                    RenderTextureFormat.ARGB32,RenderTextureReadWrite.Default);
                GL.sRGBWrite=temporary.sRGB;
                Graphics.Blit(source,temporary);
                RenderTexture.active=temporary;
                tex=new Texture2D(source.width,source.height,TextureFormat.RGBA32,false);
                tex.name="Bloodstone icon "+item;
                tex.filterMode=FilterMode.Bilinear;
                tex.wrapMode=TextureWrapMode.Clamp;
                tex.ReadPixels(new Rect(0,0,source.width,source.height),0,0,false);
                tex.Apply(false,false);
                var sprite=Sprite.Create(tex,new Rect(0,0,tex.width,tex.height),
                    new Vector2(.5f,.5f),100f,0,SpriteMeshType.FullRect);
                if(!sprite)UnityEngine.Object.Destroy(tex);
                return sprite;
            }
            catch(Exception e)
            {
                if(tex)UnityEngine.Object.Destroy(tex);
                Debug.LogWarning("[Inventory] Bloodstone icon GPU copy: "+e.Message);
                return null; // let InventoryView draw its procedural fallback
            }
            finally
            {
                RenderTexture.active=previous;
                GL.sRGBWrite=previousSrgb;
                if(temporary)RenderTexture.ReleaseTemporary(temporary);
            }
        }

        internal static Material CreateMaterial(ItemId item)
        {
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if(!shader)throw new InvalidOperationException("URP Lit shader missing");
            var mat=new Material(shader){name="Bloodstone mineral "+item};
            var tex=Resources.Load<Texture2D>(ResourceName(item,"Surface"));
            if(tex)mat.SetTexture("_BaseMap",tex);
            mat.SetColor("_BaseColor",tex?Color.white:new Color(.55f,.10f,.10f));
            mat.SetFloat("_Metallic",.04f);
            mat.SetFloat("_Smoothness",.19f);
            return mat;
        }

        internal static Mesh CreateMesh(ItemId item)
        {
            const int rings=14, segments=48;
            bool fine=item==ItemId.BloodstoneDust;
            float radius=fine?.18f:.145f;
            float peak=radius*(fine?.52f:.41f);
            float bottom=-peak*.5f;
            var vertices=new List<Vector3>(2+rings*segments);
            var uv=new List<Vector2>(2+rings*segments);
            var triangles=new List<int>(rings*segments*6);
            void Add(float x,float y,float z)
            {
                vertices.Add(new Vector3(x,y,z));
                uv.Add(new Vector2(.5f+x/(2.2f*radius),.5f+z/(2.2f*radius)));
            }
            void Tri(int a,int b,int c)
            {
                triangles.Add(a);triangles.Add(b);triangles.Add(c);
            }
            int Index(int ring,int i)=>1+(ring-1)*segments+i%segments;
            Add(0,bottom+peak,0);
            for(int r=1;r<=rings;r++)
            {
                float t=r/(float)rings;
                for(int i=0;i<segments;i++)
                {
                    float a=i*Mathf.PI*2f/segments;
                    float rim=1f+.065f*Mathf.Sin(3*a+.5f)+.045f*Mathf.Cos(5*a-1f)+.025f*Mathf.Sin(9*a);
                    float x=t*rim*Mathf.Cos(a),z=t*rim*Mathf.Sin(a)*.83f;
                    float lumps=1f+.055f*Mathf.Sin(x*16f+z*8f)*Mathf.Cos(z*17f-x*6f)*Mathf.Min(t*2f,1f);
                    float h=peak*Mathf.Pow(Mathf.Max(0f,1f-t*t),1.4f)*lumps;
                    Add(x*radius,bottom+h,z*radius);
                }
            }
            // Up-facing surface; a separate cap prevents normals at the rim
            // being averaged with the underside and keeps the silhouette solid.
            for(int i=0;i<segments;i++)Tri(0,Index(1,i+1),Index(1,i));
            for(int r=1;r<rings;r++)
                for(int i=0;i<segments;i++)
                {
                    int a=Index(r,i),b=Index(r+1,i),c=Index(r+1,i+1),d=Index(r,i+1);
                    Tri(a,c,b);Tri(a,d,c);
                }
            int cap=vertices.Count;
            Add(0,bottom,0);
            int rimStart=vertices.Count;
            for(int i=0;i<segments;i++)
            {
                var p=vertices[Index(rings,i)];
                Add(p.x,bottom,p.z);
            }
            for(int i=0;i<segments;i++)Tri(cap,rimStart+i,rimStart+(i+1)%segments);
            var mesh=new Mesh{name="Bloodstone mineral mound "+item};
            mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.SetTriangles(triangles,0);
            mesh.RecalculateNormals();mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
