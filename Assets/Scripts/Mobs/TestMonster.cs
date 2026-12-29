using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using Unlimited.Items;

namespace Unlimited.Mobs
{
    [DisallowMultipleComponent, RequireComponent(typeof(CharacterController))]
    public class TestMonster : MonoBehaviour
    {
        public Animator animator;
        public AnimationClip[] clips;
        // Streamed rhinos preserve their logical alias names without cloning
        // each imported AnimationClip for each individual monster.
        internal bool rhinoSharedAliases1194;
        string currentRhinoAlias1194;
        Dictionary<string,string> resolvedRhinoAliases1194;
        public bool forceDirectSampling;
        public bool simpleAnimations;
        public bool crystalCrab;
        public const int CrabMaxHealth=HumanoidGolemTest.MaxHealth*2;
        public const int CrabDamage=HumanoidGolemTest.Damage*2;
        private int insectTier;
        private float cavePower;
        private bool CaveCreature=>cavePower>0f;
        private bool FoxSoul=>CaveCreature && cavePower<2f;
        private bool CaveTroll=>CaveCreature && !FoxSoul;
        private bool provoked;
        private bool insectCamouflageSpecies;
        private bool IsMantis=>insectTier==5;
        // Beetles include the Armored Rhino beetle, not the separate
        // Creature Rhinoceros; jellyfish, crabs and eyes are excluded.
        public static bool RecognizesBeetleArmor(string name)
        {
            string n=(name??"").Replace(" ","").ToLowerInvariant();
            return n.Contains("beetle") || n.Contains("mantis") || n=="armoredrhino";
        }
        private CaveMobPoseGrounding cavePose;
        private CaveMobFire caveFire;
        private Vector3 caveAnimationRootPosition;
        private bool caveAnimationRootRecorded;
        private bool caveBurning, caveBurnDeath;
        private float nextSkyProbe, burnUntil, nextBurnDamage;
        private const float SunlightRecheck=.20f, ResidualBurnSeconds=2f;
        private const float FireTickSeconds=1f, FireMaxHpFraction=.125f;
        // Slow every fox movement/animation timer by 1.5 relative to the
        // previous x2 version. AttackRate also drives hit time and cooldown.
        private const float FoxTempo=2f/1.5f;
        private const float FoxDamageFactor=.5f*1.5f;
        private float CaveSpeed=>FoxSoul?FoxTempo:1f;
        internal void ConfigureCave(float power)
        {
            cavePower=power;
            if(power<=0f)return;
            standStill=false;staticPreview=false;simpleAnimations=false;
            if(animator){caveAnimationRootPosition=animator.transform.localPosition;caveAnimationRootRecorded=true;}
        }
        float AnimationRate(State s)
        {
            if(s==State.Attack)return AttackRate;
            if(!CaveCreature)return 1f;
            return CaveSpeed*((s==State.Walk || s==State.Run)?CrabMovementFactor*cavePower:1f);
        }
        private bool treant;
        private bool StrongCreature=>treant || crystalCrab || TierCreature || CaveCreature;
        public string DisplayName=>CaveCreature?(cavePower<2f?"Fox Soul":"Cave Troll"):gameObject.name;
        const float CrabMovementFactor=.7f/1.5f;
        internal static bool IsJellyfishName(string name)=>
            !string.IsNullOrEmpty(name) && name.IndexOf("jellyfish",StringComparison.OrdinalIgnoreCase)>=0;
        internal bool IsJellyfish=>IsJellyfishName(gameObject.name);
        private bool TierCreature=>insectTier>0;
        private bool IsEye=>insectTier==10;
        // Staff aura affects horizontal locomotion ONLY. Animation playback,
        // turn speed, attack contact/cooldown and gravity use normal game time.
        public static float OphanimMoveRate(int tier,ItemId heldItem)=>
            tier==10 && heldItem==ItemId.OphanimStaff ? .2f : 1f;
        // High-tier damage remains multiplied; do not also compress their
        // entire attack/laser cycle so several hits look like a single strike.
        private float AttackRate=>CaveCreature?cavePower*CaveSpeed:TierCreature && insectTier<5?insectTier:1f;
        // Reduce raw damage only for non-starter, non-cave tiers (both melee
        // and eye projectiles). Health, speed and attack cadence are unchanged.
        public const float OphanimAttackRange=20f;
        public static int TierContactDamage(int tier)
        {
            int previous=Mathf.RoundToInt((CrabDamage*tier/2)/3f);
            return tier==10?Mathf.RoundToInt(previous*2f/1.5f):previous;
        }
        private int ContactDamage=>treant?Mathf.RoundToInt(CrabDamage*WorldMobStreaming.CavePower("FoxFurZombie")*FoxDamageFactor/1.5f):CaveCreature?Mathf.RoundToInt(CrabDamage*cavePower*(FoxSoul ? FoxDamageFactor : 1f)):crystalCrab?CrabDamage:TierContactDamage(insectTier);
        public int MaxHitPoints => this is HumanoidGolemTest golem?golem.VariantMaxHealth:treant?Mathf.RoundToInt(CrabMaxHealth*WorldMobStreaming.CavePower("FoxFurZombie")/1.5f):CaveCreature?Mathf.RoundToInt(CrabMaxHealth*cavePower):crystalCrab?CrabMaxHealth:TierCreature?CrabMaxHealth*insectTier:5;
        public bool standStill;
        public bool staticPreview;
        public float hoverHeight;
        public bool sourceGrounding;
        public float sourceGroundSole;
        public TextAsset sourceSoleProbe;
        public float[] hoverSoleCurve;
        public float hoverClipLength;
        public string hoverIdleClip = "idle";
        public TextAsset crabMotion;
        internal RaptorMorphPlayer raptorMorph;
        public Transform crabVisual;
        private CrystalCrabMotionPlayer crabPlayer;
        private bool troglodyteMotion;
        private Transform groundPivot, groundTarget;
        private CharacterController groundCapsule;
        private float soleFromPivot;
        // Precise world-space skinned soles; no renderer BakeMesh or bounds for Treant.
        private TreantSoleProbe sourceProbe;
        private float nextSourceGroundCheck;
        private float sourceFloorRelative;
        private bool sourceFloorKnown;
        private const float GroundClearance = .005f;
        private MonsterClipPlayer clipPlayer;
        public float walkSpeed = 1.25f, runSpeed = 2.9f, crawlSpeed = 0.325f;
        public float backSpeed = 0.55f, strafeSpeed = 0.6f;
        public float aggroRange = 28f, attackRange = 3.8f, runDistance = 6f;
        public float corpseLifetime = 10f;
        public float turnSpeed = 360f;
        public int Health { get; protected set; } = 5;
        public event Action<TestMonster> AttackConnected; // Intentionally no health or damage calls.
        protected void RaiseAttackConnected() { AttackConnected?.Invoke(this); }
        private Transform target;
        private CharacterController body;
        private readonly Dictionary<string, AnimationClip> library = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
        private string current;
        private AnimationClip currentClip;
        private readonly Dictionary<string,AnimationClip> resolvedClips=new Dictionary<string,AnimationClip>(StringComparer.OrdinalIgnoreCase);
        private bool missingAllClipsReported;
        private readonly HashSet<string> passiveFallbacks=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private float until, began, duration, nextAttack, nextVariant, vertical;
        // Ranged attacks use a windup independent of chase and hit states.
        private float eyeFireAt=-1f, eyeAttackEnd;
        private float jellyWanderUntil;
        private bool jellyWanderMoving;
        private Vector3 jellyWanderDirection;
        private int attackIndex, walkIndex, runIndex, idleIndex, deathIndex;
        private bool engaged, attackSent, woundedPending, ragePending, dying, stoodUp, sidestep;
        private enum State { Idle, Walk, Run, Attack, Hit, Rage, Strafe, Back, Turn, Crawl, Stand, Death }
        private State state;
        private readonly StableMobSteering steering=new StableMobSteering();
        private readonly MobCombatRange combatRange=new MobCombatRange();
        private Func<Vector3,bool> steeringProbe;
        private bool runningGait, backing;
        internal bool IsIdlePose => state==State.Idle;
        static readonly string[] Walks = {"walk", "walk2", "walk3", "walk4", "walk5"};
        static readonly string[] Runs = {"run", "run2", "run3"};
        static readonly string[] Hits = {"gethit1", "gethit2", "gethit3", "gethit1", "gethit2"};

