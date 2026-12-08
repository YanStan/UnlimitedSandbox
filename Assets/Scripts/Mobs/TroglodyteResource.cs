using System;
using System.Linq;
using UnityEngine;

namespace Unlimited.Mobs
{
    // Independent reference to the authored 64px materials, so an old catalog
    // cannot prevent the new GLB from appearing in the inspection line.
    public sealed class TroglodyteResource : ScriptableObject
    {
        public Material body, teeth;
        public const string ModelPath="Assets/Models/Monsters/Troglodyte.glb";
        public const string MotionPath="Assets/Animations/Troglodyte/Troglodyte.bytes";
    }
}
