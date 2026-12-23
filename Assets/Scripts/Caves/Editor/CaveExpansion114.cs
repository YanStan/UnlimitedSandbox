using System;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace Unlimited.Caves.Editor {
public sealed partial class CaveModuleEditor {
 [MenuItem("Unlimited/Caves/Step114 - Add 25 horizontal modules")]
 static void AddHorizontal114(){
 if(EditorApplication.isPlayingOrWillChangePlaymode)return;
 var world=UnityEngine.Object.FindFirstObjectByType<UndergroundCaveWorld>();
 if(!world || world.meshes==null || world.masks==null || world.bakedDensity==null || world.meshes.Length!=world.masks.Length || world.meshes.Length!=world.bakedDensity.Length){Debug.LogError("[Cave114] Invalid library");return;}
 foreach(var m in world.meshes)if(m && m.name.StartsWith("Cave114_")){Debug.LogWarning("[Cave114] Already installed");return;}
 var worker=CreateInstance<CaveModuleEditor>();worker.libraryBakeOnly=true;
 var meshes=new List<Mesh>(world.meshes);var masks=new List<int>(world.masks);var density=new List<TextAsset>(world.bakedDensity);
 string folder=AssetDatabase.GenerateUniqueAssetPath("Assets/UnlimitedCaves114");
 int[] shapes={1,3,17,19,51};
 try{
 AssetDatabase.CreateFolder("Assets",Path.GetFileName(folder));
 for(int shape=0;shape<5;shape++)for(int k=0;k<5;k++){
 int i=shape*5+k, mask=shapes[shape];
 if(EditorUtility.DisplayCancelableProgressBar("Cave expansion 114",$"Module {i+1}/25",i/25f))return;
 worker.WalkRecipe113(mask,30+shape*7+k);
 worker.Generate(false);
 if(!worker.baked || worker.baked.vertexCount==0)throw new Exception("Empty mesh "+i);
 var asset=CreateInstance<CaveModuleAsset>();asset.portMask=mask;asset.editorData=worker.Snapshot();
 var bytes=new CaveDensityBaker().Bake(asset.editorData,out int air);
 if(bytes.Length!=51*51*51*2 || air<=0 || air>=51*51*51)throw new Exception("Invalid density "+i);
 string name="Cave114_"+(k%2)+"_"+i.ToString("00"),stem=folder+"/"+name;
 AssetDatabase.CreateAsset(asset,stem+".asset");asset.mesh=worker.baked;asset.mesh.name=name;AssetDatabase.AddObjectToAsset(asset.mesh,asset);worker.baked=null;EditorUtility.SetDirty(asset);
 File.WriteAllBytes(stem+".bytes",bytes);AssetDatabase.ImportAsset(stem+".bytes",ImportAssetOptions.ForceSynchronousImport);
 var bake=AssetDatabase.LoadAssetAtPath<TextAsset>(stem+".bytes");if(!bake || bake.bytes.Length!=bytes.Length)throw new Exception("Density import failed");
 meshes.Add(asset.mesh);masks.Add(mask);density.Add(bake);
 }
 AssetDatabase.SaveAssets();Undo.RecordObject(world,"Add 25 caves 114");world.meshes=meshes.ToArray();world.masks=masks.ToArray();world.bakedDensity=density.ToArray();EditorUtility.SetDirty(world);EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
 Debug.Log("[Cave114] Added 25 horizontal modules. Save scene.");
 }catch(Exception e){Debug.LogException(e);}finally{EditorUtility.ClearProgressBar();if(worker.baked)DestroyImmediate(worker.baked);DestroyImmediate(worker);AssetDatabase.SaveAssets();}
 }
}}
