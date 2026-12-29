using System.Collections.Generic;
using UnityEngine;
namespace Unlimited.Mobs
{
    [DefaultExecutionOrder(10000)]
    public sealed class InspectionGroundAnchor : MonoBehaviour
    {
        Transform pivot, player; CharacterController capsule;
        TestMonster mob;
        float floorY, hover, nextCheck;
        Mesh baked;
        SkinnedMeshRenderer[] skins;
        MeshFilter[] meshes;
        readonly List<Vector3> vertices = new List<Vector3>();
        bool reported, sourceSurface;
        bool rhinoGround;
        bool jellyfishCombat, jellyfishHullReady, jellyfishHullReported;
        Bounds jellyfishHull; // in gameplay-root coordinates relative to the visual pivot
        float nextJellyfishHull;
        // Exact visual ray tests are only baked on demand, after the broad
        // phase. Reuse buffers and share the result between rays this frame.
        readonly List<Vector3> jellyAimVertices=new List<Vector3>();
        readonly List<int> jellyAimIndices=new List<int>();
        readonly List<int> jellyAimSubmesh=new List<int>();
        int jellyAimFrame=-1;
        bool jellyAimGeometryReady,jellyAimFailureReported;
        float jellyAimRetryAfter;
        static readonly HashSet<InspectionGroundAnchor> liveJellyfish=new HashSet<InspectionGroundAnchor>();
        bool fixedFireAnchor;
        Vector3 fixedFireLocalPosition;
        JellyfishGroundProbe sourceProbe;
        bool nativeBodyGround;
        SkinnedMeshRenderer nativeBody;
        NativeContact[] contacts;
        readonly List<BonePose> idleOriginal = new List<BonePose>();
        bool troglodyte;
        NativeRelativeSoles trollSoles;
        bool trollIdleLocked;
        Vector3 trollLockRoot;
        float trollLockedY;
        float[] trollFootFloors;
        Vector3 trollLastFloorXZ;
        bool trollFloorKnown;
        Transform nativeMotionRoot;
        Vector3 nativeMotionReference;
        public void Setup(Transform visual, CharacterController body, Transform target, float floor, float clearance)
        {
            pivot=visual; capsule=body; player=target; floorY=floor; hover=clearance;
            mob=GetComponent<TestMonster>(); baked=new Mesh();
            rhinoGround=mob && mob.gameObject.name=="Creature Rhinoceros";
            jellyfishCombat=mob && mob.IsJellyfish;
            if(jellyfishCombat)liveJellyfish.Add(this);
            skins=pivot.GetComponentsInChildren<SkinnedMeshRenderer>();
            meshes=pivot.GetComponentsInChildren<MeshFilter>();
            if(mob && (mob.gameObject.name=="Fire Vortex" || mob.gameObject.name=="Magnetar"))
            {
                // Measure the fire alone once; the rotating skull ring is not a floor contact.
                var model = pivot.childCount > 0 ? pivot.GetChild(0) : pivot;
                float lowest = float.PositiveInfinity;
                foreach(var r in model.GetComponentsInChildren<Renderer>(true))
                    if(r is MeshRenderer || r is SkinnedMeshRenderer)
                        lowest = Mathf.Min(lowest, r.bounds.min.y);
                if(float.IsInfinity(lowest) || float.IsNaN(lowest)) lowest = pivot.position.y;
                pivot.position += Vector3.up * (floorY + hover - lowest);
                fixedFireLocalPosition = pivot.localPosition;
                capsule.center = Vector3.up * (capsule.height*.5f + floorY + hover - transform.position.y);
                fixedFireAnchor = true;
                return;
            }
            if(mob && (mob.gameObject.name=="Jellyfish" || mob.gameObject.name=="FoxFurZombie"))
            {
                string resource=mob.gameObject.name=="FoxFurZombie"?"Unlimited/FoxSoulGround":"Unlimited/JellyfishGround";
                try { sourceProbe=new JellyfishGroundProbe(pivot,resource); }
                catch(System.Exception ex) { Debug.LogError("[MobGround] "+name+" source probe: "+ex.Message,this); }
            }
            sourceSurface=target && JellyfishGroundProbe.TrySurface(transform.position,target.position,out _);
            troglodyte=mob && mob.gameObject.name=="Troglodyte";
            nativeBodyGround=mob && (mob.gameObject.name=="Troglodyte" || mob.gameObject.name=="Troll");
            if(nativeBodyGround)
            {
                // Body is the largest skin for both supplied FBXs; exclude held swords
                // and separate mouth pieces from the sole calculation.
                foreach(var skin in skins)
                    if(skin && skin.sharedMesh && !IsHeldWeapon(skin.transform) &&
                        (!nativeBody || skin.sharedMesh.vertexCount>nativeBody.sharedMesh.vertexCount))nativeBody=skin;
                if(nativeBody)
                {
                    try {contacts=MakeContacts(nativeBody);}
                    catch(System.Exception ex){Debug.LogError("[MobGround] "+name+" contact bones missing: "+ex.Message,this);}
                }
                if(nativeBody && !troglodyte)
                {
                    try {trollSoles=new NativeRelativeSoles(nativeBody,pivot,contacts);}
                    catch(System.Exception ex){Debug.LogError("[MobGround] "+name+" skin read: "+ex.Message,this);}
                }
                if(mob.gameObject.name=="Troglodyte")
                {
                    foreach(var t in pivot.GetComponentsInChildren<Transform>(true))
                        if(t.name.IndexOf("Root_rootmotionpoint",System.StringComparison.OrdinalIgnoreCase)>=0){nativeMotionRoot=t;break;}
                    if(nativeMotionRoot)nativeMotionReference=transform.InverseTransformVector(nativeMotionRoot.position-pivot.position);
                }
                if(troglodyte)AlignTroglodyte();else AlignPlantedNative();
            }
            // Same terrain/posed-sole algorithm as the other lineup mobs, also
            // align the first pose immediately rather than waiting a frame.
            if(rhinoGround || jellyfishCombat)AlignGeneralGround();
        }
        bool IsHeldWeapon(Transform t)
        {
            return mob && mob.gameObject.name=="Troll" && (t.name.IndexOf("weapon",System.StringComparison.OrdinalIgnoreCase)>=0 || t.name.IndexOf("sword",System.StringComparison.OrdinalIgnoreCase)>=0);
        }
        void LateUpdate()
        {
            using var profile1195=Unlimited.DigTiming.Measure("1195.inspectionLate");
            if(!pivot || !capsule || !capsule.enabled || !mob || mob.Health<=0)return;
            if(fixedFireAnchor)
            {
                pivot.localPosition = fixedFireLocalPosition;
                return;
            }
            if(nativeBodyGround)
            {
                if(troglodyte)AlignTroglodyte();
                else AlignPlantedNative();
                return;
            }
            // The rhinoceros uses the shared ground anchor after every sample.
            // Its animated root may change height even during idle.
            if(!rhinoGround && sourceProbe==null && Time.unscaledTime<nextCheck)return;
            AlignGeneralGround();
        }
        void AlignGeneralGround()
        {
            using var profile1195=Unlimited.DigTiming.Measure(rhinoGround?"1195.rhinoGround":jellyfishCombat?"1195.jellyGround":"1195.generalGround");
            // The controller root owns jellyfish locomotion. An animated
            // visual must never pull the root/collider toward an old floor or
            // heightmap (especially over a modified terrain or cave mouth).
            if(jellyfishCombat)floorY=capsule.transform.TransformPoint(capsule.center).y-capsule.height*.5f;
            bool sampleFloor=!rhinoGround || !reported || Time.unscaledTime>=nextCheck;
            if(!jellyfishCombat && sampleFloor)
            {
                nextCheck=Time.unscaledTime+.1f;
                var probe=new Vector3(transform.position.x,floorY,transform.position.z);
                if((sourceSurface || (player && JellyfishGroundProbe.TrySurface(probe,player.position,out _))) && JellyfishGroundProbe.TryTerrain(probe,out float terrainY))floorY=terrainY;
                else
                {
                    if(TestMonster.TryFloor(probe,2f,8f,player,transform,out var hit))floorY=hit.point.y;
                    // Retain the authoritative spawn floor if a probe temporarily misses.
                    else if(!rhinoGround && !jellyfishCombat)return;
                }
            }
            float lowest=float.PositiveInfinity;
            void Include(Vector3 w) { if(!float.IsNaN(w.y) && !float.IsInfinity(w.y))lowest=Mathf.Min(lowest,w.y); }
            if(sourceProbe!=null)
                using(Unlimited.DigTiming.Measure("1195.sourceSole"))lowest=sourceProbe.LowestWorldY();
            if(float.IsNaN(lowest) || float.IsInfinity(lowest))
            {
            foreach(var skin in skins)
            {
                if(!skin || !skin.enabled || !skin.sharedMesh || !skin.gameObject.activeInHierarchy || IsHeldWeapon(skin.transform))continue;
                try
                {
                    using(Unlimited.DigTiming.Measure("1195.inspectionBake"))
                    {
                        baked.Clear(); skin.BakeMesh(baked,false);
                    }
                    Unlimited.DigTiming.Count("1195.inspectionBakes",1);
                    using var scan1195=Unlimited.DigTiming.Measure("1195.inspectionVertices");
                    vertices.Clear();baked.GetVertices(vertices);
                    Unlimited.DigTiming.Count("1195.inspectionVertexCount",vertices.Count);
                    Matrix4x4 matrix=skin.transform.localToWorldMatrix;
                    foreach(var v in vertices)Include(matrix.MultiplyPoint3x4(v));
                }
                catch(System.Exception) when(rhinoGround || jellyfishCombat)
                {
                    Include(skin.bounds.min);
                }
            }
            foreach(var mf in meshes)
            {
                if(!mf || !mf.sharedMesh || !mf.gameObject.activeInHierarchy || IsHeldWeapon(mf.transform))continue;
                var r=mf.GetComponent<MeshRenderer>(); if(!r || !r.enabled)continue;
                if(mf.sharedMesh.isReadable)
                {
                    using var scan1195=Unlimited.DigTiming.Measure("1195.inspectionVertices");
                    vertices.Clear();mf.sharedMesh.GetVertices(vertices);
                    Unlimited.DigTiming.Count("1195.inspectionVertexCount",vertices.Count);
                    Matrix4x4 matrix=mf.transform.localToWorldMatrix;
                    foreach(var v in vertices)Include(matrix.MultiplyPoint3x4(v));
                }
                else lowest=Mathf.Min(lowest,r.bounds.min.y);
            }
            }
            if(float.IsInfinity(lowest)||float.IsNaN(lowest))
            {
                if(jellyfishCombat)UpdateJellyfishAimHull();
                return;
            }
            float desired=floorY+hover;
            float shift=desired-lowest;
            pivot.position+=Vector3.up*shift;
            if(jellyfishCombat)UpdateJellyfishAimHull();
            if(!jellyfishCombat)
                capsule.center=Vector3.up*(capsule.height*.5f+desired-transform.position.y);
            if(!reported)
            {
                reported=true;
                float measured=sourceProbe!=null?sourceProbe.LowestWorldY():lowest+shift;
                Debug.Log($"[MobGround] {name}: floor={floorY:F3}, sole={measured:F3}, clearance={measured-floorY:F3}, correction={shift:F3}, sourceSkin={sourceProbe!=null}");
            }
        }
        // Jellyfish mesh scale, animated root and visible sole can differ greatly
        // from the old constant-height controller. Measure its posed geometry
        // AFTER grounding, locally to the actual gameplay root. Sample only
        // four times per second; keep the cached hull attached to the visual
        // pivot every frame. No extra collider or mesh physics cooking.
        void UpdateJellyfishAimHull()
        {
            // Grounding/animation can run between Update (attack) and
            // LateUpdate (reticle). Invalidate the old visual snapshot.
            jellyAimFrame=-1;
            Vector3 pivotInRoot=transform.InverseTransformPoint(pivot.position);
            if(Time.unscaledTime>=nextJellyfishHull)
            {
                using var profile1195=Unlimited.DigTiming.Measure("1195.jellyAimHull");
                nextJellyfishHull=Time.unscaledTime+.25f;
                Bounds measured=default;
                bool any=false;
                Matrix4x4 rootInverse=transform.worldToLocalMatrix;
                void IncludeLocal(Vector3 point)
                {
                    if(float.IsNaN(point.x)||float.IsNaN(point.y)||float.IsNaN(point.z)||
                       float.IsInfinity(point.x)||float.IsInfinity(point.y)||float.IsInfinity(point.z))return;
                    point-=pivotInRoot;
                    if(any)measured.Encapsulate(point);
                    else{measured=new Bounds(point,Vector3.zero);any=true;}
                }
                void IncludeWorldBounds(Bounds bounds)
                {
                    Vector3 min=bounds.min,max=bounds.max;
                    for(int i=0;i<8;i++)
                        IncludeLocal(rootInverse.MultiplyPoint3x4(new Vector3(
                            (i&1)==0?min.x:max.x,(i&2)==0?min.y:max.y,(i&4)==0?min.z:max.z)));
                }
                foreach(var skin in skins)
                {
                    if(!skin || !skin.enabled || !skin.sharedMesh || !skin.gameObject.activeInHierarchy)continue;
                    try
                    {
                        baked.Clear();skin.BakeMesh(baked,false);baked.GetVertices(vertices);
                        var matrix=rootInverse*skin.transform.localToWorldMatrix;
                        foreach(var vertex in vertices)IncludeLocal(matrix.MultiplyPoint3x4(vertex));
                    }
                    catch(System.Exception){IncludeWorldBounds(skin.bounds);}
                }
                foreach(var mf in meshes)
                {
                    if(!mf || !mf.sharedMesh || !mf.gameObject.activeInHierarchy)continue;
                    var renderer=mf.GetComponent<MeshRenderer>();
                    if(!renderer || !renderer.enabled)continue;
                    // Local mesh bounds transformed into the root frame; works
                    // for non-readable meshes, too.
                    var b=mf.sharedMesh.bounds;
                    var matrix=rootInverse*mf.transform.localToWorldMatrix;
                    for(int i=0;i<8;i++)
                        IncludeLocal(matrix.MultiplyPoint3x4(new Vector3(
                            (i&1)==0?b.min.x:b.max.x,(i&2)==0?b.min.y:b.max.y,(i&4)==0?b.min.z:b.max.z)));
                }
                if(any && measured.size.y>.05f && Mathf.Max(measured.size.x,measured.size.z)>.05f)
                {jellyfishHull=measured;jellyfishHullReady=true;}
            }
            if(!jellyfishHullReady)return;
            // Only use the posed bounds for ray/weapon selection and the HP
            // bar. The CharacterController dimensions and center established
            // at spawn never change. Resizing a live controller into a
            // nearby wall or floor causes physics overlap recovery jumps.
            if(!jellyfishHullReported)
            {
                jellyfishHullReported=true;
                Debug.Log($"[JellyfishCombat] HP={mob.Health}/{mob.MaxHitPoints}; stable body h={capsule.height:F2} r={capsule.radius:F2}; visual bounds={jellyfishHull.size}",mob);
            }
        }
        internal bool TryJellyfishAimBounds(out Bounds bounds)
        {
            bounds=default;
            if(!jellyfishCombat || !jellyfishHullReady || !pivot)return false;
            bounds=jellyfishHull;
            bounds.center+=transform.InverseTransformPoint(pivot.position);
            return true;
        }
        // The locomotive capsule is intentionally independent from the
        // animated umbrella. Do not let it intercept an aim ray if the
        // measured visual surface is available for that creature.
        internal static bool UsesVisualJellyfishAim(TestMonster candidate)
        {
            if(!candidate || !candidate.IsJellyfish || candidate.Health<=0)return false;
            var anchor=candidate.GetComponent<InspectionGroundAnchor>();
            return anchor && anchor.isActiveAndEnabled && anchor.jellyfishHullReady && anchor.pivot;
        }