        protected virtual void Awake()
        {
            using var awake1194=Unlimited.DigTiming.Measure("1194.mobAwake");
            body = GetComponent<CharacterController>();
            treant=WorldMobStreaming.IsTreant(gameObject.name);
            insectTier=WorldMobStreaming.InsectTier(gameObject.name);
            insectCamouflageSpecies=RecognizesBeetleArmor(gameObject.name);
            // Old serialized inspection entries must never make a live jellyfish invulnerable.
            if(IsJellyfish)
            {
                insectTier=2;staticPreview=false;standStill=false;
                // A staff hit at the edge of its 30m reach can also
                // provoke a jellyfish. Streaming still caps it at 30m.
                aggroRange=Mathf.Max(aggroRange,PlayerCombat.StaffRange);
                if(crabMotion) simpleAnimations=true;
                if(body)body.enabled=true;
            }
            if(IsEye)
            {
                // Stale inspection flags must not suppress a live eye's AI.
                // The factory passes standStill=true only for a deliberate
                // inspection specimen; never change that setting here.
                staticPreview=false;
                if(body)body.enabled=true;
            }
            if(cavePower<=0f)cavePower=WorldMobStreaming.CavePower(gameObject.name);
            if(CaveCreature){
                staticPreview=false;standStill=false;simpleAnimations=false;body.enabled=true;
                if(animator && !caveAnimationRootRecorded)
                {caveAnimationRootPosition=animator.transform.localPosition;caveAnimationRootRecorded=true;}
            }
            if(StrongCreature)
            {
                Health=MaxHitPoints;
                float factor=treant?1f:CrabMovementFactor*(CaveCreature?cavePower*CaveSpeed:TierCreature?insectTier:1);
                walkSpeed*=factor;
                runSpeed*=factor;
                crawlSpeed*=factor;
                backSpeed*=factor;
                strafeSpeed*=factor;
                if(CaveCreature) { attackRange=1.9f*.7f*cavePower; aggroRange*=cavePower; turnSpeed*=cavePower*CaveSpeed; }
                else if(TierCreature)
                {
                    attackRange=1.9f*.7f*insectTier;
                    turnSpeed*=insectTier;
                }
            }
            if(IsEye) { attackRange=OphanimAttackRange;aggroRange=OphanimAttackRange; }
            if(staticPreview)return;
            if(rhinoSharedAliases1194)
            {
                using var aliases1194=Unlimited.DigTiming.Measure("1194.rhinoAliasBind");
                CreatureRhinoAnimationAliases.ForEachAlias1194(clips,(name,clip)=>library[name]=clip);
                Unlimited.DigTiming.Count("1194.rhinoSharedAliases",library.Count);
            }
            else foreach (var clip in clips ?? Array.Empty<AnimationClip>()) if (clip)
            {
                library[clip.name] = clip;
                int split=Mathf.Max(clip.name.LastIndexOf('|'),clip.name.LastIndexOf(':'));
                if(split>=0 && split+1<clip.name.Length) {
                    string shortName=clip.name.Substring(split+1);
                    if(!library.ContainsKey(shortName))library[shortName]=clip;
                }
            }
            if(library.Count==0 && animator && animator.runtimeAnimatorController)
                foreach(var clip in animator.runtimeAnimatorController.animationClips)
                    if(clip)library[clip.name]=clip;
            if(CaveCreature || gameObject.name=="Troglodyte" || gameObject.name=="Troll" || gameObject.name=="Fire Vortex" || gameObject.name=="Magnetar" || gameObject.name=="Undead Cat" || gameObject.name=="Moon Wolf" || gameObject.name=="Undead Horse") ConfigureNewCreatureClips();
            troglodyteMotion=gameObject.name=="Troglodyte" && crabMotion;
            if (simpleAnimations || troglodyteMotion)
            {
                if (animator) animator.enabled = false;
                try {using(Unlimited.DigTiming.Measure("1194.nativeMotionBind")) crabPlayer = new CrystalCrabMotionPlayer(crabMotion, crabVisual); }
                catch (Exception e) { Debug.LogError("[CreatureMotion] Animation setup failed; spawning model anyway. " + e.Message, this); }
            }
            else if (animator) {using(Unlimited.DigTiming.Measure("1194.clipPlayerSetup")) clipPlayer = new MonsterClipPlayer(animator, forceDirectSampling);}
            else Debug.LogError("[Monster] Animator missing on runtime mob. Validate mob catalog.", this);
            deathIndex = UnityEngine.Random.Range(1, raptorMorph != null ? 3 : 4);
            idleIndex = UnityEngine.Random.Range(0, 3);
            using(Unlimited.DigTiming.Measure("1194.firstPose")) Play(State.Idle, simpleAnimations ? SimpleIdleName : standStill ? "idle1" : "idle" + (idleIndex % 3 + 1));
        }

        public virtual void Initialize(Transform player)
        {
            target = player;
            var pc = target.GetComponent<CharacterController>();
            // Controllers now collide with one another and with the player.
            if (pc && pc.enabled && body.enabled) Physics.IgnoreCollision(body, pc, false);
            Transform pivot = simpleAnimations && crabVisual ? crabVisual.parent : transform.Find("VisualScale");
            CalibrateVisualGrounding(pivot, body, target);
        }

        // One CPU skin bake at spawn after the initial idle pose has been sampled.
        // The actual posed mesh, not its bind-pose origin, defines the height of the soles.
        protected void CalibrateVisualGrounding(Transform pivot, CharacterController capsule, Transform player)
        {
            if (!pivot || !capsule) return;
            groundPivot = pivot; groundCapsule = capsule; groundTarget = player;
            if(CaveCreature)
            {
                cavePose?.Dispose();
                cavePose=new CaveMobPoseGrounding(pivot);
                AlignVisualToGround();
                return;
            }
            groundSkins=pivot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            groundMeshes=pivot.GetComponentsInChildren<MeshFilter>(true);
            // Calibrate after the first animation sample in LateUpdate.
            contactCalibrated=false;
        }
        private SkinnedMeshRenderer[] groundSkins;
        private MeshFilter[] groundMeshes;
        private Mesh contactMesh;
        // Ground contact calibration is synchronous on the Unity main thread.
        // No per-mob retained large vertex/cell buffers after the initial pose.
        private static readonly List<Vector3> contactVertices=new List<Vector3>();
        private static readonly Dictionary<Vector2Int,Vector3> contactCells=new Dictionary<Vector2Int,Vector3>();
        private bool contactCalibrated;
        // Step119.10: do not relax the original renderer's forced skinning
        // for special per-pose ground/contact consumers or uncalibrated mobs.
        internal bool CanSleepOriginalSkin11910=>!CaveCreature && !IsJellyfish &&
            !staticPreview && !standStill && !sourceGrounding &&
            !GetComponent<InspectionGroundAnchor>();
        internal bool SkinSleepReady11910=>this is HumanoidGolemTest golem?
            golem.GolemSkinReady11910:contactCalibrated;
        private void CollectContact(Mesh mesh, Transform tr)
        {
            using var profile1195=Unlimited.DigTiming.Measure("1195.contactVertices");
            contactVertices.Clear(); mesh.GetVertices(contactVertices);
            Unlimited.DigTiming.Count("1195.contactVertexCount",contactVertices.Count);
            // Same world points and footprint cells, without native Transform
            // property calls for every vertex in the skinned mesh.
            Matrix4x4 matrix=tr.localToWorldMatrix;
            Vector3 root=transform.position;
            float cellSize=Mathf.Max(.5f,groundCapsule.radius*.25f);
            foreach(var v in contactVertices)
            {
                Vector3 w=matrix.MultiplyPoint3x4(v);
                var key=new Vector2Int(Mathf.FloorToInt((w.x-root.x)/cellSize),Mathf.FloorToInt((w.z-root.z)/cellSize));
                if(!contactCells.TryGetValue(key,out var old)||w.y<old.y)contactCells[key]=w;
            }
        }
        float wyvernGroundBaseY, wyvernSoleAtCalibration;
        bool IsWyvernHover => gameObject.name=="Wyvern" && hoverHeight>0f &&
            hoverSoleCurve!=null && hoverSoleCurve.Length>=2 && hoverClipLength>0f && crabPlayer!=null;
        float WyvernSoleNow()=>SampleHoverCurve(hoverSoleCurve,crabPlayer.CurrentTime,hoverClipLength)*Mathf.Abs(groundPivot.lossyScale.y);
        protected void AlignVisualToGround()
        {
            if(!groundPivot||!groundCapsule||!groundCapsule.enabled||Health<=0)return;
            if(CaveCreature && cavePose!=null)
            {
                if(animator && caveAnimationRootRecorded)
                {
                    // Direct SampleAnimation may still animate the sample
                    // root horizontally despite applyRootMotion=false.
                    var p=animator.transform.localPosition;
                    p.x=caveAnimationRootPosition.x;p.z=caveAnimationRootPosition.z;
                    animator.transform.localPosition=p;
                }
                float feetY=groundCapsule.transform.TransformPoint(groundCapsule.center).y-groundCapsule.height*.5f;
                using(Unlimited.DigTiming.Measure("1195.cavePoseGround"))cavePose.Align(feetY);
                return;
            }
            if(contactCalibrated && IsWyvernHover)
            {
                var local=groundPivot.localPosition;
                local.y=wyvernGroundBaseY+wyvernSoleAtCalibration-WyvernSoleNow();
                groundPivot.localPosition=local;
                return;
            }
            if(contactCalibrated || standStill)return;
            if(!CaveCreature && hoverHeight<=0 && state!=State.Idle)return;
            if(GetComponent<InspectionGroundAnchor>())return;
            using var profile1195=Unlimited.DigTiming.Measure("1195.contactAlign");
            Unlimited.DigTiming.Count("1195.contactCalibrations",1);
            if(!contactMesh)contactMesh=new Mesh();
            contactCells.Clear();
            foreach(var skin in groundSkins)
            {
                if(!skin||!skin.enabled||!skin.sharedMesh || (CaveCreature && IsWeaponRenderer(skin.transform)))continue;
                try
                {
                    using(Unlimited.DigTiming.Measure("1195.contactBake"))
                    {
                        contactMesh.Clear();skin.BakeMesh(contactMesh,false);
                    }
                    Unlimited.DigTiming.Count("1195.contactBakes",1);
                    CollectContact(contactMesh,skin.transform);
                }
                catch(System.Exception ex) when(CaveCreature) {
                    Vector3 w=skin.bounds.center;w.y=skin.bounds.min.y;
                    contactCells[new Vector2Int(0,contactCells.Count)]=w;
                    Debug.LogWarning("[CaveMobs] Pose bake fallback: "+ex.Message,this);
                }
            }
            foreach(var mf in groundMeshes)
                if(mf&&mf.sharedMesh&&mf.sharedMesh.isReadable && !(CaveCreature && IsWeaponRenderer(mf.transform)))CollectContact(mf.sharedMesh,mf.transform);
            float shift=float.NegativeInfinity;
            float lowest=float.PositiveInfinity;
            foreach(var w in contactCells.Values) lowest=Mathf.Min(lowest,w.y);
            if(CaveCreature)shift=transform.position.y+GroundClearance-lowest;
            else
            {
                using var floor1195=Unlimited.DigTiming.Measure("1195.contactFloor");
                Unlimited.DigTiming.Count("1195.contactFloorProbes",contactCells.Count);
                float rootY=transform.position.y;
                float radius=groundCapsule.radius*2f;
                foreach(var w in contactCells.Values)
                {
                    // Keep all footprint samples, including the uphill foot.
                    var probe=new Vector3(w.x,rootY,w.z);
                    if(TryFloor(probe,Mathf.Max(3f,radius),Mathf.Max(6f,radius),groundTarget,transform,out var floor))
                        shift=Mathf.Max(shift,floor.point.y+hoverHeight+GroundClearance-w.y);
                }
            }
            if(float.IsInfinity(shift)||float.IsNaN(shift))
                shift=transform.position.y+hoverHeight+GroundClearance-lowest;
            if(!float.IsInfinity(shift)&&!float.IsNaN(shift))
            {
                groundPivot.position+=Vector3.up*shift;
                // The crab's animated feet cover a wide uneven footprint.
                // Visually aligning its mesh must never shift the physical
                // capsule into (or above) the ground. Physics owns the feet.
                if(!crystalCrab && !TierCreature && !CaveCreature && gameObject.name!="Wyvern")groundCapsule.center+=Vector3.up*shift;
            }
            if(IsWyvernHover)
            {
                wyvernGroundBaseY=groundPivot.localPosition.y;
                wyvernSoleAtCalibration=WyvernSoleNow();
            }
            contactCalibrated=true;
            Destroy(contactMesh); contactMesh=null; contactCells.Clear(); contactVertices.Clear();
        }

