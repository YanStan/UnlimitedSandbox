using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace Unlimited.Caves.Editor {
    // Imports the precomputed, validated mesh and matching density. No in-game baking.
    internal static class CaveExpansionInstaller {
        const string SourceFolder="Assets/Scripts/Caves/Editor/ExpansionData";
        const string ModuleFolder="Assets/UnlimitedGeneratedCaves/ExpansionV7";
        const string DensityFolder="Assets/UnlimitedCaveDensity/ExpansionV7";
        const int DensitySize=51*51*51*2;
        sealed class Payload {
            internal string name,json;
            internal int mask;
            internal Vector3[] vertices;
            internal int[] triangles;
            internal byte[] density;
        }
        static int Bits(int m){int n=0;while(m!=0){n+=m&1;m>>=1;}return n;}
        static bool Equal(byte[] a,byte[] b){if(a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;return true;}
        static void Folder(string path){
            if(AssetDatabase.IsValidFolder(path))return;
            string parent=Path.GetDirectoryName(path).Replace('\\','/');Folder(parent);
            if(string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent,Path.GetFileName(path))))throw new IOException("Cannot create "+path);
        }
        static Payload Read(string path){
            var source=AssetDatabase.LoadAssetAtPath<TextAsset>(path);
            if(!source)throw new IOException("Missing source "+path);
            using(var reader=new BinaryReader(new MemoryStream(source.bytes))){
                if(reader.ReadInt32()!=0x43415645||reader.ReadInt32()!=1)throw new IOException("Invalid cave payload: "+path);
                var p=new Payload{name=Path.GetFileNameWithoutExtension(path),mask=reader.ReadInt32()};
                int j=reader.ReadInt32(),v=reader.ReadInt32(),t=reader.ReadInt32();
                bool entry=p.name.StartsWith("Entrance_",StringComparison.Ordinal),branch=p.name.StartsWith("Branch_",StringComparison.Ordinal);
                if((!entry&&!branch)||p.mask<1||p.mask>63||(entry?p.mask!=12:Bits(p.mask)<4)||j<1||j>100000||v<3||v>200000||t<3||t>1200000||t%3!=0)throw new IOException("Invalid dimensions: "+path);
                long expected=24L+j+12L*v+4L*t+DensitySize;
                if(reader.BaseStream.Length!=expected)throw new IOException("Invalid byte count: "+path);
                p.json=Encoding.UTF8.GetString(reader.ReadBytes(j));
                p.vertices=new Vector3[v];p.triangles=new int[t];
                for(int i=0;i<v;i++){
                    var a=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    if(float.IsNaN(a.x)||float.IsNaN(a.y)||float.IsNaN(a.z)||a.x<-.001f||a.y<-.001f||a.z<-.001f||a.x>50.001f||a.y>50.001f||a.z>50.001f)throw new IOException("Invalid vertex: "+path);
                    p.vertices[i]=a;
                }
                for(int i=0;i<t;i++){int a=reader.ReadInt32();if(a<0||a>=v)throw new IOException("Invalid triangle index: "+path);p.triangles[i]=a;}
                p.density=reader.ReadBytes(DensitySize);
                return p;
            }
        }
        [MenuItem("Unlimited/Caves/Install 15 expansion modules (V7)")]
        static void Install(){
            if(EditorApplication.isPlayingOrWillChangePlaymode){Debug.LogError("[CaveExpansion] Exit Play Mode before installing.");return;}
            var world=UnityEngine.Object.FindFirstObjectByType<UndergroundCaveWorld>();
            if(!world||world.meshes==null||world.masks==null||world.meshes.Length==0||world.meshes.Length!=world.masks.Length){Debug.LogError("[CaveExpansion] Open your game scene with its configured Underground Cave World first.");return;}
            var payloads=new List<Payload>();var created=new List<string>();
            try {
                var ids=AssetDatabase.FindAssets("t:TextAsset",new[]{SourceFolder});
                var paths=new List<string>();foreach(var id in ids){var path=AssetDatabase.GUIDToAssetPath(id);if(path.EndsWith(".bytes",StringComparison.OrdinalIgnoreCase))paths.Add(path);}
                paths.Sort(StringComparer.Ordinal);
                if(paths.Count!=15)throw new IOException("Expected 15 expansion payloads, found "+paths.Count+". Extract all archive files into Assets.");
                int entrances=0,branches=0;
                foreach(var path in paths){var p=Read(path);payloads.Add(p);if(p.name.StartsWith("Entrance_",StringComparison.Ordinal))entrances++;else branches++;}
                if(entrances!=5||branches!=10)throw new IOException("Invalid expansion manifest");
                var meshes=new List<Mesh>(world.meshes);var masks=new List<int>(world.masks);var bakes=new List<TextAsset>(meshes.Count+15);
                for(int i=0;i<meshes.Count;i++)bakes.Add(world.bakedDensity!=null&&i<world.bakedDensity.Length?world.bakedDensity[i]:null);
                Folder(ModuleFolder);Folder(DensityFolder);
                int added=0;
                for(int i=0;i<payloads.Count;i++){
                    var p=payloads[i];EditorUtility.DisplayProgressBar("Cave expansion",p.name,(float)i/payloads.Count);
                    string modulePath=ModuleFolder+"/"+p.name+".asset",densityPath=DensityFolder+"/"+p.name+".bytes";
                    var module=AssetDatabase.LoadAssetAtPath<CaveModuleAsset>(modulePath);
                    var density=AssetDatabase.LoadAssetAtPath<TextAsset>(densityPath);
                    if(module){
                        // Rerunning is idempotent; never overwrite an edited asset.
                        if(!module.mesh||module.mesh.name!="Expansion_"+p.name||module.portMask!=p.mask||module.editorData!=p.json||!density||!Equal(density.bytes,p.density))
                            throw new IOException("Existing module differs from the shipped source: "+modulePath+". Existing assets were not overwritten.");
                    } else {
                        if(AssetDatabase.LoadMainAssetAtPath(modulePath)||density||File.Exists(densityPath))throw new IOException("Path already occupied: "+modulePath);
                        module=ScriptableObject.CreateInstance<CaveModuleAsset>();module.editorData=p.json;module.portMask=p.mask;
                        var mesh=new Mesh{name="Expansion_"+p.name,indexFormat=IndexFormat.UInt32};
                        mesh.vertices=p.vertices;mesh.triangles=p.triangles;mesh.RecalculateNormals();mesh.RecalculateBounds();
                        AssetDatabase.CreateAsset(module,modulePath);created.Add(modulePath);
                        module.mesh=mesh;AssetDatabase.AddObjectToAsset(mesh,module);EditorUtility.SetDirty(module);EditorUtility.SetDirty(mesh);
                        File.WriteAllBytes(densityPath,p.density);created.Add(densityPath);AssetDatabase.ImportAsset(densityPath,ImportAssetOptions.ForceSynchronousImport);
                        density=AssetDatabase.LoadAssetAtPath<TextAsset>(densityPath);
                        if(!density||!Equal(density.bytes,p.density))throw new IOException("Density import failed: "+densityPath);
                    }
                    int slot=meshes.IndexOf(module.mesh);
                    if(slot<0){
                        foreach(var old in meshes)if(old&&old.name==module.mesh.name)throw new IOException("Different mesh already registered with name "+old.name);
                        meshes.Add(module.mesh);masks.Add(p.mask);bakes.Add(density);added++;
                    } else {if(masks[slot]!=p.mask)throw new IOException("Existing scene mask differs: "+p.name);bakes[slot]=density;}
                }
                AssetDatabase.SaveAssets();
                Undo.RecordObject(world,"Install 15 cave expansion modules");
                world.meshes=meshes.ToArray();world.masks=masks.ToArray();world.bakedDensity=bakes.ToArray();
                EditorUtility.SetDirty(world);EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
                Debug.Log($"[CaveExpansion] INSTALL PASS: 5 entrance designs, 10 branch designs; {added} new scene slots; total {meshes.Count}. Save scene (Ctrl+S). V7 uses a separate world snapshot.",world);
                EditorUtility.DisplayDialog("Cave expansion installed","5 entrance modules + 10 branch modules are registered.\nSave the game scene (Ctrl+S), then start Play Mode.\nOld cave assets and V6 world snapshots are preserved.","OK");
            } catch(Exception e){
                // Scene references are not touched before all imports succeed.
                for(int i=created.Count-1;i>=0;i--)AssetDatabase.DeleteAsset(created[i]);
                AssetDatabase.SaveAssets();Debug.LogError("[CaveExpansion] INSTALL FAILED: "+e);
            } finally {EditorUtility.ClearProgressBar();}
        }
    }
}
