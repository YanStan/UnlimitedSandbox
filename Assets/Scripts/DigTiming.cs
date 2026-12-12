using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.LowLevel;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using Stopwatch = System.Diagnostics.Stopwatch;
using Process = System.Diagnostics.Process;

namespace Unlimited
{
    // Freeze70 is diagnostics only. No changes to physics, streaming, quality,
    // time stepping or the order/function pointers of existing engine systems.
    [DefaultExecutionOrder(-32000)]
    public sealed class DigTiming : MonoBehaviour
    {
        static DigTiming instance;
        static bool recording, frameOpen;
        static int mainThread, sessionSerial;
        static long frameSerial;
        public static bool Recording => recording;

        struct Event { public string name; public long start,end; }
        static readonly List<Event> events=new List<Event>(2048);
        static readonly Dictionary<string,int> states=new Dictionary<string,int>(128);
        static readonly List<string> notes=new List<string>(8);
        static bool OnMainFrame => recording && frameOpen &&
            Thread.CurrentThread.ManagedThreadId==mainThread;
        public struct Scope : IDisposable
        {
            internal string name;
            internal long start, serial;
            internal int session;
            public void Dispose()
            {
                if(name==null || !OnMainFrame || session!=sessionSerial)return;
                // Do not put a cross-frame coroutine scope into the wrong frame.
                if(serial!=frameSerial){Count("67.crossFrameScopes",1);return;}
                if(events.Count<20000)events.Add(new Event{name=name,start=start,end=Stopwatch.GetTimestamp()});
                else Count("67.scopeOverflow",1);
            }
        }
        public static Scope Measure(string name)=>OnMainFrame
            ?new Scope{name=name,start=Stopwatch.GetTimestamp(),serial=frameSerial,session=sessionSerial}:default;
        public static Scope Strike(Vector3 p,bool build,int patches,int history)=>Measure("digStrike");
        public static void Count(string name,int n)
        {
            if(!OnMainFrame)return;
            states.TryGetValue(name,out int old);states[name]=old+n;
        }
        public static void StartupState(string name,int value){if(OnMainFrame)states[name]=value;}
        public static void Note(string message){if(OnMainFrame&&notes.Count<8)notes.Add(message);}
        public static void StartupNote(string report){}

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if(instance)return;
            mainThread=Thread.CurrentThread.ManagedThreadId;
            var go=new GameObject("Unlimited Freeze Profiler 70");
            DontDestroyOnLoad(go);instance=go.AddComponent<DigTiming>();
        }

