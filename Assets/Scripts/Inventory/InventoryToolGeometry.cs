using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unlimited.Items
{
    // Original, meter-scale tool meshes. +Y is along the handle and the 
    // grip is at the origin. Shared immutable meshes/materials, no colliders.
    internal sealed class InventoryToolGeometry : IDisposable
    {
        const int Wood=0, Leather=1, Head=2, Edge=3, Fitting=4;
        sealed class Model { public Mesh mesh; public int[] slots; public Bounds bounds; }
        readonly Dictionary<ItemId,Model> cache=new Dictionary<ItemId,Model>();
        Material wood,leather,flint,flintEdge,mist,mistEdge,blood,bloodEdge,crab,crabEdge,bronze,bronzeEdge,forgedIron,forgedIronEdge,iron,ophanim,ophanimEdge,mantis,mantisEdge;
        Texture2D woodTex,leatherTex,stoneTex,metalTex;
        static Color RGB(int r,int g,int b)=>new Color(r/255f,g/255f,b/255f,1);
        static Material Mat(Shader shader,string name,Color col,float metal,float smooth)
        {
            var m=new Material(shader){name=name};
            m.SetColor("_BaseColor",col);m.SetFloat("_Metallic",metal);m.SetFloat("_Smoothness",smooth);
            return m;
        }
        static Texture2D Grain(bool hide)
        {
            int n=64;
            var t=new Texture2D(n,n,TextureFormat.RGBA32,true){name=hide?"Fine leather grain":"Longitudinal hardwood grain",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear};
            var pix=new Color32[n*n];
            for(int y=0;y<n;y++)for(int x=0;x<n;x++)
            {
                float u=x/(float)n,v=y/(float)n;
                float v2=2f*Mathf.PI*v,u2=2f*Mathf.PI*u;
                float grain=hide
                    ? .92f+.045f*Mathf.Sin(19*u2+7*v2)*Mathf.Cos(13*v2-4*u2)+.035f*Mathf.Sin(29*u2+23*v2)
                    : .87f+.065f*Mathf.Sin(8*u2+.55f*Mathf.Sin(v2)+.25f*Mathf.Sin(3*v2))+.04f*Mathf.Sin(19*u2+.35f*Mathf.Sin(2*v2))+.025f*Mathf.Sin(3*u2+v2);
                grain=Mathf.Clamp01(grain);
                pix[x+y*n]=new Color(grain,grain,grain,1);
            }
            t.SetPixels32(pix);t.Apply(true,true);return t;
        }
        static Texture2D Surface(bool metal)
        {
            const int n=64;
            var t=new Texture2D(n,n,TextureFormat.RGBA32,true){name=metal?"Subtle forged surface":"Fine flint grain",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear};
            var pix=new Color32[n*n];
            for(int y=0;y<n;y++)for(int x=0;x<n;x++)
            {
                float u=x/(float)n,v=y/(float)n;
                uint h=unchecked((uint)(x*73856093)^(uint)(y*19349663));
                h=unchecked((h^(h>>13))*1274126177u);
                float noise=(h&255)/255f-.5f;
                float broad=Mathf.Sin(6.283185f*(3*u+2*v)+.8f*Mathf.Sin(6.283185f*v*3f));
                float value=metal ? .95f+.025f*broad+.025f*noise : .88f+.065f*broad+.075f*noise;
                value=Mathf.Clamp01(value);
                pix[x+y*n]=new Color(value,value,value,1);
            }
            t.SetPixels32(pix);t.Apply(true,true);return t;
        }
        void EnsureMaterials()
        {
            if(wood)return;
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            if(!shader)throw new InvalidOperationException("URP Lit shader missing");
            wood=Mat(shader,"Oiled brown hardwood",RGB(126,91,59),0,.32f);
            leather=Mat(shader,"Dark leather wrapping",RGB(69,49,36),0,.24f);
            flint=Mat(shader,"Knapped grey flint",RGB(105,104,99),0,.28f);
            flintEdge=Mat(shader,"Fresh flint edge",RGB(132,131,124),0,.32f);
            mist=Mat(shader,"Forged mist alloy",RGB(118,147,161),.76f,.48f);
            mistEdge=Mat(shader,"Honed mist alloy",RGB(174,190,198),.8f,.62f);
            blood=Mat(shader,"Forged bloodstone alloy",RGB(142,48,43),.76f,.48f);
            bloodEdge=Mat(shader,"Honed bloodstone alloy",RGB(197,98,88),.8f,.62f);
            crab=Mat(shader,"Polished crab carapace",RGB(56,148,125),.13f,.42f);
            crabEdge=Mat(shader,"Honed crab carapace",RGB(163,224,202),.16f,.52f);
            bronze=Mat(shader,"Forged bronze",RGB(173,109,50),.82f,.52f);
            bronzeEdge=Mat(shader,"Honed bronze",RGB(229,172,92),.87f,.62f);
            ophanim=Mat(shader,"Ophanim red gemstone",RGB(190,24,22),.33f,.65f);
            ophanimEdge=Mat(shader,"Ophanim crystal facets",RGB(255,78,50),.27f,.75f);
            ophanim.EnableKeyword("_EMISSION");ophanim.SetColor("_EmissionColor",new Color(.8f,.02f,.015f));
            ophanimEdge.EnableKeyword("_EMISSION");ophanimEdge.SetColor("_EmissionColor",new Color(1.4f,.06f,.03f));
            forgedIron=Mat(shader,"Forged iron",RGB(155,157,161),.85f,.52f);
            forgedIronEdge=Mat(shader,"Honed iron",RGB(220,221,224),.9f,.64f);
            iron=Mat(shader,"Dark steel fittings",RGB(81,84,86),.65f,.38f);
            mantis=Mat(shader,"Mantis chitin blade",RGB(104,144,52),.12f,.38f);
            mantisEdge=Mat(shader,"Honed mantis edge",RGB(199,221,130),.20f,.51f);
            woodTex=Grain(false);leatherTex=Grain(true);
            wood.SetTexture("_BaseMap",woodTex);leather.SetTexture("_BaseMap",leatherTex);
            stoneTex=Surface(false);metalTex=Surface(true);
            flint.SetTexture("_BaseMap",stoneTex);flintEdge.SetTexture("_BaseMap",stoneTex);
            mist.SetTexture("_BaseMap",metalTex);mistEdge.SetTexture("_BaseMap",metalTex);
            blood.SetTexture("_BaseMap",metalTex);bloodEdge.SetTexture("_BaseMap",metalTex);
            bronze.SetTexture("_BaseMap",metalTex);bronzeEdge.SetTexture("_BaseMap",metalTex);forgedIron.SetTexture("_BaseMap",metalTex);forgedIronEdge.SetTexture("_BaseMap",metalTex);
            crab.SetTexture("_BaseMap",stoneTex);crabEdge.SetTexture("_BaseMap",stoneTex);
            mantis.SetTexture("_BaseMap",stoneTex);mantisEdge.SetTexture("_BaseMap",stoneTex);
        }
        internal void Create(ItemId id,Transform parent)
        {
            EnsureMaterials();
            ItemId shape=ItemCatalog.ToolShape(id);
            if(!cache.TryGetValue(id,out var model))
            {
                // Flint/mist have the same proportions, with distinct joints 
                // (lashing versus forged sockets) and material sets.
                model=Build(ItemCatalog.IsMantisSword(id)?ItemId.MantisSword:shape,ItemCatalog.IsAlloyTool(id)||ItemCatalog.IsStaff(id));
                cache.Add(id,model);
            }
            var go=new GameObject("Sculpted "+ItemCatalog.Name(id),typeof(MeshFilter),typeof(MeshRenderer));
            go.transform.SetParent(parent,false);
            var r=go.GetComponent<MeshRenderer>();
            go.GetComponent<MeshFilter>().sharedMesh=model.mesh;
            bool alloy=ItemCatalog.IsAlloyTool(id)||ItemCatalog.IsStaff(id);
            bool isBlood=ItemCatalog.IsBloodstoneTool(id);
            bool isCrab=ItemCatalog.IsCrabTool(id);
            bool isBronze=ItemCatalog.IsBronzeTool(id),isIron=ItemCatalog.IsIronTool(id);
            Material[] palette={wood,leather,ItemCatalog.IsMantisSword(id)?mantis:ItemCatalog.IsStaff(id)?ophanim:isIron?forgedIron:isBronze?bronze:isCrab?crab:isBlood?blood:alloy?mist:flint,ItemCatalog.IsMantisSword(id)?mantisEdge:ItemCatalog.IsStaff(id)?ophanimEdge:isIron?forgedIronEdge:isBronze?bronzeEdge:isCrab?crabEdge:isBlood?bloodEdge:alloy?mistEdge:flintEdge,alloy?iron:wood};
            var mats=new Material[model.slots.Length];
            for(int i=0;i<mats.Length;i++)mats[i]=palette[model.slots[i]];
            r.sharedMaterials=mats;r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=true;
            // Center the compact pickup around its existing physics origin. 
            // The hand visual restores the unscaled, grip-centered transform.
            float scale=.34f/Mathf.Max(model.bounds.size.x,model.bounds.size.y,model.bounds.size.z);
            go.transform.localScale=Vector3.one*scale;
            go.transform.localPosition=-model.bounds.center*scale;
        }

        struct Ring
        {
            public Vector2 p;
            public float w,d;
            public Ring(float x,float y,float width,float depth){p=new Vector2(x,y);w=width;d=depth;}
        }
        static Ring R(float x,float y,float w,float d)=>new Ring(x,y,w,d);
        static Vector2 P(float x,float y)=>new Vector2(x,y);
        static Vector2[] Circle(int n)
        {
            var a=new Vector2[n];
            for(int i=0;i<n;i++){float q=i*Mathf.PI*2/n;a[i]=P(Mathf.Cos(q),Mathf.Sin(q));}
            return a;
        }
        // A flattened, ridged blade section, not a rectangular extrusion.
        static readonly Vector2[] Round=Circle(14);
        static readonly Vector2[] Blade={new Vector2(1,0),new Vector2(.55f,.65f),new Vector2(0,1),new Vector2(-.55f,.65f),new Vector2(-1,0),new Vector2(-.55f,-.65f),new Vector2(0,-1),new Vector2(.55f,-.65f)};
        sealed class Builder
        {
            readonly List<Vector3> v=new List<Vector3>();
            readonly List<Vector2> uv=new List<Vector2>();
            readonly List<int>[] tris={new List<int>(),new List<int>(),new List<int>(),new List<int>(),new List<int>()};
            int Add(Vector3 p,Vector2 tex){int i=v.Count;v.Add(p);uv.Add(tex);return i;}
            void Tri(int mat,int a,int b,int c){tris[mat].Add(a);tris[mat].Add(b);tris[mat].Add(c);}
            void Quad(int mat,int a,int b,int c,int d){Tri(mat,a,b,c);Tri(mat,a,c,d);}
            // Each section is perpendicular to the centerline in XY, with
            // independent radial width/thickness. Shared longitudinal
            // vertices give round shafts smooth lighting.
            public void Loft(Ring[] rings,Vector2[] section,int mat,bool smooth,int edge=-1)
            {
                int n=section.Length,k=rings.Length;
                var pts=new Vector3[k,n];
                for(int i=0;i<k;i++)
                {
                    Vector2 dir=(rings[Mathf.Min(i+1,k-1)].p-rings[Mathf.Max(0,i-1)].p).normalized;
                    Vector2 right=new Vector2(dir.y,-dir.x);
                    for(int j=0;j<n;j++)
                    {
                        var q=rings[i].p+right*(rings[i].w*section[j].x);
                        pts[i,j]=new Vector3(q.x,q.y,rings[i].d*section[j].y);
                    }
                }
                if(smooth)
                {
                    // No duplicated seam: consistent smooth normals. Wood 
                    // grain is subtle and the seam is on the narrow side.
                    var ids=new int[k,n];
                    for(int i=0;i<k;i++)for(int j=0;j<n;j++)ids[i,j]=Add(pts[i,j],P(j/(float)n,i/(float)(k-1)));
                    for(int i=0;i<k-1;i++)for(int j=0;j<n;j++)
                    {
                        int l=(j+1)%n;Quad(mat,ids[i,j],ids[i+1,j],ids[i+1,l],ids[i,l]);
                    }
                }
                else
                {
                    // Separate strips preserve the ridge and cutting bevels.
                    for(int j=0;j<n;j++)
                    {
                        int l=(j+1)%n;
                        int m=edge>=0 && (Mathf.Abs(section[j].x)>.9f||Mathf.Abs(section[l].x)>.9f)?edge:mat;
                        int prevA=-1,prevB=-1;
                        for(int i=0;i<k;i++)
                        {
                            int a=Add(pts[i,j],P(0,i/(float)(k-1))),b=Add(pts[i,l],P(1,i/(float)(k-1)));
                            if(i>0)Quad(m,prevA,a,b,prevB);
                            prevA=a;prevB=b;
                        }
                    }
                }
                // Separate cap normals keep the end of each ferrule crisp.
                for(int end=0;end<2;end++)
                {
                    int i=end==0?0:k-1;
                    int c=Add(new Vector3(rings[i].p.x,rings[i].p.y,0),P(.5f,.5f));
                    for(int j=0;j<n;j++)
                    {
                        int l=(j+1)%n;
                        int a=Add(pts[i,j],section[j]*.5f+Vector2.one*.5f),b=Add(pts[i,l],section[l]*.5f+Vector2.one*.5f);
                        if(end==0)Tri(mat,c,a,b);else Tri(mat,c,b,a);
                    }
                }
            }
            // Convex curved blade silhouette with a shallow central crown
            // and a narrow perimeter bevel. All points are counterclockwise.
            public void Plate(Vector2[] outline,Vector2 center,float depth,float crown,float bevel)
            {
                int n=outline.Length;
                for(int side=-1;side<=1;side+=2)
                {
                    int c=Add(new Vector3(center.x,center.y,side*(depth+crown)),P(.5f,.5f));
                    int[] inner=new int[n],outer=new int[n];
                    for(int i=0;i<n;i++)
                    {
                        Vector2 q=Vector2.Lerp(outline[i],center,bevel);
                        inner[i]=Add(new Vector3(q.x,q.y,side*depth),q*5f);
                        outer[i]=Add(new Vector3(outline[i].x,outline[i].y,side*.0007f),outline[i]*5f);
                    }
                    for(int i=0;i<n;i++)
                    {
                        int j=(i+1)%n;
                        if(side>0){Tri(Head,c,inner[i],inner[j]);Quad(Edge,inner[i],outer[i],outer[j],inner[j]);}
                        else{Tri(Head,c,inner[j],inner[i]);Quad(Edge,inner[j],outer[j],outer[i],inner[i]);}
                    }
                    if(side>0)for(int i=0;i<n;i++)
                    {
                        int j=(i+1)%n;
                        int a=Add(new Vector3(outline[i].x,outline[i].y,-.0007f),outline[i]*5f);
                        int b=Add(new Vector3(outline[j].x,outline[j].y,-.0007f),outline[j]*5f);
                        Quad(Edge,a,b,outer[j],outer[i]);
                    }
                }
            }
            public Model Finish(string name)
            {
                var m=new Mesh{name=name};m.SetVertices(v);m.SetUVs(0,uv);
                var slots=new List<int>();
                for(int i=0;i<tris.Length;i++)if(tris[i].Count>0)slots.Add(i);
                m.subMeshCount=slots.Count;
                for(int i=0;i<slots.Count;i++)m.SetTriangles(tris[slots[i]],i);
                m.RecalculateNormals();m.RecalculateBounds();
                var model=new Model{mesh=m,slots=slots.ToArray(),bounds=m.bounds};
                m.UploadMeshData(true);return model;
            }
        }
        static void Handle(Builder b,float top,float radius)
        {
            b.Loft(new[]{R(0,-.155f,radius*.7f,radius*.62f),R(0,-.145f,radius,radius*.84f),
                R(0,-.07f,radius*.96f,radius*.79f),R(0,.05f,radius*.88f,radius*.75f),
                R(.003f,top*.55f,radius*.83f,radius*.78f),R(0,top-.025f,radius*.92f,radius*.88f),
                R(0,top,radius*.72f,radius*.72f)},Round,Wood,true);
        }
        static void Band(Builder b,float y,float radius,float half,int mat)
        {
            b.Loft(new[]{R(0,y-half,radius*.88f,radius*.86f),R(0,y-half*.65f,radius,radius*.95f),
                       R(0,y+half*.65f,radius,radius*.95f),R(0,y+half,radius*.88f,radius*.86f)},Round,mat,true);
        }
        static void Joint(Builder b,float y,bool alloy,float radius)
        {
            if(alloy)
            {
                b.Loft(new[]{R(0,y-.047f,radius*.76f,radius*.7f),R(0,y-.036f,radius,radius*.86f),
                    R(0,y+.023f,radius,radius*.86f),R(0,y+.031f,radius*.83f,radius*.75f)},Round,Fitting,true);
                Band(b,y-.029f,radius*1.04f,.004f,Head);
            }
            else for(int i=0;i<5;i++)Band(b,y-.039f+i*.013f,radius,.007f,Leather);
        }
        static Model Build(ItemId shape,bool alloy)
        {
            var b=new Builder();
            switch(shape)
            {
                case ItemId.OphanimStaff:
                    // Wooden shaft and a faceted red Ophanim stone in a dark metal socket.
                    Handle(b,.66f,.019f);
                    Joint(b,.65f,true,.031f);
                    b.Loft(new[]{R(0,.66f,.012f,.012f),R(0,.70f,.051f,.045f),
                        R(0,.76f,.063f,.052f),R(0,.83f,.038f,.035f),R(0,.88f,.001f,.001f)},Blade,Head,false,Edge);
                    Band(b,.69f,.047f,.009f,Fitting);
                    break;
                case ItemId.MantisSword:
                    // Curved organic blade on a compact wrapped sword hilt.
                    b.Loft(new[]{R(0,-.09f,.013f,.011f),R(0,-.07f,.017f,.013f),R(0,.075f,.016f,.012f),R(0,.10f,.014f,.011f)},Round,Wood,true);
                    for(int i=0;i<10;i++)Band(b,-.062f+i*.014f,.0175f,.0074f,Leather);
                    Band(b,-.10f,.024f,.015f,Fitting);
                    b.Loft(new[]{R(-.082f,.07f,.003f,.004f),R(-.06f,.09f,.011f,.008f),R(0,.10f,.016f,.015f),R(.06f,.09f,.011f,.008f),R(.082f,.07f,.003f,.004f)},Round,Fitting,true);
                    b.Loft(new[]{R(0,.10f,.028f,.012f),R(.015f,.20f,.049f,.014f),
                        R(.04f,.34f,.052f,.012f),R(.075f,.49f,.039f,.009f),
                        R(.109f,.62f,.022f,.005f),R(.154f,.73f,.0008f,.0006f)},Blade,Head,false,Edge);
                    break;
                case ItemId.FlintSword:
                    // Oval leather grip, compact pommel, curved forged guard.
                    b.Loft(new[]{R(0,-.09f,.013f,.011f),R(0,-.07f,.017f,.013f),R(0,.05f,.016f,.012f),
                        R(0,.085f,.014f,.011f)},Round,Wood,true);
                    for(int i=0;i<10;i++)Band(b,-.062f+i*.014f,.0175f,.0074f,Leather);
                    b.Loft(new[]{R(0,-.125f,.008f,.007f),R(0,-.119f,.022f,.015f),R(0,-.101f,.024f,.017f),
                        R(0,-.083f,.013f,.011f)},Round,Fitting,true);
                    b.Loft(new[]{R(-.105f,.073f,.003f,.004f),R(-.096f,.085f,.010f,.009f),
                        R(-.065f,.093f,.011f,.013f),R(0,.098f,.016f,.015f),R(.065f,.093f,.011f,.013f),
                        R(.096f,.085f,.010f,.009f),R(.105f,.073f,.003f,.004f)},Round,Fitting,true);
                    b.Loft(new[]{R(0,.105f,.028f,.0056f),R(0,.131f,.030f,.006f),R(0,.25f,.027f,.0058f),
                        R(0,.46f,.022f,.0048f),R(0,.60f,.016f,.0035f),R(0,.655f,.008f,.0024f),R(0,.693f,.0006f,.0005f)},Blade,Head,false,Edge);
                    break;
                case ItemId.FlintPickaxe:
                    Handle(b,.43f,.0175f);
                    // Two forged curved arms; pointed, tapered working ends.
                    b.Loft(new[]{R(-.226f,.338f,.001f,.001f),R(-.204f,.368f,.010f,.006f),R(-.171f,.398f,.016f,.009f),
                        R(-.121f,.431f,.020f,.013f),R(-.062f,.446f,.023f,.018f),R(0,.45f,.027f,.022f),
                        R(.06f,.443f,.022f,.016f),R(.116f,.42f,.018f,.012f),R(.163f,.382f,.012f,.008f),
                        R(.192f,.345f,.001f,.001f)},Blade,Head,false,Edge);
                    Joint(b,.43f,alloy,.025f);
                    break;
                case ItemId.FlintAxe:
                    Handle(b,.36f,.017f);
                    // Broad but thin cutting edge, narrowed at the eye.
                    b.Plate(new[]{P(-.027f,.338f),P(.027f,.319f),P(.092f,.275f),P(.145f,.264f),
                        P(.166f,.288f),P(.177f,.324f),P(.181f,.366f),P(.174f,.406f),P(.151f,.438f),
                        P(.104f,.429f),P(.046f,.399f),P(-.028f,.389f)},P(.077f,.355f),.010f,.004f,.24f);
                    Joint(b,.365f,alloy,.025f);
                    break;
                case ItemId.FlintShovel:
                    Handle(b,.388f,.0175f);
                    // Rounded pointed spade with a crowned surface, tapered lip.
                    b.Plate(new[]{P(-.027f,.383f),P(.027f,.383f),P(.066f,.395f),P(.079f,.424f),P(.078f,.476f),
                        P(.067f,.523f),P(.044f,.562f),P(.018f,.589f),P(0,.599f),P(-.018f,.589f),
                        P(-.044f,.562f),P(-.067f,.523f),P(-.078f,.476f),P(-.079f,.424f),P(-.066f,.395f)},
                        P(0,.477f),.0045f,.009f,.17f);
                    Joint(b,.40f,alloy,.023f);
                    break;
                case ItemId.FlintHoe:
                    Handle(b,.415f,.017f);
                    b.Loft(new[]{R(0,.42f,.021f,.018f),R(.047f,.434f,.019f,.015f),R(.094f,.421f,.013f,.012f),
                        R(.118f,.392f,.013f,.010f)},Round,Head,true);
                    b.Plate(new[]{P(.077f,.405f),P(.086f,.355f),P(.117f,.287f),P(.143f,.276f),
                        P(.174f,.291f),P(.185f,.314f),P(.154f,.387f),P(.123f,.42f)},
                        P(.132f,.353f),.006f,.002f,.18f);
                    Joint(b,.415f,alloy,.024f);
                    break;
                default:
                    // Stick: slim natural, slightly bent branch.
                    b.Loft(new[]{R(-.005f,-.13f,.009f,.008f),R(-.004f,-.08f,.012f,.010f),R(0,0,.011f,.009f),
                        R(.007f,.12f,.010f,.009f),R(.002f,.23f,.008f,.007f),R(.011f,.32f,.005f,.005f)},Round,Wood,true);
                    break;
            }
            return b.Finish("Unlimited sculpted "+shape+(alloy?" (mist)":""));
        }
        public void Dispose()
        {
            foreach(var model in cache.Values)if(model.mesh)UnityEngine.Object.Destroy(model.mesh);
            cache.Clear();
            foreach(var m in new[]{wood,leather,flint,flintEdge,mist,mistEdge,blood,bloodEdge,crab,crabEdge,bronze,bronzeEdge,forgedIron,forgedIronEdge,iron,ophanim,ophanimEdge,mantis,mantisEdge})if(m)UnityEngine.Object.Destroy(m);
            if(woodTex)UnityEngine.Object.Destroy(woodTex);
            if(leatherTex)UnityEngine.Object.Destroy(leatherTex);
            if(stoneTex)UnityEngine.Object.Destroy(stoneTex);
            if(metalTex)UnityEngine.Object.Destroy(metalTex);
        }
    }
}
