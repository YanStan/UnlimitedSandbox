using UnityEngine;
using UnityEngine.InputSystem;
using Unlimited.Items;

namespace Unlimited.HybridWorld
{
    // Immutable geology, evaluated at the same metre-centred cells as GridBrush.
    // No mesh/voxel allocations, GameObjects, or per-chunk generation. The
    // shader in Materials/WorldOre.hlsl implements the exact integer function.
    public static class WorldOre
    {
        const int RegionSize=14;
        // Match the HLSL exactly. Iron is still confined to 110m+ and
        // replaces only stone; the other three ore fields are unchanged.
        const uint IronRegionChance=128u;
        const float IronRadius=5.5f, IronMinimumDepth=110f;
        const float IronPatchScale=1.5f;
        static int worldSeed=12345;
        public const float ObsidianMinimumDepth=160f;
        // Salted 6m patches: 341 / 1024 = 33.30% of natural rock.
        // Domain warp breaks planar seams. Same math in WorldOre.hlsl.
        const uint MagmaSalt=0xA6DB7E29u, ObsidianSalt=0xB917C645u;
        static readonly Material[] dropMaterials=new Material[5];
        static bool texturesReady;
        // Step84 diagnostic only: the ore overlay has its own shader uniform.
        // Keep texturesReady and every CPU geology/depth query intact.
        static bool visualsOff84;
        static int inputFrame84=-1;

        static void HandleVisualTest84()
        {
            if(inputFrame84==Time.frameCount)return;
            inputFrame84=Time.frameCount;
            var kb=Keyboard.current;
            if(kb==null || !kb.oKey.wasPressedThisFrame ||
               !(kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) ||
               !(kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed))return;
            if(!texturesReady || Unlimited.WorldStartupGate.Loading)
            {
                InventoryRuntime.BuildMessage("Ore test: wait for world to load");
                return;
            }
            using var timing=Unlimited.DigTiming.Measure("84.oreToggle");
            visualsOff84=!visualsOff84;
            // WorldOre.hlsl (latest Ironore2 patch):
            // UNITY_BRANCH if (_UnlimitedOreReady<0.5 || mode<-.5) return baseColor;
            // This bypasses all ore overlay math, including natural ore lookup
            // and the procedural reference texture in the pixel shader.
            // CPU queries, ore assets and the height atlas remain untouched.
            Shader.SetGlobalFloat("_UnlimitedOreReady",visualsOff84?0f:1f);
            string msg=(visualsOff84?"ORE SHADER OFF":"ORE SHADER ON")+
                " | shaderReady="+Shader.GetGlobalFloat("_UnlimitedOreReady");
            Unlimited.DigTiming.Count("84.oreSwitch",1);
            Unlimited.DigTiming.Note("[OreAB84] "+msg);
            Debug.Log("[OreAB84] "+msg);
            InventoryRuntime.BuildMessage(msg);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            worldSeed=12345; texturesReady=false; visualsOff84=false; inputFrame84=-1; nextGround=0; groundDirty=false;
            if(ground)Object.Destroy(ground);
            ground=null; groundCount=0; lastDepthState=-1; groundFormatWarning=false;
            System.Array.Clear(groundTiles,0,groundTiles.Length);
            System.Array.Clear(groundData,0,groundData.Length);
            System.Array.Clear(groundRefresh,0,groundRefresh.Length);
            TerrainCallbacks.heightmapChanged-=GroundHeightChanged;
            TerrainCallbacks.heightmapChanged+=GroundHeightChanged;
            Shader.SetGlobalFloat("_UnlimitedOreGroundCount",0f);
            Shader.SetGlobalFloat("_UnlimitedDeepOreCeiling",-1e9f);
            for(int i=0;i<dropMaterials.Length;i++)dropMaterials[i]=null;
            Shader.SetGlobalFloat("_UnlimitedOreReady",0f);
        }
        internal static void Initialize(int seed)
        {
            worldSeed=seed;
            uint bits=unchecked((uint)seed);
            // Float halves preserve every bit on the CPU and shader, including negative seeds.
            Shader.SetGlobalVector("_UnlimitedOreSeed",new Vector4(bits&65535u,bits>>16,0,0));
            if(texturesReady)return;
            var coal=Resources.Load<Texture2D>("UnlimitedOres/Coal");
            var copper=Resources.Load<Texture2D>("UnlimitedOres/Copper");
            var tin=Resources.Load<Texture2D>("UnlimitedOres/Tin");
            // The current HLSL draws the mineral reference procedurally.
            // Legacy PNG resources may be omitted without disabling geology.
            if(coal)Shader.SetGlobalTexture("_UnlimitedCoalOre",coal);
            if(copper)Shader.SetGlobalTexture("_UnlimitedCopperOre",copper);
            if(tin)Shader.SetGlobalTexture("_UnlimitedTinOre",tin);
            texturesReady=true;
            Shader.SetGlobalFloat("_UnlimitedOreReady",visualsOff84?0f:1f);
        }
        static int FloorDiv(int a,int b)=>a>=0?a/b:-(-(a+1)/b)-1;

