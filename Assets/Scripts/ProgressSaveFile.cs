using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Unlimited
{
    // The save format and path remain unchanged. Only the publication /
    // recovery protocol changes. Safe to call on the existing Density worker:
    // the file operations below do not access Unity objects.
    internal static class ProgressSaveFile
    {
        internal static bool HasAny(string path) =>
            File.Exists(path) || File.Exists(path+".bak") || File.Exists(path+".tmp");

        // Read the current file first, then known backups. Never let a damaged
        // primary become an empty new world. Validate before moving any bytes.
        internal static T ReadValidated<T>(string path,Func<string,T> read,out string recoveredFrom) where T:class
        {
            recoveredFrom=null;
            Exception firstError=null;
            foreach(string candidate in new[]{path,path+".bak",path+".tmp"})
            {
                if(!File.Exists(candidate))continue;
                T result;
                try
                {
                    result=read(candidate);
                    if(result==null)throw new IOException("Empty or invalid save");
                }
                catch(OperationCanceledException){throw;}
                catch(Exception error)
                {
                    if(firstError==null)firstError=error;
                    continue;
                }
                if(candidate!=path)
                {
                    // Recover to the old filename, preserving both the source
                    // backup and any bad primary for diagnosis. If this fails,
                    // propagate the error so callers protect the save from writes.
                    RestoreValidatedCopy(candidate,path);
                    recoveredFrom=candidate;
                }
                return result;
            }
            if(firstError!=null)throw new IOException("No valid progress file: "+path,firstError);
            return null; // genuine first run only
        }

        internal static void RestoreValidatedCopy(string source,string path)
        {
            string suffix=Guid.NewGuid().ToString("N");
            string recovery=path+".recover-"+suffix;
            string damaged=path+".corrupt-"+suffix;
            // Use a separate scratch file, so recovering from .tmp never
            // truncates the only valid copy.
            File.Copy(source,recovery,false);
            try
            {
                if(File.Exists(path))File.Move(path,damaged);
                File.Move(recovery,path);
            }
            catch
            {
                // The source backup and original remain on disk.
                if(!File.Exists(path)&&File.Exists(damaged))
                {
                    try{File.Move(damaged,path);}catch(IOException){}
                    catch(UnauthorizedAccessException){}
                }
                throw;
            }
        }

        internal static void Write(string path,string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+".tmp",backup=path+".bak";
            using(var stream=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None))
            {
                // No BOM, compatible with the existing JsonUtility saves.
                using(var writer=new StreamWriter(stream,new UTF8Encoding(false),16384,true))
                {
                    writer.Write(json);
                    writer.Flush();
                }
                try{stream.Flush(true);}catch(NotSupportedException){stream.Flush();}
            }
            if(!File.Exists(path))
            {
                File.Move(temp,path);
                return;
            }
            try
            {
                File.Replace(temp,path,backup);
                return;
            }
            catch(NotSupportedException)
            {
                // Some Android filesystem/runtime combinations cannot use
                // Replace. Fall back only while both original and temp exist.
            }
            catch(IOException)
            {
                // Retry with rename below; e.g. filesystems without Replace.
            }
            if(!File.Exists(path)||!File.Exists(temp))
                throw new IOException("Save replacement interrupted; existing backup retained: "+path);
            // At every interruption point, at least one complete generation
            // is retained. The old primary remains until the temp was flushed.
            // Keep the most recent good file as .bak.
            if(File.Exists(backup))File.Delete(backup);
            File.Move(path,backup);
            try{File.Move(temp,path);}
            catch
            {
                if(!File.Exists(path))
                {
                    try{File.Copy(backup,path,false);}catch(IOException){}
                    catch(UnauthorizedAccessException){}
                }
                throw;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void LogAndroidPath()
        {
            if(Application.platform!=RuntimePlatform.Android)return;
            string directory=Path.Combine(Application.persistentDataPath,"HybridWorld");
            try
            {
                int count=Directory.Exists(directory)?Directory.GetFiles(directory).Length:0;
                Debug.Log("[UnlimitedProgress] package="+Application.identifier+" | version="+Application.version+
                    " | path="+directory+" | progress files="+count);
            }
            catch(Exception ex)
            {
                Debug.LogWarning("[UnlimitedProgress] Storage check: "+ex.Message);
            }
        }
    }
}
