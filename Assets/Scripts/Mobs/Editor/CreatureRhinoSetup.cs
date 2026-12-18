using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Unlimited.Mobs
{
    [InitializeOnLoad]
    public sealed class CreatureRhinoSetup : IPreprocessBuildWithReport
    {
        const string CatalogPath="Assets/Resources/Unlimited/CreatureRhinoCatalog.asset";
        static CreatureRhinoSetup()
        {
            EditorApplication.delayCall+=()=>{if(!EditorApplication.isPlayingOrWillChangePlaymode)Setup(false);};
            EditorApplication.playModeStateChanged+=s=>{if(s==PlayModeStateChange.ExitingEditMode)Setup(false);};
        }
        public int callbackOrder=>-150;
        public void OnPreprocessBuild(BuildReport report)
        {
            Setup(true);
        }
        [MenuItem("Unlimited/Mobs/Install Creature Rhinoceros")]
        public static void Install(){Setup(true);}
        static void Setup(bool verbose)
        {
        using var diagStartup=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("CreatureRhinoSetup.Setup");
            try
            {
                var entry=CreatureRhinoResolver.Resolve(verbose);
                if(entry==null)return;
                if(!AssetDatabase.IsValidFolder("Assets/Resources"))AssetDatabase.CreateFolder("Assets","Resources");
                if(!AssetDatabase.IsValidFolder("Assets/Resources/Unlimited"))AssetDatabase.CreateFolder("Assets/Resources","Unlimited");
                var catalog=AssetDatabase.LoadAssetAtPath<MobCatalog>(CatalogPath);
                if(!catalog){catalog=ScriptableObject.CreateInstance<MobCatalog>();AssetDatabase.CreateAsset(catalog,CatalogPath);}
                var old=catalog.entries!=null && catalog.entries.Length==1?catalog.entries[0]:null;
                if(old==null || old.model!=entry.model || old.material!=entry.material || old.animationRoot!=entry.animationRoot || old.avatar!=entry.avatar ||
                    old.staticPreview!=entry.staticPreview || old.clips==null || !old.clips.SequenceEqual(entry.clips))
                {
                    catalog.entries=new[]{entry};
                    EditorUtility.SetDirty(catalog);AssetDatabase.SaveAssets();
                }
            }
            catch(Exception e){Debug.LogWarning("[Creature Rhinoceros] Catalog save failed. Editor Play Mode still resolves directly: "+e);}
        }
    }
}