        // Managed probes inserted as siblings of the ORIGINAL PlayerLoop
        // systems. Never invoke/replace a native updateFunction ourselves.
        sealed class BeginFrame67 {}
        sealed class EndFrame67 {}
        sealed class BeforeStage67 {}
        sealed class AfterStage67 {}
        sealed class Stage
        {
            public readonly string path;
            public readonly Stage parent;
            public long begin,total,children,peak,first,last;
            public int calls,unmatched;
            public Stage(string path,Stage parent){this.path=path;this.parent=parent;}
            public void Reset(){begin=total=children=peak=first=last=0;calls=unmatched=0;}
            public void Start()
            {
                if(!recording||!frameOpen)return;
                if(begin!=0)unmatched++;
                begin=Stopwatch.GetTimestamp();
                if(first==0)first=begin;
            }
            public void Stop()
            {
                if(!recording||!frameOpen)return;
                if(begin==0){unmatched++;return;}
                long end=Stopwatch.GetTimestamp();
                long dt=Math.Max(0,end-begin);
                total+=dt;peak=Math.Max(peak,dt);last=end;calls++;
                if(parent!=null)parent.children+=dt;
                begin=0;
            }
        }
        readonly List<Stage> stages=new List<Stage>(256);
        readonly List<Stage> topStages=new List<Stage>(12);
        static bool IsProbe(Type t)=>t==typeof(BeginFrame67)||t==typeof(EndFrame67)||
            t==typeof(BeforeStage67)||t==typeof(AfterStage67);
        static PlayerLoopSystem Probe(Type type,PlayerLoopSystem.UpdateFunction action)
            =>new PlayerLoopSystem{type=type,updateDelegate=action};
        static PlayerLoopSystem Strip(PlayerLoopSystem node)
        {
            var src=node.subSystemList;
            if(src==null||src.Length==0)return node;
            var dst=new List<PlayerLoopSystem>(src.Length);
            foreach(var child in src)if(!IsProbe(child.type))dst.Add(Strip(child));
            node.subSystemList=dst.ToArray();return node;
        }
        // Verify the transformation before installing it: original order,
        // delegate, native function and loop-condition pointers all match.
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
        PlayerLoopSystem Instrument(PlayerLoopSystem node,Stage parent,bool root)
        {
            var src=node.subSystemList;
            if(src==null||src.Length==0)return node;
            var dst=new List<PlayerLoopSystem>(src.Length*3+(root?2:0));
            if(root)dst.Add(Probe(typeof(BeginFrame67),OnFrameBegin));
            for(int i=0;i<src.Length;i++)
            {
                var child=src[i];
                string name=child.type==null?"Unnamed"+i:child.type.Name;
                string full=parent==null?name:parent.path+"/"+name;
                var s=new Stage(full,parent);stages.Add(s);
                if(root)topStages.Add(s);
                dst.Add(Probe(typeof(BeforeStage67),s.Start));
                dst.Add(Instrument(child,s,false));
                dst.Add(Probe(typeof(AfterStage67),s.Stop));
            }
            if(root)dst.Add(Probe(typeof(EndFrame67),OnFrameEnd));
            node.subSystemList=dst.ToArray();return node;
        }
        bool hooksInstalled;
        void AttachHooks(StringBuilder header)
        {
            var current=Strip(PlayerLoop.GetCurrentPlayerLoop());
            if(current.subSystemList==null||current.subSystemList.Length==0)
                throw new InvalidOperationException("Empty current PlayerLoop");
            stages.Clear();topStages.Clear();
            var traced=Instrument(current,null,true);
            if(!SameTree(current,Strip(traced)))
                throw new InvalidOperationException("PlayerLoop preservation check failed");
            PlayerLoop.SetPlayerLoop(traced);hooksInstalled=true;
            header.AppendLine("PLAYERLOOP stages="+stages.Count+" top="+topStages.Count+" originalOrderVerified=1");
            foreach(var stage in stages)header.AppendLine("STAGE "+stage.path);
        }
        void DetachHooks()
        {
            if(!hooksInstalled)return;
            hooksInstalled=false;
            try
            {
                // Strip our own nodes from the CURRENT loop, not a stale
                // snapshot. Keep packages which changed their loop since F8.
                PlayerLoop.SetPlayerLoop(Strip(PlayerLoop.GetCurrentPlayerLoop()));
            }
            catch(Exception e){Debug.LogWarning("[Freeze70] Cannot remove idle probes: "+e.Message);}
            stages.Clear();topStages.Clear();
        }

