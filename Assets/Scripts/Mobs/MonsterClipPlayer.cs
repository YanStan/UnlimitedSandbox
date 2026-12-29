using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Unlimited.Mobs
{
    // Direct generic clip playback. No Animator Controller, state hashes, or generated .anim assets.
    internal sealed class MonsterClipPlayer : IDisposable
    {
        readonly Animator animator;
        readonly bool sample;
        PlayableGraph graph;
        AnimationMixerPlayable mixer;
        readonly AnimationClipPlayable[] nodes = new AnimationClipPlayable[2];
        readonly AnimationClip[] clips = new AnimationClip[2];
        readonly bool[] loops = new bool[2];
        readonly float[] times = new float[2];
        int active = -1;
        float blend;
        const float BlendTime = 0.10f;

        public MonsterClipPlayer(Animator animator, bool sample)
        {
            this.animator = animator;
            this.sample = sample;
            animator.runtimeAnimatorController = null;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.enabled = !sample;
            if (sample) return;
            graph = PlayableGraph.Create("UnlimitedMonsterClips");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            mixer = AnimationMixerPlayable.Create(graph, 2);
            var output = AnimationPlayableOutput.Create(graph, "Monster skeleton", animator);
            output.SetSourcePlayable(mixer);
            graph.Play();
        }

        public void Play(AnimationClip clip, bool loop)
        {
            int next = active < 0 ? 0 : 1 - active;
            if (!sample)
            {
                if (nodes[next].IsValid())
                {
                    graph.Disconnect(mixer, next);
                    graph.DestroyPlayable(nodes[next]);
                }
                nodes[next] = AnimationClipPlayable.Create(graph, clip);
                nodes[next].SetApplyFootIK(false);
                nodes[next].SetApplyPlayableIK(false);
                graph.Connect(nodes[next], 0, mixer, next);
            }
            clips[next] = clip;
            times[next] = 0f;
            loops[next] = loop;
            blend = active < 0 || sample ? BlendTime : 0f;
            active = next;
            Tick(0f);
        }

        public void Tick(float dt, bool applyPose=true)
        {
            if (active < 0 || !animator) return;
            int old = 1 - active;
            if (sample)
            {
                Advance(active, dt);
                if(applyPose)clips[active].SampleAnimation(animator.gameObject, times[active]);
                return;
            }
            Advance(active, dt);
            blend = Mathf.Min(BlendTime, blend + dt);
            // Advance both logical clocks and blend time even when no bone
            // transforms are applied. Play(...) still evaluates Tick(0)
            // immediately on every state change. When a full sample returns,
            // both clips are at the correct present time, not a delayed phase.
            if(!applyPose)
            {
                if(nodes[old].IsValid())Advance(old,dt);
                return;
            }
            nodes[active].SetTime(times[active]);
            float weight = blend / BlendTime;
            mixer.SetInputWeight(active, weight);
            if (nodes[old].IsValid())
            {
                Advance(old, dt);
                nodes[old].SetTime(times[old]);
                mixer.SetInputWeight(old, 1f - weight);
            }
            else mixer.SetInputWeight(old, 0f);
            graph.Evaluate(0f);
            if (weight >= 1f && nodes[old].IsValid())
            {
                graph.Disconnect(mixer, old);
                graph.DestroyPlayable(nodes[old]);
                nodes[old] = default;
                clips[old] = null;
            }
        }

        void Advance(int index, float dt)
        {
            float length = Mathf.Max(0.001f, clips[index].length);
            // Explicit wrap independent of the glTF importer's loop flags.
            times[index] = loops[index] ? Mathf.Repeat(times[index] + dt, length)
                : Mathf.Min(times[index] + dt, Mathf.Max(0f, length - 0.0001f));
        }

        public void Dispose()
        {
            if (graph.IsValid()) graph.Destroy();
        }
    }
}
