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
        const float RadiusSquared = LoadRadius * LoadRadius;
        const float StarterRadius=150f;
        const float InsectRadius=400f;
        const float SpawnMin = 15f;
        const float SpawnMax = 23f;
        const float SpawnLimit = 28f; // headroom before the exact 30m unload boundary
        const float EncounterSeparation = 12f;
        const int CommonWeight = 6;
        const int BloodstoneSpawnMultiplier=3;
        const int OtherMobDensityMultiplier=3;
        const int AttemptsPerTick = 6;

        struct Live
        {
            public TestMonster mob;
            public float radius;
            public bool bloodstone, starterSpecies;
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

        public int ActiveCount => active.Count;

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
        static bool AllowedInZone(MobCatalog.Entry entry,int zone) =>
            zone==2 || (zone==0?IsStarterSpecies(entry):InsectTier(entry.name)>0);

        // Golems spawn in groups of 1–4; worm packs retain their 2–5 range.
        internal static bool IsPack(MobCatalog.Entry e)
        {
            if(e == null) return false;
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
            if(!player){Clear();return;}
            CullOutside();
            // Both starter species share half the previous total population
            // budget. Other mobs keep their original budget and global cap.
            int otherLimit=Mathf.Min(16,limit);
            int starterLimit=otherLimit>0?Mathf.Max(1,otherLimit/2):0;
            int starters=0,others=0;
            foreach(var item in active)if(item.starterSpecies)starters++;else others++;
            TrimPopulation(true,starterLimit,ref starters);
            TrimPopulation(false,otherLimit,ref others);

            int totalFree=Mathf.Min(16,limit)-active.Count;
            if(totalFree<=0)return;
            float now=Time.time;
            Vector3 origin=player.position;
            if(hasLastPosition && maxSpawnSpeed>0f && Time.unscaledDeltaTime>0f)
            {
                float step=(origin-lastPosition).magnitude;
                if(step>maxSpawnSpeed*Time.unscaledDeltaTime)
                    suppressedUntil=Time.unscaledTime+.65f;
            }
            lastPosition=origin;
            hasLastPosition=true;
            if(Time.unscaledTime<suppressedUntil || (starters>=starterLimit && others>=otherLimit) || now<nextSpawn)return;
            // Empty worlds retry cheaply until the first valid encounter; the
            // baseline 9x spawn interval still applies, adjusted for the selected pool.
            nextSpawn=now+(active.Count==0?.5f:interval/OtherMobDensityMultiplier);
            int starterFree=Mathf.Min(totalFree,starterLimit-starters),otherFree=Mathf.Min(totalFree,otherLimit-others);
            // One successful encounter per tick. Never instantiate an entire
            // 30m region in a single frame after a teleport.
            for(int attempt=0;attempt<AttemptsPerTick;attempt++)
            {
                // Put the first encounter in normal viewing range, and then
                // expand the search if nearby colliders have not streamed in.
                float max=(active.Count==0 && attempt<10)?25f:SpawnMax;
                float radius=Mathf.Sqrt(Mathf.Lerp(SpawnMin*SpawnMin,max*max,Unit()));
                Vector3 center=origin+Polar(Unit()*Mathf.PI*2f,radius);
                int zone=Zone(center);
                var rule=Pick(starterFree,otherFree,now,zone,out float cadence);
                if(rule==null)continue;
                int free=IsStarterSpecies(rule.entry)?starterFree:otherFree;
                int count=IsBloodstone(rule.entry)?random.Next(1,Math.Min(4,free)+1):
                    rule.pack?random.Next(2,Math.Min(5,free)+1):1;
                if(!TryPlan(rule.entry,count,origin,center))
                {
                    // A blocked member must not prevent all starter encounters.
                    if(!IsBloodstone(rule.entry) || count==1 || !TryPlan(rule.entry,1,origin,center))continue;
                    count=1;
                }
                if(Commit(rule.entry,count)){nextSpawn=now+interval*cadence;return;}
                // A broken individual asset cannot stop all other species spawning.
                rule.failedUntil=now+5f;
            }
            if(active.Count==0 && now>=nextFailureReport)
            {
                nextFailureReport=now+8f;
                Debug.LogWarning("[WorldMobs] No valid encounter yet. Retrying; catalog="+catalog.Length+
                    ", player="+origin+", home="+home+", active terrains="+Terrain.activeTerrains.Length,player);
            }
        }

        // Double the integer weight scale so halving the starter rates
        // does not round 3x to either 1x or 2x. All other rates are unchanged.
        static int RateWeight(Rule rule)
        {
            int weight=rule.weight*(IsBloodstone(rule.entry)?BloodstoneSpawnMultiplier:OtherMobDensityMultiplier);
            // Scale all weights by 17; crab rate alone is multiplied by 10/17.
            return IsCrab(rule.entry)?10*weight:IsStarterSpecies(rule.entry)?17*weight:34*weight;
        }
        Rule Pick(int starterFree,int otherFree,float now,int zone,out float cadence)
        {
            int baseline=0,boosted=0;
            foreach(var rule in catalog)
            {
                if(!Eligible(rule,IsStarterSpecies(rule.entry)?starterFree:otherFree,now,zone))continue;
                baseline+=34*rule.weight;
                boosted+=RateWeight(rule);
            }
            cadence=boosted>0?(float)baseline/boosted:1f;
            if(boosted<=0)return null;
            int roll=random.Next(boosted);
            foreach(var rule in catalog)
            {
                if(!Eligible(rule,IsStarterSpecies(rule.entry)?starterFree:otherFree,now,zone))continue;
                roll-=RateWeight(rule);
                if(roll<0)return rule;
            }
            return null;
        }

        static bool Eligible(Rule rule,int free,float now,int zone)
        {
            return free>0 && rule.entry.model && AllowedInZone(rule.entry,zone) && (!rule.pack || IsBloodstone(rule.entry) || free>=2) && now>=rule.failedUntil;
        }

        float Unit()=> (float)random.NextDouble();
        Vector3 Polar(float angle,float radius)=>new Vector3(Mathf.Cos(angle)*radius,0,Mathf.Sin(angle)*radius);
        static float HorizontalSquared(Vector3 a,Vector3 b)
        {
            float x=a.x-b.x,z=a.z-b.z;return x*x+z*z;
        }

        bool TryPlan(MobCatalog.Entry entry,int count,Vector3 origin,Vector3 center)
        {
            bool golem=IsBloodstone(entry);
            bool starterSpecies=IsStarterSpecies(entry);
            float separation=Mathf.Max(golem?EncounterSeparation/Mathf.Sqrt(3f):EncounterSeparation/Mathf.Sqrt(OtherMobDensityMultiplier),entry.radius*2f+3f);
            if(starterSpecies)separation*=Mathf.Sqrt(2f);
            foreach(var current in active)
            {
                float required=current.bloodstone?Mathf.Max(EncounterSeparation/Mathf.Sqrt(3f),separation):separation;
                if(starterSpecies && current.starterSpecies)required=Mathf.Max(required,EncounterSeparation/Mathf.Sqrt(1.5f));
                if(current.mob && HorizontalSquared(current.mob.transform.position,center)<required*required)
                    return false;
            }
            float groupAngle=Unit()*Mathf.PI*2f;
            float minSpacing=Mathf.Max(3.6f,entry.radius*2f+1.35f);
            // Chord length between neighboring positions is at least minSpacing.
            float groupRadius=count>1?Mathf.Max(2.2f,minSpacing/(2f*Mathf.Sin(Mathf.PI/count))):0f;
            for(int i=0;i<count;i++)
            {
                Vector3 candidate=center+Polar(groupAngle+Mathf.PI*2f*i/count,groupRadius);
                if(!TryGround(candidate,origin,entry,out Vector3 pos))return false;
                // Check each member, not merely its encounter centre. No non-starter species
                // can spawn on the starter-zone side of the boundary.
                if(!AllowedInZone(entry,Zone(pos)))return false;
                foreach(var current in active)
                {
                    if(!current.mob)continue;
                    float clearance=Mathf.Max(4f,entry.radius+current.radius+1.2f);
                    if(HorizontalSquared(pos,current.mob.transform.position)<clearance*clearance)return false;
                }
                for(int j=0;j<i;j++)
                    if(HorizontalSquared(pos,positions[j])<minSpacing*minSpacing*.98f)return false;
                positions[i]=pos;
            }
            return true;
        }

        bool TryGround(Vector3 candidate,Vector3 origin,MobCatalog.Entry e,out Vector3 position)
        {
            position=default;
            // Use the existing MapMagic-aware height query, but always require a
            // real loaded collider. No spawn on an unloaded tile or in empty air.
            Vector3 probe=candidate;
            float above=2f,below=12f;
            // The player's tile may be a modified density patch (a terrain hole).
            // Use heightfield data only to choose the ray origin, never as the floor.
            bool surfacePlayer=TerrainHeightSource.TrySample(new double3(origin.x,0,origin.z),double3.zero,out float playerTerrain)
                && origin.y>=playerTerrain-3f;
            if(surfacePlayer && TerrainHeightSource.TrySample(new double3(candidate.x,0,candidate.z),double3.zero,out float surface))
            {
                probe.y=surface;above=5f;below=10f;
            }
            else if(JellyfishGroundProbe.TrySurface(candidate,origin,out float sampled))
            {
                probe.y=sampled;above=5f;below=10f;
            }
            else {probe.y=origin.y;above=3f;below=15f;}
            if(!HybridDensityPatchProbe.StartupAreaReady(candidate,1f))return false;
            if(!TestMonster.TryFloor(probe,above,below,player,null,out var floor))return false;
            if(floor.normal.y<.65f)return false;
            position=floor.point+Vector3.up*.10f;
            // Range is truly 3D: flying high above the terrain does not load surface mobs.
            if((position-origin).sqrMagnitude>SpawnLimit*SpawnLimit ||
                HorizontalSquared(position,origin)<SpawnMin*SpawnMin)return false;
            float radius=Mathf.Max(.05f,e.radius);
            float height=Mathf.Max(radius*2f,e.height);
            float half=Mathf.Max(0,height*.5f-radius);
            float checkRadius=Mathf.Max(.03f,radius-.035f);
            // Allow a few centimeters of slope clearance, rather than rejecting
            // the entire encounter when a capsule grazes the very floor it stands on.
            for(int lift=0;lift<4;lift++)
            {
                Vector3 feet=position+Vector3.up*(lift*.12f);
                if((feet-origin).sqrMagnitude>SpawnLimit*SpawnLimit)continue;
                Vector3 body=feet+Vector3.up*(height*.5f+e.hoverHeight+.08f);
                if(Physics.CheckCapsule(body-Vector3.up*half,body+Vector3.up*half,checkRadius,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))continue;
                position=feet;return true;
            }
            return false;
        }

        bool Commit(MobCatalog.Entry entry,int count)
        {
            int created=0;
            try
            {
                // Validate the full pack before Create; if a later Create fails,
                // immediately deactivate and destroy every preceding member.
                for(int i=0;i<count;i++)
                {
                    if(!player || (positions[i]-player.position).sqrMagnitude>RadiusSquared)
                        throw new InvalidOperationException("Player left the spawn radius.");
                    Quaternion facing=Quaternion.Euler(0,Unit()*360f,0);
                    var mob=create(entry,positions[i],facing);
                    if(!mob)throw new InvalidOperationException("Mob factory returned null.");
                    staged[created++]=mob;
                    if(!player || (mob.transform.position-player.position).sqrMagnitude>RadiusSquared)
                        throw new InvalidOperationException("Spawned mob outside the load radius.");
                }
                for(int i=0;i<created;i++)
                {
                    active.Add(new Live{mob=staged[i],radius=entry.radius,bloodstone=IsBloodstone(entry),starterSpecies=IsStarterSpecies(entry)});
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
                if(!mob || (mob.transform.position-origin).sqrMagnitude>RadiusSquared)
                    RemoveAt(i);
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
                RemoveAt(farthest);count--;
            }
        }
        void RemoveAt(int index)
        {
            DestroyMob(active[index].mob);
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
            for(int i=active.Count-1;i>=0;i--)DestroyMob(active[i].mob);
            active.Clear();
            foreach(var rule in catalog)rule.failedUntil=0;
            nextSpawn=0;
            hasLastPosition=false;
            suppressedUntil=0;
        }
    }
}
