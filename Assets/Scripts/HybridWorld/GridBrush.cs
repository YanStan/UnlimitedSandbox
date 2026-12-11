using UnityEngine;
using UnityEngine.InputSystem;

namespace Unlimited.HybridWorld
{
    // The hybrid field has one density sample per metre, located at integer
    // world coordinates. Each block is the 1 m cell around a sample (faces at n+0.5).
    internal static class GridBrush
    {
        internal const float CellSize = 1f;
        internal static readonly Vector2 Size = new Vector2(0.5f, -1f);
        internal static bool Enabled { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() { Enabled = false; }

        internal static Vector3 Cell(Vector3 point) =>
            new Vector3(Mathf.Floor(point.x + 0.5f), Mathf.Floor(point.y + 0.5f), Mathf.Floor(point.z + 0.5f));

        internal static Vector3 Face(Vector3 normal)
        {
            float x = Mathf.Abs(normal.x), y = Mathf.Abs(normal.y), z = Mathf.Abs(normal.z);
            if (y >= x && y >= z) return new Vector3(0, normal.y >= 0 ? 1 : -1, 0);
            if (x >= z) return new Vector3(normal.x >= 0 ? 1 : -1, 0, 0);
            return new Vector3(0, 0, normal.z >= 0 ? 1 : -1);
        }

        internal static void Targets(Vector3 hit, Vector3 normal, Vector3 rayDirection,
            out Vector3 dig, out Vector3 build)
        {
            // Move into the hit surface, not across its face, including negative coordinates.
            // Bias tangential ties along the incoming ray; use one face only for placement.
            Vector3 face = Face(normal);
            dig = Cell(hit - face * 0.01f + rayDirection * 0.0001f);
            build = dig + face;
        }

        internal static Rect DesktopRect => new Rect(Mathf.Max(8, Screen.width - 166), 8, 158, 34);
        internal static bool BlocksDesktopClick()
        {
            if (Application.isMobilePlatform || global::MobileTouchControls.Active != null ||
                Unlimited.RuntimePerformance.IsOpen || Cursor.lockState == CursorLockMode.Locked ||
                Mouse.current == null) return false;
            Vector2 mouse = Mouse.current.position.ReadValue();
            return DesktopRect.Contains(new Vector2(mouse.x, Screen.height - mouse.y));
        }

        internal static bool OverlapsPlayer(Vector3 center, Camera camera)
        {
            // Test the actual round capsule, not Unity's conservative AABB.
            // The capsule can touch the top face of a block without overlap.
            var localPlayer = camera ? camera.GetComponentInParent<global::PlayerController>() : null;
            if(localPlayer) {
                var localController = localPlayer.GetComponent<CharacterController>();
                return CapsuleOverlapsCell(localController,center);
            }
            foreach (var player in Object.FindObjectsByType<global::PlayerController>(FindObjectsSortMode.None))
            {
                if (!player.isActiveAndEnabled) continue;
                var controller = player.GetComponent<CharacterController>();
                if (CapsuleOverlapsCell(controller,center)) return true;
            }
            return false;
        }

        internal static bool CapsuleOverlapsCell(CharacterController controller,Vector3 center)
        {
            if(!controller || !controller.enabled)return false;
            Vector3 scale=controller.transform.lossyScale;
            float radius=controller.radius*Mathf.Max(Mathf.Abs(scale.x),Mathf.Abs(scale.z));
            float half=Mathf.Max(0f,controller.height*Mathf.Abs(scale.y)*.5f-radius);
            Vector3 c=controller.transform.TransformPoint(controller.center);
            const float extent=.499f;
            float dx=Mathf.Max(0f,Mathf.Abs(c.x-center.x)-extent);
            float dz=Mathf.Max(0f,Mathf.Abs(c.z-center.z)-extent);
            float dy=Mathf.Max(0f,Mathf.Abs(c.y-center.y)-extent-half);
            return dx*dx+dy*dy+dz*dz<radius*radius-1e-5f;
        }
        internal static float Feet(CharacterController controller)
        {
            return controller.transform.TransformPoint(controller.center).y-
                controller.height*Mathf.Abs(controller.transform.lossyScale.y)*.5f;
        }
        internal static bool IsUnderfoot(CharacterController controller,Vector3 center)
        {
            if(!controller || !controller.enabled)return false;
            Vector3 c=controller.transform.TransformPoint(controller.center);
            float top=center.y+.5f, feet=Feet(controller);
            return Mathf.Abs(c.x-center.x)<.5f+controller.radius &&
                   Mathf.Abs(c.z-center.z)<.5f+controller.radius &&
                   top>=feet-2.5f && top<=feet+2f;
        }
        internal static void TestTargets()
        {
            Vector3 dig, build;
            Targets(new Vector3(-0.5f, 2.1f, -3.2f), Vector3.right, Vector3.left, out dig, out build);
            if (dig != new Vector3(-1,2,-3) || build != new Vector3(0,2,-3))
                throw new System.Exception("Grid negative X face");
            Targets(new Vector3(16.5f, 2, -16), Vector3.right, Vector3.left, out dig, out build);
            if (dig != new Vector3(16,2,-16) || build != new Vector3(17,2,-16))
                throw new System.Exception("Grid chunk boundary");
            Targets(new Vector3(4, 8.5f, 6), Vector3.up, Vector3.down, out dig, out build);
            if (dig != new Vector3(4,8,6) || build != new Vector3(4,9,6))
                throw new System.Exception("Grid top face");
        }
    }
}