        static uint Hash(int x,int y,int z,int seed)
        {
            unchecked {
                uint h=(uint)seed^0x35A17C91u;
                h=(h^(uint)x)*16777619u; h=(h^(uint)y)*16777619u; h=(h^(uint)z)*16777619u;
                h^=h>>16; h*=0x7feb352du; h^=h>>15; h*=0x846ca68bu; h^=h>>16;
                return h;
            }
        }
        // Each 14 m region contains an irregular elongated cluster (or no vein).
        // The regions deliberately do not align with 16 m density or 50 m cave
        // chunks. Larger/denser coal clusters, medium copper, small rare tin.
        public static ItemId At(Vector3Int cell,int seed) => AtPosition(cell,seed);
        static ItemId AtPosition(Vector3 pos,int seed)
        {
            int rx=Mathf.FloorToInt(pos.x/14f),ry=Mathf.FloorToInt(pos.y/14f),rz=Mathf.FloorToInt(pos.z/14f);
            uint h=Hash(rx,ry,rz,seed),roll=h&255u;
            if(roll>=240u)return ItemId.None;
            int kind=roll<96u?1:roll<168u?2:3,axis=(int)((h>>8)%3u);
            float x=pos.x-rx*14-(axis==0?7:6+(int)((h>>10)%3u));
            float y=pos.y-ry*14-(axis==1?7:6+(int)((h>>14)%3u));
            float z=pos.z-rz*14-(axis==2?7:6+(int)((h>>18)%3u));
            float d=Mathf.Sqrt(x*x*(axis==0?1:3)+y*y*(axis==1?1:3)+z*z*(axis==2?1:3));
            float rough=.35f*Mathf.Sin(x*2.3f+y*1.7f)*Mathf.Sin(z*2.1f-y*1.3f);
            if(d>=Mathf.Sqrt(kind==1?24f:kind==2?16f:12f)+rough)return ItemId.None;
            return (ItemId)((int)ItemId.CoalOre+kind-1);
        }
        // Independent salted iron veins fill only ordinary stone at depth; existing
        // coal/copper/tin regions and their size/frequency remain unchanged.
        static bool IronRegion(Vector3 pos,int seed) {
            // Enlarge all three world-space dimensions of the iron clusters.
            // Scaling the domain, including its spacing, keeps the irregular
            // cluster inside its region with no clipping on region boundaries.
            pos/=IronPatchScale;
            // Continuous 3D domain warp removes globally ore-free planes at
            // the 14m region boundaries (especially flat cave-module floors).
            // Depth is evaluated against the ORIGINAL unwarped position.
            pos+=new Vector3(3.2f*Mathf.Sin(pos.y*.16f+pos.z*.19f),
                3.2f*Mathf.Sin(pos.x*.19f+pos.z*.13f),
                3.2f*Mathf.Sin(pos.x*.14f-pos.y*.18f));
            int rx=Mathf.FloorToInt(pos.x/14f),ry=Mathf.FloorToInt(pos.y/14f),rz=Mathf.FloorToInt(pos.z/14f);
            uint h=Hash(rx,ry,rz,seed^unchecked((int)0x6F2C91B5u));
            if((h&255u)>=IronRegionChance)return false;
            int axis=(int)((h>>8)%3u);
            float x=pos.x-rx*14-(axis==0?7:6+(int)((h>>10)%3u));
            float y=pos.y-ry*14-(axis==1?7:6+(int)((h>>14)%3u));
            float z=pos.z-rz*14-(axis==2?7:6+(int)((h>>18)%3u));
            float d=Mathf.Sqrt(x*x*(axis==0?1:3)+y*y*(axis==1?1:3)+z*z*(axis==2?1:3));
            float rough=.35f*Mathf.Sin(x*2.3f+y*1.7f)*Mathf.Sin(z*2.1f-y*1.3f);
            return d<IronRadius+rough;
        }
        static Vector3 DeepWarp(Vector3 p)=>p+new Vector3(
            1.6f*Mathf.Sin(p.y*.31f+p.z*.23f),
            1.6f*Mathf.Sin(p.x*.27f-p.z*.35f),
            1.6f*Mathf.Sin(p.x*.29f+p.y*.21f));
        static bool MagmaRegion(Vector3 p,int seed)
        {
            p=DeepWarp(p)/6f;
            return (Hash(Mathf.FloorToInt(p.x),Mathf.FloorToInt(p.y),Mathf.FloorToInt(p.z),
                seed^unchecked((int)MagmaSalt))&1023u)<341u;
        }
        static bool ObsidianRegion(Vector3 p,int seed)
        {
            // Independent wider warp removes world-aligned ore-free planes,
            // including vertical module walls at region boundaries.
            p/=1.25f;
            p+=new Vector3(4.2f*Mathf.Sin(p.y*.16f+p.z*.19f),
                4.2f*Mathf.Sin(p.x*.19f+p.z*.13f),
                4.2f*Mathf.Sin(p.x*.14f-p.y*.18f));
            int rx=Mathf.FloorToInt(p.x/14f),ry=Mathf.FloorToInt(p.y/14f),rz=Mathf.FloorToInt(p.z/14f);
            uint h=Hash(rx,ry,rz,seed^unchecked((int)ObsidianSalt));
            if((h&255u)>=160u)return false;
            int axis=(int)((h>>8)%3u);
            float x=p.x-rx*14-(axis==0?7:6+(int)((h>>10)%3u));
            float y=p.y-ry*14-(axis==1?7:6+(int)((h>>14)%3u));
            float z=p.z-rz*14-(axis==2?7:6+(int)((h>>18)%3u));
            float d=Mathf.Sqrt(x*x*(axis==0?1:3)+y*y*(axis==1?1:3)+z*z*(axis==2?1:3));
            float rough=.35f*Mathf.Sin(x*2.3f+y*1.7f)*Mathf.Sin(z*2.1f-y*1.3f);
            return d<5.5f+rough;
        }
        public static bool MagmaAtDepth(Vector3 p,int seed,float depth)=>
            depth>=ObsidianMinimumDepth && MagmaRegion(p,seed);

