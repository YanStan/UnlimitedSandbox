using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace Unlimited.Caves {
public static class CaveBendWorldInstaller {
 [MenuItem("Unlimited/Caves/Install horizontal and bend library")]
 static void Install(){
  if(EditorApplication.isPlayingOrWillChangePlaymode)return;
  var world=UnityEngine.Object.FindFirstObjectByType<UndergroundCaveWorld>();
  if(!world){Debug.LogError("[CaveBends] UndergroundCaveWorld not found");return;}
  try{
   var modules=new List<CaveModuleAsset>();
   foreach(var prefix in new[]{"UnlimitedHorizontalCaves","UnlimitedBendCaves"}){
    int expected=prefix=="UnlimitedHorizontalCaves"?21:32;
    string folder=EditorUtility.OpenFolderPanel("Select "+prefix+" folder ("+expected+" modules)",Application.dataPath,"");
    if(string.IsNullOrEmpty(folder))return;
    folder=folder.Replace('\\','/');string assets=Application.dataPath.Replace('\\','/');
    if(!folder.StartsWith(assets+"/",StringComparison.OrdinalIgnoreCase))throw new Exception("Select a folder inside Assets");
    string relative="Assets"+folder.Substring(assets.Length);
    var ids=AssetDatabase.FindAssets("t:CaveModuleAsset",new[]{relative});Array.Sort(ids,StringComparer.Ordinal);
    if(ids.Length!=expected)throw new Exception(relative+": expected "+expected+" modules, got "+ids.Length);
    foreach(var id in ids){var a=AssetDatabase.LoadAssetAtPath<CaveModuleAsset>(AssetDatabase.GUIDToAssetPath(id));
     if(!a||!a.mesh||string.IsNullOrEmpty(a.editorData))throw new Exception("Invalid module: "+id);
     int v=a.portMask&12,h=a.portMask&51;
     if(expected==21?(v!=0||h==0):((v!=4&&v!=8)||h!=1||!a.editorData.Contains("\"safeRampPort\":true")&&!a.editorData.Contains("\"safeRampPort\": true")))throw new Exception("Wrong module version: "+a.name);
     modules.Add(a);
    }
   }
   if(!EditorUtility.DisplayDialog("Install cave library","Replace scene cave library with 53 modules and bake density? Existing assets remain intact. Use a fresh test world; old cave edits may not match.","Install","Cancel"))return;
   string output="Assets/UnlimitedCaveDensity/Bends_"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(output);
   var meshes=new Mesh[modules.Count];var masks=new int[modules.Count];var baked=new TextAsset[modules.Count];
   for(int i=0;i<modules.Count;i++){
    var a=modules[i];if(EditorUtility.DisplayCancelableProgressBar("Bake new cave library",a.name,i/(float)modules.Count))return;
    var bytes=new CaveDensityBaker().Bake(a.editorData,out int air);
    if(bytes.Length!=51*51*51*2||air<=0||air>=51*51*51)throw new Exception("Invalid bake: "+a.name);
    string path=output+"/"+i.ToString("00")+".bytes";File.WriteAllBytes(path,bytes);AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
    baked[i]=AssetDatabase.LoadAssetAtPath<TextAsset>(path);if(!baked[i]||baked[i].bytes.Length!=bytes.Length)throw new Exception("Import failed: "+path);
    meshes[i]=a.mesh;masks[i]=a.portMask;
   }
   Undo.RecordObject(world,"Install bend cave library");world.meshes=meshes;world.masks=masks;world.bakedDensity=baked;EditorUtility.SetDirty(world);EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
   Debug.Log("[CaveBends] INSTALL PASS: 21 horizontal + 32 bends; 53 density bakes. Save scene (Ctrl+S).");
  }catch(Exception e){Debug.LogException(e);}finally{EditorUtility.ClearProgressBar();}
 }
}}
