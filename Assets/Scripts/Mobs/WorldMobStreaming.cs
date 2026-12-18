using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;
using Unlimited.HybridWorld;

namespace Unlimited.Mobs
{
    // Runtime instances only. No permanent world-wide mob GameObjects or far-away pools.
    // Each spawn encounter is selected independently by species weight.
    internal sealed class WorldMobStreaming
    {
        public const float LoadRadius = 30f;
        public const float OphanimLoadRadius=55f;
        internal static float LoadRadiusFor(string name)=>InsectTier(name)==10?OphanimLoadRadius:LoadRadius;
        internal static float LoadRadiusSquaredFor(string name)
        {
            float radius=LoadRadiusFor(name);
            return radius*radius;
        }
        const float StarterRadius=150f;
        const float InsectRadius=400f;
        const float SpawnMin = 15f;
        const float SpawnMax = 23f;
        const float SpawnLimit = 28f; // headroom before the exact 30m unload boundary
        const float OphanimSpawnMax=47f;
        const float OphanimSpawnLimit=49.5f;
        const float EncounterSeparation = 12f;
        const int CommonWeight = 6;
        const int BloodstoneSpawnMultiplier=3;
        const int OtherMobDensityMultiplier=3;
        const int OphanimJellyfishRateDivisor=4;
        const int AttemptsPerTick = 6;
        // Step86: rates are limited by real time, NOT by FPS or geometry
        // revisions. Do not accumulate missed probes after a slow frame.
        const float SurfaceProbeInterval86=.5f;
        const float CaveProbeInterval86=.5f;
        const float EntranceProbeInterval86=1f;
        float nextSurfaceProbe86,nextCaveProbe86;
        int surfaceAttemptsRemaining85;
        int surfaceScanFrame85=-1;
        // The previous 16-mob shared cave budget gave each equally weighted
        // species about 8 slots. Foxes now have 4; trolls retain 8.
        // Spacing of foxes also increases by sqrt(2), doubling area per fox.
        // Half the last cave-fox population; retain trolls' former spacing
        // relative to existing foxes when a troll is the new spawn.
        const int FoxDensityDivisor=4;
        const int PreviousFoxDensityDivisor=2;
        const int CaveAttemptsPerScan=30;
        // Preserve the candidate sequence and population caps, but search
        // exactly one candidate per due probe, spread across real seconds.
        int caveAttemptsRemaining85;
        int caveScanFrame85=-1;
        float nextCaveScan;
        int lastCaveGeometryRevision=-1;
        Vector3 lastCaveScanPosition;
        Unlimited.Caves.UndergroundCaveWorld caveWorld;

        struct Live
        {
            public TestMonster mob;
            public float radius, loadRadiusSquared86;
            public bool bloodstone, starterSpecies, caveSpecies, foxSpecies86;
        }
        sealed class Rule
        {
            public MobCatalog.Entry entry;
            public bool pack;
            public int weight;
            public float failedUntil;
        }

        readonly Transform player;
        readonly Vector3 home;
        readonly Rule[] catalog;
        readonly Func<MobCatalog.Entry, Vector3, Quaternion, TestMonster> create;
        readonly List<Live> active = new List<Live>(64);
        readonly Vector3[] positions = new Vector3[5];
        readonly TestMonster[] staged = new TestMonster[5];
        readonly System.Random random = new System.Random();
        float nextSpawn;
        Vector3 lastPosition;
        bool hasLastPosition;
        float suppressedUntil,nextFailureReport;
        bool realmKnown,lastCaveRealm;
        float nextBiomeCull;
        // Share the player realm query between Tick and TickCaves. Ordinary
        // motion samples it at 4Hz; large moves invalidate the cache early.
        const float PlayerRealmInterval86=.25f;
        float nextPlayerRealmProbe86;
        bool playerRealmCached86,playerUnderground86;
        Vector3 lastPlayerRealmPosition86;

        bool PlayerIsUnderground86(Vector3 origin)
        {
            float now=Time.unscaledTime;
            if(!playerRealmCached86 || now>=nextPlayerRealmProbe86 ||
                (origin-lastPlayerRealmPosition86).sqrMagnitude>25f)
            {
                using var timing=Unlimited.DigTiming.Measure("86.playerRealmProbe");
                Unlimited.DigTiming.Count("86.playerRealmQueries",1);
                playerUnderground86=IsUnderground(origin);
                playerRealmCached86=true;
                nextPlayerRealmProbe86=now+PlayerRealmInterval86;
                lastPlayerRealmPosition86=origin;
            }
            return playerUnderground86;
        }

