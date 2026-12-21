using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Profiling;
using Unlimited.Vegetation;
using Unlimited.HybridWorld;
namespace Unlimited {
[DefaultExecutionOrder(-10000)]
public sealed class RuntimePerformance : MonoBehaviour {
    static double densityMs; static int densityCalls;
    static bool densityCapture95;
    bool collecting95;

    // With domain reload disabled, never carry an old profiling session
    // into a new Play run.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetCapture95(){densityCapture95=false;densityMs=0;densityCalls=0;}
    internal struct DensityScope : IDisposable {
        readonly long start;
        internal DensityScope(long ticks){start=ticks;}
        public void Dispose(){if(start==0)return;densityMs+=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency; densityCalls++;}
    }
    internal static DensityScope MeasureDensity()=>densityCapture95?new DensityScope(System.Diagnostics.Stopwatch.GetTimestamp()):default;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install(){if(FindFirstObjectByType<RuntimePerformance>())return; var go=new GameObject("Unlimited Runtime Profiler"); DontDestroyOnLoad(go);go.AddComponent<RuntimePerformance>();}
    static readonly string[] names={"Main Thread","Render Thread","Draw Calls Count","Batches Count","SetPass Calls Count","Triangles Count","Vertices Count","GC Allocated In Frame","Total Used Memory","GC Used Memory","Physics.Simulate"};
    static readonly ProfilerCategory[] cats={ProfilerCategory.Internal,ProfilerCategory.Internal,ProfilerCategory.Render,ProfilerCategory.Render,ProfilerCategory.Render,ProfilerCategory.Render,ProfilerCategory.Render,ProfilerCategory.Memory,ProfilerCategory.Memory,ProfilerCategory.Memory,ProfilerCategory.Physics};
    readonly ProfilerRecorder[] rec=new ProfilerRecorder[names.Length];
    readonly double[] sums=new double[names.Length]; readonly int[] counts=new int[names.Length];
    readonly float[] frames=new float[8192]; readonly FrameTiming[] timings=new FrameTiming[1]; readonly int[] lod=new int[6];
    public static bool IsOpen { get; private set; }
    CursorLockMode oldLock; bool oldCursor;
    void SetVisible(bool value){ if(value==visible)return; visible=value; IsOpen=value; if(value){oldLock=Cursor.lockState;oldCursor=Cursor.visible;Cursor.lockState=CursorLockMode.None;Cursor.visible=true;}else{if(!benchmarking){RestoreRender();hideTerrain=false;hideDensity=false;hideTrees=false;HideFarForest=false;if(hideShadows){QualitySettings.shadows=previousShadows;hideShadows=false;}}Cursor.lockState=oldLock;Cursor.visible=oldCursor;} }
    int n; double sum,gpu; int gpuN; float elapsed; bool visible, recording; string report="Collecting...", path=""; StreamWriter writer; Vector2 scroll;
    // RuntimePerformance is a developer tool, not a permanent recorder.
    // F4, F7 and Start export retain their old functionality. Freeze70
    // has its own recording pipeline; startup diagnostics still collect.
    void ResetWindow95(){
        n=0;sum=0;elapsed=0;gpu=0;gpuN=0;densityMs=0;densityCalls=0;
        Array.Clear(sums,0,sums.Length);Array.Clear(counts,0,counts.Length);
    }
    void StartCollection95(){
        if(collecting95)return;
        ResetWindow95();report="Collecting...";
        for(int i=0;i<rec.Length;i++)try{rec[i]=ProfilerRecorder.StartNew(cats[i],names[i],1);}catch(Exception){rec[i]=default;}
        collecting95=true;densityCapture95=true;
    }
    void StopCollection95(){
        if(!collecting95)return;
        densityCapture95=false;
        for(int i=0;i<rec.Length;i++){if(rec[i].Valid)rec[i].Dispose();rec[i]=default;}
        collecting95=false;ResetWindow95();
    }
    static readonly List<Vector3> gaps=new List<Vector3>();
    internal static void MarkGap(Vector3 a,Vector3 b){if(gaps.Count<2000)gaps.Add(a);}
    bool hideTerrain,hideDensity,hideTrees,hideShadows;
    readonly Dictionary<Renderer,bool> hidden=new Dictionary<Renderer,bool>();
    readonly Dictionary<Terrain,bool> terrainHidden=new Dictionary<Terrain,bool>();
    ShadowQuality previousShadows;
    internal static bool HideFarForest {get;private set;}
    void ScanSeams(){try{gaps.Clear();HybridDensityPatchProbe.InspectSeams(new StringBuilder());}catch(Exception e){Debug.LogException(e);}}
    void RestoreRender(){foreach(var kv in hidden)if(kv.Key)kv.Key.forceRenderingOff=kv.Value;hidden.Clear();foreach(var kv in terrainHidden)if(kv.Key)kv.Key.drawHeightmap=kv.Value;terrainHidden.Clear();}
    readonly List<Renderer> hideRenderers95=new List<Renderer>();
    void LateUpdate(){
        using var startupPhase72=Unlimited.WorldStartupGate.Loading?Unlimited.StartupDiagnostics.Measure("RuntimePerformance.LateUpdate",false):default;
        // No renderer enumeration/temporary list in normal gameplay.
        if(!hideTerrain&&!hideDensity&&!hideTrees)return;
        if(hideTerrain)foreach(var t in Terrain.activeTerrains)if(t){if(!terrainHidden.ContainsKey(t))terrainHidden.Add(t,t.drawHeightmap);t.drawHeightmap=false;}
        hideRenderers95.Clear();
        if(hideDensity)HybridDensityPatchProbe.DensityRenderers(hideRenderers95);
        if(hideTrees)foreach(var t in TreeDistanceLod.Active)if(t)hideRenderers95.AddRange(t.GetComponentsInChildren<Renderer>());
        foreach(var r in hideRenderers95)if(r){if(!hidden.ContainsKey(r))hidden.Add(r,r.forceRenderingOff);r.forceRenderingOff=true;}
        hideRenderers95.Clear();
    }
    bool benchmarking;
    string benchmarkStatus="";
    void StartBenchmark(){if(!benchmarking)StartCoroutine(Benchmark());}
    void ApplyTest(int mode){RestoreRender();hideTerrain=mode==1;hideDensity=mode==2;hideTrees=mode==3;HideFarForest=hideTrees;hideShadows=mode==4;QualitySettings.shadows=hideShadows?ShadowQuality.Disable:previousShadows;}
    System.Collections.IEnumerator Benchmark(){
        benchmarking=true; SetVisible(false); gaps.Clear();
        if(hideShadows)QualitySettings.shadows=previousShadows;
        previousShadows=QualitySettings.shadows;
        var cam=Camera.main; var startPos=cam?cam.transform.position:Vector3.zero; var startRot=cam?cam.transform.rotation:Quaternion.identity;
        var log=new StringBuilder();log.AppendLine("Platform="+Application.platform+" GPU="+SystemInfo.graphicsDeviceName+" quality="+QualitySettings.names[QualitySettings.GetQualityLevel()]+" resolution="+Screen.width+"x"+Screen.height);
        int[] modes={0,1,0,2,0,3,0,4,0};string[] labels={"baseline","terrain off","density off","trees off","shadows off"};
        try {
            foreach(int mode in modes){
                ApplyTest(mode);benchmarkStatus="Benchmark: "+labels[mode]+" — keep camera still";
                yield return new WaitForSecondsRealtime(3);
                double total=0,draws=0,tris=0;int frames=0,drawN=0,triN=0;float began=Time.realtimeSinceStartup;
                int patches=HybridDensityPatchProbe.ActivePatchCount,tiles=Terrain.activeTerrains.Length;
                while(Time.realtimeSinceStartup-began<6 || frames<12){
                    yield return null;total+=Time.unscaledDeltaTime;frames++;
                    if(rec[2].Valid&&rec[2].Count>0){draws+=rec[2].LastValue;drawN++;}if(rec[5].Valid&&rec[5].Count>0){tris+=rec[5].LastValue;triN++;}
                }
                log.AppendLine($"{labels[mode]} FPS={frames/Math.Max(.001,total):F2} ms={1000*total/frames:F2} frames={frames} draws={(drawN>0?(draws/drawN).ToString("F1"):"N/A")} triangles={(triN>0?(tris/triN).ToString("F1"):"N/A")} patches={patches}->{HybridDensityPatchProbe.ActivePatchCount} tiles={tiles}->{Terrain.activeTerrains.Length} cameraDrift={(cam?Vector3.Distance(startPos,cam.transform.position):-1):F3} angle={(cam?Quaternion.Angle(startRot,cam.transform.rotation):-1):F3}");
            }
        } finally {ApplyTest(0);benchmarking=false;benchmarkStatus="Benchmark finished";try{File.WriteAllText(Path.Combine(LogDirectory(),"UnlimitedAB_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".txt"),log.ToString());}catch(Exception e){Debug.LogException(e);benchmarkStatus=e.Message;}}
    }
    void Update(){if(!benchmarking&&Keyboard.current!=null&&Keyboard.current.f4Key.wasPressedThisFrame)SetVisible(!visible);if(Keyboard.current!=null&&Keyboard.current.f8Key.wasPressedThisFrame)ScanSeams();if(visible&&Keyboard.current!=null&&Keyboard.current.f7Key.wasPressedThisFrame)StartBenchmark();
        if(visible){Cursor.lockState=CursorLockMode.None;Cursor.visible=true;}
        // Only sample GPU/CPU and format reports while the profiler is
        // requested, a benchmark/export runs, or the world is starting.
        bool requested95=visible||recording||benchmarking||Unlimited.WorldStartupGate.Loading;
        if(DigTiming.Recording){
            DigTiming.StartupState("95.runtimeProfilerActive",requested95?1:0);
            DigTiming.StartupState("95.runtimeProfilerExport",recording?1:0);
        }
        if(!requested95){
            StopCollection95();
            // Preserve frame timing availability in Freeze70 even when
            // the separate RuntimePerformance window/export is off.
            if(DigTiming.Recording)FrameTimingManager.CaptureFrameTimings();
            return;
        }
        StartCollection95();
        float dt=Time.unscaledDeltaTime; elapsed+=dt; if(n<frames.Length){frames[n++]=dt*1000;sum+=dt*1000;}
        for(int i=0;i<rec.Length;i++)if(rec[i].Valid&&rec[i].Count>0){sums[i]+=rec[i].LastValue;counts[i]++;}
        FrameTimingManager.CaptureFrameTimings(); if(FrameTimingManager.GetLatestTimings(1,timings)>0&&timings[0].gpuFrameTime>0){gpu+=timings[0].gpuFrameTime;gpuN++;}
        if(elapsed<2||n==0)return;
        Array.Sort(frames,0,n); int tail=Math.Max(1,(int)Math.Ceiling(n*.01));double worst=0;for(int i=n-tail;i<n;i++)worst+=frames[i];
        var b=new StringBuilder();b.AppendLine($"FPS {1000*n/Math.Max(.001,sum):F1} | 1% low {1000*tail/Math.Max(.001,worst):F1} | frame {sum/n:F2} ms | max {frames[n-1]:F2} ms");
        b.AppendLine("GPU ms: "+(gpuN>0?(gpu/gpuN).ToString("F2"):"N/A"));
        for(int i=0;i<rec.Length;i++){double div=i==0||i==1||i==10?1e6:i==8||i==9?1048576:1;b.AppendLine(names[i]+": "+(counts[i]>0?(sums[i]/counts[i]/div).ToString("F2"):"N/A")+(i==0||i==1||i==10?" ms":i==8||i==9?" MiB":""));sums[i]=0;counts[i]=0;}
        Array.Clear(lod,0,lod.Length);foreach(var t in TreeDistanceLod.Active)if(t)lod[Mathf.Clamp(t.CurrentLod,0,5)]++;
        b.AppendLine($"Terrain tiles: {Terrain.activeTerrains.Length} | Density patches: {HybridDensityPatchProbe.ActivePatchCount} | modified tiles: {HybridDensityPatchProbe.ActiveTileCount}");
        b.AppendLine($"Density mesh CPU: {densityMs/n:F3} ms/frame | {densityCalls} builds / window"); densityMs=0;densityCalls=0;
        b.AppendLine($"Trees LOD0/1/2/3/impostor/culled: {string.Join("/",lod)}");
        b.AppendLine($"Test: terrainOff={hideTerrain} densityOff={hideDensity} treesOff={hideTrees} shadowsOff={hideShadows}"); b.AppendLine(ForestMetrics.Report(n)); report=b.ToString(); DigTiming.StartupNote(report);
        if(recording&&writer!=null)try{writer.WriteLine(DateTime.UtcNow.ToString("O")+"\n"+report);writer.Flush();}catch(Exception e){StopRecording();path=e.Message;}
        n=0;sum=0;elapsed=0;gpu=0;gpuN=0;
    }
    static string LogDirectory()
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        return Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
#else
        return Application.persistentDataPath;
#endif
    }
    void ToggleRecording(){if(recording){StopRecording();return;}try{path=Path.Combine(LogDirectory(),"UnlimitedProfile_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".txt");writer=new StreamWriter(path);writer.WriteLine(SystemInfo.deviceModel+" | "+SystemInfo.graphicsDeviceName+" | "+Screen.width+"x"+Screen.height);recording=true;writer.Flush();Debug.Log("[RuntimeProfiler] "+path);}catch(Exception e){path=e.Message;StopRecording();}}
    void StopRecording(){recording=false;writer?.Dispose();writer=null;}
    void OnGUI(){if(benchmarking){GUI.Box(new Rect(10,10,Mathf.Min(650,Screen.width-20),45),benchmarkStatus);return;} if(gaps.Count>0 && Camera.main){foreach(var q in gaps){var v=Camera.main.WorldToScreenPoint(q);if(v.z>0){var old=GUI.color;GUI.color=Color.red;GUI.DrawTexture(new Rect(v.x-3,Screen.height-v.y-3,6,6),Texture2D.whiteTexture);GUI.color=old;}}}if(!visible)return;
        GUILayout.BeginArea(new Rect(8,55,Mathf.Min(650,Screen.width-16),Mathf.Max(100,Screen.height-65)),GUI.skin.box);
        GUILayout.BeginHorizontal();if(GUILayout.Button(recording?"Stop export":"Start export"))ToggleRecording();if(GUILayout.Button("Close"))SetVisible(false);GUILayout.EndHorizontal();
        GUILayout.Label("Log: "+(string.IsNullOrEmpty(path)?"Not exporting":path)); if(GUILayout.Button("Copy path")) GUIUtility.systemCopyBuffer=path; if(!Application.isMobilePlatform && GUILayout.Button("Open log folder")) Application.OpenURL(new Uri(LogDirectory()+Path.DirectorySeparatorChar).AbsoluteUri);
        if(GUILayout.Button("Automatic benchmark (F7)"))StartBenchmark();if(GUILayout.Button("Scan seams (F8)"))ScanSeams();if(GUILayout.Button("Clear seam markers"))gaps.Clear();
        bool a=GUILayout.Toggle(hideTerrain,"Hide Terrain (test only)"),b=GUILayout.Toggle(hideDensity,"Hide Density"),c=GUILayout.Toggle(hideTrees,"Hide trees"),d=GUILayout.Toggle(hideShadows,"Disable shadows");
        if(a!=hideTerrain||b!=hideDensity||c!=hideTrees){RestoreRender();hideTerrain=a;hideDensity=b;hideTrees=c;HideFarForest=c;}
        if(d!=hideShadows){if(d){previousShadows=QualitySettings.shadows;QualitySettings.shadows=ShadowQuality.Disable;}else QualitySettings.shadows=previousShadows;hideShadows=d;}
        scroll=GUILayout.BeginScrollView(scroll);GUILayout.Label(report);GUILayout.EndScrollView();GUILayout.EndArea();}
    void OnApplicationPause(bool pause){if(pause&&writer!=null)writer.Flush();}
    void OnDestroy(){RestoreRender();HideFarForest=false;if(hideShadows)QualitySettings.shadows=previousShadows;if(visible)SetVisible(false);StopRecording();StopCollection95();}
}
}