        static bool IsWeaponRenderer(Transform t)
        {
            for(;t;t=t.parent)
                if(t.name.IndexOf("weapon",StringComparison.OrdinalIgnoreCase)>=0 ||
                   t.name.IndexOf("sword",StringComparison.OrdinalIgnoreCase)>=0)return true;
            return false;
        }
        // 47 samples of the lowest vertex of all 12,214 original skinned vertices
        // over the source pulse (46 intervals, 30 Hz). No texture or geometry bake.
        private static readonly float[] JellyfishSoleCurve =
        {
            -0.2125790f, -0.2125790f, -0.2135060f, -0.2159031f, -0.2197271f, -0.2246855f, -0.2307354f, -0.2368971f,
            -0.2425818f, -0.2475159f, -0.2514694f, -0.2539631f, -0.2553251f, -0.2555789f, -0.2548659f, -0.2535461f,
            -0.2524634f, -0.2515315f, -0.2508565f, -0.2504823f, -0.2501306f, -0.2500095f, -0.2499424f, -0.2496072f,
            -0.2491926f, -0.2486125f, -0.2477161f, -0.2465620f, -0.2450940f, -0.2433848f, -0.2414450f, -0.2392922f,
            -0.2369453f, -0.2344515f, -0.2318997f, -0.2292865f, -0.2265314f, -0.2240001f, -0.2215141f, -0.2193249f,
            -0.2173176f, -0.2160276f, -0.2149955f, -0.2140464f, -0.2132197f, -0.2127228f, -0.2125790f
        };
        private static float SampleHoverCurve(float[] curve,float time,float duration)
        {
            float frame=Mathf.Clamp(time/duration*(curve.Length-1),0f,curve.Length-1);
            int i=Mathf.Min(Mathf.FloorToInt(frame),curve.Length-2);
            return Mathf.Lerp(curve[i],curve[i+1],frame-i);
        }
        private static float JellyfishSole(float time)
        {
            float frame = Mathf.Clamp(time * 30f, 0f, JellyfishSoleCurve.Length - 1);
            int i = Mathf.Min(Mathf.FloorToInt(frame), JellyfishSoleCurve.Length - 2);
            return Mathf.Lerp(JellyfishSoleCurve[i], JellyfishSoleCurve[i+1], frame-i);
        }

        // Legacy creatures use five discrete health stages; accumulate fractional hits.
        private float fractionalDamage;
        private CombatKnockback knockback;

        internal void ReceiveKnockback(Vector3 attackerPosition)
        {
            if(staticPreview || Health<=0)return;
            // A pulse-animated jellyfish is not a rigid body. Its damage,
            // HP and loot still use the same combat path, but do not apply
            // the physical shove that could put it across a terrain seam.
            if(IsJellyfish){knockback.Clear();return;}
            knockback.Push(transform,attackerPosition);
        }

        // The impulse temporarily owns motion so chase AI cannot immediately
        // cancel it with an opposite movement in the same frame.
        protected bool AdvanceKnockback(CharacterController controller)
        {
            return knockback.Step(controller,Time.deltaTime);
        }
        public virtual void Hit(float multiplier=1f)
        {
            if(staticPreview)return;
            if (Health <= 0) return;
            fractionalDamage+=Mathf.Clamp(multiplier,0f,Unlimited.Items.ItemCatalog.MantisCombatMultiplier)*(StrongCreature?HumanoidGolemTest.PlayerStrikeDamage:1);
            if(fractionalDamage<.99999f)return;
            int damage=Mathf.Min(Health,Mathf.FloorToInt(fractionalDamage+.00001f));
            fractionalDamage=Mathf.Max(0f,fractionalDamage-damage);
            ApplyDamage(damage);
        }
        public virtual void HitMagic(int damage)
        {
            if(staticPreview || Health<=0 || damage<=0)return;
            ApplyDamage(Mathf.Min(Health,damage));
        }
        void ApplyDamage(int damage,bool fireDamage=false)
        {
            if(Health<=0 || damage<=0)return;
            // Recheck exposure before any fatal melee/magic hit. This also
            // covers hits that happen BEFORE our next scheduled Update.
            if(CaveCreature && !fireDamage)RefreshCaveFire(true);
            int previousHealth=Health;
            if((CaveTroll || insectCamouflageSpecies || IsJellyfish) && damage>0 && !fireDamage)provoked=true;
            Health=Mathf.Max(0,Health-damage);
            if(Health==0)MobLodRuntime1198.WakeOnDeath11910(this);
            if(Health==0 && (IsJellyfish || IsEye || IsMantis || insectCamouflageSpecies))
            {
                FinishSpecialCreatureDeath();
                return;
            }
            if(previousHealth>0 && Health==0 && CaveCreature)
                caveBurnDeath=caveBurning || fireDamage;
            // Exactly once on the living-to-dead transition, regardless of
            // which attack or environmental damage caused the death.
            if(previousHealth>0 && Health==0 && treant)
            {
                InventoryRuntime.DropMobLoot(ItemId.Log,transform.position+Vector3.right*.25f);
                InventoryRuntime.DropMobLoot(ItemId.Log,transform.position-Vector3.right*.25f);
                InventoryRuntime.DropMobLoot(ItemId.IronIngot,transform.position);
            }
            if(previousHealth>0 && Health==0 && FoxSoul)
                InventoryRuntime.DropFoxLoot(transform.position);
            if(previousHealth>0 && Health==0 && CaveTroll && !caveBurnDeath)
            {
                InventoryRuntime.DropMobLoot(ItemId.IronSword,transform.position,Mathf.Max(1,ItemCatalog.MaxDurability(ItemId.IronSword)/4));
                if(UnityEngine.Random.value<.5f)InventoryRuntime.DropMobLoot(ItemId.IronIngot,transform.position);
            }
            Debug.Log($"[Monster] HP={Health}/{MaxHitPoints}");
            // Environmental damage never provokes a neutral troll and
            // never interrupts its current attack or walking animation.
            if(fireDamage && Health>0)return;
            if(Health==0 && TierCreature)
            {
                // Jellyfish, Ophanim, beetles and mantis commit their own loot in
                // FinishSpecialCreatureDeath; do not duplicate those drops.
                InventoryRuntime.DropMobLoot(ItemId.BeetleShell,transform.position);
            }
            if (simpleAnimations)
            {
                if (Health == 0)
                {
                    body.enabled = false;
                    if(crystalCrab)Unlimited.Items.InventoryRuntime.DropCrabLoot(transform.position);
                    string death = "death" + deathIndex;
                    if(crabPlayer!=null && !crabPlayer.HasMotion(death))
                        death=crabPlayer.FindDeathMotion();
                    if (crabPlayer != null && !string.IsNullOrEmpty(death) && crabPlayer.HasMotion(death))
                    {
                        Play(State.Death, death, true);
                        Destroy(gameObject, duration + Mathf.Max(0f, corpseLifetime));
                    }
                    else if(TierCreature)BeginDeathFall();
                    else Destroy(gameObject);
                }
                return;
            }
            if (Health == 0) { dying = true; body.enabled = false; }
            if (!CaveCreature && previousHealth>3 && Health<=3) ragePending = true;
            if (!CaveCreature && previousHealth>1 && Health<=1) woundedPending = true;
            Play(State.Hit, Hits[Mathf.Clamp(4 - Health,0,Hits.Length-1)], true);
        }

        // Ophanim, jellyfish, beetles and mantis all disappear on the lethal
        // frame. Commit their independent world pickups exactly once.
        private bool specialDeath;
        void FinishSpecialCreatureDeath()
        {
            if(specialDeath)return;
            specialDeath=true;
            state=State.Death;dying=false;attackSent=true;engaged=false;
            knockback.Clear();
            if(body)body.enabled=false;
            Destroy(gameObject); // schedule even if a presentation step fails

            Vector3 feet=transform.position;
            try
            {
                if(TryFloor(feet,.45f,6f,target,transform,out var floor))
                    feet.y=floor.point.y;
            }
            catch(Exception ex)
            {
                Debug.LogWarning("[MobDeath] Floor probe failed: "+ex.Message,this);
            }

            if(IsEye)CommitSpecialLoot(ItemId.OphanimEssence,feet);
            else if(IsJellyfish)CommitSpecialLoot(ItemId.JellySlice,feet);
            else
            {
                CommitSpecialLoot(ItemId.BeetleShell,feet);
                if(IsMantis)CommitSpecialLoot(ItemId.MantisBlade,feet);
            }
            Debug.Log($"[MobDeath] {DisplayName}: HP=0; immediate removal.",this);
            // No corpse/animation/fall. World pickup records are independent.
            gameObject.SetActive(false);
        }

        void CommitSpecialLoot(ItemId item,Vector3 feet)
        {
            try { InventoryRuntime.DropMobLoot(item,feet); }
            catch(Exception ex)
            {
                Debug.LogError("[MobDeath] Loot commit failed for "+DisplayName+" / "+item+": "+ex,this);
            }
        }

        Transform deathPivot;
        Quaternion deathStartRotation,deathEndRotation;
        Vector3 deathStartPosition,deathEndPosition;
        float deathFallStart;
        bool deathFall;
        void BeginDeathFall()
        {
            // The source beetle GLBs contain only idle, walk and attack. Freeze
            // their last skeletal pose, then turn the entire body over once.
            state=State.Death;
            deathPivot=crabVisual?crabVisual.parent:transform.Find("VisualScale");
            if(!deathPivot){Destroy(gameObject,Mathf.Max(0f,corpseLifetime));return;}
            deathFall=true;deathFallStart=Time.time;
            deathStartRotation=deathPivot.rotation;deathStartPosition=deathPivot.position;
            deathEndRotation=deathStartRotation*Quaternion.AngleAxis(92f,Vector3.forward);
            float floorY=transform.position.y;
            if(TryFloor(transform.position,2f,5f,target,transform,out var floor))floorY=floor.point.y;
            deathPivot.rotation=deathEndRotation;
            float lowest=float.PositiveInfinity;
            var baked=new Mesh();
            var vertices=new List<Vector3>();
            foreach(var skin in deathPivot.GetComponentsInChildren<SkinnedMeshRenderer>()){
                if(!skin || !skin.enabled || !skin.sharedMesh || MobLodRuntime1198.IsProxy(skin))continue;
                try {
                    baked.Clear();skin.BakeMesh(baked,false);baked.GetVertices(vertices);
                    foreach(var v in vertices)lowest=Mathf.Min(lowest,skin.transform.TransformPoint(v).y);
                } catch {lowest=Mathf.Min(lowest,skin.bounds.min.y);}
            }
            Destroy(baked);
            foreach(var filter in deathPivot.GetComponentsInChildren<MeshFilter>()){
                var r=filter.GetComponent<MeshRenderer>();if(r && r.enabled && !MobLodRuntime1198.IsProxy(r))lowest=Mathf.Min(lowest,r.bounds.min.y);
            }
            if(float.IsInfinity(lowest)||float.IsNaN(lowest))lowest=deathPivot.position.y;
            deathEndPosition=deathStartPosition+Vector3.up*(floorY+.025f-lowest);
            deathPivot.rotation=deathStartRotation;
            Destroy(gameObject,.7f+Mathf.Max(0f,corpseLifetime));
        }
        void UpdateDeathFall()
        {
            if(!deathPivot)return;
            float t=Mathf.SmoothStep(0f,1f,Mathf.Clamp01((Time.time-deathFallStart)/.7f));
            deathPivot.SetPositionAndRotation(Vector3.Lerp(deathStartPosition,deathEndPosition,t),
                Quaternion.Slerp(deathStartRotation,deathEndRotation,t));
        }

