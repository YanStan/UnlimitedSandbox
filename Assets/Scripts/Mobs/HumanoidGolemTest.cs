using UnityEngine;

namespace Unlimited.Mobs
{
    // Shared Bloodstone / Obsidian golem combat.
    [DisallowMultipleComponent]
    public sealed class HumanoidGolemTest : TestMonster
    {
        public AnimationClip jumpAttack; // Keep the serialized field/state names from the old prefab.
        public AnimationClip walkClip, runClip, idleClip;
        [Min(0f)] public float repeatPause = 0.25f;
        [Tooltip("Align the rig's initial body direction to gameplay forward.")]
        public bool autoAlignFacing = true;
        [Range(-180f, 180f)] public float visualYawOffset;
        [Tooltip("Additional yaw in degrees for locomotion only. Positive turns the visual to the right.")]
        [Range(-180f, 180f)] public float walkingYawTrim = 0f;
        private Transform visualPivot;
        private Quaternion baseVisualRotation;
        private Vector3 baseVisualPosition;
        private float readyYaw, walkYaw, runYaw, appliedYaw;
        private CharacterController capsule, playerCapsule;
        private Transform player;
        private PlayerCombat combat;
        private float vertical, nextAttack;
        private bool initialized, attacking;
        private int settleFrames;
        internal bool GolemSkinReady11910=>initialized && settleFrames<=0;
        // Shared main-thread scratch; avoid mesh.vertices allocating an array
        // for each new golem and each initial calibration sample.
        private static readonly System.Collections.Generic.List<Vector3> soleVertices1195=
            new System.Collections.Generic.List<Vector3>();
        private float soleBelowFoot;
        private bool soleValid;
        private Transform leftFoot, rightFoot;
        private int poseState;
        private readonly StableMobSteering chaseSteering=new StableMobSteering();
        private readonly MobCombatRange closeRange=new MobCombatRange();
        private System.Func<Vector3,bool> steeringProbe;
        private float probeDt,probeSpeed;
        private bool runningGait;
        private static readonly int OriginalAttackState = Animator.StringToHash("Base Layer.JumpAttack");
        private int DeathState => Animator.StringToHash(animator.GetLayerName(0)+".Bloodstone_Death");
        private static readonly string[] CustomAttackNames={"Bloodstone_ZombieAttackA","Bloodstone_ZombieAttackB","Bloodstone_ComboAttack","Bloodstone_JumpAttack"};
        private bool HasCustomState(string stateName)
        {
            if(!animator || !animator.runtimeAnimatorController ||
               !animator.HasState(0,Animator.StringToHash(animator.GetLayerName(0)+"."+stateName)))return false;
            // Confirm the controller actually has the baked clip, not just an empty
            // orphaned state left by an earlier unsuccessful import.
            foreach(var clip in animator.runtimeAnimatorController.animationClips)
                if(clip && clip.name==stateName && clip.humanMotion && clip.length>.1f)return true;
            return false;
        }
        private static bool reportedAnimationSet;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetAnimationReport(){reportedAnimationSet=false;}
        private int attackState;
        private bool hitSent, enraged, attackSeen;
        private float attackStart;
        private readonly System.Collections.Generic.List<int> attackBag = new System.Collections.Generic.List<int>();
        public const int MaxHealth = 750;
        public const int Damage = 200;
        public const int PlayerStrikeDamage = 250;
        public const int ObsidianPowerMultiplier = 10;
        // A larger rig has twice the stride length at the original clip rate.
        // Combat power must not scale animation playback, swing range or cadence.
        private const float ObsidianStrideMultiplier = 2f;
        private const float ObsidianContactTolerance = .05f;
        internal bool IsObsidian { get; set; }
        private int PowerMultiplier => IsObsidian ? ObsidianPowerMultiplier : 1;
        public int VariantMaxHealth => MaxHealth * PowerMultiplier;
        public int VariantAttackDamage => Damage * PowerMultiplier;
        int PickAttack()
        {
            int previous=attackState;
            if(attackBag.Count==0)
            {
                if(animator.HasState(0,OriginalAttackState))attackBag.Add(OriginalAttackState);
                foreach(string name in CustomAttackNames)
                    if(HasCustomState(name))attackBag.Add(Animator.StringToHash(animator.GetLayerName(0)+"."+name));
                for(int i=attackBag.Count-1;i>0;i--){int j=Random.Range(0,i+1);int t=attackBag[i];attackBag[i]=attackBag[j];attackBag[j]=t;}
                if(attackBag.Count>1 && attackBag[attackBag.Count-1]==previous){int t=attackBag[0];attackBag[0]=previous;attackBag[attackBag.Count-1]=t;}
            }
            if(attackBag.Count==0)return OriginalAttackState;
            int index=attackBag.Count-1, result=attackBag[index];attackBag.RemoveAt(index);return result;
        }
        private static readonly int WalkState = Animator.StringToHash("Base Layer.ChaseWalk");
        private static readonly int RunState = Animator.StringToHash("Base Layer.ChaseRun");
        private static readonly int IdleState = Animator.StringToHash("Base Layer.ReadyIdle");
        private static readonly int ReadyState = Animator.StringToHash("Base Layer.ReadyPose");

