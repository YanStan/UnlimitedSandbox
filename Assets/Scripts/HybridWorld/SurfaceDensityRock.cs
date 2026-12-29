using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Unlimited.DensityTest;
using Unlimited.Items;

namespace Unlimited.HybridWorld
{
    // A genuine sampled 3D solid, independent of the 1 m terrain column grid.
    // Positive samples are solid; edits subtract from the same scalar field.
    [DisallowMultipleComponent]
    public sealed class SurfaceDensityRock : MonoBehaviour
    {
        internal const float Step = 0.24f;
        internal struct Form
        {
            public Vector3 radii;
            public float yaw, exponent, roughness, phase;
            public int kind;
            public bool outcrop121;
        }
        [Serializable] internal sealed class Cut
        {
            public Vector3 center;
            public float half, rounding;
            public bool box;
            public bool grid;
        }
        public ItemId Resource {get;private set;}
        public Vector2Int Cell { get; private set; }
        internal Terrain Terrain { get; private set; }
        internal Vector3 GroundPosition { get; private set; }
        SurfaceDensityRockStreamer owner;
        MeshFilter filter;
        MeshCollider collision;
        MeshRenderer rendererComponent;
        Mesh mesh;
        float[] field;
        int nx,ny,nz;
        Vector3 min;
        float step;
        readonly HashSet<Vector3Int> minedGridCells=new HashSet<Vector3Int>();
        // Consistent tetrahedral split on every cube face.
        static readonly int[,] Tets = {
            {0,5,1,6}, {0,1,2,6}, {0,2,3,6},
            {0,3,7,6}, {0,7,4,6}, {0,4,5,6}
        };
        readonly int[] corners = new int[8];
        readonly int[] inside = new int[4], outside = new int[4];
        readonly Dictionary<ulong,int> edges = new Dictionary<ulong,int>();
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<int> triangles = new List<int>();
        // Initialization runs on the main thread, one rock at a time.
        // Reuse this bounded scratch instead of allocating per rock.
        static bool[] connected121=Array.Empty<bool>();
        static readonly List<int> flood121=new List<int>(1024);

