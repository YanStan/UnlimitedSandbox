using System.Collections.Generic;
using UnityEngine;
using Unlimited.HybridWorld;

namespace Unlimited.Caves {
    // A surface connection is a stack of actual baked cave modules with wide chambers.
    // The original mouth/target selection is unchanged. Only the connecting
    // geometry is replaced; the base world mask/seed and its meshes are untouched.
    internal sealed class SurfaceEntrance {
        const float HorizontalScale=.8f, InnerWorld=3.2f, InnerLocal=4f;
        internal sealed class Module {
            internal readonly Mesh mesh;
            internal readonly Quaternion rotation, inverse;
            internal readonly byte[] density;
            internal Module(Mesh mesh,Quaternion rotation,byte[] density) {
                this.mesh=mesh;this.rotation=rotation;inverse=Quaternion.Inverse(rotation);this.density=density;
            }
            internal float At(int x,int y,int z) => Read(density,x+51*(y+51*z));
            internal static float Read(byte[] b,int i) { i*=2;return unchecked((short)(b[i]|(b[i+1]<<8)))/256f; }
            internal float Sample(Vector3 p) {
                // Interpolation, rather than rounding to the original 1 m lattice,
                // is necessary because the entrance modules are scaled to fit.
                p=inverse*p+Vector3.one*25f;
                float x=Mathf.Clamp(p.x,0,50),y=Mathf.Clamp(p.y,0,50),z=Mathf.Clamp(p.z,0,50);
                int a=Mathf.Min(49,Mathf.FloorToInt(x)),b=Mathf.Min(49,Mathf.FloorToInt(y)),c=Mathf.Min(49,Mathf.FloorToInt(z));
                float tx=x-a,ty=y-b,tz=z-c;
                return Mathf.Lerp(Mathf.Lerp(Mathf.Lerp(At(a,b,c),At(a+1,b,c),tx),Mathf.Lerp(At(a,b+1,c),At(a+1,b+1,c),tx),ty),
                    Mathf.Lerp(Mathf.Lerp(At(a,b,c+1),At(a+1,b,c+1),tx),Mathf.Lerp(At(a,b+1,c+1),At(a+1,b+1,c+1),tx),ty),tz);
            }
        }
        internal readonly Vector2Int region, footprint;
        internal readonly Vector3 target;
        internal readonly float surfaceY;
        internal readonly uint hash;
        internal Module[] modules;
        internal float moduleHeight;
        // V4: use the baked geometry, but displace the entire stack sideways.
        // Both endpoints and every shared module face retain matching coordinates.
        int bendAxis=-1, bendSign=1;
        float bendDistance;
        internal int BlockedShaftY { get; private set; }
        internal float BendDistance => bendDistance;
        internal void EnableBend() {
            // Pick the direction with sufficient space inside this region.
            float[] room={right,left,front,back};
            int best=(int)(hash%4u);
            for(int i=0;i<4;i++)if(room[i]>room[best])best=i;
            bendAxis=best/2;bendSign=(best%2==0)?1:-1;
            bendDistance=Mathf.Min(12f,room[best]-7f);
        }
        void Slice(float y,out float cx,out float cz,out float l,out float r,out float b,out float f) {
            cx=cz=0f;l=left;r=right;b=back;f=front;
            if(bendAxis<0)return;
            float t=Mathf.Clamp01((y-target.y)/(surfaceY-target.y));
            // Smooth curve, with no discontinuity at module seams or the ports.
            float weight=Mathf.Sin(t*Mathf.PI);weight*=weight;
            float shift=bendDistance*weight;
            if(bendAxis==0) {
                cx=bendSign*shift;
                if(bendSign>0){l=Mathf.Min(left+shift,Mathf.Lerp(left,7f,weight));r=right-shift;}
                else {r=Mathf.Min(right+shift,Mathf.Lerp(right,7f,weight));l=left-shift;}
            } else {
                cz=bendSign*shift;
                if(bendSign>0){b=Mathf.Min(back+shift,Mathf.Lerp(back,7f,weight));f=front-shift;}
                else {f=Mathf.Min(front+shift,Mathf.Lerp(front,7f,weight));b=back-shift;}
            }
        }
        // An entire cross-section of the original mouth must become rock.
        // An enlarged room on a straight shaft is NOT an acceptable result.
        internal bool VerifyBlockedShaft(System.Func<int,bool> validateWorld=null) {
            int lo=Mathf.CeilToInt(Mathf.Lerp(target.y,surfaceY,.38f));
            int hi=Mathf.FloorToInt(Mathf.Lerp(target.y,surfaceY,.62f));
            for(int y=lo;y<=hi;y++) {
                bool blocked=true;
                for(int dz=-3;dz<=3;dz++)for(int dx=-3;dx<=3;dx++) {
                    if(dx*dx+dz*dz>9)continue;
                    if(Density(target.x+dx,y,target.z+dz)<=.2f)blocked=false;
                }
                if(blocked&&(validateWorld==null||validateWorld(y))){BlockedShaftY=y;return true;}
            }
            return false;
        }
        // Extents never enter another region's patch ownership. The central
        // 8 m of authored geometry retain the same scale even near region edges.
        readonly float left,right,back,front;
        internal readonly List<Vector2Int> footprints=new List<Vector2Int>(9);
        readonly HashSet<Vector2Int> footprintSet=new HashSet<Vector2Int>();
        internal SurfaceEntrance(Vector2Int region, Vector3 target, float surfaceY, uint hash) {
            this.region=region;this.target=target;this.surfaceY=surfaceY;this.hash=hash;
            footprint=Address(target.x,target.z);
            float x0=region.x*(float)UndergroundCaveWorld.EntranceRegionX,z0=region.y*(float)UndergroundCaveWorld.EntranceRegionZ;
            float x1=x0+UndergroundCaveWorld.EntranceRegionX,z1=z0+UndergroundCaveWorld.EntranceRegionZ;
            float loX=Mathf.Ceil((x0-8f)/16f)*16f,loZ=Mathf.Ceil((z0-8f)/16f)*16f;
            float hiX=Mathf.Ceil((x1-8f)/16f)*16f,hiZ=Mathf.Ceil((z1-8f)/16f)*16f;
            left=Mathf.Clamp(target.x-loX-3f,5f,25f*HorizontalScale);
            right=Mathf.Clamp(hiX-target.x-3f,5f,25f*HorizontalScale);
            back=Mathf.Clamp(target.z-loZ-3f,5f,25f*HorizontalScale);
            front=Mathf.Clamp(hiZ-target.z-3f,5f,25f*HorizontalScale);
        }
        internal static Vector2Int Address(float x,float z)=>new Vector2Int(Mathf.FloorToInt(x/16f)*16,Mathf.FloorToInt(z/16f)*16);
        internal bool ContainsFootprint(Vector2Int a)=>footprintSet.Contains(a);
        internal float HorizontalDistanceSquared(Vector3 p) {
            float x=p.x-target.x,z=p.z-target.z;return x*x+z*z;
        }
        static float ToLocal(float d,float negative,float positive) {
            float sign=d<0?-1f:1f, a=Mathf.Abs(d),extent=d<0?negative:positive;
            return sign*(a<=InnerWorld?a/HorizontalScale:InnerLocal+(a-InnerWorld)*(25f-InnerLocal)/(extent-InnerWorld));
        }
        static float FromLocal(float d,float negative,float positive) {
            float sign=d<0?-1f:1f,a=Mathf.Abs(d),extent=d<0?negative:positive;
            return sign*(a<=InnerLocal?a*HorizontalScale:InnerWorld+(a-InnerLocal)*(extent-InnerWorld)/(25f-InnerLocal));
        }
        internal void SetModules(Module[] pieces) {
            modules=pieces;moduleHeight=(surfaceY-target.y)/pieces.Length;
        }
        // The authored path must survive rescaling and the actual 1 m world
        // sampling lattice. Reject a chain that would close at a module seam.
        internal bool WorldPathConnected(bool requireChamber=false) {
            const int width=41,plane=width*width;
            int bottom=Mathf.RoundToInt(target.y),top=Mathf.CeilToInt(surfaceY);
            int levels=top-bottom+1;
            var seen=new bool[plane*levels];var queue=new int[seen.Length];int head=0,tail=0;
            int start=20+width*20,end=start+plane*(levels-1);
            bool reachedEnd=false,hasChamber=false;
            // Require an actual room on the connected world lattice, not merely
            // a valid path through the centre of a narrow shaft. The 8 m disk
            // must remain air across three consecutive height samples.
            bool ChamberAt(int x,int y,int z) {
                const int r=4;
                if(x<r||x>=width-r||z<r||z>=width-r||y<2||y>=levels-2)return false;
                float wx=target.x+x-20,wy=bottom+y,wz=target.z+z-20;
                if(Density(wx,wy,wz)>-0.5f)return false;
                if(Density(wx-r,wy,wz)>=-.08f||Density(wx+r,wy,wz)>=-.08f||
                   Density(wx,wy,wz-r)>=-.08f||Density(wx,wy,wz+r)>=-.08f)return false;
                for(int dy=-1;dy<=1;dy++)for(int dz=-r;dz<=r;dz++)for(int dx=-r;dx<=r;dx++) {
                    if(dx*dx+dz*dz>r*r)continue;
                    if(Density(wx+dx,wy+dy,wz+dz)>=-.08f)return false;
                }
                return true;
            }
            void Add(int i) {
                if(seen[i])return;seen[i]=true;
                int x=i%width,z=(i/width)%width,y=i/plane;
                if(Density(target.x+x-20,bottom+y,target.z+z-20)<-.08f)queue[tail++]=i;
            }
            Add(start);
            while(head<tail) {
                int i=queue[head++];if(i==end)reachedEnd=true;
                int x=i%width,z=(i/width)%width,y=i/plane;
                if(requireChamber&&!hasChamber&&((x+y+z)&1)==0)hasChamber=ChamberAt(x,y,z);
                if(reachedEnd&&(!requireChamber||hasChamber))return true;
                if(x>0)Add(i-1);if(x<width-1)Add(i+1);if(z>0)Add(i-width);if(z<width-1)Add(i+width);
                if(y>0)Add(i-plane);if(y<levels-1)Add(i+plane);
            }
            return false;
        }
        internal void Configure(Module[] pieces) {
            SetModules(pieces);
            footprintSet.Clear();footprints.Clear();footprintSet.Add(footprint);
            // Project only actual cave air onto the 16 m grid. A 3.5 m safety
            // margin covers interpolation and the DC boundary sampling window.
            for(int piece=0;bendAxis<0&&piece<pieces.Length;piece++) {
                var m=pieces[piece];
                for(int z=0;z<=50;z++)for(int y=0;y<=50;y++)for(int x=0;x<=50;x++) {
                    if(m.At(x,y,z)>0f)continue;
                    Vector3 q=m.rotation*(new Vector3(x,y,z)-Vector3.one*25f);
                    if(Mathf.Abs(q.x)>=22f||Mathf.Abs(q.z)>=22f)continue;
                    float wy=target.y+(piece+(q.y+25f)/50f)*moduleHeight;
                    Slice(wy,out float cx,out float cz,out float l,out float r,out float b,out float f);
                    float wx=target.x+cx+FromLocal(q.x,l,r),wz=target.z+cz+FromLocal(q.z,b,f);
                    var lo=Address(wx-3.5f,wz-3.5f);var hi=Address(wx+3.5f,wz+3.5f);
                    for(int bz=lo.y;bz<=hi.y;bz+=16)for(int bx=lo.x;bx<=hi.x;bx+=16) {
                        if(UndergroundCaveWorld.EntranceRegion(bx+8,bz+8)==region)footprintSet.Add(new Vector2Int(bx,bz));
                    }
                }
            }
            if(bendAxis>=0) {
                // The forward projection would be approximate after deformation.
                // Cover every world-lattice air column, including the halo.
                int y0=Mathf.RoundToInt(target.y),y1=Mathf.CeilToInt(surfaceY);
                for(int z=Mathf.FloorToInt(-back);z<=Mathf.CeilToInt(front);z++)
                for(int x=Mathf.FloorToInt(-left);x<=Mathf.CeilToInt(right);x++) {
                    float wx=target.x+x,wz=target.z+z;
                    for(int y=y0;y<=y1;y++) {
                        if(Density(wx,y,wz)>=0f)continue;
                        var lo=Address(wx-3f,wz-3f);var hi=Address(wx+3f,wz+3f);
                        for(int bz=lo.y;bz<=hi.y;bz+=16)for(int bx=lo.x;bx<=hi.x;bx+=16)
                            if(UndergroundCaveWorld.EntranceRegion(bx+8,bz+8)==region)footprintSet.Add(new Vector2Int(bx,bz));
                        break;
                    }
                }
            }
            foreach(var a in footprintSet)if(a!=footprint)footprints.Add(a);
            footprints.Sort((a,b)=>{int c=a.x.CompareTo(b.x);return c!=0?c:a.y.CompareTo(b.y);});
            footprints.Add(footprint); // open the mouth only after the side walls
        }
        internal float Density(float x,float y,float z) {
            if(modules==null||modules.Length==0)return 100f;
            float dx=x-target.x,dz=z-target.z;
            // A very short port overlap, not a shaft: the bottom port intersects
            // the selected baked void and the top port opens through the terrain.
            float port=Mathf.Sqrt(dx*dx+dz*dz)-CaveModuleAsset.PortDiameter*.5f*HorizontalScale;
            if(y<target.y)return Mathf.Max(port,target.y-1.5f-y);
            if(y>=surfaceY)return port;
            if(dx < -left||dx>right||dz < -back||dz>front)return 100f;
            int index=Mathf.Clamp(Mathf.FloorToInt((y-target.y)/moduleHeight),0,modules.Length-1);
            float localY=(y-target.y-index*moduleHeight)*50f/moduleHeight-25f;
            Slice(y,out float cx,out float cz,out float l,out float r,out float b,out float f);
            dx-=cx;dz-=cz;
            // Return positive rock beyond the shifted module domain. Do not
            // clamp to an air voxel at its edge or introduce a primitive shaft.
            if(dx< -l||dx>r||dz< -b||dz>f)return 100f;
            float localX=ToLocal(dx,l,r),localZ=ToLocal(dz,b,f);
            float value=modules[index].Sample(new Vector3(localX,localY,localZ));
            // Multi-port halls are allowed. Seal only unused horizontal faces
            // inside the module, not the hall itself or its vertical ports.
            value=Mathf.Max(value,Mathf.Max(Mathf.Abs(localX)-22f,Mathf.Abs(localZ)-22f));
            return value*Mathf.Min(HorizontalScale,moduleHeight/50f);
        }
    }

