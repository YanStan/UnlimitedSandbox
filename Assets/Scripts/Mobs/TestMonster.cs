using System;
using System.Collections.Generic;
using UnityEngine;
using Unlimited.Items;

namespace Unlimited.Mobs
{
    [DisallowMultipleComponent, RequireComponent(typeof(CharacterController))]
    public class TestMonster : MonoBehaviour
    {
        public Animator animator;
        public AnimationClip[] clips;
        public bool forceDirectSampling;
        public bool simpleAnimations;
        public bool crystalCrab;
        public const int CrabMaxHealth=HumanoidGolemTest.MaxHealth*2;
        public const int CrabDamage=HumanoidGolemTest.Damage*2;
        private int insectTier;
        const float CrabMovementFactor=.7f/1.5f;
        private bool TierCreature=>insectTier>0;
        private bool IsEye=>insectTier==10;
        // High-tier damage remains multiplied; do not also compress their
        // entire attack/laser cycle so several hits look like a single strike.
        private float AttackRate=>TierCreature && insectTier<5?insectTier:1f;
        public static int TierContactDamage(int tier)=>CrabDamage*tier/2;
        private int ContactDamage=>crystalCrab?CrabDamage:TierContactDamage(insectTier);
        public int MaxHitPoints => this is HumanoidGolemTest?HumanoidGolemTest.MaxHealth:crystalCrab?CrabMaxHealth:TierCreature?CrabMaxHealth*insectTier:5;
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
            body = GetComponent<CharacterController>();
            insectTier=WorldMobStreaming.InsectTier(gameObject.name);
            if(crystalCrab || TierCreature)
            {
                Health=MaxHitPoints;
                float factor=CrabMovementFactor*(TierCreature?insectTier:1);
                walkSpeed*=factor;
                runSpeed*=factor;
                crawlSpeed*=factor;
                backSpeed*=factor;
                strafeSpeed*=factor;
                if(TierCreature)
                {
                    attackRange=1.9f*.7f*insectTier;
                    turnSpeed*=insectTier;
                }
            }
            if(staticPreview)return;
            foreach (var clip in clips ?? Array.Empty<AnimationClip>()) if (clip)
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
            if(gameObject.name=="Troglodyte" || gameObject.name=="Troll" || gameObject.name=="Fire Vortex" || gameObject.name=="Magnetar" || gameObject.name=="Undead Cat" || gameObject.name=="Moon Wolf" || gameObject.name=="Undead Horse") ConfigureNewCreatureClips();
            troglodyteMotion=gameObject.name=="Troglodyte" && crabMotion;
            if (simpleAnimations || troglodyteMotion)
            {
                if (animator) animator.enabled = false;
                try { crabPlayer = new CrystalCrabMotionPlayer(crabMotion, crabVisual); }
                catch (Exception e) { Debug.LogError("[CreatureMotion] Animation setup failed; spawning model anyway. " + e.Message, this); }
            }
            else if (animator) clipPlayer = new MonsterClipPlayer(animator, forceDirectSampling);
            else Debug.LogError("[Monster] Animator missing on runtime mob. Validate mob catalog.", this);
            deathIndex = UnityEngine.Random.Range(1, raptorMorph != null ? 3 : 4);
            idleIndex = UnityEngine.Random.Range(0, 3);
            Play(State.Idle, simpleAnimations ? SimpleIdleName : standStill ? "idle1" : "idle" + (idleIndex % 3 + 1));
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
            groundSkins=pivot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            groundMeshes=pivot.GetComponentsInChildren<MeshFilter>(true);
            // Calibrate after the first animation sample in LateUpdate.
            contactCalibrated=false;
        }
        private SkinnedMeshRenderer[] groundSkins;
        private MeshFilter[] groundMeshes;
        private Mesh contactMesh;
        private readonly List<Vector3> contactVertices=new List<Vector3>();
        private readonly Dictionary<Vector2Int,Vector3> contactCells=new Dictionary<Vector2Int,Vector3>();
        private bool contactCalibrated;
        private void CollectContact(Mesh mesh, Transform tr)
        {
            contactVertices.Clear(); mesh.GetVertices(contactVertices);
            foreach(var v in contactVertices)
            {
                Vector3 w=tr.TransformPoint(v);
                var key=new Vector2Int(Mathf.FloorToInt((w.x-transform.position.x)/Mathf.Max(.5f,groundCapsule.radius*.25f)),Mathf.FloorToInt((w.z-transform.position.z)/Mathf.Max(.5f,groundCapsule.radius*.25f)));
                if(!contactCells.TryGetValue(key,out var old)||w.y<old.y)contactCells[key]=w;
            }
        }
        protected void AlignVisualToGround()
        {
            if(!groundPivot||!groundCapsule||!groundCapsule.enabled||Health<=0)return;
            if(GetComponent<InspectionGroundAnchor>())return;
            if(!standStill && hoverHeight<=0 && state!=State.Idle)return;
            if(contactCalibrated || standStill)return;
            if(!contactMesh)contactMesh=new Mesh();
            contactCells.Clear();
            foreach(var skin in groundSkins)
            {
                if(!skin||!skin.enabled||!skin.sharedMesh)continue;
                contactMesh.Clear();skin.BakeMesh(contactMesh,false);CollectContact(contactMesh,skin.transform);
            }
            foreach(var mf in groundMeshes)
                if(mf&&mf.sharedMesh&&mf.sharedMesh.isReadable)CollectContact(mf.sharedMesh,mf.transform);
            float shift=float.NegativeInfinity;
            float lowest=float.PositiveInfinity;
            foreach(var w in contactCells.Values) lowest=Mathf.Min(lowest,w.y);
            foreach(var w in contactCells.Values)
            {
                // Use the lowest vertex in every footprint cell, including the uphill foot.
                var probe=new Vector3(w.x,transform.position.y,w.z);
                if(TryFloor(probe,Mathf.Max(3f,groundCapsule.radius*2f),Mathf.Max(6f,groundCapsule.radius*2f),groundTarget,transform,out var floor))
                    shift=Mathf.Max(shift,floor.point.y+hoverHeight+GroundClearance-w.y);
            }
            if(float.IsInfinity(shift)||float.IsNaN(shift))
                shift=transform.position.y+hoverHeight+GroundClearance-lowest;
            if(!float.IsInfinity(shift)&&!float.IsNaN(shift))
            {
                groundPivot.position+=Vector3.up*shift;
                // The crab's animated feet cover a wide uneven footprint.
                // Visually aligning its mesh must never shift the physical
                // capsule into (or above) the ground. Physics owns the feet.
                if(!crystalCrab && !TierCreature)groundCapsule.center+=Vector3.up*shift;
            }
            contactCalibrated=true;
            Destroy(contactMesh); contactMesh=null; contactCells.Clear(); contactVertices.Clear();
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
            fractionalDamage+=Mathf.Clamp(multiplier,0f,Unlimited.Items.ItemCatalog.BloodstoneCombatMultiplier)*((crystalCrab || TierCreature)?HumanoidGolemTest.PlayerStrikeDamage:1);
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
        void ApplyDamage(int damage)
        {
            int previousHealth=Health;
            Health-=damage;
            Debug.Log($"[Monster] HP={Health}/{MaxHitPoints}");
            if(Health==0 && TierCreature)
            {
                var loot=IsEye?ItemId.OphanimEssence:gameObject.name.IndexOf("jellyfish",StringComparison.OrdinalIgnoreCase)>=0?ItemId.JellySlice:ItemId.BeetleShell;
                InventoryRuntime.DropMobLoot(loot,transform.position);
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
            if (previousHealth>3 && Health<=3) ragePending = true;
            if (previousHealth>1 && Health<=1) woundedPending = true;
            Play(State.Hit, Hits[Mathf.Clamp(4 - Health,0,Hits.Length-1)], true);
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
                if(!skin || !skin.enabled || !skin.sharedMesh)continue;
                try {
                    baked.Clear();skin.BakeMesh(baked,false);baked.GetVertices(vertices);
                    foreach(var v in vertices)lowest=Mathf.Min(lowest,skin.transform.TransformPoint(v).y);
                } catch {lowest=Mathf.Min(lowest,skin.bounds.min.y);}
            }
            Destroy(baked);
            foreach(var filter in deathPivot.GetComponentsInChildren<MeshFilter>()){
                var r=filter.GetComponent<MeshRenderer>();if(r && r.enabled)lowest=Mathf.Min(lowest,r.bounds.min.y);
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
        AnimationClip ResolveClip(State next,string requested)
        {
            if(library.TryGetValue(requested,out var exact) && exact && exact.length>0)return exact;
            string key=next+":"+requested;
            if(resolvedClips.TryGetValue(key,out var cached))return cached;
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
                       !n.EndsWith(token,StringComparison.Ordinal))continue;
                    if(next==State.Attack && (n.Contains("standby")||n.Contains("idle")))continue;
                    found=pair.Value;break;
                }
                if(found)break;
            }
            // Never invent a clip. Models with no attack/hit/death clip keep
            // a valid passive pose while the original gameplay state advances.
            if(!found) {
                passiveFallbacks.Add(key);
                foreach(string idle in new[]{"idle1","idle","idle_loop","Standby","Hover","Scene"})
                    if(library.TryGetValue(idle,out var clip) && clip && clip.length>0){found=clip;break;}
            }
            if(!found)
                foreach(var clip in library.Values)if(clip && clip.length>0){found=clip;break;}
            resolvedClips[key]=found;
            return found;
        }
        void Play(State next, string name, bool restart = false)
        {
            AnimationClip resolved=null;
            if(!simpleAnimations && !troglodyteMotion)
                resolved=ResolveClip(next,gameObject.name=="Fire Vortex"?"idle1":name);
            // Equivalent missing variants often share the same real clip. Do
            // not restart it every frame when the AI alternates requested names.
            if(!restart && current!=null && state==next && (simpleAnimations||troglodyteMotion?current==name:currentClip==resolved))return;
            if(gameObject.name=="Troglodyte" || gameObject.name=="Troll")GetComponent<InspectionGroundAnchor>()?.RestoreIdlePose();
            state = next; current = name; began = Time.time;
            if (simpleAnimations)
            {
                if(TierCreature && next==State.Run && crabPlayer!=null && !crabPlayer.HasMotion(name) && crabPlayer.HasMotion("walk"))name="walk";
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
            currentClip=resolved;
            bool passive=passiveFallbacks.Contains(next+":"+(gameObject.name=="Fire Vortex"?"idle1":name));
            duration = resolved && !(passive && (next==State.Attack||next==State.Hit||next==State.Death))
                ? Mathf.Max(0.08f, resolved.length) : 0.7f;
            if(next==State.Attack)duration/=AttackRate;
            until = began + duration;
            if (resolved && clipPlayer != null)
                clipPlayer.Play(resolved, next == State.Idle || next == State.Walk || next == State.Run || next == State.Strafe || next == State.Back);
            else if(!resolved && !missingAllClipsReported) {
                missingAllClipsReported=true;
                Debug.LogWarning("[Monster] No usable animation clips on "+gameObject.name,this);
            }
            if (next == State.Attack) attackSent = false;
        }

        protected virtual void LateUpdate()
        {
            if(deathFall){UpdateDeathFall();return;}
            if(gameObject.name=="Troglodyte" || gameObject.name=="Troll")GetComponent<InspectionGroundAnchor>()?.RestoreIdlePose();
            if (simpleAnimations)
            {
                float animDt=Time.deltaTime;
                if((crystalCrab || TierCreature) && (state==State.Walk || state==State.Run))
                    animDt*=CrabMovementFactor*(TierCreature?insectTier:1);
                if(state==State.Attack)animDt*=AttackRate;
                crabPlayer?.Tick(animDt);
                raptorMorph?.Sample(current, Time.time-began, state!=State.Attack && state!=State.Death);
            }
            else if(troglodyteMotion)crabPlayer?.Tick(Time.deltaTime);
            else clipPlayer?.Tick(Time.deltaTime*(state==State.Attack?AttackRate:1f));
            AlignVisualToGround();
        }
        protected virtual void OnDestroy() { clipPlayer?.Dispose(); if(contactMesh)Destroy(contactMesh); }

        private string SimpleIdleName => hoverHeight>0f && !string.IsNullOrEmpty(hoverIdleClip) ? hoverIdleClip : "idle";

        protected virtual void Update()
        {
            if(staticPreview)return;
            if(Health>0 && AdvanceKnockback(body))
            {
                steering.Reset();combatRange.Reset();backing=false;
                return;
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
                if (now >= until) { Play(State.Death, "death" + deathIndex); Destroy(gameObject, duration + Mathf.Max(0f, corpseLifetime)); }
                return;
            }
            if (!target || !body.enabled) return;
            if (standStill)
            {
                // Keep hit/death reactions, but never run the chase/attack state machine.
                if (state != State.Hit || now >= until) Play(State.Idle, "idle1");
                return;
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
                        if(combat) { if(TierCreature)combat.TakeDamage(ContactDamage,transform.position);else combat.ReceiveKnockback(transform.position); }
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
                engaged = true; Play(State.Rage, "rage1", true); return;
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
            if (run && state != State.Run) { Play(State.Run, Runs[runIndex++ % Runs.Length]); nextVariant = now + 5f; }
            else if (!run && state != State.Walk) { Play(State.Walk, Walks[walkIndex++ % Walks.Length]); nextVariant = now + 5f; }
            else if (now >= nextVariant)
            {
                Play(run ? State.Run : State.Walk, run ? Runs[runIndex++ % Runs.Length] : Walks[walkIndex++ % Walks.Length]); nextVariant = now + 5f;
            }
            Face(step);
            Move(step,run?runSpeed:walkSpeed,true);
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
            bool near=distance<=attackRange && height<1.6f;
            bool exitRange=distance<=attackRange+.45f && height<1.85f;
            bool lineClear=exitRange && ClearLine(IsEye?transform.TransformPoint(body.center):transform.position+Vector3.up*.7f,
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
                            if(IsEye)
                            {
                                Vector3 muzzle=transform.TransformPoint(body.center);
                                var targetBody=target.GetComponent<CharacterController>();
                                Vector3 targetCenter=targetBody?target.TransformPoint(targetBody.center):target.position+Vector3.up*.85f;
                                MagicProjectile.FireEye(this,combat,muzzle,targetCenter,ContactDamage);
                            }
                            else if(crystalCrab || TierCreature)combat.TakeDamage(ContactDamage,transform.position);
                            else combat.ReceiveKnockback(transform.position);
                        }
                        RaiseAttackConnected();
                    }
                }
                if (now < until) { Move(Vector3.zero, 0f); return; }
                nextAttack = now + .35f/AttackRate;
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
            bool run=TierCreature?runningGait:crabPlayer!=null && crabPlayer.HasMotion("run") && (runningGait || !crabPlayer.HasMotion("walk"));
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
            if(crystalCrab || TierCreature)return CanCrabStep(dir);
            Vector3 p = transform.position;
            return TryFloor(p + dir * 0.65f, 0.7f, 1.45f, target, transform, out _) && ClearLine(p + Vector3.up * 0.65f, p + Vector3.up * 0.65f + dir * 0.8f, target, transform);
        }
        void Move(Vector3 dir,float speed,bool chasing=false)
        {
            if (!body.enabled) return;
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
        sealed class Channel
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

        public CrystalCrabMotionPlayer(TextAsset asset, Transform model)
        {
            if (!asset || !model) throw new System.IO.InvalidDataException("Creature motion or model missing");
            var bones = new Dictionary<string, Transform>(StringComparer.Ordinal);
            // Bind by exact joint names, not the glTFast-generated scene wrapper path.
            foreach (var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var bone in skin.bones)
                    if (bone && !bones.ContainsKey(bone.name)) bones.Add(bone.name, bone);
            // Some importers include non-skin ancestors in the animation hierarchy.
            foreach (var bone in model.GetComponentsInChildren<Transform>(true))
                if (!bones.ContainsKey(bone.name)) bones.Add(bone.name, bone);
            int missing = 0;
            using (var stream = new System.IO.MemoryStream(asset.bytes, false))
            using (var reader = new System.IO.BinaryReader(stream))
            {
                if (reader.ReadUInt32() != 0x31425243u)
                    throw new System.IO.InvalidDataException("Invalid creature motion header");
                int motionCount=reader.ReadInt32();
                if(motionCount<1 || motionCount>32) throw new System.IO.InvalidDataException("Invalid motion count");
                for (int i = 0; i < motionCount; ++i)
                {
                    string name = reader.ReadString();
                    int count = reader.ReadInt32();
                    if (count < 1 || count > 4096) throw new System.IO.InvalidDataException("Invalid creature channel count");
                    var m = new Motion { channels = new Channel[count] };
                    for (int j = 0; j < count; ++j)
                    {
                        string joint = reader.ReadString();
                        byte flags = reader.ReadByte();
                        bool step=(flags & 128)!=0;
                        byte kind=(byte)(flags & 127);
                        int frames = reader.ReadInt32();
                        if (kind > 2 || frames < 1 || frames > 10000)
                            throw new System.IO.InvalidDataException("Invalid creature keyframe count/type");
                        bones.TryGetValue(joint, out var target);
                        if (!target) ++missing;
                        var c = new Channel { target = target, kind = kind, step = step, times = new float[frames] };
                        c.values = new float[frames * c.Size];
                        for (int k = 0; k < frames; ++k) c.times[k] = reader.ReadSingle();
                        for (int k = 0; k < c.values.Length; ++k) c.values[k] = reader.ReadSingle();
                        m.length = Mathf.Max(m.length, c.times[frames-1]);
                        m.channels[j] = c;
                    }
                    motions.Add(name, m);
                }
                if (stream.Position != stream.Length)
                    throw new System.IO.InvalidDataException("Unexpected creature motion bytes");
            }
            if (missing > 0) Debug.LogError("[CreatureMotion] " + missing + " animation channels have no matching bone. Model remains visible.", model);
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
        public void Tick(float dt)
        {
            if (active == null) return;
            time = loop ? Mathf.Repeat(time + dt, active.length) : Mathf.Min(time + dt, active.length);
            foreach (var c in active.channels) c.Apply(time);
        }
    }
}