        internal bool Initialize(SurfaceDensityRockStreamer manager, Vector2Int cell, Terrain terrain,
            Vector3 ground, Form form, float resolution, ItemId resource, Material material, List<Cut> previous)
        {
            owner=manager; Resource=resource; Cell=cell; Terrain=terrain; GroundPosition=ground;
            // Keep the sample count bounded for the 4x larger rocks, while
            // keeping at least one density sample per metre for Grid cuts.
            step=Mathf.Clamp(Mathf.Max(resolution*SurfaceDensityRockStreamer.RockScale,Mathf.Max(form.radii.x,form.radii.z)/9f),.16f,1f);
            filter=gameObject.AddComponent<MeshFilter>();
            rendererComponent=gameObject.AddComponent<MeshRenderer>();
            rendererComponent.sharedMaterial=material;
            collision=gameObject.AddComponent<MeshCollider>();
            // Bounds include the maximum possible roughness and the offset second lobe.
            float horizontal=Mathf.Max(form.radii.x,form.radii.z)*1.55f+step*2;
            float vertical=form.radii.y*1.45f+step*2;
            min=new Vector3(-horizontal,-vertical,-horizontal);
            nx=nz=Mathf.CeilToInt(2*horizontal/step)+1;
            ny=Mathf.CeilToInt(2*vertical/step)+1;
            field=new float[nx*ny*nz];
            float a=form.yaw*Mathf.Deg2Rad, c=Mathf.Cos(a), s=Mathf.Sin(a);
            float amplitude=Mathf.Min(form.radii.x,Mathf.Min(form.radii.y,form.radii.z));
            // The new shape consists of connected fractured rock masses.
            // Prepare their planes once, not during every density sample.
            Outcrop121 outcrop=form.outcrop121?BuildOutcrop121(form):default;
            for(int z=0;z<nz;z++) for(int y=0;y<ny;y++) for(int x=0;x<nx;x++)
            {
                int id=Id(x,y,z);
                if(x==0||y==0||z==0||x==nx-1||y==ny-1||z==nz-1) { field[id]=-step; continue; }
                Vector3 p=Position(id);
                Vector3 q=new Vector3(c*p.x+s*p.z,p.y,-s*p.x+c*p.z);
                q=new Vector3(q.x/form.radii.x,q.y/form.radii.y,q.z/form.radii.z);
                // Samples far outside the volume need no erosion noise.
                if(Mathf.Abs(q.x)>1.46f||Mathf.Abs(q.y)>1.38f||Mathf.Abs(q.z)>1.38f)
                { field[id]=-step; continue; }
                if(form.outcrop121)
                {
                    field[id]=ClampSign(OutcropDensity121(q,outcrop)*amplitude);
                    continue;
                }
                // Keep the exact original generator for legacy mined rocks.
                float d=1-SuperLength(q,form.exponent);
                if(form.kind==4) {
                    // Smoothly united lobes, with a wider base than top.
                    Vector3 l=q-new Vector3(.44f,-.11f,.16f);
                    float other=(1-SuperLength(new Vector3(l.x/.66f,l.y/.73f,l.z/.70f),2.25f))*.73f;
                    float blend=Mathf.Max(.18f-Mathf.Abs(d-other),0)/.18f;
                    d=Mathf.Max(d,other)+blend*blend*.045f;
                }
                float n=Noise(q*2.25f+Vector3.one*form.phase)*.70f+
                    Noise(q*5.1f+new Vector3(form.phase,7.3f,11.9f))*.30f;
                // Asymmetric, non-repeating erosion; no arbitrary vertex displacements.
                d+=(n-.5f)*form.roughness + q.y*q.x*.055f;
                field[id]=ClampSign(d*amplitude);
            }
            // A coarsely sampled fracture can occasionally leave a detached
            // positive voxel. Remove disconnected material BEFORE replaying
            // the player's cuts; never delete pieces produced by mining.
            if(form.outcrop121)KeepConnectedOutcrop121();
            if(previous!=null) foreach(var edit in previous) {
                Apply(edit,null,out _);
                // Older saves did not carry a grid flag. Recognize their
                // one-metre axis-aligned cuts at integral world coordinates.
                Vector3 world=edit.center+transform.position;
                var key=Vector3Int.RoundToInt(world);
                if(edit.grid || edit.box && Mathf.Abs(edit.half-.5f)<.001f && edit.rounding==0f &&
                    (world-(Vector3)key).sqrMagnitude<.0001f)minedGridCells.Add(key);
            }
            return Rebuild();
        }
        void QueueConnected121(int index)
        {
            if(field[index]<=0f||connected121[index])return;
            connected121[index]=true;
            flood121.Add(index);
        }
        void KeepConnectedOutcrop121()
        {
            int root=-1;
            float deepest=0f;
            for(int i=0;i<field.Length;i++)
                if(field[i]>deepest){root=i;deepest=field[i];}
            if(root<0)return;
            if(connected121.Length<field.Length)connected121=new bool[field.Length];
            else Array.Clear(connected121,0,field.Length);
            flood121.Clear();
            QueueConnected121(root);
            int yStride=nx,zStride=nx*ny;
            // The 6 tetrahedra use axis edges and same-sign diagonals.
            // Every reachable positive sample is interior, so these offsets
            // are safe without extra coordinate divisions or edge clamps.
            for(int k=0;k<flood121.Count;k++)
            {
                int a=flood121[k];
                QueueConnected121(a-1);QueueConnected121(a+1);
                QueueConnected121(a-yStride);QueueConnected121(a+yStride);
                QueueConnected121(a-zStride);QueueConnected121(a+zStride);
                QueueConnected121(a-yStride-1);QueueConnected121(a+yStride+1);
                QueueConnected121(a-zStride-1);QueueConnected121(a+zStride+1);
                QueueConnected121(a-zStride-yStride);QueueConnected121(a+zStride+yStride);
                QueueConnected121(a-zStride-yStride-1);QueueConnected121(a+zStride+yStride+1);
            }
            for(int i=0;i<field.Length;i++)
                if(field[i]>0f&&!connected121[i])field[i]=-field[i];
            flood121.Clear();
        }