        void ConfigureNewCreatureClips()
        {
            void Alias(string dst,string src)
            { if(!library.ContainsKey(dst) && library.TryGetValue(src,out var c))library[dst]=c; }
            if(gameObject.name=="Moon Wolf") { Alias("idle1","idle_loop"); Alias("walk","walk_loop"); Alias("run","run_loop"); Alias("attack1","bite"); }
            if(gameObject.name=="Undead Cat") { Alias("idle1","Idle"); if(!library.ContainsKey("idle1")) { foreach(var c in clips ?? Array.Empty<AnimationClip>()) if(c && c.length>0){library["idle1"]=c;break;} } Alias("idle2","idle1"); Alias("idle3","idle1"); }
            if(gameObject.name=="Undead Horse") { Alias("idle1","idle_loop"); Alias("walk","walk_loop"); Alias("run","canter_loop"); }
            if(gameObject.name=="Magnetar") { Alias("idle1","Hover"); Alias("idle1","Idle"); Alias("idle2","idle1"); Alias("idle3","idle1"); }
            if(gameObject.name=="Fire Vortex") { Alias("idle1","Scene"); Alias("idle2","idle1"); Alias("idle3","idle1"); }
            Alias("idle1","Standby");Alias("idle2","Attack_standby");Alias("idle3","idle1");
            Alias("gethit1","Beaten");Alias("rage1","Roar0");Alias("rage2","Roar");
            Alias("strafeleft","Shift_left");Alias("straferight","Shift_right");
            Alias("standup","Recover");Alias("crawl","Prowl");Alias("walk3","Prowl");
            for(int i=2;i<=3;i++){Alias("idle"+i,"idle1");Alias("run"+i,"run");Alias("gethit"+i,"gethit1");Alias("death"+i,"death1");}
            for(int i=2;i<=5;i++)Alias("walk"+i,"walk");
            for(int i=2;i<=7;i++)Alias("attack"+i,"attack1");
            Alias("rage1","idle1");Alias("rage2","rage1");Alias("strafeleft","walk");Alias("straferight","walk");Alias("walkback","walk");Alias("turn180","idle1");Alias("standup","idle1");Alias("crawl","walk");
        }
        AnimationClip ResolveClip(State next,string requested,out string alias1194)
        {
            alias1194=null;
            if(library.TryGetValue(requested,out var exact) && exact && exact.length>0)
            {if(rhinoSharedAliases1194)alias1194=requested;return exact;}
            string key=next+":"+requested;
            if(resolvedClips.TryGetValue(key,out var cached))
            {
                if(rhinoSharedAliases1194 && resolvedRhinoAliases1194!=null)
                    resolvedRhinoAliases1194.TryGetValue(key,out alias1194);
                return cached;
            }
            string[] candidates;
            switch(next) {
                case State.Attack: candidates=new[]{"attack","bite","swip","slash","strike","punch","shoot","charge"};break;
                case State.Hit: candidates=new[]{"gethit","hit","hurt","damage","beaten","stagger","flinch"};break;
                case State.Death: candidates=new[]{"death","die","dead","dying"};break;
                case State.Walk: candidates=new[]{"walk","locomotion","run","move"};break;
                case State.Run: candidates=new[]{"run","canter","gallop","walk","move"};break;
                case State.Strafe: candidates=new[]{requested,"strafe","shift","walk","move"};break;
                case State.Back: candidates=new[]{"walkback","back","walk","move"};break;
                case State.Turn: candidates=new[]{"turn","walk","idle"};break;
                case State.Rage: candidates=new[]{"rage","roar","taunt","idle"};break;
                case State.Crawl: candidates=new[]{"crawl","prowl","walk","move"};break;
                case State.Stand: candidates=new[]{"standup","recover","idle"};break;
                default: candidates=new[]{"idle","standby","stand","hover","breath"};break;
            }
            AnimationClip found=null;
            foreach(var prefix in candidates) {
                foreach(var pair in library) {
                    if(!pair.Value || pair.Value.length<=0)continue;
                    string n=pair.Key.Replace("_","").Replace(" ","").Replace("-","").ToLowerInvariant();
                    string token=prefix.Replace("_","").Replace(" ","").Replace("-","").ToLowerInvariant();
                    if(!n.StartsWith(token,StringComparison.Ordinal) &&
                       !n.EndsWith(token,StringComparison.Ordinal) && !(CaveCreature && n.Contains(token)))continue;
                    if(next==State.Attack && (n.Contains("standby")||n.Contains("idle")))continue;
                    found=pair.Value;if(rhinoSharedAliases1194)alias1194=pair.Key;break;
                }
                if(found)break;
            }
            // Never invent a clip. Models with no attack/hit/death clip keep
            // a valid passive pose while the original gameplay state advances.
            if(!found) {
                passiveFallbacks.Add(key);
                foreach(string idle in new[]{"idle1","idle","idle_loop","Standby","Hover","Scene"})
                    if(library.TryGetValue(idle,out var clip) && clip && clip.length>0){found=clip;if(rhinoSharedAliases1194)alias1194=idle;break;}
            }
            if(!found)
                foreach(var pair in library)if(pair.Value && pair.Value.length>0){found=pair.Value;if(rhinoSharedAliases1194)alias1194=pair.Key;break;}
            resolvedClips[key]=found;
            if(rhinoSharedAliases1194)
            {
                if(resolvedRhinoAliases1194==null)resolvedRhinoAliases1194=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                resolvedRhinoAliases1194[key]=alias1194;
            }
            return found;
        }
        void Play(State next, string name, bool restart = false)
        {
            AnimationClip resolved=null;
            string alias1194=null;
            if(!simpleAnimations && !troglodyteMotion)
                resolved=ResolveClip(next,gameObject.name=="Fire Vortex"?"idle1":name,out alias1194);
            // Equivalent missing variants often share the same real clip. Do
            // not restart it every frame when the AI alternates requested names.
            if(!restart && current!=null && state==next &&
                (simpleAnimations||troglodyteMotion?current==name:currentClip==resolved &&
                    (!rhinoSharedAliases1194 || string.Equals(currentRhinoAlias1194,alias1194,StringComparison.OrdinalIgnoreCase))))return;
            if(gameObject.name=="Troglodyte" || gameObject.name=="Troll")GetComponent<InspectionGroundAnchor>()?.RestoreIdlePose();
            state = next; current = name; began = Time.time;
            if (simpleAnimations)
            {
                if((TierCreature || treant) && next==State.Run && crabPlayer!=null && !crabPlayer.HasMotion(name) && crabPlayer.HasMotion("walk"))name="walk";
                bool hasMotion=crabPlayer!=null && crabPlayer.HasMotion(name);
                if(TierCreature && !hasMotion)
                {
                    // Hovering models may ship only with an idle loop. Preserve it
                    // when moving; the attack still has a distinct contact timer.
                    crabPlayer?.Play(SimpleIdleName,true);
                    duration=next==State.Attack?2.1f:1f;
                }
                else duration=crabPlayer!=null?crabPlayer.Play(name,next!=State.Attack && next!=State.Death):(next==State.Attack?2.1f:1f);
                if(next==State.Attack)duration/=AttackRate;
                until = began + duration;
                if (next == State.Attack) attackSent = false;
                return;
            }
            if(troglodyteMotion)
            {
                // Keep the normal combat state machine, but sample exact native
                // joint channels just as the standard GLB mobs do.
                string native;
                switch(next)
                {
                    case State.Idle: native="idle1";break;
                    case State.Walk: case State.Strafe: case State.Back: case State.Crawl: native="walk";break;
                    case State.Run: native="run";break;
                    case State.Attack: native="attack1";break;
                    case State.Hit: native="gethit1";break;
                    case State.Death: native="death1";break;
                    default: native="idle1";break;
                }
                duration=crabPlayer!=null?crabPlayer.Play(native,next==State.Idle||next==State.Walk||next==State.Run||next==State.Strafe||next==State.Back||next==State.Crawl):.7f;
                until=began+duration;
                if(next==State.Attack)attackSent=false;
                return;
            }
            currentClip=resolved;currentRhinoAlias1194=alias1194;
            bool passive=passiveFallbacks.Contains(next+":"+(gameObject.name=="Fire Vortex"?"idle1":name));
            duration = resolved && !(passive && (next==State.Attack||next==State.Hit||next==State.Death))
                ? Mathf.Max(0.08f, resolved.length) : 0.7f;
            duration/=AnimationRate(next);
            until = began + duration;
            if (resolved && clipPlayer != null)
                clipPlayer.Play(resolved, next == State.Idle || next == State.Walk || next == State.Run || next == State.Strafe || next == State.Back);
            else if(!resolved && !missingAllClipsReported) {
                missingAllClipsReported=true;
                Debug.LogWarning("[Monster] No usable animation clips on "+gameObject.name,this);
            }
            if (next == State.Attack) attackSent = false;
        }

        // Only ordinary, fully calibrated surface mobs opt in. Special
        // foot solvers can also move the physical capsule; those remain at
        // full rate in this step. Golems keep their independent humanoid path.
        private bool cadenceEligible1197,cadenceOutside1197,visualRadiusChecked1197;
        private float visualRadius1197,nextVisualPose1197;
        private static uint nextCadencePhase1197;
        private uint cadencePhase1197;
        internal float VisualRadius1197=>visualRadius1197;
        internal void ConfigureVisualCadence1197()
        {
            // Unity 6.6 rejects GetInstanceID(). This is just a scheduling
            // bucket, not an object ID: distribute new mobs over 17 phases.
            cadencePhase1197=nextCadencePhase1197;
            nextCadencePhase1197=(nextCadencePhase1197+1u)%17u;
            cadenceEligible1197=!(this is HumanoidGolemTest) && !CaveCreature &&
                !standStill && !staticPreview && !IsEye && !IsJellyfish && !IsWyvernHover &&
                !sourceGrounding && !GetComponent<InspectionGroundAnchor>() &&
                (crabPlayer!=null || clipPlayer!=null || raptorMorph!=null);
        }

