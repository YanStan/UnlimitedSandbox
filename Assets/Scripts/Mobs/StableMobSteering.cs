using System;
using UnityEngine;

namespace Unlimited.Mobs
{
    // Per-creature local steering, no NavMesh rebuild or global path requests.
    // A valid detour is a commitment, not a new left/right coin flip each frame.
    internal sealed class StableMobSteering
    {
        const float ProbeInterval=.15f;
        const float DetourCommit=.75f;
        const float RetryPause=.28f;
        const float FailedHeadingMemory=1.15f;
        static readonly float[] Angles={40f,70f,100f,135f};
        Vector3 heading,failedHeading;
        float nextProbe,detourUntil,failedUntil,stalledTime;
        int preferredSide;
        bool detouring;

        internal Vector3 Choose(Vector3 desired,float now,Func<Vector3,bool> canStep)
        {
            if(desired.sqrMagnitude<.01f) return Vector3.zero;
            if(now<nextProbe)return heading;
            nextProbe=now+ProbeInterval;
            // Follow a committed world-space direction for a short interval.
            // If a real collision blocks it, the per-frame safety check stops movement.
            if(detouring && heading.sqrMagnitude>.01f && now<detourUntil &&
               Vector3.Dot(heading,desired)>-.5f && Can(heading,now,canStep))
                return heading;

            if(Can(desired,now,canStep))
            {
                heading=desired;
                detouring=false;
                return heading;
            }
            // Continue along the same clear bypass instead of alternating
            // direct, left and right at every tiny change in the raycast.
            if(detouring && heading.sqrMagnitude>.01f &&
               Vector3.Dot(heading,desired)>-.25f && Can(heading,now,canStep))
            {
                detourUntil=now+DetourCommit;
                return heading;
            }

            int first=preferredSide==0?1:preferredSide;
            // Search every angle on the preferred side before trying the other.
            for(int pass=0;pass<2;pass++)
            {
                int side=pass==0?first:-first;
                foreach(float angle in Angles)
                {
                    Vector3 candidate=Quaternion.AngleAxis(angle*side,Vector3.up)*desired;
                    if(!Can(candidate,now,canStep))continue;
                    preferredSide=side;
                    heading=candidate;
                    detouring=true;
                    detourUntil=now+DetourCommit;
                    return heading;
                }
            }
            heading=Vector3.zero;
            detouring=false;
            nextProbe=now+RetryPause;
            return heading;
        }

        bool Can(Vector3 direction,float now,Func<Vector3,bool> canStep)
        {
            // A recent failed move may have passed a raycast but hit a wider
            // CharacterController or another mob. Do not retry it immediately.
            return (now>=failedUntil || Vector3.Dot(failedHeading,direction)<.94f) && canStep(direction);
        }

        internal void Blocked(float now)
        {
            if(heading.sqrMagnitude<.01f)return;
            failedHeading=heading;
            failedUntil=now+FailedHeadingMemory;
            heading=Vector3.zero;
            detouring=false;
            nextProbe=now+RetryPause;
            stalledTime=0f;
        }

        internal void Observe(Vector3 intended,Vector3 actual,float speed,float dt,float now)
        {
            if(intended.sqrMagnitude<.01f || speed<=.01f || dt<=0f)return;
            // Accumulate only genuine lack of progress for a quarter second.
            // A single sliding / low-displacement frame never changes the plan.
            float progress=Vector3.Dot(actual,intended);
            if(progress<speed*dt*.20f)stalledTime+=dt;
            else stalledTime=0f;
            if(stalledTime>=.28f)Blocked(now);
        }

        internal void Reset()
        {
            heading=Vector3.zero;
            failedHeading=Vector3.zero;
            nextProbe=detourUntil=failedUntil=stalledTime=0f;
            detouring=false;
            // Keep the side preference for future encounters.
        }
    }
}

namespace Unlimited.Mobs
{
    // Strict attack range is distinct from the slightly wider movement-stop
    // envelope. Brief obstructions do not instantly restart locomotion.
    internal sealed class MobCombatRange
    {
        bool held;
        float clearUntil;
        internal bool Update(bool exactRange,bool exitRange,bool lineClear,float now)
        {
            if(!exitRange){Reset();return false;}
            if(lineClear && exactRange)
            {
                held=true;
                clearUntil=now+.22f;
            }
            else if(!held||now>=clearUntil) held=false;
            return held;
        }
        internal void Reset(){held=false;clearUntil=0f;}
    }

    internal static class MobGait
    {
        internal static bool Run(bool running,float distance,float threshold)
        {
            float margin=Mathf.Clamp(threshold*.08f,.25f,.65f);
            return running?distance>threshold-margin:distance>threshold+margin;
        }
    }
}
