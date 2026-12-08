using UnityEditor;
using UnityEngine;

namespace Unlimited.Mobs.Editor
{
    // V2: native TextAsset, no custom ScriptedImporter and no clip-binding validation.
    internal static class CrystalCrabMotionImporter
    {
        internal const string MotionPath = "Assets/Animations/CrystalCrab/CrystalCrab.bytes";
        internal static TextAsset Load()
        {
            return AssetDatabase.LoadAssetAtPath<TextAsset>(MotionPath);
        }
        internal static void RemoveObsoleteSource()
        {
            // Delete only our previous generated asset, never unrelated user data.
            const string old = "Assets/Animations/CrystalCrab/CrystalCrab.crabmotion";
            if (AssetDatabase.AssetPathToGUID(old) == "1d5c6d6a4556405d81d0c85e88c9dbf6" && Load())
                AssetDatabase.DeleteAsset(old);
        }
    }
}