    public sealed partial class UndergroundCaveWorld {
        [Header("Surface entrances (modular Density)")]
        [Tooltip("One candidate per 200 x 250 m region; connected to an existing cave. Requires experimentalImportCaveDensity.")]
        public bool surfaceEntrances=true;
        [Min(32f)] public float entranceLoadRadius=180f;
        [Min(48f)] public float entranceUnloadRadius=260f;
        [Min(1f)] public float entrancePrewarmRadius=45f;
        [Min(20f)] public float entranceMaxDepth=115f;
        [Min(0.2f)] public float entranceWorkInterval=0.65f;
        internal const int EntranceRegionX=200, EntranceRegionZ=250;
        internal bool SurfaceEntrancesEnabled => surfaceEntrances && experimentalImportCaveDensity && isActiveAndEnabled && material;
        readonly Dictionary<Vector2Int,SurfaceEntrance> entrancePlans=new Dictionary<Vector2Int,SurfaceEntrance>();
        readonly Dictionary<Vector2Int,float> entranceRetry=new Dictionary<Vector2Int,float>();
        readonly Dictionary<(Mesh,int),int> entranceModuleScores=new Dictionary<(Mesh,int),int>();
        readonly List<(SurfaceEntrance.Module module,int score)> entranceCandidates=new List<(SurfaceEntrance.Module,int)>();
        readonly List<List<SurfaceEntrance.Module>> dedicatedEntranceGroups=new List<List<SurfaceEntrance.Module>>();
        bool entranceCandidatesReady,warnedEntranceModules;
        // Score connected interior volume, not the number of exits in the mask.
        // The same horizontal-face caps as runtime sampling are applied here.
        int EntranceModuleScore(Variant variant,byte[] bytes) {
            var up=Vector3Int.RoundToInt(Quaternion.Inverse(variant.rotation)*Vector3.up);
            int axis=up.x!=0?0:up.y!=0?1:2;
            var key=(variant.mesh,axis);
            if(entranceModuleScores.TryGetValue(key,out int result))return result;
            int stride=axis==0?1:axis==1?51:51*51;
            int center=25+51*(25+51*25),start=center-25*stride,end=center+25*stride;
            bool Air(int i) {
                int x=i%51,y=(i/51)%51,z=i/(51*51);
                if((axis!=0&&(x<=3||x>=47))||(axis!=1&&(y<=3||y>=47))||(axis!=2&&(z<=3||z>=47)))return false;
                return SurfaceEntrance.Module.Read(bytes,i)<-.45f;
            }
            if(!Air(start)||!Air(end)){entranceModuleScores[key]=0;return 0;}
            var queue=new int[51*51*51];var seen=new bool[queue.Length];int head=0,tail=0,wide=0;
            bool connected=false;
            void Add(int i) { if(!seen[i]&&Air(i)){seen[i]=true;queue[tail++]=i;} }
            Add(start);
            while(head<tail) {
                int i=queue[head++];if(i==end)connected=true;
                // Mesh-only density bakes saturate at +/-3 m. Measure actual
                // interior width from air signs instead of requiring d < -3.5.
                int px=i%51,py=(i/51)%51,pz=i/(51*51);
                if(px>=4&&px<=46&&py>=4&&py<=46&&pz>=4&&pz<=46&&
                   Air(i-4)&&Air(i+4)&&Air(i-204)&&Air(i+204)&&Air(i-10404)&&Air(i+10404))wide++;
                int x=i%51,y=(i/51)%51,z=i/(51*51);
                if(x>0)Add(i-1);if(x<50)Add(i+1);if(y>0)Add(i-51);if(y<50)Add(i+51);
                if(z>0)Add(i-2601);if(z<50)Add(i+2601);
            }
            int score=connected?wide:0;
            entranceModuleScores[key]=score;return score;
        }
        void BuildEntranceCandidates() {
            if(entranceCandidatesReady)return;
            entranceCandidatesReady=true;
            // Require both vertical ports, but allow other ports. This admits
            // the real halls, gallery intersections and cathedral modules.
            for(int mask=0;mask<64;mask++) {
                if((mask&12)!=12)continue;
                foreach(var v in variants[mask]) {
                    if(!densityCache.TryGetValue(v.mesh,out var b))continue;
                    int score=EntranceModuleScore(v,b);
                    if(score==0)continue;
                    entranceCandidates.Add((new SurfaceEntrance.Module(v.mesh,v.rotation,b),score));
                }
            }
            // Dedicated designs have their own pool: never discard a smaller
            // grotto simply because a cathedral has a higher volume score.
            var groups=new Dictionary<Mesh,List<SurfaceEntrance.Module>>();
            foreach(var v in dedicatedEntranceVariants) {
                if(!densityCache.TryGetValue(v.mesh,out var bytes)||EntranceModuleScore(v,bytes)==0)continue;
                if(!groups.TryGetValue(v.mesh,out var group)) {
                    group=new List<SurfaceEntrance.Module>();groups.Add(v.mesh,group);dedicatedEntranceGroups.Add(group);
                }
                group.Add(new SurfaceEntrance.Module(v.mesh,v.rotation,bytes));
            }
            dedicatedEntranceGroups.Sort((a,b)=>string.CompareOrdinal(a[0].mesh.name,b[0].mesh.name));
            if(dedicatedEntranceGroups.Count>0)Debug.Log($"[CaveExpansion] {dedicatedEntranceGroups.Count} dedicated entrance designs passed baked density validation.");
            entranceCandidates.Sort((a,b)=>b.score.CompareTo(a.score));
            Debug.Log($"[CaveEntrances V4] Library: {entranceCandidates.Count} eligible rotations, {entranceModuleScores.Count} baked mesh/axis checks. Wide connected chambers required.");
        }
        bool ConfigureEntranceModules(SurfaceEntrance entry) {
            BuildEntranceCandidates();
            if(entranceCandidates.Count==0&&dedicatedEntranceGroups.Count==0) {
                if(!warnedEntranceModules) { warnedEntranceModules=true;Debug.LogError("[CaveEntrances V4] No baked wide module with connected opposite ports. No primitive shaft fallback."); }
                return false;
            }
            entry.EnableBend();
            int count=Mathf.Max(1,Mathf.RoundToInt((entry.surfaceY-entry.target.y)/50f));
            // Use the largest chamber variants first; try several distinct
            // rotations when a region edge compresses the authored shape.
            int pool=entranceCandidates.Count==0?0:1;
            int threshold=pool==0?0:Mathf.Max(1,entranceCandidates[0].score*2/3);
            while(pool<entranceCandidates.Count&&entranceCandidates[pool].score>=threshold)pool++;
            int dedicatedAttempts=dedicatedEntranceGroups.Count*2;
            int oldAttempts=Mathf.Min(12,entranceCandidates.Count);
            int attempts=dedicatedAttempts+oldAttempts;
            for(int attempt=0;attempt<attempts;attempt++) {
                var pieces=new SurfaceEntrance.Module[count];
                for(int i=0;i<count;i++) {
                    uint h=Hash(new Vector3Int(entry.footprint.x,i,entry.footprint.y),19373);
                    if(attempt<dedicatedAttempts) {
                        int groupCount=dedicatedEntranceGroups.Count;
                        var group=dedicatedEntranceGroups[(int)((h+(uint)attempt)%(uint)groupCount)];
                        int yaw=(int)(((h/((uint)groupCount))+(uint)(attempt/groupCount))%(uint)group.Count);
                        pieces[i]=group[yaw];
                    } else {
                        int oldAttempt=attempt-dedicatedAttempts;
                        int choice=oldAttempt<oldAttempts-2?(int)((h+(uint)oldAttempt)%(uint)pool):oldAttempt-(oldAttempts-2);
                        pieces[i]=entranceCandidates[Mathf.Clamp(choice,0,entranceCandidates.Count-1)].module;
                    }
                }
                entry.SetModules(pieces);
                bool OriginalRockAt(int y) {
                    // The imported field is a union with the original cave network.
                    // Validate the blocking cross-section against that network as well.
                    for(int dz=-3;dz<=3;dz++)for(int dx=-3;dx<=3;dx++) {
                        if(dx*dx+dz*dz>9)continue;
                        var state=SampleWorldDensity(new Vector3(entry.target.x+dx,y,entry.target.z+dz),out float original);
                        if(state!=DensityStatus.Outside&&(state!=DensityStatus.Known||original<=.2f))return false;
                    }
                    return true;
                }
                if(!entry.VerifyBlockedShaft(OriginalRockAt)||!entry.WorldPathConnected(true))continue;
                entry.Configure(pieces);
                var names=new List<string>();
                foreach(var m in pieces) {
                    int slot=System.Array.IndexOf(meshes,m.mesh);
                    names.Add($"slot {slot}: {m.mesh.name} mask={(slot>=0&&slot<masks.Length?masks[slot]:0)}");
                }
                Debug.Log($"[CaveEntrances V4] Verified connected chamber at {entry.target}: {string.Join("; ",names)}; 8m-wide room on 1m grid; bend={entry.BendDistance:F1}m; blocked original shaft at Y={entry.BlockedShaftY}; columns={entry.footprints.Count}");
                return true;
            }
            Debug.LogWarning($"[CaveEntrances V4] No wide connected modular chain at {entry.target}; no shaft fallback.");
            return false;
        }
        internal bool TryCachedEntranceFootprint(Vector2Int footprint,out SurfaceEntrance entry) {
            CheckEntranceConfig();
            var region=EntranceRegion(footprint.x+8,footprint.y+8);
            return entrancePlans.TryGetValue(region,out entry)&&entry!=null&&entry.ContainsFootprint(footprint);
        }
        int entrancePlanSeed; float entrancePlanRoof,entrancePlanDepth; bool entrancePlanConfig;
        public int PlannedSurfaceEntrances { get { int n=0;foreach(var e in entrancePlans.Values)if(e!=null)n++;return n; } }
        internal static Vector2Int EntranceRegion(float x,float z)=>new Vector2Int(Mathf.FloorToInt(x/EntranceRegionX),Mathf.FloorToInt(z/EntranceRegionZ));
        void CheckEntranceConfig() {
            if(entrancePlanConfig && entrancePlanSeed==seed && entrancePlanRoof==roofClearance && entrancePlanDepth==entranceMaxDepth)return;
            entrancePlanConfig=true;entrancePlanSeed=seed;entrancePlanRoof=roofClearance;entrancePlanDepth=entranceMaxDepth;
            entrancePlans.Clear();entranceRetry.Clear();
        }
        internal bool TryCachedEntrance(Vector2Int region,out SurfaceEntrance entry) {
            CheckEntranceConfig();return entrancePlans.TryGetValue(region,out entry);
        }
        internal bool EntranceCanPlan(Vector2Int region) {
            CheckEntranceConfig();return !entranceRetry.TryGetValue(region,out float retry)||Time.unscaledTime>=retry;
        }
        // Returns false only for a deferred/unready region. A null plan is a
        // resolved region with no suitable connected void within the depth cap.
        internal bool TryPlanEntrance(Vector2Int region,out SurfaceEntrance entry) {
            entry=null;if(!SurfaceEntrancesEnabled||variants[0]==null)return false;
            CheckEntranceConfig();if(entrancePlans.TryGetValue(region,out entry))return true;
            if(!EntranceCanPlan(region))return false;
            using var timing=Unlimited.DigTiming.Measure("caveEntrancePlan");
            if(!FindEntrance(region,out entry)) {
                if(entranceRetry.Count>=2048)entranceRetry.Clear();
                entranceRetry[region]=Time.unscaledTime+2f;return false;
            }
            if(entrancePlans.Count>=8192)entrancePlans.Clear();
            if(entry!=null&&!ConfigureEntranceModules(entry))entry=null;
            entranceRetry.Remove(region);entrancePlans[region]=entry;
            if(entry!=null) Debug.Log($"[CaveEntrances] plan region={region}; mouth=({entry.target.x:F0},{entry.surfaceY:F1},{entry.target.z:F0}); target={entry.target}; depth={entry.surfaceY-entry.target.y:F1}m; modules={entry.modules.Length}; patches={entry.footprints.Count}; geometry=bent-module-v4");
            else Debug.Log($"[CaveEntrances] no suitable cave in region={region}");
            return true;
        }
        static bool TryEntranceHeight(Terrain[] terrains,float x,float z,out float height) {
            Terrain best=null;height=0;
            foreach(var t in terrains) {
                if(!t||!t.isActiveAndEnabled||!t.drawHeightmap||!t.terrainData)continue;
                var d=t.terrainData;var o=t.GetPosition();var s=d.size;
                if(s.x!=WorldCoordinates.TileSize||s.z!=WorldCoordinates.TileSize||d.holesResolution<WorldCoordinates.TileSize||d.heightmapResolution!=d.holesResolution+1)continue;
                if(x<o.x||z<o.z||x>o.x+s.x||z>o.z+s.z)continue;
                if(!best||d.heightmapResolution>best.terrainData.heightmapResolution)best=t;
            }
            if(!best)return false;
            var p=best.GetPosition();var data=best.terrainData;
            height=p.y+data.GetInterpolatedHeight((x-p.x)/data.size.x,(z-p.z)/data.size.z);
            return !float.IsNaN(height)&&!float.IsInfinity(height);
        }
        bool FindEntrance(Vector2Int region,out SurfaceEntrance entry) {
            entry=null;var terrains=Terrain.activeTerrains;
            // 20 cave columns per region. A seed-dependent permutation visits
            // all 20 exactly once (7 is coprime to 20), including negative XZ.
            uint hash=Hash(new Vector3Int(region.x,0,region.y),19371);
            int first=(int)(hash%20u);
            for(int i=0;i<20;i++) {
                int index=(first+7*i)%20;
                int cx=region.x*4+index%4,cz=region.y*5+index/4;
                float ox=cx*50f,oz=cz*50f, min=float.PositiveInfinity;
                // Require final-resolution terrain, including neighbours used
                // by the original cave edge resolver. Never choose a different
                // entrance simply because a tile has not finished streaming.
                for(int z=-1;z<=2;z++)for(int x=-1;x<=2;x++) {
                    if(!TryEntranceHeight(terrains,ox+x*50,oz+z*50,out _))return false;
                }
                for(int z=0;z<=2;z++)for(int x=0;x<=2;x++) {
                    if(!TryEntranceHeight(terrains,ox+x*25,oz+z*25,out float h))return false;
                    min=Mathf.Min(min,h);
                }
                int top=Mathf.FloorToInt((min-roofClearance)/50f)-1;
                // Patch centres on the 16 m grid, safely inside this module.
                var centres=new List<Vector2Int>(4);
                int x0=Mathf.CeilToInt((ox+12-8)/16f),x1=Mathf.FloorToInt((ox+38-8)/16f);
                int z0=Mathf.CeilToInt((oz+12-8)/16f),z1=Mathf.FloorToInt((oz+38-8)/16f);
                for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)centres.Add(new Vector2Int(x*16+8,z*16+8));
                centres.Sort((a,b)=>{
                    float da=(a.x-ox-25)*(a.x-ox-25)+(a.y-oz-25)*(a.y-oz-25),db=(b.x-ox-25)*(b.x-ox-25)+(b.y-oz-25)*(b.y-oz-25);
                    int c=da.CompareTo(db);if(c!=0)return c;c=a.x.CompareTo(b.x);return c!=0?c:a.y.CompareTo(b.y);
                });
                // Two uppermost safe layers suffice for a short entrance;
                // empty cells are skipped, never turned into artificial caves.
                for(int cy=top;cy>=top-1;cy--) {
                    var cell=new Vector3Int(cx,cy,cz);
                    var status=ResolveDensityCell(cell,out Variant v);
                    if(status==DensityStatus.Unloaded)return false;
                    if(status!=DensityStatus.Known||!densityCache.ContainsKey(v.mesh))continue;
                    var inv=Quaternion.Inverse(v.rotation);var center=(Vector3)cell*50+Vector3.one*25;
                    bool Air(Vector3 p,float clearance) {
                        var local=inv*(p-center)+Vector3.one*25;
                        return TryBakedDensity(v.mesh,local,out float d)&&d<=-clearance;
                    }
                    // Pick the highest reachable point with real clearance in
                    // the authored/baked tunnel, not merely the module centre.
                    for(int y=cy*50+44;y>=cy*50+6;y--)foreach(var c in centres) {
                        var p=new Vector3(c.x,y,c.y);
                        if(!Air(p,1.35f)||!Air(p+Vector3.down,0.55f)||!Air(p+Vector3.up,0.35f))continue;
                        if(!Air(p+Vector3.right,.2f)||!Air(p+Vector3.left,.2f)||!Air(p+Vector3.forward,.2f)||!Air(p+Vector3.back,.2f))continue;
                        if(!TryEntranceHeight(terrains,p.x,p.z,out float surface))return false;
                        if(surface-y>Mathf.Max(20f,entranceMaxDepth)||surface-y<5f)continue;
                        entry=new SurfaceEntrance(region,p,surface,Hash(cell,19372));return true;
                    }
                }
            }
            return true;
        }
        public string NearestSurfaceEntrance {
            get {
                if(!player)return "Waiting for player";
                var p=player.position;var region=EntranceRegion(p.x,p.z);SurfaceEntrance best=null;float distance=float.PositiveInfinity;
                for(int z=-2;z<=2;z++)for(int x=-2;x<=2;x++) {
                    if(!entrancePlans.TryGetValue(region+new Vector2Int(x,z),out var e)||e==null)continue;
                    float d=e.HorizontalDistanceSquared(p);if(d>=distance)continue;distance=d;best=e;
                }
                return best==null?"No nearby planned entrance":$"X {best.target.x:F0}, Y {best.surfaceY:F1}, Z {best.target.z:F0} — {Mathf.Sqrt(distance):F0} m horizontally";
            }
        }
        internal bool TryEntrancePrewarm(Vector3 position,out Vector3 target) {
            target=position;if(!SurfaceEntrancesEnabled)return false;
            CheckEntranceConfig();var region=EntranceRegion(position.x,position.z);float best=Mathf.Max(1f,entrancePrewarmRadius);best*=best;bool found=false;
            // No planning or terrain queries in the cave streamer's hot path.
            for(int z=-1;z<=1;z++)for(int x=-1;x<=1;x++) {
                if(!entrancePlans.TryGetValue(region+new Vector2Int(x,z),out var e)||e==null)continue;
                if(Mathf.Abs(position.y-e.surfaceY)>22f)continue;
                float d=e.HorizontalDistanceSquared(position);if(d>best)continue;
                best=d;target=e.target;found=true;
            }
            return found;
        }
    }
}
