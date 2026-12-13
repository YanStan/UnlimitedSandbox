using UnityEngine;
using UnityEngine.Rendering;

namespace Unlimited.Mobs
{
    // No rigidbodies, gameplay collision is a swept query for both weapons.
    // An enemy Ophanim bolt tracks its acquired player for five logical
    // 40ms frames, then applies exactly one guaranteed locked hit.
    [DefaultExecutionOrder(10500)]
    internal sealed class MagicProjectile : MonoBehaviour
    {
        internal const int LaserFrames=5;
        internal const float LaserFrameSeconds=.04f;
        const float FireballSpeed=22f, FireballRange=PlayerCombat.StaffRange, FireballRadius=.12f;
        static Material red, core;
        Transform owner;
        PlayerCombat player;
        int damage, laserFrame;
        bool laser;
        Vector3 origin,end,direction,position;
        float launched,travelled;
        LineRenderer halo,inner;
        Transform leadingCore;
        bool finished;
        // A selected shot owns its creature for the whole flight. Unity's
        // destroyed-object null semantics require a separate assignment flag.
        bool guided;
        TestMonster lockedMob;
        CharacterController lockedBody;
        InspectionGroundAnchor lockedVisual;
        Vector3 lockedLocalPoint;
        readonly Collider[] staffOverlaps=new Collider[24];

        static void EnsureMaterials()
        {
            if(red && core)return;
            var shader=Resources.Load<Shader>("UnlimitedMagicProjectile");
            if(!shader)shader=Shader.Find("Universal Render Pipeline/Unlit");
            if(!shader)shader=Shader.Find("Sprites/Default");
            if(!shader)throw new System.InvalidOperationException("No Ophanim energy or fallback shader");
            red=new Material(shader){name="Ophanim red energy"};
            core=new Material(shader){name="Ophanim bright core"};
            SetColor(red,new Color(3f,.025f,.035f,1));
            SetColor(core,new Color(4f,1.1f,.60f,1));
            core.renderQueue=red.renderQueue+1;
        }
        static void SetColor(Material material,Color color)
        {
            if(material.HasProperty("_BaseColor"))material.SetColor("_BaseColor",color);
            if(material.HasProperty("_Color"))material.SetColor("_Color",color);
        }

