using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

// Repair the current controller in place. Never replace it with the original
// controller: that would lose the user's jump/run state and clip bindings.
[InitializeOnLoad]
internal static class LionGuardianControllerRepair
{
    internal const string ControllerPath="Assets/lionGuardian/lionGuardian Animator Controller.controller";
    static bool busy;
    static readonly Regex Header=new Regex(@"^--- !u!(?<type>\d+) &(?<id>-?\d+)[^\r\n]*",RegexOptions.Multiline);
    static readonly Regex LocalRef=new Regex(@"\{fileID:\s*(?<id>-?\d+)\s*\}");
    static readonly Regex Destination=new Regex(@"^[ \t]*m_DstState(?:Machine)?:\s*\{fileID:\s*(?<id>-?\d+)\s*\}",RegexOptions.Multiline);
    static readonly Regex ChildEntry=new Regex(@"^[ \t]*- serializedVersion:[^\r\n]*\r?\n[ \t]+m_State(?:Machine)?:\s*\{fileID:\s*(?<id>-?\d+)\s*\}[ \t]*\r?\n[ \t]+m_Position:[^\r\n]*(?:\r?\n|$)",RegexOptions.Multiline);
    static readonly Regex ListEntry=new Regex(@"^[ \t]*- \{fileID:\s*(?<id>-?\d+)\s*\}[ \t]*(?:\r?\n|$)",RegexOptions.Multiline);
    static readonly Regex EmptyArray=new Regex(@"^(  m_(?:ChildStates|ChildStateMachines|Transitions|AnyStateTransitions|EntryTransitions|StateMachineBehaviours)):[ \t]*\r?\n(?=  [A-Za-z_]|---|\z)",RegexOptions.Multiline);
    static LionGuardianControllerRepair()
    {
        EditorApplication.delayCall+=()=>Ensure();
    }
    [MenuItem("Unlimited/Player/Repair broken Animator references")]
    static void RepairMenu()
    {
        if(Ensure())Debug.Log("[LionGuardian] Animator local references checked.");
    }

    // Called before both installers touch or save the controller.
    internal static bool Ensure()
    {
        using var diagStartup=Unlimited.Editor.UnlimitedCompilationDiagnostics.Measure("LionGuardianControllerRepair.Ensure");
        if(busy)return true;
        busy=true;
        try
        {
            if(!File.Exists(ControllerPath))return true;
            string original=File.ReadAllText(ControllerPath);
            if(!original.StartsWith("%YAML",StringComparison.Ordinal))return true;
            string repaired=RepairText(original,out var removed);
            if(repaired==original)return true;
            string folder="Library/UnlimitedControllerBackups";
            Directory.CreateDirectory(folder);
            string backup=Path.Combine(folder,"LionGuardian_"+DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fffffff")+".controller");
            File.Copy(ControllerPath,backup,false);
            File.WriteAllText(ControllerPath,repaired,new UTF8Encoding(false));
            AssetDatabase.ImportAsset(ControllerPath,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("[LionGuardian] Removed dangling Animator references: "+removed+". Backup: "+backup);
            return true;
        }
        catch(Exception e){Debug.LogError("[LionGuardian] Controller repair: "+e.Message);return false;}
        finally{busy=false;}
    }
    internal static string RepairText(string original,out int removed)
    {
        removed=0;
        var headers=Header.Matches(original).Cast<Match>().ToArray();
        if(headers.Length==0)return original;
        var live=new HashSet<string>(headers.Select(h=>h.Groups["id"].Value));
        bool Missing(string id)=>id!="0"&&!live.Contains(id);
        if(!LocalRef.Matches(original).Cast<Match>().Any(m=>Missing(m.Groups["id"].Value)))return original;

        // Drop an entire transition subasset if its destination state is
        // missing. Keeping it and setting a null destination could turn it
        // into an unintended exit transition. Remove its list entries too.
        var dead=new HashSet<string>();
        var docs=new List<string>();
        for(int i=0;i<headers.Length;i++)
        {
            var h=headers[i];
            string doc=original.Substring(h.Index,(i+1<headers.Length?headers[i+1].Index:original.Length)-h.Index);
            docs.Add(doc);
            string type=h.Groups["type"].Value;
            if((type=="1101"||type=="1109") && Destination.Matches(doc).Cast<Match>().Any(m=>Missing(m.Groups["id"].Value)))
                dead.Add(h.Groups["id"].Value);
        }
        live.ExceptWith(dead);
        int changes=dead.Count;
        var output=new StringBuilder(original.Substring(0,headers[0].Index));
        for(int i=0;i<docs.Count;i++)
        {
            if(dead.Contains(headers[i].Groups["id"].Value))continue;
            string doc=docs[i];
            doc=ChildEntry.Replace(doc,m=>{
                if(!Missing(m.Groups["id"].Value))return m.Value;
                changes++;return "";
            });
            doc=ListEntry.Replace(doc,m=>{
                if(!Missing(m.Groups["id"].Value))return m.Value;
                changes++;return "";
            });
            doc=EmptyArray.Replace(doc,m=>m.Groups[1].Value+": []"+(m.Value.EndsWith("\r\n")?"\r\n":"\n"));
            output.Append(doc);
        }
        string result=output.ToString();
        var unresolved=LocalRef.Matches(result).Cast<Match>().Select(m=>m.Groups["id"].Value).Where(Missing).Distinct().ToArray();
        if(unresolved.Length>0)
            throw new InvalidOperationException("Unknown dangling scalar reference(s): "+string.Join(", ",unresolved)+". Original controller was not overwritten.");
        removed=changes;
        return result;
    }
}
