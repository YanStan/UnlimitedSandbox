using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Unlimited.Caves;
using Object = UnityEngine.Object;

// Editor only. The player build receives ordinary Mesh and TextAsset references.
internal static class OrganicBends108
{
    const string Source = "Assets/Editor/UnlimitedBends108/Data/";
    const string Prefix = "Organic108_";
    const int DensityBytes = 51*51*51*2;

    [MenuItem("Unlimited/Caves/108 Install cavern bends")]
    static void Install() => Change(false);
    [MenuItem("Unlimited/Caves/108 Restore previous bends")]
    static void Restore() => Change(true);

    [InitializeOnLoadMethod]
    static void Listen()
    {
        EditorApplication.playModeStateChanged -= Check;
        EditorApplication.playModeStateChanged += Check;
    }

    static void Check(PlayModeStateChange state)
    {
        if (state!=PlayModeStateChange.EnteredPlayMode) return;
        foreach(var world in Object.FindObjectsByType<UndergroundCaveWorld>(FindObjectsSortMode.None))
        {
            var found=new HashSet<string>(StringComparer.Ordinal);
            if(world.meshes!=null && world.bakedDensity!=null && world.masks!=null)
            for(int i=0;i<Math.Min(world.meshes.Length,Math.Min(world.bakedDensity.Length,world.masks.Length));i++)
            {
                Mesh m=world.meshes[i]; TextAsset d=world.bakedDensity[i];
                if(!m || !d || !m.name.StartsWith(Prefix+"Bend_",StringComparison.Ordinal)) continue;
                if(Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(d))!=m.name) continue;
                if(world.masks[i]==(m.name.StartsWith(Prefix+"Bend_Up_",StringComparison.Ordinal)?5:9))
                    found.Add(m.name);
            }
            if(found.Count==32) Debug.Log("[Bends108] ACTIVE 32/32",world);
            else Debug.LogWarning("[Bends108] "+found.Count+"/32. Stop Play and run Unlimited/Caves/108 Install cavern bends.",world);
        }
    }

    static string Key(Object o)
    {
        if (!o || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(o,out string guid,out long id))
            throw new InvalidOperationException("Missing persistent cave asset");
        return guid + ":" + id;
    }
    static T Get<T>(string key) where T:Object
    {
        string path = AssetDatabase.GUIDToAssetPath(key.Split(':')[0]);
        foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(path))
            if (obj is T value && Key(value)==key) return value;
        throw new InvalidOperationException("Original asset missing: "+key);
    }

    static void Change(bool restore)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("Stop Play Mode first."); return; }
        var worlds=Object.FindObjectsByType<UndergroundCaveWorld>(FindObjectsSortMode.None);
        if(worlds.Length!=1) { Debug.LogError("[Bends108] Open one active cave world before installing.");return; }
        var world=worlds[0];
        if (!world || world.meshes==null || world.masks==null || world.bakedDensity==null ||
            world.masks.Length!=world.meshes.Length || world.bakedDensity.Length!=world.meshes.Length)
        { Debug.LogError("[Bends108] Open the installed cave world scene first.");return; }
        var meshes=(Mesh[])world.meshes.Clone();
        var density=(TextAsset[])world.bakedDensity.Clone();
        var slots=new SortedDictionary<string,int>(StringComparer.Ordinal);
        string output=null;
        try
        {
            for (int i=0;i<meshes.Length;i++)
            {
                if (!meshes[i]) continue;
                string path=AssetDatabase.GetAssetPath(meshes[i]);
                string name=Path.GetFileNameWithoutExtension(path);
                bool installed=name.StartsWith(Prefix,StringComparison.Ordinal);
                if (restore!=installed) continue;
                if (installed) name=name.Substring(Prefix.Length);
                else if(name.StartsWith("Organic106_",StringComparison.Ordinal)) name=name.Substring("Organic106_".Length);
                if (!name.StartsWith("Bend_Up_",StringComparison.Ordinal) &&
                    !name.StartsWith("Bend_Down_",StringComparison.Ordinal)) continue;
                int mask=name.StartsWith("Bend_Up_",StringComparison.Ordinal)?5:9;
                if (world.masks[i]!=mask || !density[i]) throw new InvalidDataException(name+" mask or bake mismatch");
                slots.Add(name,i);
            }
            if (slots.Count!=32) throw new InvalidDataException("Expected 32 matching bend slots, found "+slots.Count+
                ". Check scene or whether this version is already installed.");
            if (!restore)
            {
                string guid=AssetDatabase.CreateFolder("Assets","UnlimitedOrganicBends108_"+Guid.NewGuid().ToString("N").Substring(0,8));
                output=AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(output)) throw new IOException("Cannot create asset directory");
            }
            int done=0;
            foreach (var pair in slots)
            {
                int i=pair.Value; string name=pair.Key;
                EditorUtility.DisplayProgressBar("Unlimited - 32 bends",name,done++/32f);
                if (restore)
                {
                    string old=Path.ChangeExtension(AssetDatabase.GetAssetPath(meshes[i]),".original.txt");
                    string[] keys=File.ReadAllLines(old);
                    meshes[i]=Get<Mesh>(keys[0]);
                    density[i]=Get<TextAsset>(keys[1]);
                }
                else
                {
                    string dest=output+"/"+Prefix+name;
                    File.WriteAllLines(dest+".original.txt",new[]{Key(meshes[i]),Key(density[i])});
                    using (var r=new BinaryReader(File.OpenRead(Source+name+".bin")))
                    {
                        if (r.ReadInt32()!=108 || r.ReadInt32()!=world.masks[i]) throw new InvalidDataException(name);
                        int nv=r.ReadInt32(),ni=r.ReadInt32();
                        if (nv<3 || nv>=65535 || ni<3 || ni>600000 || ni%3!=0 ||
                            r.BaseStream.Length!=16L+12L*nv+4L*ni+DensityBytes) throw new InvalidDataException(name);
                        var points=new Vector3[nv]; var indices=new int[ni];
                        for(int j=0;j<nv;j++) points[j]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                        for(int j=0;j<ni;j++) {
                            int idx=r.ReadInt32();
                            if(idx<0||idx>=nv)throw new InvalidDataException("Bad index "+name);
                            indices[j]=idx;
                        }
                        var mesh=new Mesh {name=Prefix+name};
                        mesh.vertices=points; mesh.triangles=indices; mesh.RecalculateNormals(); mesh.RecalculateBounds();
                        AssetDatabase.CreateAsset(mesh,dest+".asset");
                        File.WriteAllBytes(dest+".bytes",r.ReadBytes(DensityBytes));
                        AssetDatabase.ImportAsset(dest+".bytes", ImportAssetOptions.ForceSynchronousImport);
                        meshes[i]=AssetDatabase.LoadAssetAtPath<Mesh>(dest+".asset");
                        density[i]=AssetDatabase.LoadAssetAtPath<TextAsset>(dest+".bytes");
                    }
                }
                if (!meshes[i]||!density[i]||density[i].bytes.Length!=DensityBytes)
                    throw new InvalidDataException("Import failed for "+name);
            }
            AssetDatabase.SaveAssets();
            Undo.RecordObject(world,"Change cave bends 108");
            world.meshes=meshes; world.bakedDensity=density;
            if(PrefabUtility.IsPartOfPrefabInstance(world)) PrefabUtility.RecordPrefabInstancePropertyModifications(world);
            EditorUtility.SetDirty(world);
            EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
            Debug.Log("[Bends108] "+(restore?"Restored":"Installed")+" 32 bends. Save the scene (Ctrl+S).",world);
            EditorUtility.ClearProgressBar();
            EditorUtility.DisplayDialog("Unlimited Step 108", (restore?"Restored":"Installed")+" 32/32 bends. Save the scene (Ctrl+S).","OK");
        }
        catch(Exception e) { Debug.LogException(e); }
        finally { EditorUtility.ClearProgressBar(); }
    }
}