        public int ActiveCount => active.Count;

        // Step83: diagnostic-only A/B test. Preserve existing runtime mobs
        // and their gameplay state; disable their entire GameObject hierarchy.
        readonly HashSet<GameObject> suspended83 = new();
        internal int SetDiagnosticSuspended83(bool suspend)
        {
            using var timing=Unlimited.DigTiming.Measure("83.mobToggle");
            caveAttemptsRemaining85=0;surfaceAttemptsRemaining85=0;
            playerRealmCached86=false;
            if(suspend)
            {
                suspended83.Clear();
                foreach(var entry in active)
                {
                    if(!entry.mob || !entry.mob.gameObject.activeInHierarchy)continue;
                    var root=entry.mob.gameObject;
                    suspended83.Add(root);
                    root.SetActive(false);
                }
                return suspended83.Count;
            }
            // If the player moved during the test, discard distant encounters
            // via the normal culling path BEFORE reactivating remaining mobs.
            CullOutside();
            int resumed=0;
            foreach(var entry in active)
            {
                if(!entry.mob)continue;
                var root=entry.mob.gameObject;
                if(suspended83.Contains(root)){root.SetActive(true);resumed++;}
            }
            suspended83.Clear();
            return resumed;
        }

        public WorldMobStreaming(Transform player, Vector3 home, MobCatalog.Entry[] entries,
            Func<MobCatalog.Entry, Vector3, Quaternion, TestMonster> create)
        {
            this.player = player;this.home=home;
            this.create = create;
            var rules=new List<Rule>(entries.Length);
            foreach(var entry in entries)
                if(entry!=null && entry.model)
                    rules.Add(new Rule{entry=entry,pack=IsPack(entry),weight=SpawnWeight(entry)});
            catalog=rules.ToArray();
        }

