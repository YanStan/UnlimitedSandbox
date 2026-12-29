using UnityEngine;
using Stopwatch=System.Diagnostics.Stopwatch;
namespace Unlimited {
    // Preserve startup gate clock and call sites; no separate recorder, timer,
    // PlayerLoop hooks, log subscription or diagnostic files.
    internal static class StartupDiagnostics {
        static long start;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset(){start=Stopwatch.GetTimestamp();}
        internal static float ElapsedSeconds75 => start==0?0f:(float)((Stopwatch.GetTimestamp()-start)/(double)Stopwatch.Frequency);
        internal static DigTiming.Scope Measure(string name,bool verbose=true)=>DigTiming.Measure(name);
        internal static void Mark(string text){}
        internal static void PostStartupNote75(string message){}
        internal static void LogLoop(string message){}
        internal static void Reason(string reason,string detail){}
        internal static void Snapshot(Vector3 p){}
        internal static void Complete(){}
    }
}