        void AddVisualRadius1197(Renderer r,Vector3 origin,ref float radius,ref bool found)
        {
            if(!r || !r.enabled || !r.gameObject.activeInHierarchy)return;
            Bounds b=MobLodRuntime1198.GameplayBounds11910(r);
            float farthest=(b.center-origin).magnitude+b.extents.magnitude;
            if(float.IsNaN(farthest)||float.IsInfinity(farthest)||farthest<=0f)return;
            found=true;
            radius=Mathf.Max(radius,farthest);
        }

        bool MeasureVisualRadius1197()
        {
            // Do this once AFTER the original contact calibration, not once
            // per frame or per mesh vertex. Extra margin covers animated
            // extremities, movement near the edge and camera motion.
            using var timing=Unlimited.DigTiming.Measure("1197.measureVisualBounds");
            if(groundSkins==null || groundMeshes==null)return false;
            Vector3 origin=transform.position;
            float radius=0f;bool found=false;
            foreach(var skin in groundSkins)AddVisualRadius1197(skin,origin,ref radius,ref found);
            foreach(var mf in groundMeshes)
                if(mf)AddVisualRadius1197(mf.GetComponent<MeshRenderer>(),origin,ref radius,ref found);
            if(!found)return false;
            if(body)radius=Mathf.Max(radius,Mathf.Max(body.height,body.radius*2f));
            visualRadius1197=radius*1.25f+1.5f;
            return true;
        }

        bool ShouldApplyVisualPose1197()
        {
            if(!MobVisualCadence1197.Enabled || !cadenceEligible1197 || !contactCalibrated ||
               Health<=0 || dying || !body || !body.enabled || !target ||
               !(state==State.Idle || state==State.Walk || state==State.Run ||
                 state==State.Back || state==State.Strafe))
            {
                cadenceOutside1197=false;
                Unlimited.DigTiming.Count("1197.fullProtected",1);
                return true;
            }
            Unlimited.DigTiming.Count("1197.eligible",1);
            if(!visualRadiusChecked1197)
            {
                visualRadiusChecked1197=true;
                MeasureVisualRadius1197();
            }
            if(visualRadius1197<=0f)
            {
                cadenceOutside1197=false;
                Unlimited.DigTiming.Count("1197.fullNoBounds",1);
                return true;
            }
            if(!MobVisualCadence1197.SafelyOutside(transform.position,visualRadius1197,target))
            {
                cadenceOutside1197=false;
                Unlimited.DigTiming.Count("1197.fullVisibleOrNear",1);
                return true;
            }
            Unlimited.DigTiming.Count("1197.outside",1);
            float now=Time.unscaledTime;
            if(!cadenceOutside1197)
            {
                cadenceOutside1197=true;
                // Spread the first due sample over the next 100-200ms,
                // avoiding a single burst when the camera turns rapidly.
                uint phase=cadencePhase1197;
                nextVisualPose1197=now+MobVisualCadence1197.Interval*(.5f+.5f*phase/16f);
            }
            if(now>=nextVisualPose1197)
            {
                nextVisualPose1197=now+MobVisualCadence1197.Interval;
                Unlimited.DigTiming.Count("1197.coarseSample",1);
                return true;
            }
            Unlimited.DigTiming.Count("1197.skippedPose",1);
            MobVisualCadence1197.MarkSkipped(this);
            return false;
        }

        internal void WakeVisualPose1197()
        {
            if(!cadenceOutside1197 || !cadenceEligible1197 || !isActiveAndEnabled ||
               Health<=0 || dying || specialDeath || deathFall)return;
            // Logical time was ALREADY advanced at normal cadence in
            // LateUpdate. Evaluate current pose with zero dt: never double-tick
            // the animation timer or restart/skip an attack.
            using var timing=Unlimited.DigTiming.Measure("1197.wakeVisualPose");
            cadenceOutside1197=false;
            if(simpleAnimations)
            {
                crabPlayer?.Tick(0f,true);
                raptorMorph?.Sample(current,Time.time-began,state!=State.Attack && state!=State.Death);
            }
            else clipPlayer?.Tick(0f,true);
            Unlimited.DigTiming.Count("1197.lateWake",1);
        }

        protected virtual void LateUpdate()
        {
            using var profile1195=Unlimited.DigTiming.Measure("1195.mobLate");
            if(specialDeath)return;
            if(Unlimited.WorldStartupGate.Loading){AlignVisualToGround();return;}
            if(deathFall){UpdateDeathFall();return;}
            bool applyPose1197=ShouldApplyVisualPose1197();
            if(gameObject.name=="Troglodyte" || gameObject.name=="Troll")GetComponent<InspectionGroundAnchor>()?.RestoreIdlePose();
            if (simpleAnimations)
            {
                float animDt=Time.deltaTime;
                if((crystalCrab || TierCreature) && (state==State.Walk || state==State.Run))
                    animDt*=CrabMovementFactor*(TierCreature?insectTier:1);
                if(state==State.Attack)animDt*=AttackRate;
                if(crabPlayer!=null)
                    using(Unlimited.DigTiming.Measure("1195.nativePose"))crabPlayer.Tick(animDt,applyPose1197);
                if(raptorMorph!=null && applyPose1197)
                    using(Unlimited.DigTiming.Measure("1195.morphPose"))raptorMorph.Sample(current, Time.time-began, state!=State.Attack && state!=State.Death);
            }
            else if(troglodyteMotion)
            {
                if(crabPlayer!=null)
                    using(Unlimited.DigTiming.Measure("1195.nativePose"))crabPlayer.Tick(Time.deltaTime);
            }
            else if(clipPlayer!=null)
                using(Unlimited.DigTiming.Measure("1195.clipPose"))clipPlayer.Tick(Time.deltaTime*AnimationRate(state),applyPose1197);
            AlignVisualToGround();
        }
        protected virtual void OnDestroy() { clipPlayer?.Dispose(); cavePose?.Dispose(); if(contactMesh)Destroy(contactMesh); }

        Vector3 CaveFeet => body.transform.TransformPoint(body.center)-Vector3.up*(body.height*.5f);
        void RefreshCaveFire(bool force=false)
        {
            if(!CaveCreature || Health<=0 || !body || !body.enabled || Unlimited.WorldStartupGate.Loading)return;
            float now=Time.time;
            if(force || now>=nextSkyProbe)
            {
                nextSkyProbe=now+SunlightRecheck;
                var exposure=CaveMobEnvironment.At(CaveFeet,body.height);
                if(exposure==CaveMobEnvironment.Exposure.OpenSky)
                {
                    burnUntil=now+ResidualBurnSeconds;
                    if(!caveBurning)
                    {
                        caveBurning=true;
                        nextBurnDamage=now+FireTickSeconds;
                        if(!caveFire)caveFire=gameObject.AddComponent<CaveMobFire>();
                        caveFire.SetBurning(true,body);
                    }
                }
            }
            if(caveBurning && now>=burnUntil)
            {
                caveBurning=false;
                if(caveFire)caveFire.SetBurning(false,body);
            }
        }

        void TickCaveFire()
        {
            RefreshCaveFire();
            if(caveBurning && Time.time>=nextBurnDamage)
            {
                nextBurnDamage=Time.time+FireTickSeconds;
                int damage=Mathf.Max(1,Mathf.CeilToInt(MaxHitPoints*FireMaxHpFraction));
                ApplyDamage(Mathf.Min(Health,damage),true);
            }
        }

        // Do not depend on an AI walking decision or a nearby floor ray.
        // Falling is continuous even during knockback, idle, attacks, or
        // when an entrance section is replaced by the streamer.
        void AdvanceCaveGravity()
        {
            if(!body || !body.enabled)return;
            if(body.isGrounded && vertical<0f)vertical=-2f;
            vertical=Mathf.Max(-22f,vertical-20f*Time.deltaTime);
            if((body.Move(Vector3.up*vertical*Time.deltaTime)&CollisionFlags.Below)!=0)vertical=-2f;
        }

        private string SimpleIdleName => hoverHeight>0f && !string.IsNullOrEmpty(hoverIdleClip) ? hoverIdleClip : "idle";

