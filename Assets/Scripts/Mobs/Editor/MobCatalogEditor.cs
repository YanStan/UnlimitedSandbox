using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Unlimited.Mobs.Editor
{
    // Only maintains an asset-reference catalog. Does not create prefabs,
    // copy clips, reimport FBX, generate textures, or modify any scene.
    internal static class AssetFolders
    {
        public static void Ensure(string path)
        {
            if(AssetDatabase.IsValidFolder(path))return;
            int i=path.LastIndexOf('/');if(i<0)throw new InvalidOperationException(path);
            string parent=path.Substring(0,i);Ensure(parent);AssetDatabase.CreateFolder(parent,path.Substring(i+1));
        }
    }
    [InitializeOnLoad]
    public sealed class MobCatalogEditor : IPreprocessBuildWithReport
    {
        const string Path="Assets/Resources/Unlimited/MobCatalog.asset";
        const string Models="Assets/Models/Monsters/";
        const string Motions="Assets/Animations/Humanoid/";
        static readonly string[] IceNames={"idle1","idle2","idle3","walk","walk2","walk3","walk4","walk5","run","run2","run3","attack1","attack2","attack3","attack4","attack5","attack6","attack7","gethit1","gethit2","gethit3","death1","death2","death3","rage1","rage2","strafeleft","straferight","walkback","turn180","crawl","standup"};
        static MobCatalogEditor()
        {
            EditorApplication.playModeStateChanged += OnPlay;
        }
        static void OnPlay(PlayModeStateChange state)
        {
            if(state!=PlayModeStateChange.ExitingEditMode)return;
            try { SyncForPlay(); } catch(Exception e){Debug.LogError("[MobCatalog] "+e.Message+". The player can still run; mob spawn requires a valid catalog.");}
        }
        [MenuItem("Unlimited/Assets/Validate mob catalog")]
        public static void ValidateMenu(){try{SyncAndRemember();}catch(Exception e){Debug.LogError("[MobCatalog] "+e.Message);}}
        public int callbackOrder=>-200;
        public void OnPreprocessBuild(BuildReport report)
        {try{SyncAndRemember();}catch(Exception e){throw new BuildFailedException("[MobCatalog] "+e.Message);}}
        // Only Play Mode reuses a successful complete validation. A build or
        // explicit validation menu always runs Sync. Cache is local to Library/.
        const string PlayCachePath="Library/UnlimitedMobCatalogValidation-v1.txt";
        static bool cacheRejected;
        static string ValidationSignature()
        {
            using var diag=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("MobCatalogEditor.ValidationSignature");
            var b=new System.Text.StringBuilder("catalog-cache-v1|"+Application.unityVersion+"|"+EditorUserBuildSettings.activeBuildTarget);
            // Include model/clip/material source folders, the complete catalog
            // and fallback resources, catalog code/import helpers and their dependencies.
            var roots=new[]{"Assets/Models/Monsters/","Assets/Animations/","Assets/Materials/Monsters/","Assets/Resources/Unlimited/","Assets/Scripts/Mobs/"};
            foreach(string path in AssetDatabase.GetAllAssetPaths().Where(p=>roots.Any(r=>p.StartsWith(r,StringComparison.Ordinal)))
                .OrderBy(p=>p,StringComparer.Ordinal))
            {
                if(AssetDatabase.IsValidFolder(path))continue;
                b.Append('\n').Append(path).Append('|').Append(AssetDatabase.GetAssetDependencyHash(path));
            }
            // Pipeline and player setting changes can invalidate shader/import validation.
            foreach(string p in new[]{"ProjectSettings/GraphicsSettings.asset","ProjectSettings/QualitySettings.asset","ProjectSettings/ProjectSettings.asset"})
                if(System.IO.File.Exists(p))b.Append('\n').Append(p).Append('|').Append(UnityEngine.Hash128.Compute(System.IO.File.ReadAllText(p)));
            return UnityEngine.Hash128.Compute(b.ToString()).ToString();
        }
        static bool CacheMatches()
        {
            using var diag72=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("MobCatalogEditor.CacheMatches");
            try
            {
                if(cacheRejected || !System.IO.File.Exists(PlayCachePath))return false;
                // Do not deserialize a catalog with references to every mob
                // merely to test whether its previous validation is still valid.
                // The imported catalog and its dependency hashes were included
                // in the signature written only after Sync succeeded.
                if(string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(Path)) || !System.IO.File.Exists(Path))return false;
                if(System.IO.File.ReadAllText(PlayCachePath)!=ValidationSignature())return false;
                // Unsaved Inspector changes are not necessarily in dependency
                // hashes. Check only objects already loaded, without loading
                // the catalog or models as a side effect of the cache check.
                foreach(var catalog in Resources.FindObjectsOfTypeAll<MobCatalog>())
                {
                    if(!catalog || AssetDatabase.GetAssetPath(catalog)!=Path)continue;
                    if(EditorUtility.IsDirty(catalog) || catalog.entries==null || catalog.entries.Length==0 ||
                        catalog.entries.Any(e=>e==null || !e.model))return false;
                }
                Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("STEP73 MobCatalogEditor: verified signature without forced catalog load");
                return true;
            }
            catch(Exception){return false;} // An unavailable cache must never prevent validation.
        }
        static void SyncForPlay()
        {
            if(CacheMatches())
            {
                Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("MobCatalogEditor: VALIDATED CACHE HIT (Play Mode)");
                return;
            }
            Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("MobCatalogEditor: CACHE MISS (full validation)");
            SyncAndRemember();
        }
        static void SyncAndRemember()
        {
            // Invalidate before validation, so a cancelled/failed run cannot
            // leave a formerly successful result active.
            cacheRejected=true;
            try {if(System.IO.File.Exists(PlayCachePath))System.IO.File.Delete(PlayCachePath);} catch(Exception){}
            Sync();
            try
            {
                System.IO.File.WriteAllText(PlayCachePath,ValidationSignature());
                cacheRejected=false;
                Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("MobCatalogEditor: successful validation cached");
            }
            catch(Exception e){Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("MobCatalogEditor: could not save validation cache: "+e.Message);}
        }
        static T Load<T>(string path) where T:UnityEngine.Object
        {var o=AssetDatabase.LoadAssetAtPath<T>(path);if(!o)throw new InvalidOperationException("Missing "+path);return o;}
        static AnimationClip Clip(string path)
        {
            var a=AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Where(c=>!c.legacy&&c.humanMotion&&!c.name.StartsWith("__preview__",StringComparison.Ordinal)).ToArray();
            if(a.Length==0)throw new InvalidOperationException("No valid Humanoid clip: "+path);
            return a.OrderByDescending(c=>c.length).First();
        }
        static Material MaterialAt(string file)
        {
            var m=Load<Material>("Assets/Materials/Monsters/"+file);
            if(!m.shader||ShaderUtil.ShaderHasError(m.shader))throw new InvalidOperationException("Invalid procedural shader: "+file);
            return m;
        }
        // Resolve and test on a disposable instance using the same layout as the runtime spawner.
        // Never rename bones, edit clip assets, change importer settings or create a prefab.
        static void ValidateIceBindings(MobCatalog.Entry ice, string[] paths)
        {
            using var diag=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("MobCatalogEditor.ValidateIceBindings");
            var pivot = new GameObject("VisualScale");
            pivot.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                pivot.transform.localScale = Vector3.one * ice.visualScale;
                var model = UnityEngine.Object.Instantiate(ice.model, pivot.transform, false);
                model.name = "Visual";
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;
                model.transform.localScale = Vector3.one;
                var bones = model.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .SelectMany(r => r.bones).Where(b => b).Distinct().ToArray();
                if (bones.Length == 0) throw new InvalidOperationException(ice.name + ": skin has no bones.");
                var candidates = model.GetComponentsInChildren<Transform>(true)
                    .Where(t => bones.All(b => b == t || b.IsChildOf(t))).ToArray();
                Transform anchor = candidates.FirstOrDefault(t => Matches(t, paths));
                // The old imported GLB had a scene wrapper above Monster_Skin1. If the
                // stripped GLB imports with Monster_Skin1 itself as its root, recreate
                // only that relationship: VisualScale -> Monster_Skin1 -> root -> pelvis.
                if (!anchor)
                {
                    string prefix = paths.FirstOrDefault(x => !string.IsNullOrEmpty(x))?.Split('/')[0];
                    if (!string.IsNullOrEmpty(prefix) && paths.All(x => !string.IsNullOrEmpty(x) &&
                        x.StartsWith(prefix + "/", StringComparison.Ordinal)) &&
                        paths.All(x => model.transform.Find(x.Substring(prefix.Length + 1))))
                    {
                        model.name = prefix;
                        if (Matches(pivot.transform, paths)) anchor = pivot.transform;
                    }
                }
                if (!anchor)
                {
                    var best = candidates.OrderByDescending(t => paths.Count(x => string.IsNullOrEmpty(x) || t.Find(x))).FirstOrDefault();
                    var missing = paths.Where(x => !string.IsNullOrEmpty(x) && (!best || !best.Find(x)));
                    var actual = bones.Take(8).Select(b => AnimationUtility.CalculateTransformPath(b, model.transform));
                    throw new InvalidOperationException(ice.name + " binding paths missing: " + string.Join(", ", missing.Take(8)) +
                        "; actual bone paths from model root: " + string.Join(", ", actual));
                }
                ice.animationModelName = model.name;
                ice.animationRootOnPivot = anchor == pivot.transform;
                ice.animationRoot = ice.animationRootOnPivot ? "" : AnimationUtility.CalculateTransformPath(anchor, model.transform);
                foreach (var a in model.GetComponentsInChildren<Animation>(true)) UnityEngine.Object.DestroyImmediate(a);
                var animator = anchor.GetComponent<Animator>();
                if (!animator) animator = anchor.gameObject.AddComponent<Animator>();
                foreach (var a in model.GetComponentsInChildren<Animator>(true)) if (a != animator) UnityEngine.Object.DestroyImmediate(a);
                animator.avatar = null;
                animator.runtimeAnimatorController = null;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.enabled = true;
                var pose = new IcePose(pivot.GetComponentsInChildren<Transform>(true));
                var failed = ice.clips.Where(c => !ProbeIceClip(animator, c, bones, pose, false)).Select(c => c.name).ToArray();
                if (failed.Length != 0)
                {
                    animator.enabled = false;
                    failed = ice.clips.Where(c => !ProbeIceClip(animator, c, bones, pose, true)).Select(c => c.name).ToArray();
                    if (failed.Length != 0) throw new InvalidOperationException(ice.name + " clips do not move bones: " + string.Join(", ", failed));
                    ice.directSampling = true;
                }
                Debug.Log("[MobCatalog] " + ice.name + " PASS: " + paths.Length + "/" + paths.Length + " paths; " + ice.clips.Length +
                    "/" + ice.clips.Length + " clips move skinned bones; model=" + ice.animationModelName +
                    "; anchor=" + (ice.animationRootOnPivot ? "VisualScale" : "model/" + ice.animationRoot) +
                    "; playback=" + (ice.directSampling ? "direct sampling" : "Playables"));
            }
            finally { UnityEngine.Object.DestroyImmediate(pivot); }
        }
        static bool Matches(Transform anchor, string[] paths)
        { return anchor && paths.All(p => string.IsNullOrEmpty(p) || anchor.Find(p)); }
        static bool ProbeIceClip(Animator animator, AnimationClip clip, Transform[] bones, IcePose pose, bool direct)
        {
            PlayableGraph graph = default;
            try
            {
                pose.Restore();
                Action<float> sample;
                if (direct) sample = t => clip.SampleAnimation(animator.gameObject, t);
                else
                {
                    graph = PlayableGraph.Create("Ice catalog verification");
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var playable = AnimationClipPlayable.Create(graph, clip);
                    playable.SetApplyFootIK(false); playable.SetApplyPlayableIK(false);
                    var output = AnimationPlayableOutput.Create(graph, "Ice bones", animator);
                    output.SetSourcePlayable(playable); graph.Play();
                    // Copy the graph handle instead of capturing a mutable variable.
                    var g = graph;
                    sample = t => { playable.SetTime(t); g.Evaluate(0f); };
                }
                sample(0f);
                var first = new IcePose(bones);
                foreach (float f in new[] { .17f, .37f, .61f, .83f, .97f })
                { sample(clip.length * f); if (first.Changed()) return true; }
                return false;
            }
            catch (Exception) { return false; }
            finally { if (graph.IsValid()) graph.Destroy(); pose.Restore(); }
        }
        sealed class IcePose
        {
            readonly Transform[] items;
            readonly Vector3[] positions, scales;
            readonly Quaternion[] rotations;
            public IcePose(Transform[] transforms)
            { items = transforms; positions = items.Select(t => t.localPosition).ToArray(); scales = items.Select(t => t.localScale).ToArray(); rotations = items.Select(t => t.localRotation).ToArray(); }
            public bool Changed()
            {
                for (int i=0;i<items.Length;i++)
                    if ((items[i].localPosition-positions[i]).sqrMagnitude>1e-10f || (items[i].localScale-scales[i]).sqrMagnitude>1e-10f || Quaternion.Angle(items[i].localRotation,rotations[i])>.05f) return true;
                return false;
            }
            public void Restore()
            { for (int i=0;i<items.Length;i++) { items[i].localPosition=positions[i]; items[i].localRotation=rotations[i]; items[i].localScale=scales[i]; } }
        }
        static void SaveCatalog(MobCatalog catalog, MobCatalog.Entry[] entries)
        {
            catalog.entries=entries;
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
        }
        static MobCatalog.Entry BuildCrab()
        {
            var model = Load<GameObject>(Models+"CrystalCrab.glb");
            var material = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Monsters/CrystalCrab/CrystalCrab.mat");
            var motion = CrystalCrabMotionImporter.Load();
            if (!motion) Debug.LogError("[CrystalCrab] Motion data missing; spawning model anyway.");
            if (!material) Debug.LogError("[CrystalCrab] Material missing; spawning model with its imported material.");
            return MobCatalog.CreateCrabEntry(model, material, motion);
        }
        static MobCatalog.Entry BuildCreature(string id)
        {
            if(id=="CrystalCrab") return BuildCrab();
            var model = Load<GameObject>(MobCatalog.CreatureModelPath(id));
            // A valid model should remain visible in Play Mode even if a material or motion import failed.
            var material=AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Monsters/"+(MobCatalog.IsCosmicBear(id)?"UrsaMajor/UrsaMajor":id+"/"+id)+".mat");
            var motion=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Animations/"+id+"/"+id+".bytes");
            var entry=MobCatalog.CreateCreatureEntry(id,model,material,motion);
            if(id=="Troglodyte")entry.surfaceMaterials=new[]{material,MaterialAt("Troglodyte/TroglodyteUpperJaw.mat")};
            if(id=="FoxFurZombie" || MobCatalog.IsNativeFbx(id) || MobCatalog.IsCosmicBear(id) || id=="FireVortex" || id=="Magnetar" || id=="UndeadCat" || id=="MoonWolf" || id=="UndeadHorse")
                entry.clips=AssetDatabase.LoadAllAssetsAtPath(MobCatalog.CreatureModelPath(id)).OfType<AnimationClip>().Where(c=>!c.name.StartsWith("__preview__") && c.length>0).ToArray();
            if(MobCatalog.IsNativeFbx(id))
            {
                if(entry.clips.Length==0)throw new InvalidOperationException(id+": no imported animation clips.");
                if(!model.GetComponentInChildren<SkinnedMeshRenderer>(true))throw new InvalidOperationException(id+": skinned mesh missing.");
                if(id=="Troll2")entry.surfaceMaterials=new[]{material,MaterialAt("Troll2/Troll2Sword.mat")};
                // Only native 64x64 albedo atlases may be packaged. Relief is procedural.
                var sources=new List<string>{MobCatalog.CreatureModelPath(id)};
                foreach(var m in entry.surfaceMaterials)
                {
                    if(!m)throw new InvalidOperationException(id+": missing procedural material.");
                    sources.Add(AssetDatabase.GetAssetPath(m));
                }
                string[] allowed={"Assets/Materials/Monsters/Troll2/Body_D_64.png"};
                var textures=AssetDatabase.GetDependencies(sources.ToArray(),true)
                    .Where(path=>AssetImporter.GetAtPath(path) is TextureImporter && !allowed.Contains(path)).ToArray();
                foreach(string path in allowed)
                {
                    var nativeAlbedo=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                    if(!nativeAlbedo || nativeAlbedo.width!=64 || nativeAlbedo.height!=64)
                        throw new InvalidOperationException(id+": expected original 64x64 albedo: "+path);
                }
                if(textures.Length>0)throw new InvalidOperationException(id+": unexpected texture dependencies: "+string.Join(", ",textures));
            }
            if(id=="Treant") entry.sourceSoleProbe=Load<TextAsset>(Models+"TreantSoles.bytes");
                if(id=="Velociraptor")entry.morphMotion=Load<TextAsset>("Assets/Animations/Velociraptor/VelociraptorMorph.bytes");
            int slotCount=id=="Ophanim"?6:id=="Wyvern"?4:id=="Velociraptor"||id=="Sandworm"?2:0;
            if(slotCount>0)
            {
                entry.surfaceMaterials=new Material[slotCount];
                for(int i=0;i<slotCount;i++)entry.surfaceMaterials[i]=AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Monsters/"+id+"/"+id+"Slot"+i+".mat");
                entry.material=entry.surfaceMaterials[id=="Ophanim"?1:0];
            }
            return entry;
        }
        static void Sync()
        {
        using var diagStartup=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("MobCatalogEditor.Sync");
            RemoveKnownAsset("Assets/Resources/Unlimited/TroglodyteNative.glb", "749e85e097ce49819b60e6eb8980b3f2");
            RemoveKnownAsset("Assets/Resources/Unlimited/TroglodyteNativeMotion.bytes", "e3f9ec55da564624ae3d36b090f7f98f");
            RemoveKnownAsset("Assets/Resources/Unlimited/TroglodyteSurfaceRefs.asset", "75306cf79650442eb68fe47ce9efcca2");
            AssetFolders.Ensure("Assets/Resources/Unlimited");
            var catalog=AssetDatabase.LoadAssetAtPath<MobCatalog>(Path);
            if(!catalog){catalog=ScriptableObject.CreateInstance<MobCatalog>();AssetDatabase.CreateAsset(catalog,Path);}
            // One-time migration: previous test catalog had the old mobs disabled.
            // Keep the Inspector toggle usable after migration.
            if (catalog.spawnSettingsRevision < 1)
            {
                catalog.spawnLegacyMobs = true;
                catalog.spawnSettingsRevision = 1;
            }
            if (catalog.spawnSettingsRevision < 2)
            {
                catalog.inspectionLineup = true;
                catalog.spawnSettingsRevision = 2;
            }
            // A failed reimport must not replace a previously usable entry with nothing.
            var previous=catalog.entries??Array.Empty<MobCatalog.Entry>();
            var recovery=AssetDatabase.LoadAssetAtPath<MobCatalog>("Assets/Resources/Unlimited/BloodstoneFallback.asset");
            var entries = new List<MobCatalog.Entry>();
            var errors = new List<string>();
            foreach(string id in MobCatalog.CreatureIds)
            {
                try
                {
                    var e=BuildCreature(id);
                    entries.Add(e);
                    if(!e.material || !e.material.shader || ShaderUtil.ShaderHasError(e.material.shader))
                        errors.Add(id+": missing/invalid material. Preview may use imported material.");
                    if(e.surfaceMaterials!=null)
                        for(int i=0;i<e.surfaceMaterials.Length;i++)
                        {
                            var mat=e.surfaceMaterials[i];
                            if(!mat || !mat.shader || ShaderUtil.ShaderHasError(mat.shader))errors.Add(id+": invalid material slot "+i);
                        }
                    if(e.simpleAnimations && !e.crabMotion) errors.Add(id+": missing motion data.");
                    if(id=="Troglodyte")
                    {
                        if(!e.crabMotion || e.crabMotion.bytes.Length<8)
                            errors.Add("Troglodyte: missing native motion resource.");
                        if(!e.model.GetComponentInChildren<SkinnedMeshRenderer>(true))
                            errors.Add("Troglodyte: missing skinned mesh.");
                        const string folder="Assets/Materials/Monsters/Troglodyte/";
                        string[] allowed={folder+"Body_Albedo64.png",folder+"Eye_Albedo64.png"};
                        foreach(string path in allowed)
                        {
                            var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                            if(!texture || texture.width!=64 || texture.height!=64)errors.Add("Troglodyte: missing native 64x64: "+path);
                        }
                        var paths=new List<string>{MobCatalog.CreatureModelPath(id)};
                        if(e.surfaceMaterials!=null)foreach(var mat in e.surfaceMaterials)if(mat)paths.Add(AssetDatabase.GetAssetPath(mat));
                        var extra=AssetDatabase.GetDependencies(paths.ToArray(),true).Where(path=>AssetImporter.GetAtPath(path) is TextureImporter && !allowed.Contains(path)).ToArray();
                        if(extra.Length>0)errors.Add("Troglodyte: unexpected texture dependencies: "+string.Join(", ",extra));
                    }
                    if(id=="FireVortex" && (e.clips==null || e.clips.Length==0))errors.Add(id+": missing original morph animation.");
                    if(MobCatalog.IsCosmicBear(id) && (e.clips==null || !e.clips.Any(c=>c && c.name=="idle1")))errors.Add(id+": idle1 missing; reimport UrsaMajor.glb.");
                    if(id=="FoxFurZombie" && (e.clips==null || !e.clips.Any(c=>c && c.name=="idle1") || !e.clips.Any(c=>c && c.name=="run")))errors.Add(id+": separated clips missing; reimport FoxFurZombie.glb.");
                }
                catch(Exception e){errors.Add(id+": "+e.Message);}
            }

            catalog.spawnLegacyMobs=true;
            try { entries.Add(BuildNecromancer()); } catch(Exception e){errors.Add("Necromancer: "+e.Message);}
            try { entries.Add(BuildIce()); }
            catch (Exception e) { errors.Add("Ice Monster: " + e.Message); }
            try { entries.Add(BuildGolem()); }
            catch (Exception e)
            {
                var backup=(recovery?recovery.entries:Array.Empty<MobCatalog.Entry>())??Array.Empty<MobCatalog.Entry>();
                var oldGolem=previous.Concat(backup).FirstOrDefault(x=>x!=null && x.humanoid &&
                    (x.name=="Stone Sentinel" || x.name=="Stone Golem" || x.name=="Bloodstone golem") &&
                    x.model && x.material && x.avatar && x.controller && x.attack);
                if(oldGolem!=null)
                {
                    entries.Add(oldGolem);
                    Debug.LogWarning("[MobCatalog] Reusing validated Stone Sentinel references: "+e.Message);
                    if(oldGolem.controller is AnimatorController fallbackController)
                        try{InstallBloodstoneAnimations(fallbackController,oldGolem.avatar,false);}
                        catch(Exception animationError){Debug.LogError("[Bloodstone] Fallback controller: "+animationError.Message);}
                }
                else errors.Add("Stone Sentinel: " + e.Message);
            }
            foreach(var old in previous)
                if(old!=null && old.model && old.name!="Dryad" && !MobCatalog.IsRetiredPreview(old.name) &&
                   !entries.Any(e=>e.name==old.name || (e.humanoid&&old.humanoid)))entries.Add(old);
            SaveCatalog(catalog, entries.ToArray());
            CrystalCrabMotionImporter.RemoveObsoleteSource();
            if (errors.Count != 0)
                throw new InvalidOperationException("Enabled mob validation failed: " + string.Join("; ", errors));
            RemoveReplacedDryad();
            Debug.Log("[MobCatalog] All ten mob species enabled.");
        }
        static void RemoveReplacedDryad()
        {
            // Only the exact assets generated for the old Dryad patch, not any user additions.
            RemoveKnownAsset("Assets/Animations/Dryad/Dryad.bytes", "a06a549b06ac4a639b93c4bd9c95009c");
            RemoveKnownAsset("Assets/Models/Monsters/Dryad.glb", "510f9da540644c8a902e9074f49f7e8f");
            RemoveKnownAsset("Assets/Materials/Monsters/Dryad/Dryad.mat", "1dc082daa30c43b0b85abeac17a36194");
            RemoveKnownAsset("Assets/Materials/Monsters/Dryad/ProceduralDryadSurface.shader", "d69fd76981c24f59b9ff117b07bc822b");
            foreach (string folder in new[] { "Assets/Animations/Dryad", "Assets/Materials/Monsters/Dryad" })
                if (AssetDatabase.IsValidFolder(folder) && !System.IO.Directory.EnumerateFileSystemEntries(folder).Any())
                    AssetDatabase.DeleteAsset(folder);
        }
        static void RemoveKnownAsset(string path, string guid)
        {
            if (AssetDatabase.AssetPathToGUID(path) == guid) AssetDatabase.DeleteAsset(path);
        }
        static MobCatalog.Entry BuildNecromancer()
        {
            var e=new MobCatalog.Entry{name="Necromancer",model=Load<GameObject>(Models+"Necromancer.fbx"),material=MaterialAt("Necromancer/Necromancer.mat"),height=12.5f,radius=3.25f,visualScale=5f,directSampling=true};
            e.clips=AssetDatabase.FindAssets("t:AnimationClip",new[]{"Assets/Animations/Necromancer"}).SelectMany(g=>AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(g))).OfType<AnimationClip>().Where(c=>!c.name.StartsWith("__preview__")).Distinct().ToArray();
            if(e.clips.Length==0)throw new InvalidOperationException("No Necromancer clips");
            return e;
        }
        static MobCatalog.Entry BuildIce()
        {
            var ice=new MobCatalog.Entry{name="Ice Monster",model=Load<GameObject>(Models+"Monster_MaxOptimized.glb"),material=MaterialAt("Ice/MonsterIce.mat"),clips=IceNames.Select(n=>Load<AnimationClip>("Assets/Animations/IceMonster/Imported/"+n+".anim")).ToArray()};
            var paths=ice.clips.SelectMany(AnimationUtility.GetCurveBindings).Where(b=>b.type==typeof(Transform)).Select(b=>b.path).Distinct().ToArray();
            if(paths.Length==0||ice.clips.Any(c=>c.legacy||c.length<=0))throw new InvalidOperationException("Ice animation bindings invalid.");
            ValidateIceBindings(ice, paths);
            return ice;
        }
        static void EnsureGolemState(AnimatorStateMachine machine,string name,AnimationClip clip,float initialSpeed)
        {
            var state=machine.states.Select(x=>x.state).FirstOrDefault(x=>x.name==name);
            if(!state){state=machine.AddState(name);state.speed=initialSpeed;}
            if(state.motion!=clip){state.motion=clip;EditorUtility.SetDirty(state);}
        }
        static readonly string[] BloodstoneNames={"ZombieAttackA","ZombieAttackB","ComboAttack","JumpAttack","Death","Idle"};
        const string BloodstoneFolder=Motions+"Bloodstone/";
        [MenuItem("Unlimited/Assets/Install Bloodstone animations")]
        static void InstallBloodstoneMenu()
        {
            try
            {
                var avatar=AssetDatabase.LoadAllAssetsAtPath(Models+"StoneSentinel_Mixamo.fbx").OfType<Avatar>().FirstOrDefault(a=>a.isValid&&a.isHuman);
                var controller=Load<AnimatorController>(Motions+"GolemMixamoTest.controller");
                if(!avatar)throw new InvalidOperationException("Stone Sentinel Humanoid Avatar missing.");
                int installed=InstallBloodstoneAnimations(controller,avatar,true);
                if(installed!=BloodstoneNames.Length)Debug.LogError("[Bloodstone] Installed "+installed+"/6. See per-clip errors above.");
            }
            catch(Exception ex){Debug.LogError("[Bloodstone] Installation: "+ex.Message);}
        }
        static AnimationClip FindBloodstoneClip(string path)
        {
            return AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .Where(c=>!c.legacy && c.humanMotion && c.length>.1f && !c.name.StartsWith("__preview__",StringComparison.Ordinal))
                .OrderByDescending(c=>c.length).FirstOrDefault();
        }
        static AnimationClip ImportBloodstoneClip(string path,Avatar target)
        {
            var importer=AssetImporter.GetAtPath(path) as ModelImporter;
            if(!importer)throw new InvalidOperationException("Missing FBX: "+path);
            // Each supplied FBX contains the complete StoneSentinel rig. Let it
            // create its own Humanoid Avatar so Unity can retarget the clip to
            // the live golem. CopyFromOther is only a recovery route.
            if(importer.animationType!=ModelImporterAnimationType.Human ||
               importer.avatarSetup!=ModelImporterAvatarSetup.CreateFromThisModel || !importer.importAnimation)
            {
                importer.animationType=ModelImporterAnimationType.Human;
                importer.avatarSetup=ModelImporterAvatarSetup.CreateFromThisModel;
                importer.importAnimation=true;
                importer.SaveAndReimport();
            }
            var clip=FindBloodstoneClip(path);
            // The FBXs use the same reversed Spine02/Spine01/Spine naming
            // as StoneSentinel. Keep the target's proven anatomical map.
            importer=(ModelImporter)AssetImporter.GetAtPath(path);
            var description=importer.humanDescription;
            var targetBones=target.humanDescription.human??Array.Empty<HumanBone>();
            var sourceBones=description.human??Array.Empty<HumanBone>();
            bool equalMap=targetBones.Length>0 && targetBones.All(t=>sourceBones.Any(b=>b.boneName==t.boneName && b.humanName==t.humanName));
            if(clip && equalMap)return clip;
            if(targetBones.Length>0)
            {
                description.human=targetBones;
                importer.humanDescription=description;
                importer.SaveAndReimport();
                var mapped=FindBloodstoneClip(path);
                if(mapped)return mapped;
            }
            // Last resort: identical StoneSentinel rig with the target Avatar.
            importer=(ModelImporter)AssetImporter.GetAtPath(path);
            importer.avatarSetup=ModelImporterAvatarSetup.CopyFromOther;
            importer.sourceAvatar=target;
            importer.SaveAndReimport();
            clip=FindBloodstoneClip(path);
            if(!clip)throw new InvalidOperationException("FBX has no valid Humanoid motion after both Avatar import methods: "+path);
            return clip;
        }
        static int InstallBloodstoneAnimations(AnimatorController controller, Avatar target, bool force)
        {
            if(!controller || controller.layers.Length==0 || !target)throw new InvalidOperationException("Golem controller/Avatar missing.");
            var machine=controller.layers[0].stateMachine;
            string bakedFolder=BloodstoneFolder+"Playable";
            AssetFolders.Ensure(bakedFolder);
            int installed=0;
            foreach(string name in BloodstoneNames)
            {
                try
                {
                    bool idle=name=="Idle";
                    string stateName=idle?"ReadyIdle":"Bloodstone_"+name;
                    string bakedPath=bakedFolder+"/"+stateName+".anim";
                    var baked=AssetDatabase.LoadAssetAtPath<AnimationClip>(bakedPath);
                    if(force || !baked || !baked.humanMotion || baked.length<=.1f)
                    {
                        var source=ImportBloodstoneClip(BloodstoneFolder+name+".fbx",target);
                        var copy=UnityEngine.Object.Instantiate(source);
                        copy.name=stateName;
                        copy.hideFlags=HideFlags.None;
                        copy.wrapMode=idle?WrapMode.Loop:WrapMode.Once;
                        var settings=AnimationUtility.GetAnimationClipSettings(copy);
                        settings.loopTime=idle;
                        AnimationUtility.SetAnimationClipSettings(copy,settings);
                        if(baked)
                        {
                            EditorUtility.CopySerialized(copy,baked);
                            UnityEngine.Object.DestroyImmediate(copy);
                            EditorUtility.SetDirty(baked);
                        }
                        else {AssetDatabase.CreateAsset(copy,bakedPath);baked=copy;}
                    }
                    if(!baked || !baked.humanMotion || baked.length<=.1f || baked.isLooping!=idle)
                        throw new InvalidOperationException("Baked clip has invalid Humanoid or loop settings.");
                    var state=machine.states.Select(x=>x.state).FirstOrDefault(x=>x.name==stateName);
                    if(!state)state=machine.AddState(stateName);
                    if(state.motion!=baked || state.speed!=1f || state.speedParameterActive || state.transitions.Length>0)
                    {
                        state.motion=baked;state.speed=1f;state.speedParameterActive=false;
                        foreach(var transition in state.transitions)state.RemoveTransition(transition);
                        EditorUtility.SetDirty(state);EditorUtility.SetDirty(machine);
                        EditorUtility.SetDirty(controller);
                    }
                    if(state.motion==baked && state.speed==1f)
                    {
                        installed++;
                        if(force)Debug.Log("[Bloodstone] "+stateName+" = "+baked.name+" ("+baked.length.ToString("F2")+"s), Humanoid, loop="+idle+".");
                    }
                }
                catch(Exception ex){Debug.LogError("[Bloodstone] "+name+": "+ex.Message);}
            }
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            Debug.Log("[Bloodstone] Installed "+installed+"/6 supplied animations (4 attacks + death + idle) in "+controller.name+".");
            return installed;
        }
        static MobCatalog.Entry BuildGolem()
        {
            using var diag=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("MobCatalogEditor.BuildGolem");
            var golem=new MobCatalog.Entry{name="Stone Sentinel",humanoid=true,model=Load<GameObject>(Models+"StoneSentinel_Mixamo.fbx"),material=MaterialAt("MossyStone/StoneSentinelRock.mat"),height=3.6f/2.5f*1.5f*.9f*.8f,attackRange=1f};
            golem.avatar=AssetDatabase.LoadAllAssetsAtPath(Models+"StoneSentinel_Mixamo.fbx").OfType<Avatar>().FirstOrDefault(a=>a.isValid&&a.isHuman);
            if(!golem.avatar)throw new InvalidOperationException("StoneSentinel_Mixamo.fbx: valid Humanoid Avatar required.");
            golem.attack=Clip(Motions+"StoneSentinel_Mixamo@Mutant Swiping.fbx");golem.walk=Clip(Motions+"StoneSentinel_Mixamo@Walking.fbx");
            var controller=Load<AnimatorController>(Motions+"GolemMixamoTest.controller");golem.controller=controller;
            if(controller.layers.Length==0)throw new InvalidOperationException("Golem controller has no layers.");
            var machine = controller.layers[0].stateMachine;
            EnsureGolemState(machine,"JumpAttack",golem.attack,1f);
            EnsureGolemState(machine,"ReadyPose",golem.attack,0f);
            EnsureGolemState(machine,"ChaseWalk",golem.walk,1f);
            InstallBloodstoneAnimations(controller,golem.avatar,false);
            // Read model bounds once in the editor. Same normalization as the previous golem builder.
            var obj=UnityEngine.Object.Instantiate(golem.model);obj.hideFlags=HideFlags.HideAndDontSave;
            try
            {
                obj.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);obj.transform.localScale=Vector3.one;
                var renderers=obj.GetComponentsInChildren<SkinnedMeshRenderer>(true);Bounds bounds=default;bool valid=false;
                foreach(var r in renderers)
                {
                    if(!r.sharedMesh||r.bones.Length==0)continue;
                    var mesh=new Mesh();try{r.BakeMesh(mesh);foreach(var v in mesh.vertices){var p=obj.transform.InverseTransformPoint(r.transform.TransformPoint(v));if(!valid){bounds=new Bounds(p,Vector3.zero);valid=true;}else bounds.Encapsulate(p);}}finally{UnityEngine.Object.DestroyImmediate(mesh);}
                }
                if(!valid||bounds.size.y<.001f||float.IsNaN(bounds.size.y)||float.IsInfinity(bounds.size.y))throw new InvalidOperationException("Invalid golem skin bounds.");
                float scale=golem.height/bounds.size.y;golem.visualScale=scale;golem.visualOffset=new Vector3(-bounds.center.x*scale,-bounds.min.y*scale,-bounds.center.z*scale);golem.radius=Mathf.Clamp(Mathf.Max(bounds.size.x,bounds.size.z)*scale*.32f,.68f/2.5f*1.5f*.9f*.8f,1.05f/2.5f*1.5f*.9f*.8f);
            }
            catch(Exception e)
            {
                golem.visualScale=.7399133f*.8f;golem.radius=.43549213f*.8f;
                golem.visualOffset=new Vector3(.042973425f,.000108579785f,-.047307752f)*.8f;
                Debug.LogWarning("[Bloodstone] Using measured fallback dimensions: "+e.Message);
            }
            finally{UnityEngine.Object.DestroyImmediate(obj);}
            return golem;
        }
    }
}
