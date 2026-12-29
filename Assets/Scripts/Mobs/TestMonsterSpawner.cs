using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Unlimited.Mobs
{
    // Retain the existing component's GUID and PlayerController integration.
    // A single spawner handles all catalog entries. No gameplay prefab files.
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(20000)]
    public sealed class TestMonsterSpawner : MonoBehaviour
    {
        public bool spawnEnabled = true;
        public static readonly bool FreezeProfileDisableMobs = false;
        // Temporary inspection filter. Set false to restore the full lineup.
        private const bool FireVortexOnly = false;
        public bool respawn = false;
        [Tooltip("Enable combat only for the new rhinoceros in the test lineup (on next Play).")]
        public bool rhinoCombatInLineup = false;
        [Header("World mob streaming")]
        [Tooltip("Restore the old inspection row on the next Play session.")]
        public bool useInspectionLineup = false;
        [Tooltip("Base cap: default 48 gives at most 16 live mobs total, up to 8 starter mobs and 3 cave trolls.")]
        [Range(8,128)] public int worldMobLimit = 48;
        private int EffectiveWorldMobLimit => Mathf.Max(2, Mathf.RoundToInt(Mathf.Clamp(worldMobLimit,8,128) / 3f));
        [Tooltip("Base spawn interval. Runtime uses nine times this value.")]
        [Min(.1f)] public float worldSpawnInterval = .45f;
        [Tooltip("Pause new spawns during very fast flight; distance unloading always remains active.")]
        [Min(0f)] public float worldMaxSpawnSpeed = 100f;
        [SerializeField] int activeWorldMobs;
        WorldMobStreaming world;
        global::PlayerController streamingOwner88;
        bool streamingDisabled88;
        // Step83 is session-only, and starts in NORMAL mode on every Play.
        bool diagnosticMobsOff83;
        int diagnosticSuspended83;

        void HandleDiagnosticToggle83()
        {
            var kb=Keyboard.current;
            if(kb==null || !kb.mKey.wasPressedThisFrame ||
               !(kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) ||
               !(kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed))return;
            if(Unlimited.WorldStartupGate.Loading || deferredMobLoad75!=null || world==null || !player)
            {
                Unlimited.Items.InventoryRuntime.BuildMessage("Mob test: wait for world and mobs to load");
                Debug.Log("[MobAB83] Switch ignored: world/catalog not ready",this);
                return;
            }

            diagnosticMobsOff83=!diagnosticMobsOff83;
            diagnosticSuspended83=world.SetDiagnosticSuspended83(diagnosticMobsOff83);
            activeWorldMobs=diagnosticMobsOff83?0:world.ActiveCount;
            int remaining=FindObjectsByType<TestMonster>(FindObjectsInactive.Exclude,FindObjectsSortMode.None).Length;
            string msg=diagnosticMobsOff83
                ? "MOBS OFF | suspended="+diagnosticSuspended83+" | remaining active="+remaining
                : "MOBS ON | resumed="+diagnosticSuspended83+" | active="+remaining;
            Unlimited.DigTiming.Count("83.mobSwitch",1);
            Unlimited.DigTiming.Note("[MobAB83] "+msg);
            Debug.Log("[MobAB83] "+msg,this);
            Unlimited.Items.InventoryRuntime.BuildMessage(msg);
            if(diagnosticMobsOff83 && remaining!=0)
                Debug.LogWarning("[MobAB83] Some mobs are not owned by the world spawner; OFF is not a complete isolation.",this);
        }
        public float respawnDelay = 12f;
        sealed class Slot { public MobCatalog.Entry data; public TestMonster instance; public bool spawned, failed; public float nextTry, waitingSince; public bool reported; }
        CharacterController player;
        bool inspectionLineup, linePlaced, lineReported;
        float lineNextTry, lineStarted;
        Slot[] slots = Array.Empty<Slot>();
        Coroutine deferredMobLoad75;
        bool mobLoadAttempted75;
        float mobEarliestLoad75=-1f;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void EnsurePlayerSpawner()
        {
            if (FreezeProfileDisableMobs) { foreach(var spawner in FindObjectsByType<TestMonsterSpawner>(FindObjectsInactive.Include, FindObjectsSortMode.None)) spawner.enabled=false; foreach(var mob in FindObjectsByType<TestMonster>(FindObjectsInactive.Include, FindObjectsSortMode.None)) mob.gameObject.SetActive(false); return; }
            // Older scenes may have a disabled test spawner on the player.
            foreach (var controller in FindObjectsByType<global::PlayerController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var spawner = controller.GetComponent<TestMonsterSpawner>();
                if (!spawner) spawner = controller.gameObject.AddComponent<TestMonsterSpawner>();
                spawner.enabled = true;
            }
        }

        void Start()
        {
            using var startupDiagnostic=Unlimited.StartupDiagnostics.Measure("TestMonsterSpawner.Start");
            if (FreezeProfileDisableMobs) { enabled=false; return; }
            player = GetComponent<CharacterController>();
            // Do not deserialize the complete model tree in Start. Update
            // schedules it after the critical gate releases gameplay.
            Unlimited.StartupDiagnostics.Mark("STEP75 mob catalog deferred until after safe spawn");
        }

        IEnumerator InitializeMobs75()
        {
            // Let StartCoroutine return before any initialization completes.
            yield return null;
            long mobStart=System.Diagnostics.Stopwatch.GetTimestamp();
            Debug.Log("[WorldMobs75] Loading catalog asynchronously after spawn",this);
            Unlimited.StartupDiagnostics.PostStartupNote75("mob catalog begin");
            try
            {
            var request=Resources.LoadAsync<MobCatalog>("Unlimited/MobCatalog");
            yield return request;
            var catalog=request.asset as MobCatalog;
            Unlimited.StartupDiagnostics.PostStartupNote75("central asynchronous mob catalog delivered");
            var entries=catalog?catalog.entries:null;
            var recoveryRequest=Resources.LoadAsync<MobCatalog>("Unlimited/BloodstoneFallback");
            yield return recoveryRequest;
            var recovery=recoveryRequest.asset as MobCatalog;
            if(recovery && recovery.entries!=null)
            {
                var loaded=(entries??Array.Empty<MobCatalog.Entry>()).Where(e=>e!=null && e.model).ToList();
                bool good=loaded.Any(e=>WorldMobStreaming.IsBloodstone(e) && e.material && e.avatar && e.controller && e.attack);
                if(!good)
                {
                    var backup=recovery.entries.FirstOrDefault(e=>WorldMobStreaming.IsBloodstone(e) && e.model && e.material && e.avatar && e.controller && e.attack);
                    if(backup!=null)
                    {
                        loaded.RemoveAll(e=>WorldMobStreaming.IsBloodstone(e));loaded.Add(backup);
                        Debug.LogWarning("[WorldMobs] Restored Bloodstone from fallback references.",this);
                    }
                }
                entries=loaded.ToArray();
            }
#if UNITY_EDITOR
            // A stale saved catalog or disabled domain reload cannot hide newly installed
            // creatures. Resolve each GLB independently, leaving ice/golem references intact.
            var merged = new System.Collections.Generic.List<MobCatalog.Entry>(entries ?? Array.Empty<MobCatalog.Entry>());
            merged.RemoveAll(e=>e!=null && (e.name=="Dryad" || MobCatalog.IsRetiredPreview(e.name)));
            foreach(string id in MobCatalog.CreatureIds)
            {
                // A missing/obsolete editor entry can still be resolved.
                // At most one species fallback is attempted in a frame.
                yield return null;
                try
                {
                if (FireVortexOnly && id != "Magnetar" && id != "UndeadCat" && id != "MoonWolf") continue;
                string name=MobCatalog.CreatureName(id);
                // Re-resolve both cave creatures even if an old inspection entry exists.
                bool caveId=id=="Troll2" || id=="FoxFurZombie";
                if(!caveId && merged.Exists(e=>e!=null && e.name==name && e.model && e.material && (!e.simpleAnimations || e.crabMotion)))continue;
                var model=UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(MobCatalog.CreatureModelPath(id));
                var material=UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Monsters/"+(MobCatalog.IsCosmicBear(id)?"UrsaMajor/UrsaMajor":id+"/"+id)+".mat");
                var motion=UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Animations/"+id+"/"+id+".bytes");
                if(!model){Debug.LogError("[Mobs] Missing imported model: "+MobCatalog.CreatureModelPath(id),this);continue;}
                if(caveId && !material)continue; // retain a valid resource entry on missing editor assets
                var entry=MobCatalog.CreateCreatureEntry(id,model,material,motion);
                if(id=="FoxFurZombie" || MobCatalog.IsNativeFbx(id) || MobCatalog.IsCosmicBear(id) || id=="FireVortex" || id=="Magnetar" || id=="UndeadCat" || id=="SilverCat" || id=="MoonWolf" || id=="UndeadHorse")entry.clips=UnityEditor.AssetDatabase.LoadAllAssetsAtPath(MobCatalog.CreatureModelPath(id)).OfType<AnimationClip>().Where(c=>!c.name.StartsWith("__preview__") && c.length>0).ToArray();
                if(caveId && (entry.clips==null || entry.clips.Length==0))
                {
                    var prior=merged.FirstOrDefault(e=>e!=null && WorldMobStreaming.CavePower(e.name)==WorldMobStreaming.CavePower(name) && e.clips!=null && e.clips.Length>0);
                    if(prior!=null)entry.clips=prior.clips;
                }
                if(id=="Troglodyte")entry.surfaceMaterials=new[]{material,UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Monsters/Troglodyte/TroglodyteUpperJaw.mat")};
                if(id=="Troll2")entry.surfaceMaterials=new[]{material,UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Monsters/Troll2/Troll2Sword.mat")};
                if(id=="Treant")entry.sourceSoleProbe=UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Models/Monsters/TreantSoles.bytes");
                if(id=="Velociraptor")entry.morphMotion=UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Animations/Velociraptor/VelociraptorMorph.bytes");
                int slotCount=id=="Ophanim"?6:id=="Wyvern"?4:id=="Velociraptor"||id=="Sandworm"?2:0;
                if(slotCount>0)
                {
                    entry.surfaceMaterials=new Material[slotCount];
                    for(int i=0;i<slotCount;i++)entry.surfaceMaterials[i]=UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Monsters/"+id+"/"+id+"Slot"+i+".mat");
                    entry.material=entry.surfaceMaterials[id=="Ophanim"?1:0];
                }
                merged.RemoveAll(e=>e!=null && (e.name==name || (caveId && WorldMobStreaming.CavePower(e.name)==WorldMobStreaming.CavePower(name))));
                merged.Add(entry);
                }
                catch(Exception ex){Debug.LogWarning("[WorldMobs] Keeping previous entry for "+id+": "+ex.Message,this);}
            }
            if(!FireVortexOnly && !merged.Exists(e=>e!=null && e.name=="Necromancer" && e.model))
            {
                yield return null;
                var nec=UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Monsters/Necromancer.fbx");
                if(nec)
                {
                    var clips=new System.Collections.Generic.List<AnimationClip>();
                    foreach(var guid in UnityEditor.AssetDatabase.FindAssets("t:AnimationClip",new[]{"Assets/Animations/Necromancer"}))
                        foreach(var asset in UnityEditor.AssetDatabase.LoadAllAssetsAtPath(UnityEditor.AssetDatabase.GUIDToAssetPath(guid)))
                            if(asset is AnimationClip clip && !clip.name.StartsWith("__preview__") && !clips.Contains(clip))clips.Add(clip);
                    merged.RemoveAll(e=>e!=null && e.name=="Necromancer");
                    merged.Add(new MobCatalog.Entry{name="Necromancer",model=nec,material=UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Monsters/Necromancer/Necromancer.mat"),height=2.5f,radius=.65f,visualScale=1f,directSampling=true,clips=clips.ToArray()});
                }
            }
            // Preserve the silver variant even with an older central catalog.
            var silverMaterial=UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Monsters/SilverCat/SilverCat.mat");
            var catEntry=merged.Find(e=>e!=null && e.name=="Undead Cat");
            if(silverMaterial && catEntry!=null && catEntry.model)
            {
                merged.RemoveAll(e=>e!=null && e.name=="Silver Cat");
                merged.Add(new MobCatalog.Entry{name="Silver Cat",model=catEntry.model,material=silverMaterial,
                    height=2.75184f,radius=.931392f,visualScale=1f,directSampling=true,attackRange=3.8f,clips=catEntry.clips});
            }
            entries=merged.ToArray();
#endif
            // Resolve from the supplied FBXs directly in the editor; resource catalog is only a build fallback.
            MobCatalog.Entry rhinoEntry=null;
#if UNITY_EDITOR
            yield return null;
            rhinoEntry=CreatureRhinoResolver.Resolve(true);
#endif
            if(rhinoEntry==null)
            {
                var rhinoRequest=Resources.LoadAsync<MobCatalog>("Unlimited/CreatureRhinoCatalog");
                yield return rhinoRequest;
                var rhinoCatalog=rhinoRequest.asset as MobCatalog;
                if(rhinoCatalog && rhinoCatalog.entries!=null)
                    rhinoEntry=rhinoCatalog.entries.FirstOrDefault(e=>e!=null && e.model);
            }
            if(rhinoEntry!=null)
            {
                var all=(entries ?? Array.Empty<MobCatalog.Entry>()).Where(e=>e!=null && e.name!="Creature Rhinoceros").ToList();
                all.Add(rhinoEntry);
                entries=all.ToArray();
                Debug.Log("[Creature Rhinoceros] Added to mob catalog.",this);
            }
            else Debug.LogError("[Creature Rhinoceros] Not registered: check the preceding registration error.",this);
            if (entries == null || entries.Length == 0)
            { Debug.LogError("[CrystalCrab] Catalog is empty or the GLB did not import. Check Assets/Models/Monsters/CrystalCrab.glb."); yield break; }
            entries = Array.FindAll(entries, e => e != null && e.model && !MobCatalog.IsRetiredPreview(e.name) && (!FireVortexOnly || e.name == "Magnetar" || e.name == "Undead Cat" || e.name == "Moon Wolf"));
            if (entries.Length == 0)
            { Debug.LogError("[Mobs] No enabled entry in catalog (check Fire Vortex model)."); yield break; }
            // Absolute inspection dimensions also override stale serialized catalogs.
            for(int i=0;i<entries.Length;i++)
            {
                var e=entries[i];
                // Work on a private entry for this species. Resource assets
                // can persist between Play sessions (domain reload disabled).
                // Multiplying an asset entry in place would halve it again.
                if(TestMonster.IsJellyfishName(e.name))
                    entries[i]=e=HalfSizeJellyfish(e);
                const float golemHeight=3.6f/2.5f*1.5f*.9f*.8f*.8f;
                if((WorldMobStreaming.IsBloodstone(e) || WorldMobStreaming.IsTreant(e.name)) && e.height>golemHeight+.0001f)
                {
                    float ratio=golemHeight/e.height;
                    e.height=golemHeight;e.radius*=ratio;e.visualScale*=ratio;e.visualOffset*=ratio;
                    if(WorldMobStreaming.IsTreant(e.name))e.attackRange=1f;
                }
                // Absolute target avoids repeated reductions after scene reloads
                // when Unity keeps the Resources catalogue in memory.
                const float crabHeight=1.65f*1.5f*.7f;
                if(WorldMobStreaming.IsCrab(e) && e.height>crabHeight+.0001f)
                {
                    float ratio=crabHeight/e.height;
                    e.height=crabHeight;e.radius*=ratio;e.visualScale*=ratio;e.visualOffset*=ratio;
                    e.attackRange*=ratio;
                }
                if(e.name=="Sandworm"){e.visualScale=2f;e.height=5.4f;e.radius=2.2f;}
                if(e.name=="Velociraptor"){e.visualScale=2f;e.height=4.1f;e.radius=1.1f;e.attackRange=4.6f;}
                if(e.name=="Necromancer"){e.visualScale=5f;e.height=12.5f;e.radius=3.25f;e.hoverHeight=0f;}
                if(TestMonster.IsJellyfishName(e.name))
                {
                    e.name="Jellyfish";e.hoverHeight=0f;e.humanoid=false;e.staticPreview=false;
                    if(e.crabMotion)e.simpleAnimations=true;
                }
                if(WorldMobStreaming.InsectTier(e.name)==10)
                {
                    e.staticPreview=false;e.humanoid=false;
                    if(e.crabMotion)e.simpleAnimations=true;
                    e.attackRange=TestMonster.OphanimAttackRange;
                }
                if(e.name=="Wyvern")MobCatalog.ConfigureWyvernHover(e); // Override stale serialized 1m entries.
                if(e.name=="Fire Vortex")e.hoverHeight=4f;
                if(e.name=="Undead Cat"){e.height=1.37592f;e.radius=.465696f;e.visualScale=1f;}
                if(e.name=="Silver Cat"){e.height=2.75184f;e.radius=.931392f;e.visualScale=1f;}
                if(e.name=="Moon Wolf"){e.height=2.4f;e.radius=.8f;e.visualScale=1f;e.attackRange=4f;}
                if(e.name=="Magnetar"){e.height=5f;e.radius=1.6f;e.hoverHeight=1f;}
                if(e.name=="FoxFurZombie"){e.visualScale=.416f;e.height=2.88f;e.radius=.56f;e.hoverHeight=0f;}
                if(WorldMobStreaming.IsCaveSpecies(e)){
                    e.name=WorldMobStreaming.CavePower(e.name)<2f?"FoxFurZombie":"Troll";
                    e.humanoid=false;e.staticPreview=false;e.simpleAnimations=false;e.hoverHeight=0f;e.directSampling=true;
                }
            }
            // The normalized ordinary golem is the single source of dimensions,
            // rig, normal animations and material. Never scale the shared asset.
            var ordinaryGolem=entries.FirstOrDefault(WorldMobStreaming.IsBloodstone);
            if(ordinaryGolem!=null)
            {
                entries=entries.Where(e=>!WorldMobStreaming.IsObsidianGolem(e))
                    .Concat(new[]{MobCatalog.CreateObsidianGolem(ordinaryGolem)}).ToArray();
            }
            // Optional visual-prefab asset generated in Edit Mode, not at spawn.
            // A missing/stale entry automatically selects the original model.
            var visualPrefabRequest101=Resources.LoadAsync<MobSurfacePrefabCatalog101>("Unlimited/MobSurfacePrefabCatalog101");
            yield return visualPrefabRequest101;
            MobSurfacePrefabCatalog101.Use(visualPrefabRequest101.asset as MobSurfacePrefabCatalog101);
            // After the loading gate and catalog normalization, before streaming.
            // Yield once per renderer instead of reading imported materials in Create.
            yield return PrepareSurfacePlans119(entries);
            spawnEnabled=true;
            inspectionLineup = false; // Restore streamed gameplay, not the obsolete test row.
            if (!inspectionLineup)
            {
                var owner=GetComponent<global::PlayerController>();
                Vector3 home=owner?owner.HomePosition:transform.position;
                if(!entries.Any(WorldMobStreaming.IsBloodstone))Debug.LogWarning("[WorldMobs] Bloodstone golem missing; ordinary species will still spawn beyond the starter zone.",this);
                world = new WorldMobStreaming(transform, home, entries,
                    (entry, position, rotation, preparedModel) => Create(entry,position,rotation,transform,false,preparedModel));
                activeWorldMobs = 0;
                Debug.Log("[WorldMobs] Spatial spawning enabled; radius="+WorldMobStreaming.LoadRadius+"m; Ophanim radius="+WorldMobStreaming.OphanimLoadRadius+"m; shared limit="+EffectiveWorldMobLimit+"; other limit="+Mathf.Min(16,EffectiveWorldMobLimit)+
                    "; starter zones 100m / 250m from home; catalog="+entries.Length+"; old inspection row disabled.",this);
                yield break;
            }
            Array.Sort(entries, (a,b) => LineupOrder(a).CompareTo(LineupOrder(b)));
            // Three instances of the same Stone Sentinel asset. No meshes, clips,
            // shader variants or prefabs are copied into the build.
            var expanded = new System.Collections.Generic.List<MobCatalog.Entry>();
            foreach (var entry in entries)
            {
                int count = entry.humanoid ? 3 : 1;
                for (int i=0;i<count;i++) expanded.Add(entry);
            }
            slots = Array.ConvertAll(expanded.ToArray(), e => new Slot { data = e, nextTry = Time.time + .5f, waitingSince = Time.time });
            lineStarted = Time.time;
            lineNextTry = Time.time + .5f;
            if (Array.Exists(entries, e => e != null && e.simpleAnimations)) spawnEnabled = true;
            }
            finally
            {
                deferredMobLoad75=null;
                string elapsed=((System.Diagnostics.Stopwatch.GetTimestamp()-mobStart)/(double)System.Diagnostics.Stopwatch.Frequency).ToString("F1");
                Debug.Log("[WorldMobs75] Deferred initialization ended after "+elapsed+"s",this);
                Unlimited.StartupDiagnostics.PostStartupNote75("mob initialization ended elapsed="+elapsed+"s worldReady="+(world!=null));
            }
        }
        // Player replacement or reactivation must not leave the previous test mob behind.
        void OnDisable()
        {
            MobRenderDiagnostics1196.RestoreAndClear();
            if(deferredMobLoad75!=null)
            {
                var runningLoad=deferredMobLoad75;
                deferredMobLoad75=null;
                StopCoroutine(runningLoad);
                mobLoadAttempted75=false;mobEarliestLoad75=-1f;
            }
            world?.Clear();
            streamingDisabled88=false;
            diagnosticMobsOff83=false;
            diagnosticSuspended83=0;
            activeWorldMobs=0;
            linePlaced = false;
            fixedLinePositions = null;
            lineReported = false;
            foreach (var s in slots)
            {
                if (s.instance) Destroy(s.instance.gameObject);
                s.instance = null;
                s.spawned = false;
                s.failed = false;
                s.nextTry = Time.time + .5f;
                s.waitingSince = Time.time; s.reported = false;
            }
        }
        void OnEnable()
        {
            lineStarted = Time.time;
            lineNextTry = Time.time + .5f;
            foreach (var s in slots) s.nextTry = Time.time + 1f;
        }
        void Update()
        {
            using var profile83=Unlimited.DigTiming.Measure("83.mobSpawnerUpdate");
            using var startupDiagnostic=Unlimited.WorldStartupGate.Loading?Unlimited.StartupDiagnostics.Measure("TestMonsterSpawner.Update",false):default;
            if (FreezeProfileDisableMobs) { enabled=false; return; }
            if (!player) player = GetComponent<CharacterController>();
            // Legacy mob A/B switch disabled.
            Unlimited.DigTiming.StartupState("83.mobsOff",diagnosticMobsOff83?1:0);
            Unlimited.DigTiming.StartupState("83.mobCatalogReady",world!=null && deferredMobLoad75==null?1:0);
            Unlimited.DigTiming.StartupState("83.mobCount",diagnosticMobsOff83?0:activeWorldMobs);
            Unlimited.DigTiming.StartupState("83.suspended",diagnosticMobsOff83?diagnosticSuspended83:0);
            if(diagnosticMobsOff83)return; // No scans, spawns, model creation or catalog loading.
            if(!mobLoadAttempted75)
            {
                var owner=GetComponent<global::PlayerController>();
                if(Unlimited.WorldStartupGate.CoverActive111 || Unlimited.WorldStartupGate.Loading || (owner && owner.IsWaitingForWorld))return;
                if(mobEarliestLoad75<0f)mobEarliestLoad75=Time.unscaledTime+.5f;
                if(Time.unscaledTime<mobEarliestLoad75)return;
                mobLoadAttempted75=true;
                deferredMobLoad75=StartCoroutine(InitializeMobs75());
            }
            if(deferredMobLoad75!=null)return;
            if (world!=null)
            {
                if(!spawnEnabled || !player)
                {
                    if(!streamingDisabled88){world.Clear();activeWorldMobs=0;streamingDisabled88=true;}
                    return;
                }
                streamingDisabled88=false;
                if(!streamingOwner88)streamingOwner88=GetComponent<global::PlayerController>();
                var owner=streamingOwner88;
                if(owner && owner.IsWaitingForWorld){
                    // Prepopulate cooked cave floors even behind the loading screen.
                    world.TickCaves(EffectiveWorldMobLimit);activeWorldMobs=world.ActiveCount;return;
                }
                world.Tick(EffectiveWorldMobLimit,Mathf.Max(.1f,worldSpawnInterval)*9f,
                    owner && !owner.IsFlying?0f:worldMaxSpawnSpeed);
                activeWorldMobs=world.ActiveCount;
                return;
            }
            if (!spawnEnabled || !player) return;
            if (inspectionLineup) { TickLineup(); return; }
            for (int i=0;i<slots.Length;i++)
            {
                var s=slots[i];
                if (s.failed || s.instance || (s.spawned && !respawn) || Time.time < s.nextTry) continue;
                if (!player.enabled && !s.data.simpleAnimations) continue;
                s.nextTry=Time.time+.75f;
                if (!s.data.simpleAnimations && !TestMonster.TryFloor(transform.position,.6f,1.2f,transform,null,out _)) continue;
                if (!TryPosition(s.data,i,out var p,out var q) ||
                    (p-transform.position).sqrMagnitude>WorldMobStreaming.LoadRadiusSquaredFor(s.data.name))
                {
                    if (s.data.simpleAnimations && !s.reported && Time.time-s.waitingSince > 12f)
                    {
                        s.reported = true;
                        Debug.LogError("[Mobs] "+s.data.name+" waiting for a clear ground spawn near player " + transform.position +
                            ". Player controller enabled=" + player.enabled + ". Retrying.", this);
                    }
                    continue;
                }
                try
                {
                    s.instance=Create(s.data,p,q,transform); s.spawned=true;
                    s.nextTry=Time.time+Mathf.Max(1f,respawnDelay);
                    Debug.Log("[Mobs] Spawned " + s.data.name);
                }
                catch(Exception e) { s.failed=true; Debug.LogException(e,this); }
            }
        }
        // Catch movement that occurred after our Update and deactivate before rendering.
        void LateUpdate()
        {
            using var profile83=Unlimited.DigTiming.Measure("83.mobSpawnerLate");
            if(diagnosticMobsOff83)
            {
                MobRenderDiagnostics1196.Tick(this,true);
                return; // No culling or reactivation during OFF.
            }
        using var startupPhase72=Unlimited.WorldStartupGate.Loading?Unlimited.StartupDiagnostics.Measure("TestMonsterSpawner.LateUpdate",false):default;

            if (world != null)
            {
                if(!streamingDisabled88)world.CullOutside();
                activeWorldMobs = world.ActiveCount;
                MobRenderDiagnostics1196.Tick(this,false);
                return;
            }
            // The optional inspection lineup obeys the same hard visibility limit.
            foreach (var slot in slots)
            {
                if (!slot.instance) continue;
                var root = slot.instance.gameObject;
                bool near = (root.transform.position - transform.position).sqrMagnitude <= WorldMobStreaming.LoadRadiusSquaredFor(slot.data.name);
                if (root.activeSelf != near) root.SetActive(near);
            }
            MobRenderDiagnostics1196.Tick(this,false);
        }
        static int LineupOrder(MobCatalog.Entry e)
        {
            // Ice, three golems, crab, beetle, mantis, rhino, jellyfish.
            if(e.name=="Ursa Major")return 15;
            if(e.name=="Ursa Cub")return 16;
            if(e.name=="Creature Rhinoceros")return 23;
            if(e.name=="Undead Horse")return 22;
            if(e.name=="Moon Wolf")return 21;
            if(e.name=="Silver Cat")return 20;
            if(e.name=="Undead Cat")return 19;
            if(e.name=="Magnetar")return 18;
            if(e.name=="Fire Vortex")return 17;
            if(e.name=="Troglodyte")return 13;
            if(e.name=="Troll")return 14;
            if(e.name=="FoxFurZombie")return 12;
            if(e.name=="Necromancer")return 11;
            if (e.humanoid) return 1;
            if (!e.simpleAnimations) return 0;
            switch(e.name)
            {
                case "Crystal Crab": return 2;
                case "Shell Beetle": return 3;
                case "Blade Mantis": return 4;
                case "Armored Rhino": return 5;
                case "Treant": return 6;
                case "Jellyfish": return 7;
                case "Ophanim": return 8;
                case "Wyvern": return 9;
                default: return 10;
            }
        }

        static readonly float[] LineupDistances = { 36f, 32f, 40f, 30f, 44f, 28f, 26f, 24f, 22f, 20f, 18f, 16f, 14f, 12f, 10f, 8f, 6f };
        static readonly float[] LineupAngles = { 0f, -22.5f, 22.5f, -45f, 45f, -75f, 75f, -110f, 110f, 180f };
        const float LineupSpacing = 3.6f;
        const float GolemSpacing = 2.1f;

        Vector3[] fixedLinePositions;
        Quaternion fixedLineRotation;
        void TickLineup()
        {
            if (linePlaced || slots.Length == 0 || Time.time < lineNextTry) return;
            lineNextTry = Time.time + .85f;
            if (fixedLinePositions == null)
            {
                if (!TryPlanLineup(out var positions, out var rotation)) return;
                fixedLinePositions = positions;
                fixedLineRotation = rotation;
            }
            for (int i=0;i<slots.Length;i++)
                if (!slots[i].spawned) SpawnLineSlot(i,fixedLinePositions[i],fixedLineRotation);
            linePlaced=Array.TrueForAll(slots,s=>s.spawned);
        }

        void SpawnLineSlot(int index,Vector3 p,Quaternion q)
        {
            Slot slot=slots[index];
            if(slot.spawned || (p-transform.position).sqrMagnitude>WorldMobStreaming.LoadRadiusSquaredFor(slot.data.name))return;
            try
            {
                slot.instance=Create(slot.data,p,q,transform,!(rhinoCombatInLineup && slot.data.name=="Creature Rhinoceros"));
                if(slot.data.humanoid)
                {
                    int number=0;
                    for(int k=0;k<=index;k++)if(slots[k].data.humanoid)number++;
                    slot.instance.gameObject.name=slot.data.name+" "+number;
                }
                Debug.LogWarning("[Mobs] Spawned "+slot.data.name+" at "+p+" scale="+slot.data.visualScale,this);
                slot.spawned=true;
                slot.failed=false;
            }
            catch(Exception e)
            {
                if(!slot.failed)Debug.LogError("[Mobs] Spawn failed: "+slot.data.name+" "+e,this);
                slot.failed=true;
            }
        }

        float[] LineupLateral()
        {
            var offsets=new float[slots.Length];
            for(int i=1;i<slots.Length;i++)
            {
                var a=slots[i-1].data;var b=slots[i].data;
                // Four-times larger wyvern has a ~16 m wingspan. Reserve wing clearance
                // from the neighboring creature before checking the solid body capsule.
                float gap=a.name=="Wyvern" || b.name=="Wyvern" ? 12f :
                    a.name=="Treant" || b.name=="Treant" ? 6.4f :
                    a.name=="Troglodyte" || b.name=="Troglodyte" ? 5.2f :
                    a.name=="Ursa Major" || b.name=="Ursa Major" ? 5.5f :
                    a.name=="Troll" || b.name=="Troll" ? 4.5f :
                    a.humanoid && b.humanoid ? GolemSpacing : LineupSpacing;
                offsets[i]=offsets[i-1]+Mathf.Max(gap,a.radius+b.radius+1.5f);
            }
            return offsets;
        }

        bool TryPlanLineup(out Vector3[] positions, out Quaternion rotation)
        {
            positions = new Vector3[slots.Length]; rotation = Quaternion.identity;
            Vector3 forward = transform.forward; forward.y = 0f;
            if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
            forward.Normalize();
            // Keep the three smaller golems grouped together; give the big ice
            // creature and wide crab their original extra spacing.
            var lateral=LineupLateral();
            float halfWidth=lateral[slots.Length-1]*.5f;
            // Search only complete straight rows, parallel to world X.
            // Never move individual slots sideways or in depth.
            foreach (float distance in LineupDistances)
            {
                Vector3 direction = forward.z >= 0f ? Vector3.forward : Vector3.back;
                Vector3 center = transform.position + direction*distance;
                bool valid = true;
                for (int i=0;i<slots.Length;i++)
                {
                    Vector3 candidate = center + Vector3.right*(lateral[i]-halfWidth);
                    // Source-skinned ground anchors use the real MapMagic height on the surface.
                    if(JellyfishGroundProbe.TrySurface(candidate,transform.position,out float surfaceY))
                    { positions[i]=new Vector3(candidate.x,surfaceY+.10f,center.z); continue; }
                    if (!TestMonster.TryFloor(candidate,100f,200f,transform,null,out var floor))
                    { valid=false; break; }
                    positions[i] = new Vector3(candidate.x,floor.point.y+.10f,center.z);
                }
                if (!valid) continue;
                rotation=Quaternion.LookRotation(-direction,Vector3.up);
                return true;
            }
            return false;
        }
        bool TryPosition(MobCatalog.Entry e,int index,out Vector3 p,out Quaternion q)
        {
            p=default;q=Quaternion.identity;
            if(e==null||!e.model) return false;
            if (e.simpleAnimations) return TryCrabPosition(e, out p, out q);
            for(int i=0;i<12;i++)
            {
                float angle=index*120f+(i==0?0:((i+1)/2)*(i%2==1?30f:-30f));
                Vector3 dir=Quaternion.Euler(0,angle,0)*transform.forward;dir.y=0;dir.Normalize();
                Vector3 candidate=transform.position+dir*(i<7?5f:7f);
                if(!TestMonster.TryFloor(candidate,1.5f,3f,transform,null,out var floor))continue;
                Vector3 pos=floor.point+Vector3.up*.06f;
                float half=Mathf.Max(0,e.height*.5f-e.radius);Vector3 center=pos+Vector3.up*(e.height*.5f+e.hoverHeight);
                if(Physics.CheckCapsule(center-Vector3.up*half,center+Vector3.up*half,e.radius,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))continue;
                if(!TestMonster.ClearLine(transform.position+Vector3.up,pos+Vector3.up,transform,null))continue;
                Vector3 toward=transform.position-pos;toward.y=0;
                p=pos;q=toward.sqrMagnitude>.001f?Quaternion.LookRotation(toward):Quaternion.identity;return true;
            }
            return false;
        }
        static readonly float[] CrabDistances = { 4f, 2.4f, 5.5f, 1.6f, 7f };
        bool TryCrabPosition(MobCatalog.Entry e, out Vector3 p, out Quaternion q)
        {
            p=default; q=Quaternion.identity;
            Vector3 forward = transform.forward; forward.y=0;
            if (forward.sqrMagnitude < .01f) forward=Vector3.forward;
            forward.Normalize();
            // Try a visible, nearby placement first, then any safe ground nearby.
            for (int pass=0; pass<2; ++pass)
            foreach (float distance in CrabDistances)
            for (int i=0; i<16; ++i)
            {
                float angle = i==0 ? 0f : ((i+1)/2)*(i%2==1?22.5f:-22.5f);
                Vector3 dir=Quaternion.Euler(0,angle,0)*forward;
                Vector3 candidate=transform.position+dir*distance;
                if (!TestMonster.TryFloor(candidate,1.6f,pass==0?2.5f:4.5f,transform,null,out var floor)) continue;
                Vector3 pos=floor.point+Vector3.up*.12f;
                float half=Mathf.Max(0,e.height*.5f-e.radius);
                Vector3 center=pos+Vector3.up*(e.height*.5f+e.hoverHeight);
                if (Physics.CheckCapsule(center-Vector3.up*half,center+Vector3.up*half,e.radius,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) continue;
                if (pass==0 && !TestMonster.ClearLine(transform.position+Vector3.up*.8f,pos+Vector3.up*.8f,transform,null)) continue;
                Vector3 toward=transform.position-pos; toward.y=0;
                p=pos; q=toward.sqrMagnitude>.001f?Quaternion.LookRotation(toward):Quaternion.identity;
                return true;
            }
            return false;
        }
        static int SurfaceSlot(string name)
        {
            if(string.IsNullOrEmpty(name))return -1;
            if(name.Contains("01_-_Default")||name.Contains("01 - Default"))return 0;
            if(name.Contains("02_-_Default")||name.Contains("02 - Default"))return 1;
            string prefix=name.IndexOf("VelociraptorSlot",StringComparison.Ordinal)>=0?"VelociraptorSlot":name.IndexOf("OphanimSlot",StringComparison.Ordinal)>=0?"OphanimSlot":name.IndexOf("SandwormSlot",StringComparison.Ordinal)>=0?"SandwormSlot":"WyvernSlot";
            int at=name.IndexOf(prefix,StringComparison.Ordinal);
            if(at<0 || at+prefix.Length>=name.Length)return -1;
            int result=name[at+prefix.Length]-'0';
            return result>=0 && result<6 ? result : -1;
        }
        // Step101: preserve the old material routing rules exactly. One
        // caller-owned list per mob; no per-renderer sharedMaterials arrays.
        // Only request a native material-array update when a slot changes.
        // The dry-run path also verifies the edit-time prefab is idempotent.
        internal static bool AssignSurfaces101(Renderer r,MobCatalog.Entry e,Transform model,List<Material> mats,bool dryRun=false)
        {
            mats.Clear();
            using(Unlimited.DigTiming.Measure("101.materialRead"))r.GetSharedMaterials(mats);
            bool changed=ResolveSurfacePlan119(r,e,model,model.name,mats,out Material single);
            if(dryRun)return changed;
            if(!changed){Unlimited.DigTiming.Count("101.materialUnchanged",1);return false;}
            using(Unlimited.DigTiming.Measure("101.materialWrite"))
            {
                if(single)r.sharedMaterial=single;
                else r.SetSharedMaterials(mats);
            }
            Unlimited.DigTiming.Count("101.materialWrites",1);
            return true;
        }

        static string RendererName119(Renderer r,Transform model,string rootName)
            => r.transform==model ? rootName : r.name;

        // Same slot rules as Step101; works on a const prefab without changing it.
        static bool ResolveSurfacePlan119(Renderer r,MobCatalog.Entry e,Transform model,
            string rootName,List<Material> mats,out Material single)
        {
            bool changed=false;
            Material singleValue=null;
            using(Unlimited.DigTiming.Measure("101.materialResolve"))
            {
                Material special=null;
                if(e.name=="Troglodyte" && e.surfaceMaterials!=null && e.surfaceMaterials.Length>=2)
                {
                    string n=RendererName119(r,model,rootName).ToLowerInvariant();
                    int slot=n.Contains("tooth")||n.Contains("teeth")||n.Contains("eye")?1:0;
                    special=e.surfaceMaterials[slot];
                }
                if(e.name=="Troll" && e.surfaceMaterials!=null && e.surfaceMaterials.Length>=2)
                {
                    bool sword=RendererName119(r,model,rootName).IndexOf("weapon",StringComparison.OrdinalIgnoreCase)>=0 || RendererName119(r,model,rootName).IndexOf("sword",StringComparison.OrdinalIgnoreCase)>=0;
                    special=e.surfaceMaterials[sword?1:0];
                }
                if(special)
                {
                    if(mats.Count==0)singleValue=special;
                    else for(int i=0;i<mats.Count;i++)ReplaceSlot(i,special);
                }
                else if((e.staticPreview || e.name=="Troglodyte" || e.name=="Troll") && e.material && mats.Count==0)
                    singleValue=e.material;
                else for(int i=0;i<mats.Count;i++)
                {
                    if(e.surfaceMaterials!=null && e.surfaceMaterials.Length>0)
                    {
                        int slot=mats[i] ? SurfaceSlot(mats[i].name) : -1;
                        for(Transform t=r.transform;slot<0 && t;t=t.parent)
                        {
                            slot=SurfaceSlot(t==model ? rootName : t.name);
                            if(t==model)break;
                        }
                        if(slot<0 && (e.name=="Velociraptor" || e.name=="Sandworm")) slot=Mathf.Min(i,e.surfaceMaterials.Length-1);
                        if(slot>=0 && slot<e.surfaceMaterials.Length && e.surfaceMaterials[slot])ReplaceSlot(i,e.surfaceMaterials[slot]);
                    }
                    else if(e.material && !(e.name=="Undead Cat" && mats[i] && mats[i].name.IndexOf("Eye",StringComparison.OrdinalIgnoreCase)>=0))ReplaceSlot(i,e.material);
                }
                if(singleValue)changed=true;
            }
            single=singleValue;
            return changed;

            void ReplaceSlot(int i,Material value)
            {
                if(mats[i]==value)return;
                mats[i]=value;changed=true;
            }
        }

        // Step119.2: one immutable material assignment plan per renderer of the
        // actual prefab selected by Step101, keyed by the normalized catalog entry.
        // Only shared Material asset references are retained, never scene instances
        // or per-instance materials. Async prefab clones keep these same slots.
        sealed class SurfacePlan119
        {
            internal PathNode119[] path;
            internal Type rendererType;
            internal bool changed;
            internal Material single;
            internal Material[] materials;
        }
        sealed class ModelPlan119
        {
            internal GameObject prefab;
            internal string species, rootName;
            internal Material material;
            internal Material[] surfaces;
            internal bool staticPreview;
            internal SurfacePlan119[] plans;
        }
        static readonly Dictionary<MobCatalog.Entry,ModelPlan119> surfacePlans119=new();
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetSurfacePlans119()
        {
            surfacePlans119.Clear();
            foreach(var material in goldenBeetleMaterials.Values)if(material)Destroy(material);
            goldenBeetleMaterials.Clear();
        }
        static readonly Dictionary<(Material,int),Material> goldenBeetleMaterials=new();
        internal static void ApplyVariantTint(GameObject root,int variant)
        {
            foreach(var renderer in root.GetComponentsInChildren<Renderer>(true))
                if(EligibleRenderer119(renderer))ApplyVariantTint(renderer,variant);
        }
        static void ApplyVariantTint(Renderer renderer,int variant)
        {
            var materials=renderer.sharedMaterials;
            for(int i=0;i<materials.Length;i++)
            {
                var source=materials[i];if(!source)continue;
                var key=(source,variant);
                if(!goldenBeetleMaterials.TryGetValue(key,out var tinted) || !tinted)
                {
                    tinted=UnlimitedVariantSurface.Create(source,variant);
                    if(!tinted)continue;
                    goldenBeetleMaterials[key]=tinted;
                }
                materials[i]=tinted;
            }
            renderer.sharedMaterials=materials;
        }

        static bool EligibleRenderer119(Renderer r)=>r is MeshRenderer || r is SkinnedMeshRenderer;

        // Sibling coordinates disambiguate duplicate imported node names.
        // Cache the path from renderer to model root once. The repeated
        // spawn validation is allocation-free and ignores the renamed root.
        struct PathNode119
        {
            internal int index;
            internal string name;
        }
        static PathNode119[] CaptureRendererPath119(Transform t,Transform root)
        {
            var nodes=new List<PathNode119>();
            for(;t && t!=root;t=t.parent)
                nodes.Add(new PathNode119{index=t.GetSiblingIndex(),name=t.name});
            return t==root?nodes.ToArray():null;
        }
        static bool MatchesRendererPath119(Transform t,Transform root,PathNode119[] path)
        {
            for(int i=0;i<path.Length;i++)
            {
                if(!t || t==root || t.GetSiblingIndex()!=path[i].index ||
                    t.name!=path[i].name)return false;
                t=t.parent;
            }
            return t==root;
        }

        static bool SameSurfaces119(Material[] a, Material[] b)
        {
            int n=a?.Length??0;
            if(n!=(b?.Length??0))return false;
            for(int i=0;i<n;i++)if(a[i]!=b[i])return false;
            return true;
        }

        static string MaterialRootName119(MobCatalog.Entry entry,GameObject source)
            => entry.name=="Troglodyte" ? source.name :
                (string.IsNullOrEmpty(entry.animationModelName)?"Visual":entry.animationModelName);

        // The catalog is already loaded here. Spread native reads over frames.
        // A failed or unsupported source keeps the original factory path.
        static IEnumerator PrepareSurfacePlans119(MobCatalog.Entry[] entries)
        {
            surfacePlans119.Clear();
            int ready=0, renderers=0;
            var scratch=new List<Material>(8);
            foreach(var e in entries)
            {
                if(e==null || !e.model)continue;
                GameObject source=MobSurfacePrefabCatalog101.Resolve(e,false);
                if(!source || source.scene.IsValid())continue;
                var rootName=MaterialRootName119(e,source);
                Renderer[] rs;
                try {rs=source.GetComponentsInChildren<Renderer>(true);}
                catch(Exception ex){Debug.LogWarning("[MobSurface119] Source scan failed: "+e.name+" "+ex.Message);continue;}
                var plans=new List<SurfacePlan119>();
                bool valid=true;
                foreach(var r in rs)
                {
                    if(!EligibleRenderer119(r))continue;
                    yield return null;
                    try
                    {
                        using var scope=Unlimited.DigTiming.Measure("119.materialWarmup");
                        scratch.Clear();
                        r.GetSharedMaterials(scratch);
                        bool changed=ResolveSurfacePlan119(r,e,source.transform,rootName,scratch,out var single);
                        var path=CaptureRendererPath119(r.transform,source.transform);
                        if(path==null){valid=false;break;}
                        plans.Add(new SurfacePlan119{
                            path=path,rendererType=r.GetType(),changed=changed,single=single,
                            materials=changed && !single?scratch.ToArray():null
                        });
                        Unlimited.DigTiming.Count("119.materialWarmupRenderers",1);
                    }
                    catch(Exception ex)
                    {
                        valid=false;
                        Debug.LogWarning("[MobSurface119] Warmup failed: "+e.name+" "+ex.Message);
                        break;
                    }
                }
                if(!valid || plans.Count==0)continue;
                surfacePlans119[e]=new ModelPlan119{
                    prefab=source,species=e.name,rootName=rootName,material=e.material,
                    surfaces=e.surfaceMaterials==null?null:(Material[])e.surfaceMaterials.Clone(),
                    staticPreview=e.staticPreview,plans=plans.ToArray()
                };
                ready++;renderers+=plans.Count;
            }
            Debug.Log("[MobSurface119] Prepared "+ready+" species / "+renderers+" renderer plans.");
        }

        // Validate the entire clone before skipping reads. If any renderer
        // differs, use Step101 for the whole mob, so slot routing stays intact.
        static bool TryApplySurfacePlans119(MobCatalog.Entry e,Transform model,Renderer[] rs)
        {
            if(!surfacePlans119.TryGetValue(e,out var cached) ||
                !cached.prefab || cached.prefab!=MobSurfacePrefabCatalog101.Resolve(e,false) ||
                cached.species!=e.name || cached.rootName!=model.name ||
                cached.material!=e.material || cached.staticPreview!=e.staticPreview ||
                !SameSurfaces119(cached.surfaces,e.surfaceMaterials))return false;

            using var scope=Unlimited.DigTiming.Measure("119.materialPlanApply");
            int i=0;
            foreach(var r in rs)
            {
                if(!EligibleRenderer119(r))continue;
                if(i>=cached.plans.Length)return false;
                var plan=cached.plans[i++];
                if(plan.rendererType!=r.GetType() ||
                    !MatchesRendererPath119(r.transform,model,plan.path))return false;
            }
            if(i!=cached.plans.Length)return false;

            i=0;
            foreach(var r in rs)
            {
                if(!EligibleRenderer119(r))continue;
                var plan=cached.plans[i++];
                Unlimited.DigTiming.Count("119.materialReadSkipped",1);
                if(!plan.changed)
                {
                    Unlimited.DigTiming.Count("101.materialUnchanged",1);
                    continue;
                }
                using(Unlimited.DigTiming.Measure("101.materialWrite"))
                {
                    if(plan.single)r.sharedMaterial=plan.single;
                    else r.sharedMaterials=plan.materials;
                }
                Unlimited.DigTiming.Count("101.materialWrites",1);
            }
            Unlimited.DigTiming.Count("119.materialPlanHit",1);
            return true;
        }

        internal static bool ConfigureRenderer101(Renderer r,MobCatalog.Entry e,Transform pivot,bool hierarchy)
        {
            bool changed=false;
            using(Unlimited.DigTiming.Measure("101.renderFlags"))
            {
                if(e.simpleAnimations || e.name=="Troglodyte" || e.name=="Creature Rhinoceros")
                {
                    if(!r.enabled){r.enabled=true;changed=true;}
                    if(r.forceRenderingOff){r.forceRenderingOff=false;changed=true;}
                }
                if(hierarchy && e.name=="Troglodyte")
                    for(var t=r.transform;t && t!=pivot;t=t.parent)
                        if(!t.gameObject.activeSelf)t.gameObject.SetActive(true);
            }
            using(Unlimited.DigTiming.Measure("101.skinFlags"))
            {
                if(r is SkinnedMeshRenderer skin)
                {
                    // Retain the same animation/grounding guarantees. No
                    // animation quality or offscreen-behaviour reduction.
                    if(!skin.updateWhenOffscreen)
                    {
                        skin.updateWhenOffscreen=true;changed=true;
                        Unlimited.DigTiming.Count("101.skinOffscreenWrites",1);
                    }
                    if((e.name=="Troglodyte" || e.name=="Troll")&&skin.quality!=SkinQuality.Bone4)
                    {
                        skin.quality=SkinQuality.Bone4;changed=true;
                        Unlimited.DigTiming.Count("101.skinQualityWrites",1);
                    }
                }
            }
            return changed;
        }
        static bool TroglodyteBounds(Transform pivot,out Bounds bounds)
        {
            bounds=default;
            SkinnedMeshRenderer body=null;
            foreach(var skin in pivot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if(skin.sharedMesh && (!body || skin.sharedMesh.vertexCount>body.sharedMesh.vertexCount))body=skin;
            if(!body)return false;
            var baked=new Mesh();
            try
            {
                body.BakeMesh(baked,false);
                bool found=false;
                foreach(var v in baked.vertices)
                {
                    Vector3 p=body.transform.TransformPoint(v);
                    if(float.IsNaN(p.x)||float.IsNaN(p.y)||float.IsNaN(p.z)||float.IsInfinity(p.x)||float.IsInfinity(p.y)||float.IsInfinity(p.z))continue;
                    if(!found){bounds=new Bounds(p,Vector3.zero);found=true;}else bounds.Encapsulate(p);
                }
                return found && bounds.size.y>0.00001f;
            }
            finally{Destroy(baked);}
        }
        static void NormalizeTroglodyte(Transform pivot,MobCatalog.Entry e)
        {
            // GLB mesh vertices are already in metres. The rig retains its authored
            // centimetre conversion; mesh nodes are outside that scaled hierarchy.
            pivot.localScale=Vector3.one*(3.25f/1.920399f);
        }
        static void PlaceTroglodyte(Transform pivot,float floor)
        {
            if(TroglodyteBounds(pivot,out var bounds))
                pivot.position+=Vector3.up*(floor-bounds.min.y);
        }
        static MobCatalog.Entry HalfSizeJellyfish(MobCatalog.Entry source)
        {
            const float scale=.5f;
            // Shallow copy all source references; no model/animation duplication.
            return new MobCatalog.Entry
            {
                name=source.name,humanoid=source.humanoid,
                simpleAnimations=source.simpleAnimations,staticPreview=source.staticPreview,
                model=source.model,material=source.material,surfaceMaterials=source.surfaceMaterials,
                avatar=source.avatar,controller=source.controller,clips=source.clips,
                crabMotion=source.crabMotion,morphMotion=source.morphMotion,
                attack=source.attack,walk=source.walk,animationRoot=source.animationRoot,
                animationRootOnPivot=source.animationRootOnPivot,directSampling=source.directSampling,
                animationModelName=source.animationModelName,
                hoverHeight=source.hoverHeight*scale,sourceGrounding=source.sourceGrounding,
                sourceGroundSole=source.sourceGroundSole,sourceSoleProbe=source.sourceSoleProbe,
                hoverSoleCurve=source.hoverSoleCurve,hoverClipLength=source.hoverClipLength,
                hoverIdleClip=source.hoverIdleClip,height=source.height*scale,
                radius=source.radius*scale,visualScale=source.visualScale*scale,
                visualOffset=source.visualOffset*scale,attackRange=source.attackRange
            };
        }
        static TestMonster Create(MobCatalog.Entry e,Vector3 p,Quaternion q,Transform player,bool standStill=false,GameObject preparedModel=null)
        {
            using var factory87=Unlimited.DigTiming.Measure("87.factory");
            var root=new GameObject(WorldMobStreaming.IsBloodstone(e) ? "Bloodstone golem" : e.name);root.SetActive(false);
            try
            {
                root.transform.SetPositionAndRotation(p,q);
                var pivot=new GameObject("VisualScale").transform;pivot.SetParent(root.transform,false);
                if(WorldMobStreaming.InsectTier(e.name)==10)
                {
                    // Rotate the artwork clockwise around Y, not the gameplay
                    // root/capsule. The outer parent is never sampled by clips.
                    pivot.localRotation=Quaternion.Euler(0f,90f,0f);
                    var eyeAnimationPivot=new GameObject("EyeAnimationScale").transform;
                    eyeAnimationPivot.SetParent(pivot,false);pivot=eyeAnimationPivot;
                }
                if(WorldMobStreaming.IsCaveSpecies(e))
                {
                    // The outer VisualScale only corrects grounded presentation.
                    // Imported clips can animate the inner pivot freely without
                    // overwriting the sole correction at the end of each frame.
                    var clipPivot=new GameObject("CaveAnimationScale").transform;
                    clipPivot.SetParent(pivot,false);pivot=clipPivot;
                }
                pivot.localScale=Vector3.one*(e.name=="Troglodyte"?1f:e.visualScale);pivot.localPosition=e.visualOffset;
                // Correct the imported raptor pitch outside the animated hierarchy.
                if(e.name=="Velociraptor" || e.name=="Sandworm")pivot.localRotation=Quaternion.Euler(-90f,0f,0f);
                GameObject model;
                using(Unlimited.DigTiming.Measure("87.factoryModel"))
                {
                    if(preparedModel)
                    {
                        // Both old and new parents are inactive; imported Awake
                        // still runs only after the common gameplay root is ready.
                        model=preparedModel;
                        model.transform.SetParent(pivot,false);
                    }
                    else model=Instantiate(MobSurfacePrefabCatalog101.Resolve(e),pivot,false); // inspection only
                }
                if(e.name!="Troglodyte")model.name=string.IsNullOrEmpty(e.animationModelName)?"Visual":e.animationModelName;if(e.name!="Troglodyte"){model.transform.localPosition=Vector3.zero;model.transform.localRotation=Quaternion.identity;model.transform.localScale=Vector3.one;}
                model.SetActive(true);
                if(e.name=="Fire Vortex" || e.name=="Magnetar" || e.name=="Undead Cat" || e.name=="Silver Cat" || e.name=="Moon Wolf" || e.name=="Undead Horse") { var rs=model.GetComponentsInChildren<Renderer>(true); if(rs.Length>0){var bounds=rs[0].bounds; foreach(var r in rs)bounds.Encapsulate(r.bounds); if(bounds.size.y>.0001f)pivot.localScale=Vector3.one*((e.height*(e.name=="Fire Vortex"?1.2f:1f))/bounds.size.y); } }
                if(e.name=="Troglodyte")
                {
                    try {using(Unlimited.DigTiming.Measure("87.factoryProcedural"))NativeMobProceduralCoordinates.Prepare(model);}
                    catch(Exception ex){Debug.LogWarning("[Troglodyte] Procedural coordinates: "+ex.Message);}
                }
                else if(e.name=="Troll" || e.name=="Ursa Major" || e.name=="Ursa Cub")
                    using(Unlimited.DigTiming.Measure("87.factoryProcedural"))NativeMobProceduralCoordinates.Prepare(model);
                #if UNITY_EDITOR
                if(e.name=="Undead Cat" || e.name=="Undead Horse" || e.name=="Silver Cat")
                {
                    var paths=(e.clips ?? Array.Empty<AnimationClip>()).Where(c=>c).SelectMany(UnityEditor.AnimationUtility.GetCurveBindings).Where(b=>b.type==typeof(Transform)).Select(b=>b.path).Where(pth=>!string.IsNullOrEmpty(pth)).Distinct().ToArray();
                    if(paths.Length>0)
                    {
                        var best=model.GetComponentsInChildren<Transform>(true).OrderByDescending(t=>paths.Count(pth=>t.Find(pth)!=null)).First();
                        e.animationRootOnPivot=false;
                        e.animationRoot=UnityEditor.AnimationUtility.CalculateTransformPath(best,model.transform);
                    }
                }
#endif
                Transform anchor=e.animationRootOnPivot?pivot:(string.IsNullOrEmpty(e.animationRoot)?model.transform:model.transform.Find(e.animationRoot));
                if(!anchor)throw new InvalidOperationException("[Mobs] Animation root missing: "+e.animationRoot);
                foreach(var a in model.GetComponentsInChildren<Animation>(true)){a.enabled=false;Destroy(a);}
                foreach(var c in model.GetComponentsInChildren<Collider>(true)){c.enabled=false;Destroy(c);}
                var animator=anchor.GetComponent<Animator>();if(!animator)animator=anchor.gameObject.AddComponent<Animator>();
                foreach(var a in model.GetComponentsInChildren<Animator>(true))if(a!=animator){a.enabled=false;Destroy(a);}
                animator.avatar=e.avatar;animator.runtimeAnimatorController=e.controller;animator.applyRootMotion=false;animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;animator.enabled=!e.simpleAnimations&&!e.staticPreview && !(preparedModel && !e.humanoid && e.directSampling);
                if(!e.material&&!e.simpleAnimations&&e.name!="Troglodyte")throw new InvalidOperationException("[Mobs] Material missing: "+e.name);
                using(Unlimited.DigTiming.Measure("87.factorySurfaces"))
                {
                    Renderer[] renderers;
                    using(Unlimited.DigTiming.Measure("101.rendererCollect"))renderers=model.GetComponentsInChildren<Renderer>(true);
                    // Inspection and uncertain sources retain the original path.
                    bool planned119=preparedModel && TryApplySurfacePlans119(e,model.transform,renderers);
                    List<Material> materialScratch101=planned119?null:new List<Material>(8);
                    if(!planned119)Unlimited.DigTiming.Count("119.materialPlanFallback",1);
                    foreach(var r in renderers)
                    {
                        if(!EligibleRenderer119(r))continue;
                        if(!planned119)AssignSurfaces101(r,e,model.transform,materialScratch101);
                        ConfigureRenderer101(r,e,pivot,true);
                        if(string.Equals(e.name.Replace(" ",""),"ShellBeetle",StringComparison.OrdinalIgnoreCase))ApplyVariantTint(r,1);
                        if(WorldMobStreaming.IsObsidianGolem(e))ApplyVariantTint(r,4);
                    }
                }
                var body=root.AddComponent<CharacterController>();body.height=e.height;body.radius=e.radius;body.center=Vector3.up*(e.height*.5f+e.hoverHeight);body.stepOffset=Mathf.Min(.35f,Mathf.Max(0f,body.height-.02f));body.slopeLimit=55;body.skinWidth=.035f;body.minMoveDistance=0;
                TestMonster mob;
                if(e.humanoid && !WorldMobStreaming.IsCaveSpecies(e)){var golem=root.AddComponent<HumanoidGolemTest>();golem.IsObsidian=WorldMobStreaming.IsObsidianGolem(e);golem.jumpAttack=e.attack;golem.walkClip=e.walk;mob=golem;}
                else
                {
                    mob=root.AddComponent<TestMonster>();
                    // Runtime rhinos use the original clips with virtual alias
                    // identities; inspection retains its legacy clone path.
                    using(Unlimited.DigTiming.Measure("1194.factoryAliases"))
                    {
                        mob.rhinoSharedAliases1194=preparedModel && e.name=="Creature Rhinoceros" && !e.staticPreview;
                        mob.clips=e.name=="Creature Rhinoceros" && !e.staticPreview && !mob.rhinoSharedAliases1194
                            ?root.AddComponent<CreatureRhinoAnimationAliases>().Prepare(e.clips)
                            :e.name=="Silver Cat"?root.AddComponent<SilverCatAnimationAliases>().Prepare(e.clips):e.clips;
                    }
                    mob.forceDirectSampling=e.directSampling;mob.simpleAnimations=e.simpleAnimations;mob.crabMotion=e.crabMotion;mob.crabVisual=model.transform;
                }
                mob.crystalCrab=WorldMobStreaming.IsCrab(e);mob.animator=animator;mob.attackRange=e.attackRange;mob.standStill=standStill;mob.staticPreview=e.staticPreview;mob.hoverHeight=e.hoverHeight;mob.hoverSoleCurve=e.hoverSoleCurve;mob.hoverClipLength=e.hoverClipLength;mob.hoverIdleClip=e.hoverIdleClip;mob.sourceGrounding=e.sourceGrounding;mob.sourceGroundSole=e.sourceGroundSole;mob.sourceSoleProbe=e.sourceSoleProbe;
                if(TestMonster.IsJellyfishName(e.name))
                {
                    mob.staticPreview=false;mob.standStill=false;body.enabled=true;
                }
                mob.ConfigureCave(WorldMobStreaming.CavePower(e.name));
                if(e.morphMotion)mob.raptorMorph=new RaptorMorphPlayer(e.morphMotion,model.transform);
                using(Unlimited.DigTiming.Measure("87.factoryActivate"))root.SetActive(true);
                using(Unlimited.DigTiming.Measure("101.factoryNormalize"))
                {
                if(e.name=="Troglodyte")
                {
                    try {NormalizeTroglodyte(pivot,e);}
                    catch(Exception ex)
                    {
                        pivot.localScale=Vector3.one*(3.25f/1.920399f);
                        Debug.LogWarning("[Troglodyte] Pose bounds: "+ex.Message);
                    }
                }
                if(e.name=="Creature Rhinoceros")
                {
                    // A failed bounds probe must never discard the instantiated mob.
                    try
                    {
                        if(TroglodyteBounds(pivot,out var rhinoBounds))
                        {
                            pivot.localScale*=e.height/rhinoBounds.size.y;
                            // Ground placement is exclusively managed by the common
                            // InspectionGroundAnchor after this height normalization.
                        }
                    }
                    catch(Exception ex){Debug.LogWarning("[Creature Rhinoceros] Pose bounds: "+ex.Message);}
                }
                }
                using(Unlimited.DigTiming.Measure("87.factoryInitialize"))mob.Initialize(player);
                if(WorldMobStreaming.IsCaveSpecies(e)){
                    // The visible model and attackable capsule share the gameplay root.
                    body.center=Vector3.up*(body.height*.5f);
                    body.enabled=true;mob.enabled=true;
                    Debug.Log("[CaveMobs] "+mob.DisplayName+" HP="+mob.Health+"/"+mob.MaxHitPoints+
                        " capsule="+body.height+"m; clips="+(e.clips?.Length??0),mob);
                }
                
                using(Unlimited.DigTiming.Measure("101.factoryGround"))
                {
                if(!WorldMobStreaming.IsCaveSpecies(e) && (standStill || e.staticPreview || e.name=="Creature Rhinoceros" || e.name=="Fire Vortex" || e.name=="Magnetar" || e.name=="Troglodyte" || e.name=="Jellyfish" || e.name=="Necromancer"))
                {
                    var ground=root.AddComponent<InspectionGroundAnchor>();
                    if(e.name=="Troglodyte")
                    {
                        try {ground.Setup(pivot,body,player,p.y-.10f,e.hoverHeight);}
                        catch(Exception ex)
                        {
                            // Never destroy a successfully instantiated mob because
                            // a grounding probe failed. Use the measured visible sole.
                            ground.enabled=false;Destroy(ground);
                            Debug.LogWarning("[Troglodyte] Ground anchor: "+ex.Message);
                            try {PlaceTroglodyte(pivot,p.y-.10f);}
                            catch(Exception fallback){Debug.LogWarning("[Troglodyte] Fallback grounding: "+fallback.Message);}
                        }
                    }
                    else ground.Setup(pivot,body,player,p.y-.10f,e.hoverHeight);
                }
                }
                using(Unlimited.DigTiming.Measure("101.factoryEffects"))
                {
                    if(e.name=="Magnetar") MagnetarRings.Attach(pivot,model.transform,e.material);
                    if(e.name=="Fire Vortex") FireVortexSkullRing.Attach(root.transform, model.transform, e.material);
                }
                MobRenderDiagnostics1196.Register(mob);
                return mob;
            }
            catch {root.SetActive(false);Destroy(root);throw;}
        }
    }
}
