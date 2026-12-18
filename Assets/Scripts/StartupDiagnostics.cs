using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine.LowLevel;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Profiling;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Unlimited
{
    // Temporary diagnostics. No quality, streaming, persistence or gate policy changes.
    // Worker heartbeat performs only managed file I/O; all Unity APIs stay on the main thread.
    internal static class StartupDiagnostics
    {
        const string Prefix = "[StartupDiag] ";
        static readonly object Sync = new object();
        static string file, stage = "initializing", state = "not sampled", lastCompleted = "none";
        static long start, lastMain;
        static Timer timer;
        static bool running, finished, initialized;
        static int errors;
        static float nextSnapshot;
        static string oldReason;
        static string Stamp(long now) => ((now-start)/(double)Stopwatch.Frequency).ToString("F3",System.Globalization.CultureInfo.InvariantCulture);
        static void AppendLocked(string line)
        {
            try { if(file!=null) File.AppendAllText(file,Stamp(Stopwatch.GetTimestamp())+"s "+line+"\n",Encoding.UTF8); } catch {}
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            StartupLoopTrace.RemoveNow();
            Stop(false);
            lock(Sync){initialized=false;finished=false;file=null;errors=0;stage="initializing";state="not sampled";lastCompleted="none";oldReason=null;nextSnapshot=0;}
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap() => Ensure();
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void InstallStartupLoop()
        {
            Ensure();
            if(running)StartupLoopTrace.Install();
        }
        static void Ensure()
        {
            lock(Sync)
            {
                if(initialized)return;
                initialized=true;start=lastMain=Stopwatch.GetTimestamp();
                try
                {
                    string folder = Application.isEditor
                        ? Path.GetFullPath(Path.Combine(Application.dataPath,".."))
                        : Application.persistentDataPath;
                    Directory.CreateDirectory(folder);
                    file=Path.Combine(folder,"Unlimited_Startup_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+".txt");
                    running=true;
                    AppendLocked("START platform="+Application.platform+" app="+Application.identifier+" unity="+Application.unityVersion+
                        " RAM_MB="+SystemInfo.systemMemorySize+" graphics="+SystemInfo.graphicsDeviceType+
                        " graphicsRAM_MB="+SystemInfo.graphicsMemorySize+" cpuCount="+SystemInfo.processorCount+
                        " path="+file);
                    timer=new Timer(Heartbeat,null,2000,2000);
                }
                catch(Exception e){running=false;Debug.LogWarning(Prefix+"Cannot initialize file diagnostics: "+e.Message);}
            }
            Application.logMessageReceivedThreaded -= OnLog;
            Application.logMessageReceivedThreaded += OnLog;
            Application.quitting -= Quit;
            Application.quitting += Quit;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged -= EditorPlayChanged;
            UnityEditor.EditorApplication.playModeStateChanged += EditorPlayChanged;
#endif
            Debug.Log(Prefix+"START app="+Application.identifier+" file="+file);
        }
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct MemoryStatus73
        {
            public uint length,load;
            public ulong totalPhys,availPhys,totalPageFile,availPageFile,totalVirtual,availVirtual,availExtendedVirtual;
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        static extern bool GlobalMemoryStatusEx(ref MemoryStatus73 value);
        static string Memory73()
        {
            try
            {
                var status=new MemoryStatus73{length=(uint)System.Runtime.InteropServices.Marshal.SizeOf<MemoryStatus73>()};
                if(!GlobalMemoryStatusEx(ref status))return "winMem=unavailable";
                return "winMemLoadPct="+status.load+" winAvailPhysMB="+status.availPhys/1048576UL+
                    " winAvailCommitMB="+status.availPageFile/1048576UL+" winCommitLimitMB="+status.totalPageFile/1048576UL;
            }
            catch(Exception){return "winMem=unavailable";}
        }
#else
        static string Memory73()=>string.Empty;
#endif
        static void Heartbeat(object unused)
        {
            string memory=Memory73();
            lock(Sync)
            {
                if(!running)return;
                long now=Stopwatch.GetTimestamp();
                AppendLocked("HEARTBEAT mainAgeMs="+((now-lastMain)*1000L/Stopwatch.Frequency)+" active="+stage+" lastCompleted="+lastCompleted+" "+state+" "+StartupLoopTrace.Heartbeat(now)+" "+memory);
            }
        }
        // Slow phase records only; do not change the managed scope or its clock.
        internal static void LogLoop(string message)
        {
            lock(Sync){if(!running)return;AppendLocked(message);}
        }
        static void OnLog(string message,string stack,LogType type)
        {
            if(type!=LogType.Error && type!=LogType.Exception && type!=LogType.Assert && type!=LogType.Warning)return;
            if(message!=null && message.StartsWith(Prefix,StringComparison.Ordinal))return;
            lock(Sync)
            {
                if(!running || errors>=200)return;
                errors++;
                AppendLocked("UNITY "+type+" "+message+" "+stack);
                if(errors==200)AppendLocked("Unity message limit reached (200); heartbeat continues.");
            }
        }
        internal static void Mark(string text)
        {
            Ensure();
            lock(Sync)
            {
                if(!running)return;
                lastMain=Stopwatch.GetTimestamp();AppendLocked(text);
            }
            Debug.Log(Prefix+text);
        }
        internal static float ElapsedSeconds75 => initialized ?
            (float)((Stopwatch.GetTimestamp()-start)/(double)Stopwatch.Frequency) : 0f;
        // One-shot notes after WORLD READY; do not restart the heartbeat or PlayerLoop trace.
        internal static void PostStartupNote75(string message)
        {
            lock(Sync){if(initialized && file!=null)AppendLocked("STEP75 POST "+message);}
        }
        internal struct Scope : IDisposable
        {
            internal string name, previous;
            internal long started;
            internal bool verbose;
            public void Dispose()
            {
                if(name==null)return;
                long now=Stopwatch.GetTimestamp();
                double ms=(now-started)*1000.0/Stopwatch.Frequency;
                lock(Sync)
                {
                    if(!running)return;
                    stage=previous;lastCompleted=name;lastMain=now;
                    if(verbose || ms>=100)AppendLocked("END "+name+" ms="+ms.ToString("F1",System.Globalization.CultureInfo.InvariantCulture));
                }
                if(verbose || ms>=100)Debug.Log(Prefix+"END "+name+" ms="+ms.ToString("F1",System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        internal static Scope Measure(string name,bool verbose=true)
        {
            Ensure();
            lock(Sync)
            {
                if(!running || finished)return default;
                var scope=new Scope{name=name,previous=stage,started=Stopwatch.GetTimestamp(),verbose=verbose};
                stage=name;lastMain=scope.started;
                if(verbose)AppendLocked("BEGIN "+name);
                return scope;
            }
        }
        // Called only from existing startup checks, throttled to one terrain snapshot per 2 seconds.
        internal static void Snapshot(Vector3 p)
        {
            Ensure();
            if(!running || Time.realtimeSinceStartup<nextSnapshot)return;
            nextSnapshot=Time.realtimeSinceStartup+2f;
            try
            {
                var tiles=Terrain.activeTerrains;
                var b=new StringBuilder();
                b.Append("SNAPSHOT frame=").Append(Time.frameCount).Append(" player=").Append(p.ToString("F2"))
                 .Append(" tiles=").Append(tiles.Length).Append(" unityAllocMB=").Append(Profiler.GetTotalAllocatedMemoryLong()/1048576)
                 .Append(" unityReservedMB=").Append(Profiler.GetTotalReservedMemoryLong()/1048576)
                 .Append(" managedMB=").Append(GC.GetTotalMemory(false)/1048576)
                 .Append(" texturePending=").Append(Texture.streamingTexturePendingLoadCount)
                 .Append(" textureLoading=").Append(Texture.streamingTextureLoadingCount);
                int blockers=0, nearby=0, distant=0;
                foreach(var t in tiles)
                {
                    if(!t || !t.isActiveAndEnabled)continue;
                    var d=t.terrainData;
                    if(!d){b.Append("\n TILE ").Append(t.name).Append(" missingTerrainData=true");continue;}
                    var o=t.GetPosition();var s=d.size;
                    float dx=Mathf.Max(0f,Mathf.Max(o.x-p.x,p.x-o.x-s.x)),dz=Mathf.Max(0f,Mathf.Max(o.z-p.z,p.z-o.z-s.z));
                    float distance=Mathf.Sqrt(dx*dx+dz*dz);
                    if(distance>200f){distant++;continue;}
                    nearby++;
                    bool contains=p.x>=o.x && p.x<=o.x+s.x && p.z>=o.z && p.z<=o.z+s.z;
                    bool blocked=t.drawHeightmap && Mathf.Approximately(s.x,1024f)&&Mathf.Approximately(s.z,1024f)&&d.heightmapResolution<1025;
                    if(blocked)blockers++;
                    var c=t.GetComponent<TerrainCollider>();
                    b.Append("\n TILE name=").Append(t.name).Append(" origin=").Append(o.ToString("F1"))
                     .Append(" size=").Append(s.ToString("F1")).Append(" distance=").Append(distance.ToString("F1"))
                     .Append(" underPlayer=").Append(contains).Append(" draw=").Append(t.drawHeightmap)
                     .Append(" height=").Append(d.heightmapResolution).Append(" holes=").Append(d.holesResolution)
                     .Append(" alpha=").Append(d.alphamapResolution)
                     .Append(" colliderOK=").Append(c && c.enabled && c.terrainData==d)
                     .Append(" blocks1025Gate=").Append(blocked);
                }
                b.Append("\n SUMMARY nearby=").Append(nearby).Append(" distant=").Append(distant).Append(" blockers1025=").Append(blockers);
                foreach(var cave in UnityEngine.Object.FindObjectsByType<Unlimited.Caves.UndergroundCaveWorld>(FindObjectsSortMode.None))
                    if(cave)b.Append("\n CAVE ").Append(cave.StreamingStatus).Append(" active=").Append(cave.ActiveModules).Append(" pending=").Append(cave.PendingModules);
                b.Append("\n DENSITY ").Append(Unlimited.HybridWorld.HybridDensityPatchProbe.StartupDiagnosticState());
                string message=b.ToString();
                lock(Sync)
                {
                    state="frame="+Time.frameCount+" nearby="+nearby+" blockers1025="+blockers;
                    lastMain=Stopwatch.GetTimestamp();AppendLocked(message);
                }
                // Repeat each line in logcat; the file is authoritative if logcat has wrapped.
                foreach(string line in message.Split('\n'))Debug.Log(Prefix+line);
            }
            catch(Exception e){Mark("Snapshot error: "+e.Message);}
        }
        internal static void Reason(string reason,string detail)
        {
            if(!running)return;
            string value=reason+(string.IsNullOrEmpty(detail)?"":" | "+detail);
            lock(Sync)
            {
                if(value==oldReason)return;
                oldReason=value;AppendLocked("GATE "+value);
            }
            Debug.Log(Prefix+"GATE "+value);
        }
        internal static void Complete(){if(!running)return;Mark("WORLD READY");Stop(true);}
        internal static void Quit(){Stop(true);StartupLoopTrace.RemoveNow();}
#if UNITY_EDITOR
        static void EditorPlayChanged(UnityEditor.PlayModeStateChange change)
        {
            if(change==UnityEditor.PlayModeStateChange.ExitingPlayMode){Stop(true);StartupLoopTrace.RemoveNow();}
        }
#endif
        static void Stop(bool end)
        {
            StartupLoopTrace.RequestStop();
            lock(Sync)
            {
                if(running&&end)AppendLocked("STOP");
                running=false;finished=true;timer?.Dispose();timer=null;
            }
            Application.logMessageReceivedThreaded -= OnLog;
            Application.quitting -= Quit;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged -= EditorPlayChanged;
#endif
        }
    }

    // Step 72. Add timing siblings to the live PlayerLoop, never wrap or invoke
    // native delegates ourselves. Hooks have no Unity calls or allocations on
    // the normal hot path. Heartbeat sees progress even while Unity is stuck.
    internal static class StartupLoopTrace
    {
        sealed class Before72 {}
        sealed class After72 {}
        sealed class Begin72 {}
        sealed class End72 {}
        static volatile bool installed, stopRequested;
        static string active="No trace", completed="none";
        static long lastProgress, loopFrame;
        static int count;
        static PlayerLoopSystem Probe(Type type,PlayerLoopSystem.UpdateFunction callback)
            =>new PlayerLoopSystem{type=type,updateDelegate=callback};
        static bool IsProbe(Type type)=>type==typeof(Before72)||type==typeof(After72)||
            type==typeof(Begin72)||type==typeof(End72);
        static PlayerLoopSystem Strip(PlayerLoopSystem node)
        {
            var src=node.subSystemList;
            if(src==null||src.Length==0)return node;
            var dst=new List<PlayerLoopSystem>(src.Length);
            foreach(var child in src)if(!IsProbe(child.type))dst.Add(Strip(child));
            node.subSystemList=dst.ToArray();return node;
        }
        static bool SameTree(PlayerLoopSystem a,PlayerLoopSystem b)
        {
            if(a.type!=b.type||a.updateFunction!=b.updateFunction||
               a.loopConditionFunction!=b.loopConditionFunction||a.updateDelegate!=b.updateDelegate)return false;
            var aa=a.subSystemList;var bb=b.subSystemList;
            int na=aa==null?0:aa.Length,nb=bb==null?0:bb.Length;
            if(na!=nb)return false;
            for(int i=0;i<na;i++)if(!SameTree(aa[i],bb[i]))return false;
            return true;
        }
        static void Progress(string phase,long now)
        {
            Volatile.Write(ref active,phase);
            Interlocked.Exchange(ref lastProgress,now);
        }
        sealed class Phase
        {
            internal readonly string path;
            readonly string parent;
            long began;
            internal Phase(string path,string parent){this.path=path;this.parent=parent;}
            internal void Start()
            {
                if(!installed||stopRequested)return;
                began=Stopwatch.GetTimestamp();
                Progress(path,began);
            }
            internal void Stop()
            {
                if(!installed||stopRequested||began==0)return;
                long now=Stopwatch.GetTimestamp();
                double ms=(now-began)*1000.0/Stopwatch.Frequency;
                began=0;
                Volatile.Write(ref completed,path);
                Progress(parent,now);
                if(ms>=250.0)
                    StartupDiagnostics.LogLoop("LOOP SLOW frame="+Interlocked.Read(ref loopFrame)+" phase="+path+
                        " ms="+ms.ToString("F1",System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        static void BeginFrame()
        {
            if(!installed||stopRequested)return;
            long now=Stopwatch.GetTimestamp();
            long previous=Interlocked.Read(ref lastProgress);
            if(Volatile.Read(ref active)=="BetweenPlayerLoops" && previous!=0)
            {
                double gap=(now-previous)*1000.0/Stopwatch.Frequency;
                if(gap>=250.0)StartupDiagnostics.LogLoop("LOOP BETWEEN frame="+Interlocked.Read(ref loopFrame)+" ms="+gap.ToString("F1",System.Globalization.CultureInfo.InvariantCulture));
            }
            Interlocked.Increment(ref loopFrame);
            Progress("PlayerLoop.Begin",now);
        }
        static void EndFrame()
        {
            if(!installed)return;
            if(stopRequested){RemoveNow();return;}
            Progress("BetweenPlayerLoops",Stopwatch.GetTimestamp());
        }
        static PlayerLoopSystem Instrument(PlayerLoopSystem node,string parent,bool root)
        {
            var src=node.subSystemList;
            if(src==null||src.Length==0)return node;
            var dst=new List<PlayerLoopSystem>(src.Length*3+(root?2:0));
            if(root)dst.Add(Probe(typeof(Begin72),BeginFrame));
            for(int i=0;i<src.Length;i++)
            {
                var child=src[i];
                string name=child.type==null?"Unnamed"+i:child.type.Name;
                string full=root?name:parent+"/"+name;
                var phase=new Phase(full,parent);count++;
                dst.Add(Probe(typeof(Before72),phase.Start));
                dst.Add(Instrument(child,full,false));
                dst.Add(Probe(typeof(After72),phase.Stop));
            }
            if(root)dst.Add(Probe(typeof(End72),EndFrame));
            node.subSystemList=dst.ToArray();return node;
        }
        internal static void Install()
        {
            try
            {
                RemoveNow();
                var current=Strip(PlayerLoop.GetCurrentPlayerLoop());
                if(current.subSystemList==null||current.subSystemList.Length==0)
                    throw new InvalidOperationException("Empty current PlayerLoop");
                count=0;
                var traced=Instrument(current,"PlayerLoop",true);
                if(!SameTree(current,Strip(traced)))
                    throw new InvalidOperationException("Original PlayerLoop preservation failed");
                stopRequested=false;
                Interlocked.Exchange(ref loopFrame,0);
                Volatile.Write(ref completed,"none");
                Progress("AwaitingFirstPlayerLoop",Stopwatch.GetTimestamp());
                PlayerLoop.SetPlayerLoop(traced);
                installed=true;
                StartupDiagnostics.LogLoop("STEP72 PLAYERLOOP installed phases="+count+" originalOrderVerified=1");
            }
            catch(Exception e){StartupDiagnostics.LogLoop("STEP72 PLAYERLOOP install failed: "+e);}
        }
        internal static string Heartbeat(long now)
        {
            long progress=Interlocked.Read(ref lastProgress);
            long age=progress==0?-1:Math.Max(0,(now-progress)*1000L/Stopwatch.Frequency);
            return "loopTrace="+(installed?"on":"off")+" loopFrame="+Interlocked.Read(ref loopFrame)+
                " loopAgeMs="+age+" loopActive="+Volatile.Read(ref active)+" loopLast="+Volatile.Read(ref completed);
        }
        internal static void RequestStop(){stopRequested=true;}
        internal static void RemoveNow()
        {
            if(!installed)return;
            stopRequested=true;
            try
            {
                // Do not restore an old snapshot: another package may have
                // modified PlayerLoop since installation.
                PlayerLoop.SetPlayerLoop(Strip(PlayerLoop.GetCurrentPlayerLoop()));
                installed=false;
            }
            catch(Exception e)
            {
                // Leave callbacks inert if cleanup fails.
                installed=false;
                StartupDiagnostics.LogLoop("STEP72 PLAYERLOOP removal failed: "+e.Message);
            }
        }
    }
}
