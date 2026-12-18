using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Unlimited.Mobs.Editor
{
    public static class UnlimitedAssetLayout
    {
        const string Materials = "Assets/Materials/";
        const string Animations = "Assets/Animations/";
        static string[] Paths() => AssetDatabase.GetAllAssetPaths().Where(p=>p.StartsWith("Assets/",StringComparison.Ordinal)&&!AssetDatabase.IsValidFolder(p)).ToArray();
        static bool IsAnim(string p) => p.EndsWith(".anim",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".controller",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".overrideController",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".mask",StringComparison.OrdinalIgnoreCase);
        static bool IsShader(string p) => p.EndsWith(".shader",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".hlsl",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".compute",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".shadergraph",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".shadersubgraph",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".cginc",StringComparison.OrdinalIgnoreCase);
        static bool IsMaterial(string p) => p.EndsWith(".mat",StringComparison.OrdinalIgnoreCase);
        static bool IsOurBake(string p)
        {
            string name=Path.GetFileNameWithoutExtension(p);
            if(!p.EndsWith(".png",StringComparison.OrdinalIgnoreCase))return false;
            return name=="MonsterIce_Albedo"||name=="MonsterIce_Normal"||name=="MossCobble_Albedo"||name=="MossCobble_Normal"||name=="ReferenceGrass"||name.StartsWith("TreeImpostor",StringComparison.OrdinalIgnoreCase);
        }
        static bool InEditor(string p) => p.Split('/').Contains("Editor");
        static bool InResources(string p) => p.Split('/').Contains("Resources") && !InEditor(p);
        static bool OwnPath(string p) => p.StartsWith("Assets/Scripts/",StringComparison.Ordinal)||p.StartsWith("Assets/Models/Monsters/",StringComparison.Ordinal)||p.StartsWith("Assets/StoneSentinel/",StringComparison.Ordinal)||p.StartsWith(Materials,StringComparison.Ordinal);
        internal static string[] BuildDependencies()
        {
            using var diagStartup=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("AssetLayout.BuildDependencies");
            var roots=EditorBuildSettings.scenes.Where(s=>s.enabled&&File.Exists(s.path)).Select(s=>s.path)
                .Concat(Paths().Where(p=>InResources(p)||p.StartsWith("Assets/StreamingAssets/",StringComparison.Ordinal))).Concat(PlayerSettings.GetPreloadedAssets().Where(a=>a).Select(AssetDatabase.GetAssetPath)).Where(p=>!string.IsNullOrEmpty(p)).Distinct().ToArray();
            return AssetDatabase.GetDependencies(roots,true).Where(p=>p.StartsWith("Assets/",StringComparison.Ordinal)).Distinct().ToArray();
        }
        internal static bool IsRaster(string p)
        {
            string e=Path.GetExtension(p).ToLowerInvariant();
            if(new[]{".png",".jpg",".jpeg",".tga",".bmp",".psd",".tif",".tiff",".exr",".hdr",".dds",".gif",".webp",".ktx",".ktx2"}.Contains(e))return true;
            var type=AssetDatabase.GetMainAssetTypeAtPath(p);
            if(type!=null&&typeof(Texture).IsAssignableFrom(type)&&type!=typeof(RenderTexture))return true;
            if(e==".glb"||e==".gltf"||e==".fbx"||e==".blend")return AssetDatabase.LoadAllAssetRepresentationsAtPath(p).Any(a=>a is Texture2D||a is Texture2DArray||a is Cubemap);
            return false;
        }
        // Explicit source-data exception for the hybrid creature materials.
        // These are 64x64 authored maps, not baked procedural textures.
        static bool IsCreatureSource64(string p)
        {
            bool allowed = false;
            foreach (string id in new[] { "CrystalCrab", "ShellBeetle", "BladeMantis", "ArmoredRhino" })
            {
                string prefix = "Assets/Materials/Monsters/"+id+"/Source64/";
                if (p == prefix+"BaseColor64.jpg" || p == prefix+"Normal64.png" || p == prefix+"RoughMetal64.jpg") { allowed = true; break; }
            }
            // The Ophanim's six original material slots use ten authored 64px maps.
            if (!allowed) allowed =
                p == "Assets/Materials/Monsters/Ophanim/Slot1/Source64/BaseColor64.png" ||
                p == "Assets/Materials/Monsters/Ophanim/Slot1/Source64/Normal64.png" ||
                p == "Assets/Materials/Monsters/Ophanim/Slot1/Source64/RoughMetal64.png" ||
                p == "Assets/Materials/Monsters/Ophanim/Slot2/Source64/BaseColor64.png" ||
                p == "Assets/Materials/Monsters/Ophanim/Slot4/Source64/BaseColor64.png" ||
                p == "Assets/Materials/Monsters/Ophanim/Slot4/Source64/Normal64.png" ||
                p == "Assets/Materials/Monsters/Ophanim/Slot4/Source64/RoughMetal64.png" ||
                p == "Assets/Materials/Monsters/Ophanim/Slot5/Source64/BaseColor64.png" ||
                p == "Assets/Materials/Monsters/Ophanim/Slot5/Source64/Normal64.png" ||
                p == "Assets/Materials/Monsters/Ophanim/Slot5/Source64/RoughMetal64.png";
            // Wyvern: only these five original 64px source maps.
            if (!allowed) allowed =
                p == "Assets/Materials/Monsters/Wyvern/Slot0/Source64/BaseColor64.png" ||
                p == "Assets/Materials/Monsters/Wyvern/Slot0/Source64/Normal64.png" ||
                p == "Assets/Materials/Monsters/Wyvern/Slot0/Source64/RoughMetal64.png" ||
                p == "Assets/Materials/Monsters/Wyvern/Slot0/Source64/Emission64.png" ||
                p == "Assets/Materials/Monsters/Wyvern/Slot2/Source64/BaseColor64.png";
            // Only the three original Treant maps, downsampled to 64 px.
            if (!allowed) allowed =
                p == "Assets/Materials/Monsters/Treant/Source64/BaseColor64.jpg" ||
                p == "Assets/Materials/Monsters/Treant/Source64/Normal64.png" ||
                p == "Assets/Materials/Monsters/Treant/Source64/Mask64.png";
            if (!allowed)
                for(int i=0;i<2;i++)
                {
                    string prefix="Assets/Materials/Monsters/Velociraptor/Slot"+i+"/Source64/";
                    if(p==prefix+"BaseColor64.png" || p==prefix+"Normal64.png" || p==prefix+"RoughMetal64.png") allowed=true;
                }
            if(!allowed)allowed=p=="Assets/Materials/Monsters/Troglodyte/Body_Albedo64.png" ||
                p=="Assets/Materials/Monsters/Troglodyte/Eye_Albedo64.png" ||
                p=="Assets/Materials/Monsters/Troll2/Body_D_64.png" ||
                p=="Assets/Materials/Monsters/FireVortex/Emission64.png";
            if (!allowed) return false;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
            return tex && tex.width == 64 && tex.height == 64;
        }
        static bool IsLionSource512(string p)
        {
            switch(p)
            {
                case "Assets/lionGuardian/Textures/Texture1/T_Skin1_LionGuard_Armor_Albedo.tga":
                case "Assets/lionGuardian/Textures/Texture1/T_Skin1_LionGuard_Armor_Normal.tga":
                case "Assets/lionGuardian/Textures/Texture1/T_Skin1_LionGuard_Armor_Occlusion.tga":
                case "Assets/lionGuardian/Textures/Texture1/T_Skin1_LionGuard_Armor_metalness_gloss.tga":
                case "Assets/lionGuardian/Textures/Texture1/T_Skin1_LionGuard_Halbert_Albedo.tga":
                case "Assets/lionGuardian/Textures/Texture1/T_Skin1_LionGuard_Halbert_Normal.tga":
                case "Assets/lionGuardian/Textures/Texture1/T_Skin1_LionGuard_Halbert_Occlusion.tga":
                case "Assets/lionGuardian/Textures/Texture1/T_Skin1_LionGuard_Halbert_metalness_gloss.tga":
                case "Assets/lionGuardian/Textures/Texture2/T_Skin2_LionGuard_Armor_Albedo.tga":
                case "Assets/lionGuardian/Textures/Texture2/T_Skin2_LionGuard_Armor_Normal.tga":
                case "Assets/lionGuardian/Textures/Texture2/T_Skin2_LionGuard_Armor_Occlusion.tga":
                case "Assets/lionGuardian/Textures/Texture2/T_Skin2_LionGuard_Armor_metalness_gloss.tga":
                case "Assets/lionGuardian/Textures/Texture2/T_Skin2_LionGuard_Halbert_Albedo.tga":
                case "Assets/lionGuardian/Textures/Texture2/T_Skin2_LionGuard_Halbert_Normal.tga":
                case "Assets/lionGuardian/Textures/Texture2/T_Skin2_LionGuard_Halbert_Occlusion.tga":
                case "Assets/lionGuardian/Textures/Texture2/T_Skin2_LionGuard_Halbert_metalness_gloss.tga":
                case "Assets/lionGuardian/Textures/Texture3/T_Skin3_LionGuard_Armor_Albedo.tga":
                case "Assets/lionGuardian/Textures/Texture3/T_Skin3_LionGuard_Armor_Normal.tga":
                case "Assets/lionGuardian/Textures/Texture3/T_Skin3_LionGuard_Armor_Occlusion.tga":
                case "Assets/lionGuardian/Textures/Texture3/T_Skin3_LionGuard_Armor_metalness_gloss.tga":
                case "Assets/lionGuardian/Textures/Texture3/T_Skin3_LionGuard_Halbert_Albedo.tga":
                case "Assets/lionGuardian/Textures/Texture3/T_Skin3_LionGuard_Halbert_Normal.tga":
                case "Assets/lionGuardian/Textures/Texture3/T_Skin3_LionGuard_Halbert_Occlusion.tga":
                case "Assets/lionGuardian/Textures/Texture3/T_Skin3_LionGuard_Halbert_metalness_gloss.tga":
                case "Assets/lionGuardian/Textures/TextureBody/T_SkinAll_LionGuard_Body_Albedo.tga":
                case "Assets/lionGuardian/Textures/TextureBody/T_SkinAll_LionGuard_Body_Normal.tga":
                case "Assets/lionGuardian/Textures/TextureBody/T_SkinAll_LionGuard_Body_Occlusion.tga":
                case "Assets/lionGuardian/Textures/TextureBody/T_SkinAll_LionGuard_Body_metalness_gloss.tga":
                case "Assets/lionGuardian/Textures/Textures_Eyes/T_SkinAll_LionGuard_eye_Emmi.tga":
                case "Assets/lionGuardian/Textures/Textures_Eyes/T_SkinAll_LionGuard_eye_Emmi2.tga":
                case "Assets/lionGuardian/Textures/Textures_Eyes/T_SkinAll_LionGuard_eye_albedo red.tga":
                case "Assets/lionGuardian/Textures/Textures_Eyes/T_SkinAll_LionGuard_eye_albedo_blye.tga":
                case "Assets/lionGuardian/Textures/Textures_Eyes/T_SkinAll_LionGuard_eye_metall_gloss.tga":
                case "Assets/lionGuardian/Textures/Textures_Eyes/T_SkinAll_LionGuard_eye_normal.tga":
                    var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                    return tex && tex.width == 512 && tex.height == 512;
                default: return false;
            }
        }
        internal static string[] Violations(IEnumerable<string> paths) => paths.Where(p=>p.StartsWith("Assets/",StringComparison.Ordinal)&&!InEditor(p)&&
            (IsOurBake(p)||(IsRaster(p)&&!IsCreatureSource64(p)&&!IsLionSource512(p)&&p!="Assets/MapMagic/Demo/Grass/Textures/Sedge.tif")||IsAnim(p)&&!p.StartsWith(Animations,StringComparison.Ordinal)&&p!="Assets/lionGuardian/lionGuardian Animator Controller.controller"||OwnPath(p)&&(IsShader(p)||IsMaterial(p))&&!p.StartsWith(Materials,StringComparison.Ordinal))).Distinct().OrderBy(p=>p).ToArray();
        [MenuItem("Unlimited/Assets/Audit APK texture and animation dependencies")]
        public static void Audit() => AuditAndGetDependencies();
        internal static string[] AuditAndGetDependencies()
        {
            using var diagStartup=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("AssetLayout.Audit");
            var paths=Paths(); var deps=BuildDependencies(); var problems=Violations(deps);
            var baked=paths.Where(IsOurBake).ToArray(); var loose=paths.Where(p=>IsAnim(p)&&!p.StartsWith(Animations,StringComparison.Ordinal)).ToArray();
            var shaders=paths.Where(p=>OwnPath(p)&&(IsShader(p)||IsMaterial(p))&&!p.StartsWith(Materials,StringComparison.Ordinal)).ToArray();
            string report="Unlimited asset audit\nProject generated PNGs: "+baked.Length+"\n"+string.Join("\n",baked)+"\nStandalone animations outside Assets/Animations: "+loose.Length+"\n"+string.Join("\n",loose)+"\nOwn shaders/materials outside Assets/Materials: "+shaders.Length+"\n"+string.Join("\n",shaders)+"\nBuild dependency violations: "+problems.Length+"\n"+string.Join("\n",problems)+"\nNote: asset dependencies are a conservative estimate; the post-build report lists actual packed paths. Imported mixed model subassets are not standalone clips.\n";
            File.WriteAllText("Unlimited_AssetAudit.txt",report); Debug.Log("[AssetLayout] Report: Unlimited_AssetAudit.txt; potential build violations="+problems.Length);
            if(problems.Length>0)Debug.LogWarning("[AssetLayout] Layout warnings (do not block build):\n"+string.Join("\n",problems));
            return deps;
        }
    }
    public sealed class UnlimitedBuildAssetGuard : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        public int callbackOrder=>-100;
        public void OnPreprocessBuild(BuildReport report)
        {
            if(report.summary.platform!=BuildTarget.Android)return;
            var dependencies=UnlimitedAssetLayout.AuditAndGetDependencies();
            var raw = dependencies.Where(p =>
                p.StartsWith("Assets/StreamingAssets/", StringComparison.OrdinalIgnoreCase) &&
                UnlimitedAssetLayout.IsRaster(p)).ToArray();
            if(raw.Length > 0)
                throw new BuildFailedException("Raw texture/model files in StreamingAssets:\n" + string.Join("\n", raw));
        }
        public void OnPostprocessBuild(BuildReport report)
        {
            if(report.summary.platform!=BuildTarget.Android)return;
            var lines=new List<string>{"Actual Android build packed assets (where available):"};
            foreach(var packed in report.packedAssets)foreach(var item in packed.contents)
            {if(!string.IsNullOrEmpty(item.sourceAssetPath))lines.Add(item.packedSize+"\t"+item.sourceAssetPath);}
            File.WriteAllLines("Unlimited_APK_PackedAssets.txt",lines);
            Debug.Log("[AssetLayout] Wrote Unlimited_APK_PackedAssets.txt. Packed asset detail depends on BuildReport availability.");
        }
    }
}
