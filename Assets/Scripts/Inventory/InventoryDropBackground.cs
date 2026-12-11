using UnityEngine;
using UnityEngine.EventSystems;

namespace Unlimited.Items
{
    public sealed class InventoryDropBackground : MonoBehaviour, IPointerClickHandler
    {
        internal InventoryView View;
        public void OnPointerClick(PointerEventData e)
        {
            if(View!=null && !View.UsesDesktopMouse && View.OutsidePanel(e.position))
                View.Owner.DropHeld(e.button!=PointerEventData.InputButton.Right && !View.SplitMode);
        }
    }
}