        protected override void Awake()
        {
            Health=VariantMaxHealth;
            if(IsObsidian)
            {
                enraged=true;
                walkSpeed*=ObsidianStrideMultiplier;runSpeed*=ObsidianStrideMultiplier;crawlSpeed*=ObsidianStrideMultiplier;
                backSpeed*=ObsidianStrideMultiplier;strafeSpeed*=ObsidianStrideMultiplier;
                aggroRange*=PowerMultiplier;
            }
            capsule = GetComponent<CharacterController>();
            if (!animator || !animator.avatar || !animator.avatar.isValid || !animator.avatar.isHuman ||
                !animator.runtimeAnimatorController || !jumpAttack || !jumpAttack.humanMotion ||
                !animator.HasState(0, OriginalAttackState) || !animator.HasState(0, ReadyState))
            {
                Debug.LogError("[HumanoidGolem] Invalid Avatar/controller. Run Unlimited > Assets > Validate mob catalog.", this);
                enabled = false;
                return;
            }
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.speed = 1f;
            if(animator.HasState(0,IdleState))
                foreach(var clip in animator.runtimeAnimatorController.animationClips)
                    if(clip && clip.name=="ReadyIdle" && clip.humanMotion && clip.isLooping){idleClip=clip;break;}
            if(!reportedAnimationSet)
            {
                reportedAnimationSet=true;
                var missing=new System.Collections.Generic.List<string>();
                foreach(string name in CustomAttackNames)if(!HasCustomState(name))missing.Add(name);
                if(!HasCustomState("Bloodstone_Death"))missing.Add("Bloodstone_Death");
                if(missing.Count==0)Debug.Log("[Bloodstone] Runtime controller verified: 4 new attacks + death. Original swipe retained.",this);
                else Debug.LogWarning("[Bloodstone] Missing playable states: "+string.Join(", ",missing)+". Run Unlimited > Assets > Install Bloodstone animations.",this);
            }
        }

        public override void Initialize(Transform target)
        {
            player = target;
            combat=player?player.GetComponent<PlayerCombat>():null;
            playerCapsule = player ? player.GetComponent<CharacterController>() : null;
            if (playerCapsule && playerCapsule.enabled && capsule.enabled) Physics.IgnoreCollision(capsule, playerCapsule, false);
        }

