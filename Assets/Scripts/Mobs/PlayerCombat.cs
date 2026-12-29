using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using Unlimited.Items;

namespace Unlimited.Mobs
{
    [DisallowMultipleComponent, DefaultExecutionOrder(11000)]
    public sealed class PlayerCombat : MonoBehaviour
    {
        public const int MaxHealth=1000;
        public const float HealthRegenPerSecond=10f;
        private float regenerationRemainder;
        private CombatKnockback knockback;
        private CharacterController knockbackController;
        public const int MagmaDamagePerSecond=70, MagmaFireDamagePerSecond=40;
        public const float MagmaResidualFireSeconds=2f;
        private bool touchingMagma, magmaBurning;
        private float nextMagmaProbe, nextMagmaDamage, nextMagmaFireDamage, magmaBurnUntil;
        private CaveMobFire magmaFire;
        private readonly RaycastHit[] magmaGroundHits=new RaycastHit[16];
        public int Health { get; private set; }=MaxHealth;
        public bool CanBeHit => player && !player.IsFlying && !player.IsWaitingForWorld && Time.time>=protectedUntil;
        private global::PlayerController player;
        private global::LionGuardianPlayerVisual visual;
        private Camera cam;
        internal Camera GameplayCamera1197=>cam;
        private TestMonster target;
        // A queued swing must be authorized by this frame's desktop aim or
        // the consumed touch (including an explicit mobile lock).
        private TestMonster resolvedAttackTarget;
        private int resolvedAttackFrame=-1;
        // Mobile selection and the actual action share one result. Do not run
        // aim assist again on each frame of a timed mining tap.
        private TestMonster mobileTapTarget;
        private int mobileTapFrame=-1;
        private Ray mobileTapRay;
        private float mobileTapDistance;
        private readonly List<Renderer> mobileAimRenderers=new List<Renderer>(24);
        private static bool DesktopInput => global::DesktopPointerAim.IsDesktop;
        // Cached per input frame so attack, projectile and selection agree.
        private TestMonster clickedMob, desktopAimTarget;
        private Ray desktopAimRay;
        private float desktopAimDistance;
        private int desktopAimFrame=-1;
        private float protectedUntil;
        private float nextStaffShot, nextStaffBlockedNotice;
        private int lastStaffAttemptFrame=-1;
        public const int StaffDamage=1000;
        public const float StaffCooldown=.325f;
        public const float StaffRange=30f;
        public static bool StaffShotReady(int frame,int lastAttempt,float now,float nextShot)=>
            frame!=lastAttempt && now>=nextShot;
        public bool CanConsumeHealing=>player && !player.IsWaitingForWorld && Health<MaxHealth;
        internal void Heal(int amount)
        {
            if(!CanConsumeHealing || amount<=0)return;
            Health=Mathf.Min(MaxHealth,Health+amount);
            if(Health==MaxHealth)regenerationRemainder=0f;
        }
        // Independent of the terrain/brush update. Later terrain patches may
        // omit the old magic dispatch, and a world ray need not hit a diggable
        // collider at all. Touch input still uses the existing TryFireStaff
        // dispatch from HybridDensityPatchProbe, with its supplied tap ray.
        void HandleDesktopStaffInput()
        {
            if(Application.isMobilePlatform || global::MobileTouchControls.Active!=null ||
                InventoryRuntime.SelectedItem!=ItemId.OphanimStaff)return;
            var mouse=Mouse.current;
            if(mouse==null || (!mouse.leftButton.isPressed && !mouse.leftButton.wasPressedThisFrame) ||
                mouse.rightButton.isPressed || Unlimited.HybridWorld.GridBrush.BlocksDesktopClick())return;
            if(InventoryRuntime.BlocksWorldInput || Unlimited.RuntimePerformance.IsOpen)return;
            if(!player)player=GetComponent<global::PlayerController>();
            if(!cam && player)cam=player.GetComponentInChildren<Camera>();
            if(!cam)
            {
                StaffBlocked("No active player camera");
                return;
            }
            TryFireStaff(cam.ViewportPointToRay(new Vector3(.5f,.5f,0f)));
        }
        void StaffBlocked(string reason)
        {
            if(Time.unscaledTime<nextStaffBlockedNotice)return;
            nextStaffBlockedNotice=Time.unscaledTime+1f;
            Debug.LogWarning("[OphanimStaff] Cast blocked: "+reason,this);
            InventoryRuntime.CombatWarning("Staff: "+reason);
        }
        public bool TryFireStaff(Ray ray)
        {
            if(!ItemCatalog.IsStaff(InventoryRuntime.SelectedItem) || InventoryRuntime.BlocksWorldInput ||
                Unlimited.RuntimePerformance.IsOpen)return false;
            if(!player)player=GetComponent<global::PlayerController>();
            if(!player){StaffBlocked("Player controller missing");return false;}
            if(player.IsWaitingForWorld)return false;
            // Preserve the existing combat prohibition in creative flight;
            // make the rejection visible instead of silently doing nothing.
            if(player.IsFlying){StaffBlocked("Land before casting");return false;}
            if(!cam)cam=player.GetComponentInChildren<Camera>();
            TestMonster lockedMob;
            float aimDistance;
            if(DesktopInput)
            {
                if(!cam || !global::DesktopPointerAim.TryGetPosition(out _))return false;
                // Capture the exact same object AND hit distance as the HUD.
                // A second ray cannot substitute another creature for it.
                lockedMob=ResolveDesktopAim(out ray);
                aimDistance=desktopAimDistance;
            }
            else if(mobileTapFrame==Time.frameCount)
            {
                lockedMob=IsLiveMobileTarget(mobileTapTarget)?mobileTapTarget:null;
                ray=mobileTapRay;
                aimDistance=mobileTapDistance;
            }
            else lockedMob=Aim(ray,150f,out aimDistance);
            if(!StaffShotReady(Time.frameCount,lastStaffAttemptFrame,Time.time,nextStaffShot))return false;
            lastStaffAttemptFrame=Time.frameCount;
            if(ray.direction.sqrMagnitude<.00001f){StaffBlocked("Invalid aim ray");return false;}

            Vector3 muzzle=transform.position+Vector3.up*1.25f+transform.right*.25f;
            float aimRange=StaffRange+Vector3.Distance(ray.origin,muzzle);
            // Unselected shots remain straight. Selected shots store the
            // target identity and the clicked surface point in its own
            // coordinates, then follow the living model during flight.
            Vector3 aim=ray.GetPoint(lockedMob?aimDistance:Mathf.Min(aimDistance,aimRange));
            Vector3 dir=aim-muzzle;
            if(dir.sqrMagnitude<.001f)dir=ray.direction;

            // Spend a charge only after a projectile exists. The per-frame
            // guard still prevents the terrain and direct input paths from
            // each launching a shot for the same click.
            var bolt=MagicProjectile.FireStaff(this,muzzle,dir.normalized,StaffDamage,lockedMob,aim);
            if(!bolt)
            {
                nextStaffShot=Time.time+StaffCooldown;
                StaffBlocked("Fireball creation failed; see Console");
                return false;
            }
            if(!InventoryRuntime.TryWearSelectedTool(ItemId.OphanimStaff,out int remaining))
            {
                bolt.CancelStaffLaunch();
                nextStaffShot=Time.time+StaffCooldown;
                StaffBlocked("No selected staff charge");
                return false;
            }
            nextStaffShot=Time.time+StaffCooldown;
            if(!visual)visual=GetComponent<global::LionGuardianPlayerVisual>();
            if(visual)visual.RequestStaffCast();
            else Debug.LogWarning("[OphanimStaff] Cast animation component missing",this);
            Debug.Log($"[OphanimStaff] Fired; target={(lockedMob?lockedMob.DisplayName:"free shot")}; durability={remaining}; range={StaffRange}m; damage={StaffDamage}",this);
            return true;
        }
        internal void StaffImpact(TestMonster mob,Vector3 origin,int damage)
        {
            if(!mob || mob.Health<=0)return;
            int before=mob.Health;
            string enemyName=mob.DisplayName;
            mob.HitMagic(damage);
            int after=mob?mob.Health:0;
            Debug.Log($"[OphanimStaff] Hit {enemyName}: HP {before} -> {after}",this);
            if(mob && mob.Health>0)mob.ReceiveKnockback(origin);
        }
        private static PlayerCombat active;
        private Material outlineMaterial;
        private readonly List<Renderer> outlined=new List<Renderer>();
        private readonly RaycastHit[] aimHits=new RaycastHit[64];
        private GUIStyle label;
        private Texture2D shieldIcon;
        public void Setup(global::PlayerController owner,Camera camera,global::LionGuardianPlayerVisual avatar)
        {
            player=owner;cam=camera;visual=avatar;active=this;
            knockbackController=GetComponent<CharacterController>();
            outlineMaterial=Resources.Load<Material>("Unlimited/BloodstoneOutline");
        }
        // Sole calculation for all incoming damage (melee and projectiles).
        public static int CalculateReceivedDamage(int rawDamage,int armorPercent)=>CalculateReceivedDamage(rawDamage,(float)armorPercent);
        public static int CalculateReceivedDamage(int rawDamage,float armorPercent)
        {
            if(rawDamage<=0)return 0;
            float remainingPercent=100f-Mathf.Clamp(armorPercent,0f,100f);
            if(remainingPercent==0)return 0;
            return System.Math.Max(1,(int)System.Math.Round(rawDamage*(double)remainingPercent/100.0));
        }

