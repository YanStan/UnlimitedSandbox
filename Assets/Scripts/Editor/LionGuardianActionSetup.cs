using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using Unlimited.Items;
using UnityEngine;
using Object=UnityEngine.Object;

// Build an independent bank of animation-only clips. Runtime samples these
// assets directly on the rig; controller transitions cannot select a work clip.
[InitializeOnLoad]
public sealed class LionGuardianActionSetup : IPreprocessBuildWithReport
{
    const string SourceFolder="Assets/lionGuardian/Animations/UnlimitedActionsV4/";
    const string ClipFolder="Assets/Resources/Unlimited/LionGuardianActionsV4";
    static readonly string[] Names={
        "Combat01_OriginalAttack1","Combat02_OriginalAttack2","Combat03_OriginalAttack3",
        "Combat04_OriginalAttack4","Combat05_OriginalAttack5","Combat06_OriginalAttack6",
        "Combat07_UpwardThrust","Combat08_Horizontal","Combat09_Combo","Combat10_OutwardSlash",
        "Work01_Downward"
    };
    static bool busy;
    static bool cacheRejected73;
    const string ValidationCache73="Library/UnlimitedLionActionValidation-v73.txt";
    const string PrefabPath73="Assets/lionGuardian/Resources/LionGuardian.prefab";

