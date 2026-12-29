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
        const float StarterRadius=100f;
        const float CrabRadius=250f;
        const float InsectRadius=350f;
        const float OphanimRadius=450f;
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
        // Step88: one scheduler, one candidate, no accumulated attempts.
        // Keep the Step86 per-realm cadence; a shared gap prevents two
        // physics-heavy probes on the same or adjacent frame.
        const float SurfaceProbeInterval=.5f;
        // Step98: the old weighted fox/troll lottery is preserved.
        // 1.30x cave cadence increases fox probes by 30%. The troll
        // acceptance below adds the remaining 1.60 / 1.30 factor.
        const float CaveFrequencyMultiplier98=1.30f;
        const float CaveProbeInterval=.5f/CaveFrequencyMultiplier98;
        const float EntranceProbeInterval=1f/CaveFrequencyMultiplier98;
        const float MinimumProbeGap=.25f;
        const float MaintenanceInterval=.5f;
        const float BiomeProbeInterval=.5f;
        const int FoxDensityDivisor=4;
        const int PreviousFoxDensityDivisor=2;
        const int TrollSpawnDivisor=3; // unchanged concurrent population cap
        const int TrollAcceptNumerator98=16;
        const int TrollAcceptDenominator98=39;
        float nextSurfaceProbe,nextCaveProbe,nextProbe,nextMaintenance,nextBiomeProbe,nextCaveLookup;
        int caveProbeOrdinal,biomeCursor;
        int lastLimit=-1;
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
            public bool pack,bloodstone,starter,cave,fox,longRange;
            public int weight,rateWeight,zoneMask,caveMask;
            public bool night;
            public float failedUntil;
        }

        readonly Transform player;
        readonly Vector3 home;
        readonly Rule[] catalog,caveCatalog;
        readonly Rule[][] surfaceByZone=new Rule[5][];
        readonly Func<MobCatalog.Entry, Vector3, Quaternion, GameObject, TestMonster> create;
        readonly List<Live> active = new List<Live>(16);
        readonly Vector3[] positions = new Vector3[5];
        readonly TestMonster[] staged = new TestMonster[5];
        // One in-flight encounter, one async model clone at a time. The shared
        // positions buffer is reserved while a request is in flight.
        Rule pendingRule87;
        int pendingCount87,pendingCreated87,pendingFrame87=-1;
        bool pendingCave87;
        float pendingStarted87,pendingSurfaceDelay87;
        GameObject stagingRoot87;
        AsyncInstantiateOperation<GameObject> pendingClone87;
        readonly System.Random random = new System.Random();
        float nextSpawn;
        Vector3 lastPosition;
        bool hasLastPosition;
        float suppressedUntil;
        bool realmKnown,lastCaveRealm;

        public int ActiveCount => active.Count;

        // Step83: diagnostic-only A/B test. Preserve existing runtime mobs
        // and their gameplay state; disable their entire GameObject hierarchy.
        readonly HashSet<GameObject> suspended83 = new();
        internal int SetDiagnosticSuspended83(bool suspend)
        {
            using var timing=Unlimited.DigTiming.Measure("83.mobToggle");
            realmKnown=false;
            nextMaintenance=nextProbe=nextSurfaceProbe=nextCaveProbe=0f;
            if(suspend)
            {
                CancelPending87();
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
            Func<MobCatalog.Entry, Vector3, Quaternion, GameObject, TestMonster> create)
        {
            this.player = player;this.home=home;
            this.create = create;
            var rules=new List<Rule>(entries.Length);
            var caves=new List<Rule>(2);
            var zones=new[]{new List<Rule>(),new List<Rule>(),new List<Rule>(),new List<Rule>(),new List<Rule>()};
            // Parse species names and calculate weights exactly once.
            foreach(var entry in entries)
            {
                if(entry==null || !entry.model)continue;
                float cavePower=CavePower(entry.name);
                int tier=InsectTier(entry.name);
                bool golem=IsBloodstone(entry),crab=IsCrab(entry);
                var rule=new Rule{
                    entry=entry,pack=IsPack(entry),weight=SpawnWeight(entry),
                    bloodstone=golem,starter=golem||crab,cave=cavePower>0f,
                    fox=cavePower>0f&&cavePower<2f,longRange=tier==10
                };
                string n=entry.name.Replace(" ","").ToLowerInvariant();
                rule.zoneMask=(golem?3:0)|(crab?2:0)|(golem||IsTreant(entry.name)||n=="shellbeetle"||n=="blademantis"||n=="jellyfish"?4:0)|(tier==10?24:0)|(n=="wyvern"||n=="undeadcat"?16:0);
                rule.night=n=="undeadcat"||n=="silvercat"||n=="necromancer"||n=="moonwolf"||n=="undeadhorse"||n=="firevortex"||n=="magnetar";
                if(rule.night)rule.zoneMask|=28;
                rule.caveMask=(cavePower>0?1:0)|(IsObsidianGolem(entry)?2:0)|(n=="sandworm"||n=="armoredrhino"?4:0)|(tier==10?8:0)|(n=="troglodyte"||n=="creaturerhinoceros"||n=="firevortex"?16:0);
                rule.rateWeight=RateWeight(rule);
                rules.Add(rule);
                if(rule.caveMask!=0){
                    var underground=new Rule{entry=entry,cave=true,caveMask=rule.caveMask,fox=rule.fox,weight=rule.weight,rateWeight=rule.rateWeight};
                    caves.Add(underground);
                }
                for(int z=0;z<5;z++)if((rule.zoneMask&(1<<z))!=0)zones[z].Add(rule);
            }
            catalog=rules.ToArray();caveCatalog=caves.ToArray();
            for(int z=0;z<5;z++)surfaceByZone[z]=zones[z].ToArray();
        }

        internal static bool IsTreant(string name) => string.Equals(name,"Treant",StringComparison.OrdinalIgnoreCase) || string.Equals(name,"Treeant",StringComparison.OrdinalIgnoreCase);

        internal static bool IsBloodstone(MobCatalog.Entry e)
        {
            if(e==null || !e.humanoid)return false;
            string n=e.name??"";
            return n.Equals("Stone Sentinel",StringComparison.OrdinalIgnoreCase) ||
                n.Equals("Stone Golem",StringComparison.OrdinalIgnoreCase) ||
                n.Equals("Bloodstone golem",StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsObsidianGolem(MobCatalog.Entry e) =>
            e!=null && e.humanoid && string.Equals(e.name,MobCatalog.ObsidianGolemName,StringComparison.OrdinalIgnoreCase);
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
        // Armored Rhino is a beetle, not the separate Creature Rhinoceros.
        internal static int InsectTier(string name)
        {
            string n=(name??"").Replace(" ","").ToLowerInvariant();
            if(n=="ophanim" || n=="eye")return 10;
            if(n.Contains("mantis"))return 5;
            if(n.Contains("beetle") || n=="armoredrhino" || n.Contains("jellyfish"))return 2;
            return 0;
        }
        int StarterCap(int cap) => cap<=0?0:Mathf.Min(cap,Mathf.Max(1,cap/2)*2);
        int Zone(Vector3 position)
        {
            float d=HorizontalSquared(position,home);
            return d<StarterRadius*StarterRadius?0:d<CrabRadius*CrabRadius?1:d<InsectRadius*InsectRadius?2:d<OphanimRadius*OphanimRadius?3:4;
        }
        static int CaveBand(Vector3 p) {
            if(!TerrainHeightSource.TrySample(new double3(p.x,0,p.z),double3.zero,out float h))return -1;
            float d=h-p.y;
            return d<150f?0:d<250f?1:d<350f?2:d<450f?3:4;
        }
        static bool Night => RenderSettings.sun && RenderSettings.sun.transform.forward.y>0f;
        static bool SurfaceAllowed(Rule rule,int zone) => (rule.zoneMask&(1<<zone))!=0 && (!rule.night || Night || (zone==4 && string.Equals(rule.entry.name,"Undead Cat",StringComparison.OrdinalIgnoreCase)));
        bool AllowedInZone(Rule rule,Vector3 pos,bool cave) {
            if(!cave)return SurfaceAllowed(rule,Zone(pos));
            int band=CaveBand(pos);
            return band>=0 && (rule.caveMask&(1<<band))!=0;
        }

        // Golems spawn in groups of 1–4; worm packs retain their 2–5 range.
        internal static bool IsPack(MobCatalog.Entry e)
        {
            if(e == null || IsCaveSpecies(e) || IsTreant(e.name)) return false;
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
            => TickCore(limit,interval,maxSpawnSpeed,true);

        // Startup uses the same scheduler, only surface spawning is disabled.
        public void TickCaves(int limit)
            => TickCore(limit,0f,0f,false);

        void TickCore(int limit,float interval,float maxSpawnSpeed,bool allowSurface)
        {
            if(!player){Clear();return;}
            CrystalCrabMotionPlayer.PollPreparation1194();
            float now=Time.unscaledTime;
            Vector3 origin=player.position;
            // Flight suppression is just a squared-distance check. No physics
            // or catalog work in the ordinary per-frame path. A grounded
            // teleport invalidates realm knowledge immediately.
            float stepSquared=hasLastPosition?(origin-lastPosition).sqrMagnitude:0f;
            if(maxSpawnSpeed<=0f && stepSquared>100f)realmKnown=false;
            if(hasLastPosition && maxSpawnSpeed>0f && Time.unscaledDeltaTime>0f)
            {
                float maxStep=maxSpawnSpeed*Time.unscaledDeltaTime;
                if(stepSquared>maxStep*maxStep)
                {
                    suppressedUntil=now+.65f;
                    if(pendingRule87!=null && !pendingCave87)CancelPending87();
                }
            }
            lastPosition=origin;hasLastPosition=true;
            int cap=Mathf.Clamp(limit,0,16);

            if(!realmKnown || now>=nextMaintenance || cap!=lastLimit)
                Maintain(origin,cap,now);

            // Async polling is cheap. Do not run the full ground, realm or
            // population validation while native work is still in flight.
            if(Unlimited.DigTiming.Recording)
                Unlimited.DigTiming.StartupState("87.pendingMembers",pendingRule87!=null?pendingCount87-pendingCreated87:0);
            // Geometry is the priority, not another expensive model clone or
            // physics-heavy spawn probe. Maintain/cull existing creatures above.
            bool geometryBusy=HybridDensityPatchProbe.PrioritizeCaveGeometry(origin) ||
                (caveWorld && caveWorld.PrioritizeNearbyGeometry(origin));
            if(geometryBusy)
            {
                if(pendingRule87!=null && pendingClone87==null)CancelPending87();
                // An already issued native async operation cannot be cancelled
                // cheaply; let it finish, then publish it after geometry is ready.
                return;
            }
            if(pendingRule87!=null)
            {
                if(now-pendingStarted87>15f ||
                    (positions[0]-origin).sqrMagnitude>RuleLoadRadiusSquared(pendingRule87))
                {CancelPending87();return;}
                if(pendingClone87!=null && !pendingClone87.isDone)return;
                AdvancePending87(cap);
                return;
            }
            if(pendingFrame87==Time.frameCount || now<nextProbe || active.Count>=cap)return;

            bool caveDue=now>=nextCaveProbe;
            bool surfaceDue=allowSurface && !lastCaveRealm && now>=suppressedUntil &&
                now>=nextSurfaceProbe && Time.time>=nextSpawn;
            if(!caveDue && !surfaceDue)return;

            // Counts are needed only when there's room AND a probe is due.
            int starters=0,foxes=0,trolls=0;
            foreach(var m in active)
            {
                if(m.starterSpecies)starters++;
                if(m.caveSpecies){if(m.foxSpecies86)foxes++;else trolls++;}
            }
            int baselinePerSpecies=cap>0?Mathf.Max(1,cap/2):0;
            int foxCap=baselinePerSpecies>0?Mathf.Max(1,baselinePerSpecies/FoxDensityDivisor):0;
            // Keep the Step88 concurrent cap (default: at most three
            // trolls). Step98 changes encounter frequency, not population.
            int trollCap=(baselinePerSpecies+TrollSpawnDivisor-1)/TrollSpawnDivisor;
            bool caveFree=foxes<foxCap||trolls<trollCap;
            bool caveAvailable=lastCaveRealm||(caveWorld && caveWorld.ActiveModules>0);
            if(caveDue && (!caveFree || !caveAvailable))
            {
                nextCaveProbe=now+(lastCaveRealm?CaveProbeInterval:EntranceProbeInterval);
                caveDue=false;
            }
            // Earliest due realm wins. Never execute a second candidate
            // after a rejected one, and never catch up for slow frames.
            if(caveDue && (!surfaceDue || nextCaveProbe<=nextSurfaceProbe))
            {
                nextProbe=now+MinimumProbeGap;
                nextCaveProbe=now+(lastCaveRealm?CaveProbeInterval:EntranceProbeInterval);
                ProbeCave(origin,foxes<foxCap,trolls<trollCap,now);
                return;
            }
            if(surfaceDue)
            {
                nextProbe=now+MinimumProbeGap;
                nextSurfaceProbe=now+(Zone(origin)<=1?SurfaceProbeInterval*.5f:SurfaceProbeInterval);
                int totalFree=cap-active.Count;
                int starterFree=Mathf.Max(0,Mathf.Min(totalFree,StarterCap(cap)-starters));
                ProbeSurface(origin,starterFree,totalFree,interval,now);
            }
        }

        void Maintain(Vector3 origin,int cap,float now)
        {
            using var timing=Unlimited.DigTiming.Measure("88.mobMaintenance");
            nextMaintenance=now+MaintenanceInterval;
            Unlimited.DigTiming.Count("86.playerRealmQueries",1);
            bool cave=IsUnderground(origin);
            if(!realmKnown || cave!=lastCaveRealm)
            {
                // Cave creatures can exit and burn as before. Surface
                // creatures do not persist when the player goes underground.
                if(cave)
                {
                    if(pendingRule87!=null && !pendingCave87)CancelPending87();
                    for(int i=active.Count-1;i>=0;i--)
                        if(!active[i].caveSpecies)RemoveAt(i,"player cave realm");
                }
                realmKnown=true;lastCaveRealm=cave;nextSpawn=0;
            }

            // Only look for the optional cave world at a real-time cadence.
            if(!caveWorld && now>=nextCaveLookup)
            {
                nextCaveLookup=now+1f;
                caveWorld=UnityEngine.Object.FindFirstObjectByType<Unlimited.Caves.UndergroundCaveWorld>();
            }
            if(cap!=lastLimit)
            {
                lastLimit=cap;
                int starters=0;
                foreach(var m in active)if(m.starterSpecies)starters++;
                TrimPopulation(true,StarterCap(cap),ref starters);
                // Only necessary when the inspector changes the global limit.
                while(active.Count>cap)
                {
                    int farthest=0;float best=-1f;
                    for(int i=0;i<active.Count;i++)
                    {
                        var mob=active[i].mob;
                        float d=mob?(mob.transform.position-origin).sqrMagnitude:float.PositiveInfinity;
                        if(d>best){best=d;farthest=i;}
                    }
                    RemoveAt(farthest,"population limit");
                }
            }

            // At most one surface-mob realm query per half second, instead
            // of a burst over the entire list. The player's realm switch
            // still removes surface mobs immediately on its own due tick.
            if(cave || now<nextBiomeProbe || active.Count==0)return;
            nextBiomeProbe=now+BiomeProbeInterval;
            for(int checkedCount=0;checkedCount<active.Count;checkedCount++)
            {
                if(biomeCursor>=active.Count)biomeCursor=0;
                int i=biomeCursor++;
                var m=active[i];
                if(m.caveSpecies || !m.mob)continue;
                Unlimited.DigTiming.Count("88.mobBiomeQueries",1);
                if(IsUnderground(m.mob.transform.position))
                {RemoveAt(i,"mob below surface");biomeCursor=i;}
                break;
            }
        }

        void ProbeSurface(Vector3 origin,int starterFree,int totalFree,float interval,float realNow)
        {
            using var timing=Unlimited.DigTiming.Measure("85.surfaceMobSpawnSlice");
            Unlimited.DigTiming.Count("86.surfaceSpawnProbe",1);
            float radius=Mathf.Sqrt(Mathf.Lerp(SpawnMin*SpawnMin,
                active.Count==0?25f*25f:SpawnMax*SpawnMax,Unit()));
            Vector3 center=origin+Polar(Unit()*Mathf.PI*2f,radius);
            var rule=Pick(starterFree,totalFree,realNow,Zone(center),out float cadence);
            if(rule==null)return;
            int free=rule.starter?starterFree:totalFree;
            int count=rule.bloodstone?random.Next(1,Math.Min(4,free)+1):
                rule.pack?random.Next(2,Math.Min(5,free)+1):1;
            if(rule.longRange)
            {
                float farRadius=Mathf.Sqrt(Mathf.Lerp(SpawnMin*SpawnMin,OphanimSpawnMax*OphanimSpawnMax,Unit()));
                center=origin+Polar(Unit()*Mathf.PI*2f,farRadius);
            }
            // Exactly one plan. A blocked group or Eye waits for the next
            // probe; no immediate near/far or group/single fallback.
            if(!TryPlan(rule,count,origin,center,false))return;
            if(QueueEncounter87(rule,count,false))
            {
                pendingSurfaceDelay87=interval*cadence;
                nextSpawn=Time.time+pendingSurfaceDelay87;
            }
            else rule.failedUntil=realNow+5f;
        }

        void ProbeCave(Vector3 origin,bool foxFree,bool trollFree,float now)
        {
            using var timing=Unlimited.DigTiming.Measure("85.caveMobSpawnSlice");
            int band=CaveBand(origin);
            if(band<0)return;
            var rule=PickCave(foxFree,trollFree,now,band);
            if(rule==null)return;
            // Keep the old weighted lottery (fox 1, troll 4), including
            // when either species is at its cap. With the 1.30x cadence,
            // raising troll acceptance from 1/3 to 16/39 gives an exact
            // nominal factor 1.30 * (16/39) / (1/3) = 1.60.
            if(!rule.fox && random.Next(TrollAcceptDenominator98)>=TrollAcceptNumerator98)
            {
                Unlimited.DigTiming.Count("88.trollProbeSkipped",1);
                return;
            }
            if(!rule.fox)Unlimited.DigTiming.Count("88.trollProbeAccepted",1);
            Unlimited.DigTiming.Count("86.caveSpawnProbe",1);
            Unlimited.DigTiming.Count("83.caveSpawnAttempt",1);
            float radius=Mathf.Sqrt(Mathf.Lerp(49f,25f*25f,Unit()));
            Vector3 center=origin+Polar(Unit()*Mathf.PI*2f,radius);
            if(caveProbeOrdinal++%3!=0)center.y+=(Unit()*2f-1f)*18f;
            if(!TryPlan(rule,1,origin,center,true))return;
            foreach(var other in active)
            {
                if(!other.caveSpecies || !other.mob)continue;
                float gap=rule.fox?8f:other.foxSpecies86?4f*Mathf.Sqrt(PreviousFoxDensityDivisor):4f;
                if((other.mob.transform.position-positions[0]).sqrMagnitude<gap*gap)return;
            }
            if(!QueueEncounter87(rule,1,true))rule.failedUntil=now+2f;
        }

        Rule PickCave(bool foxFree,bool trollFree,float now,int band)
        {
            int total=0;
            foreach(var rule in caveCatalog)
                if((rule.caveMask&(1<<band))!=0 && rule.entry.model && now>=rule.failedUntil && (rule.fox?foxFree:trollFree))
                    total+=rule.fox?1:FoxDensityDivisor;
            if(total==0)return null;
            int roll=random.Next(total);
            foreach(var rule in caveCatalog)
            {
                if((rule.caveMask&(1<<band))==0 || !rule.entry.model || now<rule.failedUntil || !(rule.fox?foxFree:trollFree))continue;
                roll-=rule.fox?1:FoxDensityDivisor;
                if(roll<0)return rule;
            }
            return null;
        }

        // Multiply the integer scale for ALL species to represent an exact
        // quarter-rate without rounding. Keep the baseline cadence sum on
        // the same scale so non-target encounter rates remain unchanged.
        static int RateWeight(Rule rule)
        {
            int weight=rule.weight*(rule.bloodstone?BloodstoneSpawnMultiplier:OtherMobDensityMultiplier);
            int previous=IsCrab(rule.entry)?10*weight:rule.starter?17*weight:34*weight;
            bool reduced=rule.longRange || TestMonster.IsJellyfishName(rule.entry.name);
            int scaled=(reduced?previous:previous*OphanimJellyfishRateDivisor)*15;
            string name=rule.entry.name.Replace(" ","").ToLowerInvariant();
            if(rule.starter)return scaled*4;
            if(name=="blademantis")return scaled*2/5;
            if(name=="shellbeetle")return scaled*2/3;
            return scaled;
        }
        Rule Pick(int starterFree,int otherFree,float now,int zone,out float cadence)
        {
            int baseline=0,boosted=0;
            var rules=surfaceByZone[zone];
            foreach(var rule in rules)
            {
                if(!SurfaceAllowed(rule,zone) || !Eligible(rule,rule.starter?starterFree:otherFree,now))continue;
                baseline+=34*rule.weight*OphanimJellyfishRateDivisor*15;
                boosted+=rule.rateWeight;
            }
            cadence=boosted>0?(float)baseline/boosted:1f;
            if(boosted<=0)return null;
            int roll=random.Next(boosted);
            foreach(var rule in rules)
            {
                if(!SurfaceAllowed(rule,zone) || !Eligible(rule,rule.starter?starterFree:otherFree,now))continue;
                roll-=rule.rateWeight;
                if(roll<0)return rule;
            }
            return null;
        }
        static bool Eligible(Rule rule,int free,float now) =>
            free>0 && rule.entry.model && (!rule.pack || rule.bloodstone || free>=2) && now>=rule.failedUntil;
        static float RuleLoadRadiusSquared(Rule rule) =>
            rule.longRange?OphanimLoadRadius*OphanimLoadRadius:LoadRadius*LoadRadius;

        float Unit()=> (float)random.NextDouble();
        Vector3 Polar(float angle,float radius)=>new Vector3(Mathf.Cos(angle)*radius,0,Mathf.Sin(angle)*radius);
        static float HorizontalSquared(Vector3 a,Vector3 b)
        {
            float x=a.x-b.x,z=a.z-b.z;return x*x+z*z;
        }

        bool TryPlan(Rule rule,int count,Vector3 origin,Vector3 center,bool cave)
        {
            var entry=rule.entry;
            bool golem=rule.bloodstone;
            bool starterSpecies=rule.starter;
            float separation=Mathf.Max(cave?(rule.fox?4f*Mathf.Sqrt(FoxDensityDivisor):4f):golem?EncounterSeparation/Mathf.Sqrt(3f):EncounterSeparation/Mathf.Sqrt(OtherMobDensityMultiplier),entry.radius*2f+3f);
            // Starter encounters use the unpenalized separation for doubled density.
            foreach(var current in active)
            {
                if(current.caveSpecies!=cave)continue;
                float required=current.bloodstone?Mathf.Max(EncounterSeparation/Mathf.Sqrt(3f),separation):separation;
                if(!cave && starterSpecies && current.starterSpecies)required=Mathf.Max(entry.radius*2f+3f,EncounterSeparation/Mathf.Sqrt(6f));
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
                if(!TryGround(candidate,origin,rule,cave,out Vector3 pos))return false;
                // Check each member, not merely its encounter centre. No non-starter species
                // can spawn on the starter-zone side of the boundary.
                if(!AllowedInZone(rule,pos,cave))return false;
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

        bool TryGround(Vector3 candidate,Vector3 origin,Rule rule,bool cave,out Vector3 position)
        {
            position=default;
            var e=rule.entry;
            float spawnLimit=!cave && rule.longRange?OphanimSpawnLimit:SpawnLimit;
            // Use the existing MapMagic-aware height query, but always require a
            // real loaded collider. No spawn on an unloaded tile or in empty air.
            Vector3 probe=candidate;
            float above=2f,below=12f;
            // The player's tile may be a modified density patch (a terrain hole).
            // Use heightfield data only to choose the ray origin, never as the floor.
            // The scheduler already classified the player's realm. Avoid
            // sampling the player's heightfield again for every pack member.
            if(cave) {probe.y=candidate.y;above=2.5f;below=22f;}
            else if(TerrainHeightSource.TrySample(new double3(candidate.x,0,candidate.z),double3.zero,out float surface))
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
                if(cave && CaveMobEnvironment.At(feet,height)!=CaveMobEnvironment.Exposure.Sheltered)return false;
                position=feet;return true;
            }
            return false;
        }

        bool GroundStillValid(Vector3 feet,Vector3 origin,Rule rule,bool cave)
        {
            if(!AllowedInZone(rule,feet,cave))return false;
            float spawnLimit=!cave && rule.longRange?OphanimSpawnLimit:SpawnLimit;
            if((feet-origin).sqrMagnitude>spawnLimit*spawnLimit ||
                HorizontalSquared(feet,origin)<(cave?49f:SpawnMin*SpawnMin))return false;
            if(cave)
            {
                if(!HybridDensityPatchProbe.RuntimeAreaReady(feet,.5f,out _))return false;
            }
            else if(!HybridDensityPatchProbe.StartupAreaReady(feet,1f) || IsUnderground(feet))return false;
            // Only the original floor and capsule matter here. No new
            // MapMagic height search or four-lift search during publication.
            if(!TestMonster.TryFloor(feet,.25f,.8f,player,null,out var floor) ||
                floor.normal.y<.65f || (cave && !CaveMobEnvironment.IsCaveFloor(floor.collider)))return false;
            float gap=feet.y-floor.point.y;
            if(gap<.025f || gap>.60f)return false;
            var e=rule.entry;
            float radius=Mathf.Max(.05f,e.radius);
            float height=Mathf.Max(radius*2f,e.height);
            float half=Mathf.Max(0,height*.5f-radius);
            float checkRadius=Mathf.Max(.03f,radius-.035f);
            Vector3 body=feet+Vector3.up*(height*.5f+e.hoverHeight+.08f);
            if(Physics.CheckCapsule(body-Vector3.up*half,body+Vector3.up*half,checkRadius,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))return false;
            return !cave || CaveMobEnvironment.At(feet,height)==CaveMobEnvironment.Exposure.Sheltered;
        }

        // The search path only reserves a valid encounter. No prefab cloning
        // or initialization is done on the same frame as a successful probe.
        bool QueueEncounter87(Rule rule,int count,bool cave)
        {
            if(pendingRule87!=null || count<1 || count>staged.Length)return false;
            pendingRule87=rule;pendingCount87=count;pendingCreated87=0;
            pendingCave87=cave;pendingStarted87=Time.unscaledTime;
            pendingFrame87=Time.frameCount;
            Unlimited.DigTiming.Count("83.mobCommitCall",1);
            Unlimited.DigTiming.Count("87.encounterQueued",1);
            return true;
        }

        bool PendingValid87(int limit)
        {
            if(!player || pendingRule87==null || Time.unscaledTime-pendingStarted87>15f ||
                active.Count+pendingCount87>Mathf.Min(16,limit))return false;
            var entry=pendingRule87.entry;
            if(!entry.model || (!pendingCave87 && lastCaveRealm))return false;
            // The player may have crossed the entrance between maintenance
            // ticks. Only a completed clone needs this final authoritative
            // realm check, never an in-flight poll.
            if(!pendingCave87 && pendingClone87!=null && IsUnderground(player.position))return false;
            // Do not materialize a delayed encounter after teleporting away.
            float radiusSquared=RuleLoadRadiusSquared(pendingRule87);
            for(int i=0;i<pendingCount87;i++)
                if((positions[i]-player.position).sqrMagnitude>radiusSquared)return false;
            if(pendingRule87.starter)
            {
                int starters=0;
                foreach(var item in active)if(item.starterSpecies)starters++;
                if(starters+pendingCount87>StarterCap(Mathf.Min(16,limit)))return false;
            }
            return true;
        }

        void AdvancePending87(int limit)
        {
            if(pendingFrame87==Time.frameCount)return;
            pendingFrame87=Time.frameCount;
            var rule=pendingRule87;
            if(!PendingValid87(limit)){CancelPending87();return;}
            var entry=rule.entry;
            try
            {
                if(pendingClone87==null)
                {
                    // No expensive motion parsing inside root.SetActive or
                    // on the frame that requests the native model clone.
                    // The reserved encounter remains invisible while preparing.
                    if((entry.simpleAnimations || entry.name=="Troglodyte") && entry.crabMotion &&
                        !CrystalCrabMotionPlayer.PrepareForSpawn1194(entry.crabMotion))
                    {
                        Unlimited.DigTiming.Count("1194.motionWait",1);
                        return;
                    }
                    using var timing=Unlimited.DigTiming.Measure("87.cloneRequest");
                    // An inactive, temporary parent prevents rendering, physics
                    // and imported script activation until the common factory.
                    if(!stagingRoot87)
                    {
                        stagingRoot87=new GameObject("Unlimited pending mob model");
                        stagingRoot87.SetActive(false);
                    }
                    // Keep local transforms identical to Instantiate(model,pivot,false).
                    // Catalog prefab assets are not modified by this runtime.
                    // Scene objects keep Unity's defensive synchronous snapshot.
                    var visualAsset101=MobSurfacePrefabCatalog101.Resolve(entry);
                    bool immutableAsset=!visualAsset101.scene.IsValid();
                    pendingClone87=UnityEngine.Object.InstantiateAsync(visualAsset101,
                        new InstantiateParameters{
                            parent=stagingRoot87.transform,worldSpace=false,
                            originalImmutable=immutableAsset
                        },default);
                    Unlimited.DigTiming.Count("87.cloneRequested",1);
                    if(Unlimited.DigTiming.Recording)
                        Unlimited.DigTiming.Note("Mob87 async model request: "+entry.name+" member "+(pendingCreated87+1)+"/"+pendingCount87);
                    return;
                }
                if(!pendingClone87.isDone)return; // Never WaitForCompletion.
                using var timingCommit=Unlimited.DigTiming.Measure("83.mobCommit");
                var result=pendingClone87.Result;
                pendingClone87=null;
                if(result==null || result.Length!=1 || !result[0])
                    throw new InvalidOperationException("Async model clone returned no GameObject.");
                // Ground may have streamed or changed while native jobs ran.
                // Recheck the original candidate; do not move it to a new floor.
                using(Unlimited.DigTiming.Measure("87.revalidateFloor"))
                {
                    if(!GroundStillValid(positions[pendingCreated87],player.position,rule,pendingCave87))
                    {CancelPending87();return;}
                }
                bool recording=Unlimited.DigTiming.Recording;
                var begin=recording?System.Diagnostics.Stopwatch.GetTimestamp():0L;
                TestMonster mob;
                using(Unlimited.DigTiming.Measure("87.finishMob"))
                    mob=create(entry,positions[pendingCreated87],Quaternion.Euler(0,Unit()*360f,0),result[0]);
                if(!mob)throw new InvalidOperationException("Mob factory returned null.");
                if(!pendingCave87 && Zone(positions[pendingCreated87])==4)
                {
                    if(InsectTier(entry.name)==10)TestMonsterSpawner.ApplyVariantTint(mob.gameObject,2);
                    else if(string.Equals(entry.name,"Wyvern",StringComparison.OrdinalIgnoreCase))TestMonsterSpawner.ApplyVariantTint(mob.gameObject,3);
                }
                staged[pendingCreated87++]=mob;
                if((mob.transform.position-player.position).sqrMagnitude>RuleLoadRadiusSquared(rule))
                    throw new InvalidOperationException("Spawned mob outside the load radius.");
                // An encounter is still atomic. Previously finished pack members
                // remain inactive until the whole group can be published.
                if(pendingCount87>1)mob.gameObject.SetActive(false);
                Unlimited.DigTiming.Count("87.mobFinished",1);
                if(recording)
                {
                    double ms=(System.Diagnostics.Stopwatch.GetTimestamp()-begin)*1000.0/System.Diagnostics.Stopwatch.Frequency;
                    Unlimited.DigTiming.Note("Mob87 finish: "+entry.name+" "+pendingCreated87+"/"+pendingCount87+" "+ms.ToString("F1")+"ms");
                }
                if(pendingCreated87<pendingCount87)return;

                using(Unlimited.DigTiming.Measure("87.publishEncounter"))
                {
                    // All staged pack members are inactive, so they do not
                    // intercept the original floor/capsule physics probes.
                    if(pendingCount87>1)
                    {
                        for(int i=0;i<pendingCount87;i++)
                        {
                            if(!staged[i] || (staged[i].transform.position-player.position).sqrMagnitude>RuleLoadRadiusSquared(rule) ||
                                !GroundStillValid(positions[i],player.position,rule,pendingCave87))
                            {CancelPending87();return;}
                        }
                        for(int i=0;i<pendingCount87;i++)staged[i].gameObject.SetActive(true);
                    }
                    for(int i=0;i<pendingCreated87;i++)
                    {
                        active.Add(new Live{
                            mob=staged[i],radius=entry.radius,bloodstone=rule.bloodstone,
                            starterSpecies=rule.starter,caveSpecies=rule.cave,
                            loadRadiusSquared86=RuleLoadRadiusSquared(rule),
                            foxSpecies86=rule.fox
                        });
                        staged[i]=null;
                    }
                }
                Unlimited.DigTiming.Count("87.encounterPublished",1);
                if(!pendingCave87)nextSpawn=Mathf.Max(nextSpawn,Time.time+pendingSurfaceDelay87);
                ResetPending87();
                nextProbe=Mathf.Max(nextProbe,Time.unscaledTime+MinimumProbeGap);
            }
            catch(Exception ex)
            {
                rule.failedUntil=Time.unscaledTime+(pendingCave87?2f:5f);
                CancelPending87();
                Debug.LogWarning("[WorldMobs87] Spawn failed for "+entry.name+"; group rolled back. "+ex.Message,player);
            }
        }

        void ResetPending87()
        {
            if(stagingRoot87)UnityEngine.Object.Destroy(stagingRoot87);
            stagingRoot87=null;pendingClone87=null;
            pendingRule87=null;pendingCount87=0;pendingCreated87=0;
        }

        void CancelPending87()
        {
            if(pendingRule87==null)return;
            pendingFrame87=Time.frameCount;
            nextProbe=Mathf.Max(nextProbe,Time.unscaledTime+MinimumProbeGap);
            using var timing=Unlimited.DigTiming.Measure("87.cancelEncounter");
            Unlimited.DigTiming.Count("87.encounterCancelled",1);
            // Cancel unfinished native work before removing its inactive parent.
            if(pendingClone87!=null && !pendingClone87.isDone)pendingClone87.Cancel();
            // A finished clone that was not adopted is still under stagingRoot87.
            for(int i=0;i<pendingCreated87;i++)
            {
                DestroyMob(staged[i]);staged[i]=null;
            }
            // Retry normally, without bypassing the Step86 real-time gates.
            if(!pendingCave87)nextSpawn=Time.time;
            ResetPending87();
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
            CancelPending87();
            suspended83.Clear();
            nextSurfaceProbe=nextCaveProbe=nextProbe=nextMaintenance=nextBiomeProbe=nextCaveLookup=0f;
            caveProbeOrdinal=biomeCursor=0;lastLimit=-1;
            pendingFrame87=-1;
            for(int i=active.Count-1;i>=0;i--)DestroyMob(active[i].mob);
            active.Clear();
            foreach(var rule in catalog)rule.failedUntil=0;
            nextSpawn=0;
            hasLastPosition=false;realmKnown=false;
            suppressedUntil=0;
        }
    }
}
