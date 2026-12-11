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
        public int Health { get; private set; }=MaxHealth;
        public bool CanBeHit => player && !player.IsFlying && !player.IsWaitingForWorld && Time.time>=protectedUntil;
        private global::PlayerController player;
        private global::LionGuardianPlayerVisual visual;
        private Camera cam;
        private TestMonster target;
        // Hold-to-attack locks a live in-range enemy, even if the ray slips
        // briefly to the ground between two attacks.
        private TestMonster heldAttackTarget;
        private readonly Collider[] closeAimHits=new Collider[64];
        private float protectedUntil;
        private float nextStaffShot;
        public const int StaffDamage=1000;
        public const float StaffCooldown=.65f;
        public bool CanConsumeHealing=>player && !player.IsWaitingForWorld && Health<MaxHealth;
        internal void Heal(int amount)
        {
            if(!CanConsumeHealing || amount<=0)return;
            Health=Mathf.Min(MaxHealth,Health+amount);
            if(Health==MaxHealth)regenerationRemainder=0f;
        }
        public bool TryFireStaff(Ray ray)
        {
            if(!player || player.IsWaitingForWorld || player.IsFlying || InventoryRuntime.BlocksWorldInput ||
                Unlimited.RuntimePerformance.IsOpen || !ItemCatalog.IsStaff(InventoryRuntime.SelectedItem) ||
                Time.time<nextStaffShot)return false;
            // Aim with the selected screen ray, but travel from the actual
            // player, not a third-person camera positioned behind a wall.
            Vector3 aim=ray.GetPoint(30f);
            float nearest=30f;
            foreach(var hit in Physics.RaycastAll(ray,30f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)){
                if(!hit.collider || hit.collider.transform.IsChildOf(transform) || hit.distance>=nearest)continue;
                nearest=hit.distance;aim=hit.point;
            }
            Vector3 muzzle=transform.position+Vector3.up*1.25f+transform.right*.25f;
            Vector3 dir=aim-muzzle;
            if(dir.sqrMagnitude<.001f)dir=ray.direction;
            MagicProjectile.FireStaff(this,muzzle,dir.normalized,StaffDamage);
            nextStaffShot=Time.time+StaffCooldown;
            InventoryRuntime.WearSelectedTool();
            return true;
        }
        internal void StaffImpact(TestMonster mob,Vector3 origin,int damage)
        {
            if(!mob || mob.Health<=0)return;
            mob.HitMagic(damage);
            if(mob && mob.Health>0){mob.ReceiveKnockback(origin);lastHit=mob;showHitUntil=Time.time+1f;Select(mob);}
        }
        private float showHitUntil;
        private TestMonster lastHit;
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
        public static int CalculateReceivedDamage(int rawDamage,int armorPercent)
        {
            if(rawDamage<=0)return 0;
            int remainingPercent=100-Mathf.Clamp(armorPercent,0,100);
            if(remainingPercent==0)return 0;
            return System.Math.Max(1,(int)System.Math.Round(rawDamage*(double)remainingPercent/100.0));
        }

        public void TakeDamage(int damage)=>TakeDamage(damage,null);
        public void TakeDamage(int damage,Vector3? attackerPosition)
        {
            if(!CanBeHit || damage<=0)return;

            // 1. Snapshot protection BEFORE the strike wears or breaks armor.
            int protection=InventoryRuntime.ArmorProtection;
            // 2. Reduce the raw attack by that percentage; only then reduce HP.
            int received=CalculateReceivedDamage(damage,protection);
            int remainingHealth=Mathf.Max(0,Health-received);
            Health=remainingHealth;
            // 3. Every equipped piece loses durability after protecting this hit.
            InventoryRuntime.WearEquippedArmor();
            if(Health==0)
            {
                // Temporarily retain the inventory according to the inventory
                // death rule. Block further hits during respawn.
                protectedUntil=Time.time+5f;
                knockback.Clear();
                InventoryRuntime.DropAllOnDeath(transform.position);
                Health=MaxHealth;
                regenerationRemainder=0f;
                player.TeleportHome();
            }
            else if(attackerPosition.HasValue)ReceiveKnockback(attackerPosition.Value);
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
            Vector3 d=mob.transform.position-transform.position;
            if(d.sqrMagnitude>3.5f*3.5f || Mathf.Abs(d.y)>2f)return false;
            if(!TestMonster.ClearLine(transform.position+Vector3.up*.9f,mob.transform.position+Vector3.up*.9f,transform,mob.transform))return false;
            var item=InventoryRuntime.SelectedItem;
            float multiplier=WeaponMultiplier(item)*ItemCatalog.ToolCombatMultiplier(item);
            int before=mob.Health;mob.Hit(multiplier);
            if(mob.Health>=before && multiplier>=1f)return false;
            if(mob && mob.Health>0)mob.ReceiveKnockback(transform.position);
            Unlimited.Items.InventoryRuntime.WearSelectedTool();
            lastHit=mob;showHitUntil=Time.time+1f;
            if(mob && mob.Health>0)Select(mob);
            return true;
        }
        TestMonster Aim(Ray ray)
        {
            int n=Physics.RaycastNonAlloc(ray,aimHits,150f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            RaycastHit[] hits=aimHits;
            if(n==aimHits.Length){hits=Physics.RaycastAll(ray,150f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);n=hits.Length;}
            float nearest=float.PositiveInfinity;TestMonster result=null;
            for(int i=0;i<n;i++)
            {
                var h=hits[i];if(!h.collider || h.collider.transform.IsChildOf(transform) || h.distance>=nearest)continue;
                nearest=h.distance;result=h.collider.GetComponentInParent<TestMonster>();
            }
            return result && result.Health>0?result:null;
        }
        public static void ClearHeldAttackTarget(){if(active)active.heldAttackTarget=null;}
        bool ReachableCombatTarget(TestMonster mob)
        {
            if(!mob || mob.Health<=0 || !mob.gameObject.activeInHierarchy)return false;
            Vector3 d=mob.transform.position-transform.position;
            return d.sqrMagnitude<=12.25f && Mathf.Abs(d.y)<=2f &&
                TestMonster.ClearLine(transform.position+Vector3.up*.9f,mob.transform.position+Vector3.up*.9f,transform,mob.transform);
        }
        TestMonster CloseAimAssist(Ray ray)
        {
            if(ray.direction.y<-.72f)return null; // a deliberate steep ground strike
            int n=Physics.OverlapSphereNonAlloc(transform.position+Vector3.up*.8f,3.5f,closeAimHits,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            Collider[] colliders=closeAimHits;
            if(n==closeAimHits.Length){colliders=Physics.OverlapSphere(transform.position+Vector3.up*.8f,3.5f,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);n=colliders.Length;}
            float best=.48f*.48f;TestMonster result=null;
            for(int i=0;i<n;i++)
            {
                var col=colliders[i];if(!col)continue;
                var mob=col.GetComponentInParent<TestMonster>();
                if(!mob || mob.Health<=0)continue;
                Vector3 center=col.bounds.center;
                float along=Vector3.Dot(center-ray.origin,ray.direction);
                if(along<0f)continue;
                float gap=col.bounds.SqrDistance(ray.GetPoint(along));
                if(gap>best || !ReachableCombatTarget(mob))continue;
                best=gap;result=mob;
            }
            return result;
        }
        public TestMonster ResolveAttackTarget(Ray worldRay,Ray screenRay,bool pressed,TestMonster direct)
        {
            if(pressed)heldAttackTarget=null;
            else if(ReachableCombatTarget(heldAttackTarget))return heldAttackTarget;
            if(direct && direct.Health>0)
            {
                heldAttackTarget=direct;return direct;
            }
            // The actual screen ray can hit a smaller mob when the virtual
            // third-person eye passes just above it.
            var aimed=Aim(screenRay);
            if(aimed && ReachableCombatTarget(aimed))
            {heldAttackTarget=aimed;return aimed;}
            var near=CloseAimAssist(worldRay);
            if(!near)near=CloseAimAssist(screenRay);
            heldAttackTarget=near;
            return near;
        }
        public static bool SelectMobileTap(Vector2 position)
        {
            if(!active || !active.cam || Unlimited.Items.InventoryRuntime.IsOpen || Unlimited.RuntimePerformance.IsOpen)return false;
            var mob=active.Aim(active.cam.ScreenPointToRay(position));
            active.Select(mob);
            if(!mob)return false;
            // QueueTap already submits the same touch to HybridDensityPatchProbe.
            // Selection only here, otherwise the touch applies damage twice.
            return true;
        }
        public void ClearTarget(){heldAttackTarget=null;lastHit=null;showHitUntil=0f;Select(null);}
        void Select(TestMonster mob)
        {
            if(target==mob && (mob || outlined.Count==0))return;
            foreach(var r in outlined)if(r){r.enabled=false;Destroy(r.gameObject);}
            outlined.Clear();target=mob;
            if(!target || !outlineMaterial)return;
            foreach(var original in target.GetComponentsInChildren<Renderer>(false))
            {
                if(!original.enabled || original.forceRenderingOff)continue;
                var child=new GameObject("TargetOutline");
                child.layer=original.gameObject.layer;child.transform.SetParent(original.transform,false);
                Renderer r=null;Mesh mesh=null;
                if(original is SkinnedMeshRenderer skin && skin.sharedMesh)
                {
                    var output=child.AddComponent<SkinnedMeshRenderer>();
                    output.sharedMesh=mesh=skin.sharedMesh;output.bones=skin.bones;output.rootBone=skin.rootBone;
                    output.localBounds=skin.localBounds;output.updateWhenOffscreen=true;output.quality=skin.quality;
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
            RegenerateHealth();
            if(!cam || !player)return;
            if(Unlimited.Items.InventoryRuntime.IsOpen || Unlimited.RuntimePerformance.IsOpen || player.IsWaitingForWorld)
            {ClearTarget();return;}
            if(target && (target.Health<=0 || !target.gameObject.activeInHierarchy || Vector3.Distance(transform.position,target.transform.position)>WorldMobStreaming.LoadRadius))ClearTarget();
            if(!Application.isMobilePlatform && global::MobileTouchControls.Active==null)
            {
                Vector2? position=Cursor.lockState==CursorLockMode.Locked || Mouse.current==null ? (Vector2?)null:Mouse.current.position.ReadValue();
                Ray ray=visual?visual.WorldAimRay(cam,position):(position.HasValue?cam.ScreenPointToRay(position.Value):new Ray(cam.transform.position,cam.transform.forward));
                var aimed=Aim(ray);
                if(aimed)Select(aimed);
                else if(lastHit && lastHit.Health>0 && lastHit.gameObject.activeInHierarchy &&
                    Time.time<showHitUntil && Vector3.Distance(transform.position,lastHit.transform.position)<=3.5f)Select(lastHit);
                else Select(null);
            }
        }
        void OnGUI()
        {
            if(!cam || !player || Unlimited.Items.InventoryRuntime.IsOpen || Unlimited.RuntimePerformance.IsOpen)return;
            if(label==null)label=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,fontSize=16,fontStyle=FontStyle.Bold,normal={textColor=Color.white}};
            float scale=Mathf.Clamp(Screen.height/900f,.65f,1.5f);
            float w=230*scale,h=22*scale;
            float x=(Screen.width-w)*.5f;
            float armorHeight=18f*scale;
            DrawArmorBar(new Rect(x,8,w,armorHeight),InventoryRuntime.ArmorProtection,scale);
            DrawBar(new Rect(x,8+armorHeight+3f*scale,w,h),Health,MaxHealth,"HP",scale);
            if(!target || target.Health<=0)return;
            var capsule=target.GetComponent<CharacterController>();
            float height=capsule?capsule.height:2f;
            Vector3 position=cam.WorldToScreenPoint(target.transform.position+Vector3.up*(height+.35f));
            if(position.z<=0 || position.x<0 || position.x>Screen.width || position.y<0 || position.y>Screen.height)return;
            int max=target.MaxHitPoints;
            string name=target is HumanoidGolemTest?"Bloodstone golem":target.name;
            float bw=190*scale,bh=20*scale;
            DrawBar(new Rect(position.x-bw*.5f,Screen.height-position.y-bh,bw,bh),target.Health,max,name,scale);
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
        void DrawArmorBar(Rect rect,int protection,float scale)
        {
            var old=GUI.color;
            GUI.color=new Color(0f,0f,0f,.88f);GUI.DrawTexture(rect,Texture2D.whiteTexture);
            var inner=new Rect(rect.x+2,rect.y+2,(rect.width-4)*Mathf.Clamp01(protection/(float)InventoryRuntime.MaxArmorProtection),rect.height-4);
            GUI.color=new Color(.33f,.70f,.94f,1f);GUI.DrawTexture(inner,Texture2D.whiteTexture);
            GUI.color=Color.white;
            float size=rect.height-2f;
            GUI.DrawTexture(new Rect(rect.x+4f,rect.y+1f,size,size),ShieldIcon(),ScaleMode.ScaleToFit);
            label.fontSize=Mathf.Max(11,Mathf.RoundToInt(14f*scale));
            GUI.Label(rect,protection+"%",label);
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
