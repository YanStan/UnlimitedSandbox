using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Unlimited.Rendering
{
    public sealed class UnlimitedRenderScale : MonoBehaviour
    {
        static readonly float[] Scales = {1f, .85f, .75f, 2f/3f, .5f};
        static readonly string[] Names = {"Native", "Ultra Quality", "Quality", "Balanced", "Performance", "Auto"};
        const string Prefix = "Unlimited.RenderScale.";
        static UnlimitedRenderScale instance;
        UniversalRenderPipelineAsset asset;
        float originalScale, originalSharpness;
        bool originalOverride;
        UpscalingFilterSelection originalFilter;
        int mode, targetIndex;
        static readonly int[] Targets = {20, 30, 45, 60};
        bool fsr, menu;
        float scale, fps, elapsed, nextAdjust, showUntil;
        int frames, slowWindows, fastWindows;
        string filterName = "Unavailable";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { instance = null; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (instance != null) return;
            var go = new GameObject("Unlimited Render Scale");
            DontDestroyOnLoad(go);
            go.AddComponent<UnlimitedRenderScale>();
        }
        void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
            mode = Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "Mode", 4), 0, 5);
            targetIndex = Mathf.Clamp(PlayerPrefs.GetInt(Prefix + "Target", 1), 0, 3);
            fsr = PlayerPrefs.GetInt(Prefix + "FSR", 1) != 0;
            scale = mode == 5 ? .75f : Scales[mode];
            Bind();
        }
        void Restore()
        {
            if (asset == null) return;
            asset.renderScale = originalScale;
            asset.upscalingFilter = originalFilter;
            asset.fsrOverrideSharpness = originalOverride;
            asset.fsrSharpness = originalSharpness;
            asset = null;
        }
        void Bind()
        {
            var current = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (current == asset) return;
            Restore();
            asset = current;
            if (asset == null) return;
            originalScale = asset.renderScale;
            originalFilter = asset.upscalingFilter;
            originalOverride = asset.fsrOverrideSharpness;
            originalSharpness = asset.fsrSharpness;
            Apply();
        }
        bool CanUseFSR()
        {
            // Conservative guard for old GPUs; URP also performs its own capability checks.
            return SystemInfo.graphicsShaderLevel >= 45 && SystemInfo.graphicsDeviceType != GraphicsDeviceType.OpenGLES3;
        }
        void Apply()
        {
            if (asset == null) return;
            asset.renderScale = scale;
            bool useFSR = fsr && scale < .999f && CanUseFSR();
            asset.upscalingFilter = useFSR ? UpscalingFilterSelection.FSR : UpscalingFilterSelection.Linear;
            asset.fsrOverrideSharpness = useFSR;
            asset.fsrSharpness = .35f;
            filterName = useFSR ? "FSR requested" : "Bilinear";
        }
        void Save()
        {
            PlayerPrefs.SetInt(Prefix + "Mode", mode);
            PlayerPrefs.SetInt(Prefix + "Target", targetIndex);
            PlayerPrefs.SetInt(Prefix + "FSR", fsr ? 1 : 0);
            PlayerPrefs.Save();
        }
        void Select(int value)
        {
            mode = value;
            scale = mode == 5 ? .75f : Scales[mode];
            slowWindows = fastWindows = frames = 0; elapsed = 0;
            nextAdjust = Time.realtimeSinceStartup + 4f;
            Apply(); Save(); showUntil = Time.realtimeSinceStartup + 4f;
            Debug.Log("[RenderScale] " + Status());
        }
        void Update()
        {
            Bind();
#if ENABLE_INPUT_SYSTEM
            var kb = Keyboard.current;
            if (kb != null && kb.f11Key.wasPressedThisFrame) Select((mode + 1) % Names.Length);
            if (kb != null && kb.f12Key.wasPressedThisFrame) menu = !menu;
#elif ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.F11)) Select((mode + 1) % Names.Length);
            if (Input.GetKeyDown(KeyCode.F12)) menu = !menu;
#endif
            elapsed += Time.unscaledDeltaTime; frames++;
            if (elapsed < 1.5f) return;
            fps = frames / elapsed; elapsed = 0; frames = 0;
            if (mode != 5 || asset == null || menu || Time.timeScale == 0 || Time.realtimeSinceStartup < nextAdjust) return;
            int target = Targets[targetIndex];
            slowWindows = fps < target * .9f ? slowWindows + 1 : 0;
            fastWindows = fps > target * 1.15f ? fastWindows + 1 : 0;
            float next = scale;
            if (slowWindows >= 2) next = Mathf.Max(.5f, scale - .05f);
            else if (fastWindows >= 3) next = Mathf.Min(1f, scale + .05f);
            if (Mathf.Abs(next - scale) < .001f) return;
            scale = next; slowWindows = fastWindows = 0;
            nextAdjust = Time.realtimeSinceStartup + 3f;
            Apply();
        }
        string Status()
        {
            return $"{Names[mode]} | {scale:P0} | ~{Mathf.RoundToInt(Screen.width * scale)}x{Mathf.RoundToInt(Screen.height * scale)} | {fps:F1} FPS | {filterName}";
        }
        // The mobile HUD owns the Graphics button now. F11/F12 still work
        // on desktop. Never draw a second unscaled IMGUI button over PACK.
        internal static void ToggleMenu()
        {
            if(instance)instance.menu=!instance.menu;
        }
        internal static void HideMenu()
        {
            if(instance)instance.menu=false;
        }
        void OnGUI()
        {
            if ((Application.isMobilePlatform || global::MobileTouchControls.Active!=null) &&
                Unlimited.Items.InventoryRuntime.IsOpen)
            {
                menu=false;
                return;
            }
            if (!menu)
            {
                if (Time.realtimeSinceStartup < showUntil) GUI.Box(new Rect(8, 55, Mathf.Min(570, Screen.width - 16), 32), Status());
                return;
            }
            float w = Mathf.Min(400, Screen.width - 16);
            GUILayout.BeginArea(new Rect(8, 55, w, Mathf.Min(410, Screen.height - 60)), GUI.skin.box);
            GUILayout.Label(Status());
            for (int i = 0; i < Names.Length; i++)
                if (GUILayout.Button((mode == i ? "> " : "") + Names[i], GUILayout.Height(30))) Select(i);
            if (GUILayout.Button("Target FPS: " + Targets[targetIndex])) { targetIndex = (targetIndex + 1) % Targets.Length; slowWindows = fastWindows = 0; Save(); }
            if (GUILayout.Button("Upscaler: " + (fsr ? "FSR if supported" : "Bilinear"))) { fsr = !fsr; Apply(); Save(); }
            if (GUILayout.Button("Close")) menu = false;
            GUILayout.EndArea();
        }
        void OnApplicationPause(bool paused) { if (!paused) { elapsed = 0; frames = slowWindows = fastWindows = 0; nextAdjust = Time.realtimeSinceStartup + 4f; } }
        void OnDestroy() { if (instance != this) return; Restore(); instance = null; }
    }
}