        // Explicit-depth deterministic helper for editor tests; public old geological
        // probe is preserved for the pre-existing ore distribution audit.
        public static ItemId AtDepth(Vector3 pos,int seed,float depth) {
            if(depth>=ObsidianMinimumDepth){
                if(MagmaRegion(pos,seed))return ItemId.None;
                if(ObsidianRegion(pos,seed))return ItemId.ObsidianOre;
            }
            var ore=AtPosition(pos,seed);
            if(ore==ItemId.CopperOre && depth<50f)ore=ItemId.None;
            return ore==ItemId.None && depth>=IronMinimumDepth && IronRegion(pos,seed)?ItemId.IronOre:ore;
        }
        static ItemId AtWorld(Vector3 pos) {
            if(!texturesReady)return ItemId.None;
            if(HasDepth(pos,ObsidianMinimumDepth)){
                if(MagmaRegion(pos,worldSeed))return ItemId.None;
                if(ObsidianRegion(pos,worldSeed))return ItemId.ObsidianOre;
            }
            var ore=AtPosition(pos,worldSeed);
            if(ore!=ItemId.CopperOre && ore!=ItemId.None)return ore;
            if(ore==ItemId.CopperOre && HasDepth(Vector3Int.FloorToInt(pos+Vector3.one*.5f),50f))return ore;
            return IronRegion(pos,worldSeed) && HasDepth(pos,IronMinimumDepth)?ItemId.IronOre:ItemId.None;
        }
        internal static ItemId At(Vector3Int cell) => AtWorld(cell);
        static Texture2DArray ground;
        static readonly Terrain[] groundTiles=new Terrain[9];
        static readonly TerrainData[] groundData=new TerrainData[9];
        static readonly Vector3[] groundOrigins=new Vector3[9], groundSizes=new Vector3[9];
        static readonly bool[] groundRefresh=new bool[9];
        static readonly Vector4[] groundBounds=new Vector4[9];
        static readonly float[] groundPixels=new float[129*129];
        static readonly float[][] groundCache=new float[9][];
        static readonly float[] groundMax=new float[9];
        static int groundCount;
        static float nextGround;
        static int lastDepthState=-1;
        static bool groundFormatWarning;
        static void GroundHeightChanged(Terrain tile,RectInt region,bool synched) {
            for(int i=0;i<groundTiles.Length;i++)
                if(groundTiles[i]==tile)groundRefresh[i]=true;
        }
        internal static void UpdateGround(Vector3 position) {
            // Existing caller runs every frame. Handle input even on frames
            // on which the regular 0.5s depth atlas refresh is throttled.
            // Legacy ore A/B profiler disabled.
            Unlimited.DigTiming.StartupState("84.oreVisualsOff",visualsOff84?1:0);
            Unlimited.DigTiming.StartupState("84.oreShaderReady",texturesReady && !visualsOff84?1:0);
            Unlimited.DigTiming.StartupState("84.oreAtlasTiles",groundCount);
            if(Time.unscaledTime<nextGround)return;
            using var timing84=Unlimited.DigTiming.Measure("84.oreGroundUpdate");
            nextGround=Time.unscaledTime+0.5f;
            if(!SystemInfo.SupportsTextureFormat(TextureFormat.RFloat)||!SystemInfo.supports2DArrayTextures) {
                if(!groundFormatWarning) {
                    groundFormatWarning=true;
                    Debug.LogWarning("[WorldOre] Depth atlas unavailable: RFloat or texture arrays unsupported. Deep ores cannot be evaluated on this device.");
                }
                return;
            }
            var tiles=Terrain.activeTerrains;
            System.Array.Sort(tiles,(a,b)=>TileDistance(a,position).CompareTo(TileDistance(b,position)));
            int count=0;
            foreach(var t in tiles) {
                if(!t||!t.terrainData||!t.drawHeightmap)continue;
                if(count==9)break;
                var o=t.GetPosition();var size=t.terrainData.size;
                var bounds=new Vector4(o.x,o.z,size.x,size.z);
                if(!ground) {ground=new Texture2DArray(129,129,9,TextureFormat.RFloat,false,true);ground.wrapMode=TextureWrapMode.Clamp;ground.filterMode=FilterMode.Bilinear;}
                if(groundTiles[count]!=t || groundData[count]!=t.terrainData ||
                    groundBounds[count]!=bounds || groundOrigins[count]!=o || groundSizes[count]!=size || groundRefresh[count]) {
                    using var tileTiming84=Unlimited.DigTiming.Measure("84.oreGroundTile");
                    Unlimited.DigTiming.Count("84.oreGroundRefreshedTile",1);
                    using(Unlimited.DigTiming.Measure("84.oreGroundSample"))
                    {
                        float maximum=float.NegativeInfinity;
                        for(int z=0;z<129;z++)for(int x=0;x<129;x++){
                            float h=o.y+t.terrainData.GetInterpolatedHeight(x/128f,z/128f);
                            groundPixels[z*129+x]=h;maximum=Mathf.Max(maximum,h);
                        }
                        groundMax[count]=maximum;
                    }
                    if(groundCache[count]==null)groundCache[count]=new float[129*129];
                    System.Array.Copy(groundPixels,groundCache[count],groundPixels.Length);
                    ground.SetPixelData(groundPixels,0,count);groundTiles[count]=t;groundBounds[count]=bounds;
                    groundData[count]=t.terrainData;groundOrigins[count]=o;groundSizes[count]=size;groundRefresh[count]=false;
                    groundDirty=true;
                }
                count++;
            }
            // Invalidate slots beyond the active count so recycled MapMagic
            // tiles cannot resurrect an old or already replaced heightfield.
            for(int i=count;i<groundTiles.Length;i++){groundTiles[i]=null;groundData[i]=null;}
            if(groundDirty){
                using(Unlimited.DigTiming.Measure("84.oreGroundApply"))ground.Apply(false,false);
                groundDirty=false;
            }
            if(ground)Shader.SetGlobalTexture("_UnlimitedOreGround",ground);
            Shader.SetGlobalVectorArray("_UnlimitedOreGroundBounds",groundBounds);
            groundCount=count;
            Unlimited.DigTiming.StartupState("84.oreAtlasTiles",groundCount);
            Shader.SetGlobalFloat("_UnlimitedOreGroundCount",count);
            // Cheap conservative shader rejection for all fragments ABOVE
            // the highest possible deep-ore plane on the active atlas.
            float ceiling=-1e9f;
            for(int i=0;i<count;i++)ceiling=Mathf.Max(ceiling,groundMax[i]-ObsidianMinimumDepth);
            Shader.SetGlobalFloat("_UnlimitedDeepOreCeiling",ceiling);
            ReportIronDepth(position);
        }
        static bool HasDepth(Vector3 position,float minimumDepth) =>
            TryGroundHeight(position,out float height) && height-position.y>=minimumDepth;
        static bool TryGroundHeight(Vector3 position,out float height) {
            height=0f;
            for(int i=0;i<groundCount;i++) {
                var b=groundBounds[i];
                float u=(position.x-b.x)/b.z,v=(position.z-b.y)/b.w;
                if(u<0||u>1||v<0||v>1)continue;
                float x=u*128,z=v*128; int ix=Mathf.FloorToInt(x),iz=Mathf.FloorToInt(z);
                int nx=Mathf.Min(ix+1,128),nz=Mathf.Min(iz+1,128); var a=groundCache[i];
                height=Mathf.Lerp(Mathf.Lerp(a[iz*129+ix],a[iz*129+nx],x-ix),Mathf.Lerp(a[nz*129+ix],a[nz*129+nx],x-ix),z-iz);
                return true;
            }
            return false;
        }
        static void ReportIronDepth(Vector3 position) {
            bool ready=TryGroundHeight(position,out float surface);
            float depth=surface-position.y;
            int state=!ready?0:depth<IronMinimumDepth?1:2;
            if(state==lastDepthState)return;
            lastDepthState=state;
            if(!ready)Debug.LogWarning("[WorldOre] No depth atlas at player position "+position+"; waiting for terrain.");
            else Debug.Log($"[WorldOre] surface={surface:F1}m, playerY={position.y:F1}m, depth={depth:F1}m, iron={(state==2?"enabled":"requires 110m depth")}, seed={worldSeed}, heightTiles={groundCount}");
        }
        static bool groundDirty;
        static float TileDistance(Terrain t,Vector3 p) {
            if(!t||!t.terrainData)return float.MaxValue;
            var o=t.GetPosition();var s=t.terrainData.size;
            // Prefer the tile that actually covers the player column, not
            // just the closest centre (tiles may have different sizes).
            float x=Mathf.Max(o.x-p.x,Mathf.Max(0f,p.x-o.x-s.x));
            float z=Mathf.Max(o.z-p.z,Mathf.Max(0f,p.z-o.z-s.z));
            return x*x+z*z;
        }

