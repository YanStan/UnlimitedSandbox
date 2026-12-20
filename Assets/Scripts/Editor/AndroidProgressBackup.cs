#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Unlimited.EditorTools
{
    // Backups live on the PC, independent of Android's package storage.
    // A normal patch does NOT restore/overwrite anything on the phone.
    public sealed class AndroidProgressBackup : IPreprocessBuildWithReport
    {
        public int callbackOrder => -10000;
        const string MenuPath = "Unlimited/Android Progress/";
        const string AutoBackupKey="Unlimited.AndroidProgress.AutoBackup";
        static bool AutoBackup=>EditorPrefs.GetBool(AutoBackupKey,true);
        [MenuItem(MenuPath+"Automatic backup before Development build")]
        static void ToggleAutoBackup(){EditorPrefs.SetBool(AutoBackupKey,!AutoBackup);}
        [MenuItem(MenuPath+"Automatic backup before Development build",true)]
        static bool ValidateAutoBackup()
        {
            UnityEditor.Menu.SetChecked(MenuPath+"Automatic backup before Development build",AutoBackup);
            return true;
        }
        static string BackupRoot => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UnlimitedAndroidBackups");

        public void OnPreprocessBuild(BuildReport report)
        {
            if(!AutoBackup || report.summary.platform!=BuildTarget.Android ||
               (report.summary.options & (BuildOptions.PatchPackage|BuildOptions.Development))==0)return;
            try
            {
                var connection=Connect(false);
                if(connection==null)return;
                if(Installed(connection))Backup(connection,false);
            }
            catch(Exception e)
            {
                // Don't block ordinary builds (e.g. building offline without
                // a phone), but report a backup failure clearly in Console.
                Debug.LogWarning("[AndroidProgress] No pre-build backup: "+e.Message);
            }
        }

        sealed class Connection
        {
            public string adb,serial,package;
            public string RemoteBase => "/sdcard/Android/data/"+package+"/files";
            public string RemoteWorld => RemoteBase+"/HybridWorld";
        }

        static Connection Connect(bool required)
        {
            string adbName=Application.platform==RuntimePlatform.WindowsEditor?"adb.exe":"adb";
            string customSdk=null;
            // Reflection avoids depending on the Android module assembly when
            // the project is also opened with a Windows-only Unity install.
            foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type=assembly.GetType("UnityEditor.Android.AndroidExternalToolsSettings");
                if(type==null)continue;
                try{customSdk=type.GetProperty("sdkRootPath")?.GetValue(null,null) as string;}
                catch(Exception){}
                break;
            }
            string[] roots={customSdk,Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
                Environment.GetEnvironmentVariable("ANDROID_HOME"),
                Path.Combine(EditorApplication.applicationContentsPath,"PlaybackEngines","AndroidPlayer","SDK")};
            string adb=roots.Where(x=>!string.IsNullOrEmpty(x))
                .Select(x=>Path.Combine(x,"platform-tools",adbName)).FirstOrDefault(File.Exists);
            if(adb==null){if(required)throw new IOException("ADB not found in Unity Android SDK.");return null;}
            string package=PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            if(string.IsNullOrEmpty(package)||!Regex.IsMatch(package,@"^[A-Za-z0-9_.]+$"))
                throw new IOException("Invalid Android Package Name.");
            var lines=Run(adb,"devices",5000).Replace("\r","").Split('\n');
            var devices=lines.Select(x=>x.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries))
                .Where(x=>x.Length>=2 && x[1]=="device" && Regex.IsMatch(x[0],@"^[A-Za-z0-9_.:-]+$"))
                .Select(x=>x[0]).ToArray();
            if(devices.Length!=1)
            {
                if(required)throw new IOException("Connect exactly one authorized Android device (USB debugging).");
                if(devices.Length>1)Debug.LogWarning("[AndroidProgress] Backup skipped: more than one connected device.");
                return null;
            }
            return new Connection{adb=adb,serial=devices[0],package=package};
        }

        static string Q(string s)
        {
            if(s.IndexOf('"')>=0)throw new IOException("Unsupported quote in path.");
            return "\""+s+"\"";
        }
        static string Cmd(Connection c,string args)=>"-s "+c.serial+" "+args;

        static string Run(string adb,string args,int timeoutMs,string outputFile=null,string inputFile=null)
        {
            using(var proc=new Process())
            {
                proc.StartInfo=new ProcessStartInfo(adb,args){
                    UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardOutput=true,RedirectStandardError=true,
                    RedirectStandardInput=inputFile!=null
                };
                if(!proc.Start())throw new IOException("Could not start adb.");
                Task<string> stderr=proc.StandardError.ReadToEndAsync();
                Task<string> stdout=null;
                Task copyOut=null,copyIn=null;
                FileStream target=null,source=null;
                try
                {
                    if(outputFile!=null)
                    {
                        target=new FileStream(outputFile,FileMode.CreateNew);
                        copyOut=proc.StandardOutput.BaseStream.CopyToAsync(target);
                    }
                    else stdout=proc.StandardOutput.ReadToEndAsync();
                    if(inputFile!=null)
                    {
                        source=File.OpenRead(inputFile);
                        // Android shell -T passes a raw stream; close stdin
                        // when finished so tar can observe the end of input.
                        copyIn=source.CopyToAsync(proc.StandardInput.BaseStream).ContinueWith(t=>{
                            try{t.GetAwaiter().GetResult();}finally{proc.StandardInput.Close();}
                        },TaskScheduler.Default);
                    }
                    if(!proc.WaitForExit(timeoutMs))
                    {
                        try{proc.Kill();}catch(Exception){}
                        throw new IOException("ADB timed out: "+args);
                    }
                    copyOut?.GetAwaiter().GetResult();
                    copyIn?.GetAwaiter().GetResult();
                    string output=stdout==null?"":stdout.GetAwaiter().GetResult();
                    string error=stderr.GetAwaiter().GetResult();
                    if(proc.ExitCode!=0)throw new IOException(("ADB: "+output+" "+error).Trim());
                    return output;
                }
                finally{target?.Dispose();source?.Dispose();}
            }
        }

        static bool Installed(Connection c)
        {
            try{return Run(c.adb,Cmd(c,"shell pm path "+c.package),5000).Contains("package:");}
            catch(IOException){return false;}
        }

        static string Backup(Connection c,bool required)
        {
            // adb pull can only copy the data already saved by the game.
            // Background the game first to flush a consistent current snapshot.
            string listing;
            try{listing=Run(c.adb,Cmd(c,"shell ls -1 "+c.RemoteWorld),5000).Trim();}
            catch(IOException)
            {
                if(required)throw;
                Debug.LogWarning("[AndroidProgress] Cannot read existing save directory; check the package name and USB debugging.");
                return null;
            }
            if(string.IsNullOrEmpty(listing))
            {
                if(required)throw new IOException("The game has no saved world files yet.");
                return null;
            }
            string folder=Path.Combine(BackupRoot,c.package,
                DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
            Directory.CreateDirectory(folder);
            string world=Path.Combine(folder,"HybridWorld");
            Run(c.adb,Cmd(c,"pull "+c.RemoteWorld+" "+Q(world)),45000);
            if(!Directory.Exists(world)||!Directory.EnumerateFiles(world,"*",SearchOption.AllDirectories).Any())
                throw new IOException("No save files copied; incomplete backup at "+folder);
            // Older builds stored player position only in PlayerPrefs. Save
            // the app's own preferences as well if run-as is available.
            // This never reads another app's data and does not need root.
            string prefs=Path.Combine(folder,"shared_prefs.tar");
            try
            {
                Run(c.adb,Cmd(c,"exec-out run-as "+c.package+" tar -cf - shared_prefs"),10000,prefs);
                if(new FileInfo(prefs).Length<512)throw new IOException("Empty preferences archive.");
            }
            catch(Exception e)
            {
                if(File.Exists(prefs))File.Delete(prefs);
                Debug.LogWarning("[AndroidProgress] World saved; old PlayerPrefs backup unavailable: "+e.Message);
            }
            // The marker is written last and only for completed world copies.
            File.WriteAllText(Path.Combine(folder,"package.txt"),c.package);
            Debug.Log("[AndroidProgress] Backup complete: "+folder);
            return folder;
        }

        [MenuItem(MenuPath+"Backup phone now")]
        static void ManualBackup()
        {
            try
            {
                var c=Connect(true);
                if(!Installed(c))throw new IOException("Current Unity Package Name is not installed on the phone.");
                string folder=Backup(c,true);
                EditorUtility.DisplayDialog("Unlimited Android Progress","Backup saved:\n"+folder,"OK");
            }
            catch(Exception e){EditorUtility.DisplayDialog("Backup failed",e.Message,"OK");}
        }

        [MenuItem(MenuPath+"Open backup folder")]
        static void OpenBackups()
        {
            Directory.CreateDirectory(BackupRoot);
            EditorUtility.RevealInFinder(BackupRoot);
        }

        [MenuItem(MenuPath+"Restore selected backup")]
        static void RestoreSelected()
        {
            try
            {
                var c=Connect(true);
                if(!Installed(c))throw new IOException("Install the same Android package before restoring.");
                Directory.CreateDirectory(BackupRoot);
                string folder=EditorUtility.OpenFolderPanel("Select completed Unlimited backup",
                    Path.Combine(BackupRoot,c.package),"");
                if(string.IsNullOrEmpty(folder))return;
                // Do not accept arbitrary archives; use a completed backup
                // from our own local backup directory for this package.
                string root=Path.GetFullPath(Path.Combine(BackupRoot,c.package))+Path.DirectorySeparatorChar;
                string selected=Path.GetFullPath(folder)+Path.DirectorySeparatorChar;
                var compare=Application.platform==RuntimePlatform.WindowsEditor?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
                string marker=Path.Combine(folder,"package.txt"),world=Path.Combine(folder,"HybridWorld");
                if(!selected.StartsWith(root,compare)||!File.Exists(marker)||File.ReadAllText(marker).Trim()!=c.package||
                   !Directory.Exists(world)||!Directory.EnumerateFiles(world,"*",SearchOption.AllDirectories).Any())
                    throw new IOException("Select a completed backup belonging to this Package Name.");
                if(!EditorUtility.DisplayDialog("Restore saved progress",
                    "The phone game will stop. Files in the selected backup will replace matching saves. A rescue copy of existing world files is made first. Restore only if you want this older progress.\n\n"+folder,
                    "Restore","Cancel"))return;

                Run(c.adb,Cmd(c,"shell am force-stop "+c.package),5000);
                // If the folder is absent, create it. If it exists, do
                // not overwrite nonempty data unless its rescue copy works.
                Run(c.adb,Cmd(c,"shell mkdir -p "+c.RemoteWorld),5000);
                string current=Run(c.adb,Cmd(c,"shell ls -1 "+c.RemoteWorld),5000).Trim();
                if(!string.IsNullOrEmpty(current))Backup(c,true);
                Run(c.adb,Cmd(c,"push "+Q(world)+" "+c.RemoteBase+"/"),45000);
                var restoredNames=Run(c.adb,Cmd(c,"shell ls -1 "+c.RemoteWorld),5000)
                    .Replace("\r","").Split('\n');
                if(Directory.GetFiles(world).Select(Path.GetFileName).Any(name=>!restoredNames.Contains(name)))
                    throw new IOException("ADB did not report all restored files in "+c.RemoteWorld);

                string prefs=Path.Combine(folder,"shared_prefs.tar");
                if(File.Exists(prefs))
                {
                    try
                    {
                        Run(c.adb,Cmd(c,"shell -T run-as "+c.package+" tar -xf -"),10000,null,prefs);
                    }
                    catch(Exception e){Debug.LogWarning("[AndroidProgress] World restored; PlayerPrefs restore failed: "+e.Message);}
                }
                Debug.Log("[AndroidProgress] Restored "+folder);
                EditorUtility.DisplayDialog("Unlimited Android Progress","World files restored. Open the game on the phone.","OK");
            }
            catch(Exception e){EditorUtility.DisplayDialog("Restore failed",e.Message,"OK");}
        }
    }
}
#endif