        public void TakeDamage(int damage)=>TakeDamage(damage,null);
        public void TakeDamage(int damage,Vector3? attackerPosition)
        {
            if(!CanBeHit || damage<=0)return;

            // 1. Snapshot protection BEFORE the strike wears or breaks armor.
            float protection=InventoryRuntime.ArmorProtectionExact;
            // 2. Reduce the raw attack by that percentage; only then reduce HP.
            int received=CalculateReceivedDamage(damage,protection);
            ApplyHealthDamage(received,true,attackerPosition);
        }

        // Heat is direct environmental HP damage, not a physical mob strike:
        // no armor protection, durability loss or combat knockback.
        void TakeMagmaDamage(int damage)
        {
            if(CanBeHit && damage>0)ApplyHealthDamage(damage,false,null);
        }
        void ApplyHealthDamage(int received,bool wearArmor,Vector3? attackerPosition)
        {
            Health=Mathf.Max(0,Health-received);
            // Every equipped piece loses durability after protecting a normal hit.
            if(wearArmor)InventoryRuntime.WearEquippedArmor();
            if(Health==0)
            {
                // Temporarily retain the inventory according to the inventory
                // death rule. Block further hits during respawn.
                protectedUntil=Time.time+5f;
                knockback.Clear();
                ResetMagmaStatus();
                InventoryRuntime.DropAllOnDeath(transform.position);
                Health=MaxHealth;
                regenerationRemainder=0f;
                player.TeleportHome();
            }
            else if(attackerPosition.HasValue)ReceiveKnockback(attackerPosition.Value);
        }
        void ResetMagmaStatus()
        {
            touchingMagma=false;nextMagmaProbe=0;
            nextMagmaDamage=nextMagmaFireDamage=magmaBurnUntil=0f;
            if(magmaBurning && magmaFire)magmaFire.SetBurning(false,knockbackController);
            magmaBurning=false;
        }

