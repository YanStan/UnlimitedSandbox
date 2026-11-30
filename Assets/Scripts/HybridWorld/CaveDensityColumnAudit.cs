using System.Collections.Generic;
using UnityEngine;
using Unlimited.Caves;
using Unlimited.DensityTest;

namespace Unlimited.HybridWorld {
    // Diagnostic conversion only: does not mutate saved columns or live meshes.
    public static class CaveDensityColumnAudit {
        public static List<SurfacePoint> Convert(float[] values, float x, float z) {
            var result = new List<SurfacePoint>();
            bool solid = values[0] >= 0f;
            if (solid) result.Add(new SurfacePoint { y=0, kind=SurfaceKind.Ceiling, realX=x, realZ=z });
            for (int i=1;i<values.Length;i++) {
                bool next=values[i]>=0f;
                if(next==solid) continue;
                float t=Mathf.Clamp01(values[i-1]/(values[i-1]-values[i]));
                result.Add(new SurfacePoint { y=i-1+t, kind=solid?SurfaceKind.Top:SurfaceKind.Ceiling, realX=x, realZ=z });
                solid=next;
            }
            if(solid) result.Add(new SurfacePoint { y=values.Length-1, kind=SurfaceKind.Top, realX=x, realZ=z });
            return result;
        }
        public static bool SolidAt(List<SurfacePoint> column,float y) {
            foreach(var p in column) if(p.y>=y) return p.kind==SurfaceKind.Top;
            return false;
        }
    }
}
