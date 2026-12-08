using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unlimited.Mobs
{
    // Runtime instances only. No permanent world-wide mob GameObjects or far-away pools.
    // Each spawn encounter is selected independently by species weight.
    internal sealed class WorldMobStreaming
    {
        public const float LoadRadius = 150f;
        const float RadiusSquared = LoadRadius * LoadRadius;
        const float SpawnMin = 28f;
        const float SpawnMax = 137f;
        const float SpawnLimit = 147f; // headroom before the exact 150m unload boundary
        const float EncounterSeparation = 12f;
        const int CommonWeight = 6;
        const int AttemptsPerTick = 8;

        struct Live
        {
            public TestMonster mob;
            public float radius;
        }
        sealed class Rule
        {
            public MobCatalog.Entry entry;
            public bool pack;
            public int weight;
            public float failedUntil;
        }

        readonly Transform player;
        readonly Rule[] catalog;
        readonly Func<MobCatalog.Entry, Vector3, Quaternion, TestMonster> create;
        readonly List<Live> active = new List<Live>(64);
        readonly Vector3[] positions = new Vector3[5];
        readonly TestMonster[] staged = new TestMonster[5];
        readonly System.Random random = new System.Random();
        float nextSpawn;
        Vector3 lastPosition;
        bool hasLastPosition;
        float suppressedUntil;

        public int ActiveCount => active.Count;

        public WorldMobStreaming(Transform player, MobCatalog.Entry[] entries,
            Func<MobCatalog.Entry, Vector3, Quaternion, TestMonster> create)
        {
            this.player = player;
            this.create = create;
            var rules=new List<Rule>(entries.Length);
            foreach(var entry in entries)
                if(entry!=null && entry.model)
                    rules.Add(new Rule{entry=entry,pack=IsPack(entry),weight=SpawnWeight(entry)});
            catalog=rules.ToArray();
        }

        // Only these two species spawn in packs, never as a new isolated individual.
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
            // Respect a reduced cap in the Inspector without leaving old roots behind.
            while(active.Count>limit)
            {
                int farthest=0;
                float distance=-1;
                for(int i=0;i<active.Count;i++)
                {
                    float d=(active[i].mob.transform.position-player.position).sqrMagnitude;
                    if(d>distance){distance=d;farthest=i;}
                }
                RemoveAt(farthest);
            }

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
            if(Time.unscaledTime<suppressedUntil || active.Count>=limit || now<nextSpawn)return;
            nextSpawn=now+interval;
            int free=limit-active.Count;
            // One successful encounter per tick. Never instantiate an entire
            // 150m region in a single frame after a teleport.
            for(int attempt=0;attempt<AttemptsPerTick;attempt++)
            {
                var rule=Pick(free,now);
                if(rule==null)return;
                int count=rule.pack?random.Next(2,Math.Min(5,free)+1):1;
                if(!TryPlan(rule.entry,count,origin))continue;
                if(Commit(rule.entry,count))return;
                // A broken individual asset cannot stop all other species spawning.
                rule.failedUntil=now+15f;
            }
        }

        Rule Pick(int free,float now)
        {
            int total=0;
            foreach(var rule in catalog)
                if(Eligible(rule,free,now))total+=rule.weight;
            if(total<=0)return null;
            int roll=random.Next(total);
            foreach(var rule in catalog)
            {
                if(!Eligible(rule,free,now))continue;
                roll-=rule.weight;
                if(roll<0)return rule;
            }
            return null;
        }

        static bool Eligible(Rule rule,int free,float now)
        {
            return rule.entry.model && (!rule.pack || free>=2) && now>=rule.failedUntil;
        }

        float Unit()=> (float)random.NextDouble();
        Vector3 Polar(float angle,float radius)=>new Vector3(Mathf.Cos(angle)*radius,0,Mathf.Sin(angle)*radius);
        static float HorizontalSquared(Vector3 a,Vector3 b)
        {
            float x=a.x-b.x,z=a.z-b.z;return x*x+z*z;
        }

        bool TryPlan(MobCatalog.Entry entry,int count,Vector3 origin)
        {
            // Sample uniformly by area, not uniformly by radial distance.
            float radius=Mathf.Sqrt(Mathf.Lerp(SpawnMin*SpawnMin,SpawnMax*SpawnMax,Unit()));
            Vector3 center=origin+Polar(Unit()*Mathf.PI*2f,radius);
            float separation=Mathf.Max(EncounterSeparation,entry.radius*2f+3f);
            foreach(var current in active)
            {
                if(current.mob && HorizontalSquared(current.mob.transform.position,center)<separation*separation)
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
            if(JellyfishGroundProbe.TrySurface(candidate,origin,out float surface))
            {
                probe.y=surface;above=4f;below=7f;
            }
            else if(JellyfishGroundProbe.TryTerrain(candidate,out float terrain) && origin.y>=terrain-3f)
            {
                probe.y=terrain;above=4f;below=7f;
            }
            else probe.y=origin.y;
            if(!TestMonster.TryFloor(probe,above,below,player,null,out var floor))return false;
            if(floor.normal.y<.65f)return false;
            position=floor.point+Vector3.up*.10f;
            // Range is truly 3D: flying high above the terrain does not load surface mobs.
            if((position-origin).sqrMagnitude>SpawnLimit*SpawnLimit ||
                HorizontalSquared(position,origin)<SpawnMin*SpawnMin)return false;
            float radius=Mathf.Max(.05f,e.radius);
            float height=Mathf.Max(radius*2f,e.height);
            float half=Mathf.Max(0,height*.5f-radius);
            Vector3 body=position+Vector3.up*(height*.5f+e.hoverHeight+.08f);
            // Check actual occupied volume even if the heightfield says it is clear.
            if(Physics.CheckCapsule(body-Vector3.up*half,body+Vector3.up*half,radius,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))return false;
            return true;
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
                }
                for(int i=0;i<created;i++)
                {
                    active.Add(new Live{mob=staged[i],radius=entry.radius});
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