        bool MagmaUnderFoot(Vector3 foot)
        {
            // Select only the actual nearest supporting surface, not a magma
            // floor through a player-built bridge or another collider.
            int n=Physics.RaycastNonAlloc(foot+Vector3.up*.35f,Vector3.down,magmaGroundHits,.53f,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            if(n==magmaGroundHits.Length)return false;
            float nearest=float.PositiveInfinity;
            RaycastHit ground=default;
            for(int i=0;i<n;i++)
            {
                var hit=magmaGroundHits[i];
                if(!hit.collider || hit.collider.transform==transform || hit.collider.transform.IsChildOf(transform))continue;
                if(hit.distance>=nearest)continue;
                nearest=hit.distance;ground=hit;
            }
            return ground.collider && ground.normal.y>.35f &&
                Unlimited.HybridWorld.WorldOre.IsMagmaAtHit(ground);
        }
        bool StandingOnMagma()
        {
            if(!knockbackController || !knockbackController.enabled || !knockbackController.isGrounded)return false;
            Bounds b=knockbackController.bounds;
            Vector3 foot=new Vector3(b.center.x,b.min.y,b.center.z);
            if(!Unlimited.HybridWorld.WorldOre.MayHaveMagma(foot))return false;
            if(MagmaUnderFoot(foot))return true;
            // Small footprint test catches stepping onto the edge of a patch.
            float x=b.extents.x*.60f,z=b.extents.z*.60f;
            return MagmaUnderFoot(foot+new Vector3(x,0,0)) ||
                   MagmaUnderFoot(foot-new Vector3(x,0,0)) ||
                   MagmaUnderFoot(foot+new Vector3(0,0,z)) ||
                   MagmaUnderFoot(foot-new Vector3(0,0,z));
        }
        void TickMagma()
        {
            if(!CanBeHit || Unlimited.WorldStartupGate.Loading || !knockbackController || !knockbackController.enabled)
            {ResetMagmaStatus();return;}
            float now=Time.time;
            // No per-frame geometry scan. Shallow terrain uses just the
            // existing cached height atlas and skips all physics probes.
            if(now>=nextMagmaProbe)
            {
                nextMagmaProbe=now+.1f;
                bool contact=StandingOnMagma();
                if(contact && !touchingMagma)nextMagmaDamage=now+1f;
                touchingMagma=contact;
                if(touchingMagma)
                {
                    magmaBurnUntil=now+MagmaResidualFireSeconds;
                    if(!magmaBurning)
                    {
                        magmaBurning=true;nextMagmaFireDamage=now+1f;
                        if(!magmaFire)magmaFire=GetComponent<CaveMobFire>();
                        if(!magmaFire)magmaFire=gameObject.AddComponent<CaveMobFire>();
                        magmaFire.SetBurning(true,knockbackController);
                    }
                }
            }
            if(touchingMagma && now>=nextMagmaDamage)
            {
                nextMagmaDamage=now+1f;
                TakeMagmaDamage(MagmaDamagePerSecond);
                if(!CanBeHit)return; // death/reset may have occurred
            }
            if(magmaBurning)
            {
                if(!touchingMagma && now>=magmaBurnUntil)
                {
                    magmaBurning=false;
                    if(magmaFire)magmaFire.SetBurning(false,knockbackController);
                }
                else if(now>=nextMagmaFireDamage)
                {
                    nextMagmaFireDamage=now+1f;
                    TakeMagmaDamage(MagmaFireDamagePerSecond);
                }
            }
        }

        // The legacy creatures' attack-contact events still have no damage,
        // but their actual connected strikes now push the player too.
        internal void ReceiveKnockback(Vector3 attackerPosition)
        {
            if(CanBeHit && knockbackController && knockbackController.enabled)
                knockback.Push(transform,attackerPosition);
        }
        void Update()
        {
        using var startupPhase72=Unlimited.WorldStartupGate.Loading?Unlimited.StartupDiagnostics.Measure("PlayerCombat.Update",false):default;

            // Do not put input after the knockback/health guard: those
            // conditions are unrelated to an accepted staff cast.
            HandleDesktopStaffInput();
            TickMagma();
            // PlayerController moves first; apply the impulse before the
            // avatar/camera LateUpdate so they follow the same position.
            if(!CanBeHit || !knockbackController || !knockbackController.enabled)
            {knockback.Clear();return;}
            knockback.Step(knockbackController,Time.deltaTime);
        }
        static float WeaponMultiplier(Unlimited.Items.ItemId item)
        {
            switch(Unlimited.Items.ItemCatalog.ToolShape(item)) {
                case Unlimited.Items.ItemId.FlintSword:return 1f;
                case Unlimited.Items.ItemId.FlintAxe:return .7f;
                case Unlimited.Items.ItemId.FlintPickaxe:return .5f;
                case Unlimited.Items.ItemId.FlintShovel:return .3f;
                case Unlimited.Items.ItemId.FlintHoe:return .3f;
                default:return 0f;
            }
        }
        public static bool RequireWeapon()
        {
            if(Unlimited.Items.ItemCatalog.IsTool(Unlimited.Items.InventoryRuntime.SelectedItem))return true;
            Unlimited.Items.InventoryRuntime.CombatWarning("You cannot attack a mob with your bare hands!");
            return false;
        }
        // Called once by the player visual at the animation contact phase.
        public bool Strike(TestMonster mob)
        {
            if(!player || player.IsWaitingForWorld || player.IsFlying || !mob || mob.Health<=0 ||
                Unlimited.Items.InventoryRuntime.IsOpen || Unlimited.RuntimePerformance.IsOpen)return false;
            if(ItemCatalog.IsStaff(InventoryRuntime.SelectedItem)||!RequireWeapon())return false;
            if(!ReachableCombatTarget(mob))return false;
            // The target was captured at click / start of this swing.
            // Later cursor motion must not cancel or redirect an accepted
            // attack. ReachableCombatTarget still checks distance and walls
            // at the authored impact phase.
            var item=InventoryRuntime.SelectedItem;
            float multiplier=WeaponMultiplier(item)*ItemCatalog.ToolCombatMultiplier(item);
            int before=mob.Health;mob.Hit(multiplier);
            if(mob.Health>=before && multiplier>=1f)return false;
            if(mob && mob.Health>0)mob.ReceiveKnockback(transform.position);
            Unlimited.Items.InventoryRuntime.WearSelectedTool();
            return true;
        }
        TestMonster Aim(Ray ray)=>Aim(ray,150f,out _);
        TestMonster Aim(Ray ray,float range,out float nearest)=>Aim(ray,range,out nearest,out _);
        // Also expose the closest physical obstruction from this same ray.
        // Desktop callers discard it; mobile needs it to recognize a directly
        // tapped mechanism before any enemy aim assist or old target fallback.
        TestMonster Aim(Ray ray,float range,out float nearest,out Collider nearestCollider)
        {
            nearestCollider=null;
            int n=Physics.RaycastNonAlloc(ray,aimHits,range,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            RaycastHit[] hits=aimHits;
            if(n==aimHits.Length){hits=Physics.RaycastAll(ray,range,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);n=hits.Length;}
            nearest=range;
            TestMonster result=null;
            for(int i=0;i<n;i++)
            {
                var h=hits[i];
                if(!h.collider || h.collider.transform.IsChildOf(transform) || h.distance>=nearest)continue;
                var candidate=h.collider.GetComponentInParent<TestMonster>();
                // The jellyfish's stable physical controller is independent
                // of the visible animated mesh. Its actual triangles are
                // compared separately against the nearest solid obstruction.
                if(candidate && (candidate.Health<=0 ||
                   InspectionGroundAnchor.UsesVisualJellyfishAim(candidate)))continue;
                nearest=h.distance;result=candidate;nearestCollider=h.collider;
            }
            var jellyfish=InspectionGroundAnchor.AimJellyfish(ray,nearest,out float distance,0f,!result);
            if(jellyfish){nearest=distance;result=jellyfish;nearestCollider=null;}
            return result && result.Health>0 && result.gameObject.activeInHierarchy?result:null;
        }
        public static void ClearHeldAttackTarget()
        {
            if(active){active.resolvedAttackTarget=null;active.resolvedAttackFrame=-1;}
        }
        bool ReachableCombatTarget(TestMonster mob)
        {
            if(!mob || mob.Health<=0 || !mob.gameObject.activeInHierarchy)return false;
            Vector3 origin=transform.position+Vector3.up*.9f;
            if(mob.IsJellyfish)
            {
                var capsule=mob.GetComponent<CharacterController>();
                if(!capsule || !capsule.enabled)return false;
                // Weapon reach follows the visible umbrella, not the fixed
                // locomotion capsule. Do not mutate physics to match a pose.
                var ground=mob.GetComponent<InspectionGroundAnchor>();
                if(ground && ground.TryJellyfishAimBounds(out Bounds visualBounds))
                {
                    Vector3 visiblePoint=mob.transform.TransformPoint(
                        visualBounds.ClosestPoint(mob.transform.InverseTransformPoint(origin)));
                    Vector3 visibleGap=visiblePoint-origin;
                    return visibleGap.sqrMagnitude<=12.25f && Mathf.Abs(visibleGap.y)<=2f &&
                        TestMonster.ClearLine(origin,visiblePoint,transform,mob.transform);
                }
                Vector3 center=capsule.transform.TransformPoint(capsule.center);
                float radius=capsule.radius;
                float stem=Mathf.Max(0f,capsule.height*.5f-radius);
                Vector3 axis=center+Vector3.up*Mathf.Clamp(origin.y-center.y,-stem,stem);
                Vector3 offset=origin-axis;
                Vector3 point=offset.sqrMagnitude<=radius*radius?origin:axis+offset.normalized*radius;
                Vector3 gap=point-origin;
                return gap.sqrMagnitude<=12.25f && Mathf.Abs(gap.y)<=2f &&
                    TestMonster.ClearLine(origin,point,transform,mob.transform);
            }
            Vector3 d=mob.transform.position-transform.position;
            return d.sqrMagnitude<=12.25f && Mathf.Abs(d.y)<=2f &&
                TestMonster.ClearLine(origin,mob.transform.position+Vector3.up*.9f,transform,mob.transform);
        }
        private TestMonster ResolveDesktopAim(out Ray ray)
        {
            if(desktopAimFrame==Time.frameCount)
            {
                ray=desktopAimRay;
                return desktopAimTarget && desktopAimTarget.Health>0 ? desktopAimTarget:null;
            }
            ray=cam.ViewportPointToRay(new Vector3(.5f,.5f,0f));
            var mouse=Mouse.current;
            bool valid=mouse!=null && !InventoryRuntime.BlocksWorldInput &&
                !Unlimited.HybridWorld.GridBrush.BlocksDesktopClick() &&
                !mouse.rightButton.isPressed;
            bool pressed=valid && mouse.leftButton.wasPressedThisFrame;
            bool freeLook=mouse!=null && !mouse.leftButton.isPressed &&
                mouse.delta.ReadValue().sqrMagnitude>.0001f;
            TestMonster result=null;
            float aimDistance=150f;
            if(!valid || (!pressed && freeLook))clickedMob=null;

            if(pressed)
            {
                // Exact click first, even if a different creature is centered.
                clickedMob=null;
                if(global::DesktopPointerAim.TryGetRay(cam,out Ray clickRay))
                {
                    clickedMob=Aim(clickRay,150f,out aimDistance);
                    if(clickedMob){result=clickedMob;ray=clickRay;}
                }
            }
            else if(clickedMob)
            {
                // Do not keep a stale or occluded creature selected. Clicking
                // another mob is the only way to create a new side override.
                // A held click can repeat on that same visible creature.
                if(global::DesktopPointerAim.TryGetRay(cam,out Ray clickRay) &&
                    Aim(clickRay,150f,out aimDistance)==clickedMob)
                {result=clickedMob;ray=clickRay;}
                else clickedMob=null;
            }

            // An empty click does not prevent the normal central attack;
            // mere hover over a side mob never steals central selection.
            if(!result)result=Aim(ray,150f,out aimDistance);
            desktopAimFrame=Time.frameCount;desktopAimTarget=result;desktopAimRay=ray;desktopAimDistance=aimDistance;
            return result;
        }
        public TestMonster ResolveAttackTarget(Ray worldRay,Ray screenRay,bool pressed,TestMonster direct)
        {
            // Desktop aim is unchanged. Mobile attacks are authorized only
            // by a fresh consumed tap; timed mining cannot retarget itself.
            if(pressed && visual)visual.ClearQueuedMobClick();
            resolvedAttackFrame=Time.frameCount;
            resolvedAttackTarget=DesktopInput
                ? (cam && !InventoryRuntime.BlocksWorldInput ? ResolveDesktopAim(out _):null)
                : (pressed && mobileTapFrame==Time.frameCount && IsLiveMobileTarget(mobileTapTarget)?mobileTapTarget:null);
            return resolvedAttackTarget;
        }
        public bool CanQueueAttackTarget(TestMonster mob)
        {
            // Also guards legacy brush-hit fallbacks in the terrain input
            // route, without changing any brush/build code or reach values.
            return mob && mob.Health>0 && resolvedAttackFrame==Time.frameCount && resolvedAttackTarget==mob;
        }
        bool IsLiveMobileTarget(TestMonster mob)
        {
            if(!mob || mob.Health<=0 || !mob.gameObject.activeInHierarchy)return false;
            float radius=WorldMobStreaming.LoadRadiusFor(mob.gameObject.name);
            return (mob.transform.position-transform.position).sqrMagnitude<=radius*radius;
        }
        // Render bounds include displaced/animated models (not just a small
        // locomotion capsule). The reused list is populated only on a tap.
        bool MobileAimBounds(TestMonster mob,out Bounds bounds)
        {
            bounds=default;
            mobileAimRenderers.Clear();
            mob.GetComponentsInChildren<Renderer>(false,mobileAimRenderers);
            bool found=false;
            foreach(var r in mobileAimRenderers)
            {
                if(!r || !r.enabled || MobRenderDiagnostics1196.GameplayHidden(r) || MobLodRuntime1198.IsProxy(r) || r.name=="TargetOutline" ||
                   (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)))continue;
                Bounds partBounds=MobLodRuntime1198.GameplayBounds11910(r);
                if(found)bounds.Encapsulate(partBounds);
                else {bounds=partBounds;found=true;}
            }
            mobileAimRenderers.Clear();
            if(found)return true;
            var controller=mob.GetComponent<CharacterController>();
            if(!controller || !controller.enabled)return false;
            bounds=controller.bounds;
            return true;
        }
        // Touch tolerance is in screen pixels and scales with resolution.
        // Compare distance to the projected silhouette envelope, NOT to a
        // fixed world-space sphere which misses distant, small enemies.
        bool MobileScreenBounds(Bounds bounds,out Rect screen)
        {
            Vector2 lo=new Vector2(float.PositiveInfinity,float.PositiveInfinity);
            Vector2 hi=new Vector2(float.NegativeInfinity,float.NegativeInfinity);
            bool seen=false;
            for(int i=0;i<8;i++)
            {
                Vector3 p=cam.WorldToScreenPoint(bounds.center+Vector3.Scale(bounds.extents,
                    new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1)));
                if(p.z<=cam.nearClipPlane)continue;
                lo=Vector2.Min(lo,new Vector2(p.x,p.y));
                hi=Vector2.Max(hi,new Vector2(p.x,p.y));
                seen=true;
            }
            screen=seen?Rect.MinMaxRect(lo.x,lo.y,hi.x,hi.y):default;
            return seen && screen.Overlaps(cam.pixelRect);
        }
        bool MobileVisiblePoint(TestMonster mob,Bounds bounds,Vector3 cameraOrigin,out Vector3 point)
        {
            point=bounds.center;
            // Do not snap through the ground, walls, or other creatures.
            // The exact hit path can still select a partially visible mob.
            return cam.WorldToScreenPoint(point).z>cam.nearClipPlane &&
                TestMonster.ClearLine(cameraOrigin,point,transform,mob.transform);
        }
        TestMonster AssistedMobileAim(Vector2 position,Ray ray,out Vector3 aimPoint)
        {
            aimPoint=default;
            float radius=Mathf.Clamp(Mathf.Min(cam.pixelWidth,cam.pixelHeight)*.065f,24f,105f);
            float bestGap=radius*radius, bestCenter=float.PositiveInfinity, bestDepth=float.PositiveInfinity;
            TestMonster best=null;
            // Active streamed monsters only. This unsorted lookup happens
            // on a missed fresh tap, never per frame or during mining.
            foreach(var mob in FindObjectsByType<TestMonster>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))
            {
                if(!IsLiveMobileTarget(mob) || !MobileAimBounds(mob,out Bounds bounds) ||
                    !MobileScreenBounds(bounds,out Rect projected))continue;
                Vector2 near=new Vector2(Mathf.Clamp(position.x,projected.xMin,projected.xMax),
                    Mathf.Clamp(position.y,projected.yMin,projected.yMax));
                float gap=(position-near).sqrMagnitude;
                if(gap>bestGap)continue;
                Vector3 centerProjection=cam.WorldToScreenPoint(bounds.center);
                float centerGap=(position-new Vector2(centerProjection.x,centerProjection.y)).sqrMagnitude;
                float depth=centerProjection.z;
                if(best && Mathf.Approximately(gap,bestGap) &&
                   (centerGap>bestCenter || (Mathf.Approximately(centerGap,bestCenter) && depth>=bestDepth)))continue;
                if(!MobileVisiblePoint(mob,bounds,ray.origin,out Vector3 point))continue;
                best=mob;bestGap=gap;bestCenter=centerGap;bestDepth=depth;aimPoint=point;
            }
            return best;
        }
        public InventoryPlacedBlock PrepareMobileTap(Ray screenRay,Vector2 position,bool allowLockedFallback=true)
        {
            mobileTapFrame=Time.frameCount;
            mobileTapRay=screenRay;
            mobileTapTarget=null;
            mobileTapDistance=150f;
            if(!cam || DesktopInput || InventoryRuntime.BlocksWorldInput || Unlimited.RuntimePerformance.IsOpen)return null;
            if(visual)visual.ClearQueuedMobClick();
            // A real hit wins over assist, regardless of the previous lock.
            TestMonster mob=Aim(screenRay,150f,out mobileTapDistance,out Collider nearestCollider);
            // An exact visible mechanism beats approximate aim and the old
            // lock. A living mob in front of it still wins the real ray.
            if(!mob && nearestCollider)
            {
                var mechanism=nearestCollider.GetComponentInParent<InventoryPlacedBlock>();
                if(InventoryRuntime.IsInteractiveMechanism(mechanism))return mechanism;
            }
            Vector3 aimPoint=screenRay.GetPoint(mobileTapDistance);
            if(!IsLiveMobileTarget(mob))
                mob=AssistedMobileAim(position,screenRay,out aimPoint);

            if(!mob && allowLockedFallback)
            {
                // Empty sword/staff taps continue to use the highlighted
                // target if it is still on-screen and accessible. Other
                // tools remain free to mine exactly where the user tapped.
                var item=InventoryRuntime.SelectedItem;
                bool sword=global::PlayerActionRouting.IsSword(item),staff=ItemCatalog.IsStaff(item);
                if((sword||staff) && IsLiveMobileTarget(target) &&
                    MobileAimBounds(target,out Bounds bounds) && MobileScreenBounds(bounds,out _) &&
                    MobileVisiblePoint(target,bounds,screenRay.origin,out Vector3 lockedPoint) &&
                    (sword?ReachableCombatTarget(target):
                        (lockedPoint-transform.position).sqrMagnitude<=StaffRange*StaffRange))
                {
                    mob=target;
                    aimPoint=lockedPoint;
                }
            }
            if(!mob)return null; // keep the visible selection, not an attack authorization
            mobileTapTarget=mob;
            Vector3 direction=aimPoint-screenRay.origin;
            if(direction.sqrMagnitude>.000001f)
            {
                mobileTapDistance=direction.magnitude;
                mobileTapRay=new Ray(screenRay.origin,direction/mobileTapDistance);
            }
            Select(mob);
            return null;
        }
        // Kept for legacy mobile callers. The current input route prepares
        // the tap directly when it is consumed, not on pointer-up as well.
        public static bool SelectMobileTap(Vector2 position)
        {
            if(!active || !active.cam || InventoryRuntime.BlocksWorldInput || Unlimited.RuntimePerformance.IsOpen)return false;
            active.PrepareMobileTap(active.cam.ScreenPointToRay(position),position);
            return active.mobileTapTarget;
        }
        public static void ClearMobileLock()
        {
            if(!active || DesktopInput)return;
            if(active.visual)active.visual.ClearQueuedMobClick();
            active.ClearTarget();
        }
        public void ClearTarget()
        {
            resolvedAttackTarget=null;resolvedAttackFrame=-1;
            mobileTapTarget=null;mobileTapFrame=-1;
            clickedMob=null;desktopAimTarget=null;desktopAimFrame=-1;
            Select(null);
        }
        void Select(TestMonster mob)
        {
            if(target==mob && (mob || outlined.Count==0))return;
            foreach(var r in outlined)if(r){r.enabled=false;Destroy(r.gameObject);}
            outlined.Clear();target=mob;
            if(!target || !outlineMaterial)return;
            foreach(var original in target.GetComponentsInChildren<Renderer>(false))
            {
                if(!original.enabled || MobLodRuntime1198.IsProxy(original) || MobRenderDiagnostics1196.GameplayHidden(original))continue;
                var child=new GameObject("TargetOutline");
                child.layer=original.gameObject.layer;child.transform.SetParent(original.transform,false);
                Renderer r=null;Mesh mesh=null;
                if(original is SkinnedMeshRenderer skin && skin.sharedMesh)
                {
                    var output=child.AddComponent<SkinnedMeshRenderer>();
                    output.sharedMesh=mesh=skin.sharedMesh;output.bones=skin.bones;output.rootBone=skin.rootBone;
                    output.localBounds=MobLodRuntime1198.GameplayLocalBounds11910(skin);
                    output.updateWhenOffscreen=true;output.quality=skin.quality;
                    r=output;
                }
                else if(original is MeshRenderer && original.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh)
                {
                    child.AddComponent<MeshFilter>().sharedMesh=mesh=filter.sharedMesh;r=child.AddComponent<MeshRenderer>();
                }
                if(!r){Destroy(child);continue;}
                var materials=new Material[mesh.subMeshCount];for(int i=0;i<materials.Length;i++)materials[i]=outlineMaterial;
                r.sharedMaterials=materials;r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;
                outlined.Add(r);
                MobRenderDiagnostics1196.RegisterOutline(r);
            }
        }
        // Accumulate fractional HP so regeneration is independent of FPS.
        void RegenerateHealth()
        {
            if(!player || player.IsWaitingForWorld || Health>=MaxHealth)
            {
                regenerationRemainder=0f;
                return;
            }
            regenerationRemainder+=Time.deltaTime*HealthRegenPerSecond;
            int amount=Mathf.FloorToInt(regenerationRemainder);
            if(amount<=0)return;
            regenerationRemainder-=amount;
            Health=Mathf.Min(MaxHealth,Health+amount);
            if(Health==MaxHealth)regenerationRemainder=0f;
        }
        void LateUpdate()
        {
            using var profile1195=Unlimited.DigTiming.Measure("1195.playerCombatLate");
        using var startupPhase72=Unlimited.WorldStartupGate.Loading?Unlimited.StartupDiagnostics.Measure("PlayerCombat.LateUpdate",false):default;

            RegenerateHealth();
            if(!cam || !player)return;
            if(Unlimited.Items.InventoryRuntime.IsOpen || Unlimited.RuntimePerformance.IsOpen || player.IsWaitingForWorld)
            {ClearTarget();return;}
            if(target && (target.Health<=0 || !target.gameObject.activeInHierarchy || Vector3.Distance(transform.position,target.transform.position)>WorldMobStreaming.LoadRadiusFor(target.gameObject.name)))ClearTarget();
            if(!DesktopInput && !target && outlined.Count>0)ClearTarget();
            if(DesktopInput)
            {
                // One resolution per input frame: exactly the same selection
                // authorizes the attack, HUD and outline. With no action,
                // evaluate the final rendered camera in LateUpdate.
                if(!Application.isFocused){ClearTarget();return;}
                using(Unlimited.DigTiming.Measure("1195.desktopAimLate"))Select(ResolveDesktopAim(out _));
            }
        }
        void OnGUI()
        {
            if(Unlimited.WorldStartupGate.Loading || !cam || !player || Unlimited.Items.InventoryRuntime.IsOpen || Unlimited.RuntimePerformance.IsOpen)return;
            if(label==null)label=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,fontSize=16,fontStyle=FontStyle.Bold,normal={textColor=Color.white}};
            float scale=Mathf.Clamp(Screen.height/900f,.65f,1.5f);
            float w=230*scale,h=22*scale;
            float x=(Screen.width-w)*.5f;
            float armorHeight=18f*scale;
            DrawArmorBar(new Rect(x,8,w,armorHeight),InventoryRuntime.ArmorProtectionExact,scale);
            DrawBar(new Rect(x,8+armorHeight+3f*scale,w,h),Health,MaxHealth,"HP",scale);
            // OphanimStaff is currently the only ranged player weapon.
            // Draw independent of target health/selection; center is fixed.
            if(DesktopInput && ItemCatalog.IsStaff(InventoryRuntime.SelectedItem))
                DrawRangedCrosshair(scale);
            if(!target || target.Health<=0)return;
            var capsule=target.GetComponent<CharacterController>();
            float height=capsule?capsule.height:2f;
            Vector3 anchor=target.transform.position+Vector3.up*(height+.35f);
            if(target.IsJellyfish && capsule && capsule.enabled)
            {
                var ground=target.GetComponent<InspectionGroundAnchor>();
                if(ground && ground.TryJellyfishAimBounds(out Bounds visualBounds))
                    anchor=target.transform.TransformPoint(new Vector3(visualBounds.center.x,visualBounds.max.y+.25f,visualBounds.center.z));
                else
                {
                    var bounds=capsule.bounds;
                    anchor=new Vector3(bounds.center.x,bounds.max.y+.25f,bounds.center.z);
                }
            }
            Vector3 position=cam.WorldToScreenPoint(anchor);
            float bw=190*scale,bh=20*scale;
            if(target.IsJellyfish && position.z>0f)
            {
                // Keep the selected jellyfish's bar visible at close range,
                // even if the top of the umbrella is above the viewport.
                position.x=Mathf.Clamp(position.x,bw*.5f,Screen.width-bw*.5f);
                position.y=Mathf.Clamp(position.y,bh,Screen.height-bh-24f*scale);
            }
            if(position.z<=0 || position.x<0 || position.x>Screen.width || position.y<0 || position.y>Screen.height)return;
            int max=target.MaxHitPoints;
            string name=target.DisplayName;
            var targetBar=new Rect(position.x-bw*.5f,Screen.height-position.y-bh,bw,bh);
            DrawBar(targetBar,target.Health,max,name,scale);
            if(!DesktopInput)
            {
                // Clear lock feedback even on a small screen or if the
                // outline shader is unavailable on the Android GPU.
                Color old=GUI.color;
                GUI.color=new Color(1f,.12f,.12f,1f);
                float t=Mathf.Max(2f,2f*scale);
                GUI.DrawTexture(new Rect(targetBar.x-t,targetBar.y-t,targetBar.width+2*t,t),Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(targetBar.x-t,targetBar.yMax,targetBar.width+2*t,t),Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(targetBar.x-t,targetBar.y,t,targetBar.height),Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(targetBar.xMax,targetBar.y,t,targetBar.height),Texture2D.whiteTexture);
                GUI.color=old;
            }
        }
        void DrawRangedCrosshair(float scale)
        {
            Vector2 center=cam.pixelRect.center;
            float x=Mathf.Round(center.x),y=Mathf.Round(Screen.height-center.y);
            float arm=Mathf.Max(7f,Mathf.Round(10f*scale));
            float t=Mathf.Max(2f,Mathf.Round(2f*scale));
            Color old=GUI.color;
            GUI.color=new Color(.02f,.07f,.16f,.9f);
            GUI.DrawTexture(new Rect(x-arm-1f,y-t*.5f-1f,arm*2f+2f,t+2f),Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(x-t*.5f-1f,y-arm-1f,t+2f,arm*2f+2f),Texture2D.whiteTexture);
            GUI.color=new Color(.16f,.57f,1f,1f);
            GUI.DrawTexture(new Rect(x-arm,y-t*.5f,arm*2f,t),Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(x-t*.5f,y-arm,t,arm*2f),Texture2D.whiteTexture);
            GUI.color=old;
        }
        // A small generated shield mask avoids relying on emoji glyphs
        // or adding a separate texture asset to the mobile build.
        Texture2D ShieldIcon()
        {
            if(shieldIcon)return shieldIcon;
            const int n=24;
            shieldIcon=new Texture2D(n,n,TextureFormat.RGBA32,false)
                {name="Armor shield",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            var pixels=new Color32[n*n];
            for(int y=0;y<n;y++)for(int x=0;x<n;x++)
            {
                float px=Mathf.Abs((x+.5f)/n-.5f),py=(y+.5f)/n;
                float width=py<.1f?0f:py<.48f?Mathf.Lerp(.03f,.39f,(py-.1f)/.38f):.39f;
                if(py<=.92f && px<=width && py>=.10f)
                {
                    bool border=px>width-.055f || py>.86f || py<.18f;
                    pixels[y*n+x]=border?new Color32(205,237,255,255):new Color32(97,175,225,255);
                }
            }
            shieldIcon.SetPixels32(pixels);shieldIcon.Apply(false,true);return shieldIcon;
        }
        void DrawArmorBar(Rect rect,float protection,float scale)
        {
            var old=GUI.color;
            GUI.color=new Color(0f,0f,0f,.88f);GUI.DrawTexture(rect,Texture2D.whiteTexture);
            var inner=new Rect(rect.x+2,rect.y+2,(rect.width-4)*Mathf.Clamp01(protection/(float)InventoryRuntime.MaxArmorProtection),rect.height-4);
            GUI.color=new Color(.33f,.70f,.94f,1f);GUI.DrawTexture(inner,Texture2D.whiteTexture);
            GUI.color=Color.white;
            float size=rect.height-2f;
            GUI.DrawTexture(new Rect(rect.x+4f,rect.y+1f,size,size),ShieldIcon(),ScaleMode.ScaleToFit);
            label.fontSize=Mathf.Max(11,Mathf.RoundToInt(14f*scale));
            GUI.Label(rect,protection.ToString("0.#")+"%",label);
            GUI.color=old;
        }
        void DrawBar(Rect rect,int hp,int max,string name,float scale)
        {
            var old=GUI.color;GUI.color=new Color(0,0,0,.88f);GUI.DrawTexture(rect,Texture2D.whiteTexture);
            var inner=new Rect(rect.x+2,rect.y+2,(rect.width-4)*Mathf.Clamp01((float)hp/max),rect.height-4);
            GUI.color=new Color(.82f,.06f,.08f,1);GUI.DrawTexture(inner,Texture2D.whiteTexture);
            GUI.color=Color.white;label.fontSize=Mathf.Max(12,Mathf.RoundToInt(16*scale));
            GUI.Label(rect,hp+" / "+max,label);
            if(name!="HP")GUI.Label(new Rect(rect.x-25,rect.y-24*scale,rect.width+50,24*scale),name,label);
            GUI.color=old;
        }
        void OnDestroy(){ClearTarget();if(shieldIcon)Destroy(shieldIcon);if(active==this)active=null;}
    }
}