        // A tectonic block described by intersecting planes rather than a
        // sphere. Broad faces, angled corners, a sloping fracture roof and
        // a slightly flared foot retain their character at the old mesh LOD.
        struct FaultBlock121
        {
            public Vector3 center, invRadii;
            public float cos,sin,leanX,leanZ,roofX,roofZ,taper,scale;

            public float Density(Vector3 q)
            {
                Vector3 v=q-center;
                float x=(cos*v.x+sin*v.z)*invRadii.x;
                float z=(-sin*v.x+cos*v.z)*invRadii.z;
                float y=v.y*invRadii.y;
                x-=leanX*y;
                z-=leanZ*y;
                float flare=taper*y;
                float sides=Mathf.Max(Mathf.Abs(x+.16f*z),Mathf.Abs(z-.12f*x))+flare;
                float corners=Mathf.Max(Mathf.Abs(.72f*x+.77f*z),
                    Mathf.Abs(.74f*x-.69f*z))+flare*.65f;
                // Two intersecting fracture planes make an off-center ridge
                // instead of a symmetric pyramidal peak.
                float roof=Mathf.Max(y+roofX*x+roofZ*z,
                    y*.93f-.21f*x+.17f*z+.06f);
                float plane=Mathf.Max(Mathf.Max(sides,corners),Mathf.Max(roof,-y));
                return (1f-plane)*scale;
            }
        }

        struct Outcrop121
        {
            public FaultBlock121 foot,main,side,rib;
            public float phase,fractureY,fractureX,fractureZ,roughness;
        }

        static FaultBlock121 Block121(Form form,int index,Vector3 center,Vector3 radii)
        {
            // Deterministic, independent of UnityEngine.Random and of spawn
            // order. Small differences in joint orientation between masses.
            float a=Mathf.Sin(form.phase*.93f+index*2.39996f);
            float b=Mathf.Sin(form.phase*1.71f+index*4.173f+1.3f);
            float c=Mathf.Sin(form.phase*.61f+index*3.117f+2.6f);
            center+=new Vector3(a*.045f,b*.035f,c*.045f);
            float angle=(a*.20f+c*.07f);
            return new FaultBlock121 {
                center=center,invRadii=new Vector3(1f/radii.x,1f/radii.y,1f/radii.z),
                cos=Mathf.Cos(angle),sin=Mathf.Sin(angle),
                leanX=.14f*b,leanZ=.15f*c,roofX=.30f*a,roofZ=.28f*b,
                taper=.12f+.045f*c,
                scale=Mathf.Min(radii.x,Mathf.Min(radii.y,radii.z))
            };
        }

