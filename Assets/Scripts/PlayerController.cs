using UnityEngine;
using UnityEngine.InputSystem;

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

    private CharacterController controller;
    private Camera playerCamera;
    private float verticalVelocity;
    private float cameraRotationX;
    private MobileTouchControls touchControls;
    private bool mobile;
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
    private float nextPositionSave, restoreStarted, nextFloorCheck;
    private bool restoringPosition, positionInitialized;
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
        if (!savePlayerPosition || !PlayerPrefs.HasKey(positionKey)) return;
        try
        {
            var state = JsonUtility.FromJson<PositionSnapshot>(PlayerPrefs.GetString(positionKey));
            if (state == null || !Finite(state.position.x) || !Finite(state.position.y) || !Finite(state.position.z) || !Finite(state.yaw) || !Finite(state.pitch)) return;
            controller.enabled = false;
            transform.SetPositionAndRotation(state.position, Quaternion.Euler(0f, state.yaw, 0f));
            cameraRotationX = Mathf.Clamp(state.pitch, -85f, 85f);
            playerCamera.transform.localRotation = Quaternion.Euler(cameraRotationX, 0f, 0f);
            flying = state.flying && enableCreativeFlight;
            verticalVelocity = 0f;
            restoringPosition = true;
            restoreStarted = Time.unscaledTime;
            nextFloorCheck = restoreStarted + 1f;
        }
        catch (System.Exception e) { Debug.LogWarning("[PlayerPosition] Restore failed: " + e.Message); controller.enabled = true; }
    }

    private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);

    private bool WaitForRestoredWorld()
    {
        if (!restoringPosition) return false;
        if (Time.unscaledTime < nextFloorCheck) return true;
        // Waiting for streamed collision does not require a global physics sync every rendered frame.
        nextFloorCheck = Time.unscaledTime + 0.1f;
        using var timing = Unlimited.DigTiming.Measure("playerFloorWait");
        using (Unlimited.DigTiming.Measure("playerFloorSync")) Physics.SyncTransforms();
        // The controller is disabled, so the ray cannot hit the player itself.
        bool floorReady = Physics.Raycast(transform.position + Vector3.up * 0.25f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore);
        Unlimited.DigTiming.StartupState("playerFloorReady",floorReady?1:0);
        if (!floorReady && !flying && Time.unscaledTime - restoreStarted < 20f) return true;
        if (!floorReady && !flying)
        {
            // Never drop the player into unloaded underground geometry.
            if (!enableCreativeFlight) return true;
            flying = true;
        }
        controller.enabled = !(flying && noclipWhileFlying);
        restoringPosition = false;
        Unlimited.DigTiming.Count("playerRestoreFinished", 1);
        verticalVelocity = 0f;
        return false;
    }

    private void SavePosition()
    {
        if (!savePlayerPosition || !positionInitialized || restoringPosition || !Application.isPlaying) return;
        var p = transform.position;
        if (!Finite(p.x) || !Finite(p.y) || !Finite(p.z)) return;
        PlayerPrefs.SetString(positionKey, JsonUtility.ToJson(new PositionSnapshot {
            position = p, yaw = transform.eulerAngles.y, pitch = cameraRotationX, flying = flying
        }));
        PlayerPrefs.Save();
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime < nextPositionSave) return;
        nextPositionSave = Time.unscaledTime + Mathf.Max(1f, positionSaveInterval);
        SavePosition();
    }
    private void OnApplicationPause(bool paused) { if (paused) SavePosition(); }
    private void OnApplicationQuit() { SavePosition(); }
    private void OnDisable() { SavePosition(); }

    private void Start()
    {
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
        // Apply eye height to scene cameras as well as runtime-created cameras.
        // Preserve their horizontal offset, even if the camera is nested.
        if (playerCamera.transform != transform)
        {
            Vector3 eye = transform.InverseTransformPoint(playerCamera.transform.position);
            eye.y = 1.5f;
            playerCamera.transform.position = transform.TransformPoint(eye);
        }

        mobile = Application.isMobilePlatform || forceMobileControlsInEditor;
        if (mobile)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            touchControls = MobileTouchControls.Create();
        }
        else
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
        RestorePosition();
        if (!GetComponent<Unlimited.Mobs.TestMonsterSpawner>()) gameObject.AddComponent<Unlimited.Mobs.TestMonsterSpawner>();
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

    private void Update()
    {
        using var timing = Unlimited.DigTiming.Measure("playerUpdate");
        Unlimited.DigTiming.StartupState("playerWaiting", restoringPosition ? 1 : 0);
        if (playerCamera == null || WaitForRestoredWorld()) return;

        float lookX, lookY;
        Vector2 move;
        bool running, jump;
        var keyboard = Keyboard.current;
        var mouse = Mouse.current;
        if (mobile)
        {
            Vector2 delta = touchControls != null ? touchControls.ConsumeLookDelta() : Vector2.zero;
            lookX = delta.x * touchLookSensitivity;
            lookY = delta.y * touchLookSensitivity;
            move = touchControls != null ? touchControls.Move : Vector2.zero;
            running = touchControls != null && touchControls.Running;
            jump = touchControls != null && touchControls.ConsumeJump();
        }
        else
        {
            Vector2 mouseDelta = mouse != null ? mouse.delta.ReadValue() : Vector2.zero;
            lookX = mouseDelta.x * mouseSensitivity * 0.1f;
            lookY = mouseDelta.y * mouseSensitivity * 0.1f;
            move = keyboard != null ? new Vector2(
                (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1f : 0f) -
                (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1f : 0f),
                (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1f : 0f) -
                (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1f : 0f)) : Vector2.zero;
            running = keyboard != null && keyboard.leftShiftKey.isPressed;
            jump = keyboard != null && keyboard.spaceKey.wasPressedThisFrame;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && !Unlimited.HybridWorld.GridBrush.BlocksDesktopClick())
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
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
                    else flying = !flying;
                    verticalVelocity = 0f;
                    lastSpaceTime = -100f;
                    jump = false;
                }
                else lastSpaceTime = Time.unscaledTime;
            }
        if (mobile && touchControls != null) touchControls.SetFlying(flying);

        transform.Rotate(Vector3.up * lookX);
        cameraRotationX = Mathf.Clamp(cameraRotationX - lookY, -85f, 85f);
        playerCamera.transform.localRotation = Quaternion.Euler(cameraRotationX, 0f, 0f);

        Vector3 movement = transform.right * move.x + transform.forward * move.y;
        movement = Vector3.ClampMagnitude(movement, 1f);
        if (flying)
        {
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
                controller.Move(flyDirection * speed * Time.deltaTime);
            }
            return;
        }
        if (!controller.enabled) controller.enabled = true;
        if (controller.isGrounded)
        {
            if (verticalVelocity < 0f) verticalVelocity = -2f;
            if (jump) verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
        }
        verticalVelocity += gravity * Time.deltaTime;
        Vector3 velocity = movement * (running ? runSpeed : walkSpeed);
        velocity.y = verticalVelocity;
        controller.Move(velocity * Time.deltaTime);
    }
}