        bool AppendJellyfishAimMesh(Mesh vertexMesh,Mesh topology,Matrix4x4 toWorld)
        {
            if(!vertexMesh || !topology || vertexMesh.vertexCount==0 ||
               vertexMesh.vertexCount!=topology.vertexCount || !topology.isReadable)return false;
            vertices.Clear();
            vertexMesh.GetVertices(vertices);
            int offset=jellyAimVertices.Count;
            foreach(var vertex in vertices)
            {
                Vector3 w=toWorld.MultiplyPoint3x4(vertex);
                if(float.IsNaN(w.x)||float.IsNaN(w.y)||float.IsNaN(w.z)||
                   float.IsInfinity(w.x)||float.IsInfinity(w.y)||float.IsInfinity(w.z))return false;
                jellyAimVertices.Add(w);
            }
            int first=jellyAimIndices.Count;
            for(int sub=0;sub<topology.subMeshCount;sub++)
            {
                if(topology.GetTopology(sub)!=MeshTopology.Triangles)continue;
                jellyAimSubmesh.Clear();
                topology.GetTriangles(jellyAimSubmesh,sub,true);
                foreach(int index in jellyAimSubmesh)
                {
                    if(index<0 || index>=vertices.Count)return false;
                    jellyAimIndices.Add(offset+index);
                }
            }
            return jellyAimIndices.Count>first;
        }