        internal static bool IsBloodstone(MobCatalog.Entry e)
        {
            if(e==null || !e.humanoid)return false;
            string n=e.name??"";
            return n.Equals("Stone Sentinel",StringComparison.OrdinalIgnoreCase) ||
                n.Equals("Stone Golem",StringComparison.OrdinalIgnoreCase) ||
                n.Equals("Bloodstone golem",StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsCrab(MobCatalog.Entry e) =>
            e!=null && string.Equals(e.name,"Crystal Crab",StringComparison.OrdinalIgnoreCase);
        internal static float CavePower(string name) {
            string n=(name??"").Replace(" ","").ToLowerInvariant();
            return n=="foxfurzombie" || n=="foxsoul"?1.5f:n=="troll" || n=="troll2" || n=="cavetroll"?2.25f:0f;
        }
        internal static bool IsCaveSpecies(MobCatalog.Entry e)=>e!=null && CavePower(e.name)>0f;
        static bool IsUnderground(Vector3 p) {
            // Original terrain height remains available even above a carved hole.
            if(TerrainHeightSource.TrySample(new double3(p.x,0,p.z),double3.zero,out float surface) && p.y<surface-3f)
                return true;
            // If the height tile is streaming, require a physical cave ceiling;
            // never assume a missing terrain tile means a cave.
            if(Physics.Raycast(p+Vector3.up*.5f,Vector3.up,out var roof,25f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                return roof.collider && (roof.collider.GetComponentInParent<Unlimited.Caves.UndergroundCaveWorld>() ||
                    roof.collider.GetComponentInParent<Unlimited.Caves.CaveReplacementClip>());
            return false;
        }
        static bool IsStarterSpecies(MobCatalog.Entry e)=>IsBloodstone(e)||IsCrab(e);

        // Armored Rhino is a beetle, not the separate Creature Rhinoceros.
        internal static int InsectTier(string name)
        {
            string n=(name??"").Replace(" ","").ToLowerInvariant();
            if(n=="ophanim" || n=="eye")return 10;
            if(n.Contains("mantis"))return 5;
            if(n.Contains("beetle") || n=="armoredrhino" || n.Contains("jellyfish"))return 2;
            return 0;
        }
        int Zone(Vector3 position)
        {
            float d=HorizontalSquared(position,home);
            return d<=StarterRadius*StarterRadius?0:d<=InsectRadius*InsectRadius?1:2;
        }
        static bool AllowedInZone(MobCatalog.Entry entry,int zone,bool cave) =>
            cave?IsCaveSpecies(entry):!IsCaveSpecies(entry) && (zone==2 || (zone==0?IsStarterSpecies(entry):InsectTier(entry.name)>0));

        // Golems spawn in groups of 1–4; worm packs retain their 2–5 range.
        internal static bool IsPack(MobCatalog.Entry e)
        {
            if(e == null || IsCaveSpecies(e)) return false;
            string name = e.name ?? "";
            return e.humanoid || name.Equals("Stone Sentinel",StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Stone Golem",StringComparison.OrdinalIgnoreCase) ||
                name.IndexOf("worm",StringComparison.OrdinalIgnoreCase)>=0;
        }

        internal static int SpawnWeight(MobCatalog.Entry e)
        {
            if(e == null) return 0;
            string name = (e.name ?? "").Replace(" ","").ToLowerInvariant();
            // Armored Rhino is the original armored beetle-like creature; the
            // new Creature Rhinoceros is a separate rare species.
            if(e.humanoid || name=="stonesentinel" || name=="stonegolem" ||
               name=="crystalcrab" || name=="shellbeetle" || name=="blademantis" ||
               name=="armoredrhino" || name.Contains("beetle") ||
               name=="treant" || name=="treeant" || name=="jellyfish" || name=="ophanim")
                return CommonWeight;
            return 1;
        }

        public void Tick(int limit,float interval,float maxSpawnSpeed)
        {
            using var timing=Unlimited.DigTiming.Measure("83.mobWorldTick");
            if(!player){Clear();return;}
            TickCaves(limit);
            Vector3 origin=player.position;
            bool cave=PlayerIsUnderground86(origin);
            // Surface encounters cannot persist underground. Cave creatures
            // are allowed to cross the entrance and burn rather than vanish.
            // The zone switch is based on the actual player position, not home altitude.
            if(!realmKnown || cave!=lastCaveRealm) {
                for(int i=active.Count-1;i>=0;i--)if(cave && !active[i].caveSpecies)RemoveAt(i,"player cave realm");
                realmKnown=true;lastCaveRealm=cave;nextSpawn=0;
            }
            if(Time.unscaledTime>=nextBiomeCull) {
                nextBiomeCull=Time.unscaledTime+1f;
                for(int i=active.Count-1;i>=0;i--) {
                    var m=active[i].mob;
                    if(m && !active[i].caveSpecies && IsUnderground(m.transform.position))RemoveAt(i,"mob below surface");
                }
            }
            // A separate, geometry-driven cave path populated the local
            // underground area already. The old surface timer never gates it.
            if(cave){surfaceAttemptsRemaining85=0;return;}
            // Both starter species share half the previous total population
            // budget. Other mobs keep their original budget and global cap.
            int otherLimit=Mathf.Min(16,limit);
            int starterLimit=otherLimit>0?Mathf.Max(1,otherLimit/2):0;
            int starters=0,others=0;
            foreach(var item in active)if(item.starterSpecies)starters++;else others++;
            TrimPopulation(true,starterLimit,ref starters);
            TrimPopulation(false,otherLimit,ref others);

            int totalFree=Mathf.Min(16,limit)-active.Count;
            if(totalFree<=0){surfaceAttemptsRemaining85=0;return;}
            float now=Time.time;
            if(hasLastPosition && maxSpawnSpeed>0f && Time.unscaledDeltaTime>0f)
            {
                float step=(origin-lastPosition).magnitude;
                if(step>maxSpawnSpeed*Time.unscaledDeltaTime)
                    suppressedUntil=Time.unscaledTime+.65f;
            }
            lastPosition=origin;
            hasLastPosition=true;
            if(Time.unscaledTime<suppressedUntil || (starters>=starterLimit && others>=otherLimit))
            {surfaceAttemptsRemaining85=0;return;}
            float realNow=Time.unscaledTime;
            if(surfaceScanFrame85==Time.frameCount || realNow<nextSurfaceProbe86)return;
            if(surfaceAttemptsRemaining85==0)
            {
                if(now<nextSpawn)return;
                // Empty worlds retry cheaply until the first valid encounter;
                // preserve the original cadence and all six attempts.
                nextSpawn=now+(active.Count==0?.5f:interval/OtherMobDensityMultiplier);
                surfaceAttemptsRemaining85=AttemptsPerTick;
                Unlimited.DigTiming.Count("85.surfaceMobScanStarted",1);
            }
            surfaceScanFrame85=Time.frameCount;
            nextSurfaceProbe86=realNow+SurfaceProbeInterval86;
            int starterFree=Mathf.Min(totalFree,starterLimit-starters),otherFree=Mathf.Min(totalFree,otherLimit-others);
            using var surfaceTiming=Unlimited.DigTiming.Measure("85.surfaceMobSpawnSlice");
            // One candidate per 0.5s, no burst or catch-up. The single-iteration
            // loop retains the existing early rejection/continue paths.
            for(int performed=0;performed<1 && surfaceAttemptsRemaining85>0;performed++)
            {
                Unlimited.DigTiming.Count("86.surfaceSpawnProbe",1);
                int attempt=AttemptsPerTick-surfaceAttemptsRemaining85;
                surfaceAttemptsRemaining85--;
                Unlimited.DigTiming.Count("85.surfaceMobSpawnAttempt",1);
                // Put the first encounter in normal viewing range, and then
                // expand the search if nearby colliders have not streamed in.
                float max=(active.Count==0 && attempt<10)?25f:SpawnMax;
                float min=cave?7f:SpawnMin;
                if(cave)max=20f;
                float radius=Mathf.Sqrt(Mathf.Lerp(min*min,max*max,Unit()));
                Vector3 center=origin+Polar(Unit()*Mathf.PI*2f,radius);
                int zone=Zone(center);
                var rule=Pick(starterFree,otherFree,now,zone,cave,out float cadence);
                if(rule==null)continue;
                int free=IsStarterSpecies(rule.entry)?starterFree:otherFree;
                int count=IsBloodstone(rule.entry)?random.Next(1,Math.Min(4,free)+1):
                    rule.pack?random.Next(2,Math.Min(5,free)+1):1;
                // Give the long-range eye a real 15–47m spawn annulus.
                // Do not enlarge other mobs' spawn area or alter species
                // selection weights; retry the original near position if
                // the distant colliders or biome are not ready.
                bool planned=false;
                if(!cave && InsectTier(rule.entry.name)==10)
                {
                    float farRadius=Mathf.Sqrt(Mathf.Lerp(SpawnMin*SpawnMin,OphanimSpawnMax*OphanimSpawnMax,Unit()));
                    Vector3 farCenter=origin+Polar(Unit()*Mathf.PI*2f,farRadius);
                    planned=TryPlan(rule.entry,count,origin,farCenter,false);
                }
                if(!planned && !TryPlan(rule.entry,count,origin,center,cave))
                {
                    // A blocked member must not prevent all starter encounters.
                    if(!IsBloodstone(rule.entry) || count==1 || !TryPlan(rule.entry,1,origin,center,cave))continue;
                    count=1;
                }
                if(Commit(rule.entry,count))
                {
                    surfaceAttemptsRemaining85=0;nextSpawn=now+interval*cadence;break;
                }
                // A broken individual asset cannot stop all other species spawning.
                rule.failedUntil=now+5f;
            }
            Unlimited.DigTiming.StartupState("85.surfaceMobAttemptsRemaining",surfaceAttemptsRemaining85);
            if(surfaceAttemptsRemaining85==0)Unlimited.DigTiming.Count("85.surfaceMobScanComplete",1);
            if(surfaceAttemptsRemaining85==0 && active.Count==0 && now>=nextFailureReport)
            {
                nextFailureReport=now+8f;
                Debug.LogWarning("[WorldMobs] No valid encounter yet. Retrying; catalog="+catalog.Length+
                    ", player="+origin+", home="+home+", active terrains="+Terrain.activeTerrains.Length,player);
            }
        }

        // Called after UndergroundCaveWorld.Update and HybridDensity.Update,
        // even while the player is waiting for the initial world. Cave spawns
        // do not wait for the surface spawn timer or player flight suppression.
        public void TickCaves(int limit)
        {
            using var timing=Unlimited.DigTiming.Measure("83.mobCaveTick");
            if(!player){Clear();return;}
            CullOutside();
            Vector3 origin=player.position;
            bool underground=PlayerIsUnderground86(origin);
            if(underground)
                for(int i=active.Count-1;i>=0;i--)if(!active[i].caveSpecies)RemoveAt(i,"player cave realm");
            int cap=Mathf.Min(16,limit);
            int baselinePerSpecies=cap>0?Mathf.Max(1,cap/2):0;
            int foxCap=baselinePerSpecies>0?Mathf.Max(1,baselinePerSpecies/FoxDensityDivisor):0;
            int trollCap=baselinePerSpecies;
            int foxes=0,trolls=0;
            foreach(var m in active)if(m.caveSpecies && m.mob){
                if(m.foxSpecies86)foxes++;else trolls++;
            }
            if((foxes>=foxCap && trolls>=trollCap) || active.Count>=cap)
            {caveAttemptsRemaining85=0;return;}
            if(!caveWorld)caveWorld=UnityEngine.Object.FindFirstObjectByType<Unlimited.Caves.UndergroundCaveWorld>();
            int revision=caveWorld?caveWorld.GeometryRevision:0;
            bool newGeometry=revision!=lastCaveGeometryRevision;
            if(!underground && (!caveWorld || caveWorld.ActiveModules==0))
            {caveAttemptsRemaining85=0;return;}
            // A second caller in the same Unity frame cannot consume another slice.
            float now=Time.unscaledTime;
            if(caveScanFrame85==Time.frameCount || now<nextCaveProbe86)return;
            if(caveAttemptsRemaining85==0)
            {
                if(!newGeometry && (origin-lastCaveScanPosition).sqrMagnitude<4f && now<nextCaveScan)return;
                caveAttemptsRemaining85=CaveAttemptsPerScan;
                lastCaveScanPosition=origin;
                nextCaveScan=now+(underground ? .10f : .35f);
                Unlimited.DigTiming.Count("85.caveMobScanStarted",1);
            }
            caveScanFrame85=Time.frameCount;
            nextCaveProbe86=now+(underground?CaveProbeInterval86:EntranceProbeInterval86);
            lastCaveGeometryRevision=revision;
            if(newGeometry)
            {
                using(Unlimited.DigTiming.Measure("85.caveMobSyncTransforms"))Physics.SyncTransforms();
            }
            // Continue remaining candidates only at the next due real-time
            // probe. A new cave revision cannot bypass that rate limit.
            // The original own-floor / adjacent-floor ratio is retained.
            using var sliceTiming=Unlimited.DigTiming.Measure("85.caveMobSpawnSlice");
            for(int performed=0;performed<1 && caveAttemptsRemaining85>0;performed++)
            {
                Unlimited.DigTiming.Count("86.caveSpawnProbe",1);
                int attempt=CaveAttemptsPerScan-caveAttemptsRemaining85;
                caveAttemptsRemaining85--;
                Unlimited.DigTiming.Count("83.caveSpawnAttempt",1);
                var rule=PickCave(foxes<foxCap,trolls<trollCap,now);
                if(rule==null){caveAttemptsRemaining85=0;break;}
                float radius=Mathf.Sqrt(Mathf.Lerp(49f,25f*25f,Unit()));
                Vector3 center=origin+Polar(Unit()*Mathf.PI*2f,radius);
                // Prioritize the player's own floor; also probe nearby lower/
                // higher platforms as soon as a multi-level module is loaded.
                if(attempt%3!=0)center.y+=(Unit()*2f-1f)*18f;
                if(!TryPlan(rule.entry,1,origin,center,true))continue;
                // Enforce density spacing at the actual hit floor, not the
                // randomly selected ray origin.
                bool spaced=true;
                foreach(var other in active)if(other.caveSpecies && other.mob){
                    bool newFox=CavePower(rule.entry.name)<2f;
                    bool otherFox=other.foxSpecies86;
                    float gap=newFox?4f*Mathf.Sqrt(FoxDensityDivisor):
                        otherFox?4f*Mathf.Sqrt(PreviousFoxDensityDivisor):4f;
                    if((other.mob.transform.position-positions[0]).sqrMagnitude<gap*gap){spaced=false;break;}
                }
                if(!spaced)continue;
                if(Commit(rule.entry,1)){caveAttemptsRemaining85=0;nextCaveScan=0f;break;}
                rule.failedUntil=now+2f;
            }
            Unlimited.DigTiming.StartupState("85.caveMobAttemptsRemaining",caveAttemptsRemaining85);
            if(caveAttemptsRemaining85==0)Unlimited.DigTiming.Count("85.caveMobScanComplete",1);
        }

        Rule PickCave(bool foxFree,bool trollFree,float now)
        {
            int total=0;
            foreach(var rule in catalog)
            {
                if(!IsCaveSpecies(rule.entry) || !rule.entry.model || now<rule.failedUntil)continue;
                bool fox=CavePower(rule.entry.name)<2f;
                if(fox?foxFree:trollFree)total+=fox?1:FoxDensityDivisor;
            }
            if(total==0)return null;
            int roll=random.Next(total);
            foreach(var rule in catalog)
            {
                if(!IsCaveSpecies(rule.entry) || !rule.entry.model || now<rule.failedUntil)continue;
                bool fox=CavePower(rule.entry.name)<2f;
                if(!(fox?foxFree:trollFree))continue;
                roll-=fox?1:FoxDensityDivisor;
                if(roll<0)return rule;
            }
            return null;
        }

        // Multiply the integer scale for ALL species to represent an exact
        // quarter-rate without rounding. Keep the baseline cadence sum on
        // the same scale so non-target encounter rates remain unchanged.
        static int RateWeight(Rule rule)
        {
            int weight=rule.weight*(IsBloodstone(rule.entry)?BloodstoneSpawnMultiplier:OtherMobDensityMultiplier);
            int previous=IsCrab(rule.entry)?10*weight:IsStarterSpecies(rule.entry)?17*weight:34*weight;
            bool reduced=InsectTier(rule.entry.name)==10 || TestMonster.IsJellyfishName(rule.entry.name);
            return reduced?previous:previous*OphanimJellyfishRateDivisor;
        }
        Rule Pick(int starterFree,int otherFree,float now,int zone,bool cave,out float cadence)
        {
            int baseline=0,boosted=0;
            foreach(var rule in catalog)
            {
                if(!Eligible(rule,IsStarterSpecies(rule.entry)?starterFree:otherFree,now,zone,cave))continue;
                baseline+=34*rule.weight*OphanimJellyfishRateDivisor;
                boosted+=RateWeight(rule);
            }
            cadence=boosted>0?(float)baseline/boosted:1f;
            if(boosted<=0)return null;
            int roll=random.Next(boosted);
            foreach(var rule in catalog)
            {
                if(!Eligible(rule,IsStarterSpecies(rule.entry)?starterFree:otherFree,now,zone,cave))continue;
                roll-=RateWeight(rule);
                if(roll<0)return rule;
            }
            return null;
        }

        static bool Eligible(Rule rule,int free,float now,int zone,bool cave)
        {
            return free>0 && rule.entry.model && AllowedInZone(rule.entry,zone,cave) && (!rule.pack || IsBloodstone(rule.entry) || free>=2) && now>=rule.failedUntil;
        }

        float Unit()=> (float)random.NextDouble();
        Vector3 Polar(float angle,float radius)=>new Vector3(Mathf.Cos(angle)*radius,0,Mathf.Sin(angle)*radius);
        static float HorizontalSquared(Vector3 a,Vector3 b)
        {
            float x=a.x-b.x,z=a.z-b.z;return x*x+z*z;
        }

        bool TryPlan(MobCatalog.Entry entry,int count,Vector3 origin,Vector3 center,bool cave)
        {
            bool golem=IsBloodstone(entry);
            bool starterSpecies=IsStarterSpecies(entry);
            float separation=Mathf.Max(cave?(CavePower(entry.name)<2f?4f*Mathf.Sqrt(FoxDensityDivisor):4f):golem?EncounterSeparation/Mathf.Sqrt(3f):EncounterSeparation/Mathf.Sqrt(OtherMobDensityMultiplier),entry.radius*2f+3f);
            if(starterSpecies)separation*=Mathf.Sqrt(2f);
            foreach(var current in active)
            {
                if(current.caveSpecies!=cave)continue;
                float required=current.bloodstone?Mathf.Max(EncounterSeparation/Mathf.Sqrt(3f),separation):separation;
                if(starterSpecies && current.starterSpecies)required=Mathf.Max(required,EncounterSeparation/Mathf.Sqrt(1.5f));
                if(current.mob && (cave?(current.mob.transform.position-center).sqrMagnitude:HorizontalSquared(current.mob.transform.position,center))<required*required)
                    return false;
            }
            float groupAngle=Unit()*Mathf.PI*2f;
            float minSpacing=Mathf.Max(3.6f,entry.radius*2f+1.35f);
            // Chord length between neighboring positions is at least minSpacing.
            float groupRadius=count>1?Mathf.Max(2.2f,minSpacing/(2f*Mathf.Sin(Mathf.PI/count))):0f;
            for(int i=0;i<count;i++)
            {
                Vector3 candidate=center+Polar(groupAngle+Mathf.PI*2f*i/count,groupRadius);
                if(!TryGround(candidate,origin,entry,cave,out Vector3 pos))return false;
                // Check each member, not merely its encounter centre. No non-starter species
                // can spawn on the starter-zone side of the boundary.
                if(!AllowedInZone(entry,Zone(pos),cave))return false;
                foreach(var current in active)
                {
                    if(!current.mob || current.caveSpecies!=cave)continue;
                    float clearance=Mathf.Max(4f,entry.radius+current.radius+1.2f);
                    if((cave?(pos-current.mob.transform.position).sqrMagnitude:HorizontalSquared(pos,current.mob.transform.position))<clearance*clearance)return false;
                }
                for(int j=0;j<i;j++)
                    if(HorizontalSquared(pos,positions[j])<minSpacing*minSpacing*.98f)return false;
                positions[i]=pos;
            }
            return true;
        }

        bool TryGround(Vector3 candidate,Vector3 origin,MobCatalog.Entry e,bool cave,out Vector3 position)
        {
            position=default;
            float spawnLimit=!cave && InsectTier(e.name)==10?OphanimSpawnLimit:SpawnLimit;
            // Use the existing MapMagic-aware height query, but always require a
            // real loaded collider. No spawn on an unloaded tile or in empty air.
            Vector3 probe=candidate;
            float above=2f,below=12f;
            // The player's tile may be a modified density patch (a terrain hole).
            // Use heightfield data only to choose the ray origin, never as the floor.
            bool surfacePlayer=!cave && TerrainHeightSource.TrySample(new double3(origin.x,0,origin.z),double3.zero,out float playerTerrain)
                && origin.y>=playerTerrain-3f;
            if(cave) {probe.y=candidate.y;above=2.5f;below=22f;}
            else if(surfacePlayer && TerrainHeightSource.TrySample(new double3(candidate.x,0,candidate.z),double3.zero,out float surface))
            {
                probe.y=surface;above=5f;below=10f;
            }
            else if(JellyfishGroundProbe.TrySurface(candidate,origin,out float sampled))
            {
                probe.y=sampled;above=5f;below=10f;
            }
            else {probe.y=origin.y;above=3f;below=15f;}
            if(!cave && !HybridDensityPatchProbe.StartupAreaReady(candidate,1f))return false;
            if(!TestMonster.TryFloor(probe,above,below,player,null,out var floor))return false;
            if(cave){
                // Use the actual cooked underground mesh, not a terrain
                // heightfield or a queued, uncommitted entrance column.
                if(!CaveMobEnvironment.IsCaveFloor(floor.collider))return false;
                if(!HybridDensityPatchProbe.RuntimeAreaReady(floor.point,.5f,out _))return false;
            }
            if(floor.normal.y<.65f)return false;
            position=floor.point+Vector3.up*.10f;
            if(!cave && IsUnderground(position))return false;
            // Range is truly 3D: flying high above the terrain does not load surface mobs.
            if((position-origin).sqrMagnitude>spawnLimit*spawnLimit ||
                HorizontalSquared(position,origin)<(cave?49f:SpawnMin*SpawnMin))return false;
            float radius=Mathf.Max(.05f,e.radius);
            float height=Mathf.Max(radius*2f,e.height);
            float half=Mathf.Max(0,height*.5f-radius);
            float checkRadius=Mathf.Max(.03f,radius-.035f);
            // Allow a few centimeters of slope clearance, rather than rejecting
            // the entire encounter when a capsule grazes the very floor it stands on.
            for(int lift=0;lift<4;lift++)
            {
                Vector3 feet=position+Vector3.up*(lift*.12f);
                if((feet-origin).sqrMagnitude>spawnLimit*spawnLimit)continue;
                Vector3 body=feet+Vector3.up*(height*.5f+e.hoverHeight+.08f);
                if(Physics.CheckCapsule(body-Vector3.up*half,body+Vector3.up*half,checkRadius,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))continue;
                // An old heightmap can lie several metres ABOVE the open
                // mouth. A cave spawn requires a real opaque rock ceiling
                // at the final capsule position, not just "below terrain".
                if(cave && CaveMobEnvironment.At(feet,height)!=CaveMobEnvironment.Exposure.Sheltered)continue;
                position=feet;return true;
            }
            return false;
        }

        bool Commit(MobCatalog.Entry entry,int count)
        {
            using var timing=Unlimited.DigTiming.Measure("83.mobCommit");
            Unlimited.DigTiming.Count("83.mobCommitCall",1);
            int created=0;
            float radiusSquared=LoadRadiusSquaredFor(entry.name);
            try
            {
                // Validate the full pack before Create; if a later Create fails,
                // immediately deactivate and destroy every preceding member.
                for(int i=0;i<count;i++)
                {
                    if(!player || (positions[i]-player.position).sqrMagnitude>radiusSquared)
                        throw new InvalidOperationException("Player left the spawn radius.");
                    Quaternion facing=Quaternion.Euler(0,Unit()*360f,0);
                    var mob=create(entry,positions[i],facing);
                    if(!mob)throw new InvalidOperationException("Mob factory returned null.");
                    staged[created++]=mob;
                    if(!player || (mob.transform.position-player.position).sqrMagnitude>radiusSquared)
                        throw new InvalidOperationException("Spawned mob outside the load radius.");
                }
                for(int i=0;i<created;i++)
                {
                    var runtimeName=staged[i].gameObject.name;
                    bool caveSpecies=IsCaveSpecies(entry);
                    // The streamed mob's species/name and load radius are fixed
                    // for its lifetime. Avoid string normalization in every cull
                    // and cave population count. The legacy lineup is separate.
                    active.Add(new Live{
                        mob=staged[i],radius=entry.radius,bloodstone=IsBloodstone(entry),
                        starterSpecies=IsStarterSpecies(entry),caveSpecies=caveSpecies,
                        loadRadiusSquared86=LoadRadiusSquaredFor(runtimeName),
                        foxSpecies86=caveSpecies && CavePower(runtimeName)<2f
                    });
                    staged[i]=null;
                }
                return true;
            }
            catch(Exception ex)
            {
                for(int i=0;i<created;i++)
                {
                    DestroyMob(staged[i]);
                    staged[i]=null;
                }
                Debug.LogWarning("[WorldMobs] Spawn failed for "+entry.name+"; group rolled back. "+ex.Message,player);
                return false;
            }
        }

        public void CullOutside()
        {
            if(!player){Clear();return;}
            Vector3 origin=player.position;
            for(int i=active.Count-1;i>=0;i--)
            {
                var mob=active[i].mob;
                if(!mob || (mob.transform.position-origin).sqrMagnitude>active[i].loadRadiusSquared86)
                    RemoveAt(i,"outside active radius");
            }
        }
        void TrimPopulation(bool starterSpecies,int limit,ref int count)
        {
            while(count>limit)
            {
                int farthest=-1;float distance=-1f;
                for(int i=0;i<active.Count;i++)
                {
                    if(active[i].starterSpecies!=starterSpecies || !active[i].mob)continue;
                    float d=(active[i].mob.transform.position-player.position).sqrMagnitude;
                    if(d>distance){distance=d;farthest=i;}
                }
                if(farthest<0)break;
                RemoveAt(farthest,"population limit");count--;
            }
        }
        void RemoveAt(int index,string reason)
        {
            var mob=active[index].mob;
            // Record unexpected disappearances without changing the existing
            // spawn caps, distance bounds, or surface/cave species rules.
            if(mob && mob.IsJellyfish && mob.Health>0)
                Debug.Log($"[JellyfishStream] unload: {reason}; HP={mob.Health}/{mob.MaxHitPoints}; position={mob.transform.position}; player={(player?player.position:Vector3.zero)}",mob);
            DestroyMob(mob);
            int last=active.Count-1;
            active[index]=active[last];
            active.RemoveAt(last);
        }
        static void DestroyMob(TestMonster mob)
        {
            if(!mob)return;
            // Destroy is deferred by Unity; disabling first prevents a one-frame
            // renderer/AI/collider leak beyond the hard radius.
            mob.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(mob.gameObject);
        }

        public void Clear()
        {
            suspended83.Clear();
            caveAttemptsRemaining85=0;surfaceAttemptsRemaining85=0;
            caveScanFrame85=-1;surfaceScanFrame85=-1;
            nextSurfaceProbe86=0f;nextCaveProbe86=0f;
            playerRealmCached86=false;nextPlayerRealmProbe86=0f;
            for(int i=active.Count-1;i>=0;i--)DestroyMob(active[i].mob);
            active.Clear();
            foreach(var rule in catalog)rule.failedUntil=0;
            nextSpawn=0;
            hasLastPosition=false;realmKnown=false;
            suppressedUntil=0;nextCaveScan=0;lastCaveGeometryRevision=-1;
        }
    }
}
