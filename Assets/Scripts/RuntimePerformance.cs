using UnityEngine;
namespace Unlimited {
    // Serialized compatibility shell. F8 DigTiming is the only performance recorder.
    public sealed class RuntimePerformance : MonoBehaviour {
        public static bool IsOpen => false;
        internal static bool HideFarForest => false;
        internal static DigTiming.Scope MeasureDensity()=>DigTiming.Measure("density");
    }
}
