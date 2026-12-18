using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Bake only the supplied generic clips, not their duplicate character meshes.
// The source FBXs remain editable but are not runtime model dependencies.
[InitializeOnLoad]
public sealed class LionGuardianJumpSetup : IPreprocessBuildWithReport
{
    const string Controller="Assets/lionGuardian/lionGuardian Animator Controller.controller";
    const string Folder="Assets/lionGuardian/Animations/";
    static LionGuardianJumpSetup()
    {
        EditorApplication.delayCall += () => Ensure(false);
        EditorApplication.playModeStateChanged += state => {
            if(state==PlayModeStateChange.ExitingEditMode) Ensure(false);
        };
    }
    public int callbackOrder => -300;
    public void OnPreprocessBuild(BuildReport report)
    {
        if(!Ensure(false))throw new BuildFailedException("LionGuardian jump/run animations could not be installed.");
    }
    [MenuItem("Unlimited/Player/Install jump and run animations")]
    static void Install() { Ensure(true); }
    static bool Ensure(bool force)
    {
        using var diagStartup=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("LionGuardianJumpSetup.Ensure");
        if(!LionGuardianControllerRepair.Ensure())return false;
        var controller=AssetDatabase.LoadAssetAtPath<AnimatorController>(Controller);
        if(!controller || controller.layers.Length==0)return false;
        if(!AssetDatabase.IsValidFolder("Assets/Animations"))AssetDatabase.CreateFolder("Assets","Animations");
        var machine=controller.layers[0].stateMachine;
        bool jump=InstallClip(controller,machine,"Jump","Jumping.fbx","LionGuardianJumpV2",false,1f,force);
        bool run=InstallClip(controller,machine,"Run","Fast Run.fbx","LionGuardianFastRunInPlaceV2",true,1f,force);
        AssetDatabase.SaveAssetIfDirty(controller);
        return jump && run;
    }
    static bool InstallClip(AnimatorController controller,AnimatorStateMachine machine,string stateName,
        string file,string clipName,bool loop,float speed,bool force)
    {
        var source=AssetDatabase.LoadAllAssetsAtPath(Folder+file).OfType<AnimationClip>()
            .Where(c=>!c.name.StartsWith("__preview__") && c.length>0)
            .OrderByDescending(c=>c.length).FirstOrDefault();
        if(!source){Debug.LogError("[LionGuardian] "+file+" has no animation clip.");return false;}
        string path="Assets/Animations/"+clipName+".anim";
        var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if(!clip || force)
        {
            var copy=Object.Instantiate(source);copy.name=clipName;
            // The FBX has an explicit root bone trajectory, independent of Animator
            // root motion. Remove horizontal movement from this copy only.
            foreach(var binding in AnimationUtility.GetCurveBindings(copy))
            {
                if(binding.type!=typeof(Transform) ||
                    !(binding.path=="root" || binding.path.EndsWith("/root",System.StringComparison.OrdinalIgnoreCase)
                      || string.IsNullOrEmpty(binding.path)))continue;
                if(!binding.propertyName.StartsWith("m_LocalPosition."))continue;
                var curve=AnimationUtility.GetEditorCurve(copy,binding);
                if(curve==null || curve.length==0)continue;
                if(binding.propertyName.EndsWith(".x") || binding.propertyName.EndsWith(".z"))
                    AnimationUtility.SetEditorCurve(copy,binding,AnimationCurve.Constant(0f,copy.length,0f));
                else if(!loop && binding.propertyName.EndsWith(".y"))
                {
                    // Crouching remains visible; actual height is driven by the controller.
                    var keys=curve.keys;
                    for(int i=0;i<keys.Length;i++) {
                        var key=keys[i];if(key.value>0f){key.value=0f;key.inTangent=0;key.outTangent=0;}keys[i]=key;
                    }
                    curve.keys=keys;AnimationUtility.SetEditorCurve(copy,binding,curve);
                }
            }
            var settings=AnimationUtility.GetAnimationClipSettings(copy);settings.loopTime=loop;
            AnimationUtility.SetAnimationClipSettings(copy,settings);
            if(clip){EditorUtility.CopySerialized(copy,clip);Object.DestroyImmediate(copy);EditorUtility.SetDirty(clip);}
            else {AssetDatabase.CreateAsset(copy,path);clip=copy;}
            AssetDatabase.SaveAssetIfDirty(clip);
        }
        var state=machine.states.Select(s=>s.state).FirstOrDefault(s=>s.name==stateName);
        if(!state)state=machine.AddState(stateName);
        if(state.motion!=clip || state.speed!=speed || state.speedParameterActive || state.transitions.Any(t=>t&&!t.mute))
        {
            state.motion=clip;state.speed=speed;state.speedParameterActive=false;
            foreach(var transition in state.transitions)if(transition&&!transition.mute){transition.mute=true;EditorUtility.SetDirty(transition);}
            EditorUtility.SetDirty(state);EditorUtility.SetDirty(controller);
        }
        return true;
    }
}