        bool JellyfishAimFallback(string reason)
        {
            jellyAimGeometryReady=false;
            jellyAimRetryAfter=Time.unscaledTime+1f;
            if(!jellyAimFailureReported)
            {
                jellyAimFailureReported=true;
                Debug.LogWarning("[CombatAim] Jellyfish visual mesh unavailable; using capsule/visual intersection: "+reason,this);
            }
            return false;
        }

        bool CaptureJellyfishAimMesh()
        {
            if(Time.unscaledTime<jellyAimRetryAfter)return false;
            if(jellyAimFrame==Time.frameCount)return jellyAimGeometryReady;
            using var profile1195=Unlimited.DigTiming.Measure("1195.jellyAimMesh");
            jellyAimFrame=Time.frameCount;jellyAimGeometryReady=false;
            jellyAimVertices.Clear();jellyAimIndices.Clear();
            try
            {
                foreach(var skin in skins)
                {
                    if(!skin || !skin.enabled || MobRenderDiagnostics1196.GameplayHidden(skin) || !skin.sharedMesh ||
                       !skin.gameObject.activeInHierarchy)continue;
                    baked.Clear();skin.BakeMesh(baked,false);
                    // Baked runtime meshes expose readable triangle topology
                    // even if the imported asset was marked non-readable.
                    Mesh topology=skin.sharedMesh.isReadable?skin.sharedMesh:baked;
                    if(!AppendJellyfishAimMesh(baked,topology,skin.transform.localToWorldMatrix))
                        return JellyfishAimFallback("invalid skinned topology");
                }
                foreach(var mf in meshes)
                {
                    if(!mf || !mf.sharedMesh || !mf.gameObject.activeInHierarchy)continue;
                    var renderer=mf.GetComponent<MeshRenderer>();
                    if(!renderer || !renderer.enabled || MobRenderDiagnostics1196.GameplayHidden(renderer))continue;
                    if(!AppendJellyfishAimMesh(mf.sharedMesh,mf.sharedMesh,mf.transform.localToWorldMatrix))
                        return JellyfishAimFallback("unreadable static mesh");
                }
                jellyAimGeometryReady=jellyAimIndices.Count>=3;
                if(!jellyAimGeometryReady)return JellyfishAimFallback("no triangles");
            }
            catch(System.Exception ex)
            {
                // For a non-readable/broken import, fall back conservatively
                // to the physical capsule AND visual bounds, never an AABB hit.
                return JellyfishAimFallback(ex.Message);
            }
            return true;
        }

