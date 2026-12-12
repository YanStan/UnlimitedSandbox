using UnityEngine;

namespace Unlimited.HybridWorld
{
    // One IMGUI receiver for the whole hybrid world, never one per chunk.
    // Keep the original panel behavior and all its mouse/keyboard events.
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public sealed class HybridDensityGui68 : MonoBehaviour
    {
        HybridDensityPatchProbe coordinator;
        void Awake()
        {
            // DrawGui68 uses fixed Rect GUI.Toggle / GUI.Box, not GUILayout.
            useGUILayout=false;
        }
        internal void Bind(HybridDensityPatchProbe root) => coordinator=root;
        void OnGUI()
        {
            if(!coordinator || !coordinator.isActiveAndEnabled)return;
            Unlimited.DigTiming.Count("68.hybridGuiCallbacks",1);
            if(Event.current!=null && Event.current.type==EventType.Repaint)
                Unlimited.DigTiming.Count("68.hybridGuiRepaints",1);
            using(Unlimited.DigTiming.Measure("68.hybridGui"))coordinator.DrawGui68();
        }
    }
}
