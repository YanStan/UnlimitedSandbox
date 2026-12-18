using System;
using System.IO;
using UnityEngine;

namespace Unlimited.Materials
{
    internal static class RuntimeSurfaceCache
    {
        const int Size = 512;
        const string Version = "surface-v1";
        static Texture2D grass, rock, grass77;
        internal static bool Initialized { get; private set; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            Shader.SetGlobalFloat("_UnlimitedSurfaceBakeReady",0);
            Shader.SetGlobalFloat("_UnlimitedGrassBaked77Ready",0);
            grass=rock=grass77=null;Initialized=false;
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Initialize()
        {
            using var diagnostic=Unlimited.StartupDiagnostics.Measure("RuntimeSurfaceCache.Initialize");
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) { Initialized=true; return; }
            // STEP77 texture has been baked offline from GrassColor; no
            // procedural baking or GPU readback is needed for this albedo.
            try
            {
                using var bakedDiagnostic=Unlimited.StartupDiagnostics.Measure("RuntimeSurfaceCache.Grass77");
                grass77=Resources.Load<Texture2D>("UnlimitedGrassBaked77");
                if(grass77)
                {
                    Shader.SetGlobalTexture("_UnlimitedGrassBaked77",grass77);
                    Shader.SetGlobalFloat("_UnlimitedGrassBaked77Ready",1);
                    Unlimited.StartupDiagnostics.Mark("STEP77 GRASS BAKED READY "+grass77.width+"x"+grass77.height+
                        " "+grass77.format+" mips="+grass77.mipmapCount);
                }
                else Debug.LogWarning("[Grass77] Baked albedo missing; procedural fallback.");
            }
            catch(Exception e)
            {
                Shader.SetGlobalFloat("_UnlimitedGrassBaked77Ready",0);
                Debug.LogWarning("[Grass77] Procedural fallback: "+e.Message);
            }
            // Keep existing flags/textures for compatibility with any legacy
            // materials. The updated terrain shader does not sample old grass.
            Material baker = null;
            try
            {
                string folder = Path.Combine(Application.persistentDataPath, "TextureCache", Version);
                Shader shader = Resources.Load<Shader>("UnlimitedRuntimeSurfaceBake");
                grass = LoadOrBake(folder, "grass", 0, shader, ref baker);
                rock = LoadOrBake(folder, "rock", 1, shader, ref baker);
                Shader.SetGlobalTexture("_UnlimitedGrassBaked", grass);
                Shader.SetGlobalTexture("_UnlimitedRockBaked", rock);
                Shader.SetGlobalFloat("_UnlimitedSurfaceBakeReady", 1);
                Debug.Log("[SurfaceCache] Ready: " + folder);
            }
            catch (Exception e) { Debug.LogWarning("[SurfaceCache] Procedural fallback: " + e); }
            finally { if (baker != null) UnityEngine.Object.Destroy(baker); Initialized=true; }
        }
        static Texture2D LoadOrBake(string folder, string name, int kind, Shader shader, ref Material baker)
        {
            using var diagnostic=Unlimited.StartupDiagnostics.Measure("RuntimeSurfaceCache "+name);
            string path = Path.Combine(folder, name + ".rgba");
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true);
            tex.name = "Unlimited baked " + name;
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            try
            {
                byte[] bytes = null;
                try { if (File.Exists(path)) bytes = File.ReadAllBytes(path); } catch (IOException) { }
                if (bytes != null && bytes.Length == Size * Size * 4)
                {
                    tex.SetPixelData(bytes, 0);
                    Debug.Log("[SurfaceCache] Loaded " + name);
                }
                else
                {
                    if (shader == null || !shader.isSupported) throw new InvalidOperationException("Bake shader unavailable");
                    if (baker == null) baker = new Material(shader);
                    baker.SetFloat("_WorldScale", 1);
                    baker.SetFloat("_BakeKind", kind);
                    var rt = RenderTexture.GetTemporary(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                    var previous = RenderTexture.active;
                    bool oldSrgb = GL.sRGBWrite;
                    try
                    {
                        GL.sRGBWrite = false;
                        Graphics.Blit(Texture2D.whiteTexture, rt, baker);
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                    }
                    finally { RenderTexture.active = previous; GL.sRGBWrite = oldSrgb; RenderTexture.ReleaseTemporary(rt); }
                    try { Directory.CreateDirectory(folder); File.WriteAllBytes(path, tex.GetPixelData<byte>(0).ToArray()); }
                    catch (Exception e) { Debug.LogWarning("[SurfaceCache] Cache write: " + e.Message); }
                    Debug.Log("[SurfaceCache] Generated " + name);
                }
                tex.Apply(true, true);
                return tex;
            }
            catch { UnityEngine.Object.Destroy(tex); throw; }
        }
    }
}
