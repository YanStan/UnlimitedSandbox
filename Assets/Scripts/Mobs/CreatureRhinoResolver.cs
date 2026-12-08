#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Unlimited.Mobs
{
    // Works in Play Mode even if no generated catalog exists.
    public static class CreatureRhinoResolver
    {
        const string Source="Assets/Models/Monsters/CreatureRhinoSource/";
        const string MaterialPath="Assets/Materials/Monsters/CreatureRhino/CreatureRhino.mat";
        static readonly string[] Names={"Idle","Walk","Run","Attack(1)","Attack(2)","Attack(3)","Get_Hit","Dead","Shout","Jump"};
        static bool HasBody(GameObject model)=>model && model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(s=>s && s.sharedMesh && s.sharedMesh.vertexCount>100);
        public static MobCatalog.Entry Resolve(bool verbose)
        {
            try
            {
                var model=AssetDatabase.LoadAssetAtPath<GameObject>(Source+"Rhinoceros.prefab");
                if(!HasBody(model))model=AssetDatabase.LoadAssetAtPath<GameObject>(Source+"Mesh.FBX");
                if(!HasBody(model))
                {
                    var path=AssetDatabase.GUIDToAssetPath("fdc7c645919f60047929b2f994266803");
                    model=AssetDatabase.LoadAssetAtPath<GameObject>(path);
                }
                if(!HasBody(model)){Debug.LogError("[Creature Rhinoceros] No skinned geometry at "+Source+"Mesh.FBX. Check Assets extraction.");return null;}
                var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
                if(!material){Debug.LogError("[Creature Rhinoceros] Missing "+MaterialPath);return null;}
                var clips=new AnimationClip[Names.Length];
                for(int i=0;i<Names.Length;i++)
                {
                    string path=Source+"Animation/Rhinoceros@"+Names[i]+".FBX";
                    clips[i]=AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                        .Where(c=>!c.name.StartsWith("__preview__",StringComparison.OrdinalIgnoreCase)&&c.length>0)
                        .OrderByDescending(c=>c.length).FirstOrDefault();
                    if(!clips[i])
                    {
                        // Name-based fallback handles a moved source package.
                        string suffix="/Rhinoceros@"+Names[i]+".FBX";
                        foreach(string alternative in AssetDatabase.GetAllAssetPaths().Where(p=>p.EndsWith(suffix,StringComparison.OrdinalIgnoreCase)))
                        {
                            clips[i]=AssetDatabase.LoadAllAssetsAtPath(alternative).OfType<AnimationClip>()
                              .FirstOrDefault(c=>!c.name.StartsWith("__preview__",StringComparison.OrdinalIgnoreCase)&&c.length>0);
                            if(clips[i])break;
                        }
                    }
                    if(!clips[i])Debug.LogWarning("[Creature Rhinoceros] Missing motion "+Names[i]+"; will use idle fallback.");
                }
                int found=clips.Count(c=>c);
                var animator=model.GetComponentInChildren<Animator>(true);
                var anchor=animator?animator.transform:model.transform;
                var idle=clips.FirstOrDefault(c=>c);
                if(idle)
                {
                    var paths=AnimationUtility.GetCurveBindings(idle).Where(b=>b.type==typeof(Transform))
                        .Select(b=>b.path).Where(p=>!string.IsNullOrEmpty(p)).Distinct().ToArray();
                    if(paths.Length>0)
                    {
                        var best=model.GetComponentsInChildren<Transform>(true).OrderByDescending(t=>paths.Count(p=>t.Find(p)!=null)).First();
                        if(paths.Count(p=>best.Find(p)!=null)>paths.Count(p=>anchor.Find(p)!=null))anchor=best;
                    }
                }
                var root=AnimationUtility.CalculateTransformPath(anchor,model.transform);
                if(verbose)Debug.Log("[Creature Rhinoceros] Registered: "+AssetDatabase.GetAssetPath(model)+", clips="+found+"/10, root="+root);
                return new MobCatalog.Entry{name="Creature Rhinoceros",model=model,material=material,
                    avatar=animator?animator.avatar:null,animationRoot=root,directSampling=true,
                    clips=clips,staticPreview=found==0,height=3f,radius=.85f,visualScale=1f,attackRange=3f};
            }
            catch(Exception e){Debug.LogError("[Creature Rhinoceros] Registration failed: "+e);return null;}
        }
    }
}
#endif