        // LastValue comes from engine-profiler frame boundaries, not from our
        // stopwatch frame ID. FrameTiming can lag farther. Treat both as
        // supplementary samples; LOOP timestamps are the primary evidence.
        sealed class NativeMetric
        {
            public ProfilerRecorder recorder;
            public string name,unit,category;
            public bool core;
        }
        readonly List<NativeMetric> native=new List<NativeMetric>(96);
        static readonly string[] InternalCore={
            "Main Thread","Render Thread","PlayerLoop","GC.Collect","WaitForJobGroupID",
            "Gfx.WaitForPresentOnGfxThread","Physics.Simulate","Physics.SyncTransforms",
            "Physics.BakeMesh","Loading.ReadObject","AsyncReadManager.ReadFile","JobHandle.Complete",
            "Terrain.Flush","TerrainData.SetHoles"
        };
        static readonly string[] MemoryCore={"GC Allocated In Frame","GC Used Memory","Total Used Memory","Total Reserved Memory"};
        static readonly string[] RenderCore={"Draw Calls Count","Batches Count","Triangles Count","Vertices Count","SetPass Calls Count"};
        static readonly string[] Extra={
            "EditorLoop","EditorApplication.Internal_CallUpdateFunctions","SceneView.Repaint",
            "GameView.Repaint","GUI.Repaint","GUI.ProcessEvent","GUIUtility.ProcessEvent",
            "Profiler.CollectEditorStats","Profiler.CollectGlobalStats","Profiler.EndFrame",
            "Profiler.FlushCounters","WaitForTargetFPS","Semaphore.WaitForSignal",
            "Gfx.WaitForGfxCommandsFromMainThread","Gfx.WaitForRenderThread","Gfx.WaitForPresent",
            "Gfx.PresentFrame","Gfx.ProcessCommands","GfxDeviceClient.WaitForSignal",
            "Camera.Render","Camera.Render.SRP","RenderPipelineManager.DoRenderLoop_Internal",
            "RenderPipelineManager.DoRenderLoop","UniversalRenderPipeline.RenderSingleCamera",
            "UniversalRenderPipeline.RenderCameraStack","UniversalRenderPipeline.Render",
            "ScriptableRenderContext.Submit","ScriptableRenderContext.Cull","CullScriptable",
            "RenderLoop.Draw","RenderLoop.DrawSRPBatcher","SRPBatcher.Flush",
            "RenderGraph.Execute","RenderGraph.RecordRenderGraph","RenderGraph.Compile",
            "Terrain.Cull","Terrain.Render","Terrain.Update","Terrain.Flush",
            "Physics.FetchResults","Physics.Processing","Physics.SyncTransforms",
            "Physics.OverlapCapsule","Physics.Raycast","Physics.RaycastAll","MeshCollider.Create",
            "Loading.UpdatePreloading","Loading.IntegrateMainThread","Loading.ReadObject",
            "AwakeFromLoad","Application.IntegrateAssets","PreloadManager.Update",
            "AsyncUploadManager.Update","AsyncUploadManager.ScheduleAsyncRead","AssetBundle.LoadAsset",
            "GC.Alloc","GC.CollectIncremental","GarbageCollector.CollectIncremental",
            "SynchronizationContext.ExecuteTasks","UnitySynchronizationContext.ExecuteTasks",
            "BehaviourUpdate","ScriptRunBehaviourUpdate","BehaviourLateUpdate",
            "DelayedCallManager","CoroutinesDelayedCalls","UI.CanvasUpdate",
            "Canvas.BuildBatch","Animator.Update","Animation.Update","InputSystem.Update",
            "MapMagic","MapMagic.Update","CPU Main Thread Frame Time","CPU Render Thread Frame Time",
            "CPU Main Thread Present Wait Time","GPU Frame Time","System Used Memory"
        };
        static readonly HashSet<string> MainOnly=new HashSet<string>{
            "WaitForJobGroupID","GC.Collect","Semaphore.WaitForSignal","Gfx.WaitForPresentOnGfxThread",
            "WaitForTargetFPS","Camera.Render","RenderPipelineManager.DoRenderLoop_Internal","Physics.Simulate"
        };
        void AddNative(ProfilerCategory category,string name,bool core,bool onlyMain,StringBuilder header)
        {
            if(native.Count>=96)return;
            string label=onlyMain?"main:"+name:name;
            // A name may exist under several categories. Keep one record
            // per label, after successful construction.
            foreach(var existing in native)if(existing.name==label)return;
            ProfilerRecorder r=default;
            try
            {
                var options=ProfilerRecorderOptions.Default;
                if(onlyMain)options|=ProfilerRecorderOptions.CollectOnlyOnCurrentThread;
                r=ProfilerRecorder.StartNew(category,name,1,options);
                if(!r.Valid){r.Dispose();return;}
                var metric=new NativeMetric{recorder=r,name=label,core=core,
                    unit=r.UnitType.ToString(),category=category.ToString()};
                native.Add(metric);
                header.AppendLine("NATIVE_DEF "+label+" | category="+metric.category+" | unit="+metric.unit+
                    " | threads="+(onlyMain?"main":"all"));
            }
            catch(Exception e)
            {
                if(r.Valid)r.Dispose();
                header.AppendLine("NATIVE_ERROR "+label+" "+e.GetType().Name);
            }
        }
        void SetupNative(StringBuilder header)
        {
            var core=new HashSet<string>(InternalCore);core.UnionWith(MemoryCore);core.UnionWith(RenderCore);
            var wanted=new HashSet<string>(core);wanted.UnionWith(Extra);
            var available=new List<ProfilerRecorderHandle>();
            try
            {
                ProfilerRecorderHandle.GetAvailable(available);
                // Prioritize stable/core metrics so the cap can't evict them.
                for(int pass=0;pass<2;pass++)
                foreach(var h in available)
                {
                    try
                    {
                        var d=ProfilerRecorderHandle.GetDescription(h);
                        if(!wanted.Contains(d.Name)||core.Contains(d.Name)!=(pass==0))continue;
                        AddNative(d.Category,d.Name,pass==0,false,header);
                        if(MainOnly.Contains(d.Name))AddNative(d.Category,d.Name,false,true,header);
                    }
                    catch(Exception){/* A marker may disappear; other ones remain usable. */}
                }
            }
            catch(Exception e){header.AppendLine("NATIVE_ENUM_ERROR "+e.GetType().Name);}
            // Retain Step66 counters if enumeration was incomplete.
            foreach(var name in InternalCore)AddNative(ProfilerCategory.Internal,name,true,false,header);
            foreach(var name in MemoryCore)AddNative(ProfilerCategory.Memory,name,true,false,header);
            foreach(var name in RenderCore)AddNative(ProfilerCategory.Render,name,true,false,header);
            AddNative(ProfilerCategory.Physics,"Physics.Simulate",true,false,header);
            var actual=new HashSet<string>();
            foreach(var metric in native)actual.Add(metric.name);
            foreach(var name in wanted)if(!actual.Contains(name))header.AppendLine("NATIVE_UNAVAILABLE "+name);
            header.AppendLine("NATIVE_COUNT "+native.Count+" (raw units above; all-thread sums can exceed wall time)");
        }

