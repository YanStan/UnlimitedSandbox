using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Unlimited.Editor
{
    // Explicit opt-in: never changes desktop texture/audio imports or removes game content.
    public static class UnlimitedSmallAndroidBuild
    {
        [MenuItem("Unlimited/Android/1. Apply small APK settings")]
        public static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode first.");
            var target = NamedBuildTarget.Android;
            PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetIl2CppCodeGeneration(target, Il2CppCodeGeneration.OptimizeSize);
            PlayerSettings.SetManagedStrippingLevel(target, ManagedStrippingLevel.Medium);
            PlayerSettings.stripEngineCode = true;
            PlayerSettings.Android.minifyRelease = true;
            EditorUserBuildSettings.development = false;
            EditorUserBuildSettings.allowDebugging = false;
            EditorUserBuildSettings.connectProfiler = false;
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = false;

            // Include Resources and enabled scenes; do not guess which content is unused.
            string[] assets = Unlimited.Mobs.Editor.UnlimitedAssetLayout.BuildDependencies();
            int textures = 0, audio = 0;
            var changed = new List<string>();
            try
            {
                for (int i = 0; i < assets.Length; i++)
                {
                    string path = assets[i];
                    EditorUtility.DisplayProgressBar("Small Android APK", path, (float)i / Mathf.Max(1, assets.Length));
                    if (AssetImporter.GetAtPath(path) is TextureImporter t)
                    {
                        // Readable data, HDR, terrain splats, cubemaps and special textures
                        // are deliberately untouched. Preserve resolution and alpha.
                        if (t.isReadable || t.textureShape != TextureImporterShape.Texture2D ||
                            (t.textureType != TextureImporterType.Default && t.textureType != TextureImporterType.NormalMap &&
                             t.textureType != TextureImporterType.Sprite) ||
                            path.EndsWith(".hdr", StringComparison.OrdinalIgnoreCase) ||
                            path.EndsWith(".exr", StringComparison.OrdinalIgnoreCase) ||
                            path.IndexOf("lightmap", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            path.IndexOf("splat", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        var p = t.GetPlatformTextureSettings("Android");
                        // Preserve intentionally customized platform imports except Lion maps.
                        bool lion = path.StartsWith("Assets/lionGuardian/Textures/", StringComparison.Ordinal);
                        bool sedge = path=="Assets/MapMagic/Demo/Grass/Textures/Sedge.tif";
                        if (p.overridden && !lion && !sedge) continue;
                        var defaults = t.GetDefaultPlatformTextureSettings();
                        p.overridden = true;
                        p.maxTextureSize = lion ? 512 : sedge ? Mathf.Min(256,defaults.maxTextureSize) : defaults.maxTextureSize;
                        p.format = t.textureType == TextureImporterType.NormalMap
                            ? TextureImporterFormat.ETC2_RGBA8
                            : (t.DoesSourceTextureHaveAlpha() ? TextureImporterFormat.ETC2_RGBA8Crunched : TextureImporterFormat.ETC_RGB4Crunched);
                        p.textureCompression = TextureImporterCompression.CompressedHQ;
                        p.crunchedCompression = t.textureType != TextureImporterType.NormalMap;
                        p.compressionQuality = 75;
                        t.SetPlatformTextureSettings(p);
                        t.SaveAndReimport();
                        textures++;
                        changed.Add("Texture\t" + path);
                    }
                    else if (AssetImporter.GetAtPath(path) is AudioImporter a)
                    {
                        if (a.ContainsSampleSettingsOverride(BuildTargetGroup.Android)) continue;
                        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                        if (!clip || clip.length < 1f) continue;
                        var settings = a.defaultSampleSettings;
                        settings.compressionFormat = AudioCompressionFormat.Vorbis;
                        settings.quality = .45f;
                        if (a.SetOverrideSampleSettings(BuildTargetGroup.Android, settings))
                        {
                            a.SaveAndReimport();
                            audio++;
                            changed.Add("Audio\t" + path);
                        }
                    }
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
            AssetDatabase.SaveAssets();
            File.WriteAllLines("Unlimited_AndroidOptimization.txt", changed);
            Debug.Log("[SmallAPK] Applied Android ARM64 / IL2CPP size / medium stripping; textures=" + textures + ", audio=" + audio);
        }

        [MenuItem("Unlimited/Android/2. Build compressed APK")]
        public static void Build()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                Debug.LogError("[SmallAPK] Switch the active Build Profile to Android first.");
                return;
            }
            if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android) != ScriptingImplementation.IL2CPP ||
                PlayerSettings.Android.targetArchitectures != AndroidArchitecture.ARM64)
            { Debug.LogError("[SmallAPK] Run Apply small APK settings first."); return; }
            string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (scenes.Length == 0) { Debug.LogError("[SmallAPK] No enabled scenes."); return; }
            string output = EditorUtility.SaveFilePanel("Build compressed APK", "", "Unlimited", "apk");
            if (string.IsNullOrEmpty(output)) return;
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes = scenes, locationPathName = output, target = BuildTarget.Android,
                options = BuildOptions.CompressWithLz4HC | BuildOptions.DetailedBuildReport
            });
            UnlimitedCompilationDiagnostics.BuildSteps(report);
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException("Android APK build failed: " + report.summary.result);
            var sizes = report.packedAssets.SelectMany(p => p.contents)
                .Where(i => !string.IsNullOrEmpty(i.sourceAssetPath))
                .GroupBy(i => i.sourceAssetPath)
                .Select(g => new { Path = g.Key, Bytes = g.Sum(i => (decimal)i.packedSize) })
                .OrderByDescending(i => i.Bytes);
            File.WriteAllLines("Unlimited_APK_SizeReport.txt",
                new[] { "APK bytes: " + new FileInfo(output).Length, "Packed asset bytes\tAsset" }
                .Concat(sizes.Select(i => i.Bytes + "\t" + i.Path)));
            Debug.Log("[SmallAPK] APK: " + output + "; size report: Unlimited_APK_SizeReport.txt");
        }
    }
}
