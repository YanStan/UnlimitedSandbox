using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Unlimited.Mobs
{
    // The shared lion model has an authored clip named Idle. The combat
    // state machine expects idle1..idle3. Keep the original imported asset
    // untouched; just supply aliases before TestMonster.Awake runs.
    [DisallowMultipleComponent]
    public sealed class SilverCatAnimationAliases : MonoBehaviour
    {
        readonly List<AnimationClip> owned = new List<AnimationClip>();

        public AnimationClip[] Prepare(AnimationClip[] source)
        {
            var result = (source ?? Array.Empty<AnimationClip>())
                .Where(c => c && c.length > 0f && !c.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase)).ToList();
            var idle = result.FirstOrDefault(c => string.Equals(c.name,"idle1",StringComparison.OrdinalIgnoreCase))
                ?? result.FirstOrDefault(c => c.name.IndexOf("idle",StringComparison.OrdinalIgnoreCase)>=0)
                ?? (result.Count==1 ? result[0] : null);
            if (!idle)
            {
                Debug.LogWarning("[Silver Cat] No imported idle animation found on the shared UndeadCat model.",this);
                return result.ToArray();
            }
            foreach (string name in new[]{"idle1","idle2","idle3"})
            {
                if(result.Any(c=>string.Equals(c.name,name,StringComparison.OrdinalIgnoreCase)))continue;
                var alias=Instantiate(idle);
                alias.name=name;
                alias.hideFlags=HideFlags.DontSave;
                owned.Add(alias);
                result.Add(alias);
            }
            return result.ToArray();
        }

#if UNITY_EDITOR
        // Imported generic/legacy clips are sampled relative to their binding
        // root, which can be a child scene wrapper depending on the importer.
        // Keep the model root if bindings already resolve there.
        public static Transform FindSamplingRoot(Transform model,Transform fallback,AnimationClip[] clips)
        {
            if(clips==null)return fallback;
            var clip=clips.FirstOrDefault(c=>c && c.name.IndexOf("idle",StringComparison.OrdinalIgnoreCase)>=0)
                ?? clips.FirstOrDefault(c=>c && c.length>0f);
            if(!clip)return fallback;
            var paths=UnityEditor.AnimationUtility.GetCurveBindings(clip)
                .Select(b=>b.path).Where(p=>!string.IsNullOrEmpty(p)).Distinct().ToArray();
            if(paths.Length==0)return fallback;
            int Score(Transform root)=>paths.Count(p=>root.Find(p));
            int bestScore=Score(fallback);
            Transform best=fallback;
            if(bestScore==paths.Length)return best;
            foreach(var candidate in model.GetComponentsInChildren<Transform>(true))
            {
                int score=Score(candidate);
                if(score>bestScore){best=candidate;bestScore=score;}
                if(bestScore==paths.Length)break;
            }
            if(bestScore==0)Debug.LogWarning("[Silver Cat] No imported animation paths matched the model hierarchy.");
            return best;
        }
#endif

        void OnDestroy()
        {
            foreach(var clip in owned)if(clip)Destroy(clip);
        }
    }
}