        protected virtual void Update()
        {
            if(staticPreview || Unlimited.WorldStartupGate.Loading)return;
            if(specialDeath)return;
            if(CaveCreature && Health>0)
            {
                AdvanceCaveGravity();
                TickCaveFire();
            }
            // Handle both species before the shared melee state machine.
            // The eye can fire while it is being knocked back by a staff hit.
            if(IsJellyfish && Health>0){UpdateNeutralJellyfish();return;}
            if(IsEye && Health>0)
            {
                bool pushed=body && body.enabled && AdvanceKnockback(body);
                if(pushed){steering.Reset();combatRange.Reset();backing=false;}
                UpdateOphanim(pushed);return;
            }
            if(Health>0 && AdvanceKnockback(body))
            {
                steering.Reset();combatRange.Reset();backing=false;
                return;
            }
            if(Health>0 && insectCamouflageSpecies && target && body && body.enabled && !standStill)
            {
                Vector3 separation=target.position-transform.position;
                float verticalSeparation=Mathf.Abs(separation.y);separation.y=0;
                // An attacked insect defends itself until the player leaves
                // its normal aggro radius. Re-equipping a set mid-swing
                // immediately cancels unprovoked pursuit and damage.
                if(provoked && (separation.sqrMagnitude>(aggroRange+.65f)*(aggroRange+.65f) || verticalSeparation>8.35f))
                    provoked=false;
                if(!provoked && InventoryRuntime.HasFullBeetleArmor)
                {
                    engaged=false;attackSent=true;runningGait=false;backing=false;
                    steering.Reset();combatRange.Reset();
                    if(simpleAnimations)Play(State.Idle,SimpleIdleName);
                    else Idle(Time.time);
                    Move(Vector3.zero,0f);return;
                }
            }
            if (simpleAnimations)
            {
                if (standStill || (hoverHeight > 0f && !TierCreature))
                {
                    if (Health > 0 && body.enabled) { Play(State.Idle, SimpleIdleName);  }
                }
                else UpdateSimple();
                return;
            }
            if (state == State.Death) return;
            float now = Time.time;
            if (dying)
            {
                if (now >= until) { Play(State.Death, "death" + deathIndex); Destroy(gameObject, duration + (caveBurnDeath ? .5f : Mathf.Max(0f, corpseLifetime))); }
                return;
            }
            if (!target || !body.enabled) return;
            if (standStill)
            {
                // Keep hit/death reactions, but never run the chase/attack state machine.
                if (state != State.Hit || now >= until) Play(State.Idle, "idle1");
                return;
            }
            // Neutral troll never initiates combat. Both melee and magical
            // damage call ApplyDamage and permanently provoke this instance.
            if(CaveTroll && !provoked)
            {
                engaged=false;steering.Reset();combatRange.Reset();
                Idle(now);Move(Vector3.zero,0f);return;
            }
            Vector3 delta = target.position - transform.position;
            float height = Mathf.Abs(delta.y); delta.y = 0;
            float distance = delta.magnitude;
            Vector3 dir = distance > 0.01f ? delta / distance : transform.forward;
            bool near = distance <= attackRange && height < 1.6f;
            if (state == State.Attack)
            {
                steering.Reset();
                Face(dir);
                if (!attackSent && now >= began + duration * 0.45f)
                {
                    attackSent = true;
                    if (near && ClearLine(transform.position + Vector3.up, target.position + Vector3.up, target, transform))
                    {
                        var combat=target.GetComponent<PlayerCombat>();
                        if(combat) { if(StrongCreature)combat.TakeDamage(ContactDamage,transform.position);else combat.ReceiveKnockback(transform.position); }
                        RaiseAttackConnected();
                    }
                }
                if (now < until) { Move(Vector3.zero, 0); return; }
                nextAttack = now + .35f/AttackRate;
            }
            if (state == State.Hit && now < until) { Move(Vector3.zero, 0); return; }
            if (state == State.Rage || state == State.Turn || state == State.Stand)
            {
                if (state == State.Turn) Face(dir);
                if (now < until) { Move(Vector3.zero, 0); return; }
            }
            if (state == State.Crawl)
            {
                if (now < until) { Face(dir); Move(distance > attackRange ? dir : Vector3.zero, crawlSpeed); return; }
                Play(State.Stand, "standup"); stoodUp = true; return;
            }
            if (woundedPending && !stoodUp)
            {
                woundedPending = false;
                Play(State.Crawl, "crawl"); return;
            }
            if (ragePending)
            {
                ragePending = false; Play(State.Rage, "rage2"); return;
            }
            if (distance > aggroRange+(engaged ? .65f : 0f) || height > (engaged?8.35f:8f))
            {
                steering.Reset();combatRange.Reset();runningGait=false;backing=false;
                engaged = false; Idle(now); Move(Vector3.zero, 0); return;
            }
            if (!engaged)
            {
                engaged = true; if(!CaveCreature){Play(State.Rage, "rage1", true); return;}
            }
            // Do not restart turn180 when local avoidance points away from
            // the player. Chase facing follows the committed steering vector.
            bool exitRange=distance<=attackRange+.45f && height<1.85f;
            bool lineClear=exitRange && ClearLine(transform.position+Vector3.up,target.position+Vector3.up,target,transform);
            // Stay in the actual attack radius; do not backpedal/strafe or
            // hold at the wider hysteresis range when the player is pushed.
            if (near && lineClear)
            {
                steering.Reset();
                Face(dir);
                if (now >= nextAttack)
                {
                    Play(State.Attack, "attack" + (attackIndex++ % 7 + 1), true); return;
                }
                Play(State.Idle,"idle1");
                Move(Vector3.zero,0);
                return;
            }
            backing=false;
            bool run=runningGait=MobGait.Run(runningGait,distance,runDistance);
            Vector3 step=ChooseDirection(dir);
            if(step.sqrMagnitude<.01f)
            {
                // No valid path: keep the current facing, do not spin in place.
                Play(State.Idle,"idle1");Move(Vector3.zero,0f);return;
            }
            if (run && state != State.Run) { Play(State.Run, Runs[runIndex++ % Runs.Length]); nextVariant = now + 5f/CaveSpeed; }
            else if (!run && state != State.Walk) { Play(State.Walk, Walks[walkIndex++ % Walks.Length]); nextVariant = now + 5f/CaveSpeed; }
            else if (now >= nextVariant)
            {
                Play(run ? State.Run : State.Walk, run ? Runs[runIndex++ % Runs.Length] : Walks[walkIndex++ % Walks.Length]); nextVariant = now + 5f/CaveSpeed;
            }
            Face(step);
            Move(step,run?runSpeed:walkSpeed,true);
        }

        void UpdateNeutralJellyfish()
        {
            if(!body || !body.enabled)return;
            if(provoked && target && !standStill)
            {
                Vector3 separation=target.position-transform.position;
                float height=Mathf.Abs(separation.y);separation.y=0f;
                // Only actual applied damage provokes this instance.
                // Return to passive roaming after the attacker leaves reach.
                float max=aggroRange+.65f;
                if(separation.sqrMagnitude<=max*max && height<=8.35f)
                {
                    if(state==State.Hit && Time.time<until)
                    {Move(Vector3.zero,0f);return;}
                    // Existing combat routine: checks reach and line of sight;
                    // tier damage, attack cadence and loot remain unchanged.
                    UpdateSimple();
                    return;
                }
            }
            if(provoked || engaged || state==State.Attack)
            {
                provoked=false;engaged=false;attackSent=true;
                steering.Reset();combatRange.Reset();runningGait=false;backing=false;
                jellyWanderUntil=0f;jellyWanderMoving=false;
                if(simpleAnimations)Play(State.Idle,SimpleIdleName);
                else Play(State.Idle,"idle1");
            }
            UpdatePassiveJellyfish();
        }

        void UpdatePassiveJellyfish()
        {
            if(!body || !body.enabled)return;
            // Before provocation (or after disengagement), simply roam.
            // The neutral wrapper is the only way to enter combat.
            engaged=false;provoked=false;attackSent=true;runningGait=false;backing=false;
            float now=Time.time;
            if(state==State.Hit && now<until){Move(Vector3.zero,0f);return;}
            if(standStill)
            {
                if(simpleAnimations)Play(State.Idle,SimpleIdleName);
                else Idle(now);
                return;
            }
            if(now>=jellyWanderUntil)
            {
                jellyWanderMoving=!jellyWanderMoving;
                jellyWanderUntil=now+UnityEngine.Random.Range(2f,5f);
                if(jellyWanderMoving)
                {
                    float angle=UnityEngine.Random.Range(0f,360f);
                    jellyWanderDirection=Quaternion.Euler(0f,angle,0f)*Vector3.forward;
                }
            }
            if(jellyWanderMoving && CanStep(jellyWanderDirection))
            {
                Play(State.Walk,"walk");Face(jellyWanderDirection);
                Move(jellyWanderDirection,walkSpeed);return;
            }
            if(simpleAnimations)Play(State.Idle,SimpleIdleName);
            else Idle(now);
            Move(Vector3.zero,0f);
        }

