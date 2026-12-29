using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unlimited.Mobs
{
    [DisallowMultipleComponent]
    public sealed class CreatureRhinoAnimationAliases : MonoBehaviour
    {
        readonly List<AnimationClip> owned = new List<AnimationClip>();
        // Single alias table for the old inspection clone path and the
        // streamed shared-reference path. Preserve the exact insertion order.
        internal static void ForEachAlias1194(AnimationClip[] source,Action<string,AnimationClip> add)
        {
            if(source==null)return;
            var fallback=Array.Find(source,c=>c);
            if(!fallback)return;
            void Add(string name,int index)=>add(name,index<source.Length && source[index]?source[index]:fallback);
            for(int i=1;i<=3;i++){Add("idle"+i,0);Add("gethit"+i,6);Add("death"+i,7);}
            Add("walk",1);for(int i=2;i<=5;i++)Add("walk"+i,1);
            Add("run",2);Add("run2",2);Add("run3",2);
            for(int i=1;i<=7;i++)Add("attack"+i,3+(i-1)%3);
            Add("rage1",8);Add("rage2",8);Add("jump",9);
            Add("strafeleft",1);Add("straferight",1);Add("walkback",1);
            Add("turn180",0);Add("standup",0);Add("crawl",1);
        }
        public AnimationClip[] Prepare(AnimationClip[] source)
        {
            var result=new List<AnimationClip>();
            ForEachAlias1194(source,(name,original)=>{
                var clip=Instantiate(original);
                clip.name=name;
                clip.hideFlags=HideFlags.DontSave;
                owned.Add(clip);
                result.Add(clip);
            });
            return result.ToArray();
        }
        void OnDestroy(){foreach(var clip in owned)if(clip)Destroy(clip);}
    }
}