        // Double-sided triangle intersection; the jellyfish uses translucent
        // thin surfaces. A box corner with no triangle cannot claim the ray.
        static bool RayTriangle(Ray ray,Vector3 a,Vector3 b,Vector3 c,float maxDistance,out float distance)
        {
            distance=0f;
            Vector3 e1=b-a,e2=c-a;
            Vector3 p=Vector3.Cross(ray.direction,e2);
            float det=Vector3.Dot(e1,p);
            if(Mathf.Abs(det)<1e-8f)return false;
            float inv=1f/det;
            Vector3 t=ray.origin-a;
            float u=Vector3.Dot(t,p)*inv;
            if(u<0f || u>1f)return false;
            Vector3 q=Vector3.Cross(t,e1);
            float v=Vector3.Dot(ray.direction,q)*inv;
            if(v<0f || u+v>1f)return false;
            distance=Vector3.Dot(e2,q)*inv;
            return distance>=0f && distance<maxDistance;
        }

        bool RayJellyfishTriangles(Ray ray,float maxDistance,out float distance)
        {
            distance=maxDistance;
            bool found=false;
            for(int i=0;i+2<jellyAimIndices.Count;i+=3)
            {
                if(!RayTriangle(ray,jellyAimVertices[jellyAimIndices[i]],
                   jellyAimVertices[jellyAimIndices[i+1]],jellyAimVertices[jellyAimIndices[i+2]],
                   distance,out float hit))continue;
                distance=hit;found=true;
            }
            return found;
        }

        // A guided bolt follows a point on the living pose, not the
        // displaced locomotion capsule or the empty center of a visual box.
        // The mesh snapshot is shared with the aim tests in this frame.
        internal bool TryStaffSurfacePoint(Vector3 preferred,out Vector3 point)
        {
            point=preferred;
            if(!jellyfishCombat || !mob || mob.Health<=0 || !pivot ||
               !CaptureJellyfishAimMesh())return false;
            float best=float.PositiveInfinity;
            foreach(var vertex in jellyAimVertices)
            {
                float sq=(vertex-preferred).sqrMagnitude;
                if(sq>=best)continue;
                best=sq;point=vertex;
            }
            return best<float.PositiveInfinity;
        }

        bool JellyfishBroadPhase(Ray ray,float maxDistance,float padding)
        {
            // Cached posed bounds move with the grounded pivot. Imported
            // renderer bounds provide an additional conservative broad phase
            // if the animated silhouette has moved since the last sample.
            if(TryJellyfishAimBounds(out Bounds localBounds))
            {
                localBounds.Expand(.12f+2f*padding);
                var localRay=new Ray(transform.InverseTransformPoint(ray.origin),
                    transform.InverseTransformDirection(ray.direction));
                if(localBounds.Contains(localRay.origin) ||
                   (localBounds.IntersectRay(localRay,out float localHit) && localHit<maxDistance))return true;
            }
            foreach(var skin in skins)
            {
                if(!skin || !skin.enabled || MobRenderDiagnostics1196.GameplayHidden(skin) || !skin.gameObject.activeInHierarchy)continue;
                Bounds b=skin.bounds;b.Expand(2f*padding);
                if(b.Contains(ray.origin) || (b.IntersectRay(ray,out float hit) && hit<maxDistance))return true;
            }
            foreach(var mf in meshes)
            {
                if(!mf || !mf.gameObject.activeInHierarchy)continue;
                var renderer=mf.GetComponent<MeshRenderer>();
                if(!renderer || !renderer.enabled || MobRenderDiagnostics1196.GameplayHidden(renderer))continue;
                Bounds b=renderer.bounds;b.Expand(2f*padding);
                if(b.Contains(ray.origin) || (b.IntersectRay(ray,out float hit) && hit<maxDistance))return true;
            }
            return false;
        }

        bool InsideAimCapsule(Vector3 point)
        {
            Vector3 center=capsule.transform.TransformPoint(capsule.center);
            Vector3 scale=capsule.transform.lossyScale;
            float radius=capsule.radius*Mathf.Max(Mathf.Abs(scale.x),Mathf.Abs(scale.z));
            float half=Mathf.Max(0f,capsule.height*Mathf.Abs(scale.y)*.5f-radius);
            Vector3 delta=point-center,up=capsule.transform.up;
            Vector3 axis=up*Mathf.Clamp(Vector3.Dot(delta,up),-half,half);
            return (delta-axis).sqrMagnitude<=radius*radius;
        }

