using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unlimited.Items
{
    // Reuse the actual 48x48 inventory icon; extrude only the visible
    // silhouette, with front/back faces merged into horizontal pixel runs.
    // One shared mesh/material per item, no extra texture assets or colliders.
    internal sealed class InventoryDropGeometry : IDisposable
    {
        readonly InventoryView view;
        readonly Func<ChestGeometry> getChestGeometry;
        readonly InventoryToolGeometry tools=new InventoryToolGeometry();
        readonly Dictionary<ItemId,Mesh> meshes=new Dictionary<ItemId,Mesh>();
        readonly Dictionary<ItemId,Material> materials=new Dictionary<ItemId,Material>();
        internal InventoryDropGeometry(InventoryView view,Func<ChestGeometry> getChestGeometry){this.view=view;this.getChestGeometry=getChestGeometry;}
        internal void Create(ItemId item,Transform parent,Material blockMaterial)
        {
            GameObject visual;
            if(item==ItemId.WoodenChest)
            {
                visual=new GameObject("Wooden chest miniature");
                visual.transform.SetParent(parent,false);
                visual.transform.localScale=Vector3.one*.30f;
                visual.transform.localPosition=new Vector3(0,.03f,0);
                try { getChestGeometry().Add(visual,false,false); }
                catch { UnityEngine.Object.Destroy(visual);throw; }
                foreach(var chestRenderer in visual.GetComponentsInChildren<MeshRenderer>()){
                    chestRenderer.shadowCastingMode=ShadowCastingMode.Off;chestRenderer.receiveShadows=true;
                }
                return;
            }
            if(ItemCatalog.IsTool(item) || item==ItemId.Stick) {
                tools.Create(item,parent);
                return;
            }
            if(BloodstoneDustVisual.IsDust(item)) {
                visual=new GameObject("Bloodstone mineral mound",typeof(MeshFilter),typeof(MeshRenderer));
                visual.transform.SetParent(parent,false);
                if(!meshes.TryGetValue(item,out var mesh)){
                    mesh=BloodstoneDustVisual.CreateMesh(item);
                    meshes[item]=mesh;
                    materials[item]=BloodstoneDustVisual.CreateMaterial(item);
                }
                visual.GetComponent<MeshFilter>().sharedMesh=mesh;
                visual.GetComponent<MeshRenderer>().sharedMaterial=materials[item];
            } else if(blockMaterial) {
                visual=GameObject.CreatePrimitive(PrimitiveType.Cube);
                var collider=visual.GetComponent<Collider>();collider.enabled=false;UnityEngine.Object.Destroy(collider);
                visual.GetComponent<MeshRenderer>().sharedMaterial=blockMaterial;
                visual.transform.SetParent(parent,false);visual.transform.localScale=Vector3.one*.28f;
            } else {
                visual=new GameObject("Extruded inventory icon",typeof(MeshFilter),typeof(MeshRenderer));
                visual.transform.SetParent(parent,false);
                if(!meshes.TryGetValue(item,out var mesh)){
                    var tex=view.IconFor(item).texture;
                    var shader=Shader.Find("Universal Render Pipeline/Lit");
                    if(!shader)throw new InvalidOperationException("URP Lit shader missing");
                    mesh=Build(tex);meshes[item]=mesh;
                    materials[item]=new Material(shader){name="Drop "+item};
                    materials[item].SetTexture("_BaseMap",tex);
                    materials[item].SetColor("_BaseColor",Color.white);
                    materials[item].SetFloat("_Smoothness",.12f);
                }
                visual.GetComponent<MeshFilter>().sharedMesh=mesh;
                visual.GetComponent<MeshRenderer>().sharedMaterial=materials[item];
            }
            visual.layer=0;
            var r=visual.GetComponent<MeshRenderer>();r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=true;
        }
        static Mesh Build(Texture2D tex) {
            int w=tex.width,h=tex.height;
            var pixels=tex.GetPixels32();
            var verts=new List<Vector3>();var uv=new List<Vector2>();var indices=new List<int>();
            const float width=.36f,depth=.045f;
            bool Solid(int x,int y)=>x>=0&&x<w&&y>=0&&y<h&&pixels[x+y*w].a>127;
            Vector3 P(int x,int y,float z)=>new Vector3((x/(float)w-.5f)*width,(y/(float)h-.5f)*width,z);
            Vector2 U(int x,int y)=>new Vector2(x/(float)w,y/(float)h);
            void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector2 ua,Vector2 ub,Vector2 uc,Vector2 ud) {
                int i=verts.Count;verts.Add(a);verts.Add(b);verts.Add(c);verts.Add(d);
                uv.Add(ua);uv.Add(ub);uv.Add(uc);uv.Add(ud);
                indices.Add(i);indices.Add(i+1);indices.Add(i+2);indices.Add(i);indices.Add(i+2);indices.Add(i+3);
            }
            float f=depth*.5f,b=-f;
            for(int y=0;y<h;y++){
                for(int x=0;x<w;){
                    if(!Solid(x,y)){x++;continue;}
                    int l=x;while(x<w&&Solid(x,y))x++;
                    Quad(P(l,y,f),P(x,y,f),P(x,y+1,f),P(l,y+1,f),U(l,y),U(x,y),U(x,y+1),U(l,y+1));
                    Quad(P(x,y,b),P(l,y,b),P(l,y+1,b),P(x,y+1,b),U(x,y),U(l,y),U(l,y+1),U(x,y+1));
                }
                for(int x=0;x<w;x++)if(Solid(x,y)){
                    var t=new Vector2((x+.5f)/w,(y+.5f)/h);
                    if(!Solid(x-1,y))Quad(P(x,y,b),P(x,y,f),P(x,y+1,f),P(x,y+1,b),t,t,t,t);
                    if(!Solid(x+1,y))Quad(P(x+1,y,f),P(x+1,y,b),P(x+1,y+1,b),P(x+1,y+1,f),t,t,t,t);
                    if(!Solid(x,y-1))Quad(P(x,y,b),P(x+1,y,b),P(x+1,y,f),P(x,y,f),t,t,t,t);
                    if(!Solid(x,y+1))Quad(P(x,y+1,f),P(x+1,y+1,f),P(x+1,y+1,b),P(x,y+1,b),t,t,t,t);
                }
            }
            var m=new Mesh{name="Inventory icon extrusion"};
            m.SetVertices(verts);m.SetUVs(0,uv);m.SetTriangles(indices,0);m.RecalculateNormals();m.RecalculateBounds();m.UploadMeshData(true);
            return m;
        }
        public void Dispose(){
            tools.Dispose();
            foreach(var mesh in meshes.Values)if(mesh)UnityEngine.Object.Destroy(mesh);
            foreach(var mat in materials.Values)if(mat)UnityEngine.Object.Destroy(mat);
            meshes.Clear();materials.Clear();
        }
    }
}
