namespace Unlimited.Vegetation {
    internal static class ForestMetrics {
        static readonly string[] names={"Forest.Update","Forest.Colliders","Forest.Scan","Forest.Unload","Forest.Spawn","Forest.Ground","Forest.LOD"};
        internal static Unlimited.DigTiming.Scope Measure(int i)=>Unlimited.DigTiming.Measure(names[i]);
        internal static string Report(int frames)=>"Use F8";
    }
}