        static Outcrop121 BuildOutcrop121(Form f)
        {
            Outcrop121 m=new Outcrop121 {
                // Continuous underground foot joins all the visible ribs.
                foot=Block121(f,0,new Vector3(0,-.43f,0),new Vector3(.88f,.62f,.83f)),
                phase=f.phase,
                fractureY=.18f+.11f*Mathf.Sin(f.phase*1.3f),
                fractureX=.19f+.10f*Mathf.Sin(f.phase*.83f+1f),
                fractureZ=.14f*Mathf.Sin(f.phase*.77f),
                roughness=.13f+f.roughness*.12f
            };
            switch(f.kind)
            {
                // A low, layered ledge: broad offset shelves.
                case 1:
                    m.main=Block121(f,1,new Vector3(-.18f,.02f,-.12f),new Vector3(.78f,.82f,.71f));
                    m.side=Block121(f,2,new Vector3(.39f,-.22f,.20f),new Vector3(.61f,.66f,.72f));
                    m.rib=Block121(f,3,new Vector3(-.09f,.30f,-.31f),new Vector3(.56f,.58f,.50f));
                    break;
                // Upturned steep rock spine, broken off on one side.
                case 2:
                    m.main=Block121(f,1,new Vector3(-.18f,.06f,-.08f),new Vector3(.61f,.98f,.62f));
                    m.side=Block121(f,2,new Vector3(.38f,-.12f,.25f),new Vector3(.54f,.76f,.56f));
                    m.rib=Block121(f,3,new Vector3(-.43f,-.28f,.31f),new Vector3(.51f,.58f,.55f));
                    break;
                // Narrow fractured rock fin, with a broken shoulder.
                case 3:
                    m.main=Block121(f,1,new Vector3(-.22f,.00f,-.09f),new Vector3(.73f,.91f,.65f));
                    m.side=Block121(f,2,new Vector3(.42f,-.23f,.23f),new Vector3(.54f,.59f,.66f));
                    m.rib=Block121(f,3,new Vector3(-.38f,.22f,.09f),new Vector3(.49f,.73f,.48f));
                    break;
                // Two adjoining broken peaks, with an uneven saddle.
                case 4:
                    m.main=Block121(f,1,new Vector3(-.29f,-.02f,-.13f),new Vector3(.67f,.87f,.71f));
                    m.side=Block121(f,2,new Vector3(.37f,.03f,.21f),new Vector3(.62f,.86f,.65f));
                    m.rib=Block121(f,3,new Vector3(.09f,-.28f,-.49f),new Vector3(.65f,.54f,.43f));
                    break;
                // A rugged broad ridge with a stepped frontal buttress.
                default:
                    m.main=Block121(f,1,new Vector3(-.25f,.02f,-.07f),new Vector3(.70f,.94f,.69f));
                    m.side=Block121(f,2,new Vector3(.40f,-.14f,.04f),new Vector3(.58f,.68f,.77f));
                    m.rib=Block121(f,3,new Vector3(.08f,-.19f,.47f),new Vector3(.61f,.51f,.43f));
                    break;
            }
            return m;
        }

        static float OutcropDensity121(Vector3 q,in Outcrop121 m)
        {
            float d=Mathf.Max(Mathf.Max(m.foot.Density(q),m.main.Density(q)),
                Mathf.Max(m.side.Density(q),m.rib.Density(q)));
            // A shallow tilted fracture seam across all exposed masses.
            // Its broad profile survives the current mobile-friendly sample
            // spacing, and it does not split the continuous buried core.
            if(Mathf.Abs(d)<.24f)
            {
                float seam=1f-Mathf.Clamp01(Mathf.Abs(q.y-m.fractureY-q.x*m.fractureX-q.z*m.fractureZ)/.23f);
                d-=seam*.055f;
                // One low-frequency noise layer, only near the boundary;
                // no per-vertex random spikes or extra collider objects.
                d+=(Noise(q*3.1f+new Vector3(m.phase,9.1f,17.7f))-.5f)*m.roughness;
            }
            // Stay strictly inside the existing density-volume bound even
            // after the fracture/shear/noise, preventing edge clipping.
            float limit=Mathf.Min(1.37f-Mathf.Abs(q.x),
                Mathf.Min(1.32f-Mathf.Abs(q.y),1.32f-Mathf.Abs(q.z)));
            return Mathf.Min(d,limit);
        }

