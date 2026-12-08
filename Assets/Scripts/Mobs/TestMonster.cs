using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unlimited.Mobs
{
    [DisallowMultipleComponent, RequireComponent(typeof(CharacterController))]
    public class TestMonster : MonoBehaviour
    {
        public Animator animator;
        public AnimationClip[] clips;
        public bool forceDirectSampling;
        public bool simpleAnimations;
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
        private float until, began, duration, nextAttack, nextVariant, vertical;
        private int attackIndex, walkIndex, runIndex, idleIndex, deathIndex;
        private bool engaged, attackSent, woundedPending, ragePending, dying, stoodUp, sidestep;
        private enum State { Idle, Walk, Run, Attack, Hit, Rage, Strafe, Back, Turn, Crawl, Stand, Death }
        private State state;
        internal bool IsIdlePose => state==State.Idle;
        static readonly string[] Walks = {"walk", "walk2", "walk3", "walk4", "walk5"};
        static readonly string[] Runs = {"run", "run2", "run3"};
        static readonly string[] Hits = {"gethit1", "gethit2", "gethit3", "gethit1", "gethit2"};

        protected virtual void Awake()
        {
            body = GetComponent<CharacterController>();
            if(staticPreview)return;
            foreach (var clip in clips ?? Array.Empty<AnimationClip>()) if (clip)
            {
                library[clip.name] = clip;
                if(gameObject.name=="Troglodyte" || gameObject.name=="Troll")
                {
                    int split=Mathf.Max(clip.name.LastIndexOf('|'),clip.name.LastIndexOf(':'));
                    if(split>=0 && split+1<clip.name.Length)library[clip.name.Substring(split+1)]=clip;
                }
            }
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
                // Keep the collision capsule aligned with the corrected visual.
                groundCapsule.center+=Vector3.up*shift;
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

        public virtual void Hit()
        {
            if(staticPreview)return;
            if (Health <= 0) return;
            Health--;
            Debug.Log($"[Monster] Hit {5 - Health}/5; HP={Health}");
            if (simpleAnimations)
            {
                // Use original death variants where available. Creatures without them retain the old behavior.
                if (Health == 0)
                {
                    body.enabled = false;
                    string death = "death" + deathIndex;
                    if (crabPlayer != null && crabPlayer.HasMotion(death))
                    {
                        Play(State.Death, death, true);
                        Destroy(gameObject, duration + Mathf.Max(0f, corpseLifetime));
                    }
                    else Destroy(gameObject);
                }
                return;
            }
            if (Health == 0) { dying = true; body.enabled = false; }
            if (Health == 3) ragePending = true;
            if (Health == 1) woundedPending = true;
            Play(State.Hit, Hits[4 - Health], true);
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
        void Play(State next, string name, bool restart = false)
        {
            if (gameObject.name=="FoxFurZombie" && !simpleAnimations && !library.ContainsKey(name))
            {
                // Use only authored clips. Unavailable variants use the matching state.
                switch(next)
                {
                    case State.Idle: name="idle1"; break;
                    case State.Walk: name="walk"; break;
                    case State.Run: name="run"; break;
                    case State.Attack: name="attack"+((attackIndex-1)%3+1); break;
                    case State.Hit: name="gethit1"; break;
                    case State.Death: name="death1"; break;
                    case State.Stand: name="standup"; break;
                    case State.Crawl: name="crawl"; break;
                    default: name="idle1"; break;
                }
            }
            if (!restart && state == next && current == name) return;
            if(gameObject.name=="Troglodyte" || gameObject.name=="Troll")GetComponent<InspectionGroundAnchor>()?.RestoreIdlePose();
            state = next; current = name; began = Time.time;
            if (simpleAnimations)
            {
                duration = crabPlayer != null ? crabPlayer.Play(name, next != State.Attack && next != State.Death) : (next == State.Attack ? 2.1f : 1f);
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
            if(gameObject.name=="Fire Vortex")name="idle1";
            duration = library.TryGetValue(name, out var clip) ? Mathf.Max(0.08f, clip.length) : 0.7f;
            until = began + duration;
            if (clip && clipPlayer != null)
                clipPlayer.Play(clip, next == State.Idle || next == State.Walk || next == State.Run || next == State.Strafe || next == State.Back);
            else if(gameObject.name!="Troglodyte" || next!=State.Death) Debug.LogError("[Monster] Cannot play clip: " + name, this);
            if (next == State.Attack) attackSent = false;
        }

        protected virtual void LateUpdate()
        {
            if(gameObject.name=="Troglodyte" || gameObject.name=="Troll")GetComponent<InspectionGroundAnchor>()?.RestoreIdlePose();
            if (simpleAnimations) { crabPlayer?.Tick(Time.deltaTime); raptorMorph?.Sample(current, Time.time-began, state!=State.Attack && state!=State.Death); }
            else if(troglodyteMotion)crabPlayer?.Tick(Time.deltaTime);
            else clipPlayer?.Tick(Time.deltaTime);
            AlignVisualToGround();
        }
        protected virtual void OnDestroy() { clipPlayer?.Dispose(); if(contactMesh)Destroy(contactMesh); }

        private string SimpleIdleName => hoverHeight>0f && !string.IsNullOrEmpty(hoverIdleClip) ? hoverIdleClip : "idle";

        protected virtual void Update()
        {
            if(staticPreview)return;
            if (simpleAnimations)
            {
                if (standStill || hoverHeight > 0f)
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
                Face(dir);
                if (!attackSent && now >= began + duration * 0.45f)
                {
                    attackSent = true;
                    if (near && ClearLine(transform.position + Vector3.up, target.position + Vector3.up, target, transform)) AttackConnected?.Invoke(this);
                }
                if (now < until) { Move(Vector3.zero, 0); return; }
                nextAttack = now + 0.35f;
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
            if (distance > aggroRange || height > 8f)
            {
                engaged = false; Idle(now); Move(Vector3.zero, 0); return;
            }
            if (!engaged)
            {
                engaged = true; Play(State.Rage, "rage1", true); return;
            }
            if (state == State.Turn && now >= until) Face(dir);
            else if (distance > attackRange && Vector3.Angle(transform.forward, dir) > 150f && state != State.Hit)
            {
                Play(State.Turn, "turn180", true); return;
            }
            if (near && ClearLine(transform.position + Vector3.up, target.position + Vector3.up, target, transform))
            {
                Face(dir);
                if (now >= nextAttack)
                {
                    Play(State.Attack, "attack" + (attackIndex++ % 7 + 1), true); return;
                }
                if (distance < 2.1f) { Play(State.Back, "walkback"); Move(-dir, backSpeed); }
                else { if (state != State.Strafe) sidestep = !sidestep; Play(State.Strafe, sidestep ? "strafeleft" : "straferight"); Move((sidestep ? -1 : 1) * transform.right, strafeSpeed); }
                return;
            }
            bool run = distance > runDistance;
            if (run && state != State.Run) { Play(State.Run, Runs[runIndex++ % Runs.Length]); nextVariant = now + 5f; }
            else if (!run && state != State.Walk) { Play(State.Walk, Walks[walkIndex++ % Walks.Length]); nextVariant = now + 5f; }
            else if (now >= nextVariant)
            {
                Play(run ? State.Run : State.Walk, run ? Runs[runIndex++ % Runs.Length] : Walks[walkIndex++ % Walks.Length]); nextVariant = now + 5f;
            }
            Vector3 step = ChooseDirection(dir);
            Face(step.sqrMagnitude > 0.01f ? step : dir);
            Move(step, run ? runSpeed : walkSpeed);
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
            bool near = distance <= attackRange && height < 1.6f;
            bool clear = near && ClearLine(transform.position + Vector3.up * .7f,
                target.position + Vector3.up * .7f, target, transform);
            if (state == State.Attack)
            {
                Face(dir);
                if (!attackSent && now >= began + duration * .45f)
                {
                    attackSent = true;
                    if (clear) RaiseAttackConnected(); // No player damage.
                }
                if (now < until) { Move(Vector3.zero, 0f); return; }
                nextAttack = now + .35f;
                Play(State.Idle, "idle");
            }
            if (distance > aggroRange || height > 8f) 
            { Play(State.Idle, "idle"); Move(Vector3.zero, 0f); return; }
            if (clear)
            {
                Face(dir);
                if (now >= nextAttack && crabPlayer != null && crabPlayer.HasMotion("attack"))
                {
                    int variant = attackIndex++ % 3;
                    string attack = variant == 0 ? "attack" : "attack" + (variant+1);
                    Play(State.Attack, crabPlayer.HasMotion(attack) ? attack : "attack", true);
                }
                else Play(State.Idle, "idle");
                Move(Vector3.zero, 0f); return;
            }
            Vector3 step = ChooseDirection(dir);
            Face(step.sqrMagnitude > .01f ? step : dir);
            bool run=crabPlayer!=null && crabPlayer.HasMotion("run") && (distance>runDistance || !crabPlayer.HasMotion("walk"));
            if (step.sqrMagnitude > .01f) Play(run?State.Run:State.Walk, run?"run":"walk");
            else Play(State.Idle, "idle");
            Move(step, run?runSpeed:walkSpeed);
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
            if (CanStep(dir)) return dir;
            // Local obstacle avoidance only; no global cave NavMesh rebuild.
            Vector3 left = Quaternion.Euler(0, -55, 0) * dir, right = Quaternion.Euler(0, 55, 0) * dir;
            if (CanStep(left)) return left;
            if (CanStep(right)) return right;
            left = Quaternion.Euler(0, -100, 0) * dir; right = Quaternion.Euler(0, 100, 0) * dir;
            if (CanStep(left)) return left;
            if (CanStep(right)) return right;
            return Vector3.zero;
        }
        bool CanStep(Vector3 dir)
        {
            Vector3 p = transform.position;
            return TryFloor(p + dir * 0.65f, 0.7f, 1.45f, target, transform, out _) && ClearLine(p + Vector3.up * 0.65f, p + Vector3.up * 0.65f + dir * 0.8f, target, transform);
        }
        void Move(Vector3 dir, float speed)
        {
            if (!body.enabled) return;
            if (body.isGrounded && vertical < 0) vertical = -2f;
            vertical = Mathf.Max(-15f, vertical - 20f * Time.deltaTime);
            if (dir.sqrMagnitude > 0.01f && !CanStep(dir)) dir = Vector3.zero;
            // Allow settling onto nearby loaded ground rather than leaving a body suspended.
            if (!TryFloor(transform.position, 0.6f, 6f, target, transform, out _))
            { vertical = 0; return; }
            body.Move((dir * speed + Vector3.up * vertical) * Time.deltaTime);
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
        public bool HasMotion(string name) => motions.ContainsKey(name);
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
