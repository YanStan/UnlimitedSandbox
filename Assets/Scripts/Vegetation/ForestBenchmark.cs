using UnityEngine;
namespace Unlimited.Vegetation {
    // Preserve scene component/serialized values, but disable A/B benchmark.
    public sealed class ForestBenchmark : MonoBehaviour {
        internal static bool Running=>false;
        internal static bool FreezeLod=>false;
        public float warmup=4,duration=8,startupDelay=90;
        public bool autoRun=false;
        public void Begin(){}
    }
}