        static float SuperLength(Vector3 p,float n) => Mathf.Pow(
            Mathf.Pow(Mathf.Abs(p.x),n)+Mathf.Pow(Mathf.Abs(p.y),n)+Mathf.Pow(Mathf.Abs(p.z),n),1/n);
        static float Noise(Vector3 p)
        {
            // Three differently oriented value-noise projections; deterministic on PC/mobile.
            return (Mathf.PerlinNoise(p.x+p.z*.37f,p.y+p.z*.59f)+
                Mathf.PerlinNoise(p.y+p.x*.43f,p.z-p.x*.31f)+
                Mathf.PerlinNoise(p.z+p.y*.61f,p.x-p.y*.27f))/3f;
        }
        static float ClampSign(float v) => Mathf.Abs(v)<.00001f ? (v>=0?.00001f:-.00001f) : v;
        int Id(int x,int y,int z) => x+nx*(y+ny*z);
        Vector3 Position(int id) { int x=id%nx, y=(id/nx)%ny, z=id/(nx*ny); return min+new Vector3(x,y,z)*step; }

        internal string LastDigFailure {get;private set;}
        internal bool Dig(Vector3 point,DensityBrushShape shape,Vector2 size,bool debrisEnabled,
            int debrisCount,float debrisDelay,float debrisSpeed,Camera camera)
        {
            LastDigFailure=null;
            if(field==null||!collision||!collision.enabled||!ItemCatalog.CanMine(Resource,InventoryRuntime.SelectedItem)) {LastDigFailure=$"field={field!=null} collider={(collision&&collision.enabled)} tool={InventoryRuntime.SelectedItem}";return false;}
            bool grid=shape==DensityBrushShape.SharpCube && size.y<0f;
            var gridCell=Vector3Int.RoundToInt(point);
            if(grid && minedGridCells.Contains(gridCell)){LastDigFailure="Grid cell already mined: "+gridCell;return false;}
            var edit=new Cut { center=point-transform.position, half=Mathf.Max(.05f,size.x),grid=grid,
                box=shape==DensityBrushShape.SmoothCube||shape==DensityBrushShape.SharpCube,
                rounding=shape==DensityBrushShape.SmoothCube?Mathf.Clamp(size.y,0,size.x):0 };
            if(shape==DensityBrushShape.Hemisphere) edit.center.y+=edit.half*.5f;
            var debris=debrisEnabled?new List<Vector3>():null;
            if(!Apply(edit,debris,out int removedSamples)){LastDigFailure=$"No density change; local={edit.center}, half={edit.half}, grid={grid}, step={step}";return false;}
            if(grid)minedGridCells.Add(gridCell);
            bool remains=Rebuild();
            owner.Record(Cell,edit,!remains,Resource);
            // The hit collider proves the cut intersects the rock surface. At
            // coarse sampling a grid cut may move a surface without flipping a
            // sample sign; credit it once, not once for every later click.
            if(removedSamples>0 || grid) {
                int count=grid?1:Mathf.Clamp(Mathf.CeilToInt(removedSamples*step*step*step/3f),1,32);
                if(Resource==ItemId.MiststoneOre)InventoryRuntime.CollectMinedMiststone(count,point);
                else InventoryRuntime.CollectMinedGravel(count,point);
                InventoryRuntime.WearSelectedTool();
            }
            if(grid && debris!=null && debris.Count==0)debris.Add(point);
            if(debris!=null&&debris.Count>0)
                TriangularDigDebris.Emit(debris,point,rendererComponent.sharedMaterial,debrisCount,debrisDelay,debrisSpeed,camera);
            return true;
        }
        bool Apply(Cut cut,List<Vector3> debris,out int removedSamples)
        {
            bool changed=false;
            removedSamples=0;
            int stride=Mathf.Max(1,Mathf.RoundToInt(cut.half/step/3));
            Vector3 b=Vector3.one*(cut.half-cut.rounding);
            for(int i=0;i<field.Length;i++)
            {
                Vector3 p=Position(i), q=p-cut.center;
                if(Mathf.Abs(q.x)>cut.half+step||Mathf.Abs(q.y)>cut.half+step||Mathf.Abs(q.z)>cut.half+step) continue;
                float d;
                if(cut.box) {
                    q=new Vector3(Mathf.Abs(q.x),Mathf.Abs(q.y),Mathf.Abs(q.z))-b;
                    d=Vector3.Max(q,Vector3.zero).magnitude+Mathf.Min(Mathf.Max(q.x,Mathf.Max(q.y,q.z)),0)-cut.rounding;
                } else d=q.magnitude-cut.half;
                // Solid minus brush, signed field; keep the interpolated cut boundary.
                float next=ClampSign(Mathf.Min(field[i],d));
                if(field[i]>0 && next<0) {
                    removedSamples++;
                    if(debris!=null&&debris.Count<256&&i%stride==0) debris.Add(p+transform.position);
                }
                if(next<field[i]) { field[i]=next; changed=true; }
            }
            return changed;
        }
        bool Rebuild()
        {
            edges.Clear(); vertices.Clear(); triangles.Clear();
            for(int z=0;z<nz-1;z++) for(int y=0;y<ny-1;y++) for(int x=0;x<nx-1;x++)
            {
                corners[0]=Id(x,y,z); corners[1]=Id(x+1,y,z);
                corners[2]=Id(x+1,y+1,z); corners[3]=Id(x,y+1,z);
                corners[4]=Id(x,y,z+1); corners[5]=Id(x+1,y,z+1);
                corners[6]=Id(x+1,y+1,z+1); corners[7]=Id(x,y+1,z+1);
                int mask=0; for(int i=0;i<8;i++) if(field[corners[i]]>0) mask|=1<<i;
                if(mask==0||mask==255) continue;
                for(int t=0;t<6;t++) Polygonize(t);
            }
            collision.sharedMesh=null;
            filter.sharedMesh=null;
            if(mesh) Destroy(mesh);
            mesh=null;
            bool any=triangles.Count>0;
            collision.enabled=any; rendererComponent.enabled=any;
            if(!any) return false;
            mesh=new Mesh { name="Surface rock density", indexFormat=IndexFormat.UInt32 };
            mesh.SetVertices(vertices); mesh.SetTriangles(triangles,0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            filter.sharedMesh=mesh; collision.sharedMesh=mesh;
            return true;
        }
        int Vertex(int a,int b)
        {
            if(a>b) { int tmp=a; a=b; b=tmp; }
            ulong key=((ulong)(uint)a<<32)|(uint)b;
            if(edges.TryGetValue(key,out int index)) return index;
            float t=field[a]/(field[a]-field[b]);
            index=vertices.Count; vertices.Add(Vector3.LerpUnclamped(Position(a),Position(b),t));
            edges.Add(key,index); return index;
        }
        void Polygonize(int t)
        {
            int ni=0,no=0; Vector3 inMid=Vector3.zero,outMid=Vector3.zero;
            for(int j=0;j<4;j++) {
                int id=corners[Tets[t,j]];
                if(field[id]>0) { inside[ni++]=id; inMid+=Position(id); }
                else { outside[no++]=id; outMid+=Position(id); }
            }
            if(ni==0||no==0) return;
            Vector3 outward=outMid/no-inMid/ni;
            if(ni==1) Triangle(Vertex(inside[0],outside[0]),Vertex(inside[0],outside[1]),Vertex(inside[0],outside[2]),outward);
            else if(no==1) Triangle(Vertex(inside[0],outside[0]),Vertex(inside[1],outside[0]),Vertex(inside[2],outside[0]),outward);
            else {
                int a=Vertex(inside[0],outside[0]), b=Vertex(inside[0],outside[1]);
                int c=Vertex(inside[1],outside[1]), d=Vertex(inside[1],outside[0]);
                Triangle(a,b,c,outward); Triangle(a,c,d,outward);
            }
        }
        void Triangle(int a,int b,int c,Vector3 outward)
        {
            if(Vector3.Dot(Vector3.Cross(vertices[b]-vertices[a],vertices[c]-vertices[a]),outward)<0)
            { int tmp=b; b=c; c=tmp; }
            triangles.Add(a); triangles.Add(b); triangles.Add(c);
        }
        void OnDestroy() { if(mesh) Destroy(mesh); }
    }
}
