using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Globalization;
using UnityEngine;
using Unity.Profiling;
using UnityEngine.InputSystem;
using Stopwatch = System.Diagnostics.Stopwatch;
namespace Unlimited {
[DefaultExecutionOrder(-32000)]
public sealed class DigTiming : MonoBehaviour {
 static DigTiming instance;
 static bool recording;
 public static bool Recording => recording;
 static readonly List<string> notes=new List<string>(8);
 public static void Note(string message){
  if(recording && System.Threading.Thread.CurrentThread.ManagedThreadId==mainThread && notes.Count<8)
   notes.Add(message);
 }
 static int mainThread;
 static readonly List<Event> events = new List<Event>(2048);
 static readonly Dictionary<string,int> states = new Dictionary<string,int>();
 struct Event { public string name; public long start,end; }
 public struct Scope : IDisposable {
  internal string name; internal long start;
  public void Dispose(){if(name!=null && recording && System.Threading.Thread.CurrentThread.ManagedThreadId==mainThread && events.Count<20000) events.Add(new Event{name=name,start=start,end=Stopwatch.GetTimestamp()});}
 }
 public static Scope Measure(string name)=> recording && System.Threading.Thread.CurrentThread.ManagedThreadId==mainThread ? new Scope{name=name,start=Stopwatch.GetTimestamp()} : default;
 public static Scope Strike(Vector3 p,bool build,int patches,int history)=>Measure("digStrike");
 public static void Count(string name,int n){if(recording && System.Threading.Thread.CurrentThread.ManagedThreadId==mainThread){states.TryGetValue(name,out int old);states[name]=old+n;}}
 public static void StartupState(string name,int value){if(recording && System.Threading.Thread.CurrentThread.ManagedThreadId==mainThread)states[name]=value;}
 public static void StartupNote(string report){}
 [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)] static void Install(){if(instance)return;mainThread=System.Threading.Thread.CurrentThread.ManagedThreadId;var go=new GameObject("Unlimited Freeze Profiler 65");DontDestroyOnLoad(go);instance=go.AddComponent<DigTiming>();}
 readonly List<ProfilerRecorder> recorders=new List<ProfilerRecorder>();
 readonly List<string> names=new List<string>();
 readonly Queue<string> history=new Queue<string>();
 StreamWriter writer; long previous; int frame,g0,g1,g2; float nextFlush; string path; int spikes; Transform player;
 long capturedFrames,frames50,frames100,ignoredRouteFrames,gateFrames,sideFrames;
 double sumWallMs,maxWallMs;
 static double Ms(long ticks)=>ticks*1000.0/Stopwatch.Frequency;
 static string F(double x)=>x.ToString("F3",CultureInfo.InvariantCulture);
 void Add(ProfilerCategory category,string name){try{var r=ProfilerRecorder.StartNew(category,name,1);if(r.Valid){recorders.Add(r);names.Add(name);}else{r.Dispose();writer.WriteLine("UNAVAILABLE "+name);}}catch(Exception e){writer.WriteLine("UNAVAILABLE "+name+" "+e.GetType().Name);}}
 void Begin(){try{
  string dir=@"C:\Unlimited Sandbox";Directory.CreateDirectory(dir);path=Path.Combine(dir,"UnlimitedFreeze65_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".txt");writer=new StreamWriter(path,false,Encoding.UTF8);writer.WriteLine("Freeze65 | Unity "+Application.unityVersion+" | "+SystemInfo.processorType+" | "+SystemInfo.graphicsDeviceName+" | mobs disabled | native timings in ns; memory in bytes; counts raw");
  foreach(string n in new[]{"Main Thread","Render Thread","PlayerLoop","GC.Collect","WaitForJobGroupID","Gfx.WaitForPresentOnGfxThread","Physics.Simulate","Physics.SyncTransforms","Physics.BakeMesh","Loading.ReadObject","AsyncReadManager.ReadFile","JobHandle.Complete","Terrain.Flush","TerrainData.SetHoles"})Add(ProfilerCategory.Internal,n);
  foreach(string n in new[]{"GC Allocated In Frame","GC Used Memory","Total Used Memory","Total Reserved Memory"})Add(ProfilerCategory.Memory,n);
  foreach(string n in new[]{"Draw Calls Count","Batches Count","Triangles Count","Vertices Count","SetPass Calls Count"})Add(ProfilerCategory.Render,n);
  Add(ProfilerCategory.Physics,"Physics.Simulate");
  FrameTimingManager.CaptureFrameTimings();events.Clear();states.Clear();notes.Clear();history.Clear();spikes=0;capturedFrames=frames50=frames100=ignoredRouteFrames=gateFrames=sideFrames=0;sumWallMs=maxWallMs=0;previous=Stopwatch.GetTimestamp();frame=Time.frameCount;g0=GC.CollectionCount(0);g1=GC.CollectionCount(1);g2=GC.CollectionCount(2);nextFlush=Time.realtimeSinceStartup+2;var p=FindFirstObjectByType<global::PlayerController>();player=p?p.transform:null;recording=true;Debug.Log("[Freeze65] Recording: "+path);
 }catch(Exception e){End();Debug.LogError("[Freeze65] "+e);}}
 readonly FrameTiming[] timings=new FrameTiming[1];
 void Update(){bool toggle=Keyboard.current!=null && Keyboard.current.f8Key.wasPressedThisFrame;if(recording)Capture();if(toggle){if(recording)End();else Begin();}}
 void Capture(){long now=Stopwatch.GetTimestamp();double wall=Ms(now-previous);capturedFrames++;sumWallMs+=wall;maxWallMs=Math.Max(maxWallMs,wall);if(wall>=50)frames50++;if(wall>=100)frames100++;
  if(states.ContainsKey("65.virginRouteGateIgnored"))ignoredRouteFrames++;
  if(states.ContainsKey("65.sideContactFrames"))sideFrames++;
  foreach(var st in states)if(st.Key.StartsWith("65.moveGate.",StringComparison.Ordinal)){gateFrames++;break;}
  var b=new StringBuilder(2048);b.Append("FRAME ").Append(frame).Append(" wallMs=").Append(F(wall)).Append(" unityUnscaledMs=").Append(F(Time.unscaledDeltaTime*1000));if(player)b.Append(" pos=").Append(player.position.ToString("F2"));int a=GC.CollectionCount(0),c=GC.CollectionCount(1),d=GC.CollectionCount(2);b.Append(" GCdelta=").Append(a-g0).Append(',').Append(c-g1).Append(',').Append(d-g2);g0=a;g1=c;g2=d;
  if(FrameTimingManager.GetLatestTimings(1,timings)>0)b.Append(" cpuMs=").Append(F(timings[0].cpuFrameTime)).Append(" gpuMs=").Append(F(timings[0].gpuFrameTime));FrameTimingManager.CaptureFrameTimings();
  for(int i=0;i<recorders.Count;i++)b.Append(" | ").Append(names[i]).Append('=').Append(recorders[i].LastValue);
  foreach(var s in states)b.Append(" | ").Append(s.Key).Append('=').Append(s.Value);
  events.Sort((x,y)=>x.start.CompareTo(y.start));foreach(var e in events)b.Append("\n  ").Append(e.name).Append(" atMs=").Append(F(Ms(e.start-previous))).Append(" durationMs=").Append(F(Ms(e.end-e.start)));
  foreach(var note in notes)b.Append("\n  NOTE ").Append(note);
  bool hasNote=notes.Count>0;
  string line=b.ToString();if(wall>=33.0){spikes++;writer.WriteLine("SPIKE "+spikes);foreach(string h in history)writer.WriteLine("PRE "+h);writer.WriteLine(line);}else if(hasNote||frame%60==0)writer.WriteLine(line);history.Enqueue(line);while(history.Count>3)history.Dequeue();events.Clear();states.Clear();notes.Clear();frame=Time.frameCount;previous=now;if(Time.realtimeSinceStartup>=nextFlush){writer.Flush();nextFlush=Time.realtimeSinceStartup+2;}}
 void End(){recording=false;foreach(var r in recorders)r.Dispose();recorders.Clear();names.Clear();if(writer!=null){
  double mean=capturedFrames>0?sumWallMs/capturedFrames:0;
  writer.WriteLine($"SUMMARY frames={capturedFrames} meanWallMs={F(mean)} meanFps={F(mean>0?1000/mean:0)} maxWallMs={F(maxWallMs)} frames50ms={frames50} frames100ms={frames100} virginRouteGateIgnoredFrames={ignoredRouteFrames} movementGateFrames={gateFrames} lowAdvanceSideContactFrames={sideFrames}");
  writer.WriteLine("END spikes="+spikes);writer.Dispose();writer=null;Debug.Log("[Freeze65] Saved: "+path);}events.Clear();history.Clear();states.Clear();notes.Clear();}
 void OnDestroy(){if(instance==this){End();instance=null;}}
 void OnApplicationQuit(){End();}
 void OnGUI(){if(recording)GUI.Label(new Rect(12,12,500,28),"Freeze65 REC | spikes: "+spikes+" | F8 stop");}
}
}