        void InitializePose()
        {
            using var profile1195=Unlimited.DigTiming.Measure("1195.golemPoseInit");
            // Calibrate each locomotion clip on the unrotated visual hierarchy,
            // not on the first frame of the attack. Only this mob's Animator is sampled.
            Transform pivot = animator.transform;
            while (pivot.parent && pivot.parent != transform) pivot = pivot.parent;
            bool validPivot = pivot != transform && pivot.parent == transform;
            if (validPivot)
            {
                visualPivot = pivot;
                baseVisualRotation = pivot.localRotation;
                baseVisualPosition = pivot.localPosition;
            }
            animator.Play(ReadyState, 0, 0f);
            animator.Update(0f);
            readyYaw = visualYawOffset;
            if (autoAlignFacing && validPivot && TryBodyYaw(out float readyAngle))
                readyYaw -= readyAngle;

            // The reported visual error is 45 degrees left. If automatic gait
            // sampling cannot establish a valid direction, use +45 relative to
            // the previous ready/attack correction as a conservative fallback.
            walkYaw = readyYaw + 45f;
            runYaw = walkYaw;
            if (autoAlignFacing && validPivot)
            {
                if (walkClip && TrySampleGaitYaw(WalkState, out float walkAngle))
                    walkYaw = visualYawOffset - walkAngle;
                runYaw = walkYaw;
                if (runClip && TrySampleGaitYaw(RunState, out float runAngle))
                    runYaw = visualYawOffset - runAngle;
            }
            animator.Play(ReadyState, 0, 0f);
            animator.Update(0f);
            poseState = ReadyState;
            appliedYaw = readyYaw;
            ApplyVisualYaw(appliedYaw);
            // Wait for the animator to evaluate the final pose before measuring the feet.
            leftFoot=animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            rightFoot=animator.GetBoneTransform(HumanBodyBones.RightFoot);
            settleFrames=3;
            initialized = true;
            Debug.Log($"[HumanoidGolem] Facing calibration: ready={readyYaw:F1}, walk={walkYaw:F1}, run={runYaw:F1}; walking trim={walkingYawTrim:F1}. Attack={jumpAttack.length:F3}s; player damage={VariantAttackDamage}.", this);
        }

        bool TryBodyYaw(out float yaw)
        {
            Vector3 forward = BodyForward();
            forward.y = 0f;
            yaw = 0f;
            if (forward.sqrMagnitude < 0.01f) return false;
            yaw = Vector3.SignedAngle(transform.forward, forward, Vector3.up);
            return !float.IsNaN(yaw) && !float.IsInfinity(yaw);
        }

        bool TrySampleGaitYaw(int state, out float yaw)
        {
            yaw = 0f;
            if (!animator.HasState(0, state)) return false;
            // Average on the circle, so normal alternating hip/shoulder swing
            // is retained instead of steering the visual on every footstep.
            Vector2 sum = Vector2.zero;
            int samples = 0;
            for (int i = 0; i < 8; i++)
            {
                animator.Play(state, 0, (i + 0.5f) / 8f);
                animator.Update(0f);
                if (animator.GetCurrentAnimatorStateInfo(0).fullPathHash != state || !TryBodyYaw(out float angle)) continue;
                float rad = angle * Mathf.Deg2Rad;
                sum += new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
                samples++;
            }
            if (samples < 4 || sum.magnitude < samples * 0.5f) return false;
            yaw = Mathf.Atan2(sum.y, sum.x) * Mathf.Rad2Deg;
            return true;
        }

        void ApplyVisualYaw(float angle)
        {
            if (!visualPivot) return;
            Quaternion yaw = Quaternion.Euler(0f, angle, 0f);
            visualPivot.localRotation = yaw * baseVisualRotation;
            Vector3 rotated = yaw * baseVisualPosition;
            rotated.y = visualPivot.localPosition.y; // preserve grounding offset
            visualPivot.localPosition = rotated;
        }

        void FacePlayer(Vector3 direction, float dt)
        {
            if (direction.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(direction), turnSpeed * dt);
        }

        Vector3 BodyForward()
        {
            // A rig can be rotated inside its FBX root. Use the mapped skeleton's
            // anatomical lateral axis rather than assuming the FBX faces +Z.
            Transform leftLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform rightLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform leftArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform rightArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Vector3 lateral = Vector3.zero;
            if (leftLeg && rightLeg)
            {
                Vector3 v = rightLeg.position - leftLeg.position; v.y = 0f;
                if (v.sqrMagnitude > 0.000001f) lateral += v.normalized * 0.65f;
            }
            if (leftArm && rightArm)
            {
                Vector3 v = rightArm.position - leftArm.position; v.y = 0f;
                if (v.sqrMagnitude > 0.000001f) lateral += v.normalized * 0.35f;
            }
            return lateral.sqrMagnitude > 0.01f ? Vector3.Cross(lateral.normalized, Vector3.up) : animator.bodyRotation * Vector3.forward;
        }

