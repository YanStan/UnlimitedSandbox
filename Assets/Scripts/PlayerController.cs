using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Mathematics;
using Unlimited.HybridWorld;
using Unlimited.Caves;
using Unlimited.Items;

public class PlayerController : MonoBehaviour
{
    public float walkSpeed = 5f;
    public float runSpeed = 8f;
    public float jumpHeight = 1.5f;
    public float gravity = -20f;
    public float mouseSensitivity = 2f;

    [Header("Mobile")]
    public bool forceMobileControlsInEditor = false;
    public float touchLookSensitivity = 0.12f;

    private LionGuardianPlayerVisual lionVisual;
    private CharacterController controller;
    private Camera playerCamera;
    private float verticalVelocity;
    private float cameraRotationX;
    // The first half of a jump is wind-up. The second half is physical flight.
    private bool jumpWindup,jumpFlight;
    private float jumpPhaseStart,jumpFlightDuration;
    private MobileTouchControls touchControls;
    private bool mobile;
    private bool desktopCursorReleased;
    private Vector3 homePosition;
    private Quaternion homeRotation;
    private Unlimited.Mobs.PlayerCombat combat;
    public Vector3 HomePosition => homePosition;
    public bool IsFlying => flying;
    public bool IsJumping => jumpWindup || jumpFlight;
    public bool IsWaitingForWorld => restoringPosition || worldStreamingBlocked;
    public void TeleportHome()
    {
        if (!controller || !playerCamera) return;
        flying = false; verticalVelocity = 0f; lastSpaceTime = -100f;
        CancelJump();
        if (lionVisual) lionVisual.CancelActions();
        if (combat) combat.ClearTarget();
        controller.enabled = false;
        transform.SetPositionAndRotation(homePosition, homeRotation);
        cameraRotationX = 0f;
        if(lionVisual)lionVisual.ResetCameraHeading();
        playerCamera.transform.localRotation = Quaternion.identity;
        Physics.SyncTransforms();
        DropSupport105();
        startupFloor=null;
        hasGroundAnchor=false;
        restoredFromSave=false;
        restoreStarted=Time.unscaledTime;
        if (initialWorldGate)
        {
            BeginStartupWait();
            initialWorldGate.Recenter();
        }
        else StartSupported105();
        if (touchControls) touchControls.SetFlying(false);
    }
    [Header("Creative Flight")]
    public bool enableCreativeFlight = true;
    public float doubleSpaceInterval = 0.3f;
    [Min(0.1f)] public float flySpeed = 12f;
    [Min(0.1f)] public float fastFlySpeed = 30f;
    public bool noclipWhileFlying = true;
    private bool flying;
    private float lastSpaceTime = -100f;

    [Header("Position persistence")]
    public bool savePlayerPosition = true;
    [Min(1f)] public float positionSaveInterval = 5f;
    private string positionKey;
    private string positionFile, lastPositionFileJson;
    private bool positionFileBlocked;
    private float nextPositionSave, restoreStarted, nextFloorCheck;
    private bool restoringPosition, positionInitialized, restoredFromSave, runtimeRecovery65;
    private Unlimited.WorldStartupGate initialWorldGate;
    private Unlimited.WorldStartupGate cover109;
    private Collider startupFloor;
    private Vector3 stableStartupPosition, startupProtectedPosition;
    private float startupProtectionUntil;
    private bool worldUsesTerrain, hasGroundAnchor, worldStreamingBlocked;
    private float nextGroundAnchorSample;
    private Vector3 lastGroundAnchor;
    private Collider lastGroundCollider;
    private TerrainData lastGroundTerrain;
    private Mesh lastGroundMesh;
    private bool lastGroundWasSurface;

    // MapMagic can replace a draft/main tile or recycle a Terrain object.
    // Require the actual matching, enabled physics data, not a height query alone.
    private bool ReadyTerrain(Vector3 point,out Terrain tile,out float height,out bool solid)
    {
        using var timing66=Unlimited.DigTiming.Measure("66.playerTerrainReady");
        tile=null;height=0;solid=false;
        var terrains=Terrain.activeTerrains;
        if(terrains.Length>0)worldUsesTerrain=true;
        foreach(var candidate in terrains)
        {
            if(!candidate || !candidate.isActiveAndEnabled || !candidate.drawHeightmap || !candidate.terrainData)continue;
            var d=candidate.terrainData;
            var a=candidate.GetPosition();var size=d.size;
            if(point.x<a.x || point.z<a.z || point.x>a.x+size.x || point.z>a.z+size.z)continue;
            if(Mathf.Approximately(size.x,1024f) && Mathf.Approximately(size.z,1024f) && d.heightmapResolution<1025)continue;
            var c=candidate.GetComponent<TerrainCollider>();
            if(!c || !c.enabled || c.terrainData!=d)continue;
            if(!tile || d.heightmapResolution>tile.terrainData.heightmapResolution)tile=candidate;
        }
        if(!tile)return !worldUsesTerrain;
        var data=tile.terrainData;var pos=tile.GetPosition();
        float u=Mathf.Clamp01((point.x-pos.x)/data.size.x),v=Mathf.Clamp01((point.z-pos.z)/data.size.z);
        height=pos.y+data.GetInterpolatedHeight(u,v);
        int res=data.holesResolution;
        solid=res>0 && !data.IsHole(Mathf.Min(res-1,Mathf.FloorToInt(u*res)),Mathf.Min(res-1,Mathf.FloorToInt(v*res)));
        return true;
    }
    internal bool TerrainReadyForStreaming(Vector3 point)
    {
        return ReadyTerrain(point,out var tile,out _,out _) && tile;
    }
    private bool StableWorldAt(Vector3 point,float radius,bool startup,out string reason)
    {
        using var timing66=Unlimited.DigTiming.Measure("66.playerAreaReady");
        if(!ReadyTerrain(point,out _,out _,out _)){reason="terrain-not-ready";return false;}
        if(startup){
            bool ready=HybridDensityPatchProbe.StartupAreaReady(point,radius);
            reason=ready?null:"startup-density";
            return ready;
        }
        return HybridDensityPatchProbe.RuntimeAreaReady(point,radius,out reason);
    }
    private void RememberGround(Vector3 feet,Collider floor)
    {
        using var timing66=Unlimited.DigTiming.Measure("66.playerRememberGround");
        hasGroundAnchor=true;lastGroundAnchor=feet;lastGroundCollider=floor;
        lastGroundTerrain=floor is TerrainCollider tc?tc.terrainData:null;
        lastGroundMesh=floor is MeshCollider mc?mc.sharedMesh:null;
        lastGroundWasSurface=ReadyTerrain(feet,out var tile,out float y,out bool solid) &&
            tile && solid && feet.y>=y-.2f;
    }
    private bool GroundWasReplaced()
    {
        if(!lastGroundCollider || !lastGroundCollider.enabled || !lastGroundCollider.gameObject.activeInHierarchy)return true;
        if(lastGroundCollider is TerrainCollider tc)return tc.terrainData!=lastGroundTerrain;
        if(lastGroundCollider is MeshCollider mc)return mc.sharedMesh!=lastGroundMesh;
        return false;
    }
    private int stableFloorChecks;
    private static readonly Vector2[] SurfaceRecoveryOffsets = {
        Vector2.zero, new Vector2(2,0), new Vector2(-2,0), new Vector2(0,2), new Vector2(0,-2),
        new Vector2(6,0), new Vector2(-6,0), new Vector2(0,6), new Vector2(0,-6),
        new Vector2(6,6), new Vector2(6,-6), new Vector2(-6,6), new Vector2(-6,-6),
        new Vector2(12,0), new Vector2(-12,0), new Vector2(0,12), new Vector2(0,-12)
    };
    [System.Serializable]
    private class PositionSnapshot
    {
        public Vector3 position;
        public float yaw, pitch;
        public bool flying;
    }

