using UnityEngine;
using UnityEditor;
using UnityEngine.Rendering;
using Unlimited.Vegetation;
public static class TreeImpostorBaker {
 [MenuItem("Unlimited/Vegetation/Bake Selected Tree Impostor")]
 public static void Bake(){
 var root=Selection.activeGameObject;var lod=root?root.GetComponent<TreeDistanceLod>():null;
 if(EditorApplication.isPlaying||!lod||lod.parts==null||lod.parts.Length==0){Debug.LogError("Select baked tree outside Play Mode.");return;}
 var shader=Shader.Find("Unlimited/Vegetation/TreeImpostor");if(!shader){Debug.LogError("Impostor shader missing");return;}
 const string meshFolder="Assets/Models/Vegetation/LOD", matFolder="Assets/Materials/Vegetation/Impostors";
 Unlimited.Mobs.Editor.AssetFolders.Ensure(meshFolder); Unlimited.Mobs.Editor.AssetFolders.Ensure(matFolder);
 Bounds bounds=default;bool first=true;
 foreach(var p in lod.parts){if(!p.filter||p.meshes==null||p.meshes.Length==0||!p.meshes[0])continue;
 var b=p.meshes[0].bounds;var m=root.transform.worldToLocalMatrix*p.filter.transform.localToWorldMatrix;
 for(int i=0;i<8;i++){var v=m.MultiplyPoint3x4(b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1)));if(first){bounds=new Bounds(v,Vector3.zero);first=false;}else bounds.Encapsulate(v);}}
 if(first){Debug.LogError("No renderable tree parts");return;}
 float extent=Mathf.Max(bounds.extents.y,new Vector2(bounds.extents.x,bounds.extents.z).magnitude)*1.08f;
 var mat=new Material(shader);AssetDatabase.CreateAsset(mat,AssetDatabase.GenerateUniqueAssetPath(matFolder+"/TreeImpostor.mat"));
 var mesh=new Mesh();mesh.vertices=new[]{new Vector3(extent,-extent,0),new Vector3(-extent,-extent,0),new Vector3(-extent,extent,0),new Vector3(extent,extent,0)};mesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};mesh.triangles=new[]{0,1,2,0,2,3};mesh.RecalculateBounds();AssetDatabase.CreateAsset(mesh,AssetDatabase.GenerateUniqueAssetPath(meshFolder+"/TreeImpostor.asset"));
 Undo.RecordObject(lod,"Prepare runtime impostor");if(lod.impostor)Undo.DestroyObjectImmediate(lod.impostor.gameObject);
 var quad=new GameObject("LOD4 Impostor");Undo.RegisterCreatedObjectUndo(quad,"Create impostor");quad.transform.SetParent(root.transform,false);quad.transform.localPosition=bounds.center;quad.AddComponent<MeshFilter>().sharedMesh=mesh;lod.impostor=quad.AddComponent<MeshRenderer>();lod.impostor.sharedMaterial=mat;lod.impostor.shadowCastingMode=ShadowCastingMode.Off;lod.impostor.enabled=false;
 EditorUtility.SetDirty(lod);if(root.scene.IsValid())UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.scene);AssetDatabase.SaveAssets();Debug.Log("[TreeAtlas] Quad prepared; 8-view atlas will be baked only during play.");
 }
}