        protected override void Update()
        {
            if (!player || Health <= 0 || !capsule.enabled) return;
            if (!initialized) InitializePose();
            if(AdvanceKnockback(capsule))
            {
                chaseSteering.Reset();closeRange.Reset();
                return;
            }
            float dt = Time.deltaTime;
            if(!combat)combat=player.GetComponent<PlayerCombat>();
            if (standStill || (!IsObsidian && !enraged) || (combat && !combat.CanBeHit) ||
                (!attacking && Vector3.Distance(player.position,transform.position)>aggroRange))
            {
                attacking = false;
                chaseSteering.Reset();closeRange.Reset();runningGait=false;
                SetPose(idleClip && animator.HasState(0, IdleState) ? IdleState : ReadyState);
                Move(Vector3.zero, 0f, dt);
                return;
            }
            Vector3 delta = player.position - transform.position;
            float dy = Mathf.Abs(delta.y);
            delta.y = 0f;
            float distance = delta.magnitude;
            Vector3 dir = distance > 0.01f ? delta / distance : transform.forward;
            // attackRange describes the free space between the two capsule
            // surfaces, not the distance between their transform origins.
            float ownRadius = WorldRadius(capsule);
            float targetRadius = playerCapsule ? WorldRadius(playerCapsule) : 0.35f;
            float contactDistance = ownRadius + targetRadius + Mathf.Max(0f, attackRange);

            // Never reset a playing attack with a wall-clock timer. Let Animator finish
            // the entire one-shot clip, including its recovery at normalizedTime == 1.
            if (attacking)
            {
                chaseSteering.Reset();
                FacePlayer(dir,dt);
                var current = animator.GetCurrentAnimatorStateInfo(0);
                bool inAttack=current.fullPathHash==attackState;
                if(inAttack)attackSeen=true;
                // No hit on state exit: damage only at the real strike phase.
                // At the exact impact frame, recompute proximity and LOS.
                bool exitedAttack=IsObsidian && attackSeen && !inAttack && !animator.IsInTransition(0);
                if(!hitSent && inAttack && current.normalizedTime>=.48f)
                {
                    hitSent=true;
                    bool contact=IsObsidian
                        ? current.normalizedTime<=1f && ObsidianContact(distance,contactDistance) && ObsidianClearLine()
                        : distance<=WorldRadius(capsule)+(playerCapsule?WorldRadius(playerCapsule):.4f)+Mathf.Max(0f,attackRange)+.35f &&
                          dy<=2f && ClearLine(transform.position+Vector3.up*.9f,player.position+Vector3.up*.9f,player,transform);
                    if(combat && contact)
                    { combat.TakeDamage(VariantAttackDamage,transform.position); RaiseAttackConnected(); }
                }
                if (!exitedAttack && (!inAttack || current.normalizedTime < 1f || animator.IsInTransition(0)) &&
                    Time.time-attackStart<12f)
                {
                    Move(Vector3.zero, 0f, dt);
                    return;
                }
                attacking = false;
                nextAttack = Time.time + Mathf.Max(0.18f, repeatPause);
                // Blend from the actual last pose back to the first/idle pose, rather
                // than snapping the last frame to the beginning on the next attack.
                SetPose(idleClip ? IdleState : ReadyState);
            }

            bool near=IsObsidian ? ObsidianContact(distance,contactDistance) : distance<=contactDistance+.02f && dy<=3f;
            bool exitRange=distance<=contactDistance+.55f && dy<=3.3f;
            bool lineClear=IsObsidian ? near && ObsidianClearLine() :
                exitRange && ClearLine(transform.position+Vector3.up*1.5f,
                    player.position+Vector3.up,player,transform);
            if(near && lineClear)
            {
                chaseSteering.Reset();
                FacePlayer(dir,dt);
                Move(Vector3.zero,0f,dt);
                if(near && lineClear && Time.time>=nextAttack && Vector3.Angle(transform.forward,dir)<=12f)
                {
                    attackState=PickAttack();hitSent=false;attackSeen=false;attackStart=Time.time;
                    animator.CrossFadeInFixedTime(attackState,.08f,0,0f);
                    poseState=attackState;
                    attacking=true;
                }
                else SetPose(idleClip?IdleState:ReadyState);
                return;
            }

            // Movement is independent of animation root motion. Follow the real player,
            // not the camera, even when a walking FBX has not been installed yet.
            runningGait=MobGait.Run(runningGait,distance,Mathf.Max(runDistance,contactDistance+2f));
            bool run=runningGait && (runClip || !walkClip);
            float speed = run ? runSpeed : walkSpeed;
            Vector3 step = ChooseStep(dir, dt, speed);
            // Stop at the desired gap; if LOS is blocked, allow a short approach
            // without crossing the player's capsule surface.
            float stopDistance = near ? ownRadius + targetRadius + Mathf.Max(0f, attackRange - 0.35f) : contactDistance;
            float travel = Mathf.Max(0f, distance - stopDistance);
            if (step.sqrMagnitude > 0.01f && dy <= 8f && travel > 0.01f)
            {
                if (run && runClip) SetPose(RunState);
                else if (walkClip) SetPose(WalkState);
                else SetPose(ReadyState); // No fake walking clip: movement still works.
                float moveSpeed=Mathf.Min(speed,travel/Mathf.Max(.0001f,dt));
                // Cached heading controls facing. Physical capsule sliding no
                // longer sets a new rotation from tiny displacement each frame.
                FacePlayer(step,dt);
                if(!CanStep(step,dt,speed))
                {
                    chaseSteering.Blocked(Time.time);
                    Move(Vector3.zero,0f,dt);
                    return;
                }
                Vector3 before=transform.position;
                Move(step,moveSpeed,dt);
                chaseSteering.Observe(step,transform.position-before,moveSpeed,dt,Time.time);
            }
            else
            {
                // Keep the previous orientation while genuinely blocked.
                // Turn toward the target only when we intentionally stop nearby.
                if(travel<=.01f)FacePlayer(dir,dt);
                SetPose(idleClip?IdleState:ReadyState);
                Move(Vector3.zero,0f,dt);
            }
        }