        internal static Vector3Int CellAtHit(RaycastHit hit)
        {
            return Vector3Int.RoundToInt(GridBrush.Cell(hit.point-GridBrush.Face(hit.normal)*.01f));
        }
        static bool IsNaturalRockHit(RaycastHit hit,Material rendered)
        {
            if(!rendered || !rendered.shader)return false;
            // Only rock actually drawn by the natural ore shader. Placed
            // stone and forced debris materials do not become magma or ore.
            if(rendered.shader.name=="Unlimited/Rock V13")
                return !rendered.HasProperty("_UnlimitedOreMode") || rendered.GetFloat("_UnlimitedOreMode")==0f;
            return rendered.IsKeywordEnabled("UNLIMITED_DENSITY_DEEP_ROCK") &&
                HybridDensityPatchProbe.TryHitUv2(hit,out Vector2 depth) &&
                depth.y>=.5f && depth.x>=rendered.GetFloat("_DensityRockDepth");
        }
        internal static ItemId ResourceAtHit(RaycastHit hit,Material rendered)
        {
            return IsNaturalRockHit(hit,rendered)?AtWorld(hit.point-hit.normal.normalized*.01f):ItemId.None;
        }
        internal static bool MayHaveMagma(Vector3 position)=>texturesReady && HasDepth(position,ObsidianMinimumDepth-.3f);
        internal static bool IsMagmaAtHit(RaycastHit hit)
        {
            if(!texturesReady || !hit.collider)return false;
            var sample=hit.point-hit.normal.normalized*.01f;
            if(!HasDepth(sample,ObsidianMinimumDepth) || !MagmaRegion(sample,worldSeed))return false;
            var marker=hit.collider.GetComponent<DensityMaterialSurface>();
            if(marker && marker.PaintedAt(hit.triangleIndex))return false;
            Material drawn=marker?marker.RenderMaterialAt(hit.triangleIndex):null;
            if(!drawn){
                var renderer=hit.collider.GetComponent<Renderer>();
                if(!renderer)renderer=hit.collider.GetComponentInParent<Renderer>();
                if(renderer)drawn=renderer.sharedMaterial;
            }
            return IsNaturalRockHit(hit,drawn);
        }

        internal static Material DebrisMaterial(ItemId id,Material fallback)
        {
            if(!ItemCatalog.IsNaturalOre(id))return fallback;
            int i=id==ItemId.ObsidianOre?4:id==ItemId.IronOre?3:(int)id-(int)ItemId.CoalOre;
            if(!dropMaterials[i]){
                var source=Resources.Load<Material>("UnlimitedCaveRock");
                if(!source)return fallback;
                var material=new Material(source){name=ItemCatalog.Name(id)+" debris"};
                material.SetFloat("_UnlimitedOreMode",i+1);
                dropMaterials[i]=material;
            }
            return dropMaterials[i];
        }
    }
}
