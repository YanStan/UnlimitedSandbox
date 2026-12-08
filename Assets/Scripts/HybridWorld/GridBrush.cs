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
            // Don't place a solid grid block inside the player, but allow face contact.
            var box = new Bounds(center, Vector3.one * 0.998f);
            var localPlayer = camera ? camera.GetComponentInParent<global::PlayerController>() : null;
            if(localPlayer) {
                var localController = localPlayer.GetComponent<CharacterController>();
                return localController && localController.enabled && localController.bounds.Intersects(box);
            }
            foreach (var player in Object.FindObjectsByType<global::PlayerController>(FindObjectsSortMode.None))
            {
                if (!player.isActiveAndEnabled) continue;
                var controller = player.GetComponent<CharacterController>();
                if (controller && controller.enabled && controller.bounds.Intersects(box)) return true;
            }
            return false;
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
