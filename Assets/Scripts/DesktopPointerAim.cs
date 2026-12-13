using UnityEngine;
using UnityEngine.InputSystem;

// One desktop pointer policy shared by combat, camera and world input.
// Mobile taps keep their existing explicit screen coordinates.
public static class DesktopPointerAim
{
    public static bool IsDesktop => !Application.isMobilePlatform && MobileTouchControls.Active==null;

    public static bool TryGetPosition(out Vector2 position)
    {
        position=default;
        if(!IsDesktop || !Application.isFocused || Mouse.current==null)return false;
        position=Mouse.current.position.ReadValue();
        return position.x>=0f && position.y>=0f && position.x<Screen.width && position.y<Screen.height;
    }

    public static bool TryGetRay(Camera camera,out Ray ray)
    {
        ray=default;
        if(!camera || !TryGetPosition(out var position) || !camera.pixelRect.Contains(position))return false;
        ray=camera.ScreenPointToRay(position);
        return true;
    }
}