    private void RestorePosition()
    {
        var scene = gameObject.scene;
        positionKey = "Unlimited.PlayerPosition.v1." + (string.IsNullOrEmpty(scene.path) ? scene.name : scene.path);
        // A V7 underground spawn can now be inside solid rock. Preserve the
        // old position and use the scene spawn for the new graph's first run.
        if (FindFirstObjectByType<Unlimited.Caves.UndergroundCaveWorld>())
            positionKey += "." + Unlimited.Caves.UndergroundCaveWorld.ConnectedTopologyVersion;
        positionInitialized = true;
        if (!savePlayerPosition) return;
        if (Application.isMobilePlatform)
        {
            string fileKey=positionKey.Replace('/','_').Replace('\\','_');
            foreach(char c in System.IO.Path.GetInvalidFileNameChars())fileKey=fileKey.Replace(c,'_');
            positionFile=System.IO.Path.Combine(Application.persistentDataPath,"HybridWorld",fileKey+".json");
        }
        try
        {
            PositionSnapshot state=null;
            if(!string.IsNullOrEmpty(positionFile))
            {
                try
                {
                    state=Unlimited.ProgressSaveFile.ReadValidated(positionFile,candidate=>{
                        string contents=System.IO.File.ReadAllText(candidate);
                        var loaded=JsonUtility.FromJson<PositionSnapshot>(contents);
                        if(!contents.Contains("\"position\"") || !ValidPosition(loaded))
                            throw new System.IO.IOException("Invalid player position");
                        return loaded;
                    },out string recoveredFrom);
                    if(recoveredFrom!=null)Debug.LogWarning("[PlayerPosition] Recovered progress from "+recoveredFrom);
                }
                catch(System.Exception e)
                {
                    positionFileBlocked=true; // preserve the unreadable original
                    Debug.LogWarning("[PlayerPosition] File protected; trying existing PlayerPrefs: "+e.Message);
                }
            }
            if(state==null && PlayerPrefs.HasKey(positionKey))
                state=JsonUtility.FromJson<PositionSnapshot>(PlayerPrefs.GetString(positionKey));
            if(!ValidPosition(state))return;
            controller.enabled = false;
            transform.SetPositionAndRotation(state.position, Quaternion.Euler(0f, state.yaw, 0f));
            cameraRotationX = Mathf.Clamp(state.pitch, -85f, 85f);
            playerCamera.transform.localRotation = Quaternion.Euler(cameraRotationX, 0f, 0f);
            flying = state.flying && enableCreativeFlight;
            verticalVelocity = 0f;
            restoredFromSave = true;
        }
        catch (System.Exception e) { Debug.LogWarning("[PlayerPosition] Restore failed: " + e.Message); controller.enabled = true; }
    }

