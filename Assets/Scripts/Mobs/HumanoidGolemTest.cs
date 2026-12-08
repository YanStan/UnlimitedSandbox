using UnityEngine;

namespace Unlimited.Mobs
{
    // Shared hit-raycast contract: TestMonster. No player damage is applied.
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
        private float vertical, nextAttack;
        private bool initialized, attacking;
        private int settleFrames;
        private float soleBelowFoot;
        private bool soleValid;
        private Transform leftFoot, rightFoot;
        private int poseState;
        private static readonly int AttackState = Animator.StringToHash("Base Layer.JumpAttack");
        private static readonly int WalkState = Animator.StringToHash("Base Layer.ChaseWalk");
        private static readonly int RunState = Animator.StringToHash("Base Layer.ChaseRun");
        private static readonly int IdleState = Animator.StringToHash("Base Layer.ReadyIdle");
        private static readonly int ReadyState = Animator.StringToHash("Base Layer.ReadyPose");

        protected override void Awake()
        {
            capsule = GetComponent<CharacterController>();
            if (!animator || !animator.avatar || !animator.avatar.isValid || !animator.avatar.isHuman ||
                !animator.runtimeAnimatorController || !jumpAttack || !jumpAttack.humanMotion ||
                !animator.HasState(0, AttackState) || !animator.HasState(0, ReadyState))
            {
                Debug.LogError("[HumanoidGolem] Invalid Avatar/controller. Run Unlimited > Assets > Validate mob catalog.", this);
                enabled = false;
                return;
            }
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.speed = 1f;
        }

        public override void Initialize(Transform target)
        {
            player = target;
            playerCapsule = player ? player.GetComponent<CharacterController>() : null;
            if (playerCapsule && playerCapsule.enabled && capsule.enabled) Physics.IgnoreCollision(capsule, playerCapsule, false);
        }

        void InitializePose()
        {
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
            Debug.Log($"[HumanoidGolem] Facing calibration: ready={readyYaw:F1}, walk={walkYaw:F1}, run={runYaw:F1}; walking trim={walkingYawTrim:F1}. Attack={jumpAttack.length:F3}s; player damage=0.", this);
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
            float dt = Time.deltaTime;
            if (standStill)
            {
                attacking = false;
                SetPose(idleClip && animator.HasState(0, IdleState) ? IdleState : ReadyState);
                Move(Vector3.zero, 0f, dt);
                return;
            }
            Vector3 delta = player.position - transform.position;
            float dy = Mathf.Abs(delta.y);
            delta.y = 0f;
            float distance = delta.magnitude;
            Vector3 dir = distance > 0.01f ? delta / distance : transform.forward;

            // Never reset a playing attack with a wall-clock timer. Let Animator finish
            // the entire one-shot clip, including its recovery at normalizedTime == 1.
            if (attacking)
            {
                FacePlayer(dir, dt);
                var current = animator.GetCurrentAnimatorStateInfo(0);
                if (current.fullPathHash != AttackState || current.normalizedTime < 1f || animator.IsInTransition(0))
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

            // attackRange is now the horizontal free space between capsule surfaces,
            // not the distance between their transform origins.
            float ownRadius = WorldRadius(capsule);
            float targetRadius = playerCapsule ? WorldRadius(playerCapsule) : 0.35f;
            float contactDistance = ownRadius + targetRadius + Mathf.Max(0f, attackRange);
            bool near = distance <= contactDistance + 0.02f && dy <= 3f;
            bool clear = near && ClearLine(transform.position + Vector3.up * 1.5f,
                player.position + Vector3.up, player, transform);
            if (clear)
            {
                FacePlayer(dir, dt);
                Move(Vector3.zero, 0f, dt);
                if (Time.time >= nextAttack && Vector3.Angle(transform.forward, dir) <= 12f)
                {
                    // Start the full clip at zero. The short blend preserves continuity
                    // when coming from idle or from a walking pose.
                    animator.CrossFadeInFixedTime(AttackState, 0.08f, 0, 0f);
                    poseState = AttackState;
                    attacking = true;
                }
                else SetPose(idleClip ? IdleState : ReadyState);
                return;
            }

            // Movement is independent of animation root motion. Follow the real player,
            // not the camera, even when a walking FBX has not been installed yet.
            bool run = distance > Mathf.Max(runDistance, contactDistance + 2f) && (runClip || !walkClip);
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
                Vector3 before = transform.position;
                Move(step, Mathf.Min(speed, travel / Mathf.Max(0.0001f, dt)), dt);
                Vector3 actual = transform.position - before;
                actual.y = 0f;
                // CharacterController may slide along an obstacle, so the
                // actual displacement (not the target bearing) owns facing.
                if (actual.sqrMagnitude > 0.00000001f)
                    transform.rotation = Quaternion.LookRotation(actual.normalized, Vector3.up);
                else
                {
                    FacePlayer(step, dt);
                    SetPose(idleClip ? IdleState : ReadyState);
                }
            }
            else
            {
                FacePlayer(dir, dt);
                SetPose(idleClip ? IdleState : ReadyState);
                Move(Vector3.zero, 0f, dt);
            }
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

        Vector3 ChooseStep(Vector3 dir, float dt, float speed)
        {
            if (CanStep(dir, dt, speed)) return dir;
            foreach (float angle in Detours)
            {
                Vector3 side = Quaternion.Euler(0f, angle, 0f) * dir;
                if (CanStep(side, dt, speed)) return side;
            }
            return Vector3.zero;
        }
        private static readonly float[] Detours = { 40f, -40f, 75f, -75f, 105f, -105f };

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

        public override void Hit()
        {
            if (Health <= 0) return;
            Health--;
            Debug.Log("[HumanoidGolem] HP=" + Health, this);
            if (Health != 0) return;
            capsule.enabled = false;
            if (animator) animator.speed = 0f;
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
                settleFrames--;
                float low=float.PositiveInfinity, high=float.NegativeInfinity;
                var mesh=new Mesh();
                try
                {
                    foreach(var skin in visualPivot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if(!skin.sharedMesh)continue;
                        mesh.Clear();skin.BakeMesh(mesh,false);
                        foreach(var v in mesh.vertices)
                        {
                            float y=skin.transform.TransformPoint(v).y;
                            low=Mathf.Min(low,y);high=Mathf.Max(high,y);
                        }
                    }
                }
                catch(System.Exception e) { Debug.LogError("[HumanoidGolem] Foot calibration: "+e.Message,this); }
                finally { Destroy(mesh); }
                if(!float.IsInfinity(foot))
                {
                    float h=high-low;
                    float offset=foot-low;
                    // Reject implausible skin bounds instead of lowering the rig by metres.
                    if(h>capsule.height*.35f && h<capsule.height*2.1f && offset>-.05f && offset<capsule.height*.25f)
                    {soleBelowFoot=Mathf.Max(0,offset);soleValid=true;}
                    else if(!soleValid){soleBelowFoot=capsule.height*.045f;soleValid=true;}
                }
            }
            if(!soleValid || float.IsInfinity(foot) || float.IsNaN(foot))return;
            // Root is the bottom of the solid capsule. Never snap to a deeper cave layer.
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
            if (!initialized || !visualPivot) return;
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
