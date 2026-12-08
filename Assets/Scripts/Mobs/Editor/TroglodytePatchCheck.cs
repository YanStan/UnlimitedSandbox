using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Unlimited.Mobs.Editor
{
    public static class TroglodytePatchCheck
    {
        [MenuItem("Unlimited/Assets/Check Troglodyte V4")]
        public static void Check()
        {
            var text=new StringBuilder();
            text.AppendLine("Troglodyte V4 — compiled patch");
            text.AppendLine("Project: "+Application.dataPath);
            string path=MobCatalog.CreatureModelPath("Troglodyte");
            text.AppendLine("Compiled model path: "+path);
            bool exists=File.Exists(path);
            text.AppendLine("GLB on disk: "+exists);
            if(exists&&!EditorApplication.isPlaying)
            {
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
            }
            var model=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var body=AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Monsters/Troglodyte/Troglodyte.mat");
            var motion=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Animations/Troglodyte/Troglodyte.bytes");
            var e=MobCatalog.CreateCreatureEntry("Troglodyte",model,body,motion);
            e.surfaceMaterials=new[]{body,AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Monsters/Troglodyte/TroglodyteUpperJaw.mat")};
            bool ok=e!=null && e.model;
            text.AppendLine("Imported GameObject: "+ok);
            if(ok)
            {
                int skins=e.model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length;
                text.AppendLine("Skinned meshes: "+skins+" (expected 12)");
                text.AppendLine("Motion bytes: "+(e.crabMotion?e.crabMotion.bytes.Length:0)+" (expected 690016)");
                text.AppendLine("Materials: "+(e.material?"body OK":"body missing")+
                    ", "+(e.surfaceMaterials!=null&&e.surfaceMaterials.Length>1&&e.surfaceMaterials[1]?"teeth OK":"teeth missing"));
                ok=skins>0 && e.crabMotion && e.material && e.surfaceMaterials!=null && e.surfaceMaterials.Length>1 && e.surfaceMaterials[1];
            }
            if(EditorApplication.isPlaying)
            {
                var mobs=UnityEngine.Object.FindObjectsByType<TestMonster>(FindObjectsInactive.Include,FindObjectsSortMode.None)
                    .Where(m=>m.name=="Troglodyte").ToArray();
                text.AppendLine("Troglodytes in scene: "+mobs.Length);
                foreach(var mob in mobs)
                {
                    text.AppendLine("Position: "+mob.transform.position);
                    text.AppendLine("Active: "+mob.gameObject.activeInHierarchy);
                }
                ok &= mobs.Length==1;
            }
            EditorUtility.DisplayDialog(ok?"Troglodyte V4: OK":"Troglodyte V4: check failed",text.ToString(),"OK");
        }
    }
}
