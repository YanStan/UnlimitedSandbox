using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Unlimited.Mobs
{
    // Step119.6: a measurement tool, not a production visibility/LOD policy.
    // The test never disables the GameObject, Renderer.enabled, controller,
    // animator, skin update flags, AI, physics, spawner, or animation clocks.
    // The main camera frustum counters are conservative estimates only.
    internal static class MobRenderDiagnostics1196
    {
        const float SampleInterval=.20f;
        static readonly List<TestMonster> roots=new List<TestMonster>(64);
        static readonly List<Renderer> scratch=new List<Renderer>(64);
        // Only renderers for which WE changed false -> true. Authored hidden
        // renderers must stay hidden when the A/B test is restored.
        static readonly HashSet<Renderer> forced=new HashSet<Renderer>();
        static readonly Dictionary<Mesh,long> triangleScratch=new Dictionary<Mesh,long>(128);
        static readonly Plane[] planes=new Plane[6];
        static Camera camera;
        static bool hidden,wasRecording;
        static float nextSample,nextPrune;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            RestoreAndClear();
        }

        internal static void RestoreAndClear()
        {
            Restore();
            MobShadowPolicy1199.Clear();
            MobLodRuntime1198.Clear();
            MobVisualCadence1197.ResetSession();
            roots.Clear();
            scratch.Clear();
            triangleScratch.Clear();
            camera=null;
            wasRecording=false;
            nextSample=nextPrune=0f;
        }

        internal static void Register(TestMonster mob)
        {
            if(!mob)return;
            // The factory calls this exactly once, after all body/effect
            // renderers have been attached (including the two special rings).
            roots.Add(mob);
            mob.ConfigureVisualCadence1197();
            MobLodRuntime1198.Register(mob);
            MobShadowPolicy1199.Register(mob);
            if(hidden)HideHierarchy(mob);
        }

        internal static void RegisterOutline(Renderer renderer)
        {
            // PlayerCombat creates/removes this dynamic child after spawn.
            // Keep it in the A/B test without changing selection/aim logic.
            if(hidden)Hide(renderer);
        }

        internal static bool GameplayHidden(Renderer renderer)
        {
            // Aim code must see the original flag, even when the diagnostic
            // is suppressing the actual rendering of a live mob.
            return renderer && renderer.forceRenderingOff &&
                !(hidden && forced.Contains(renderer)) && !MobLodRuntime1198.SourceSuppressed(renderer);
        }

        static void Hide(Renderer renderer)
        {
            if(!renderer || renderer.forceRenderingOff)return;
            renderer.forceRenderingOff=true;
            forced.Add(renderer);
        }

        static void HideHierarchy(TestMonster mob)
        {
            if(!mob)return;
            scratch.Clear();
            mob.GetComponentsInChildren<Renderer>(true,scratch);
            foreach(var r in scratch)Hide(r);
            scratch.Clear();
        }

        static void Restore()
        {
            foreach(var r in forced)
                if(r)r.forceRenderingOff=false;
            forced.Clear();
            hidden=false;
        }

        static void Prune()
        {
            for(int i=roots.Count-1;i>=0;i--)
            {
                if(roots[i])continue;
                int last=roots.Count-1;
                roots[i]=roots[last];
                roots.RemoveAt(last);
            }
            // The old objects have been destroyed by the regular mob stream.
            if(forced.Count>0)forced.RemoveWhere(r=>!r);
        }

        static void Toggle(bool logicOff)
        {
            using var timing=Unlimited.DigTiming.Measure("1196.switch");
            Prune();
            if(hidden)Restore();
            else
            {
                hidden=true;
                foreach(var mob in roots)HideHierarchy(mob);
            }
            nextSample=0f;
            string message=hidden?"MOB RENDER OFF (logic unchanged)":"MOB RENDER ON";
            if(logicOff)message+=" | WARNING: Step83 MOBS OFF";
            Unlimited.DigTiming.Count("1196.switchCount",1);
            Unlimited.DigTiming.Note("[MobRender1196] "+message);
            Debug.Log("[MobRender1196] "+message);
            Unlimited.Items.InventoryRuntime.BuildMessage(message);
        }

        // Called once at the end of the existing spawner LateUpdate, after
        // ordinary distance unloading and after PlayerCombat's outline pass.
        internal static void Tick(TestMonsterSpawner owner,bool logicOff)
        {
            if(!owner)return;
            MobVisualCadence1197.EndFrame(owner.transform);
            float now=Time.unscaledTime;
            MobLodRuntime1198.Tick(owner.transform,hidden);
            MobShadowPolicy1199.Tick(owner.transform,hidden,logicOff);

            bool recording=Unlimited.DigTiming.Recording;
            if(recording && !wasRecording)nextSample=0f;
            wasRecording=recording;
            if(now>=nextPrune)
            {
                nextPrune=now+1f;
                Prune();
            }
            // State is present on all F8 frame headers. Expensive bounds
            // sampling only runs five times per second during recording.
            Unlimited.DigTiming.StartupState("1196.renderOff",hidden?1:0);
            Unlimited.DigTiming.StartupState("1196.logicOff",logicOff?1:0);
            if(!recording && !hidden)return;
            if(now<nextSample)return;
            nextSample=now+SampleInterval;

            using var timing=Unlimited.DigTiming.Measure("1196.visibilitySample");
            // When recording, reuse the SAME renderer walk for OFF and ON
            // below; avoid doubling the hierarchy-scan cost in the OFF arm.
            // Outside F8, catch dynamic children without collecting bounds.
            if(!recording)
            {
                if(hidden)
                    foreach(var mob in roots)
                        if(mob && mob.gameObject.activeInHierarchy)HideHierarchy(mob);
                return;
            }

            if(!camera || !camera.isActiveAndEnabled)
            {
                camera=owner.GetComponentInChildren<Camera>();
                if(!camera || !camera.isActiveAndEnabled)camera=Camera.main;
            }
            bool validCamera=camera && camera.isActiveAndEnabled;
            if(validCamera)GeometryUtility.CalculateFrustumPlanes(camera,planes);
            int cameraMask=validCamera?camera.cullingMask:0;
            int live=0,activeRenderers=0,meshRenderers=0,insideRenderers=0;
            int insideRoots=0,outsideRoots=0,unknownRoots=0,otherRenderers=0,forcedActive=0;
            long allTriangles=0,insideTriangles=0,suppressedInside=0;
            triangleScratch.Clear();
            foreach(var mob in roots)
            {
                if(!mob || !mob.gameObject.activeInHierarchy)continue;
                live++;
                bool anyMainPass=false,anyInside=false;
                scratch.Clear();
                mob.GetComponentsInChildren<Renderer>(false,scratch);
                foreach(var r in scratch)
                {
                    if(!r || !r.gameObject.activeInHierarchy)continue;
                    if(hidden)Hide(r);
                    if(!r.enabled)continue;
                    if(forced.Contains(r))forcedActive++;
                    if(GameplayHidden(r) || MobLodRuntime1198.SourceSuppressed(r))continue;
                    activeRenderers++;
                    // Only geometry that COULD be submitted by this camera.
                    // Shadow-only and layer-masked renderers are not counted as
                    // main-camera triangle candidates. Shadows/other passes
                    // and particles remain in Unity's real native counters.
                    if(!validCamera || (cameraMask & (1<<r.gameObject.layer))==0 ||
                       r.shadowCastingMode==ShadowCastingMode.ShadowsOnly)continue;
                    anyMainPass=true;
                    bool inside=GeometryUtility.TestPlanesAABB(planes,r.bounds);
                    if(inside)anyInside=true;
                    Mesh mesh=null;
                    if(r is SkinnedMeshRenderer skin)mesh=skin.sharedMesh;
                    else if(r is MeshRenderer)
                    {
                        var filter=r.GetComponent<MeshFilter>();
                        if(filter)mesh=filter.sharedMesh;
                    }
                    if(!mesh){otherRenderers++;continue;}
                    meshRenderers++;
                    long triangles=MeshTriangles(mesh);
                    allTriangles+=triangles;
                    if(!inside)continue;
                    insideRenderers++;
                    insideTriangles+=triangles;
                    if(hidden && forced.Contains(r))suppressedInside+=triangles;
                }
                if(!validCamera || !anyMainPass)unknownRoots++;
                else if(anyInside)insideRoots++;
                else outsideRoots++;
            }
            scratch.Clear();
            triangleScratch.Clear();
            Unlimited.DigTiming.Count("1196.sample",1);
            Unlimited.DigTiming.StartupState("1196.cameraValid",validCamera?1:0);
            Unlimited.DigTiming.StartupState("1196.liveRoots",live);
            Unlimited.DigTiming.StartupState("1196.activeRenderers",activeRenderers);
            Unlimited.DigTiming.StartupState("1196.meshRenderers",meshRenderers);
            Unlimited.DigTiming.StartupState("1196.frustumMeshRenderers",insideRenderers);
            Unlimited.DigTiming.StartupState("1196.frustumRoots",insideRoots);
            Unlimited.DigTiming.StartupState("1196.outsideRoots",outsideRoots);
            Unlimited.DigTiming.StartupState("1196.unknownRoots",unknownRoots);
            Unlimited.DigTiming.StartupState("1196.otherRenderers",otherRenderers);
            Unlimited.DigTiming.StartupState("1196.forcedActiveRenderers",forcedActive);
            Unlimited.DigTiming.StartupState("1196.eligibleTris",ClampCount(allTriangles));
            Unlimited.DigTiming.StartupState("1196.frustumTris",ClampCount(insideTriangles));
            Unlimited.DigTiming.StartupState("1196.outsideTris",ClampCount(allTriangles-insideTriangles));
            Unlimited.DigTiming.StartupState("1196.testSuppressedFrustumTris",ClampCount(suppressedInside));
            Unlimited.DigTiming.StartupState("1196.remainingFrustumTris",ClampCount(insideTriangles-suppressedInside));
        }

        static int ClampCount(long n)=>n>int.MaxValue?int.MaxValue:n<0?0:(int)n;
        static long MeshTriangles(Mesh mesh)
        {
            if(triangleScratch.TryGetValue(mesh,out long count))return count;
            // No mesh.vertices/triangles arrays, no baking, no readback.
            // Index counts are metadata and work for non-readable meshes.
            count=0;
            for(int s=0;s<mesh.subMeshCount;s++)
            {
                long n=mesh.GetIndexCount(s);
                var topology=mesh.GetTopology(s);
                if(topology==MeshTopology.Triangles)count+=n/3;
                else if(topology==MeshTopology.Quads)count+=n/4*2;
            }
            triangleScratch[mesh]=count;
            return count;
        }
    }
}
