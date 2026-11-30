using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace Unlimited.Caves {
internal static class CaveWorldNavigationRecovery {
 [MenuItem("Unlimited/Caves/Restore world navigation")]
 static void Restore(){
 if(EditorApplication.isPlayingOrWillChangePlaymode){Debug.LogWarning("Exit Play Mode before restoring cave navigation.");return;}
 var scene=SceneManager.GetActiveScene();
 foreach(var w in Resources.FindObjectsOfTypeAll<global::Unlimited.Caves.Editor.CaveModuleEditor>()) w.Close();
 GameObject go=null;
 foreach(var f in Object.FindObjectsByType<CaveFlyCamera>(FindObjectsInactive.Include,FindObjectsSortMode.None)) if(f.gameObject.scene==scene){go=f.gameObject;break;}
 if(!go){go=new GameObject("Cave Fly Camera");Undo.RegisterCreatedObjectUndo(go,"Create cave camera");}
 Undo.SetTransformParent(go.transform,null,"Detach cave camera from streamed world");
 go.SetActive(true);go.tag="MainCamera";
 var cam=go.GetComponent<Camera>();if(!cam)cam=Undo.AddComponent<Camera>(go);
 cam.enabled=true;cam.depth=100;cam.targetDisplay=0;cam.targetTexture=null;cam.cullingMask=~0;cam.nearClipPlane=.05f;cam.farClipPlane=2000;
 var fly=go.GetComponent<CaveFlyCamera>();if(!fly)fly=Undo.AddComponent<CaveFlyCamera>(go);fly.enabled=true;fly.ResetPose();
 foreach(var other in Object.FindObjectsByType<Camera>(FindObjectsInactive.Include,FindObjectsSortMode.None)) if(other!=cam && other.gameObject.scene==scene){Undo.RecordObject(other,"Disable competing test camera");other.enabled=false;}
 foreach(var streamer in Object.FindObjectsByType<CaveWorldStreamer>(FindObjectsInactive.Include,FindObjectsSortMode.None)) if(streamer.gameObject.scene==scene){Undo.RecordObject(streamer,"Assign streaming observer");streamer.player=go.transform;}
 Cursor.lockState=CursorLockMode.None;Cursor.visible=true;Tools.current=Tool.View;
 var view=SceneView.lastActiveSceneView;if(!view)view=EditorWindow.GetWindow<SceneView>();
 view.in2DMode=false;view.orthographic=false;view.LookAtDirect(Vector3.one*25,CaveFlyCamera.SpawnRotation,70f);view.pivot=CaveFlyCamera.SpawnPosition+CaveFlyCamera.SpawnRotation*Vector3.forward*view.cameraDistance;
 view.Focus();view.Repaint();EditorSceneManager.MarkSceneDirty(scene);
 Debug.Log("[CaveNavigation] Camera restored at "+go.transform.position+"; root="+(go.transform.parent==null)+"; fly="+fly.enabled);
 }
}
}