        // Bounded, non-blocking producer. Only worker touches the stream after
        // startup. No Unity API or scene objects on the worker.
        sealed class AsyncLog : IDisposable
        {
            readonly BlockingCollection<string> queue=new BlockingCollection<string>(256);
            readonly Thread thread;
            readonly StreamWriter stream;
            volatile string error;
            public string Error=>error;
            public int Count=>queue.Count;
            public AsyncLog(string path,string header)
            {
                stream=new StreamWriter(new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read,65536),
                    new UTF8Encoding(false),65536);
                try
                {
                    thread=new Thread(()=>Write(header)){IsBackground=true,Name="Unlimited Freeze70 IO"};
                    thread.Start();
                }
                catch{stream.Dispose();queue.Dispose();throw;}
            }
            void Write(string header)
            {
                try
                {
                    using(stream)
                    {
                        stream.Write(header);
                        var flush=Stopwatch.StartNew();
                        while(!queue.IsCompleted)
                        {
                            if(queue.TryTake(out string line,250))stream.WriteLine(line);
                            if(flush.ElapsedMilliseconds>=1000){stream.Flush();flush.Restart();}
                        }
                        stream.Flush();
                    }
                }
                catch(Exception e){error=e.GetType().Name+": "+e.Message;}
            }
            public bool TryWrite(string line)
                =>error==null&&!queue.IsAddingCompleted&&queue.TryAdd(line);
            public bool Finish(string footer)
            {
                // Only called after recording has stopped. Bounded final wait.
                bool footerQueued=error==null&&queue.TryAdd(footer,1000);
                queue.CompleteAdding();
                return thread.Join(5000)&&footerQueued&&error==null;
            }
            public void Dispose()
            {
                if(!queue.IsAddingCompleted)queue.CompleteAdding();
                if(!thread.IsAlive)queue.Dispose();
            }
        }
        AsyncLog log;
        string path;
        Transform player;
        readonly FrameTiming[] timings=new FrameTiming[1];
        readonly StringBuilder line=new StringBuilder(16384);
        Process process;
        long frameStart,frameEnd,startCpuTicks=-1,loggerTicks;
        long frames,frames50,frames100,frames500,ignoredRouteFrames,gateFrames,sideFrames,dropped,spikes;
        long completeLoopFrames,incompleteLoopFrames;
        double sumWallMs,maxWallMs,maxGapMs,maxLoggerMs;
        int g0,g1,g2,frameNumber,heartbeatSeen,missedHeartbeats;
        int heartbeat;
        bool frameFocused,frameTimingAvailable,logSubscribed;
        float reportedUnscaledMs,reportedTimeScale;
        void OnUnityLog(string message,string stack,LogType type)
        {
            Count("67.unityLogs",1);
            if(type==LogType.Warning)Count("67.unityWarnings",1);
            else if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)Count("67.unityErrors",1);
        }
        static double Ms(long ticks)=>ticks*1000.0/Stopwatch.Frequency;
        static string F(double x)=>x.ToString("F3",CultureInfo.InvariantCulture);
        static int ByEventTime(Event a,Event b)=>a.start.CompareTo(b.start);
        long ReadProcessCpuTicks()
        {
            if(process==null)return -1;
            try{return process.TotalProcessorTime.Ticks;}
            catch{process.Dispose();process=null;return -1;}
        }
        void Begin()
        {
            try
            {
                string dir=Application.platform==RuntimePlatform.WindowsEditor||Application.platform==RuntimePlatform.WindowsPlayer
                    ?@"C:\Unlimited Sandbox":Application.persistentDataPath;
                Directory.CreateDirectory(dir);
                path=Path.Combine(dir,"UnlimitedFreeze70_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+".txt");
                var header=new StringBuilder(16384);
                header.AppendLine("Freeze70 | Unity "+Application.unityVersion+" | editor="+Application.isEditor+
                    " | OS="+SystemInfo.operatingSystem+" | "+SystemInfo.processorType+" | "+SystemInfo.graphicsDeviceName);
                header.AppendLine("SETTINGS screen="+Screen.width+"x"+Screen.height+" | graphics="+SystemInfo.graphicsDeviceType+
                    " | RAM_MB="+SystemInfo.systemMemorySize+" | VRAM_MB="+SystemInfo.graphicsMemorySize+
                    " | logicalCPU="+SystemInfo.processorCount+" | vSync="+QualitySettings.vSyncCount+
                    " | targetFPS="+Application.targetFrameRate+" | fixedDt="+Time.fixedDeltaTime+
                    " | maxDt="+Time.maximumDeltaTime);
                header.AppendLine("FRAME wallMs=start-to-next-start; loopMs=start-to-end; interFrameMs=end-to-next-start.");
                header.AppendLine("LOOP totalMs includes children; selfMs subtracts direct child totals; calls includes repeated FixedUpdate steps.");
                header.AppendLine("loggerMainMs belongs to report preparation at the beginning of THIS frame; logged explicitly; disk IO runs on a worker.");
                header.AppendLine("NATIVE LastValue and FT samples can be delayed relative to FRAME. Do not add nested stages or all-thread native totals as wall time.");
                header.AppendLine("Full frame headers; detailed LOOP/EVENT/NATIVE on >=33ms, notes or every 60th frame. No PRE duplicates.");
                header.AppendLine("Process CPU is aggregate across all process threads, not main-thread CPU. Log counters use main-thread Unity log callbacks.");
                header.AppendLine("Unity deltaTime reports engine time for the frame; it need not equal stopwatch wallMs. Partial first and last frames omitted.");
                SetupNative(header);
                try{process=Process.GetCurrentProcess();}catch{process=null;}
                var p=FindFirstObjectByType<global::PlayerController>();player=p?p.transform:null;
                events.Clear();states.Clear();notes.Clear();
                frames=frames50=frames100=frames500=ignoredRouteFrames=gateFrames=sideFrames=dropped=spikes=0;
                completeLoopFrames=incompleteLoopFrames=0;
                sumWallMs=maxWallMs=maxGapMs=maxLoggerMs=0;
                frameStart=frameEnd=loggerTicks=0;startCpuTicks=-1;
                heartbeat=heartbeatSeen=missedHeartbeats=0;
                frameOpen=false;sessionSerial++;
                frameTimingAvailable=true;
                AttachHooks(header);
                log=new AsyncLog(path,header.ToString());
                Application.logMessageReceived+=OnUnityLog;logSubscribed=true;
                recording=true;
                Debug.Log("[Freeze70] Recording: "+path);
            }
            catch(Exception e){End("start-error");Debug.LogError("[Freeze70] "+e);}
        }

        void OnFrameBegin()
        {
            if(!recording)return;
            long now=Stopwatch.GetTimestamp();
            heartbeat++;
            try
            {
                int gc0=GC.CollectionCount(0),gc1=GC.CollectionCount(1),gc2=GC.CollectionCount(2);
                long cpuNow=ReadProcessCpuTicks();
                if(frameOpen)Capture(now,cpuNow,gc0,gc1,gc2);
                g0=gc0;g1=gc1;g2=gc2;
                foreach(var s in stages)s.Reset();
                events.Clear();states.Clear();notes.Clear();
                frameStart=now;frameEnd=0;startCpuTicks=cpuNow;
                frameNumber=Time.frameCount;
                frameFocused=Application.isFocused;
                reportedUnscaledMs=Time.unscaledDeltaTime*1000f;reportedTimeScale=Time.timeScale;
                frameSerial++;frameOpen=true;
                loggerTicks=Stopwatch.GetTimestamp()-now;
            }
            catch(Exception e)
            {
                // A failed profiler sample must not abort the game's PlayerLoop.
                frameOpen=false;recording=false;
                Debug.LogWarning("[Freeze70] Capture failed: "+e);
            }
        }
        void OnFrameEnd()
        {
            if(recording&&frameOpen)frameEnd=Stopwatch.GetTimestamp();
        }
        void Update()
        {
            bool toggle=Keyboard.current!=null&&Keyboard.current.f8Key.wasPressedThisFrame;
            if(!recording&&log!=null){End("capture-error");return;}
            if(recording)
            {
                // FrameCount is captured where the old profiler ran, but
                // timestamps now span the entire loop. Verify hooks still run.
                frameNumber=Time.frameCount;
                reportedUnscaledMs=Time.unscaledDeltaTime*1000f;reportedTimeScale=Time.timeScale;
                if(frameTimingAvailable&&frameOpen)
                {
                    try{using(Measure("67.frameTimingRequest"))FrameTimingManager.CaptureFrameTimings();}
                    catch(Exception e){frameTimingAvailable=false;Note("FT capture unavailable: "+e.GetType().Name);}
                }
                if(heartbeat==heartbeatSeen)missedHeartbeats++;else missedHeartbeats=0;
                heartbeatSeen=heartbeat;
                if(missedHeartbeats>3){End("playerloop-replaced");Debug.LogWarning("[Freeze70] PlayerLoop hooks disappeared; recording stopped.");return;}
                if(log!=null&&log.Error!=null){End("write-error");return;}
            }
            if(toggle){if(recording)End("F8");else Begin();}
        }

        void Capture(long nextStart,long cpuNow,int gc0,int gc1,int gc2)
        {
            double wall=Ms(nextStart-frameStart);
            bool complete=frameEnd>=frameStart&&frameEnd<=nextStart;
            double loop=complete?Ms(frameEnd-frameStart):double.NaN;
            double gap=complete?Ms(nextStart-frameEnd):double.NaN;
            long topTicks=0,slowestSelfTicks=0;int unmatched=0;
            Stage slowestTop=null,slowestSelf=null;
            foreach(var s in topStages)
            {
                topTicks+=s.total;
                if(slowestTop==null||s.total>slowestTop.total)slowestTop=s;
            }
            foreach(var s in stages)
            {
                unmatched+=s.unmatched+(s.begin!=0?1:0);
                long self=s.total-s.children;
                if(self>slowestSelfTicks){slowestSelfTicks=self;slowestSelf=s;}
            }
            double loggerMs=Ms(loggerTicks);
            ++frames;sumWallMs+=wall;maxWallMs=Math.Max(maxWallMs,wall);maxLoggerMs=Math.Max(maxLoggerMs,loggerMs);
            if(complete){completeLoopFrames++;maxGapMs=Math.Max(maxGapMs,gap);}else incompleteLoopFrames++;
            if(wall>=50)frames50++;if(wall>=100)frames100++;if(wall>=500)frames500++;
            if(wall>=33)spikes++;
            if(states.ContainsKey("65.virginRouteGateIgnored"))ignoredRouteFrames++;
            if(states.ContainsKey("65.sideContactFrames"))sideFrames++;
            foreach(var s in states)if(s.Key.StartsWith("65.moveGate.",StringComparison.Ordinal)){gateFrames++;break;}
            bool detail=wall>=33||notes.Count>0||frames%60==0||!complete||unmatched>0;
            line.Clear();
            line.Append("FRAME ").Append(frameNumber).Append(" seq=").Append(frames)
                .Append(" wallMs=").Append(F(wall)).Append(" loopMs=").Append(F(loop))
                .Append(" interFrameMs=").Append(F(gap)).Append(" topCoveredMs=").Append(F(Ms(topTicks)))
                .Append(" loopOtherMs=").Append(F(complete?loop-Ms(topTicks):double.NaN))
                .Append(" loggerMainMs=").Append(F(loggerMs))
                .Append(" unattributedInLoopMs=").Append(F(complete?loop-Ms(topTicks)-loggerMs:double.NaN))
                .Append(" unmatched=").Append(unmatched)
                .Append(" focused=").Append(frameFocused?1:0).Append(" unityUnscaledMs=").Append(F(reportedUnscaledMs))
                .Append(" timeScale=").Append(F(reportedTimeScale));
            if(slowestTop!=null)line.Append(" slowestTop=").Append(slowestTop.path).Append(" slowestTopMs=").Append(F(Ms(slowestTop.total)));
            if(slowestSelf!=null)line.Append(" slowestSelf=").Append(slowestSelf.path).Append(" slowestSelfMs=").Append(F(Ms(slowestSelfTicks)));
            if(cpuNow>=0&&startCpuTicks>=0)line.Append(" processCpuMs=").Append(F((cpuNow-startCpuTicks)/10000.0));
            if(player)line.Append(" pos=").Append(player.position.ToString("F2"));
            line.Append(" GCdelta=").Append(gc0-g0).Append(',').Append(gc1-g1).Append(',').Append(gc2-g2);
            line.Append(" queue=").Append(log.Count).Append(" dropped=").Append(dropped);
            foreach(var m in native)if(m.core&&m.recorder.Valid&&m.recorder.Count>0)
                line.Append(" | ").Append(m.name).Append('=').Append(m.recorder.LastValue);
            foreach(var s in states)line.Append(" | ").Append(s.Key).Append('=').Append(s.Value);
            if(frameTimingAvailable)
            {
                try
                {
                    if(FrameTimingManager.GetLatestTimings(1,timings)>0)
                    {
                        var ft=timings[0];
                        line.Append("\n  FT delayed startStamp=").Append(ft.frameStartTimestamp)
                            .Append(" cpuMs=").Append(F(ft.cpuFrameTime)).Append(" gpuMs=").Append(F(ft.gpuFrameTime))
                            .Append(" mainMs=").Append(F(ft.cpuMainThreadFrameTime))
                            .Append(" presentWaitMs=").Append(F(ft.cpuMainThreadPresentWaitTime))
                            .Append(" renderThreadMs=").Append(F(ft.cpuRenderThreadFrameTime));
                    }
                }
                catch(Exception e){frameTimingAvailable=false;line.Append("\n  FT_ERROR ").Append(e.GetType().Name);}
            }
            // Include all top-level stages even on fast frames, and detail
            // expensive nested stages without copying the entire loop tree.
            foreach(var s in stages)
            {
                if(s.parent!=null&&(!detail||s.total<Stopwatch.Frequency*0.00010)&&s.unmatched==0&&s.begin==0)continue;
                line.Append("\n  LOOP ").Append(s.path).Append(" calls=").Append(s.calls)
                    .Append(" atMs=").Append(s.first!=0?F(Ms(s.first-frameStart)):"-")
                    .Append(" totalMs=").Append(F(Ms(s.total)))
                    .Append(" selfMs=").Append(F(Ms(s.total-s.children)))
                    .Append(" peakMs=").Append(F(Ms(s.peak)));
                if(s.unmatched>0||s.begin!=0)line.Append(" unmatched=").Append(s.unmatched+(s.begin!=0?1:0));
            }
            if(detail)
            {
                foreach(var m in native)
                {
                    if(m.core||!m.recorder.Valid||m.recorder.Count==0)continue;
                    long value=m.recorder.LastValue;
                    if(value!=0)line.Append("\n  NATIVE ").Append(m.name).Append(" = ").Append(value);
                }
                events.Sort(ByEventTime);
                foreach(var e in events)
                    line.Append("\n  EVENT ").Append(e.name).Append(" atMs=").Append(F(Ms(e.start-frameStart)))
                        .Append(" durationMs=").Append(F(Ms(e.end-e.start)));
            }
            // Notes must survive even on fast frames.
            foreach(var note in notes)line.Append("\n  NOTE ").Append(note);
            if(!log.TryWrite(line.ToString()))dropped++;
        }
        void End(string reason)
        {
            recording=false;frameOpen=false;
            if(logSubscribed){Application.logMessageReceived-=OnUnityLog;logSubscribed=false;}
            DetachHooks();
            foreach(var m in native)
            {
                try{var r=m.recorder;r.Dispose();}
                catch(Exception e){Debug.LogWarning("[Freeze70] Recorder disposal: "+e.Message);}
            }
            native.Clear();
            process?.Dispose();process=null;
            if(log!=null)
            {
                var pending=log;log=null;
                double mean=frames>0?sumWallMs/frames:0;
                string footer=$"SUMMARY frames={frames} meanWallMs={F(mean)} meanFps={F(mean>0?1000/mean:0)} "+
                    $"maxWallMs={F(maxWallMs)} frames50ms={frames50} frames100ms={frames100} frames500ms={frames500} "+
                    $"completeLoopFrames={completeLoopFrames} incompleteLoopFrames={incompleteLoopFrames} "+
                    $"maxInterFrameMs={F(maxGapMs)} maxLoggerMainMs={F(maxLoggerMs)} droppedFrames={dropped} "+
                    $"virginRouteGateIgnoredFrames={ignoredRouteFrames} movementGateFrames={gateFrames} lowAdvanceSideContactFrames={sideFrames}\n"+
                    $"END spikes={spikes} reason={reason}";
                bool saved=false;
                try{saved=pending.Finish(footer);}
                catch(Exception e){Debug.LogWarning("[Freeze70] Finish error: "+e.Message);}
                finally{pending.Dispose();}
                if(saved)Debug.Log("[Freeze70] Saved: "+path);
                else Debug.LogWarning("[Freeze70] Log may be incomplete: "+path+" | "+(pending.Error??"writer still draining or footer not queued"));
            }
            events.Clear();states.Clear();notes.Clear();
        }
        void OnDestroy(){if(instance==this){End("destroy");instance=null;}}
        void OnApplicationQuit(){End("quit");}
        void Awake(){useGUILayout=false;}
        void OnGUI()
        {
            // This status label is visual only; don't format it for input
            // events. Measuring the profiler should not worsen IMGUI stalls.
            if(recording && UnityEngine.Event.current!=null && UnityEngine.Event.current.type==EventType.Repaint)GUI.Label(new Rect(12,12,660,28),"Freeze70 REC | frames: "+frames+" | spikes: "+spikes+" | dropped: "+dropped+" | F8 stop");
        }
    }
}