        static MagicProjectile Create(Transform owner,PlayerCombat player,Vector3 start,int damage,bool laser)
        {
            EnsureMaterials();
            var go=new GameObject(laser?"Ophanim laser bolt":"Ophanim fireball");
            try
            {
                go.layer=2;go.transform.position=start;
                if(owner && owner.gameObject.scene.IsValid())
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go,owner.gameObject.scene);
                var bolt=go.AddComponent<MagicProjectile>();
                bolt.owner=owner;bolt.player=player;bolt.origin=bolt.position=start;
                bolt.damage=damage;bolt.laser=laser;bolt.launched=Time.time;
                return bolt;
            }
            catch
            {
                go.SetActive(false);Destroy(go);
                throw;
            }
        }
        internal static void FireEye(TestMonster source,PlayerCombat target,Vector3 start,Vector3 destination,int damage)
        {
            if(!source || !target || !target.CanBeHit || damage<=0)return;
            if((destination-start).sqrMagnitude>TestMonster.OphanimAttackRange*TestMonster.OphanimAttackRange)return;
            MagicProjectile bolt=null;
            try
            {
                bolt=Create(source.transform,target,start,damage,true);
                bolt.end=destination;
                bolt.halo=bolt.Line("Red beam",red,.115f);
                bolt.inner=bolt.Line("Hot core",core,.032f);
                bolt.ShowLaserFrame(0);
                Debug.Log($"[Ophanim] Laser locked; range={Vector3.Distance(start,destination):F1}m; raw damage={damage}",source);
            }
            catch(System.Exception ex)
            {
                if(bolt)bolt.Finish();
                Debug.LogException(ex,source);
                // An accepted shot is gameplay, independent of a missing
                // visual shader. Never create an invisible unending attack.
                target.TakeDamage(damage,start);
            }
        }
        LineRenderer Line(string name,Material material,float width)
        {
            var go=new GameObject(name);go.layer=2;go.transform.SetParent(transform,false);
            var line=go.AddComponent<LineRenderer>();
            line.useWorldSpace=true;line.positionCount=2;line.startWidth=width;line.endWidth=width;
            line.sharedMaterial=material;line.numCapVertices=2;
            line.shadowCastingMode=ShadowCastingMode.Off;line.receiveShadows=false;
            return line;
        }
        internal static MagicProjectile FireStaff(PlayerCombat source,Vector3 start,Vector3 direction,int damage,TestMonster selected,Vector3 aimPoint)
        {
            if(!source || direction.sqrMagnitude<.00001f || damage<=0)return null;
            MagicProjectile bolt=null;
            try
            {
                bolt=Create(source.transform,source,start,damage,false);
                bolt.direction=direction.normalized;
                if(selected && selected.Health>0)
                {
                    bolt.guided=true;bolt.lockedMob=selected;
                    bolt.lockedBody=selected.GetComponent<CharacterController>();
                    bolt.lockedVisual=selected.GetComponent<InspectionGroundAnchor>();
                    bolt.lockedLocalPoint=selected.transform.InverseTransformPoint(aimPoint);
                }
                bolt.Sphere("Red fireball",red,.25f);
                bolt.leadingCore=bolt.Sphere("Hot leading core",core,.13f);
                bolt.leadingCore.localPosition=bolt.direction*.07f;
                return bolt;
            }
            catch(System.Exception ex)
            {
                if(bolt)bolt.Finish();
                Debug.LogException(ex,source);
                return null;
            }
        }
        internal void CancelStaffLaunch(){if(!laser)Finish();}
        Transform Sphere(string name,Material material,float diameter)
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name=name;go.layer=2;go.transform.SetParent(transform,false);
            go.transform.localScale=Vector3.one*diameter;
            var col=go.GetComponent<Collider>();col.enabled=false;Destroy(col);
            var renderer=go.GetComponent<MeshRenderer>();renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            return go.transform;
        }

        bool Ignore(Collider col)
        {
            return !col || !col.enabled || (owner && (col.transform==owner || col.transform.IsChildOf(owner)));
        }
        bool HitBetween(Vector3 a,Vector3 b,float radius,out RaycastHit nearest)
        {
            nearest=default;
            var delta=b-a;float length=delta.magnitude;
            if(length<.00001f)return false;
            var dir=delta/length;
            var hits=radius>0f?Physics.SphereCastAll(a,radius,dir,length,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore):
                Physics.RaycastAll(a,dir,length,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            float closest=float.PositiveInfinity;
            foreach(var hit in hits)
            {
                if(Ignore(hit.collider)||hit.distance>=closest)continue;
                // For player fireballs, the jellyfish's actual triangular
                // surface is tested independently during flight. Never let the
                // displaced locomotion capsule steal the shot.
                if(!laser)
                {
                    var creature=hit.collider.GetComponentInParent<TestMonster>();
                    if(creature && (creature.Health<=0 || (guided && creature!=lockedMob) ||
                        InspectionGroundAnchor.UsesVisualJellyfishAim(creature)))continue;
                }
                closest=hit.distance;nearest=hit;
            }
            return nearest.collider!=null;
        }
        // Sphere casts do not reliably report a collider that already
        // overlaps the muzzle (e.g. a crab touching the player). Resolve
        // that overlap before moving a projectile, with walls taking priority.
        Collider StaffOverlap()
        {
            int count=Physics.OverlapSphereNonAlloc(position,FireballRadius,staffOverlaps,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            Collider[] candidates=staffOverlaps;
            if(count==staffOverlaps.Length)
            {
                candidates=Physics.OverlapSphere(position,FireballRadius,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
                count=candidates.Length;
            }
            Collider best=null;float nearest=float.PositiveInfinity;
            for(int i=0;i<count;i++)
            {
                var col=candidates[i];
                if(Ignore(col))continue;
                var mob=col.GetComponentInParent<TestMonster>();
                if(mob && (mob.Health<=0 || (guided && mob!=lockedMob) ||
                    InspectionGroundAnchor.UsesVisualJellyfishAim(mob)))continue;
                if(!mob)return col; // solid obstacle; do not damage through it
                float dist=(col.bounds.center-position).sqrMagnitude;
                if(dist<nearest){nearest=dist;best=col;}
            }
            return best;
        }
        void ResolveStaffCollider(Collider collider)
        {
            var mob=collider?collider.GetComponentInParent<TestMonster>():null;
            if(mob && (!guided || mob==lockedMob))player.StaffImpact(mob,origin,damage);
            else if(collider)Debug.Log("[OphanimStaff] Fireball blocked by "+collider.name,this);
            Finish();
        }
        Vector3 LaserPoint(int frame)=>Vector3.Lerp(origin,end,frame/(float)LaserFrames);
        void ShowLaserFrame(int frame)
        {
            var a=LaserPoint(frame);var b=LaserPoint(frame+1);
            halo.SetPosition(0,a);halo.SetPosition(1,b);
            inner.SetPosition(0,a);inner.SetPosition(1,b);
        }
        void Finish()
        {
            if(finished)return;
            finished=true;gameObject.SetActive(false);Destroy(gameObject);
        }
        void Update()
        {
            // Preserve the enemy eye's original five-frame laser timing.
            if(finished || !player){Finish();return;}
            if(laser)UpdateLaser();
        }
        Vector3 GuidedDestination()
        {
            Vector3 preferred=lockedMob.transform.TransformPoint(lockedLocalPoint);
            if(lockedMob.IsJellyfish)
            {
                // Animated umbrella/tentacles can drift from physics. Track
                // an actual vertex near the accepted click on the current pose.
                // If the import is unreadable, retain the accepted local point.
                if(lockedVisual && lockedVisual.TryStaffSurfacePoint(preferred,out var surface))
                    return surface;
                return preferred;
            }
            // The center axis of the current character capsule cannot be
            // an empty box corner. It follows moving/hovering enemies.
            return lockedBody && lockedBody.enabled
                ?lockedBody.transform.TransformPoint(lockedBody.center):preferred;
        }
        void LateUpdate()
        {
            if(laser || finished)return;
            if(!player || !owner){Finish();return;}
            if(guided && (!lockedMob || lockedMob.Health<=0 || !lockedMob.gameObject.activeInHierarchy))
            {Finish();return;} // never retarget a dead or despawned creature
            if(Time.deltaTime<=0f)return;
            float budget=Mathf.Min(FireballRange-travelled,FireballSpeed*Time.deltaTime);
            if(budget<=0f){if(travelled>=FireballRange)Finish();return;}

            Vector3 destination=Vector3.zero;
            float distance=budget;
            bool reachesTarget=false;
            if(guided)
            {
                destination=GuidedDestination();
                Vector3 offset=destination-position;
                float gap=offset.magnitude;
                if(gap>.00001f)direction=offset/gap;
                if(leadingCore)leadingCore.localPosition=direction*.07f;
                distance=Mathf.Min(budget,gap);
                reachesTarget=gap<=budget;
            }
            // Check the muzzle/segment start for already-overlapping terrain.
            // Non-selected creatures cannot steal a locked shot. Solid world
            // colliders can still stop it, and it never exceeds 30m of travel.
            var overlap=StaffOverlap();
            if(overlap){ResolveStaffCollider(overlap);return;}
            var next=position+direction*distance;
            bool physicalHit=HitBetween(position,next,FireballRadius,out var hit);
            if(!guided)
            {
                // Free shots retain normal collision with visible jellyfish.
                bool approximate=!physicalHit || !hit.collider.GetComponentInParent<TestMonster>();
                var jellyfish=InspectionGroundAnchor.AimJellyfish(new Ray(position,direction),
                    physicalHit?hit.distance:distance,out _,FireballRadius,approximate);
                if(jellyfish){player.StaffImpact(jellyfish,origin,damage);Finish();return;}
            }
            if(physicalHit){ResolveStaffCollider(hit.collider);return;}
            travelled+=distance;
            transform.position=position=next;
            if(guided && reachesTarget)
            {
                // The endpoint is the accepted creature's current pose or
                // controller. Commit exactly once after the entire swept path
                // is clear, even if a triangle edge/capsule ray is missed.
                transform.position=position=destination;
                player.StaffImpact(lockedMob,origin,damage);Finish();return;
            }
            if(travelled>=FireballRange-.0001f)
            {
                Debug.Log("[OphanimStaff] Fireball reached maximum range",this);
                Finish();
            }
        }
        void UpdateLaser()
        {
            // Sight and 50m distance were checked at launch. From then on
            // this shot owns the player: camera movement, dodging, and other
            // mobs cannot cause a miss. The ordinary damage pipeline still
            // enforces armor, post-respawn protection and creative flight.
            var body=player.GetComponent<CharacterController>();
            end=body?body.transform.TransformPoint(body.center):player.transform.position+Vector3.up*.85f;
            int elapsed=Mathf.Min(LaserFrames,Mathf.FloorToInt((Time.time-launched+.00001f)/LaserFrameSeconds));
            if(elapsed>=LaserFrames)
            {
                player.TakeDamage(damage,origin);
                Finish();return;
            }
            laserFrame=elapsed;
            ShowLaserFrame(laserFrame);
        }
    }
}
