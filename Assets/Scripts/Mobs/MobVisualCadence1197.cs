using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Unlimited.Mobs
{
    // A central, cheap frustum test for visual pose evaluation ONLY.
    // Unity still owns rendering/culling, and no AI/physics state is disabled.
    // Use the actual gameplay camera, not Renderer.isVisible (Scene View,
    // shadow passes and other cameras make that unsuitable here).
    internal static class MobVisualCadence1197
    {
        internal const float Interval=.20f; // 5 Hz maximum pose sampling while safely outside
        const float NearDistance=10f;
        static readonly Plane[] planes=new Plane[6];
        static readonly List<TestMonster> skipped=new List<TestMonster>(64);
        static Transform cameraOwner;
        static PlayerCombat combat;
        static Camera camera;
        static Vector3 playerPosition,cameraPosition;
        static int planeFrame=-1,skippedFrame=-1;
        static bool validPlanes;
        internal static bool Enabled { get; private set; }=true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()=>ResetSession();

        internal static void ResetSession()
        {
            Enabled=true;
            skipped.Clear();
            skippedFrame=planeFrame=-1;
            cameraOwner=null;combat=null;camera=null;validPlanes=false;
        }

        static bool PreparePlanes(Transform player,bool force)
        {
            if(!player)return false;
            int frame=Time.frameCount;
            if(!force && player==cameraOwner && planeFrame==frame)return validPlanes;
            if(player!=cameraOwner || !combat)
            {
                cameraOwner=player;
                combat=player.GetComponent<PlayerCombat>();
            }
            // PlayerCombat already holds the exact camera supplied by the
            // PlayerController, including third-person/orbit camera modes.
            camera=combat?combat.GameplayCamera1197:null;
            if(!camera)camera=player.GetComponentInChildren<Camera>();
            planeFrame=frame;
            validPlanes=camera && camera.isActiveAndEnabled;
            if(!validPlanes)return false; // fail open, never throttle without a camera
            using var timing=Unlimited.DigTiming.Measure("1197.frustumPlanes");
            GeometryUtility.CalculateFrustumPlanes(camera,planes);
            playerPosition=player.position;cameraPosition=camera.transform.position;
            return true;
        }

        internal static bool SafelyOutside(Vector3 position,float radius,Transform player,bool forcePlanes=false)
        {
            if(!Enabled || !player || radius<=0f || float.IsNaN(radius) || float.IsInfinity(radius))return false;
            if(!PreparePlanes(player,forcePlanes))return false;
            // Near-player and near-camera protection, including third-person
            // camera offsets. Large mobs get a correspondingly wider guard.
            float guard=NearDistance+radius;
            if((position-playerPosition).sqrMagnitude<=guard*guard ||
               (position-cameraPosition).sqrMagnitude<=guard*guard)return false;
            // The root-centred box deliberately contains much more than the
            // measured model. Do not stop evaluation at the screen edge.
            var conservativeBounds=new Bounds(position,Vector3.one*(radius*2f));
            return !GeometryUtility.TestPlanesAABB(planes,conservativeBounds);
        }

        internal static void MarkSkipped(TestMonster mob)
        {
            int frame=Time.frameCount;
            if(skippedFrame!=frame){skippedFrame=frame;skipped.Clear();}
            skipped.Add(mob);
        }

        // Existing spawner runs at execution order 20000, after normal mob
        // LateUpdate and PlayerCombat. Recheck skipped models against the
        // final camera so a late camera/orbit change cannot leave an old pose.
        internal static void EndFrame(Transform player)
        {
            var kb=Keyboard.current;
            if(kb!=null && kb.lKey.wasPressedThisFrame &&
               (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) &&
               (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed) &&
               !Unlimited.WorldStartupGate.Loading && !Unlimited.WorldStartupGate.CoverActive111)
            {
                Enabled=!Enabled;
                Unlimited.DigTiming.Count("1197.switchCount",1);
                string message=Enabled?"OFFSCREEN POSE 5 Hz ON":"OFFSCREEN POSE 5 Hz OFF (full rate)";
                Unlimited.DigTiming.Note("[MobVisual1197] "+message);
                Debug.Log("[MobVisual1197] "+message);
                Unlimited.Items.InventoryRuntime.BuildMessage(message);
            }
            Unlimited.DigTiming.StartupState("1197.enabled",Enabled?1:0);
            if(skippedFrame!=Time.frameCount || skipped.Count==0)
            {
                skipped.Clear();
                return;
            }
            using var timing=Unlimited.DigTiming.Measure("1197.finalFrustum");
            // Compute final planes only once, and only if any pose was skipped.
            // If the diagnostic was just switched off, wake every skipped mob.
            bool canKeepCoarse=Enabled && PreparePlanes(player,true);
            foreach(var mob in skipped)
            {
                if(!mob || !mob.isActiveAndEnabled)continue;
                if(!canKeepCoarse || !SafelyOutside(mob.transform.position,mob.VisualRadius1197,player))
                    mob.WakeVisualPose1197();
            }
            skipped.Clear();
        }
    }
}
