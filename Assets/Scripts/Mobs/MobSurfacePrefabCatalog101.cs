using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unlimited.Mobs
{
    // Optional edit-time visual prefab variants. They reference the original
    // imported model/meshes/materials and contain only renderer overrides.
    // No inactive scene pool, no runtime prefab generation or shader warmup.
    public sealed class MobSurfacePrefabCatalog101 : ScriptableObject
    {
        [Serializable]
        public sealed class Binding
        {
            public string species, animationModelName, sourceDependencyHash;
            public GameObject source, prepared;
            public Material material;
            public Material[] surfaces;
            public bool staticPreview,simpleAnimations;

            internal bool Matches(MobCatalog.Entry e)
            {
                if(e==null || !prepared || !source || source!=e.model ||
                    species!=e.name || animationModelName!=(e.animationModelName??string.Empty) ||
                    material!=e.material || staticPreview!=e.staticPreview ||
                    simpleAnimations!=e.simpleAnimations)return false;
                int count=surfaces?.Length??0;
                if(count!=(e.surfaceMaterials?.Length??0))return false;
                for(int i=0;i<count;i++)if(surfaces[i]!=e.surfaceMaterials[i])return false;
                return true;
            }
        }

        public Binding[] entries=Array.Empty<Binding>();
        static MobSurfacePrefabCatalog101 current;
#if UNITY_EDITOR
        // Validate once per catalog initialization, not per encounter.
        static readonly HashSet<Binding> staleEditorBindings=new();
#endif
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetSession(){
            current=null;
#if UNITY_EDITOR
            staleEditorBindings.Clear();
#endif
        }

        internal static void Use(MobSurfacePrefabCatalog101 catalog)
        {
            current=catalog;
#if UNITY_EDITOR
            staleEditorBindings.Clear();
            if(current && current.entries!=null)
                foreach(var b in current.entries)
                    if(b!=null && (!b.source || string.IsNullOrEmpty(b.sourceDependencyHash) || b.sourceDependencyHash!=DependencyHash(b.source)))
                    {
                        staleEditorBindings.Add(b);
                        Debug.LogWarning("[MobSurface101] Source changed; rebake "+b.species+". Using original model.");
                    }
#endif
            if(current)
                Debug.Log("[MobSurface101] Prepared renderer prefab entries: "+(current.entries?.Length??0));
        }

        internal static GameObject Resolve(MobCatalog.Entry e,bool record=true)
        {
            if(current && current.entries!=null)
                foreach(var binding in current.entries)
                {
                    if(binding==null)continue;
#if UNITY_EDITOR
                    if(staleEditorBindings.Contains(binding))continue;
#endif
                    if(binding.Matches(e))
                    {
                        if(record)Unlimited.DigTiming.Count("101.preparedPrefabHit",1);
                        return binding.prepared;
                    }
                }
            if(record)Unlimited.DigTiming.Count("101.sourcePrefab",1);
            return e.model;
        }

#if UNITY_EDITOR
        // Explicit, optional one-time Edit Mode action. Avoid auto-baking during
        // import, recompilation, Play, or Android build.
        const string OutputFolder="Assets/UnlimitedGenerated/Step101MobVisuals";
        const string ManifestPath="Assets/Resources/Unlimited/MobSurfacePrefabCatalog101.asset";
        static readonly string[] HeavySpecies={"Ursa Cub","Ursa Major","Ophanim","Blade Mantis"};

        [UnityEditor.MenuItem("Tools/Unlimited/Step101 - Bake heavy mob visuals",true)]
        static bool CanBake()=>!UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode;

        [UnityEditor.MenuItem("Tools/Unlimited/Step101 - Bake heavy mob visuals")]
        static void BakeHeavyVisuals()
        {
            if(!CanBake())return;
            var catalog=Resources.Load<MobCatalog>("Unlimited/MobCatalog");
            if(!catalog || catalog.entries==null)
            {
                Debug.LogError("[MobSurface101] Resources/Unlimited/MobCatalog is missing. No assets changed.");
                return;
            }

            var wanted=new List<MobCatalog.Entry>();
            foreach(string name in HeavySpecies)
            {
                bool found=false;
                foreach(var source in catalog.entries)
                {
                    if(source==null || source.name!=name || !source.model)continue;
                    wanted.Add(VisualConfig(source));found=true;break;
                }
                if(!found)Debug.LogWarning("[MobSurface101] "+name+" missing from saved MobCatalog; original runtime path remains available.");
            }
            if(wanted.Count==0)return;
            var manifest=UnityEditor.AssetDatabase.LoadAssetAtPath<MobSurfacePrefabCatalog101>(ManifestPath);
            if(!manifest && UnityEditor.AssetDatabase.LoadMainAssetAtPath(ManifestPath))
            {
                Debug.LogError("[MobSurface101] Manifest path is occupied by another asset. Nothing overwritten.");
                return;
            }

            EnsureFolder(OutputFolder);
            EnsureFolder("Assets/Resources/Unlimited");
            var output=new List<Binding>();
            if(manifest && manifest.entries!=null)
                foreach(var b in manifest.entries)if(b!=null && b.prepared)output.Add(b);
            int baked=0;
            bool cancelled=false;
            var preview=UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                for(int i=0;i<wanted.Count;i++)
                {
                    var e=wanted[i];
                    if(UnityEditor.EditorUtility.DisplayCancelableProgressBar(
                        "Unlimited Step101","Preparing "+e.name,(float)i/wanted.Count))
                    {cancelled=true;break;}
                    GameObject instance=null;
                    try
                    {
                        if(e.model.scene.IsValid() || !UnityEditor.PrefabUtility.IsPartOfPrefabAsset(e.model))
                        {
                            Debug.LogWarning("[MobSurface101] Not a persistent prefab/model asset: "+e.name);
                            continue;
                        }
                        // Connected prefab instance in a preview scene: no modification
                        // of the imported source or the user's open scene.
                        instance=UnityEditor.PrefabUtility.InstantiatePrefab(e.model,preview) as GameObject;
                        if(!instance)throw new InvalidOperationException("Could not instantiate prefab");
                        instance.name=string.IsNullOrEmpty(e.animationModelName)?"Visual":e.animationModelName;
                        var renderers=instance.GetComponentsInChildren<Renderer>(true);
                        var scratch=new List<Material>(8);
                        int count=0;bool changed=false;
                        foreach(var r in renderers)
                        {
                            if(!(r is MeshRenderer)&&!(r is SkinnedMeshRenderer))continue;
                            count++;
                            bool m=TestMonsterSpawner.AssignSurfaces101(r,e,instance.transform,scratch);
                            bool f=TestMonsterSpawner.ConfigureRenderer101(r,e,null,false);
                            if(m||f)
                            {
                                changed=true;
                                UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                            }
                        }
                        if(count==0 || !changed)
                        {
                            Debug.Log("[MobSurface101] "+e.name+" already prepared or no eligible renderers; source retained.");
                            continue;
                        }
                        // Existing material-slot hints must remain valid on the
                        // prepared prefab when the fallback runtime check runs.
                        // Do not bake variants with non-idempotent remapping.
                        bool stable=true;
                        foreach(var r in renderers)
                        {
                            if(!(r is MeshRenderer)&&!(r is SkinnedMeshRenderer))continue;
                            if(TestMonsterSpawner.AssignSurfaces101(r,e,instance.transform,scratch,true))
                            {stable=false;break;}
                        }
                        if(!stable)
                        {
                            Debug.LogWarning("[MobSurface101] "+e.name+" material slots were not idempotent; original prefab retained.");
                            continue;
                        }

                        string safe=e.name.Replace(' ','_');
                        // Always create a new generated variant; never overwrite
                        // a source/imported prefab or an unrelated existing asset.
                        string path=UnityEditor.AssetDatabase.GenerateUniqueAssetPath(OutputFolder+"/"+safe+"_Step101.prefab");
                        var prepared=UnityEditor.PrefabUtility.SaveAsPrefabAsset(instance,path);
                        if(!prepared)throw new InvalidOperationException("Prefab save failed");
                        // Check the actual saved variant, not just the temporary
                        // in-memory instance. Keep only one preview clone alive.
                        DestroyImmediate(instance);instance=null;
                        instance=UnityEditor.PrefabUtility.InstantiatePrefab(prepared,preview) as GameObject;
                        if(!instance)throw new InvalidOperationException("Saved variant could not be instantiated");
                        instance.name=string.IsNullOrEmpty(e.animationModelName)?"Visual":e.animationModelName;
                        int verified=0;
                        foreach(var r in instance.GetComponentsInChildren<Renderer>(true))
                        {
                            if(!(r is MeshRenderer)&&!(r is SkinnedMeshRenderer))continue;
                            verified++;
                            if(TestMonsterSpawner.AssignSurfaces101(r,e,instance.transform,scratch,true))
                                throw new InvalidOperationException("Saved variant still needs material reassignment");
                        }
                        if(verified!=count)throw new InvalidOperationException("Saved variant renderer count changed");
                        output.RemoveAll(b=>b.Matches(e));
                        output.Add(new Binding{
                            species=e.name,animationModelName=e.animationModelName??string.Empty,
                            source=e.model,prepared=prepared,material=e.material,
                            sourceDependencyHash=DependencyHash(e.model),
                            surfaces=e.surfaceMaterials==null?null:(Material[])e.surfaceMaterials.Clone(),
                            staticPreview=e.staticPreview,simpleAnimations=e.simpleAnimations
                        });
                        baked++;
                        Debug.Log("[MobSurface101] Baked "+e.name+" ("+count+" renderers): "+path);
                    }
                    catch(Exception ex)
                    {
                        Debug.LogWarning("[MobSurface101] "+e.name+" kept original path: "+ex.Message);
                    }
                    finally{if(instance)DestroyImmediate(instance);}
                }
            }
            finally
            {
                UnityEditor.EditorUtility.ClearProgressBar();
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(preview);
            }
            if(baked==0)
            {
                Debug.LogWarning("[MobSurface101] No new variants. Normal runtime path stays enabled.");
                return;
            }
            // If cancelled, publish only fully saved, validated variants; entries
            // that were not processed keep their previous bindings or fallback.
            if(!manifest)
            {
                manifest=CreateInstance<MobSurfacePrefabCatalog101>();
                UnityEditor.AssetDatabase.CreateAsset(manifest,ManifestPath);
            }
            manifest.entries=output.ToArray();
            UnityEditor.EditorUtility.SetDirty(manifest);
            UnityEditor.AssetDatabase.SaveAssets();
            Debug.Log("[MobSurface101] "+(cancelled?"Partial bake: ":"Bake complete: ")+baked+" new variants; next Play will load the manifest.");
        }

        static MobCatalog.Entry VisualConfig(MobCatalog.Entry original)
        {
            // Use a private descriptor, not mutate the imported catalog.
            // Mirrors the surface-relevant Ophanim normalization performed by
            // the spawner; all other material remaps use these same fields.
            bool eye=WorldMobStreaming.InsectTier(original.name)==10;
            return new MobCatalog.Entry{
                name=original.name,model=original.model,material=original.material,
                surfaceMaterials=original.surfaceMaterials,animationModelName=original.animationModelName,
                staticPreview=eye?false:original.staticPreview,
                simpleAnimations=original.simpleAnimations||(eye&&original.crabMotion)
            };
        }

        static string DependencyHash(GameObject source)
        {
            var path=UnityEditor.AssetDatabase.GetAssetPath(source);
            return string.IsNullOrEmpty(path)?string.Empty:UnityEditor.AssetDatabase.GetAssetDependencyHash(path).ToString();
        }

        static void EnsureFolder(string path)
        {
            if(UnityEditor.AssetDatabase.IsValidFolder(path))return;
            int slash=path.LastIndexOf('/');
            string parent=path.Substring(0,slash);
            EnsureFolder(parent);
            UnityEditor.AssetDatabase.CreateFolder(parent,path.Substring(slash+1));
        }
#endif
    }
}
