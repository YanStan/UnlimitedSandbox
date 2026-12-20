using UnityEngine;
using UnityEngine.EventSystems;

namespace Unlimited.Items
{
    // The modal and its empty gaps participate in the same touch gesture
    // as slots. A gap is not a drop target; only the explicit DROP button
    // throws items on mobile. Desktop retains its original mouse behaviour.
    public sealed class InventoryDropBackground : MonoBehaviour, IPointerDownHandler,
        IPointerUpHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        internal InventoryView View;
        public void OnPointerDown(PointerEventData e) => View?.TouchDown(null,e);
        public void OnBeginDrag(PointerEventData e) => View?.TouchBeginDrag(e);
        public void OnDrag(PointerEventData e) => View?.TouchDrag(e);
        public void OnPointerUp(PointerEventData e) => View?.TouchUp(e);
        public void OnEndDrag(PointerEventData e) => View?.TouchUp(e);
    }
}
