using UnityEditor;
using UnityEngine;

namespace Unlimited.EditorTools
{
    [InitializeOnLoad]
    internal static class UnlimitedGroundWarmup
    {
        const string Path = "Assets/Materials/GrassRock/UnlimitedGrassRockSlope.shader";
        static UnlimitedGroundWarmup()
        {
            if (Application.isBatchMode) return;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode)
                    SessionState.SetString("Unlimited.Play107",System.DateTime.UtcNow.Ticks.ToString());
            };
            EditorApplication.delayCall += Queue;
        }

        static void Queue()
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode && !BuildPipeline.isBuildingPlayer)
                Prepare();
        }

        static void Prepare()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(Path);
            if (!shader || !shader.isSupported) return;
            var mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                int pass = mat.FindPass("ForwardLit");
                if (pass < 0) return;
                if (RenderSettings.fog)
                {
                    mat.EnableKeyword(RenderSettings.fogMode == FogMode.Linear ? "FOG_LINEAR" :
                        RenderSettings.fogMode == FogMode.Exponential ? "FOG_EXP" : "FOG_EXP2");
                }
                for (int i = 0; i < 2; i++)
                {
                    if (i == 1) mat.EnableKeyword("UNLIMITED_DENSITY_DEEP_ROCK");
                    if (!ShaderUtil.IsPassCompiled(mat, pass))
                        ShaderUtil.CompilePass(mat, pass, false);
                }
            }
            finally { Object.DestroyImmediate(mat); }
        }
    }
}