    // AssetDatabase metadata only: don't load the rig, controller or the 11
    // animation clips just to find out whether the validated bank changed.
    static string Signature73(out HashSet<string> dependencies)
    {
        using var diag=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("LionGuardianActionSetup.Signature73");
        var paths=new List<string>{PrefabPath73,LionGuardianControllerRepair.ControllerPath};
        foreach(string name in Names)
        {
            paths.Add(SourceFolder+name+".fbx");
            paths.Add(ClipFolder+"/"+name+".anim");
        }
        string[] scripts={
            "Assets/Scripts/Editor/LionGuardianActionSetup.cs",
            "Assets/Scripts/Editor/LionGuardianControllerRepair.cs",
            "Assets/Scripts/Editor/LionGuardianFirstPersonArmsSetup.cs",
            "Assets/Scripts/Editor/LionGuardianJumpSetup.cs",
            "Assets/Scripts/PlayerActionRouting.cs",
            "Assets/Scripts/Inventory/InventoryModel.cs"
        };
        var b=new System.Text.StringBuilder("lion-actions-v73|"+Application.unityVersion+"|"+EditorUserBuildSettings.activeBuildTarget);
        foreach(string path in paths)
        {
            if(!System.IO.File.Exists(path)||string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path)))
                throw new InvalidOperationException("Missing action dependency "+path);
            b.Append('|').Append(path).Append('|').Append(AssetDatabase.GetAssetDependencyHash(path));
        }
        foreach(string path in scripts)
        {
            if(!System.IO.File.Exists(path))throw new InvalidOperationException("Missing action validation source "+path);
            b.Append('|').Append(path).Append('|').Append(Hash128.Compute(System.IO.File.ReadAllText(path)));
        }
        dependencies=new HashSet<string>(AssetDatabase.GetDependencies(paths.ToArray(),true),StringComparer.Ordinal);
        dependencies.UnionWith(paths);
        return Hash128.Compute(b.ToString()).ToString();
    }
    static bool HasDirtyDependency73(HashSet<string> dependencies)
    {
        // FindObjectsOfTypeAll returns already loaded objects, not assets on
        // disk. Check persistent dirty subassets too (e.g. animator states).
        foreach(var obj in Resources.FindObjectsOfTypeAll<Object>())
        {
            if(!obj || !EditorUtility.IsPersistent(obj) || !EditorUtility.IsDirty(obj))continue;
            string path=AssetDatabase.GetAssetPath(obj);
            if(!dependencies.Contains(path))continue;
            Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("STEP74 action cache dirty dependency: "+path+
                " type="+obj.GetType().Name+" name="+obj.name);
            return true;
        }
        return false;
    }
    static bool CacheMatches73()
    {
        try
        {
            if(cacheRejected73 || !System.IO.File.Exists(ValidationCache73))
            {
                Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("STEP74 action cache absent/rejected");
                return false;
            }
            string signature=Signature73(out var deps);
            if(System.IO.File.ReadAllText(ValidationCache73)!=signature)
            {
                Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("STEP74 action cache signature changed");
                return false;
            }
            return !HasDirtyDependency73(deps);
        }
        catch(Exception e)
        {
            Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("STEP74 action cache check failed: "+e.Message);
            return false;
        }
    }
    static void InvalidateCache73()
    {
        cacheRejected73=true;
        try { if(System.IO.File.Exists(ValidationCache73))System.IO.File.Delete(ValidationCache73); }
        catch(Exception e){Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("STEP73 action cache invalidate: "+e.Message);}
    }
    static void RememberCache73()
    {
        try
        {
            string signature=Signature73(out var deps);
            if(HasDirtyDependency73(deps))return;
            System.IO.File.WriteAllText(ValidationCache73,signature);
            cacheRejected73=false;
            Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("STEP73 action bank validation cached");
        }
        catch(Exception e){Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("STEP73 action cache unavailable: "+e.Message);}
    }
    static LionGuardianActionSetup()
    {
        EditorApplication.delayCall+=()=>Ensure(false);
        EditorApplication.playModeStateChanged+=state=>{
            if(state==PlayModeStateChange.ExitingEditMode && !Ensure(false))
                EditorApplication.isPlaying=false;
        };
    }
    public int callbackOrder=>-290;
    public void OnPreprocessBuild(BuildReport report)
    {
        if(!Ensure(false,false))throw new BuildFailedException("LionGuardian action bank missing or incompatible.");
    }
    [MenuItem("Unlimited/Player/Install combat and work animations")]
    static void Install(){if(Ensure(true))Debug.Log("[LionGuardian] Installed and pose-tested 10 distinct combat clips and 1 work clip.");}
    [MenuItem("Unlimited/Player/Test combat routing and clip poses")]
    static void Test(){if(Ensure(true))Debug.Log("[LionGuardian] Combat routing and pose separation: PASS.");}
    static void Folder(string dir)
    {
        if(AssetDatabase.IsValidFolder(dir))return;
        int cut=dir.LastIndexOf('/');
        string parent=dir.Substring(0,cut);
        Folder(parent);AssetDatabase.CreateFolder(parent,dir.Substring(cut+1));
    }
    static bool Ensure(bool force,bool allowCache=true)
    {
        using var diagStartup=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("LionGuardianActionSetup.Ensure");
        if(busy)return false;
        busy=true;
        try
        {
            if(!LionGuardianControllerRepair.Ensure()){InvalidateCache73();return false;}
            if(!force && allowCache && CacheMatches73())
            {
                Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("STEP73 LionGuardianActionSetup: VALIDATED CACHE HIT (no rig/clip load)");
                return true;
            }
            InvalidateCache73();
            Unlimited.Editor.UnlimitedCompilationDiagnostics.Write("STEP73 LionGuardianActionSetup: full action validation");
            GameObject prefab;
            using(Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("LionGuardianActionSetup.LoadPrefab"))
                prefab=Resources.Load<GameObject>("LionGuardian");
            var animator=prefab?prefab.GetComponentInChildren<Animator>(true):null;
            if(!animator)throw new InvalidOperationException("Missing LionGuardian prefab Animator.");
            Folder(ClipFolder);
            var targets=animator.GetComponentsInChildren<Transform>(true);
            var paths=new HashSet<string>(targets.Select(t=>AnimationUtility.CalculateTransformPath(t,animator.transform)));
            var byName=targets.GroupBy(t=>t.name).Where(g=>g.Count()==1)
                .ToDictionary(g=>g.Key,g=>AnimationUtility.CalculateTransformPath(g.First(),animator.transform));
            foreach(string name in Names)
                using(Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("LionGuardianActionSetup.InstallClip "+name))
                    InstallClip(name,paths,byName,force);
            // Always run the full tests on cache miss, explicit menu or build.
            using(Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("LionGuardianActionSetup.VerifyRouting")) VerifyRouting();
            using(Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("LionGuardianActionSetup.VerifyActualPoses")) VerifyActualPoses(prefab);
            // Legacy transitions cannot launch actions while the ordinary
            // controller is driving locomotion. No new action states needed.
            RuntimeAnimatorController runtime=animator.runtimeAnimatorController;
            while(runtime is AnimatorOverrideController over)runtime=over.runtimeAnimatorController;
            if(runtime is AnimatorController controller)
            {
                bool changed=false;
                foreach(var layer in controller.layers)changed|=MuteActionTransitions(layer.stateMachine);
                if(changed){EditorUtility.SetDirty(controller);AssetDatabase.SaveAssetIfDirty(controller);}
            }
            RememberCache73();
            return true;
        }
        catch(Exception e){InvalidateCache73();Debug.LogError("[LionGuardian] Action bank: "+e);return false;}
        finally{busy=false;}
    }
    static void VerifyRouting()
    {
        foreach(ItemId item in Enum.GetValues(typeof(ItemId)))
        {
            for(int mask=0;mask<8;mask++)
            {
                bool mob=(mask&1)!=0,held=(mask&2)!=0,resource=(mask&4)!=0;
                // Swords and ranged staves are combat-only, even when aimed at resources.
                bool weaponOnly=ItemCatalog.ToolShape(item)==ItemId.FlintSword || item==ItemId.OphanimStaff;
                var expected=weaponOnly||mob||held||!resource?PlayerActionRouting.Kind.Combat:PlayerActionRouting.Kind.Work;
                if(PlayerActionRouting.Resolve(item,mob,held,resource)!=expected)
                    throw new InvalidOperationException("Invalid action routing: "+item+" mask="+mask);
            }
        }
    }
    // Test the actual Unity-imported clips, not just the FBX filenames or
    // the Animator state names. Sample in a disposable preview scene, never
    // modify the player's scene or prefab.
    static void VerifyActualPoses(GameObject prefab)
    {
        var scene=EditorSceneManager.NewPreviewScene();
        try
        {
            var clone=PrefabUtility.InstantiatePrefab(prefab,scene) as GameObject;
            if(!clone)throw new InvalidOperationException("Cannot instantiate preview rig.");
            var anim=clone.GetComponentInChildren<Animator>(true);
            if(!anim)throw new InvalidOperationException("Preview Animator missing.");
            anim.enabled=false;
            var rig=anim.GetComponentsInChildren<Transform>(true);
            var positions=rig.Select(t=>t.localPosition).ToArray();
            var rotations=rig.Select(t=>t.localRotation).ToArray();
            var scales=rig.Select(t=>t.localScale).ToArray();
            var names=new[]{"upperarm_l","lowerarm_l","hand_l","upperarm_r","lowerarm_r","hand_r","pelvis","spine_03"};
            var bones=names.Select(n=>rig.FirstOrDefault(t=>t.name==n)).Where(t=>t).ToArray();
            if(bones.Length<6)throw new InvalidOperationException("Preview rig lacks arm bones.");
            var samples=new Dictionary<string,Quaternion[]>();
            foreach(string name in Names)
            {
                var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipFolder+"/"+name+".anim");
                if(!clip || clip.name!=name || clip.length<=0)throw new InvalidOperationException("Missing clip "+name);
                var poses=new List<Quaternion>();
                foreach(float phase in new[]{.07f,.19f,.33f,.47f,.63f,.79f,.93f})
                {
                    for(int j=0;j<rig.Length;j++){
                        rig[j].localPosition=positions[j];rig[j].localRotation=rotations[j];rig[j].localScale=scales[j];
                    }
                    clip.SampleAnimation(anim.gameObject,phase*clip.length);
                    poses.AddRange(bones.Select(t=>t.localRotation));
                }
                float motion=0;
                for(int j=bones.Length;j<poses.Count;j++)
                    motion=Mathf.Max(motion,Quaternion.Angle(poses[j%bones.Length],poses[j]));
                if(motion<1f)throw new InvalidOperationException("Clip does not animate the actual rig: "+name);
                samples.Add(name,poses.ToArray());
            }
            for(int i=0;i<Names.Length;i++)for(int j=i+1;j<Names.Length;j++)
            {
                var a=samples[Names[i]];var b=samples[Names[j]];
                float delta=0;
                for(int k=0;k<a.Length;k++)delta=Mathf.Max(delta,Quaternion.Angle(a[k],b[k]));
                if(delta<1f)throw new InvalidOperationException("Identical sampled animations: "+Names[i]+" and "+Names[j]);
            }
        }
        finally{EditorSceneManager.ClosePreviewScene(scene);}
    }
    static bool IsAction(AnimatorState s)=>s && (s.name.StartsWith("Attack",StringComparison.OrdinalIgnoreCase)||
        s.name.StartsWith("Work",StringComparison.OrdinalIgnoreCase)||s.name.StartsWith("ULCombat",StringComparison.Ordinal)||
        s.name.StartsWith("ULWork",StringComparison.Ordinal));
    // Mute legacy action transitions without deleting serialized subassets.
    // Direct action sampling does not need these states or transitions.
    static bool MuteActionTransitions(AnimatorStateMachine machine)
    {
        if(!machine)return false;
        bool changed=false;
        foreach(var entry in machine.states)
        {
            if(!entry.state)continue;
            foreach(var transition in entry.state.transitions)
                if(transition && !transition.mute && (IsAction(entry.state)||IsAction(transition.destinationState)))
                {transition.mute=true;EditorUtility.SetDirty(transition);changed=true;}
        }
        foreach(var transition in machine.anyStateTransitions)
            if(transition && !transition.mute && IsAction(transition.destinationState))
            {transition.mute=true;EditorUtility.SetDirty(transition);changed=true;}
        foreach(var child in machine.stateMachines)changed|=MuteActionTransitions(child.stateMachine);
        return changed;
    }
    static void InstallClip(string name,HashSet<string> paths,Dictionary<string,string> byName,bool force)
    {
        string src=SourceFolder+name+".fbx",dest=ClipFolder+"/"+name+".anim";
        var importer=AssetImporter.GetAtPath(src) as ModelImporter;
        if(!importer)throw new InvalidOperationException("Missing FBX "+src);
        // Source hash makes the asset regenerate if a supplied FBX changes.
        string label="ULActionV5_"+AssetDatabase.GetAssetDependencyHash(src).ToString();
        var existing=AssetDatabase.LoadAssetAtPath<AnimationClip>(dest);
        if(!force && existing && AssetDatabase.GetLabels(existing).Contains(label))return;
        if(importer.animationType!=ModelImporterAnimationType.Generic||!importer.importAnimation||
           importer.materialImportMode!=ModelImporterMaterialImportMode.None)
        {
            importer.animationType=ModelImporterAnimationType.Generic;importer.importAnimation=true;
            importer.materialImportMode=ModelImporterMaterialImportMode.None;importer.SaveAndReimport();
        }
        label="ULActionV5_"+AssetDatabase.GetAssetDependencyHash(src).ToString();
        var source=AssetDatabase.LoadAllAssetsAtPath(src).OfType<AnimationClip>()
            .Where(c=>!c.name.StartsWith("__preview__")&&c.length>0).OrderByDescending(c=>c.length).FirstOrDefault();
        if(!source)throw new InvalidOperationException("No clip in "+src);
        var clip=new AnimationClip{name=name,frameRate=source.frameRate};
        var boundRotations=new HashSet<string>();
        foreach(var binding in AnimationUtility.GetCurveBindings(source))
        {
            if(binding.type!=typeof(Transform))continue;
            string last=binding.path.Substring(binding.path.LastIndexOf('/')+1);
            string actual=binding.path;
            if(!paths.Contains(actual) && !byName.TryGetValue(last,out actual))continue;
            var curve=AnimationUtility.GetEditorCurve(source,binding);
            if(curve==null)continue;
            var mapped=binding;mapped.path=actual;
            if((last.Equals("root",StringComparison.OrdinalIgnoreCase)||actual=="") &&
               binding.propertyName.StartsWith("m_LocalPosition.") &&
               (binding.propertyName.EndsWith(".x")||binding.propertyName.EndsWith(".z")))
                curve=AnimationCurve.Constant(0,source.length,curve.Evaluate(0));
            AnimationUtility.SetEditorCurve(clip,mapped,curve);
            if(binding.propertyName.IndexOf("rotation",StringComparison.OrdinalIgnoreCase)>=0||
               binding.propertyName.IndexOf("euler",StringComparison.OrdinalIgnoreCase)>=0)
                boundRotations.Add(actual.Substring(actual.LastIndexOf('/')+1));
        }
        foreach(string bone in new[]{"upperarm_l","upperarm_r","lowerarm_l","lowerarm_r","hand_l","hand_r"})
            if(!boundRotations.Contains(bone))
            {Object.DestroyImmediate(clip);throw new InvalidOperationException(name+" missing rig rotation: "+bone);}
        if(clip.length<=0){Object.DestroyImmediate(clip);throw new InvalidOperationException("Empty clip "+name);}
        var settings=AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime=false;settings.loopBlend=false;
        AnimationUtility.SetAnimationClipSettings(clip,settings);
        clip.EnsureQuaternionContinuity();
        if(existing){EditorUtility.CopySerialized(clip,existing);Object.DestroyImmediate(clip);EditorUtility.SetDirty(existing);}
        else{AssetDatabase.CreateAsset(clip,dest);existing=clip;}
        AssetDatabase.SetLabels(existing,new[]{label});
        AssetDatabase.SaveAssetIfDirty(existing);
    }
}
