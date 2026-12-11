using UnityEngine;
using UnityEngine.Rendering;

namespace Unlimited.Mobs
{
    // No rigidbodies, gameplay collision is a swept query for both weapons.
    // An Ophanim bolt is always five logical 40ms visual frames, not a
    // hitscan beam that damages the target immediately.
    internal sealed class MagicProjectile : MonoBehaviour
    {
        internal const int LaserFrames=5;
        internal const float LaserFrameSeconds=.04f;
        const float FireballSpeed=22f, FireballRange=30f, FireballRadius=.12f;
        static Material red, core;
        Transform owner;
        PlayerCombat player;
        int damage, laserFrame;
        bool laser;
        Vector3 origin,end,direction,position;
        float launched,travelled;
        LineRenderer halo,inner;
        bool finished;

        static void EnsureMaterials()
        {
            if(red && core)return;
            var shader=Resources.Load<Shader>("UnlimitedMagicProjectile");
            if(!shader)shader=Shader.Find("Universal Render Pipeline/Unlit");
            if(!shader)shader=Shader.Find("Sprites/Default");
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
            go.layer=2;go.transform.position=start;
            if(owner)UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go,owner.gameObject.scene);
            var bolt=go.AddComponent<MagicProjectile>();
            bolt.owner=owner;bolt.player=player;bolt.origin=bolt.position=start;
            bolt.damage=damage;bolt.laser=laser;bolt.launched=Time.time;
            return bolt;
        }
        internal static void FireEye(TestMonster source,PlayerCombat target,Vector3 start,Vector3 destination,int damage)
        {
            if(!source || !target || (destination-start).sqrMagnitude<.0001f)return;
            var bolt=Create(source.transform,target,start,damage,true);
            bolt.end=destination;
            bolt.halo=bolt.Line("Red beam",red,.115f);
            bolt.inner=bolt.Line("Hot core",core,.032f);
            bolt.ShowLaserFrame(0);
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
        internal static void FireStaff(PlayerCombat source,Vector3 start,Vector3 direction,int damage)
        {
            if(!source)return;
            var bolt=Create(source.transform,source,start,damage,false);
            bolt.direction=direction.normalized;
            bolt.Sphere("Red fireball",red,.25f);
            bolt.Sphere("Hot leading core",core,.13f).localPosition=bolt.direction*.07f;
        }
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
                closest=hit.distance;nearest=hit;
            }
            return nearest.collider!=null;
        }
        Vector3 LaserPoint(int frame)=>Vector3.Lerp(origin,end,frame/(float)LaserFrames);
        void ShowLaserFrame(int frame)
        {
            var a=LaserPoint(frame);var b=LaserPoint(frame+1);
            if(HitBetween(a,b,0,out var hit))b=hit.point;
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
            // Avoid orphan projectiles damaging a player after leaving the scene.
            if(finished || !player){Finish();return;}
            if(laser){UpdateLaser();return;}
            if(!owner){Finish();return;}
            float distance=Mathf.Min(FireballRange-travelled,FireballSpeed*Time.deltaTime);
            if(distance<=0){if(travelled>=FireballRange)Finish();return;}
            var next=position+direction*distance;
            if(HitBetween(position,next,FireballRadius,out var hit))
            {
                var mob=hit.collider.GetComponentInParent<TestMonster>();
                if(mob)player.StaffImpact(mob,origin,damage);
                Finish();return;
            }
            travelled+=distance;transform.position=position=next;
            if(travelled>=FireballRange-.0001f)Finish();
        }
        static bool InsideController(CharacterController body,Vector3 point)
        {
            Vector3 center=body.transform.TransformPoint(body.center);
            Vector3 scale=body.transform.lossyScale;
            float radius=body.radius*Mathf.Max(Mathf.Abs(scale.x),Mathf.Abs(scale.z));
            float half=Mathf.Max(0f,body.height*Mathf.Abs(scale.y)*.5f-radius);
            Vector3 d=point-center,up=body.transform.up;
            Vector3 axis=up*Mathf.Clamp(Vector3.Dot(d,up),-half,half);
            return (d-axis).sqrMagnitude<=radius*radius;
        }
        void UpdateLaser()
        {
            int previous=laserFrame;
            int elapsed=Mathf.Min(LaserFrames,Mathf.FloorToInt((Time.time-launched+0.00001f)/LaserFrameSeconds));
            while(laserFrame<elapsed)
            {
                var a=LaserPoint(laserFrame);var b=LaserPoint(laserFrame+1);
                if(HitBetween(a,b,0,out var hit))
                {
                    var victim=hit.collider.GetComponentInParent<PlayerCombat>();
                    if(victim!=player){Finish();return;} // terrain or other obstacle
                    // The player can be hit at any step but damage is delivered
                    // only at the end of the fifth 40ms frame.
                    // Re-check the actual player at arrival so dodging works.
                    if(laserFrame==LaserFrames-1)
                    {player.TakeDamage(damage,origin);Finish();return;}
                }
                laserFrame++;
            }
            if(laserFrame>=LaserFrames)
            {
                // The ray can enter the capsule one step before arrival (at
                // short range). Test the final target point as well.
                var body=player.GetComponent<CharacterController>();
                if(body && body.enabled && InsideController(body,end) &&
                    TestMonster.ClearLine(origin,end,owner,player.transform))
                    player.TakeDamage(damage,origin);
                Finish();return;
            }
            // Hold each beam segment stationary for its 40ms interval.
            if(previous!=laserFrame)ShowLaserFrame(laserFrame);
        }
    }
}
