using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Animations;

namespace Unlimited.Mobs
{
    public sealed class FireVortexSkullRing : MonoBehaviour
    {
        static GameObject cachedPrefab119;
        static AnimationClip cachedJaw119;
        static bool resourcesLoaded119;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetCache119()
        {
            cachedPrefab119 = null;
            cachedJaw119 = null;
            resourcesLoaded119 = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Preload119() => Warmup119();

        public static void Warmup119()
        {
            if (resourcesLoaded119) return;
            cachedPrefab119 = Resources.Load<GameObject>("FireVortex/SkullRing");
            AnimationClip clip = null;
            foreach (var c in Resources.LoadAll<AnimationClip>("FireVortex/SkullRing"))
                if (c.name.Contains("Open Close Jaw")) { clip = c; break; }
#if UNITY_EDITOR
            if (!clip) foreach (var a in UnityEditor.AssetDatabase.LoadAllAssetsAtPath("Assets/Resources/FireVortex/SkullRing.glb"))
                if (a is AnimationClip c && c.length > 0 && !c.name.StartsWith("__preview__")) { clip = c; break; }
#endif
            cachedJaw119 = clip;
            resourcesLoaded119 = true;
        }

        Transform ring;
        PlayableGraph graph;
        Material fire;
        Vector3 angles;
        public static void Attach(Transform root, Transform visual, Material source)
        {
            Warmup119();
            var prefab = cachedPrefab119;
            if (!prefab || !source) { Debug.LogWarning("[FireVortex] Skull ring asset or fire material missing"); return; }
            var renderers = visual.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            var pivot = new GameObject("OrbitingSkulls").transform;
            pivot.SetParent(root, false);
            pivot.position = bounds.center;
            pivot.localScale = Vector3.one * 2.5f * Mathf.Max(1f, (Mathf.Max(bounds.size.x, bounds.size.z)/1.2f*.5f + .24f)/1.05f);
            // Follow the fire visual grounding correction without inheriting a new world scale.
            pivot.SetParent(visual.parent, true);
            var model = Instantiate(prefab, pivot, false);
            var component = pivot.gameObject.AddComponent<FireVortexSkullRing>();
            component.ring = pivot;
            foreach (var r in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var original = r.sharedMaterial;
                var texture = original ? original.mainTexture : null;
                if (original && !texture && original.HasProperty("_BaseMap")) texture = original.GetTexture("_BaseMap");
                component.fire = new Material(source);
                if (texture) component.fire.SetTexture("_BaseMap", texture);
                component.fire.SetFloat("_Overlay", .68f);
                r.sharedMaterial = component.fire;
                r.updateWhenOffscreen = true;
            }
            AnimationClip clip = cachedJaw119;
            if (!clip) { Debug.LogWarning("[FireVortex] Jaw animation not imported"); return; }
            var animator = model.GetComponent<Animator>();
            if (!animator) animator = model.AddComponent<Animator>();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            component.graph = PlayableGraph.Create("SkullJawLoop");
            var playable = AnimationClipPlayable.Create(component.graph, clip);
            playable.SetApplyFootIK(false);
            playable.SetDuration(double.PositiveInfinity);
            var output = AnimationPlayableOutput.Create(component.graph, "Jaw", animator);
            output.SetSourcePlayable(playable);
            component.graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            component.graph.Play();
            component.jaw = playable;
            component.duration = clip.length;
        }
        AnimationClipPlayable jaw;
        float duration, elapsed;
        void LateUpdate()
        {
            using var profile1195=Unlimited.DigTiming.Measure("1195.fireRingLate");
            angles += new Vector3(23f, 47f, 31f) * Time.deltaTime;
            angles = new Vector3(angles.x % 360f, angles.y % 360f, angles.z % 360f);
            ring.localRotation = Quaternion.Euler(angles);
            if (graph.IsValid() && duration > 0f)
            {
                elapsed = Mathf.Repeat(elapsed + Time.deltaTime, duration);
                jaw.SetTime(elapsed);
                graph.Evaluate(0f);
            }
        }
        void OnDestroy()
        {
            if (graph.IsValid()) graph.Destroy();
            if (fire) Destroy(fire);
        }
    }
}
