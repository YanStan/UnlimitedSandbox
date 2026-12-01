using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;
namespace Unlimited {
[DefaultExecutionOrder(10000)]
public sealed class DigTiming : MonoBehaviour {
 static readonly Dictionary<string,double> times = new Dictionary<string,double>();
 static readonly Dictionary<string,int> counts = new Dictionary<string,int>();
 static readonly StringBuilder buffer = new StringBuilder();
 static bool enabledLog, inStrike;
 static int hit;
 // First 45 seconds: aggregate every call (including sub-ms calls), independently of dig strikes.
 static readonly Dictionary<string,double> startupTimes=new Dictionary<string,double>();
 static readonly Dictionary<string,double> startupPeaks=new Dictionary<string,double>();
 static readonly Dictionary<string,int> startupCalls=new Dictionary<string,int>();
 static readonly Dictionary<string,int> startupCounters=new Dictionary<string,int>();
 static readonly Dictionary<string,int> startupState=new Dictionary<string,int>();
 static bool startupRecording;
 static float startupBegin;
 float startupNext;
 int startupFrames;
 double startupFrameSum,startupFrameMax;
 public static void StartupState(string name,int value){if(startupRecording)startupState[name]=value;}
 public static void StartupNote(string report){if(startupRecording)buffer.AppendLine("STARTUP ENGINE t="+(Time.realtimeSinceStartup-startupBegin).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+"s\n"+report);}
 static void StartupSample(string name,double ms){
  if(!startupRecording)return;
  startupTimes.TryGetValue(name,out double old);startupTimes[name]=old+ms;
  startupPeaks.TryGetValue(name,out double peak);startupPeaks[name]=Math.Max(peak,ms);
  startupCalls.TryGetValue(name,out int calls);startupCalls[name]=calls+1;
 }
 static string path;
 float nextFlush;
 [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
 static void Install() {
  if (enabledLog) return;
  try {
   path=Path.Combine(Path.GetDirectoryName(Application.dataPath),"UnlimitedDigProfile_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".txt");
   File.WriteAllText(path,"Times in ms; nested scopes overlap; colliderAssign excludes deferred physics work.\n");
   enabledLog=true; startupRecording=true; startupBegin=Time.realtimeSinceStartup;
   buffer.AppendLine("STARTUP V2: first 45s, per-window total/max/calls in ms; nested timings overlap; frame time includes GPU/engine work.");
   var go=new GameObject("Dig timing recorder"); DontDestroyOnLoad(go); go.AddComponent<DigTiming>();
  } catch(Exception e) { Debug.LogWarning("Dig profiler: "+e.Message); }
 }
 public struct Scope : IDisposable {
  internal string name; internal long start; internal bool strike;
  public void Dispose() {
   if(name==null || !enabledLog) return;
   double ms=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
   StartupSample(name,ms);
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
 public static void Count(string name,int n) { if(!enabledLog)return; if(startupRecording){startupCounters.TryGetValue(name,out int total);startupCounters[name]=total+n;} if(inStrike){counts.TryGetValue(name,out int old);counts[name]=old+n;} else if(name=="clipBoxes"||name=="clipNewBoxes"||name=="caveDirtyModules"||name=="caveDirtyPorts"||name=="cavePortBuilds"||name=="cavePortCacheHits")buffer.AppendLine("frame="+Time.frameCount+" lastHit="+hit+" "+name+"="+n); }
 public static Scope Strike(Vector3 p,bool build,int patches,int history) {
  if(!enabledLog)return default;
  hit++; times.Clear(); counts.Clear(); inStrike=true;
  buffer.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,"begin hit={0} frame={1} pos={2:F1},{3:F1},{4:F1} build={5} patches={6} history={7}\n",hit,Time.frameCount,p.x,p.y,p.z,build,patches,history);
  return new Scope{name="strike",start=Stopwatch.GetTimestamp(),strike=true};
 }
 void LateUpdate(){
  if(!startupRecording)return;
  float age=Time.realtimeSinceStartup-startupBegin;
  double frameMs=Time.unscaledDeltaTime*1000.0;
  startupFrames++;startupFrameSum+=frameMs;startupFrameMax=Math.Max(startupFrameMax,frameMs);
  if(age<startupNext && age<45f)return;
  startupNext=age+1f;
  buffer.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,"STARTUP t={0:F2}s frame={1} fps={2:F1} avgMs={3:F2} maxMs={4:F2} frames={5}",age,Time.frameCount,1000*startupFrames/Math.Max(.001,startupFrameSum),startupFrameSum/startupFrames,startupFrameMax,startupFrames);
  foreach(var e in startupState)buffer.AppendFormat(" {0}={1}",e.Key,e.Value);
  foreach(var e in startupTimes)buffer.AppendFormat(System.Globalization.CultureInfo.InvariantCulture," {0}={1:F2}/{2:F2}/{3}",e.Key,e.Value,startupPeaks[e.Key],startupCalls[e.Key]);
  foreach(var e in startupCounters)buffer.AppendFormat(" {0}={1}",e.Key,e.Value);
  buffer.AppendLine();startupTimes.Clear();startupPeaks.Clear();startupCalls.Clear();startupCounters.Clear();
  startupFrames=0;startupFrameSum=startupFrameMax=0;
  if(age>=45f){startupRecording=false;buffer.AppendLine("STARTUP END");Flush();}
 }
 void Update(){ if(!enabledLog)return; if(Time.unscaledDeltaTime>0.05f) buffer.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,"frame={0} lastHit={1} frameMs={2:F2}\n",Time.frameCount,hit,Time.unscaledDeltaTime*1000); if(Time.unscaledTime>=nextFlush){nextFlush=Time.unscaledTime+2;Flush();} }
 static void Flush(){if(!enabledLog||buffer.Length==0)return;try{File.AppendAllText(path,buffer.ToString());buffer.Clear();}catch(Exception e){enabledLog=false;Debug.LogWarning("Dig profiler: "+e.Message);}}
 void OnApplicationQuit(){Flush();}
 void OnApplicationPause(bool paused){if(paused)Flush();}
}
}
