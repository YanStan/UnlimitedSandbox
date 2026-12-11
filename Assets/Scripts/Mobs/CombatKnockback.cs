using UnityEngine;

namespace Unlimited.Mobs
{
    // A short, horizontal, collision-aware impulse. Each accepted hit adds
    // exactly half a metre of intended displacement (walls can shorten it).
    internal struct CombatKnockback
    {
        internal const float Distance=.5f;
        internal const float Duration=.12f;
        private Vector3 remaining;
        private float timeLeft;
        internal bool Active => timeLeft>0f && remaining.sqrMagnitude>1e-10f;

        internal void Push(Transform victim,Vector3 attackerPosition)
        {
            Vector3 away=victim.position-attackerPosition;
            away.y=0f;
            if(away.sqrMagnitude<.00001f)
            {
                away=-victim.forward;
                away.y=0f;
                if(away.sqrMagnitude<.00001f)away=Vector3.back;
            }
            remaining+=away.normalized*Distance;
            timeLeft=Duration;
        }

        internal void Clear(){remaining=Vector3.zero;timeLeft=0f;}

        internal bool Step(CharacterController controller,float dt)
        {
            if(!Active){Clear();return false;}
            if(!controller || !controller.enabled){Clear();return false;}
            if(dt<=0f)return true;
            float part=Mathf.Clamp01(dt/timeLeft);
            Vector3 displacement=remaining*part;
            // Advance the intended distance even when blocked; never push
            // through a wall or accumulate displacement against a collider.
            remaining-=displacement;
            timeLeft-=dt;
            controller.Move(displacement);
            if(timeLeft<=0f)Clear();
            return true;
        }
    }
}
