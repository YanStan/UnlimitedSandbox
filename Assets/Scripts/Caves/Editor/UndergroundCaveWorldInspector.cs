using UnityEditor;
using UnityEngine;
namespace Unlimited.Caves {
[CustomEditor(typeof(UndergroundCaveWorld))]
public sealed class UndergroundCaveWorldInspector : UnityEditor.Editor {
 public override bool RequiresConstantRepaint() => EditorApplication.isPlaying;
 public override void OnInspectorGUI() {
  DrawDefaultInspector();
  var world=(UndergroundCaveWorld)target;
  EditorGUILayout.Space();
  EditorGUILayout.LabelField("Live Cave Diagnostics", EditorStyles.boldLabel);
  if(!EditorApplication.isPlaying) { EditorGUILayout.HelpBox("Enter Play Mode to see live counters.", MessageType.Info); return; }
  EditorGUILayout.LabelField("Active Modules", world.ActiveModules.ToString());
  EditorGUILayout.LabelField("Pending Modules", world.PendingModules.ToString());
  EditorGUILayout.LabelField("Planned Surface Entrances", world.PlannedSurfaceEntrances.ToString());
  EditorGUILayout.LabelField("Nearest Entrance", world.NearestSurfaceEntrance, EditorStyles.wordWrappedLabel);
  EditorGUILayout.LabelField("Active Colliders", world.ActiveColliders.ToString());
  EditorGUILayout.LabelField("Streaming Status", world.StreamingStatus, EditorStyles.wordWrappedLabel);
 }
}
}