        bool RayJellyfishVisual(Ray ray,float maxDistance,float padding,bool allowApproximate,out float distance)
        {
            distance=maxDistance;
            if(!JellyfishBroadPhase(ray,maxDistance,padding))return false;
            if(!CaptureJellyfishAimMesh())
            {
                // No phantom oversized hull if triangle data are unavailable.
                // Require the physical capsule AND measured visual envelope.
                // An exact physical hit on a different live enemy takes
                // precedence over this compatibility fallback.
                if(!allowApproximate)return false;
                if(!TryJellyfishAimBounds(out Bounds b))return false;
                Ray localRay=new Ray(transform.InverseTransformPoint(ray.origin),
                    transform.InverseTransformDirection(ray.direction));
                float visualEntry=0f;
                if(!b.Contains(localRay.origin) && !b.IntersectRay(localRay,out visualEntry))return false;
                float physicalEntry=0f;
                if(!InsideAimCapsule(ray.origin))
                {
                    if(!capsule.Raycast(ray,out var physical,maxDistance))return false;
                    physicalEntry=physical.distance;
                }
                float entry=Mathf.Max(visualEntry,physicalEntry);
                Vector3 inside=ray.GetPoint(entry+.002f);
                if(entry>=maxDistance || !InsideAimCapsule(inside) ||
                   !b.Contains(transform.InverseTransformPoint(inside)))return false;
                distance=entry;
                return true;
            }

            bool found=RayJellyfishTriangles(ray,maxDistance,out distance);
            if(padding<=0f)return found; // reticle always uses an exact zero-width ray
            // The moving fireball has a small radius. Sample the centre and
            // four parallel surface rays; do not turn the visual box into
            // a projectile hitbox. World geometry still blocks the shot.
            Vector3 tangent=Vector3.Cross(ray.direction,Vector3.up);
            if(tangent.sqrMagnitude<.001f)tangent=Vector3.Cross(ray.direction,Vector3.right);
            tangent=tangent.normalized*padding;
            Vector3 bitangent=Vector3.Cross(ray.direction,tangent.normalized)*padding;
            for(int i=0;i<4;i++)
            {
                Vector3 offset=i==0?tangent:i==1?-tangent:i==2?bitangent:-bitangent;
                if(!RayJellyfishTriangles(new Ray(ray.origin+offset,ray.direction),distance,out float hit))continue;
                distance=hit;found=true;
            }
            return found;
        }