        static bool OphanimLineClear(Vector3 from,Vector3 to,Transform attacker,Transform victim)
        {
            Vector3 delta=to-from;float length=delta.magnitude;
            if(length<.01f)return true;
            int n=Physics.RaycastNonAlloc(from,delta/length,queryHits,length,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            RaycastHit[] hits=queryHits;
            if(n==hits.Length)
            {
                hits=Physics.RaycastAll(from,delta/length,length,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
                n=hits.Length;
            }
            for(int i=0;i<n;i++)
            {
                var col=hits[i].collider;
                if(Ignore(col,attacker,victim))continue;
                // The magic laser selects the player, not a crowd of mobs.
                // Only solid environment obstructs shot acquisition.
                if(col.GetComponentInParent<TestMonster>())continue;
                return false;
            }
            return true;
        }

        void EyeIdle(float now)
        {
            if(simpleAnimations)Play(State.Idle,SimpleIdleName);
            else Idle(now);
        }

        void UpdateOphanim(bool pushed)
        {
            if(!body || !body.enabled || !target)return;
            float now=Time.time;
            if(standStill)
            {eyeFireAt=-1f;eyeAttackEnd=0f;EyeIdle(now);return;}
            var combat=target.GetComponent<PlayerCombat>();
            var targetBody=target.GetComponent<CharacterController>();
            Vector3 muzzle=body.transform.TransformPoint(body.center);
            Vector3 destination=targetBody?targetBody.transform.TransformPoint(targetBody.center):
                target.position+Vector3.up*.85f;
            Vector3 delta=destination-muzzle;
            bool near=delta.sqrMagnitude<=OphanimAttackRange*OphanimAttackRange;
            bool valid=combat && combat.CanBeHit;
            bool clear=valid && near && OphanimLineClear(muzzle,destination,transform,target);
            Vector3 horizontal=target.position-transform.position;horizontal.y=0f;
            Vector3 dir=horizontal.sqrMagnitude>.0001f?horizontal.normalized:transform.forward;

            // A started windup stays independent of Hit animation and knockback.
            // Only the initial lock and actual launch need sight/range.
            if(eyeFireAt>=0f && now>=eyeFireAt)
            {
                eyeFireAt=-1f;attackSent=true;
                if(clear)
                {
                    MagicProjectile.FireEye(this,combat,muzzle,destination,ContactDamage);
                    RaiseAttackConnected();
                }
            }
            if(now<eyeAttackEnd)
            {
                Face(dir);
                if(!pushed)Move(Vector3.zero,0f);
                return;
            }
            if(clear)
            {
                engaged=true;steering.Reset();combatRange.Reset();runningGait=false;
                Face(dir);
                if(now>=nextAttack)
                {
                    string attack=simpleAnimations?"attack":"attack1";
                    if(simpleAnimations && crabPlayer!=null)
                    {
                        int variant=attackIndex++%3;
                        string alt=variant==0?"attack":"attack"+(variant+1);
                        if(crabPlayer.HasMotion(alt))attack=alt;
                    }
                    else if(!simpleAnimations)attack="attack"+(attackIndex++%7+1);
                    Play(State.Attack,attack,true);
                    float cycle=Mathf.Max(.08f,duration);
                    eyeAttackEnd=now+cycle;
                    eyeFireAt=now+cycle*.45f;
                    nextAttack=eyeAttackEnd+.35f; // same cadence as before
                }
                else EyeIdle(now);
                if(!pushed)Move(Vector3.zero,0f);
                return;
            }
            // Move only to find a clear shot, never to close to melee range.
            if(!valid || !near)
            {
                engaged=false;steering.Reset();combatRange.Reset();runningGait=false;
                EyeIdle(now);if(!pushed)Move(Vector3.zero,0f);return;
            }
            if(pushed)return;
            engaged=true;
            Vector3 step=ChooseDirection(dir);
            if(step.sqrMagnitude>.01f)
            {
                Face(step);
                runningGait=MobGait.Run(runningGait,horizontal.magnitude,runDistance);
                Play(runningGait?State.Run:State.Walk,runningGait?"run":"walk");
                Move(step,runningGait?runSpeed:walkSpeed,true);
            }
            else {EyeIdle(now);Move(Vector3.zero,0f);}
        }

        // Three authored clips: idle, walk, attack. No fake hit/death/rage clips.
        void UpdateSimple()
        {
            if (!target || !body.enabled || Health <= 0) return;
            float now = Time.time;
            Vector3 delta = target.position - transform.position;
            float height = Mathf.Abs(delta.y); delta.y = 0;
            float distance = delta.magnitude;
            Vector3 dir = distance > .01f ? delta / distance : transform.forward;
            float reach=attackRange;
            if(treant){var pc=target.GetComponent<CharacterController>();reach+=body.radius+(pc?pc.radius:.35f);}
            bool near=distance<=reach && height<(treant?3f:1.6f);
            bool exitRange=distance<=reach+.45f && height<(treant?3.3f:1.85f);
            Vector3 strikeOrigin=IsJellyfish?body.transform.TransformPoint(body.center):transform.position+Vector3.up*.7f;
            bool lineClear=exitRange && ClearLine(strikeOrigin,
                target.position+Vector3.up*.85f,target,transform);
            bool clear=near && lineClear;
            if (state == State.Attack)
            {
                steering.Reset();
                Face(dir);
                if (!attackSent && now >= began + duration * .45f)
                {
                    attackSent = true;
                    if (clear)
                    {
                        var combat=target.GetComponent<PlayerCombat>();
                        if(combat)
                        {
                            if(StrongCreature)combat.TakeDamage(ContactDamage,transform.position);
                            else combat.ReceiveKnockback(transform.position);
                        }
                        RaiseAttackConnected();
                    }
                }
                if (now < until) { Move(Vector3.zero, 0f); return; }
                nextAttack = now + (treant?.25f:.35f/AttackRate);
                Play(State.Idle, "idle");
            }
            if(distance>aggroRange+(engaged ? .65f : 0f) || height>(engaged?8.35f:8f))
            {
                engaged=false;steering.Reset();combatRange.Reset();runningGait=false;
                Play(State.Idle,"idle");Move(Vector3.zero,0f);return;
            }
            engaged=true;
            if(clear)
            {
                steering.Reset();
                Face(dir);
                if (clear && now >= nextAttack && (TierCreature || (crabPlayer != null && crabPlayer.HasMotion("attack"))))
                {
                    int variant = attackIndex++ % 3;
                    string attack = variant == 0 ? "attack" : "attack" + (variant+1);
                    Play(State.Attack, crabPlayer!=null && crabPlayer.HasMotion(attack) ? attack : "attack", true);
                }
                else Play(State.Idle, "idle");
                Move(Vector3.zero, 0f); return;
            }
            Vector3 step = ChooseDirection(dir);
            if(step.sqrMagnitude>.01f)Face(step);
            runningGait=MobGait.Run(runningGait,distance,runDistance);
            bool run=treant?runningGait:TierCreature?runningGait:crabPlayer!=null && crabPlayer.HasMotion("run") && (runningGait || !crabPlayer.HasMotion("walk"));
            if (step.sqrMagnitude > .01f) Play(run?State.Run:State.Walk, run?"run":"walk");
            else Play(State.Idle, "idle");
            Move(step,run?runSpeed:walkSpeed,true);
        }

        void Idle(float now)
        {
            if (state != State.Idle || now >= until) Play(State.Idle, "idle" + (idleIndex++ % 3 + 1), true);
        }
        void Face(Vector3 dir)
        {
            if (dir.sqrMagnitude > 0.01f) transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir), turnSpeed * Time.deltaTime);
        }
        Vector3 ChooseDirection(Vector3 dir)
        {
            if(steeringProbe==null)steeringProbe=CanStep;
            return steering.Choose(dir,Time.time,steeringProbe);
        }
        // The crab uses the real collision capsule and a short ground
        // look-ahead instead of the old fixed low ray, which can strike
        // a walkable uphill surface and reject every direction.
        private readonly RaycastHit[] crabObstacles=new RaycastHit[24];
        bool CanCrabStep(Vector3 dir)
        {
            if(!body || !body.enabled || dir.sqrMagnitude<.01f)return false;
            dir.y=0f;dir.Normalize();
            Vector3 feet=transform.TransformPoint(body.center)-Vector3.up*(body.height*.5f);
            float look=Mathf.Max(.45f,body.radius*.85f);
            float maxRise=Mathf.Max(body.stepOffset+.12f,look*Mathf.Tan(body.slopeLimit*Mathf.Deg2Rad)+.08f);
            if(!TryFloor(feet+dir*look,maxRise+.35f,1.5f,target,transform,out var floor))return false;
            if(floor.point.y-feet.y>maxRise || feet.y-floor.point.y>1.25f)return false;

            // Ignore walkable terrain contacts, but not walls, trees or
            // neighbouring mobs. The controller still resolves all collisions.
            float radius=Mathf.Max(.05f,body.radius-body.skinWidth-.05f);
            float half=Mathf.Max(0f,body.height*.5f-body.radius);
            Vector3 c=transform.TransformPoint(body.center)+Vector3.up*Mathf.Min(.20f,body.stepOffset);
            int n=Physics.CapsuleCastNonAlloc(c-Vector3.up*half,c+Vector3.up*half,radius,dir,
                crabObstacles,look,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            if(n==crabObstacles.Length)return false;
            for(int i=0;i<n;i++)
            {
                var h=crabObstacles[i];
                if(Ignore(h.collider,target,transform))continue;
                if(h.normal.y>=Mathf.Cos(body.slopeLimit*Mathf.Deg2Rad))continue;
                // A zero-distance contact from the current supporting ground
                // is not proof that the desired step is blocked.
                if(h.distance<=.005f && (h.collider==floor.collider || h.normal.y>.2f))continue;
                return false;
            }
            return true;
        }
        bool CanStep(Vector3 dir)
        {
            if(TierCreature && hoverHeight>0f)
            {
                Vector3 hoverPosition=transform.position;
                return TryFloor(hoverPosition+dir*.65f,2f,4f,target,transform,out _) &&
                    ClearLine(hoverPosition+Vector3.up*(hoverHeight+.65f),hoverPosition+Vector3.up*(hoverHeight+.65f)+dir*.8f,target,transform);
            }
            if(crystalCrab || TierCreature || CaveCreature)return CanCrabStep(dir);
            Vector3 p = transform.position;
            return TryFloor(p + dir * 0.65f, 0.7f, 1.45f, target, transform, out _) && ClearLine(p + Vector3.up * 0.65f, p + Vector3.up * 0.65f + dir * 0.8f, target, transform);
        }
        void Move(Vector3 dir,float speed,bool chasing=false)
        {
            if (!body.enabled) return;
            if(IsEye)speed*=OphanimMoveRate(insectTier,InventoryRuntime.SelectedItem);
            if(CaveCreature)
            {
                // Gravity has already been integrated exactly once in Update.
                // Only the horizontal part belongs to the walking AI.
                if(dir.sqrMagnitude>.01f && !CanStep(dir))
                {if(chasing)steering.Blocked(Time.time);return;}
                Vector3 caveBefore=transform.position;
                if(dir.sqrMagnitude>.001f && speed>0f)
                    body.Move(dir*speed*Time.deltaTime);
                if(chasing)steering.Observe(dir,transform.position-caveBefore,speed,Time.deltaTime,Time.time);
                return;
            }
            if (body.isGrounded && vertical < 0) vertical = -2f;
            vertical = Mathf.Max(-15f, vertical - 20f * Time.deltaTime);
            if(dir.sqrMagnitude>.01f && !CanStep(dir))
            {
                if(chasing)steering.Blocked(Time.time);
                dir=Vector3.zero;
            }
            // Allow settling onto nearby loaded ground rather than leaving a body suspended.
            Vector3 groundProbe=(crystalCrab || (TierCreature && hoverHeight<=0f))?transform.TransformPoint(body.center)-Vector3.up*(body.height*.5f):transform.position;
            if (!TryFloor(groundProbe, (crystalCrab || TierCreature)?1.45f:.6f, 6f, target, transform, out var floor))
            { if(chasing)steering.Blocked(Time.time);vertical=0;return; }
            if(TierCreature && hoverHeight>0f)
                vertical=Mathf.Clamp((floor.point.y+.10f-transform.position.y)/Mathf.Max(.001f,Time.deltaTime),-5f,5f);
            Vector3 before=transform.position;
            body.Move((dir * speed+Vector3.up*vertical)*Time.deltaTime);
            if(chasing)steering.Observe(dir,transform.position-before,speed,Time.deltaTime,Time.time);
        }
        static bool Ignore(Collider c, Transform a, Transform b)
        {
            return !c || (a && (c.transform == a || c.transform.IsChildOf(a))) || (b && (c.transform == b || c.transform.IsChildOf(b)));
        }
        static readonly RaycastHit[] queryHits = new RaycastHit[32];
        public static bool TryFloor(Vector3 p, float above, float below, Transform a, Transform b, out RaycastHit best)
        {
            best = default; float nearest = float.PositiveInfinity;
            int n = Physics.RaycastNonAlloc(p + Vector3.up * above, Vector3.down, queryHits, above + below, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (n == queryHits.Length) return false; // Conservative if query is saturated.
            for (int i = 0; i < n; i++)
            {
                var hit = queryHits[i];
                if (Ignore(hit.collider, a, b) || hit.distance >= nearest || hit.normal.y < 0.55f) continue;
                if (hit.collider.GetComponentInParent<TestMonster>() || hit.collider.GetComponentInParent<Unlimited.Vegetation.TreeDamagePreview>()) continue;
                nearest = hit.distance; best = hit;
            }
            return best.collider != null;
        }
        public static bool ClearLine(Vector3 from, Vector3 to, Transform a, Transform b)
        {
            Vector3 d = to - from; float len = d.magnitude;
            if (len < 0.01f) return true;
            int n = Physics.RaycastNonAlloc(from, d / len, queryHits, len, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (n == queryHits.Length) return false;
            for (int i = 0; i < n; i++) if (!Ignore(queryHits[i].collider, a, b)) return false;
            return true;
        }
    }

    // Original glTF animation channels sampled directly on the imported rig joints.
    // Native binary TextAsset; no Animator, avatar, controller or editor-generated clip needed.
    internal sealed class CrystalCrabMotionPlayer
    {
        struct Channel
        {
            public Transform target;
            public byte kind;
            public bool step;
            public float[] times, values;
            public int Size => kind == 1 ? 4 : 3;
            public void Apply(float time)
            {
                if (!target) return;
                int hi = Array.BinarySearch(times, time);
                int lo;
                float t;
                if (hi >= 0) { lo = hi; t = 0; }
                else
                {
                    hi = ~hi;
                    if (hi == 0) { lo = hi = 0; t = 0; }
                    else if (hi >= times.Length) { lo = hi = times.Length - 1; t = 0; }
                    else { lo = hi - 1; t = (time-times[lo])/(times[hi]-times[lo]); }
                }
                if (step) { hi=lo; t=0; }
                int a = lo * Size, b = hi * Size;
                if (kind == 1)
                {
                    // glTFast mirrors X for Unity. Quaternion equivalent: (x,-y,-z,w).
                    var q0 = new Quaternion(values[a], -values[a+1], -values[a+2], values[a+3]);
                    var q1 = new Quaternion(values[b], -values[b+1], -values[b+2], values[b+3]);
                    target.localRotation = Quaternion.Slerp(q0, q1, t);
                }
                else
                {
                    var v0 = new Vector3(values[a], values[a+1], values[a+2]);
                    var v1 = new Vector3(values[b], values[b+1], values[b+2]);
                    Vector3 v = Vector3.LerpUnclamped(v0, v1, t);
                    if (kind == 0) { v.x = -v.x; target.localPosition = v; }
                    else target.localScale = v;
                }
            }
        }
        sealed class Motion
        {
            public Channel[] channels;
            public float length;
        }
        readonly Dictionary<string, Motion> motions = new Dictionary<string, Motion>(StringComparer.OrdinalIgnoreCase);
        Motion active;
        float time;
        bool loop;
        public float CurrentTime => time;

        // Step119.4: the binary contains only immutable keyframe data.
        // Never keep a Transform or other Unity object in the worker's payload.
        struct RawChannel1194
        {
            internal string joint;
            internal byte kind;
            internal bool step;
            internal float[] times,values;
        }
        sealed class RawMotion1194
        {
            internal RawChannel1194[] channels;
            internal float length;
        }
        sealed class MotionResult1194
        {
            internal Dictionary<string,RawMotion1194> motions;
            internal string error;
            internal int elapsedMs;
        }
        // Access to this registry and TextAsset.bytes is MAIN THREAD ONLY.
        // Keyed by actual asset instance; many creatures can share the same
        // decoded arrays, but their playback clocks and bone bindings do not.
        static readonly Dictionary<TextAsset,MotionResult1194> prepared1194=new Dictionary<TextAsset,MotionResult1194>();
        static TextAsset preparingAsset1194;
        static Task<MotionResult1194> preparingTask1194;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetPrepared1194()
        {
            // A job from a stopped play session owns only managed bytes;
            // dropping its handle cannot publish stale data into a new session.
            prepared1194.Clear();
            preparingAsset1194=null;
            preparingTask1194=null;
        }

        internal static void PollPreparation1194()
        {
            if(preparingTask1194==null || !preparingTask1194.IsCompleted)return;
            MotionResult1194 result;
            // IsCompleted prevents waiting on a running task.
            using(Unlimited.DigTiming.Measure("1194.motionPublish"))
            {
                try {result=preparingTask1194.GetAwaiter().GetResult();}
                catch(Exception ex){result=new MotionResult1194{error=ex.Message};}
                if(preparingAsset1194 && !prepared1194.ContainsKey(preparingAsset1194))
                    prepared1194.Add(preparingAsset1194,result);
                preparingAsset1194=null;
                preparingTask1194=null;
            }
            Unlimited.DigTiming.Count("1194.motionDecodeFinished",1);
            Unlimited.DigTiming.Count("1194.motionDecodeWorkerMs",result.elapsedMs);
            if(result.error!=null)Unlimited.DigTiming.Count("1194.motionDecodeFailed",1);
        }

        internal static bool PrepareForSpawn1194(TextAsset asset)
        {
            if(!asset)return true; // Preserve the factory's original error handling.
            PollPreparation1194();
            // Failed results are also final, so a broken asset cannot keep
            // an encounter waiting forever. Awake retains its visible fallback.
            if(prepared1194.ContainsKey(asset))return true;
            if(preparingTask1194!=null)return false; // One decode at a time, also after cancellation.
            try
            {
                byte[] bytes;
                using(Unlimited.DigTiming.Measure("1194.motionReadBytes"))bytes=asset.bytes;
                Unlimited.DigTiming.Count("1194.motionBytesCopied",bytes.Length);
                using(Unlimited.DigTiming.Measure("1194.motionSchedule"))
                    preparingTask1194=Task.Run(()=>Decode1194(bytes));
                preparingAsset1194=asset;
                Unlimited.DigTiming.Count("1194.motionDecodeScheduled",1);
                return false;
            }
            catch(Exception ex)
            {
                prepared1194[asset]=new MotionResult1194{error=ex.Message};
                return true;
            }
        }

        // Called on a worker. All validation and values match the old reader.
        // No Unity API, no imported assets, no shared playback state here.
        static MotionResult1194 Decode1194(byte[] bytes)
        {
            var result=new MotionResult1194();
            long begin=System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                var decoded=new Dictionary<string,RawMotion1194>(StringComparer.OrdinalIgnoreCase);
                using (var stream = new System.IO.MemoryStream(bytes, false))
                using (var reader = new System.IO.BinaryReader(stream))
                {
                    if (reader.ReadUInt32() != 0x31425243u)
                        throw new System.IO.InvalidDataException("Invalid creature motion header");
                    int motionCount=reader.ReadInt32();
                    if(motionCount<1 || motionCount>32) throw new System.IO.InvalidDataException("Invalid motion count");
                    for(int i=0;i<motionCount;i++)
                    {
                        string name=reader.ReadString();
                        int count=reader.ReadInt32();
                        if(count<1 || count>4096) throw new System.IO.InvalidDataException("Invalid creature channel count");
                        var m=new RawMotion1194{channels=new RawChannel1194[count]};
                        for(int j=0;j<count;j++)
                        {
                            string joint=reader.ReadString();
                            byte flags=reader.ReadByte();
                            bool step=(flags&128)!=0;
                            byte kind=(byte)(flags&127);
                            int frames=reader.ReadInt32();
                            if(kind>2 || frames<1 || frames>10000)
                                throw new System.IO.InvalidDataException("Invalid creature keyframe count/type");
                            var c=new RawChannel1194{joint=joint,kind=kind,step=step,times=new float[frames],values=new float[frames*(kind==1?4:3)]};
                            for(int k=0;k<frames;k++)c.times[k]=reader.ReadSingle();
                            for(int k=0;k<c.values.Length;k++)c.values[k]=reader.ReadSingle();
                            m.length=Math.Max(m.length,c.times[frames-1]);
                            m.channels[j]=c;
                        }
                        decoded.Add(name,m);
                    }
                    if(stream.Position!=stream.Length)
                        throw new System.IO.InvalidDataException("Unexpected creature motion bytes");
                }
                result.motions=decoded;
            }
            catch(Exception ex){result.error=ex.Message;}
            result.elapsedMs=(int)((System.Diagnostics.Stopwatch.GetTimestamp()-begin)*1000.0/System.Diagnostics.Stopwatch.Frequency);
            return result;
        }

        static MotionResult1194 GetPrepared1194(TextAsset asset)
        {
            PollPreparation1194();
            if(!prepared1194.TryGetValue(asset,out var data))
            {
                // The old inspection/scene-instantiation path may bypass the
                // streaming scheduler. Keep it functional without waiting for
                // a worker or assuming every caller has prewarmed the asset.
                using(Unlimited.DigTiming.Measure("1194.motionSyncFallback"))data=Decode1194(asset.bytes);
                prepared1194[asset]=data;
                Unlimited.DigTiming.Count("1194.motionSyncFallbackCount",1);
            }
            else Unlimited.DigTiming.Count("1194.motionCacheHit",1);
            if(data.error!=null)throw new System.IO.InvalidDataException(data.error);
            return data;
        }

        public CrystalCrabMotionPlayer(TextAsset asset, Transform model)
        {
            if (!asset || !model) throw new System.IO.InvalidDataException("Creature motion or model missing");
            var data=GetPrepared1194(asset);
            var bones = new Dictionary<string, Transform>(StringComparer.Ordinal);
            // Preserve the original joint lookup order exactly.
            foreach (var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var bone in skin.bones)
                    if (bone && !bones.ContainsKey(bone.name)) bones.Add(bone.name, bone);
            foreach (var bone in model.GetComponentsInChildren<Transform>(true))
                if (!bones.ContainsKey(bone.name)) bones.Add(bone.name, bone);
            int missing=0;
            foreach(var pair in data.motions)
            {
                var raw=pair.Value;
                var m=new Motion{length=raw.length,channels=new Channel[raw.channels.Length]};
                for(int j=0;j<raw.channels.Length;j++)
                {
                    var c=raw.channels[j];
                    bones.TryGetValue(c.joint,out var target);
                    if(!target)++missing;
                    // Arrays are read-only for every instance. Apply/Tick only
                    // reads them and writes its OWN model's local transforms.
                    m.channels[j]=new Channel{target=target,kind=c.kind,step=c.step,times=c.times,values=c.values};
                }
                motions.Add(pair.Key,m);
            }
            if(missing>0)Debug.LogError("[CreatureMotion] "+missing+" animation channels have no matching bone. Model remains visible.",model);
        }
        public bool HasMotion(string name) => !string.IsNullOrEmpty(name) && motions.ContainsKey(name);
        public string FindDeathMotion()
        {
            var candidates=new List<string>();
            foreach(var n in motions.Keys)
                if(n.IndexOf("death",StringComparison.OrdinalIgnoreCase)>=0 || n.IndexOf("die",StringComparison.OrdinalIgnoreCase)>=0)
                    candidates.Add(n);
            return candidates.Count==0?null:candidates[UnityEngine.Random.Range(0,candidates.Count)];
        }
        public float Play(string name, bool repeat)
        {
            if (!motions.TryGetValue(name, out active)) return .7f;
            loop = repeat;
            time = 0;
            Tick(0);
            return Mathf.Max(.08f, active.length);
        }
        public void Tick(float dt, bool applyPose=true)
        {
            if (active == null) return;
            time = loop ? Mathf.Repeat(time + dt, active.length) : Mathf.Min(time + dt, active.length);
            // Clock always advances at the original rate; only the expensive
            // transform writes can be skipped by the frustum cadence policy.
            if(applyPose)
                foreach (var c in active.channels) c.Apply(time);
        }
    }
}