        bool ObsidianContact(float horizontalDistance,float contactDistance)
        {
            if(horizontalDistance>contactDistance+ObsidianContactTolerance)return false;
            if(!capsule || !capsule.enabled || !playerCapsule || !playerCapsule.enabled)return false;
            // Both actual body spans must overlap vertically; the enlarged
            // golem may not strike a player on an unrelated cave floor.
            Bounds a=capsule.bounds,b=playerCapsule.bounds;
            return a.min.y<=b.max.y && b.min.y<=a.max.y;
        }

        bool ObsidianClearLine()
        {
            if(!capsule || !playerCapsule)return false;
            // Raycast body-to-body, so a wall or ceiling between the fighters
            // blocks the attack even if they are close in the XZ plane.
            return ClearLine(capsule.bounds.center,playerCapsule.bounds.center,player,transform);
        }

        static float WorldRadius(CharacterController controller)
        {
            Vector3 scale = controller.transform.lossyScale;
            return controller.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        }

        void SetPose(int state)
        {
            if (poseState == state || !animator.HasState(0, state)) return;
            animator.CrossFadeInFixedTime(state, 0.12f, 0, 0f);
            poseState = state;
        }

        Vector3 ChooseStep(Vector3 dir,float dt,float speed)
        {
            probeDt=dt;probeSpeed=speed;
            if(steeringProbe==null)steeringProbe=ProbeStep;
            return chaseSteering.Choose(dir,Time.time,steeringProbe);
        }
        bool ProbeStep(Vector3 direction)=>CanStep(direction,probeDt,probeSpeed);

