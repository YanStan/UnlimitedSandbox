using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Unlimited.Mobs
{
    // Independent, reversible mob shadow policy. No changes to AI, animation,
    // materials on the mobs, original meshes, colliders, or LOD selection.
    internal static class MobShadowPolicy1199
    {
        const float PolicyInterval=.20f,ProbeInterval=.25f,MaxProbeAge=1.0f;
        const int ProbeBudget=4,PrepareBudget=2,BatchSize=128;
        const string MaterialPath="Unlimited/MobBlobShadow1199";

        sealed class Part
        {
            public Renderer source;
            public ShadowCastingMode original;
        }
        sealed class Root
        {
            public TestMonster mob;
            public CharacterController capsule;
            public bool prepared,suppressed,groundValid;
            public int tier=-1,layer;
            public float radius,nextPolicy,nextProbe,lastProbe;
            public Vector3 probeOrigin,groundPoint,groundNormal,blobFeet;
            public Collider groundCollider;
            public readonly List<Part> parts=new List<Part>(4);
        }
        static readonly List<Root> roots=new List<Root>(96);
        static readonly List<Root> candidates=new List<Root>(48);
        static readonly List<Renderer> scratch=new List<Renderer>(32);
        static readonly Dictionary<Renderer,Renderer> lodProxies=new Dictionary<Renderer,Renderer>();
        static readonly List<Renderer> stale=new List<Renderer>();
        static readonly List<Matrix4x4>[] batches=new List<Matrix4x4>[32];
        static readonly Plane[] planes=new Plane[6];
        static ResourceRequest request;
        static Material material;
        static Mesh quad;
        static bool enabled=true,requested,loadDone,instancingFailed,drawFailed;
        static float nextPrune;
        static int probeCursor;
        static Transform ownerCache;
        static PlayerCombat combat;
        static Camera camera;

        internal static void Register(TestMonster mob)
        {
            if(mob)roots.Add(new Root{mob=mob,layer=mob.gameObject.layer});
        }

        // LOD copies the source's CURRENT casting mode, so even a new proxy
        // starts in the proper tier. Preserve the link for later restoration.
        internal static void RegisterProxy(Renderer source,Renderer proxy)
        {
            if(source && proxy)lodProxies[source]=proxy;
        }

        static void Write(Renderer r,ShadowCastingMode mode)
        {
            if(!r || r.shadowCastingMode==mode)return;
            r.shadowCastingMode=mode;
            Unlimited.DigTiming.Count("1199.shadowWrites",1);
        }

        static void Apply(Root root,bool suppress)
        {
            if(root.suppressed==suppress)return;
            foreach(var p in root.parts)
            {
                var mode=suppress?ShadowCastingMode.Off:p.original;
                if(p.source)
                {
                    Write(p.source,mode);
                    if(lodProxies.TryGetValue(p.source,out var proxy))Write(proxy,mode);
                }
            }
            root.suppressed=suppress;
        }

        static void ResetRoot(Root root)
        {
            Apply(root,false);
            root.tier=-1;root.nextPolicy=0f;root.nextProbe=0f;
            root.groundValid=false;root.groundCollider=null;
        }

        internal static void Clear()
        {
            foreach(var root in roots)ResetRoot(root);
            roots.Clear();candidates.Clear();lodProxies.Clear();stale.Clear();scratch.Clear();
            foreach(var batch in batches)batch?.Clear();
            if(quad)UnityEngine.Object.Destroy(quad);
            quad=null;material=null;request=null;enabled=true;requested=loadDone=instancingFailed=drawFailed=false;
            nextPrune=0f;probeCursor=0;camera=null;combat=null;ownerCache=null;
        }

        static void Prune()
        {
            for(int i=roots.Count-1;i>=0;i--)
                if(!roots[i].mob)
                {
                    int last=roots.Count-1;roots[i]=roots[last];roots.RemoveAt(last);
                }
            stale.Clear();
            foreach(var p in lodProxies)if(!p.Key || !p.Value)stale.Add(p.Key);
            foreach(var r in stale)lodProxies.Remove(r);
            stale.Clear();
            if(probeCursor>=roots.Count)probeCursor=0;
        }

        static void PollAsset()
        {
            if(!requested)
            {
                requested=true;
                // Loading an optional visual resource never blocks scene loading.
                request=Resources.LoadAsync<Material>(MaterialPath);
            }
            if(loadDone || request==null || !request.isDone)return;
            loadDone=true;material=request.asset as Material;request=null;
            if(!material || !material.shader || !material.shader.isSupported)
            {
                material=null;
                Debug.LogWarning("[MobShadow1199] Blob material missing/unsupported. Original mob shadows retained.");
                return;
            }
            // One two-triangle surface for every projected shadow. No objects,
            // renderer components, collider, or per-mob material allocations.
            quad=new Mesh{name="Unlimited shared blob shadow1199"};
            quad.vertices=new[]{new Vector3(-1,0,-1),new Vector3(-1,0,1),new Vector3(1,0,1),new Vector3(1,0,-1)};
            quad.uv=new[]{new Vector2(0,0),new Vector2(0,1),new Vector2(1,1),new Vector2(1,0)};
            quad.triangles=new[]{0,1,2,0,2,3};
            quad.bounds=new Bounds(Vector3.zero,new Vector3(2,.02f,2));
            quad.UploadMeshData(true);
            Debug.Log("[MobShadow1199] Blob material ready. Instancing: "+(SystemInfo.supportsInstancing && material.enableInstancing));
        }

        static void Prepare(Root root)
        {
            root.prepared=true;
            if(!root.mob)return;
            root.capsule=root.mob.GetComponent<CharacterController>();
            // Collider radius reflects creature size without any mesh readback.
            if(root.capsule)
            {
                var scale=root.capsule.transform.lossyScale;
                root.radius=Mathf.Clamp(root.capsule.radius*Mathf.Max(Mathf.Abs(scale.x),Mathf.Abs(scale.z))*1.18f,.22f,2.4f);
            }
            else root.radius=.65f;
            scratch.Clear();root.mob.GetComponentsInChildren<Renderer>(true,scratch);
            foreach(var r in scratch)
            {
                if(!r || MobLodRuntime1198.IsProxy(r) || r.name=="TargetOutline" ||
                   !(r is MeshRenderer || r is SkinnedMeshRenderer))continue;
                var mode=r.shadowCastingMode;
                // Changing ShadowsOnly -> Off makes hidden artwork visible.
                // Preserve special shadow-only renderers and authored Off.
                if(mode!=ShadowCastingMode.On && mode!=ShadowCastingMode.TwoSided)continue;
                if(root.parts.Count==0)root.layer=r.gameObject.layer;
                root.parts.Add(new Part{source=r,original=mode});
            }
            scratch.Clear();
            Unlimited.DigTiming.Count("1199.preparedRoots",1);
        }

        static int PickTier(float distance2,int old)
        {
            if(old<0)return distance2<=100f?0:distance2<=400f?1:2;
            int tier=old;
            if(tier==0 && distance2>10.5f*10.5f)tier=1;
            if(tier==1 && distance2>20.75f*20.75f)tier=2;
            if(tier==2 && distance2<19.25f*19.25f)tier=1;
            if(tier==1 && distance2<9.5f*9.5f)tier=0;
            return tier;
        }

        static Vector3 Feet(Root r)
        {
            var p=r.mob.transform.position;
            if(r.capsule && r.capsule.enabled)
            {
                var b=r.capsule.bounds;
                p=new Vector3(b.center.x,b.min.y,b.center.z);
            }
            return p;
        }

        static bool CanBlob(Root root,Camera cam)
        {
            if(!root.mob || !root.mob.gameObject.activeInHierarchy || root.mob.Health<=0 ||
               !root.prepared || root.tier!=1 || root.parts.Count==0 ||
               (cam.cullingMask & (1<<root.layer))==0)return false;
            // A coarse view test before expensive raycasts, also allowing
            // ground up to six metres below a flying creature.
            var p=root.mob.transform.position-Vector3.up*2.5f;
            if(!GeometryUtility.TestPlanesAABB(planes,new Bounds(p,new Vector3(root.radius*3f+1f,8f,root.radius*3f+1f))))return false;
            foreach(var part in root.parts)
                if(part.source && part.source.enabled && part.source.gameObject.activeInHierarchy &&
                   !MobRenderDiagnostics1196.GameplayHidden(part.source))return true;
            return false;
        }

        static void Probe(Root root,Vector3 feet,Transform player,float now)
        {
            root.nextProbe=now+ProbeInterval;root.lastProbe=now;root.probeOrigin=feet;
            root.groundValid=false;root.groundCollider=null;
            using var timing=Unlimited.DigTiming.Measure("1199.groundProbe");
            Unlimited.DigTiming.Count("1199.groundProbes",1);
            if(!TestMonster.TryFloor(feet,.7f,6f,player,root.mob.transform,out var floor) ||
               floor.point.y>feet.y+.45f || floor.normal.y<.65f)return;
            root.groundCollider=floor.collider;root.groundPoint=floor.point;root.groundNormal=floor.normal;
            root.groundValid=true;
        }

        static bool TryBlob(Root root,Vector3 feet,float now,out Matrix4x4 matrix)
        {
            matrix=default;
            if(!root.groundValid || !root.groundCollider || !root.groundCollider.enabled || !root.groundCollider.gameObject.activeInHierarchy ||
               now-root.lastProbe>MaxProbeAge)return false;
            var d=feet-root.probeOrigin;
            // Fail closed on changed/old floor or a large move. Do not leave a
            // black plane floating across a nearby ledge or mined-out block.
            if(d.x*d.x+d.z*d.z>1.21f || Mathf.Abs(d.y)>1.0f)return false;
            var n=root.groundNormal;var g=root.groundPoint;
            float y=g.y-(n.x*(feet.x-g.x)+n.z*(feet.z-g.z))/n.y;
            float height=feet.y-y;
            if(height<-.45f || height>6f)return false;
            float scale=root.radius*Mathf.Lerp(1f,.60f,Mathf.Clamp01(height/6f));
            var center=new Vector3(feet.x,y,feet.z)+n*.035f;
            if(!GeometryUtility.TestPlanesAABB(planes,new Bounds(center,Vector3.one*(scale*2.2f+.1f))))return false;
            matrix=Matrix4x4.TRS(center,Quaternion.FromToRotation(Vector3.up,n),new Vector3(scale,1f,scale));
            return true;
        }

        static void Submit(Camera cam,int layer,List<Matrix4x4> matrices,ref int draws)
        {
            if(matrices==null || matrices.Count==0)return;
            var rp=new RenderParams(material)
            {
                camera=cam,layer=layer,shadowCastingMode=ShadowCastingMode.Off,
                receiveShadows=false,lightProbeUsage=LightProbeUsage.Off,
                reflectionProbeUsage=ReflectionProbeUsage.Off,
                motionVectorMode=MotionVectorGenerationMode.ForceNoMotion
            };
            if(!instancingFailed && SystemInfo.supportsInstancing && material.enableInstancing)
            {
                int start=0;
                try
                {
                    for(;start<matrices.Count;start+=BatchSize)
                    {
                        int count=Mathf.Min(BatchSize,matrices.Count-start);
                        Graphics.RenderMeshInstanced(rp,quad,0,matrices,count,start);
                        draws++;
                    }
                    return;
                }
                catch(InvalidOperationException ex)
                {
                    // Not every old editor/mobile GPU supports this draw.
                    // Finish only the unsent instances and avoid repeating errors.
                    instancingFailed=true;
                    Debug.LogWarning("[MobShadow1199] Instancing fallback: "+ex.Message);
                    for(int i=start;i<matrices.Count;i++)SubmitSingle(rp,matrices[i],ref draws);
                    return;
                }
            }
            foreach(var matrix in matrices)SubmitSingle(rp,matrix,ref draws);
        }

        static void SubmitSingle(RenderParams rp,Matrix4x4 matrix,ref int draws)
        {
            Vector3 center=matrix.GetColumn(3);
            float extent=((Vector3)matrix.GetColumn(0)).magnitude+((Vector3)matrix.GetColumn(2)).magnitude;
            rp.worldBounds=new Bounds(center,Vector3.one*(extent*2f+.1f));
            Graphics.RenderMesh(rp,quad,0,matrix);draws++;
        }

        static void Notify(string message)
        {
            Debug.Log("[MobShadow1199] "+message);
            Unlimited.DigTiming.Note("[MobShadow1199] "+message);
            Unlimited.Items.InventoryRuntime.BuildMessage(message);
        }

        internal static void Tick(Transform player,bool renderOff,bool logicOff)
        {
            using var timing=Unlimited.DigTiming.Measure("1199.runtime");
            PollAsset();
            float now=Time.unscaledTime;
            if(now>=nextPrune){nextPrune=now+1f;Prune();}

            bool blocked=Unlimited.WorldStartupGate.Loading || Unlimited.WorldStartupGate.CoverActive111;
            var kb=Keyboard.current;
            if(!blocked && kb!=null && kb.jKey.wasPressedThisFrame &&
               (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) &&
               (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed))
            {
                Unlimited.DigTiming.Count("1199.hotkey",1);
                if(drawFailed)Notify("MOB SHADOW: draw failed - see Console");
                else if(!material || !quad)Notify(loadDone?"MOB SHADOW: material missing/unsupported":"MOB SHADOW: loading material");
                else if(renderOff || logicOff)Notify("MOB SHADOW: enable mob rendering and logic first");
                else
                {
                    enabled=!enabled;
                    if(!enabled)foreach(var r in roots)ResetRoot(r);
                    else foreach(var r in roots)r.nextPolicy=0f;
                    Unlimited.DigTiming.Count("1199.switch",1);
                    Notify(enabled?"MOB SHADOW OPTIMIZED ON":"MOB SHADOW ORIGINAL");
                }
            }
            if(player!=ownerCache || !combat)
            {
                ownerCache=player;combat=player?player.GetComponent<PlayerCombat>():null;
            }
            var actual=combat?combat.GameplayCamera1197:null;
            if(actual)camera=actual;
            if((!camera || !camera.isActiveAndEnabled) && player)camera=player.GetComponentInChildren<Camera>();
            if(!camera || !camera.isActiveAndEnabled)camera=Camera.main;
            bool ready=material && quad && !drawFailed,validCamera=camera && camera.isActiveAndEnabled;
            bool use=enabled && ready && validCamera && !blocked && !logicOff;
            Unlimited.DigTiming.StartupState("1199.enabled",enabled?1:0);
            Unlimited.DigTiming.StartupState("1199.assetReady",ready?1:0);
            Unlimited.DigTiming.StartupState("1199.active",use && !renderOff?1:0);
            Unlimited.DigTiming.StartupState("1199.instanced",ready && !instancingFailed && SystemInfo.supportsInstancing && material.enableInstancing?1:0);
            int budget=PrepareBudget,near=0,mid=0,far=0,disabled=0,tracked=0,blobs=0,draws=0;
            Vector3 eye=validCamera?camera.transform.position:Vector3.zero;

            // Keep casts in their tier even while the separate render-off
            // diagnostic suppresses all actual renderers. No blob draws then.
            foreach(var r in roots)
            {
                if(!r.mob || !r.mob.gameObject.activeInHierarchy)continue;
                if(use && !r.prepared && budget>0){budget--;Prepare(r);}
                if(!r.prepared)continue;
                if(!use)
                {
                    if(r.suppressed || r.tier>=0)ResetRoot(r);
                    tracked+=r.parts.Count;
                    continue;
                }
                if(now>=r.nextPolicy)
                {
                    r.nextPolicy=now+PolicyInterval;
                    r.tier=PickTier((eye-r.mob.transform.position).sqrMagnitude,r.tier);
                    Apply(r,r.tier!=0);
                    if(r.tier!=1){r.groundValid=false;r.groundCollider=null;}
                }
                if(r.tier==0)near++;else if(r.tier==1)mid++;else if(r.tier==2)far++;
                tracked+=r.parts.Count;if(r.suppressed)disabled+=r.parts.Count;
            }

            if(use && !renderOff && mid>0)
            {
                GeometryUtility.CalculateFrustumPlanes(camera,planes);
                candidates.Clear();
                foreach(var root in roots)
                    if(CanBlob(root,camera))
                    {
                        root.blobFeet=Feet(root);
                        candidates.Add(root);
                    }
                // Round-robin probes, global cap per frame. No starvation for
                // the last mob in a list and no new raycast for every blob/frame.
                int left=ProbeBudget;
                for(int scan=0;scan<candidates.Count && left>0;scan++)
                {
                    if(probeCursor>=candidates.Count)probeCursor=0;
                    var r=candidates[probeCursor++];
                    if(now<r.nextProbe)continue;
                    Probe(r,r.blobFeet,player,now);left--;
                }
                foreach(var r in candidates)
                {
                    if(!TryBlob(r,r.blobFeet,now,out var matrix))continue;
                    var list=batches[r.layer]??(batches[r.layer]=new List<Matrix4x4>(32));
                    list.Add(matrix);blobs++;
                }
                try
                {
                    using(Unlimited.DigTiming.Measure("1199.submit"))
                        for(int layer=0;layer<batches.Length;layer++)
                        {
                            var list=batches[layer];
                            if(list==null || list.Count==0)continue;
                            Submit(camera,layer,list,ref draws);
                        }
                }
                catch(Exception ex)
                {
                    // A graphics API or shader failure must not break the
                    // spawner, LOD, player controls or F8 diagnostics.
                    drawFailed=true;
                    foreach(var root in roots)ResetRoot(root);
                    disabled=0;
                    Debug.LogWarning("[MobShadow1199] Rendering failed; original shadows restored: "+ex.Message);
                    Unlimited.DigTiming.Note("[MobShadow1199] draw failed: "+ex.Message);
                }
                finally
                {
                    foreach(var list in batches)list?.Clear();
                    candidates.Clear();
                }
            }
            Unlimited.DigTiming.StartupState("1199.drawFailed",drawFailed?1:0);
            Unlimited.DigTiming.StartupState("1199.nearRoots",near);
            Unlimited.DigTiming.StartupState("1199.midRoots",mid);
            Unlimited.DigTiming.StartupState("1199.farRoots",far);
            Unlimited.DigTiming.StartupState("1199.trackedSourceCasters",tracked);
            Unlimited.DigTiming.StartupState("1199.disabledSourceCasters",disabled);
            Unlimited.DigTiming.StartupState("1199.blobs",blobs);
            Unlimited.DigTiming.StartupState("1199.blobDraws",draws);
        }
    }
}
