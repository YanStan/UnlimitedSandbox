using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Unlimited.Mobs
{
    // LOD changes only a separate artwork renderer. The original remains
    // enabled with its original mesh and bones for every gameplay query.
    internal static class MobLodRuntime1198
    {
        sealed class Part
        {
            public Renderer source,proxy;
            public SkinnedMeshRenderer sourceSkin,proxySkin;
            public MeshFilter sourceFilter,proxyFilter;
            public MobLodCatalog1198.Entry entry;
            public int level;
            public bool failed;
            public bool skinSleepEligible,skinSleeping;
            public bool sourceWasOffscreen,proxyWasOffscreen;
        }
        sealed class Root
        {
            public TestMonster mob;
            public bool prepared,skinSleepEligible;
            public float skinSleepAfter;
            public int desired;
            public readonly List<Part> parts=new List<Part>(4);
        }
        static readonly List<Root> roots=new List<Root>(96);
        static readonly Dictionary<Mesh,MobLodCatalog1198.Entry> lookup=new Dictionary<Mesh,MobLodCatalog1198.Entry>();
        static readonly HashSet<Renderer> proxies=new HashSet<Renderer>(),suppressedSources=new HashSet<Renderer>();
        static readonly List<Renderer> scratch=new List<Renderer>(32);
        static readonly Dictionary<Renderer,Part> sleepingSources=new Dictionary<Renderer,Part>();
        static bool skinSleepEnabled=true;
        static ResourceRequest request;
        static bool requested,loaded,enabled=true;
        // 0 loading, 1 missing, 2 empty, 3 rejected, 4 ready.
        static int catalogStatus,catalogEntries,invalidReferences,metadataMismatch,hashMismatch;
        static float nextPrune;
        static PlayerCombat combat;
        static Camera camera;
        static Transform player;
        const string ProxyName="__UnlimitedLOD1198";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()=>Clear();

        internal static bool IsProxy(Renderer r)=>r && proxies.Contains(r);
        internal static bool SourceSuppressed(Renderer r)=>r && suppressedSources.Contains(r);

        // Source bounds can stop following the pose when its forced update
        // is disabled. Keep the original bound AND the live LOD bound for
        // broad-phase aim/radius checks. Actual colliders are untouched.
        internal static Bounds GameplayBounds11910(Renderer r)
        {
            Bounds bounds=r.bounds;
            if(sleepingSources.TryGetValue(r,out var p) && p.proxySkin && p.proxySkin.enabled)
                bounds.Encapsulate(p.proxySkin.bounds);
            return bounds;
        }

        internal static Bounds GameplayLocalBounds11910(SkinnedMeshRenderer r)
        {
            Bounds bounds=r.localBounds;
            // Only union local bounds sharing the same bone frame. For meshes
            // without a root bone, the proxy is an identity child of source.
            if(sleepingSources.TryGetValue(r,out var p) && p.proxySkin &&
               p.proxySkin.enabled && p.proxySkin.rootBone==r.rootBone)
                bounds.Encapsulate(p.proxySkin.localBounds);
            return bounds;
        }

        internal static void Register(TestMonster mob)
        {
            if(mob)roots.Add(new Root{mob=mob});
        }
        internal static void Clear()
        {
            foreach(var root in roots)foreach(var part in root.parts)Restore(part);
            foreach(var proxy in proxies)if(proxy){proxy.enabled=false;UnityEngine.Object.Destroy(proxy.gameObject);}
            roots.Clear();lookup.Clear();proxies.Clear();suppressedSources.Clear();scratch.Clear();
            sleepingSources.Clear();skinSleepEnabled=true;
            request=null;requested=loaded=false;enabled=true;nextPrune=0f;combat=null;camera=null;player=null;
            catalogStatus=catalogEntries=invalidReferences=metadataMismatch=hashMismatch=0;
        }

        static void PollCatalog()
        {
            if(!requested)
            {
                requested=true;
                // Optional resource: never block a spawn or loading screen.
                using(Unlimited.DigTiming.Measure("1198.requestCatalog"))
                    request=Resources.LoadAsync<MobLodCatalog1198>("Unlimited/MobLodCatalog1198");
            }
            if(loaded || request==null || !request.isDone)return;
            using var timing=Unlimited.DigTiming.Measure("1198.publishCatalog");
            loaded=true;
            var catalog=request.asset as MobLodCatalog1198;
            request=null;
            if(!catalog)
            {
                catalogStatus=1;
                Debug.LogWarning("[MobLOD1198] Missing baked catalog. Stop Play and run Tools/Unlimited/Step119.8 - Bake mob LOD meshes.");
                return;
            }
            catalogEntries=catalog.entries?.Length??0;
            if(catalogEntries==0)
            {
                catalogStatus=2;
                Debug.LogWarning("[MobLOD1198] Baked catalog exists, but contains no entries. Re-bake in Edit Mode.");
                return;
            }
#if UNITY_EDITOR
            var hashes=new Dictionary<string,string>();
#endif
            foreach(var e in catalog.entries)
            {
                if(e==null || !e.source || !e.lod1 || !e.lod2 || !e.lod3)
                {invalidReferences++;continue;}
                if(e.source.vertexCount!=e.sourceVertices || e.source.subMeshCount!=e.sourceSubmeshes)
                {metadataMismatch++;continue;}
                // A changed source falls back, rather than drawing stale geometry.
                long total=0;
                for(int i=0;i<e.source.subMeshCount;i++)total+=e.source.GetIndexCount(i)/3;
                if(total!=e.sourceTriangles){metadataMismatch++;continue;}
#if UNITY_EDITOR
                string path=UnityEditor.AssetDatabase.GetAssetPath(e.source);
                if(string.IsNullOrEmpty(path)){invalidReferences++;continue;}
                if(!hashes.TryGetValue(path,out var hash))
                    hashes[path]=hash=UnityEditor.AssetDatabase.GetAssetDependencyHash(path).ToString();
                if(e.dependencyHash!=hash){hashMismatch++;continue;}
#endif
                lookup[e.source]=e;
            }
            catalogStatus=lookup.Count>0?4:3;
            string summary=$"[MobLOD1198] Ready: {lookup.Count}/{catalogEntries} shared source meshes. Invalid references={invalidReferences}, geometry changed={metadataMismatch}, dependency changed={hashMismatch}.";
            if(catalogStatus==3)Debug.LogWarning(summary+" Re-bake in Edit Mode.");
            else Debug.Log(summary);
        }

        static string CatalogMessage()
        {
            switch(catalogStatus)
            {
                case 0:return "MOB LOD: catalog still loading";
                case 1:return "MOB LOD: no baked catalog - bake in Edit Mode";
                case 2:return "MOB LOD: empty catalog - re-bake";
                case 3:return "MOB LOD: all "+catalogEntries+" entries rejected - re-bake";
                default:return "MOB LOD: "+lookup.Count+" meshes ready";
            }
        }

        static void Notify(string message)
        {
            Unlimited.DigTiming.Note("[MobLOD1198] "+message);
            Debug.Log("[MobLOD1198] "+message);
            Unlimited.Items.InventoryRuntime.BuildMessage(message);
        }

        static void Prepare(Root root)
        {
            root.prepared=true;
            if(!root.mob)return;
            // Only rigs whose animation evaluation is independent of renderer
            // visibility qualify; explicit BakeMesh users retain their flags.
            root.skinSleepEligible=root.mob.CanSleepOriginalSkin11910 && root.mob.animator &&
                root.mob.animator.cullingMode==AnimatorCullingMode.AlwaysAnimate;
            if(root.skinSleepEligible)
                foreach(var a in root.mob.GetComponentsInChildren<Animator>(true))
                    if(a && a.cullingMode!=AnimatorCullingMode.AlwaysAnimate)
                    {root.skinSleepEligible=false;break;}
            root.skinSleepAfter=Time.unscaledTime+.6f;
            scratch.Clear();root.mob.GetComponentsInChildren<Renderer>(true,scratch);
            foreach(var r in scratch)
            {
                if(!r || IsProxy(r) || r.name=="TargetOutline" || r.forceRenderingOff ||
                   r.HasPropertyBlock() || r.GetComponentInParent<LODGroup>(true))continue;
                Mesh mesh=null;MeshFilter filter=null;var skin=r as SkinnedMeshRenderer;
                if(skin)mesh=skin.sharedMesh;
                else if(r is MeshRenderer){filter=r.GetComponent<MeshFilter>();if(filter)mesh=filter.sharedMesh;}
                if(!mesh || !lookup.TryGetValue(mesh,out var entry))continue;
                // Procedural runtime mesh clones do not match imported asset
                // references and deliberately use the original render path.
                root.parts.Add(new Part{source=r,sourceSkin=skin,sourceFilter=filter,entry=entry,
                    skinSleepEligible=root.skinSleepEligible && skin && !skin.GetComponent<Cloth>()});
            }
            scratch.Clear();
            Unlimited.DigTiming.Count("1198.preparedRoots",1);
            Unlimited.DigTiming.Count("1198.boundParts",root.parts.Count);
        }

        static void CreateProxy(Part part,Mesh mesh)
        {
            var source=part.source;
            GameObject go=null;
            try
            {
                go=new GameObject(ProxyName);
                go.SetActive(false);
                go.layer=source.gameObject.layer;
                go.transform.SetParent(source.transform,false);
                if(part.sourceSkin)
                {
                    var skin=go.AddComponent<SkinnedMeshRenderer>();
                    skin.sharedMesh=mesh;skin.bones=part.sourceSkin.bones;skin.rootBone=part.sourceSkin.rootBone;
                    skin.quality=part.sourceSkin.quality;skin.localBounds=part.sourceSkin.localBounds;
                    skin.updateWhenOffscreen=false;
                    part.proxy=part.proxySkin=skin;
                }
                else
                {
                    part.proxyFilter=go.AddComponent<MeshFilter>();part.proxyFilter.sharedMesh=mesh;
                    part.proxy=go.AddComponent<MeshRenderer>();
                }
                var r=part.proxy;
                r.sharedMaterials=source.sharedMaterials;
                r.shadowCastingMode=source.shadowCastingMode;r.receiveShadows=source.receiveShadows;
                r.lightProbeUsage=source.lightProbeUsage;r.reflectionProbeUsage=source.reflectionProbeUsage;
                r.probeAnchor=source.probeAnchor;r.renderingLayerMask=source.renderingLayerMask;
                r.sortingLayerID=source.sortingLayerID;r.sortingOrder=source.sortingOrder;
                r.motionVectorGenerationMode=source.motionVectorGenerationMode;
                r.allowOcclusionWhenDynamic=source.allowOcclusionWhenDynamic;
                r.enabled=false;proxies.Add(r);go.SetActive(true);
                MobShadowPolicy1199.RegisterProxy(source,r);
                Unlimited.DigTiming.Count("1198.proxyCreated",1);
            }
            catch(Exception ex)
            {
                if(part.proxy)proxies.Remove(part.proxy);
                if(go)UnityEngine.Object.Destroy(go);
                part.proxy=null;part.proxySkin=null;part.proxyFilter=null;part.failed=true;
                Debug.LogWarning("[MobLOD1198] Proxy fallback: "+ex.Message,source);
            }
        }

        // The source remains enabled, bound to the same original mesh and
        // bones, with the same transform. Only its forced offscreen update is
        // relaxed. Let the reduced skin maintain live animated bounds instead.
        static void SleepSkin(Part p)
        {
            if(p.skinSleeping || !p.sourceSkin || !p.proxySkin ||
               !p.sourceSkin.updateWhenOffscreen || !p.sourceSkin.forceRenderingOff ||
               !p.proxySkin.enabled)return;
            p.sourceWasOffscreen=p.sourceSkin.updateWhenOffscreen;
            p.proxyWasOffscreen=p.proxySkin.updateWhenOffscreen;
            p.proxySkin.updateWhenOffscreen=true;
            p.sourceSkin.updateWhenOffscreen=false;
            p.skinSleeping=true;
            sleepingSources[p.source]=p;
            Unlimited.DigTiming.Count("11910.sleepTransitions",1);
        }

        static void WakeSkin(Part p)
        {
            if(!p.skinSleeping)return;
            // Restore both flags before the original can be displayed again.
            if(p.sourceSkin)p.sourceSkin.updateWhenOffscreen=p.sourceWasOffscreen;
            if(p.proxySkin)p.proxySkin.updateWhenOffscreen=p.proxyWasOffscreen;
            if(!ReferenceEquals(p.source,null))sleepingSources.Remove(p.source);
            p.skinSleeping=false;
            Unlimited.DigTiming.Count("11910.wakeTransitions",1);
        }

        // Death pose preparation can run before the next spawner LateUpdate.
        // Restore forced updates synchronously, without touching visibility.
        internal static void WakeOnDeath11910(TestMonster mob)
        {
            if(sleepingSources.Count==0)return;
            foreach(var root in roots)
                if(root.mob==mob)
                {
                    foreach(var p in root.parts)WakeSkin(p);
                    return;
                }
        }

        static void WakeAllSkins()
        {
            if(sleepingSources.Count==0)return;
            foreach(var root in roots)foreach(var p in root.parts)WakeSkin(p);
        }

        static void Restore(Part part)
        {
            WakeSkin(part);
            if(part.source && suppressedSources.Remove(part.source))part.source.forceRenderingOff=false;
            if(part.proxy)part.proxy.enabled=false;
            part.level=0;
        }

        static void SetLevel(Part p,int desired,bool allowSleep,ref int budget)
        {
            if(!p.source || p.failed){WakeSkin(p);return;}
            // Fail open if a gameplay system replaces a source mesh or
            // installs renderer-specific material overrides after spawn.
            if(desired!=0 && ((p.sourceSkin?p.sourceSkin.sharedMesh:p.sourceFilter?p.sourceFilter.sharedMesh:null)!=p.entry.source ||
                p.source.HasPropertyBlock()))desired=0;
            var mesh=p.entry.MeshFor(desired);
            if(desired==0 || !mesh || mesh==p.entry.source)
            {
                if(p.level!=0 || p.skinSleeping)Restore(p);
                return;
            }
            if(!p.proxy)
            {
                WakeSkin(p);
                if(budget<=0)return;
                budget--;
                using(Unlimited.DigTiming.Measure("1198.createProxy"))CreateProxy(p,mesh);
                if(!p.proxy)return;
            }
            if(p.level!=desired)
            {
                if(p.proxySkin)
                {
                    p.proxySkin.sharedMesh=mesh;
                    if(!p.skinSleeping)p.proxySkin.localBounds=p.sourceSkin.localBounds;
                }
                else p.proxyFilter.sharedMesh=mesh;
                p.level=desired;
                Unlimited.DigTiming.Count("1198.levelSwitches",1);
            }
            if(!suppressedSources.Contains(p.source))
            {
                // Never override an authored/other system's hidden original.
                if(p.source.forceRenderingOff){WakeSkin(p);p.proxy.enabled=false;p.level=0;return;}
                p.source.forceRenderingOff=true;suppressedSources.Add(p.source);
            }
            else if(!p.source.forceRenderingOff)p.source.forceRenderingOff=true;
            bool visible=p.source.enabled && p.source.gameObject.activeInHierarchy;
            if(p.proxy.enabled!=visible)p.proxy.enabled=visible;
            // Fail open if a renderer or rig is no longer eligible.
            if(skinSleepEnabled && allowSleep && desired>=2 && p.skinSleepEligible && visible &&
               p.sourceSkin && p.proxySkin)
                SleepSkin(p);
            else WakeSkin(p);
            // Animation/morph code stays on the original. Copy the values only
            // for the visible reduced mesh, not for inactive LOD levels.
            if(p.proxy.enabled && p.proxySkin && p.sourceSkin)
            {
                // When awake, preserve the old source-based conservative
                // bounds. When asleep, Unity updates the reduced skin's
                // bounds itself: do not copy a potentially stale source box.
                if(!p.skinSleeping)
                {
                    var bounds=p.sourceSkin.localBounds;
                    var proxyBounds=p.proxySkin.localBounds;
                    if(!proxyBounds.Contains(bounds.min) || !proxyBounds.Contains(bounds.max))
                    {
                        proxyBounds.Encapsulate(bounds);
                        p.proxySkin.localBounds=proxyBounds;
                    }
                }
                int count=Mathf.Min(p.entry.source.blendShapeCount,mesh.blendShapeCount);
                for(int i=0;i<count;i++)p.proxySkin.SetBlendShapeWeight(i,p.sourceSkin.GetBlendShapeWeight(i));
            }
        }

        static int PickLevel(float distance,int current)
        {
            // Small hysteresis prevents flickering when crossing a boundary.
            int level=current;
            while(level<3 && distance>(level==0?5.5f:level==1?10.5f:20.75f))level++;
            while(level>0 && distance<(level==1?4.5f:level==2?9.5f:19.25f))level--;
            return level;
        }

        internal static void Tick(Transform owner,bool renderOff)
        {
            using var timing=Unlimited.DigTiming.Measure("1198.runtime");
            PollCatalog();
            Unlimited.DigTiming.StartupState("1198.catalogMeshes",lookup.Count);
            Unlimited.DigTiming.StartupState("1198.catalogStatus",catalogStatus);
            Unlimited.DigTiming.StartupState("1198.catalogEntries",catalogEntries);
            Unlimited.DigTiming.StartupState("1198.invalidReferences",invalidReferences);
            Unlimited.DigTiming.StartupState("1198.metadataMismatch",metadataMismatch);
            Unlimited.DigTiming.StartupState("1198.hashMismatch",hashMismatch);
            Unlimited.DigTiming.StartupState("1198.enabled",lookup.Count>0 && enabled?1:0);
            if(Time.unscaledTime>=nextPrune)
            {
                nextPrune=Time.unscaledTime+1f;
                for(int i=roots.Count-1;i>=0;i--)if(!roots[i].mob)
                {
                    foreach(var part in roots[i].parts)Restore(part);
                    int last=roots.Count-1;roots[i]=roots[last];roots.RemoveAt(last);
                }
                proxies.RemoveWhere(r=>!r);suppressedSources.RemoveWhere(r=>!r);
            }
            // Always process the hotkey, even with a missing catalog.
            // Otherwise the user has no way to tell why LOD is unavailable.
            var kb=Keyboard.current;
            if(kb!=null && kb.kKey.wasPressedThisFrame &&
               (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) &&
               (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed) &&
               !Unlimited.WorldStartupGate.Loading && !Unlimited.WorldStartupGate.CoverActive111)
            {
                Unlimited.DigTiming.Count("1198.hotkey",1);
                if(lookup.Count==0){Notify(CatalogMessage());return;}
                if(renderOff){Notify("MOB LOD: enable mob rendering first (Ctrl+Shift+V)");return;}
                enabled=!enabled;
                if(!enabled)foreach(var root in roots)foreach(var part in root.parts)Restore(part);
                Unlimited.DigTiming.StartupState("1198.enabled",enabled?1:0);
                Unlimited.DigTiming.Count("1198.switch",1);
                string message=enabled?"MOB LOD ON":"MOB LOD OFF (original meshes)";
                Notify(message);
            }
            // Independent A/B test with LOD and shadows left unchanged.
            if(kb!=null && kb.uKey.wasPressedThisFrame &&
               (kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed) &&
               (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed) &&
               !Unlimited.WorldStartupGate.Loading && !Unlimited.WorldStartupGate.CoverActive111)
            {
                if(renderOff)Notify("SKIN SLEEP: enable mob rendering first (Ctrl+Shift+V)");
                else if(lookup.Count==0 || !enabled)Notify("SKIN SLEEP: enable baked mob LOD first (Ctrl+Shift+K)");
                else
                {
                    skinSleepEnabled=!skinSleepEnabled;
                    if(!skinSleepEnabled)WakeAllSkins();
                    Unlimited.DigTiming.Count("11910.switch",1);
                    Notify(skinSleepEnabled?"MOB SKIN SLEEP ON":"MOB SKIN SLEEP OFF (original skin update restored)");
                }
            }
            Unlimited.DigTiming.StartupState("11910.enabled",skinSleepEnabled?1:0);
            // Preserve the rendering diagnostic's baseline ownership.
            if(renderOff || lookup.Count==0)
            {
                WakeAllSkins();
                Unlimited.DigTiming.StartupState("11910.sleepingSkins",0);
                Unlimited.DigTiming.StartupState("11910.eligibleSkins",0);
                Unlimited.DigTiming.StartupState("11910.protectedSkins",0);
                Unlimited.DigTiming.StartupState("11910.sourceVertices",0);
                Unlimited.DigTiming.StartupState("11910.proxyVertices",0);
                return;
            }
            if(owner!=player || !combat)
            {
                player=owner;combat=owner?owner.GetComponent<PlayerCombat>():null;
            }
            var actual=combat?combat.GameplayCamera1197:null;
            if(actual)camera=actual;
            if((!camera || !camera.isActiveAndEnabled) && owner)camera=owner.GetComponentInChildren<Camera>();
            if(!camera || !camera.isActiveAndEnabled)camera=Camera.main;
            bool use=enabled && camera && camera.isActiveAndEnabled;
            Vector3 eye=use?camera.transform.position:Vector3.zero;
            int prepareBudget=1,proxyBudget=2,live=0,l0=0,l1=0,l2=0,l3=0;
            long original=0,selected=0,sourceVertices=0,proxyVertices=0;
            int eligibleSkins=0,protectedSkins=0;
            bool recording=Unlimited.DigTiming.Recording;
            foreach(var root in roots)
            {
                if(!root.mob || !root.mob.gameObject.activeInHierarchy)
                {
                    foreach(var part in root.parts)WakeSkin(part);
                    continue;
                }
                live++;
                if(!root.prepared && prepareBudget>0){prepareBudget--;Prepare(root);}
                if(!root.prepared)continue;
                // Corpses and death poses use the original. The full-resolution
                // source stays intact even for active LOD models.
                int desired=use && root.mob.Health>0?PickLevel(Vector3.Distance(eye,root.mob.transform.position),root.desired):0;
                root.desired=desired;
                // Keep original auto-update for nearby combat/aiming even
                // if a distant third-person camera chooses a low LOD.
                bool allowSleep=desired>=2 && root.skinSleepEligible && owner &&
                    (root.mob.transform.position-owner.position).sqrMagnitude>=100f &&
                    Time.unscaledTime>=root.skinSleepAfter && root.mob.SkinSleepReady11910 &&
                    root.mob.animator && root.mob.animator.cullingMode==AnimatorCullingMode.AlwaysAnimate;
                foreach(var part in root.parts)
                {
                    SetLevel(part,desired,allowSleep,ref proxyBudget);
                    if(!part.source)continue;
                    if(!recording || !part.source.enabled || !part.source.gameObject.activeInHierarchy)continue;
                    original+=part.entry.sourceTriangles;selected+=part.entry.TrianglesFor(part.level);
                    if(part.level>=2 && part.proxySkin && part.proxySkin.enabled && part.sourceSkin)
                    {
                        if(allowSleep && part.skinSleepEligible &&
                           (part.skinSleeping || part.sourceSkin.updateWhenOffscreen))eligibleSkins++;
                        else protectedSkins++;
                    }
                    if(part.skinSleeping && part.proxySkin && part.proxySkin.sharedMesh)
                    {
                        sourceVertices+=part.entry.sourceVertices;
                        proxyVertices+=part.proxySkin.sharedMesh.vertexCount;
                    }
                    switch(part.level){case 0:l0++;break;case 1:l1++;break;case 2:l2++;break;case 3:l3++;break;}
                }
            }
            Unlimited.DigTiming.StartupState("11910.sleepingSkins",sleepingSources.Count);
            if(recording)
            {
                Unlimited.DigTiming.StartupState("11910.eligibleSkins",eligibleSkins);
                Unlimited.DigTiming.StartupState("11910.protectedSkins",protectedSkins);
                // Vertex totals of the affected source/proxy meshes, not a
                // claim about actual Unity CPU/GPU vertices skipped.
                Unlimited.DigTiming.StartupState("11910.sourceVertices",Clamp(sourceVertices));
                Unlimited.DigTiming.StartupState("11910.proxyVertices",Clamp(proxyVertices));
                Unlimited.DigTiming.StartupState("1198.liveRoots",live);
                Unlimited.DigTiming.StartupState("1198.lod0",l0);Unlimited.DigTiming.StartupState("1198.lod1",l1);
                Unlimited.DigTiming.StartupState("1198.lod2",l2);Unlimited.DigTiming.StartupState("1198.lod3",l3);
                Unlimited.DigTiming.StartupState("1198.originalTris",Clamp(original));
                Unlimited.DigTiming.StartupState("1198.selectedTris",Clamp(selected));
                Unlimited.DigTiming.StartupState("1198.savedTris",Clamp(original-selected));
            }
        }
        static int Clamp(long v)=>v>int.MaxValue?int.MaxValue:v<0?0:(int)v;
    }
}