        internal static TestMonster AimJellyfish(Ray ray,float maxDistance,out float hitDistance,float padding=0f,bool allowApproximate=true)
        {
            TestMonster result=null;hitDistance=maxDistance;
            padding=Mathf.Max(0f,padding);
            foreach(var anchor in liveJellyfish)
            {
                if(!anchor || !anchor.isActiveAndEnabled || !anchor.jellyfishHullReady ||
                   !anchor.mob || anchor.mob.Health<=0 || !anchor.capsule || !anchor.capsule.enabled || !anchor.pivot)continue;
                if(!anchor.RayJellyfishVisual(ray,hitDistance,padding,allowApproximate,out float distance))continue;
                hitDistance=distance;result=anchor.mob;
            }
            return result;
        }
        // Native ground placement uses precisely the same collision-floor query
        // as the ordinary mobs, at each rendered sole's actual X/Z.
        float ContactFloor(Vector3 w)
        {
            var probe=new Vector3(w.x,floorY,w.z);
            if(TestMonster.TryFloor(probe,2f,8f,player,transform,out var hit))return hit.point.y;
            return floorY;
        }
        void BakeNative()
        {
            using var profile1195=Unlimited.DigTiming.Measure("1195.nativeGroundBake");
            baked.Clear();
            nativeBody.BakeMesh(baked,false);
            baked.GetVertices(vertices);
        }
        float LowestClearance(NativeContact contact,out Vector3 point)
        {
            point=Vector3.zero;
            float lowest=float.PositiveInfinity;
            // Pick the lowest rendered vertex on this individual sole. Sampling
            // the floor there (not at the model origin) handles uneven terrain.
            Matrix4x4 matrix=nativeBody.transform.localToWorldMatrix;
            foreach(int i in contact.indices)
            {
                if(i>=vertices.Count)continue;
                Vector3 w=matrix.MultiplyPoint3x4(vertices[i]);
                if(w.y<lowest){lowest=w.y;point=w;}
            }
            return float.IsInfinity(lowest)?lowest:lowest-ContactFloor(point)-hover;
        }
        void AlignTroglodyte()
        {
            using var profile1195=Unlimited.DigTiming.Measure("1195.troglodyteGround");
            if(!nativeBody || !nativeBody.sharedMesh)return;
            if(!mob.standStill && Time.unscaledTime>=nextCheck)
            {
                nextCheck=Time.unscaledTime+.1f;
                if(TestMonster.TryFloor(transform.position,2f,8f,player,transform,out var hit))floorY=hit.point.y;
            }
            // Use the actual posed, rendered geometry and the row's terrain floor;
            // no reconstructed armature matrix or FBX unit assumption.
            BakeNative();
            float min=float.PositiveInfinity;
            Matrix4x4 matrix=nativeBody.transform.localToWorldMatrix;
            foreach(var v in vertices)
            {
                float y=matrix.MultiplyPoint3x4(v).y;
                if(!float.IsNaN(y)&&!float.IsInfinity(y))min=Mathf.Min(min,y);
            }
            if(float.IsInfinity(min))return;
            pivot.position+=Vector3.up*(floorY-min);
            capsule.center=Vector3.up*(capsule.height*.5f+floorY-transform.position.y);
            if(mob.IsIdlePose && contacts!=null)
            {
                foreach(var c in contacts){Remember(c.upper);Remember(c.middle);Remember(c.end);}
                // Correct only actual small contact errors. Never apply a huge
                // imported bone offset or pull the model through the ground.
                for(int pass=0;pass<2;pass++)
                {
                    BakeNative();
                    foreach(var c in contacts)
                    {
                        float gap=LowestClearance(c,out _);
                        if(!float.IsNaN(gap)&&!float.IsInfinity(gap)&&Mathf.Abs(gap)>.001f&&Mathf.Abs(gap)<.35f)
                            c.Plant(-gap);
                    }
                }
                BakeNative();
                foreach(var c in contacts)
                {
                    float gap=LowestClearance(c,out _);
                    if(!float.IsNaN(gap)&&!float.IsInfinity(gap)&&Mathf.Abs(gap)<.15f)c.end.position-=Vector3.up*gap;
                }
            }
            if(!reported)
            {
                reported=true;
                Debug.LogWarning("[Troglodyte] Actual skin grounded at "+floorY.ToString("F3")+
                    ", visual pivot="+pivot.position+", contacts="+(contacts?.Length??0),this);
            }
        }
        void AlignNativeBody()
        {
            if(!nativeBody || !nativeBody.sharedMesh)return;
            if(Time.unscaledTime>=nextCheck)
            {
                nextCheck=Time.unscaledTime+.1f;
                var probe=new Vector3(transform.position.x,floorY,transform.position.z);
                if(TestMonster.TryFloor(probe,2f,8f,player,transform,out var hit))floorY=hit.point.y;
            }
            if(nativeMotionRoot)
            {
                Vector3 rel=nativeMotionRoot.position-pivot.position;
                Vector3 planar=rel-transform.TransformVector(nativeMotionReference);planar.y=0f;
                Vector3 targetXZ=transform.position-planar;
                pivot.position=new Vector3(targetXZ.x,pivot.position.y,targetXZ.z);
            }
            BakeNative();
            bool plantAll=troglodyte && mob.IsIdlePose && contacts!=null && contacts.Length==2;
            float clearance=float.PositiveInfinity;
            if(contacts!=null && (!troglodyte || plantAll))
                foreach(var c in contacts)clearance=Mathf.Min(clearance,LowestClearance(c,out _));
            // Preserve the native take in non-idle troglodyte clips.
            if(float.IsInfinity(clearance))
            {
                Matrix4x4 matrix=nativeBody.transform.localToWorldMatrix;
                foreach(var v in vertices)
                    clearance=Mathf.Min(clearance,matrix.MultiplyPoint3x4(v).y-floorY-hover);
            }
            if(float.IsInfinity(clearance)||float.IsNaN(clearance))return;
            pivot.position-=Vector3.up*clearance;
            capsule.center=Vector3.up*(capsule.height*.5f+floorY+hover-transform.position.y);
            if(plantAll)
            {
                // Solve each limb independently AFTER sampling the source idle.
                // Preserve the original paw orientation and animate everything else.
                foreach(var c in contacts)
                {
                    Remember(c.upper);Remember(c.middle);Remember(c.end);
                }
                for(int pass=0;pass<3;pass++)
                {
                    BakeNative();
                    foreach(var c in contacts)
                    {
                        float gap=LowestClearance(c,out _);
                        if(!float.IsInfinity(gap) && Mathf.Abs(gap)>.001f)c.Plant(-gap);
                    }
                }
                BakeNative();
                // A final centimeter-scale residual correction at the ankle/wrist
                // removes error due to blended vertex weights, without stretching
                // the full limb or changing the authored idle animation.
                foreach(var c in contacts)
                {
                    float gap=LowestClearance(c,out _);
                    if(!float.IsInfinity(gap) && Mathf.Abs(gap)<.20f)c.end.position-=Vector3.up*gap;
                }
            }
            if(!reported)
            {
                reported=true;
                BakeNative();
                string gaps="";
                if(contacts!=null)
                    foreach(var c in contacts)gaps+=$" {c.end.name}={LowestClearance(c,out _):F3}m";
                Debug.Log($"[MobGround] {name}: collisionFloor={floorY:F3}, correction={-clearance:F3}, actual sole gaps:{gaps}",this);
            }
        }
        // Evaluate the actual skinned sole vertices in the visual pivot's
        // coordinate frame. Unlike a world BakeMesh correction this is
        // independent of the previous pivot height, renderer scale and world origin.
        sealed class NativeRelativeSoles
        {
            readonly Transform pivot;
            readonly Transform[] bones;
            readonly Matrix4x4[] binds, matrices;
            readonly Vector3[] points;
            readonly BoneWeight[] weights;
            readonly int[][] groups;
            public int Count => groups.Length;
            public NativeRelativeSoles(SkinnedMeshRenderer skin,Transform visual,NativeContact[] contacts)
            {
                pivot=visual;var mesh=skin.sharedMesh;
                bones=skin.bones;binds=mesh.bindposes;points=mesh.vertices;weights=mesh.boneWeights;
                matrices=new Matrix4x4[bones.Length];
                if(binds.Length!=bones.Length || points.Length!=weights.Length || bones.Length==0)
                    throw new System.InvalidOperationException("Invalid native skin");
                for(int i=0;i<bones.Length;i++)if(!bones[i])throw new System.InvalidOperationException("Null skin bone "+i);
                if(contacts!=null && contacts.Length>0)
                {
                    groups=new int[contacts.Length][];
                    for(int i=0;i<contacts.Length;i++)groups[i]=contacts[i].indices;
                }
                else
                {
                    int[] all=new int[points.Length];for(int i=0;i<all.Length;i++)all[i]=i;
                    groups=new[]{all};
                }
            }
            public void Sample()
            {
                for(int i=0;i<bones.Length;i++)
                {
                    var t=bones[i];var m=binds[i];
                    // Compose child-local matrices up to (but not including) VisualScale.
                    // No global position subtraction, even at far world coordinates.
                    while(t && t!=pivot)
                    {
                        m=Matrix4x4.TRS(t.localPosition,t.localRotation,t.localScale)*m;
                        t=t.parent;
                    }
                    if(t!=pivot)m=pivot.worldToLocalMatrix*bones[i].localToWorldMatrix*binds[i];
                    matrices[i]=m;
                }
            }
            public Vector3 LowestRelative(int group)
            {
                Vector3 best=new Vector3(0,float.PositiveInfinity,0);
                foreach(int i in groups[group])
                {
                    var w=weights[i];var p=points[i];float sum=w.weight0+w.weight1+w.weight2+w.weight3;
                    if(sum<.000001f)continue;
                    Vector3 v=Vector3.zero;
                    if(w.weight0>0)v+=matrices[w.boneIndex0].MultiplyPoint3x4(p)*w.weight0;
                    if(w.weight1>0)v+=matrices[w.boneIndex1].MultiplyPoint3x4(p)*w.weight1;
                    if(w.weight2>0)v+=matrices[w.boneIndex2].MultiplyPoint3x4(p)*w.weight2;
                    if(w.weight3>0)v+=matrices[w.boneIndex3].MultiplyPoint3x4(p)*w.weight3;
                    v=pivot.TransformVector(v/sum);
                    if(v.y<best.y)best=v;
                }
                return best;
            }
        }
        void AlignPlantedNative()
        {
            using var profile1195=Unlimited.DigTiming.Measure("1195.trollGround");
            if(!nativeBody || !pivot)return;
            Vector3 root=transform.position;
            if(troglodyte && nativeMotionRoot)
            {
                Vector3 rel=nativeMotionRoot.position-pivot.position;
                Vector3 planar=rel-transform.TransformVector(nativeMotionReference);planar.y=0f;
                Vector3 targetXZ=transform.position-planar;
                pivot.position=new Vector3(targetXZ.x,pivot.position.y,targetXZ.z);
            }
            bool idle=mob.IsIdlePose;
            bool moved=!trollFloorKnown || (new Vector2(root.x-trollLastFloorXZ.x,root.z-trollLastFloorXZ.z)).sqrMagnitude>.0025f
                || Mathf.Abs(root.y-trollLastFloorXZ.y)>.2f;
            // For the stationary inspection row use the very same floor hit
            // that determined the spawn position. Never chase raycasts from
            // shifting foot vertices or from the previous corrected visual.
            if(!trollFloorKnown || (!mob.standStill && moved))
            {
                if(!mob.standStill && TestMonster.TryFloor(new Vector3(root.x,root.y,root.z),2f,8f,player,transform,out var hit))
                    floorY=hit.point.y;
                trollLastFloorXZ=root;trollFloorKnown=true;trollIdleLocked=false;
            }
            if(!idle)trollIdleLocked=false;
            if(trollSoles==null)
            {
                // Safe one-shot fallback for an unexpectedly non-readable model.
                // Never reintroduce a per-frame feedback loop.
                if(!trollIdleLocked)
                {
                    BakeNative();
                    float min=float.PositiveInfinity;
                    Matrix4x4 matrix=nativeBody.transform.localToWorldMatrix;
                    float pivotY=pivot.position.y;
                    foreach(var v in vertices)min=Mathf.Min(min,matrix.MultiplyPoint3x4(v).y-pivotY);
                    if(float.IsNaN(min)||float.IsInfinity(min))return;
                    trollLockedY=floorY-min; trollIdleLocked=true;
                }
                pivot.position=new Vector3(pivot.position.x,trollLockedY,pivot.position.z);
                return;
            }
            trollSoles.Sample();
            if(!trollIdleLocked)
            {
                float desired=float.NegativeInfinity;
                trollFootFloors=new float[trollSoles.Count];
                for(int i=0;i<trollSoles.Count;i++)
                {
                    Vector3 rel=trollSoles.LowestRelative(i);
                    if(float.IsInfinity(rel.y)||float.IsNaN(rel.y))continue;
                    // Terrain is sampled at the actual foot X/Z once on
                    // entering idle. The stable standing plane cannot jump
                    // between neighboring triangles during the animation.
                    float fy=floorY;
                    var probe=new Vector3(pivot.position.x+rel.x,floorY,pivot.position.z+rel.z);
                    if(TestMonster.TryFloor(probe,.6f,2f,player,transform,out var footHit))fy=footHit.point.y;
                    trollFootFloors[i]=fy;
                    desired=Mathf.Max(desired,fy-rel.y);
                }
                if(float.IsInfinity(desired)||float.IsNaN(desired))return;
                trollLockedY=desired;
                trollIdleLocked=idle;
                capsule.center=Vector3.up*(capsule.height*.5f+floorY-transform.position.y);
            }
            // An absolute assignment, not += correction. In idle the torso
            // height stays constant for the entire loop.
            pivot.position=new Vector3(pivot.position.x,trollLockedY,pivot.position.z);
            if(idle && contacts!=null && contacts.Length==trollSoles.Count)
            {
                if(troglodyte)
                {
                    for(int i=0;i<contacts.Length;i++)
                    {
                        Vector3 sole=pivot.position+trollSoles.LowestRelative(i);
                        if(TestMonster.TryFloor(new Vector3(sole.x,floorY,sole.z),2f,8f,player,transform,out var hit))
                            trollFootFloors[i]=hit.point.y;
                    }
                }
                foreach(var c in contacts){Remember(c.upper);Remember(c.middle);Remember(c.end);}
                for(int pass=0;pass<(troglodyte?4:2);pass++)
                {
                    trollSoles.Sample();
                    for(int i=0;i<contacts.Length;i++)
                    {
                        float gap=(pivot.position.y-trollFootFloors[i])+trollSoles.LowestRelative(i).y;
                        if(!float.IsInfinity(gap)&&!float.IsNaN(gap)&&Mathf.Abs(gap)>.001f && (troglodyte || Mathf.Abs(gap)<.45f))
                            contacts[i].Plant(-gap);
                    }
                }
                trollSoles.Sample();
                // Re-evaluate after the corrected limb transforms; the
                // wrist/ankle translation is blended by vertex weights.
                // Iterate residuals rather than ignoring a raised paw.
                for(int pass=0;pass<(troglodyte?4:1);pass++)
                {
                    trollSoles.Sample();
                    for(int i=0;i<contacts.Length;i++)
                    {
                        float gap=(pivot.position.y-trollFootFloors[i])+trollSoles.LowestRelative(i).y;
                        if(!float.IsInfinity(gap)&&!float.IsNaN(gap)&&Mathf.Abs(gap)>.0005f&&(troglodyte || Mathf.Abs(gap)<.20f))
                            contacts[i].end.position-=Vector3.up*gap;
                    }
                }
            }
            if(!reported)
            {
                reported=true;trollSoles.Sample();
                string gaps="";
                for(int i=0;i<trollSoles.Count;i++)
                    gaps+=$" foot{i}={(pivot.position.y-trollFootFloors[i])+trollSoles.LowestRelative(i).y:F4}m";
                Debug.Log($"[MobGround] {name} absolute lock: floor={floorY:F3}, pivot={trollLockedY:F3}, contact gaps:{gaps}",this);
            }
        }
        struct BonePose
        {
            public Transform bone;
            public Vector3 position;
            public Quaternion rotation;
        }
        void Remember(Transform t)
        {
            if(t)idleOriginal.Add(new BonePose{bone=t,position=t.localPosition,rotation=t.localRotation});
        }
        internal void RestoreIdlePose()
        {
            foreach(var p in idleOriginal)
                if(p.bone){p.bone.localPosition=p.position;p.bone.localRotation=p.rotation;}
            idleOriginal.Clear();
        }
        sealed class NativeContact
        {
            public Transform upper,middle,end;
            public int[] indices;
            public void Plant(float correction)
            {
                if(!upper||!middle||!end)return;
                Vector3 a=upper.position,b=middle.position,c=end.position;
                Vector3 target=c+Vector3.up*correction, toward=target-a;
                float l1=Vector3.Distance(a,b),l2=Vector3.Distance(b,c);
                if(l1<.0001f||l2<.0001f||toward.sqrMagnitude<1e-8f)return;
                Vector3 axis=toward.normalized;
                float distance=Mathf.Clamp(toward.magnitude,Mathf.Abs(l1-l2)+.0001f,l1+l2-.0001f);
                Vector3 bend=Vector3.ProjectOnPlane(b-a,axis);
                if(bend.sqrMagnitude<1e-8f)bend=Vector3.ProjectOnPlane(upper.forward,axis);
                if(bend.sqrMagnitude<1e-8f)return;
                float along=(l1*l1-l2*l2+distance*distance)/(2*distance);
                Vector3 newMiddle=a+axis*along+bend.normalized*Mathf.Sqrt(Mathf.Max(0,l1*l1-along*along));
                Quaternion originalEnd=end.rotation;
                upper.rotation=Quaternion.FromToRotation(b-a,newMiddle-a)*upper.rotation;
                Vector3 lower=end.position-middle.position;
                Vector3 desired=a+axis*distance-middle.position;
                if(lower.sqrMagnitude>1e-8f && desired.sqrMagnitude>1e-8f)
                    middle.rotation=Quaternion.FromToRotation(lower,desired)*middle.rotation;
                end.rotation=originalEnd;
            }
        }
        NativeContact[] MakeContacts(SkinnedMeshRenderer skin)
        {
            var bones=skin.bones;
            // FBX namespaces and punctuation are not stable across Unity importers.
            // A wrist/ankle can also be a non-deforming parent absent from skin.bones.
            string Canonical(string n)
            {
                var chars=new System.Text.StringBuilder();
                foreach(char c in n)if(char.IsLetterOrDigit(c))chars.Append(char.ToLowerInvariant(c));
                return chars.ToString();
            }
            var all=pivot.GetComponentsInChildren<Transform>(true);
            Transform Find(string key)
            {
                string suffix=Canonical(key);
                Transform best=null;int bestLength=int.MaxValue;
                foreach(var bone in all)
                {
                    if(!bone)continue;
                    string n=Canonical(bone.name);
                    if(n==suffix)return bone;
                    if(n.EndsWith(suffix,System.StringComparison.Ordinal) && n.Length<bestLength)
                    {best=bone;bestLength=n.Length;}
                }
                return best;
            }
            var list=new List<NativeContact>();
            var weights=skin.sharedMesh.boneWeights;
            void Add(string endName,string upperName=null,string middleName=null)
            {
                var end=Find(endName);
                if(!end)throw new System.InvalidOperationException("missing contact bone "+endName);
                var matches=new bool[bones.Length];
                for(int j=0;j<bones.Length;j++)
                    matches[j]=bones[j] && (bones[j]==end || bones[j].IsChildOf(end));
                var ids=new List<int>();
                for(int i=0;i<weights.Length;i++)
                {
                    var q=weights[i];
                    float sum=0;
                    if(q.weight0>0 && matches[q.boneIndex0])sum+=q.weight0;
                    if(q.weight1>0 && matches[q.boneIndex1])sum+=q.weight1;
                    if(q.weight2>0 && matches[q.boneIndex2])sum+=q.weight2;
                    if(q.weight3>0 && matches[q.boneIndex3])sum+=q.weight3;
                    if(sum>=.45f)ids.Add(i);
                }
                if(ids.Count==0)throw new System.InvalidOperationException("no sole vertices "+endName);
                var upper=upperName==null?null:Find(upperName);
                var middle=middleName==null?null:Find(middleName);
                if(upperName!=null && (!upper||!middle))
                    Debug.LogWarning("[MobGround] "+name+" missing IK chain for "+endName+"; contact translation remains enabled",this);
                list.Add(new NativeContact{end=end,upper=upper,middle=middle,indices=ids.ToArray()});
            }
            if(troglodyte)
            {
                Add("LeftFoot","LeftUpLeg","LeftLeg");
                Add("RightFoot","RightUpLeg","RightLeg");
            }
            else
            {
                Add("Bip01_L_Foot","Bip01_L_Thigh","Bip01_L_Calf");Add("Bip01_R_Foot","Bip01_R_Thigh","Bip01_R_Calf");
            }
            return list.ToArray();
        }
        void OnDestroy(){liveJellyfish.Remove(this);if(baked)Destroy(baked);}
    }
}
