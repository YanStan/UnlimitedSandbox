using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Unlimited.Caves.Editor {
public sealed partial class CaveModuleEditor {
    [MenuItem("Unlimited/Caves/Generate 32 bend modules")]
    static void GenerateBendLibraryMenu() {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var worker = CreateInstance<CaveModuleEditor>();
        worker.libraryBakeOnly = true;
        string folder = AssetDatabase.GenerateUniqueAssetPath("Assets/UnlimitedBendCaves");
        folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(folder)));
        int done = 0;
        try {
            for (int i = 0; i < 32; i++) {
                if (EditorUtility.DisplayCancelableProgressBar("Bend library", $"{i+1}/32", i/32f)) break;
                int vertical = i < 16 ? 2 : 3;
                worker.BendRecipe(i % 16, vertical);
                worker.Generate(false);
                if (worker.baked == null || worker.baked.vertexCount == 0) throw new InvalidOperationException("Empty bend " + i);
                var asset = CreateInstance<CaveModuleAsset>();
                asset.editorData = worker.Snapshot();
                asset.portMask = (1 << 0) | (1 << vertical);
                AssetDatabase.CreateAsset(asset, folder + "/Bend_" + (vertical == 2 ? "Up_" : "Down_") + (i%16+1).ToString("00") + ".asset");
                asset.mesh = worker.baked; asset.mesh.name = "Cave Mesh";
                AssetDatabase.AddObjectToAsset(asset.mesh, asset); worker.baked = null;
                EditorUtility.SetDirty(asset); AssetDatabase.SaveAssets(); done++;
            }
        } catch (Exception e) { Debug.LogException(e); }
        finally {
            EditorUtility.ClearProgressBar();
            if (worker.baked != null) DestroyImmediate(worker.baked);
            DestroyImmediate(worker); AssetDatabase.SaveAssets(); AssetDatabase.Refresh();
            Debug.Log($"[CaveBends] Saved {done}/32 in {folder}. Preview only; inclined ports baked; world seam integration still pending.");
        }
    }
    void BendRecipe(int variant, int vertical) {
        walkableFloor=false; mainHall = false; meshOnly = false;
        tunnels = new List<Tunnel>(); halls = new List<Volume>(); rocks = new List<Volume>();
        center = V(25,25,25); radii = V(13,10,15);
        noise = .25f + (variant%4)*.12f; detail = .05f + (variant%3)*.03f;
        float sign = vertical == 2 ? 1f : -1f;
        // Two arms share the exact same hub. The longer arm winds around the cell.
        float turn = (variant%2 == 0 ? 1f : -1f);
        float span = 10f + (variant%4)*1.5f;
        var hub = V(25-span*.55f,25+sign*7f,25+turn*span);
        var side = new List<Vector3> {hub, V(14,25+sign*5,25+turn*span*.6f), V(15,25+sign*3,25-turn*span*.65f), V(29,25+sign*1.5f,25-turn*span), V(39,25,25-turn*span*.4f), V(42,25,25)};
        var upper = new List<Vector3> {hub, V(20,25+sign*10,25+turn*span), V(31,25+sign*13,25+turn*span*.65f), V(25-sign*15,25+sign*17.5f,25), V(25-sign*10,25+sign*20f,25)};
        var sw = new List<float>(); var uw = new List<float>();
        float baseRadius = 3.1f + (variant/4)*.65f;
        for (int j=0;j<side.Count;j++) sw.Add(j==side.Count-1 ? 3f : Mathf.Clamp(baseRadius + .7f*Mathf.Sin(j*1.8f+variant),2.8f,5.6f));
        for (int j=0;j<upper.Count;j++) uw.Add(j==0 ? sw[0] : j==upper.Count-1 ? 3f : Mathf.Clamp(baseRadius + .8f*Mathf.Cos(j*1.5f+variant),2.8f,5.6f));
        LibraryPath(0,side,sw); LibraryPath(vertical,upper,uw); tunnels[tunnels.Count-1].safeRampPort = true;
        if (variant/4 == 3) LibraryHall(hub,V(7,4,6));
    }
}}