        bool CanStep(Vector3 dir, float dt, float speed)
        {
            if (dir.sqrMagnitude < 0.01f) return false;
            Vector3 p = transform.position;
            float look = Mathf.Max(0.7f, capsule.radius + speed * dt + 0.15f);
            if (!TryFloor(p + dir * look, 1.0f, 2.2f, player, transform, out _)) return false;
            Vector3 from = p + Vector3.up * Mathf.Max(0.7f, capsule.radius);
            return ClearLine(from, from + dir * look, player, transform);
        }

        void Move(Vector3 dir, float speed, float dt)
        {
            if (!capsule.enabled) return;
            if (capsule.isGrounded && vertical < 0f) vertical = -2f;
            vertical = Mathf.Max(-15f, vertical - 20f * dt);
            if (TryFloor(transform.position, 0.6f, 6f, player, transform, out _))
                capsule.Move((dir * speed + Vector3.up * vertical) * dt);
            else vertical = 0f;
        }

        public override void Hit(float multiplier=1f)
        {
            ApplyGolemDamage(Mathf.RoundToInt(PlayerStrikeDamage*Mathf.Clamp(multiplier,0f,Unlimited.Items.ItemCatalog.MantisCombatMultiplier)));
        }
        public override void HitMagic(int damage)=>ApplyGolemDamage(damage);
        void ApplyGolemDamage(int damage)
        {
            if(Health<=0||damage<=0)return;
            Health=Mathf.Max(0,Health-damage);
            if(Health==0)MobLodRuntime1198.WakeOnDeath11910(this);
            enraged=true;
            // Alert living golems directly within 5 metres, without hitting
            // them or chaining alerts to increasingly distant groups.
            foreach(var neighbor in FindObjectsByType<HumanoidGolemTest>(FindObjectsSortMode.None))
                if(neighbor && neighbor!=this && neighbor.Health>0 &&
                   (neighbor.transform.position-transform.position).sqrMagnitude<=25f)
                    neighbor.enraged=true;
            if (Health != 0) return;
            if(IsObsidian)Unlimited.Items.InventoryRuntime.DropMobLoot(Unlimited.Items.ItemId.LiquidObsidian,transform.position);
            else Unlimited.Items.InventoryRuntime.DropGolemLoot(transform.position);
            attacking=false;
            capsule.enabled=false;
            if(HasCustomState("Bloodstone_Death"))
            {
                animator.CrossFadeInFixedTime(DeathState,.08f,0,0f);
                poseState=DeathState;
                StartCoroutine(RemoveAfterDeath());
            }
            else Destroy(gameObject);
        }
        System.Collections.IEnumerator RemoveAfterDeath()
        {
            float deadline=Time.time+15f;
            while(animator && Time.time<deadline)
            {
                var state=animator.GetCurrentAnimatorStateInfo(0);
                if(state.fullPathHash==DeathState && state.normalizedTime>=1f)break;
                yield return null;
            }
            yield return new WaitForSeconds(2f);
            Destroy(gameObject);
        }
        float FootY()
        {
            float y=float.PositiveInfinity;
            if(leftFoot)y=Mathf.Min(y,leftFoot.position.y);
            if(rightFoot)y=Mathf.Min(y,rightFoot.position.y);
            return y;
        }
        void SnapGolemToFloor()
        {
            // Sample the settled pose in LateUpdate, not the bind pose or an intermediate
            // Animator.Update during the facing calibration. Measure in world coordinates.
            float foot=FootY();
            if(settleFrames>0)
            {
                using var calibration1195=Unlimited.DigTiming.Measure("1195.golemSoleCalibrate");
                settleFrames--;
                float low=float.PositiveInfinity, high=float.NegativeInfinity;
                var mesh=new Mesh();
                bool allSkinsSampled=true;
                try
                {
                    foreach(var skin in visualPivot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if(!skin.sharedMesh || MobLodRuntime1198.IsProxy(skin))continue;
                        using(Unlimited.DigTiming.Measure("1195.golemSoleBake"))
                        {
                            mesh.Clear();skin.BakeMesh(mesh,false);
                        }
                        Unlimited.DigTiming.Count("1195.golemSoleBakes",1);
                        using var vertices1195=Unlimited.DigTiming.Measure("1195.golemSoleVertices");
                        soleVertices1195.Clear();mesh.GetVertices(soleVertices1195);
                        Unlimited.DigTiming.Count("1195.golemSoleVertexCount",soleVertices1195.Count);
                        Matrix4x4 matrix=skin.transform.localToWorldMatrix;
                        foreach(var v in soleVertices1195)
                        {
                            float y=matrix.MultiplyPoint3x4(v).y;
                            low=Mathf.Min(low,y);high=Mathf.Max(high,y);
                        }
                    }
                }
                catch(System.Exception e) { allSkinsSampled=false;Debug.LogError("[HumanoidGolem] Foot calibration: "+e.Message,this); }
                finally { soleVertices1195.Clear();Destroy(mesh); }
                if(!float.IsInfinity(foot))
                {
                    float h=high-low;
                    float offset=foot-low;
                    // Reject implausible skin bounds instead of lowering the rig by metres.
                    if(h>capsule.height*.35f && h<capsule.height*2.1f && offset>-.05f && offset<capsule.height*.25f)
                    {
                        soleBelowFoot=Mathf.Max(0,offset);soleValid=true;
                        // The first plausible settled sample is enough. Retain
                        // the two existing retry opportunities for bad samples,
                        // but do not rebake the whole model after a valid one.
                        if(allSkinsSampled)
                        {
                            Unlimited.DigTiming.Count("1195.golemSolePassesAvoided",settleFrames);
                            settleFrames=0;
                        }
                    }
                    else if(!soleValid){soleBelowFoot=capsule.height*.045f;soleValid=true;}
                }
            }
            if(!soleValid || float.IsInfinity(foot) || float.IsNaN(foot))return;
            // Root is the bottom of the solid capsule. Never snap to a deeper cave layer.
            using var floor1195=Unlimited.DigTiming.Measure("1195.golemFloor");
            float floor=transform.position.y;
            if(TryFloor(transform.position,1.0f,.65f,player,transform,out var hit))
                floor=Mathf.Max(floor-.08f,hit.point.y);
            if(leftFoot && TryFloor(new Vector3(leftFoot.position.x,transform.position.y,leftFoot.position.z),1.0f,.65f,player,transform,out hit))
                floor=Mathf.Max(floor,hit.point.y);
            if(rightFoot && TryFloor(new Vector3(rightFoot.position.x,transform.position.y,rightFoot.position.z),1.0f,.65f,player,transform,out hit))
                floor=Mathf.Max(floor,hit.point.y);
            float delta=floor+.012f-(foot-soleBelowFoot);
            if(float.IsNaN(delta)||float.IsInfinity(delta))return;
            Vector3 p=visualPivot.position;p.y+=Mathf.Clamp(delta,-capsule.height,capsule.height);visualPivot.position=p;
        }
        protected override void LateUpdate()
        {
            using var profile1195=Unlimited.DigTiming.Measure("1195.golemLate");
            if (!initialized || !visualPivot || Health<=0) return;
            float targetYaw = poseState == WalkState ? walkYaw + walkingYawTrim :
                              poseState == RunState ? runYaw + walkingYawTrim : readyYaw;
            // Match the short animation crossfade without twisting bones or
            // modifying the player/collision root in LateUpdate.
            appliedYaw = Mathf.MoveTowardsAngle(appliedYaw, targetYaw, 720f * Time.deltaTime);
            ApplyVisualYaw(appliedYaw);
            // Keep the stand pose on the ground; do not cancel the jump in attack animation.
            if(!standStill && !attacking) SnapGolemToFloor();
        }
        protected override void OnDestroy() { }
    }
}