    private static bool ValidPosition(PositionSnapshot state) => state!=null &&
        Finite(state.position.x) && Finite(state.position.y) && Finite(state.position.z) &&
        Finite(state.yaw) && Finite(state.pitch);
    private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);

    private void BeginStartupWait(bool runtimeRecovery=false)
    {
        DropSupport105();
        // Also guard a brand-new save / first Play Mode spawn.
        CancelJump();
        controller.enabled = false;
        verticalVelocity = 0f;
        restoringPosition = true;
        runtimeRecovery65=runtimeRecovery;
        floorWait104 = -1f;
        surfacePose104 = false;
        probe104 = 0;
        retryPose104 = false;
        restoreStarted = Time.unscaledTime;
        nextFloorCheck = restoreStarted + .5f;
        startupFloor = null;
        stableFloorChecks = 0;
        startupProtectionUntil = 0;
        hasGroundAnchor=false;
    }

    private bool IsWorldFloor(Collider col)
    {
        if (!col || !col.enabled || !col.gameObject.activeInHierarchy) return false;
        if (col is TerrainCollider tc)
        {
            var tile = tc.GetComponent<Terrain>();
            var data = tc.terrainData;
            if (!tile || !tile.isActiveAndEnabled || !tile.drawHeightmap || !data || tile.terrainData != data)
                return false;
            // The 1024 m MapMagic world uses a full 1 m or finer terrain grid.
            // Wait for its real terrain, not a coarse draft which will be swapped.
            if (Mathf.Approximately(data.size.x, 1024f) && Mathf.Approximately(data.size.z, 1024f)
                && data.heightmapResolution < 1025) return false;
            return true;
        }
        if (col.GetComponentInParent<InventoryPlacedBlock>()) return col is BoxCollider;
        if (!(col is MeshCollider mc) || !mc.sharedMesh) return false;
        return col.GetComponentInParent<HybridDensityPatchProbe>() != null
            || col.GetComponentInParent<CaveReplacementClip>() != null
            || col.GetComponentInParent<UndergroundCaveWorld>() != null
            || col.GetComponentInParent<SurfaceDensityRock>() != null;
    }

    private bool StartupCapsuleClear(Vector3 feet)
    {
        using var timing66=Unlimited.DigTiming.Measure("66.playerCapsule");
        Vector3 scale = transform.lossyScale;
        float radius = controller.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        float half = Mathf.Max(0f, controller.height * Mathf.Abs(scale.y) * .5f - radius);
        Vector3 center = feet + transform.TransformPoint(controller.center) - transform.position;
        float testRadius = Mathf.Max(.02f, radius - .025f);
        foreach (var col in Physics.OverlapCapsule(center - transform.up * half, center + transform.up * half,
                     testRadius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (!col || col == support105 || col.transform == transform || col.transform.IsChildOf(transform)) continue;
            if (Physics.GetIgnoreLayerCollision(gameObject.layer, col.gameObject.layer)) continue;
            return false;
        }
        return true;
    }

    private bool TryStartupGround(Vector3 desired, out Vector3 safeFeet, out Collider floor,bool startup=true)
    {
        using var timing66=Unlimited.DigTiming.Measure("66.playerFloorProbe");
        safeFeet = desired; floor = null;
        if (!StableWorldAt(desired,1.0f,startup,out _)) return false;
        float minNormal = Mathf.Cos(Mathf.Clamp(controller.slopeLimit, 10f, 70f) * Mathf.Deg2Rad);
        float nearest = float.PositiveInfinity;
        // Start above the feet to also repair a small initial penetration.
        // Do not accept corpses, trees, debris or the player as temporary ground.
        foreach (var hit in Physics.RaycastAll(desired + Vector3.up * 1.25f, Vector3.down, 5.25f,
                     Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance >= nearest || hit.normal.y < minNormal || !IsWorldFloor(hit.collider)) continue;
            if (Physics.GetIgnoreLayerCollision(gameObject.layer, hit.collider.gameObject.layer)) continue;
            Vector3 candidate = new Vector3(desired.x, Mathf.Max(hit.point.y + .12f,
                Mathf.Min(desired.y, hit.point.y + .25f)), desired.z);
            // Slightly raise the capsule on a slope rather than release it
            // inside the terrain or against a cave wall.
            for (int lift = 0; lift < 4; lift++)
            {
                Vector3 pose = candidate + Vector3.up * (lift * .15f);
                if (!StartupCapsuleClear(pose)) continue;
                safeFeet = pose;
                floor = hit.collider;
                nearest = hit.distance;
                break;
            }
        }
        return floor != null;
    }

    private bool TrySurfaceRecovery(Vector3 origin, out Vector3 safeFeet, out Collider floor,bool startup=true)
    {
        using var timing66=Unlimited.DigTiming.Measure("66.playerSurfaceRecovery");
        // Rescue an old position saved below the world without changing the
        // terrain or deleting any saved edits. Search the same XZ first.
        foreach (Vector2 offset in SurfaceRecoveryOffsets)
        {
            float x = origin.x + offset.x, z = origin.z + offset.y;
            if (!TerrainHeightSource.TrySample(new double3(x,0,z), double3.zero, out float height)) continue;
            var surface = new Vector3(x,height,z);
            // The recovery target must actually be on (or above) the
            // terrain surface, not a cave floor visible through a hole.
            if (TryStartupGround(surface,out safeFeet,out floor,startup) && safeFeet.y >= height - .5f) return true;
        }
        safeFeet=origin; floor=null;
        return false;
    }

    private void FinishStartup(Vector3 feet)
    {
        transform.position = feet;
        Physics.SyncTransforms();
        controller.enabled = !(flying && noclipWhileFlying);
        restoringPosition = false;
        if(initialWorldGate)
        {
            // Allow runtime streaming and input to run before exposing the scene.
            initialWorldGate.ResumeWorld109();
            initialWorldGate=null;
        }
        verticalVelocity = 0f;
        startupProtectedPosition = feet;
        startupProtectionUntil = flying ? 0 : Time.unscaledTime + 4f;
        if(!flying && startupFloor)RememberGround(feet,startupFloor);
        Unlimited.DigTiming.Count("playerRestoreFinished", 1);
    }

    // A saved point can be inside a changed cave wall or just above a missing floor.
    // Only while restoring a save, try a bounded number of nearby probes per tick.
    private float floorWait104 = -1f;
    private int probe104;
    private bool retryPose104;
    private bool surfacePose104;
    private Vector3 probePose104;
    private bool TryLocalFloor104(Vector3 origin, out Vector3 feet, out Collider floor)
    {
        feet = origin;
        floor = null;
        if (retryPose104)
        {
            if (TryStartupGround(probePose104, out feet, out floor) &&
                StableWorldAt(feet, Unlimited.WorldStartupGate.CriticalRadius75, true, out _)) return true;
            surfacePose104 = false;
            retryPose104 = false;
        }
        // Nearest first. Probe a little above the old capsule as well as below.
        for (int n = 0; n < 6; n++)
        {
            int k = probe104;
            probe104 = (probe104 + 1) % 99;
            int sample = k / 3;
            float dy = k % 3 == 0 ? 0f : (k % 3 == 1 ? 2.5f : -1.5f);
            Vector3 p = origin + Vector3.up * dy;
            if (sample > 0)
            {
                int ring = (sample - 1) / 8;
                float r = ring == 0 ? .5f : ring == 1 ? 1f : ring == 2 ? 2f : 4f;
                float angle = ((sample - 1) % 8) * (Mathf.PI / 4f);
                p += new Vector3(Mathf.Cos(angle) * r, 0f, Mathf.Sin(angle) * r);
            }
            if (!TryStartupGround(p, out Vector3 candidate, out Collider support)) continue;
            if (Mathf.Abs(candidate.y - origin.y) > 4f) continue;
            if (!StableWorldAt(candidate, Unlimited.WorldStartupGate.CriticalRadius75, true, out _)) continue;
            // Confirm the actual landing pose before counting stable floor checks.
            if (!TryStartupGround(candidate, out feet, out floor)) continue;
            probePose104 = candidate;
            retryPose104 = true;
            Unlimited.StartupDiagnostics.Mark($"STEP104 local floor {origin} -> {feet}");
            return true;
        }
        return false;
    }

    private bool WaitForRestoredWorld()
    {
        using var timing66=Unlimited.DigTiming.Measure("66.playerRestoredWorld");
        if (!restoringPosition) return false;
        if (Time.unscaledTime < nextFloorCheck) return true;
        using var startupDiagnostic=Unlimited.StartupDiagnostics.Measure("PlayerController.WaitForRestoredWorld",false);
        nextFloorCheck = Time.unscaledTime + .12f;
        using var timing = Unlimited.DigTiming.Measure("playerFloorWait");
        using (Unlimited.DigTiming.Measure("playerFloorSync")) Physics.SyncTransforms();

        // Explicitly saved creative flight remains flight, not a walking spawn.
        if (flying)
        {
            if(initialWorldGate && !initialWorldGate.Ready(transform.position))return true;
            FinishStartup(transform.position);
            return false;
        }

        bool visualsReady=!initialWorldGate || initialWorldGate.Ready(transform.position);
        float elapsed = Time.unscaledTime - restoreStarted;
        Vector3 original = transform.position;
        bool ready = TryStartupGround(original, out Vector3 safeFeet, out Collider floor,!runtimeRecovery65);
        if (ready)
        {
            retryPose104 = surfacePose104 = false;
            floorWait104 = -1f;
        }
        if (!ready)
        {
            bool aboveSurface = TerrainHeightSource.TrySample(new double3(original.x,0,original.z),
                double3.zero,out float height) && original.y >= height - 1.25f;
            if (visualsReady && initialWorldGate && restoredFromSave && !runtimeRecovery65 && !aboveSurface)
            {
                if (floorWait104 < 0f)
                {
                    floorWait104 = Time.unscaledTime;
                    Unlimited.StartupDiagnostics.Mark($"STEP104 saved floor unavailable at {original}");
                }
                float waited = Time.unscaledTime - floorWait104;
                if (waited >= 1.5f)
                    ready = TryLocalFloor104(original, out safeFeet, out floor);
                // Exhaust nearby cave probes first. Never enable gravity on an unchecked floor.
                if (!ready && waited >= 12f && probe104 < 6)
                {
                    ready = TrySurfaceRecovery(original,out safeFeet,out floor,true) &&
                        StableWorldAt(safeFeet, Unlimited.WorldStartupGate.CriticalRadius75, true, out _);
                    if (ready)
                    {
                        Unlimited.StartupDiagnostics.Mark($"STEP104 surface rescue {original} -> {safeFeet}");
                        probePose104 = safeFeet;
                        retryPose104 = surfacePose104 = true;
                    }
                }
            }
            else if (visualsReady && ((elapsed >= 20f && !initialWorldGate) ||
                (elapsed >= 1f && (!restoredFromSave || aboveSurface))))
                ready = TrySurfaceRecovery(original,out safeFeet,out floor,!runtimeRecovery65);
        }
        if (!visualsReady) floorWait104 = -1f;
        Unlimited.DigTiming.StartupState("playerFloorReady",ready?1:0);
        if (!ready)
        {
            if(runtimeRecovery65)ReportMovementGate65("floor-recovery-wait",original);
            if(initialWorldGate && visualsReady)initialWorldGate.WaitingForFloor();
            startupFloor=null; stableFloorChecks=0;
            return true; // never release gravity on a missing collider
        }
        if (startupFloor==floor && (safeFeet-stableStartupPosition).sqrMagnitude < .01f)
            stableFloorChecks++;
        else
        {
            startupFloor=floor; stableStartupPosition=safeFeet; stableFloorChecks=1;
        }
        if (stableFloorChecks < 5) return true;
        if(initialWorldGate && !visualsReady)return true;
        // Recenter the initial streaming window if an invalid save required
        // recovery to a different floor. Do not expose the new view early.
        if(initialWorldGate && (surfacePose104 || (safeFeet-transform.position).sqrMagnitude>4f))
        {
            floorWait104 = -1f;
            retryPose104 = surfacePose104 = false;
            transform.position=safeFeet;Physics.SyncTransforms();
            stableFloorChecks=0;initialWorldGate.Recenter();
            return true;
        }
        FinishStartup(safeFeet);
        return false;
    }

    int groundReadyFrame65=-1;
    Vector3 groundReadyPosition65;
    private bool RecoverIfStartupFloorCrossed()
    {
        using var timing66=Unlimited.DigTiming.Measure("66.playerRecover");
        worldStreamingBlocked=false;
        if(flying || !controller.enabled)return false;
        Vector3 p=transform.position;
        // Freeze rather than integrate gravity into an unloaded terrain tile or
        // a saved density column that has not yet restored its geometry.
        if(!StableWorldAt(p,.65f,false,out string reason))
        {
            // A streaming tile can be recycled just after the first hand-off.
            // Re-arm at a confirmed grounded pose only, never during a fall.
            if (Time.unscaledTime < startupProtectionUntil && controller.isGrounded &&
                !jumpWindup && !jumpFlight && !support105 && hasGroundAnchor)
            {
                Note107("re-arm on tile change " + reason);
                startupFloor=null;
                hasGroundAnchor=false;
                StartSupported105();
                return !support105;
            }
            verticalVelocity=0f;worldStreamingBlocked=true;
            ReportMovementGate65(reason,p);
            return true;
        }
        groundReadyFrame65=Time.frameCount;groundReadyPosition65=p;
        if(hasGroundAnchor && !controller.isGrounded)
        {
            float height=0f;
            bool knownSurface=ReadyTerrain(p,out var tile,out height,out bool solid) && tile;
            // Entering a real terrain hole (e.g. a dug shaft) is legitimate.
            if(knownSurface && !solid)lastGroundWasSurface=false;
            bool surfaceCrossed=lastGroundWasSurface && knownSurface && solid && p.y<height-.35f;
            Vector3 delta=p-lastGroundAnchor;
            bool nearOldFloor=delta.y<-.45f && delta.x*delta.x+delta.z*delta.z<1f &&
                (GroundWasReplaced() || Time.unscaledTime<startupProtectionUntil);
            if(surfaceCrossed || nearOldFloor)
            {
                // Never invent a floor over a legitimate excavation. Only recover
                // onto a real cooked collider at the new/current XZ.
                Vector3 check=p;
                check.y=surfaceCrossed?height:lastGroundAnchor.y;
                Physics.SyncTransforms();
                bool recovered=TryStartupGround(check,out Vector3 safeFeet,out Collider floor,false) &&
                    safeFeet.y>=check.y-.25f;
                if(!recovered && surfaceCrossed)
                    recovered=TrySurfaceRecovery(check,out safeFeet,out floor,false);
                if(recovered)
                {
                    controller.enabled=false;
                    transform.position=safeFeet;
                    startupFloor=floor;
                    FinishStartup(safeFeet);
                    ReportMovementGate65("floor-recovery-reanchor",p);
                    return true;
                }
                if(surfaceCrossed)
                {
                    // No physics fall while a still-solid heightfield is
                    // present but its replacement collider has not settled.
                    verticalVelocity=0f;worldStreamingBlocked=true;
                    ReportMovementGate65("surface-floor-recovery",p);
                    return true;
                }
            }
        }
        if(controller.isGrounded && Time.unscaledTime>=nextGroundAnchorSample)
        {
            nextGroundAnchorSample=Time.unscaledTime+.15f;
            if(TryStartupGround(p,out _,out Collider currentFloor,false))RememberGround(p,currentFloor);
        }
        return false;
    }

    private void SavePosition()
    {
        if (cover109 || support105 || !savePlayerPosition || !positionInitialized || IsWaitingForWorld || !Application.isPlaying) return;
        // Never overwrite the last valid pose with a position sampled while falling.
        if (!flying && (!controller || !controller.enabled || !controller.isGrounded)) return;
        var p = transform.position;
        if (!Finite(p.x) || !Finite(p.y) || !Finite(p.z)) return;
        string json=JsonUtility.ToJson(new PositionSnapshot {
            position = p, yaw = transform.eulerAngles.y, pitch = cameraRotationX, flying = flying
        });
        // Keep the legacy preference as well as a portable copy next to the inventory.
        // Retry a failed file write on the next save rather than erasing the old pose.
        if(!positionFileBlocked && !string.IsNullOrEmpty(positionFile) && json!=lastPositionFileJson)
        {
            try { Unlimited.ProgressSaveFile.Write(positionFile,json);lastPositionFileJson=json; }
            catch(System.Exception e){Debug.LogWarning("[PlayerPosition] File save: "+e.Message);}
        }
        PlayerPrefs.SetString(positionKey,json);
        PlayerPrefs.Save();
    }

    private void LateUpdate()
    {
        using var startupPhase72=Unlimited.WorldStartupGate.Loading?Unlimited.StartupDiagnostics.Measure("PlayerController.LateUpdate",false):default;

        // Input and movement have already run before any terrain query.
        if (support105) PollSupport105();
        if (Time.unscaledTime < nextPositionSave) return;
        nextPositionSave = Time.unscaledTime + Mathf.Max(1f, positionSaveInterval);
        SavePosition();
    }
    private void OnApplicationPause(bool paused) { if (paused) SavePosition(); }
    private void OnApplicationFocus(bool focused) { if(!focused && Application.isMobilePlatform) SavePosition(); }
    private void OnApplicationQuit() { SavePosition(); }
    private void OnDisable()
    {
        SavePosition();
        if (support105) support105.enabled = false;
    }
    private void OnEnable()
    {
        if (support105) support105.enabled = true;
    }

    // A fixed, scene-local support. It must not move with the character or be
    // detected as terrain by the ground probe, digging tools or save system.
    private BoxCollider support105;
    private Vector3 origin105;
    private float nextProbe105, firstReady105;
    private const float Half105 = 4f;

    private void StartSupported105()
    {
        worldStreamingBlocked = false;
        if (flying)
        {
            FinishStartup(transform.position);
            return;
        }
        origin105 = transform.position;
        var pad = new GameObject("Unlimited temporary spawn support");
        if (pad.scene != gameObject.scene)
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(pad, gameObject.scene);
        pad.hideFlags = HideFlags.DontSave;
        int layer = 2;
        if (Physics.GetIgnoreLayerCollision(gameObject.layer, layer))
        {
            layer = 0;
            while (layer < 32 && Physics.GetIgnoreLayerCollision(gameObject.layer, layer)) layer++;
            if (layer == 32)
            {
                Destroy(pad);
                Debug.LogError("[Spawn107] All player layer collisions disabled. Check Physics settings.");
                BeginStartupWait();
                Note107("No physical collision layer available");
                return;
            }
        }
        pad.layer = layer;
        pad.transform.position = origin105 - Vector3.up * .125f;
        support105 = pad.AddComponent<BoxCollider>();
        support105.size = new Vector3(Half105 * 2f, .25f, Half105 * 2f);
        Physics.SyncTransforms();
        // A just-created collider can be absent from the query broadphase.
        // Its box is defined at the feet. Do not use a raycast to gate the input loop.
        handoff107 = 0;
        retryPose104=surfacePose104=false;
        probe104=0;
        firstReady105 = -1f;
        nextProbe105 = 0f;
        Note107($"box created at {origin105}, layer={layer}");
        FinishStartup(origin105);
    }

    private void DropSupport105()
    {
        if (!support105) return;
        support105.enabled = false;
        Destroy(support105.gameObject);
        support105 = null;
    }

    private void OnDestroy() { DropSupport105(); if(cover109) Destroy(cover109); }

    private void PollSupport105()
    {
        if (!support105) return;
        if (flying) { DropSupport105(); return; }
        if (Time.unscaledTime < nextProbe105 || jumpFlight || jumpWindup) return;
        nextProbe105 = Time.unscaledTime + .12f;
        Vector3 p = transform.position;
        // This also raises movementPriority65 for a pending saved column.
        if (!HybridDensityPatchProbe.StartupIndexReady76 ||
            !StableWorldAt(p,.65f,false,out _)) { handoff107=0; return; }
        if (firstReady105 < 0f) firstReady105 = Time.unscaledTime;
        float waited = Time.unscaledTime - firstReady105;
        Physics.SyncTransforms();
        Vector3 feet;
        Collider floor;
        bool found = TryStartupGround(p,out feet,out floor,false);
        if (!found && restoredFromSave && waited >= 1.5f)
            found = TryLocalFloor104(p,out feet,out floor);
        if (!found && (!restoredFromSave || waited >= 12f))
            found = TrySurfaceRecovery(p,out feet,out floor,false);
        if (!found || !floor || floor == support105 ||
            !StableWorldAt(feet,.65f,false,out _) || !StartupCapsuleClear(feet))
        { handoff107=0; return; }
        // Only the hand-off waits. Input stays live while the tile settles.
        if (startupFloor != floor) { startupFloor=floor; handoff107=0; }
        if (++handoff107 < 3) return;
        Note107($"handoff ground={floor.name} feet={feet}");

        // Atomic hand-off. No gravity step between removing support and landing.
        controller.enabled = false;
        DropSupport105();
        transform.position = feet;
        Physics.SyncTransforms();
        controller.enabled = true;
        verticalVelocity = 0f;
        startupProtectedPosition = feet;
        startupProtectionUntil = Time.unscaledTime + 4f;
        RememberGround(feet,floor);
        Debug.Log($"[Spawn107] Real ground {floor.name} at {feet}, elapsed={Time.unscaledTime-restoreStarted:F2}s");
    }

    private Vector3 LimitToSupport105(Vector3 delta)
    {
        Vector3 p = transform.position;
        float edge = Mathf.Max(0f,Half105 - controller.radius *
            Mathf.Max(Mathf.Abs(transform.lossyScale.x),Mathf.Abs(transform.lossyScale.z)) - .2f);
        delta.x = Mathf.Clamp(p.x+delta.x,origin105.x-edge,origin105.x+edge)-p.x;
        delta.z = Mathf.Clamp(p.z+delta.z,origin105.z-edge,origin105.z+edge)-p.z;
        return delta;
    }

    // Wall time continues during an editor stall. No per-frame disk writes.
    private readonly System.Diagnostics.Stopwatch clock107 = new System.Diagnostics.Stopwatch();
    private string path107;
    private bool input107, moved107, contact107;
    private double nextTrace107, lastTick107;
    private int handoff107;
    private void Note107(string message)
    {
        try
        {
            if (path107 == null)
            {
                string root = Application.isEditor ? System.IO.Path.GetDirectoryName(Application.dataPath) : Application.persistentDataPath;
                path107 = System.IO.Path.Combine(root, "Unlimited_Spawn107_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".txt");
            }
            System.IO.File.AppendAllText(path107, $"{clock107.Elapsed.TotalSeconds:F3}s frame={Time.frameCount} {message}\n");
        }
        catch (System.Exception) { }
    }

    private void TraceFrame107()
    {
        double now=clock107.Elapsed.TotalSeconds;
        if (now>180) return;
        if (now-lastTick107>1.0) Note107($"frame gap={now-lastTick107:F3}s");
        lastTick107=now;
        if (now<nextTrace107 || (moved107 && !support105 && !worldStreamingBlocked && now>15)) return;
        nextTrace107=now+3;
        Note107($"pos={transform.position} temp={support105!=null} enabled={controller.enabled} waiting={restoringPosition} world={Unlimited.WorldStartupGate.Loading} ui={InventoryRuntime.BlocksPlayerMovement} menu={Unlimited.RuntimePerformance.IsOpen} streaming={worldStreamingBlocked} mobile={mobile} focus={Application.isFocused} scale={Time.timeScale} input={input107} moved={moved107}");
    }

    private void Awake()
    {
        clock107.Start();
#if UNITY_EDITOR
        if (long.TryParse(UnityEditor.SessionState.GetString("Unlimited.Play107",""),out long playTicks))
        {
            double seconds=(System.DateTime.UtcNow.Ticks-playTicks)/(double)System.TimeSpan.TicksPerSecond;
            Note107($"Play request to Awake={seconds:F3}s");
        }
#endif
        Note107("Player Awake");
        controller = GetComponent<CharacterController>();
        if (controller == null) controller = gameObject.AddComponent<CharacterController>();
        flying = false;
        verticalVelocity = 0f;
        lastSpaceTime = -100f;
        controller.radius = 0.4f;
        controller.height = 1.7f;
        controller.center = new Vector3(0f, controller.height * 0.5f, 0f);

        playerCamera = GetComponentInChildren<Camera>();
        if (playerCamera == null)
        {
            var cameraObject = new GameObject("PlayerCamera");
            cameraObject.transform.SetParent(transform, false);
            cameraObject.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            playerCamera = cameraObject.AddComponent<Camera>();
            playerCamera.fieldOfView = 75f;
        }
        playerCamera.useOcclusionCulling=false; // streamed geometry is not part of baked visibility data
        // Apply eye height to scene cameras as well as runtime-created cameras.
        // Preserve their horizontal offset, even if the camera is nested.
        if (playerCamera.transform != transform)
        {
            Vector3 eye = transform.InverseTransformPoint(playerCamera.transform.position);
            eye.y = 1.5f;
            playerCamera.transform.position = transform.TransformPoint(eye);
        }

        homePosition=transform.position; homeRotation=transform.rotation;
        RestorePosition();
        BeginStartupWait();
        cover109=initialWorldGate=gameObject.AddComponent<Unlimited.WorldStartupGate>();
        initialWorldGate.Begin();
        Note107("Step109 loading screen active");
    }

    private void Start()
    {
        Note107("Start");
        mobile = Application.isMobilePlatform || forceMobileControlsInEditor;
        if (mobile)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            touchControls = MobileTouchControls.Create();
        }
        else
        {
            // A visible cursor can click a creature independently of the centre ray.
            Cursor.lockState = CursorLockMode.Confined;
            Cursor.visible = true;
        }
        lionVisual = GetComponent<LionGuardianPlayerVisual>();
        if (!lionVisual) lionVisual = gameObject.AddComponent<LionGuardianPlayerVisual>();
        lionVisual.Initialize(playerCamera);
        Unlimited.StartupDiagnostics.Mark("Player visual initialized");
        combat = GetComponent<Unlimited.Mobs.PlayerCombat>();
        if (!combat) combat=gameObject.AddComponent<Unlimited.Mobs.PlayerCombat>();
        combat.Setup(this, playerCamera, lionVisual);
        InventoryRuntime.Attach(this);
        if (!GetComponent<Unlimited.Mobs.TestMonsterSpawner>()) gameObject.AddComponent<Unlimited.Mobs.TestMonsterSpawner>();

        Note107("Player Start complete");
        Debug.Log("PlayerController initialized. Mobile controls: " + mobile);
    }

    public void ResetVerticalVelocityAfterBuild()
    {
        verticalVelocity = 0f;
    }

    private bool CanResumeWalking()
    {
        Physics.SyncTransforms();
        Vector3 center = transform.TransformPoint(controller.center);
        float radius = controller.radius * Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.z));
        float half = Mathf.Max(0f, controller.height * Mathf.Abs(transform.lossyScale.y) * 0.5f - radius);
        foreach (var hit in Physics.OverlapCapsule(center - transform.up * half, center + transform.up * half, radius, ~0, QueryTriggerInteraction.Ignore))
            if (hit && hit.transform != transform && !hit.transform.IsChildOf(transform)) return false;
        return true;
    }

    private bool WaitForControls109()
    {
        if (!cover109) return false;
        using var gateTrace111 = Unlimited.StartupDiagnostics.Measure("PlayerController.ControlGate111", false);
        string reason = null;
        if (initialWorldGate || restoringPosition) reason = "Restoring player position";
        else if (support105 || worldStreamingBlocked) reason = "Waiting for runtime collision";
        else if (Time.deltaTime <= 0f) reason = "Waiting for simulation";
        else if (mobile && touchControls == null) reason = "Initializing touch controls";
        else if (InventoryRuntime.BlocksPlayerMovement || Unlimited.RuntimePerformance.IsOpen) reason = "Waiting for input unlock";
        else if (!flying)
        {
            if (!controller.enabled) controller.enabled = true;
            if (!controller.isGrounded)
            {
                MoveOnGround(Vector3.zero, Vector2.zero, false, false);
                reason = "Settling player on floor";
            }
            else if (!StableWorldAt(transform.position, 1.5f, false, out var detail))
                reason = "Preparing movement area: " + detail;
        }
        if (reason != null)
        {
            cover109.ControlWait110(reason);
            return true;
        }
        if (flying) controller.enabled = !noclipWhileFlying;
        if (touchControls != null) { touchControls.ConsumeLookDelta(); touchControls.ConsumeJump(); }
        Unlimited.StartupDiagnostics.Mark("[StartupGate] Runtime controls ready; entering input path");
        cover109.Complete();
        cover109 = null;
        return false;
    }

    private void Update()
    {
        TraceFrame107();
        using var timing = Unlimited.DigTiming.Measure("playerUpdate");
        Unlimited.DigTiming.StartupState("playerWaiting", restoringPosition ? 1 : 0);
        if(Unlimited.DigTiming.Recording) {
            Unlimited.DigTiming.StartupState("66.playerFlying",flying?1:0);
            Unlimited.DigTiming.StartupState("66.playerDtMs",Mathf.RoundToInt(Time.deltaTime*1000f));
        }
        if ((!Unlimited.WorldStartupGate.Loading || (initialWorldGate && initialWorldGate.DeadlineReached75)) &&
            Keyboard.current != null && Keyboard.current.f6Key.wasPressedThisFrame)
        {
            TeleportHome();return;
        }
        if(!cover109 && !Unlimited.WorldStartupGate.Loading && lionVisual && Keyboard.current!=null && Keyboard.current.f5Key.wasPressedThisFrame &&
            !InventoryRuntime.BlocksPlayerMovement && !Unlimited.RuntimePerformance.IsOpen)
        {
            if(combat)combat.ClearTarget();
            lionVisual.CycleCamera();
            lionVisual.ApplyLook(0f,cameraRotationX);
        }
        if (playerCamera == null || (!support105 && (WaitForRestoredWorld() || RecoverIfStartupFloorCrossed())))
        {
            if (cover109) { if (!initialWorldGate) cover109.ControlWait110("Waiting for runtime floor recovery"); }
            if (lionVisual) lionVisual.SetMotion(Vector2.zero, false, true);
            return;
        }
        if (WaitForControls109()) return;
        if (InventoryRuntime.BlocksPlayerMovement || Unlimited.RuntimePerformance.IsOpen)
        {
            if (touchControls != null) { touchControls.ConsumeLookDelta(); touchControls.ConsumeJump(); }
            if(jumpWindup)CancelJump();
            if(!flying && controller.enabled)MoveOnGround(Vector3.zero,Vector2.zero,false,false);
            else if(lionVisual)lionVisual.SetMotion(Vector2.zero,false,true);
            return;
        }

        float lookX, lookY;
        Vector2 move;
        bool running, jump;
        var keyboard = Keyboard.current;
        var mouse = Mouse.current;
        using(Unlimited.DigTiming.Measure("66.playerInput")) {
        if (mobile)
        {
            Vector2 delta = touchControls != null ? touchControls.ConsumeLookDelta() : Vector2.zero;
            lookX = delta.x * touchLookSensitivity;
            lookY = delta.y * touchLookSensitivity;
            move = touchControls != null ? touchControls.Move : Vector2.zero;
#if UNITY_EDITOR
            if (move.sqrMagnitude<.0001f && keyboard!=null)
                move=Vector2.ClampMagnitude(new Vector2((keyboard.dKey.isPressed?1:0)-(keyboard.aKey.isPressed?1:0),
                    (keyboard.wKey.isPressed?1:0)-(keyboard.sKey.isPressed?1:0)),1f);
#endif
            running = touchControls != null && touchControls.Running;
            jump = touchControls != null && touchControls.ConsumeJump();
        }
        else
        {
            // The visible mouse moves freely within the game window and
            // its ordinary delta still turns the player/camera. On the
            // actual click frame, leave the displayed view unchanged so
            // the cursor ray addresses the object the user clicked.
            if(keyboard!=null && keyboard.escapeKey.wasPressedThisFrame)desktopCursorReleased=true;
            if(mouse!=null && mouse.leftButton.wasPressedThisFrame &&
                DesktopPointerAim.TryGetPosition(out _) && !InventoryRuntime.BlocksWorldInput &&
                !Unlimited.HybridWorld.GridBrush.BlocksDesktopClick())desktopCursorReleased=false;
            var cursorMode=desktopCursorReleased?CursorLockMode.None:CursorLockMode.Confined;
            if(Cursor.lockState!=cursorMode)Cursor.lockState=cursorMode;
            if(!Cursor.visible)Cursor.visible=true;
            Vector2 mouseDelta = mouse!=null && DesktopPointerAim.TryGetPosition(out _) &&
                !mouse.leftButton.wasPressedThisFrame && !mouse.rightButton.wasPressedThisFrame
                ? mouse.delta.ReadValue():Vector2.zero;
            lookX = mouseDelta.x * mouseSensitivity * 0.1f;
            lookY = mouseDelta.y * mouseSensitivity * 0.1f;
            move = keyboard != null ? new Vector2(
                (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1f : 0f) -
                (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1f : 0f),
                (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1f : 0f) -
                (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1f : 0f)) : Vector2.zero;
            running = keyboard != null && keyboard.leftShiftKey.isPressed;
            jump = keyboard != null && keyboard.spaceKey.wasPressedThisFrame;

        }

            if (enableCreativeFlight && jump)
            {
                if (Time.unscaledTime - lastSpaceTime <= (mobile ? Mathf.Max(0.5f, doubleSpaceInterval) : doubleSpaceInterval))
                {
                    if (flying && noclipWhileFlying && !CanResumeWalking())
                    {
                        lastSpaceTime = -100f;
                        jump = false;
                    }
                    else { flying = !flying; CancelJump(); hasGroundAnchor=false; }
                    verticalVelocity = 0f;
                    lastSpaceTime = -100f;
                    jump = false;
                }
                else lastSpaceTime = Time.unscaledTime;
            }
        if (mobile && touchControls != null) touchControls.SetFlying(flying);
        }

        cameraRotationX = Mathf.Clamp(cameraRotationX - lookY, -85f, 85f);
        Vector3 movement;
        using(Unlimited.DigTiming.Measure("66.playerLook")) {
        if(lionVisual) {
            lionVisual.ApplyLook(lookX,cameraRotationX);
            movement=lionVisual.MovementDirection(move);
            // In orbit the character may turn toward its movement, but not the camera.
            lionVisual.ApplyLook(0f,cameraRotationX);
        } else {
            transform.Rotate(Vector3.up*lookX);
            playerCamera.transform.localRotation=Quaternion.Euler(cameraRotationX,0f,0f);
            movement=Vector3.ClampMagnitude(transform.right*move.x+transform.forward*move.y,1f);
        }
        }
        if (flying)
        {
            DropSupport105();
            CancelJump();
            if (lionVisual) lionVisual.SetMotion(Vector2.zero, false, true);
            float vertical = mobile ? (touchControls != null ? touchControls.FlightVertical : 0f) :
                (keyboard != null && keyboard.spaceKey.isPressed ? 1f : 0f) - (keyboard != null && keyboard.leftShiftKey.isPressed ? 1f : 0f);
            Vector3 flyDirection = Vector3.ClampMagnitude(movement + Vector3.up * vertical, 1f);
            float speed = (mobile ? running : keyboard != null && keyboard.leftCtrlKey.isPressed) ? fastFlySpeed : flySpeed;
            if (noclipWhileFlying)
            {
                if (controller.enabled) controller.enabled = false;
                transform.position += flyDirection * speed * Time.deltaTime;
            }
            else
            {
                if (!controller.enabled) controller.enabled = true;
                MoveController66(flyDirection * speed * Time.deltaTime);
            }
            return;
        }
        if (!controller.enabled) controller.enabled = true;
        Vector3 before107=transform.position;
        bool requested107=move.sqrMagnitude>0.0001f;
        if (requested107 && !input107) { input107=true; Note107($"first input {move} direction={movement}"); }
        MoveOnGround(movement,move,running,jump);
        if (requested107 && !moved107)
        {
            Vector3 advance=transform.position-before107;
            if (advance.x*advance.x+advance.z*advance.z>0.000001f)
            {
                moved107=true;
                Note107($"first horizontal movement delta={advance} temp={support105!=null}");
            }
        }
    }

    void CancelJump()
    {
        jumpWindup=false;jumpFlight=false;
        if(lionVisual)lionVisual.EndJump();
    }

    void MoveOnGround(Vector3 movement,Vector2 input,bool running,bool jump)
    {
        using var timing66=Unlimited.DigTiming.Measure("66.playerGroundMove");
        float dt=Time.deltaTime;
        Vector3 next=transform.position+movement*(running?runSpeed:walkSpeed)*dt;
        // Reuse the current-pose check from RecoverIfStartupFloorCrossed
        // if it ran this frame at the same position. Exiting flight did not
        // run that check, so it must still validate the floor here.
        if(!support105 && (groundReadyFrame65!=Time.frameCount || !groundReadyPosition65.Equals(transform.position)) &&
            !StableWorldAt(transform.position,.65f,false,out var currentReason)){
            verticalVelocity=0f;worldStreamingBlocked=true;
            ReportMovementGate65(currentReason,transform.position);
            if(lionVisual)lionVisual.SetMotion(Vector2.zero,false,false);
            return;
        }
        if(!support105 && movement.sqrMagnitude>0f && !StableWorldAt(next,.65f,false,out var reason)){
            ReportMovementGate65(reason,next);
            movement=Vector3.zero;input=Vector2.zero;
        }
        float g=Mathf.Max(.01f,-gravity);
        if(controller.isGrounded && verticalVelocity<0f)verticalVelocity=-2f;
        if(jump && controller.isGrounded && !jumpWindup && !jumpFlight)
        {
            float launch=Mathf.Sqrt(Mathf.Max(.01f,jumpHeight)*2f*g);
            jumpFlightDuration=2f*launch/g;
            jumpWindup=true;jumpPhaseStart=Time.time;
            if(lionVisual)lionVisual.BeginJump(jumpFlightDuration);
        }

        if(jumpWindup)
        {
            if(!controller.isGrounded)CancelJump();
            else
            {
                float progress=Mathf.Clamp01((Time.time-jumpPhaseStart)/Mathf.Max(.01f,jumpFlightDuration));
                // The source FBX starts its take-off around 27% of the clip.
                // Keep both controller and camera at ground level during this phase.
                if(progress<1f)
                {
                    verticalVelocity=-2f;
                    MoveController66(Vector3.down*(2f*dt));
                    if(lionVisual) {
                        lionVisual.SetJumpProgress(progress*.27f);
                        lionVisual.SetMotion(Vector2.zero,false,false);
                    }
                    return;
                }
                jumpWindup=false;jumpFlight=true;jumpPhaseStart=Time.time;
                startupProtectionUntil=0f;
                verticalVelocity=Mathf.Sqrt(Mathf.Max(.01f,jumpHeight)*2f*g);
            }
        }

        verticalVelocity-=g*dt;
        Vector3 velocity=movement*(running?runSpeed:walkSpeed);
        velocity.y=verticalVelocity;
        CollisionFlags flags=MoveWithWallProbe65(velocity*dt);
        if((flags&CollisionFlags.Above)!=0 && verticalVelocity>0f)verticalVelocity=0f;
        if(jumpFlight)
        {
            if(controller.isGrounded && verticalVelocity<=0f)
                CancelJump();
            else if(lionVisual)
            {
                float t=Mathf.Clamp01((Time.time-jumpPhaseStart)/Mathf.Max(.01f,jumpFlightDuration));
                // Align the source clip's apex (40%) and landing (about 62%)
                // with the controller parabola, rather than applying FBX lift twice.
                lionVisual.SetJumpProgress(t<=.5f?Mathf.Lerp(.27f,.40f,t*2f):Mathf.Lerp(.40f,.62f,(t-.5f)*2f));
            }
        }
        if(lionVisual)lionVisual.SetMotion(input,running,!controller.isGrounded && verticalVelocity>0f);
    }

    // Step65 diagnostics: distinguish an explicit software movement gate
    // from real CharacterController side contacts. F8 enables the probe.
    bool captureMove65;
    Collider blockingCollider65;
    Vector3 attemptedDirection65,blockingNormal65,blockingPoint65;
    float blockingScore65,blockedSeconds65,nextGateNote65,nextContactNote65;
    string previousGate65;

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if(!captureMove65 || hit==null || !hit.collider)return;
        if(input107 && !moved107 && hit.normal.y < .6f && !contact107)
        {
            contact107=true;
            Note107($"first side contact={hit.collider.name} normal={hit.normal}");
        }
        float score=-Vector3.Dot(attemptedDirection65,hit.normal);
        if(score<=blockingScore65)return;
        blockingScore65=score;
        blockingCollider65=hit.collider;
        blockingNormal65=hit.normal;
        blockingPoint65=hit.point;
    }

    CollisionFlags MoveController66(Vector3 delta)
    {
        using var timing66=Unlimited.DigTiming.Measure("66.characterMove");
        return controller.Move(support105 ? LimitToSupport105(delta) : delta);
    }

    CollisionFlags MoveWithWallProbe65(Vector3 delta)
    {
        using var timing66=Unlimited.DigTiming.Measure("66.playerWallProbe");
        if(!Unlimited.DigTiming.Recording)
        {
            blockedSeconds65=0;
            captureMove65=input107 && !moved107 && !contact107;
            try { return MoveController66(delta); }
            finally { captureMove65=false; }
        }
        Vector3 horizontal=new Vector3(delta.x,0,delta.z);
        float expected=horizontal.magnitude;
        if(expected<.0001f){blockedSeconds65=0;return MoveController66(delta);}
        Vector3 before=transform.position;
        attemptedDirection65=horizontal/expected;
        blockingCollider65=null;blockingScore65=.05f;
        captureMove65=true;
        CollisionFlags flags;
        try{flags=MoveController66(delta);}
        finally{captureMove65=false;}
        float advance=Vector3.Dot(transform.position-before,attemptedDirection65);
        if(advance>=expected*.35f){blockedSeconds65=0;return flags;}
        blockedSeconds65+=Mathf.Min(Time.unscaledDeltaTime,.25f);
        Unlimited.DigTiming.Count("65.lowAdvanceFrames",1);
        if((flags&CollisionFlags.Sides)!=0)Unlimited.DigTiming.Count("65.sideContactFrames",1);
        if(blockedSeconds65>=.20f && Time.unscaledTime>=nextContactNote65){
            nextContactNote65=Time.unscaledTime+.75f;
            var hit=blockingCollider65;
            var at=hit?blockingPoint65:before+horizontal;
            var detail=hit?DescribeCollider65(hit,at):"no opposing collider callback";
            Unlimited.DigTiming.Note($"[CaveWall65] PHYSICS flags={flags} feet={before:F3} target={(before+horizontal):F3}"+
                $" advance={advance:F4}/{expected:F4} blockedSec={blockedSeconds65:F2}"+
                $" contact={at:F3} normal={(hit?blockingNormal65:Vector3.zero):F3} {detail} "+
                HybridDensityPatchProbe.DescribeMovementArea65(at,hit));
        }
        return flags;
    }
    void ReportMovementGate65(string reason,Vector3 point)
    {
        blockedSeconds65=0f;
        if(!Unlimited.DigTiming.Recording)return;
        Unlimited.DigTiming.Count("65.moveGate."+reason,1);
        if(previousGate65==reason&&Time.unscaledTime<nextGateNote65)return;
        previousGate65=reason;nextGateNote65=Time.unscaledTime+.75f;
        Unlimited.DigTiming.Note($"[CaveWall65] GATE reason={reason} feet={transform.position:F3} target={point:F3} "+
            HybridDensityPatchProbe.DescribeMovementArea65(point,null));
    }
    static string DescribeCollider65(Collider col,Vector3 at)
    {
        string detail=$"collider={col.name} type={col.GetType().Name} id={col.GetEntityId()} "+
            $"object={col.gameObject.name} parent={(col.transform.parent?col.transform.parent.name:"none")} "+
            $"enabled={col.enabled} active={col.gameObject.activeInHierarchy} layer={col.gameObject.layer} bounds={col.bounds}";
        if(col is MeshCollider mc){
            var mf=col.GetComponent<MeshFilter>();var mr=col.GetComponent<MeshRenderer>();
            var mesh=mc.sharedMesh;
            detail+=$" mesh={(mesh?mesh.name:"none")} meshId={(mesh?mesh.GetEntityId().ToString():"none")}"+
                $" vertices={(mesh?mesh.vertexCount:0)} renderMatches={(mf&&mf.sharedMesh==mesh)} renderEnabled={(mr&&mr.enabled)}";
            var clip=col.GetComponent<CaveReplacementClip>();
            if(clip)detail+=" "+clip.DescribeMovementClip65();
        }
        if(col is TerrainCollider tc){
            var t=col.GetComponent<Terrain>();
            detail+=$" terrainData={(tc.terrainData?tc.terrainData.name:"none")} terrainMatches={(t&&t.terrainData==tc.terrainData)} drawHeightmap={(t&&t.drawHeightmap)}";
            if(t&&tc.terrainData&&t.terrainData==tc.terrainData){
                var d=tc.terrainData;var o=t.GetPosition();
                float u=(at.x-o.x)/d.size.x,v=(at.z-o.z)/d.size.z;
                int res=d.holesResolution;
                if(res>0&&u>=0f&&u<=1f&&v>=0f&&v<=1f){
                    bool hole=d.IsHole(Mathf.Min(res-1,Mathf.FloorToInt(u*res)),Mathf.Min(res-1,Mathf.FloorToInt(v*res)));
                    detail+=$" terrainHoleAtContact={hole} terrainY={o.y+d.GetInterpolatedHeight(u,v):F3}";
                }
            }
        }
        return detail;
    }
}
