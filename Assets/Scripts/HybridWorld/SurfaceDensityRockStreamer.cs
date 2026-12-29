using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unlimited.Items;

namespace Unlimited.HybridWorld
{
    [DisallowMultipleComponent]
    public sealed class SurfaceDensityRockStreamer : MonoBehaviour
    {
        [Header("Surface rocks only")]
        public bool generateRocks = true;
        [Min(12)] public float spacing = 24f;
        [Range(0,1)] public float frequency = .34f;
        [Range(32,400)] public float loadRadius = 160f;
        [Range(1,4)] public int buildsPerFrame = 1;
        [Range(.16f,.5f)] public float densityStep = SurfaceDensityRock.Step;
        [Range(0,60)] public float maxSlope = 32f;
        public int seed = 41367;
        internal const float RockScale = 4f;
        public int ActiveRocks => active.Count;
        readonly Dictionary<Vector2Int,SurfaceDensityRock> active = new Dictionary<Vector2Int,SurfaceDensityRock>();
        readonly Dictionary<Vector2Int,RockRecord> edits = new Dictionary<Vector2Int,RockRecord>();
        // Saved once per world, so mined rocks never reroll or regenerate.
        readonly Dictionary<Vector2Int,ItemId> starterRocks=new Dictionary<Vector2Int,ItemId>();
        global::PlayerController ownerPlayer;
        bool starterPlanned;
        readonly List<Vector2Int> queue=new List<Vector2Int>(), remove=new List<Vector2Int>();
        int queueIndex;
        Terrain[] terrains=Array.Empty<Terrain>();
        Camera cameraComponent;
        Material material,mistMaterial;
        string savePath, legacySavePath;
        float nextScan,nextSave;
        bool scanningReady;
        bool dirty,saveBlocked;
        Vector3 previous;
        [Serializable] sealed class RockRecord
        {
            public int x,z;
            public bool exhausted;
            // Missing/false in older JSON: preserve the exact old rock field
            // and anchor for previously mined or depleted boulders.
            public bool outcrop121;
            public ItemId resource;
            public List<SurfaceDensityRock.Cut> cuts=new List<SurfaceDensityRock.Cut>();
        }
        [Serializable] sealed class StarterRock
        {
            public int x,z;
            public ItemId resource;
        }
        [Serializable] sealed class RockSave
        {
            public int version=1;
            public List<RockRecord> rocks=new List<RockRecord>();
            public List<StarterRock> starter=new List<StarterRock>();
        }
        void Start()
        {
            // Resources reference ensures the shader survives player-build stripping.
            material=Resources.Load<Material>("UnlimitedSurfaceGravel");
            if(!material || !material.shader || !material.shader.isSupported)
            {
                Debug.LogError("[SurfaceRocks] Missing/unsupported UnlimitedSurfaceGravel material.");
                enabled=false; return;
            }
            var oreShader=Resources.Load<Shader>("UnlimitedSurfaceMiststone");
            var stone=Resources.Load<Material>("UnlimitedCaveRock");
            if(oreShader && oreShader.isSupported) {
                mistMaterial=new Material(oreShader){name="Surface Miststone Ore"};
                if(stone)mistMaterial.CopyPropertiesFromMaterial(stone);
            } else {
                var fallback=Shader.Find("Universal Render Pipeline/Lit");
                if(fallback) {
                    mistMaterial=new Material(fallback){name="Miststone fallback"};
                    mistMaterial.SetColor("_BaseColor",ItemCatalog.Tint(ItemId.MiststoneOre));
                }
                Debug.LogWarning("[SurfaceRocks] Miststone shader unsupported");
            }
            string sceneName=SceneManager.GetActiveScene().name;
            foreach(char c in Path.GetInvalidFileNameChars()) sceneName=sceneName.Replace(c,'_');
            string folder=Path.Combine(Application.persistentDataPath,"HybridWorld");
            legacySavePath=Path.Combine(folder,sceneName+"_SurfaceRocks_"+seed+".json");
            savePath=Path.Combine(folder,sceneName+"_SurfaceRocks_X4_"+seed+".json");
            LoadEdits();
        }
        void LateUpdate()
        {
            if(Unlimited.WorldStartupGate.Loading)return;
            if(!generateRocks) { if(active.Count>0) Clear(); scanningReady=false; return; }
            if(!cameraComponent || !cameraComponent.isActiveAndEnabled)
            {
                var player=FindFirstObjectByType<global::PlayerController>();
                if(player) cameraComponent=player.GetComponentInChildren<Camera>();
                if(!cameraComponent || !cameraComponent.isActiveAndEnabled) cameraComponent=Camera.main;
                if(!cameraComponent) return;
            }
            if(!ownerPlayer)ownerPlayer=FindFirstObjectByType<global::PlayerController>();
            Vector3 p=cameraComponent.transform.position;
            float interval=Mathf.Max(12,spacing), radius=Mathf.Clamp(loadRadius,32,400);
            if(ownerPlayer && !starterPlanned)PlanStarterRocks(ownerPlayer.HomePosition,interval);
            // Near home keep the entire starter ring in streaming range, even
            // when the inspector has a smaller custom load radius.
            float starterRadius=ownerPlayer && DistanceSquared(p,ownerPlayer.HomePosition)<=100f*100f?
                Mathf.Max(radius,200f):radius;
            float scanRadius=Mathf.Max(radius,starterRadius);
            if(!scanningReady || Time.unscaledTime>=nextScan || (new Vector2(p.x-previous.x,p.z-previous.z)).sqrMagnitude>interval*interval)
            {
                scanningReady=true; previous=p; nextScan=Time.unscaledTime+.5f;
                terrains=Terrain.activeTerrains;
                remove.Clear();
                foreach(var entry in active)
                {
                    var rock=entry.Value;
                    if(!rock||!rock.Terrain||!rock.Terrain.isActiveAndEnabled||!rock.Terrain.drawHeightmap||
                        DistanceSquared(p,rock.GroundPosition)>Mathf.Pow((starterRocks.ContainsKey(entry.Key)?starterRadius:radius)+12f,2f))
                        remove.Add(entry.Key);
                }
                foreach(var key in remove) Remove(key);
                queue.Clear(); queueIndex=0;
                if(terrains.Length>0)
                {
                    int x0=Mathf.FloorToInt((p.x-scanRadius)/interval),x1=Mathf.FloorToInt((p.x+scanRadius)/interval);
                    int z0=Mathf.FloorToInt((p.z-scanRadius)/interval),z1=Mathf.FloorToInt((p.z+scanRadius)/interval);
                    for(int z=z0;z<=z1;z++) for(int x=x0;x<=x1;x++)
                    {
                        var key=new Vector2Int(x,z);
                        bool reserved=starterRocks.ContainsKey(key);
                        float allowed=reserved?starterRadius:radius;
                        if(active.ContainsKey(key) || (edits.TryGetValue(key,out var edited)&&edited.exhausted) ||
                            (!reserved&&Unit(key,0)>=frequency) || DistanceSquared(p,Center(key,interval))>allowed*allowed) continue;
                        queue.Add(key);
                    }
                    queue.Sort((a,b)=>{
                        int priority=starterRocks.ContainsKey(b).CompareTo(starterRocks.ContainsKey(a));
                        return priority!=0?priority:DistanceSquared(p,Center(a,interval)).CompareTo(DistanceSquared(p,Center(b,interval)));
                    });
                }
            }
            // Check only a handful of candidates each frame; mesh cooking is bounded separately.
            int budget=Mathf.Clamp(buildsPerFrame,1,4), attempts=0;
            float deadline=Time.realtimeSinceStartup+.003f;
            while(queueIndex<queue.Count && budget>0 && attempts++<12 && Time.realtimeSinceStartup<deadline)
            {
                Vector2Int key=queue[queueIndex++];
                if(!active.ContainsKey(key)&&Spawn(key,p,interval,starterRocks.ContainsKey(key)?starterRadius:radius)) budget--;
            }
            if(dirty && Time.unscaledTime>=nextSave) SaveEdits();
        }
        void PlanStarterRocks(Vector3 home,float interval)
        {
            // Existing reservations (including depleted ones) are authoritative.
            if(starterRocks.Count>=4){starterPlanned=true;return;}
            var candidates=new List<Vector2Int>();
            int x0=Mathf.FloorToInt((home.x-100f)/interval)-1,x1=Mathf.FloorToInt((home.x+100f)/interval)+1;
            int z0=Mathf.FloorToInt((home.z-100f)/interval)-1,z1=Mathf.FloorToInt((home.z+100f)/interval)+1;
            for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++)
            {
                var key=new Vector2Int(x,z);
                float d=DistanceSquared(home,Center(key,interval));
                if(d>=30f*30f && d<=95f*95f && !edits.ContainsKey(key) && !starterRocks.ContainsKey(key))
                    candidates.Add(key);
            }
            int mist=0,gravel=0;
            foreach(var v in starterRocks.Values)if(v==ItemId.MiststoneOre)mist++;else gravel++;
            // Spread the four reserved boulders around the home point and
            // bypass random frequency/type filters for these particular cells.
            for(int i=0;i<4 && candidates.Count>0;i++)
            {
                ItemId resource=i%2==0?ItemId.MiststoneOre:ItemId.Gravel;
                if(resource==ItemId.MiststoneOre?mist>=2:gravel>=2)continue;
                float angle=(i+.5f)*Mathf.PI*.5f;
                Vector3 goal=home+new Vector3(Mathf.Cos(angle)*65f,0,Mathf.Sin(angle)*65f);
                int best=-1;float score=float.PositiveInfinity;
                for(int j=0;j<candidates.Count;j++)
                {
                    Vector3 p=Center(candidates[j],interval);
                    float value=DistanceSquared(goal,p);
                    foreach(var key in starterRocks.Keys)
                    {
                        float d=DistanceSquared(p,Center(key,interval));
                        if(d<24f*24f)value+=100000f;
                    }
                    if(value<score){score=value;best=j;}
                }
                if(best<0)continue;
                var cell=candidates[best];candidates.RemoveAt(best);
                starterRocks.Add(cell,resource);
                if(resource==ItemId.MiststoneOre)mist++;else gravel++;
                dirty=true;nextSave=Time.unscaledTime+2f;
            }
            starterPlanned=mist>=2&&gravel>=2;
            if(!starterPlanned)Debug.LogWarning("[SurfaceRocks] Not enough unused starter cells for 2 mist + 2 gravel; check rock spacing and existing edits.");
        }
        static float DistanceSquared(Vector3 a,Vector3 b)
        { float x=a.x-b.x,z=a.z-b.z;return x*x+z*z; }
        Vector3 Center(Vector2Int key,float interval) => new Vector3(
            (key.x+.15f+.7f*Unit(key,1))*interval,0,(key.y+.15f+.7f*Unit(key,2))*interval);
        float Unit(Vector2Int key,int salt)
        {
            unchecked
            {
                uint h=(uint)seed*0x9E3779B9u ^ (uint)key.x*0x85EBCA6Bu ^ (uint)key.y*0xC2B2AE35u ^ (uint)(salt+1)*0x27D4EB2Du;
                h^=h>>16; h*=0x7FEB352Du; h^=h>>15; h*=0x846CA68Bu; h^=h>>16;
                return (h&0xFFFFFFu)/16777216f;
            }
        }
        SurfaceDensityRock.Form MakeForm(Vector2Int key)
        {
            float width=Mathf.Lerp(.8f,2.8f,Mathf.Pow(Unit(key,3),1.65f));
            int kind=Mathf.Min(4,(int)(Unit(key,4)*5));
            float height=Mathf.Lerp(.60f,1.06f,Unit(key,5));
            float depth=Mathf.Lerp(.65f,1.12f,Unit(key,6));
            float exponent=Mathf.Lerp(1.8f,2.7f,Unit(key,7));
            if(kind==1) height*=.49f; // flat slab
            if(kind==2) { exponent=Mathf.Lerp(1.25f,1.65f,Unit(key,7)); height*=1.2f; }
            if(kind==3) { depth*=.55f; exponent=2.5f; }
            if(kind==4) { height*=.82f; exponent=2.2f; }
            return new SurfaceDensityRock.Form {
                radii=new Vector3(width,Mathf.Max(.34f,width*height),Mathf.Max(.45f,width*depth))*RockScale,
                kind=kind, exponent=exponent, yaw=Unit(key,8)*360f,phase=Unit(key,9)*71f,
                roughness=Mathf.Lerp(.24f,.54f,Unit(key,10))
            };
        }
        bool Sample(float x,float z,out Terrain best,out float h,out float slope)
        {
            best=null; h=0; slope=0;
            foreach(var t in terrains)
            {
                if(!t||!t.isActiveAndEnabled||!t.drawHeightmap||!t.terrainData) continue;
                Vector3 o=t.GetPosition(),size=t.terrainData.size;
                if(x<o.x||z<o.z||x>=o.x+size.x||z>=o.z+size.z) continue;
                if(!best||t.terrainData.heightmapResolution>best.terrainData.heightmapResolution) best=t;
            }
            if(!best) return false;
            var a=best.GetPosition(); var d=best.terrainData;
            float u=(x-a.x)/d.size.x,v=(z-a.z)/d.size.z;
            // The base heightfield remains the deterministic anchor even
            // after its rendering/physics is replaced by a density patch.
            // A terrain hole is NOT deletion of an independent boulder.
            h=a.y+d.GetInterpolatedHeight(u,v); slope=d.GetSteepness(u,v);
            return !float.IsNaN(h)&&!float.IsInfinity(h);
        }
        bool Spawn(Vector2Int key,Vector3 player,float interval,float radius)
        {
            Vector3 p=Center(key,interval);
            float distance=DistanceSquared(p,player);
            if(distance>radius*radius) return false;
            var form=MakeForm(key);
            edits.TryGetValue(key,out var record);
            form.outcrop121=record==null||record.outcrop121;
            if(!Sample(p.x,p.z,out var tile,out float ground,out float slope)) return false;
            bool legacyFits=slope<=maxSlope;
            p.y=ground;
            // Never stream a new rock collider into the player. Use the full
            // conservative horizontal sampling bound (including the second lobe),
            // not the smaller terrain ring; no vertical exemption while falling.
            float maxAxis=Mathf.Max(form.radii.x,form.radii.z);
            float safeRadius=maxAxis*1.55f+3f;
            if(DistanceSquared(p,ownerPlayer?ownerPlayer.transform.position:player)<safeRadius*safeRadius) return false;
            float reach=maxAxis*1.25f;
            // Test the original surface footprint for steep dropoffs (holes do not erase rocks).
            float low=ground, high=ground;
            for(int i=0;i<8;i++)
            {
                float angle=i*Mathf.PI*.25f;
                if(!Sample(p.x+Mathf.Cos(angle)*reach,p.z+Mathf.Sin(angle)*reach,
                    out _,out float h,out float s)) return false;
                legacyFits &= s<=maxSlope;
                low=Mathf.Min(low,h); high=Mathf.Max(high,h);
            }
            legacyFits &= high-low<=Mathf.Max(.65f,form.radii.y*.9f);
            // Preserve the previous anchor where the old generator allowed a
            // rock, keeping existing saved cuts aligned. On mountains use
            // the central surface as a lower bound so a downhill sample
            // cannot bury the whole boulder beneath the mountainside.
            float anchor=low+form.radii.y*.57f;
            if(!legacyFits)anchor=Mathf.Max(anchor,ground-form.radii.y*.20f);
            // Untouched outcrops are rooted into the terrain, not perched
            // on top. At steep sites the central height prevents burial.
            // Do not move any old mined rock: cuts are local to this anchor.
            if(form.outcrop121)
                anchor=Mathf.Max(low+form.radii.y*.28f,ground-form.radii.y*.12f);
            Vector3 center=new Vector3(p.x,anchor,p.z);
            var go=new GameObject("Surface density rock "+key.x+","+key.y);
            go.transform.SetParent(transform,true); go.transform.position=center;
            var rock=go.AddComponent<SurfaceDensityRock>();
            // A dedicated salt keeps type stable without changing position, shape or density.
            // Legacy edited gravel retains its type so saved cuts cannot yield new ore.
            ItemId resource=record!=null?(record.resource==ItemId.MiststoneOre?ItemId.MiststoneOre:ItemId.Gravel):
                starterRocks.TryGetValue(key,out var reserved)?reserved:
                Unit(key,11)<1f/3f?ItemId.MiststoneOre:ItemId.Gravel;
            go.name=(resource==ItemId.MiststoneOre?"Miststone ore ":"Surface density gravel ")+key.x+","+key.y;
            if(!rock.Initialize(this,key,tile,p,form,densityStep,resource,
                resource==ItemId.MiststoneOre&&mistMaterial?mistMaterial:material,record?.cuts))
            {
                Destroy(go);
                if(record!=null) { record.exhausted=true; record.cuts.Clear(); dirty=true; }
                return true;
            }
            active.Add(key,rock);
            return true;
        }
        internal void Record(Vector2Int key,SurfaceDensityRock.Cut cut,bool exhausted,ItemId resource)
        {
            if(!edits.TryGetValue(key,out var r))
            { r=new RockRecord{x=key.x,z=key.y,outcrop121=true}; edits.Add(key,r); }
            r.exhausted=exhausted;r.resource=resource;
            if(exhausted) { r.cuts.Clear(); Remove(key); }
            else r.cuts.Add(cut);
            if(!dirty) nextSave=Time.unscaledTime+2;
            dirty=true;
        }
        void Remove(Vector2Int key)
        {
            if(active.TryGetValue(key,out var rock)) {
                if(rock) { rock.gameObject.SetActive(false); Destroy(rock.gameObject); }
                active.Remove(key);
            }
        }
        void Clear()
        {
            foreach(var rock in active.Values) if(rock) { rock.gameObject.SetActive(false); Destroy(rock.gameObject); }
            active.Clear(); queue.Clear(); queueIndex=0;
        }
        void LoadEdits()
        {
            try {
                bool migrate=!Unlimited.ProgressSaveFile.HasAny(savePath);
                string path=migrate?legacySavePath:savePath;
                var data=Unlimited.ProgressSaveFile.ReadValidated(path,candidate=>{
                    string contents=File.ReadAllText(candidate);
                    var loaded=JsonUtility.FromJson<RockSave>(contents);
                    if(!contents.Contains("\"rocks\"")||loaded==null||loaded.version!=1||loaded.rocks==null)
                        throw new IOException("Invalid surface rock save");
                    return loaded;
                },out string recoveredFrom);
                if(data==null)return;
                if(recoveredFrom!=null)Debug.LogWarning("[SurfaceRocks] Recovered progress from "+recoveredFrom);
                foreach(var record in data.rocks) if(record!=null&&record.cuts!=null) {
                    if(migrate) foreach(var cut in record.cuts) {
                        cut.center*=RockScale;
                        cut.half*=RockScale;
                        cut.rounding*=RockScale;
                    }
                    edits[new Vector2Int(record.x,record.z)]=record;
                }
                if(data.starter!=null)foreach(var reserved in data.starter)
                    if(reserved!=null && (reserved.resource==ItemId.MiststoneOre||reserved.resource==ItemId.Gravel))
                        starterRocks[new Vector2Int(reserved.x,reserved.z)]=reserved.resource;
                // Keep the old save untouched; persist the converted cuts to the new file.
                if(migrate) { dirty=true; nextSave=Time.unscaledTime+2f; }
            } catch(Exception e) { saveBlocked=true;Debug.LogWarning("[SurfaceRocks] Original save protected: "+e.Message); }
        }
        void SaveEdits()
        {
            if(!dirty||saveBlocked||string.IsNullOrEmpty(savePath)) return;
            nextSave=Time.unscaledTime+5;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(savePath));
                var data=new RockSave(); data.rocks.AddRange(edits.Values);
                foreach(var reserved in starterRocks)
                    data.starter.Add(new StarterRock{x=reserved.Key.x,z=reserved.Key.y,resource=reserved.Value});
                Unlimited.ProgressSaveFile.Write(savePath,JsonUtility.ToJson(data));
                dirty=false;
            } catch(Exception e) { Debug.LogWarning("[SurfaceRocks] Could not save edits: "+e.Message); }
        }
        void OnApplicationPause(bool pause) { if(pause) SaveEdits(); }
        void OnApplicationFocus(bool focused) { if(!focused&&Application.isMobilePlatform)SaveEdits(); }
        void OnApplicationQuit() => SaveEdits();
        void OnDestroy() { SaveEdits(); Clear(); if(mistMaterial)Destroy(mistMaterial); }
    }
}
