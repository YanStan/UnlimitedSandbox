using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;
namespace Unlimited {
public sealed class DigTiming : MonoBehaviour {
 static readonly Dictionary<string,double> times = new Dictionary<string,double>();
 static readonly Dictionary<string,int> counts = new Dictionary<string,int>();
 static readonly StringBuilder buffer = new StringBuilder();
 static bool enabledLog, inStrike;
 static int hit;
 static string path;
 float nextFlush;
 [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
 static void Install() {
  if (enabledLog) return;
  try {
   path=Path.Combine(Path.GetDirectoryName(Application.dataPath),"UnlimitedDigProfile_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".txt");
   File.WriteAllText(path,"Times in ms; nested scopes overlap; colliderAssign excludes deferred physics work.\n");
   enabledLog=true;
   var go=new GameObject("Dig timing recorder"); DontDestroyOnLoad(go); go.AddComponent<DigTiming>();
  } catch(Exception e) { Debug.LogWarning("Dig profiler: "+e.Message); }
 }
 public struct Scope : IDisposable {
  internal string name; internal long start; internal bool strike;
  public void Dispose() {
   if(name==null || !enabledLog) return;
   double ms=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
   if(strike) {
    buffer.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,"hit={0} frame={1} total={2:F2}",hit,Time.frameCount,ms);
    foreach(var v in times) buffer.AppendFormat(System.Globalization.CultureInfo.InvariantCulture," {0}={1:F2}",v.Key,v.Value);
    foreach(var v in counts) buffer.AppendFormat(" {0}={1}",v.Key,v.Value);
    buffer.AppendLine(); inStrike=false;
   } else if(inStrike) { times.TryGetValue(name,out double old); times[name]=old+ms; }
   else if(ms>=1 || name=="caveRebuild") buffer.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,"frame={0} lastHit={1} {2}={3:F2}\n",Time.frameCount,hit,name,ms);
  }
 }
 public static Scope Measure(string name) => enabledLog ? new Scope{name=name,start=Stopwatch.GetTimestamp()} : default;
 public static void Count(string name,int n) { if(!enabledLog)return; if(inStrike){counts.TryGetValue(name,out int old);counts[name]=old+n;} else if(name=="clipBoxes"||name=="clipNewBoxes"||name=="caveDirtyModules"||name=="caveDirtyPorts"||name=="cavePortBuilds"||name=="cavePortCacheHits")buffer.AppendLine("frame="+Time.frameCount+" lastHit="+hit+" "+name+"="+n); }
 public static Scope Strike(Vector3 p,bool build,int patches,int history) {
  if(!enabledLog)return default;
  hit++; times.Clear(); counts.Clear(); inStrike=true;
  buffer.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,"begin hit={0} frame={1} pos={2:F1},{3:F1},{4:F1} build={5} patches={6} history={7}\n",hit,Time.frameCount,p.x,p.y,p.z,build,patches,history);
  return new Scope{name="strike",start=Stopwatch.GetTimestamp(),strike=true};
 }
 void Update(){ if(!enabledLog)return; if(Time.unscaledDeltaTime>0.05f) buffer.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,"frame={0} lastHit={1} frameMs={2:F2}\n",Time.frameCount,hit,Time.unscaledDeltaTime*1000); if(Time.unscaledTime>=nextFlush){nextFlush=Time.unscaledTime+2;Flush();} }
 static void Flush(){if(!enabledLog||buffer.Length==0)return;try{File.AppendAllText(path,buffer.ToString());buffer.Clear();}catch(Exception e){enabledLog=false;Debug.LogWarning("Dig profiler: "+e.Message);}}
 void OnApplicationQuit(){Flush();}
 void OnApplicationPause(bool paused){if(paused)Flush();}
}
}
