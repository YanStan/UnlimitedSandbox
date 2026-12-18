using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Unlimited.Editor
{
    // Editor-only measurements; never changes import, compilation or build settings.
    [InitializeOnLoad]
    internal static class UnlimitedCompilationDiagnostics
    {
        static string path;
        static long lastUpdate;
        static bool lastCompiling,lastUpdating,lastBuilding;
        static int importBatches;
        static readonly System.Collections.Generic.Dictionary<string,long> assemblies=new();
        static UnlimitedCompilationDiagnostics()
        {
            try
            {
                path=SessionState.GetString("UnlimitedDiag.CompilationFile","");
                if(string.IsNullOrEmpty(path))
                {
                    path=Path.GetFullPath("Unlimited_Compilation_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+".txt");
                    SessionState.SetString("UnlimitedDiag.CompilationFile",path);
                }
                lastUpdate=Stopwatch.GetTimestamp();
                Write("EDITOR DOMAIN INITIALIZED target="+EditorUserBuildSettings.activeBuildTarget+" RAM_MB="+SystemInfo.systemMemorySize);
                CompilationPipeline.compilationStarted+=_=>Write("COMPILATION START");
                CompilationPipeline.compilationFinished+=_=>Write("COMPILATION FINISH");
                CompilationPipeline.assemblyCompilationStarted+=assembly=>{assemblies[assembly]=Stopwatch.GetTimestamp();Write("ASSEMBLY BEGIN "+assembly);};
                CompilationPipeline.assemblyCompilationFinished+=(assembly,messages)=>{
                    int errors=0,warnings=0;
                    foreach(var m in messages){if(m.type==CompilerMessageType.Error)errors++;else if(m.type==CompilerMessageType.Warning)warnings++;}
                    double elapsed=assemblies.TryGetValue(assembly,out long began)?Ms(began):-1;
                    assemblies.Remove(assembly);
                    Write("ASSEMBLY END "+assembly+" ms="+elapsed.ToString("F1")+" errors="+errors+" warnings="+warnings);
                    foreach(var m in messages)if(m.type==CompilerMessageType.Error)Write("COMPILER ERROR "+m.file+":"+m.line+" "+m.message);
                };
                AssemblyReloadEvents.beforeAssemblyReload+=()=>Write("BEFORE ASSEMBLY RELOAD");
                AssemblyReloadEvents.afterAssemblyReload+=()=>Write("AFTER ASSEMBLY RELOAD");
                EditorApplication.playModeStateChanged+=s=>Write("PLAY MODE "+s);
                EditorApplication.quitting+=()=>Write("EDITOR QUITTING");
                EditorApplication.update+=Tick;
            }
            catch(Exception e){UnityEngine.Debug.LogWarning("[UnlimitedCompilationDiag] setup: "+e.Message);}
        }
        static double Ms(long from)=>(Stopwatch.GetTimestamp()-from)*1000.0/Stopwatch.Frequency;
        internal static void Write(string message)
        {
            try{if(!string.IsNullOrEmpty(path))File.AppendAllText(path,DateTime.UtcNow.ToString("HH:mm:ss.fff")+" UTC "+message+"\n",Encoding.UTF8);}catch{}
        }
        static void Tick()
        {
            long now=Stopwatch.GetTimestamp();
            double gap=(now-lastUpdate)*1000.0/Stopwatch.Frequency;lastUpdate=now;
            bool compiling=EditorApplication.isCompiling,updating=EditorApplication.isUpdating,building=BuildPipeline.isBuildingPlayer;
            if(gap>=1000 || compiling!=lastCompiling || updating!=lastUpdating || building!=lastBuilding)
            {
                Write("EDITOR UPDATE gapMs="+gap.ToString("F0")+" compiling="+compiling+" updating="+updating+" building="+building);
                lastCompiling=compiling;lastUpdating=updating;lastBuilding=building;
            }
        }
        internal struct Scope:IDisposable
        {
            internal string name; internal long start;
            public void Dispose(){if(name!=null)Write("END "+name+" ms="+Ms(start).ToString("F1"));}
        }
        internal static Scope Measure(string name)
        {
            Write("BEGIN "+name);
            return new Scope{name=name,start=Stopwatch.GetTimestamp()};
        }
        internal static void ImportBatch(string[] imported,string[] deleted,string[] moved)
        {
            if(imported.Length+deleted.Length+moved.Length==0)return;
            if(++importBatches<=1000)
                Write("IMPORT CALLBACK imported="+imported.Length+" deleted="+deleted.Length+" moved="+moved.Length+
                    " sample="+string.Join(", ",System.Linq.Enumerable.Take(imported,8)));
        }
        internal static void BuildSteps(BuildReport report)
        {
            try {
                Write("BUILD REPORT result="+report.summary.result+" time="+report.summary.totalTime+" bytes="+report.summary.totalSize);
                foreach(var step in report.steps)Write("BUILD STEP depth="+step.depth+" ms="+step.duration.TotalMilliseconds.ToString("F1")+" "+step.name);
            }catch(Exception e){Write("Build report unavailable: "+e.Message);}
        }
        [MenuItem("Unlimited/Diagnostics/Open compilation log")]
        static void OpenLog(){Write("LOG OPENED");if(File.Exists(path))EditorUtility.RevealInFinder(path);}

        [MenuItem("Unlimited/Diagnostics/Request script compilation")]
        static void Recompile()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)return;
            Write("MANUAL COMPILATION REQUEST");
            CompilationPipeline.RequestScriptCompilation();
        }
    }
    internal sealed class UnlimitedDiagnosticImportObserver:AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported,string[] deleted,string[] moved,string[] from)
            =>UnlimitedCompilationDiagnostics.ImportBatch(imported,deleted,moved);
    }
    internal sealed class UnlimitedDiagnosticBuildStart:IPreprocessBuildWithReport
    {
        public int callbackOrder=>int.MinValue;
        public void OnPreprocessBuild(BuildReport report)=>UnlimitedCompilationDiagnostics.Write("BUILD EARLIEST PREPROCESS "+report.summary.platform);
    }
    internal sealed class UnlimitedDiagnosticBuildEnd:IPreprocessBuildWithReport,IPostprocessBuildWithReport
    {
        public int callbackOrder=>int.MaxValue;
        public void OnPreprocessBuild(BuildReport report)=>UnlimitedCompilationDiagnostics.Write("BUILD PREPROCESS COMPLETE");
        public void OnPostprocessBuild(BuildReport report)=>UnlimitedCompilationDiagnostics.BuildSteps(report);
    }
}
