using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Unlimited.Items
{
    public sealed class InventorySlotView : MonoBehaviour, IPointerClickHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        internal InventoryView View;
        internal int Kind, Index; // 0 player, 1 input, 2 result, 3 furnace, 4 armor, 5 storage
        internal bool Hud;
        internal Image Border, Icon, Fill, DurabilityBar;
        internal Text Count, NameLabel, KeyLabel;
        bool dragged;
        void OnDisable(){dragged=false;}
        internal void Render(ItemStack stack,bool selected,bool locked)
        {
            Border.color=selected?new Color(.42f,.92f,.78f):locked?new Color(.20f,.25f,.28f):new Color(.30f,.40f,.43f);
            Fill.color=locked?new Color(.11f,.14f,.16f):new Color(.11f,.17f,.20f);
            Icon.enabled=!stack.Empty;
            if(!stack.Empty)Icon.sprite=View.IconFor(stack.item);
            bool tool=!stack.Empty&&ItemCatalog.MaxDurability(stack.item)>0;
            Count.resizeTextForBestFit=false;
            Count.fontSize=14;
            Count.text=tool?stack.Durability.ToString():stack.Empty||stack.amount==1?"":stack.amount.ToString();
            DurabilityBar.enabled=tool;
            if(tool){
                float ratio=(float)stack.Durability/ItemCatalog.MaxDurability(stack.item);
                DurabilityBar.rectTransform.sizeDelta=new Vector2(54*ratio,3);
                DurabilityBar.color=Color.Lerp(new Color(.91f,.25f,.16f),new Color(.35f,.90f,.52f),ratio);
            }
            NameLabel.text=stack.Empty?"":ItemCatalog.ShortName(stack.item);
            NameLabel.color=locked?new Color(.67f,.70f,.72f):Color.white;
            if(Kind==4&&stack.Empty)NameLabel.text=new[]{"Head","Chest","Legs","Feet"}[Index];
            if(Kind==1&&locked&&stack.Empty)NameLabel.text="LOCK";
        }
        internal void Activate(bool split,bool quick)
        {
            if(View==null)return;
            if(Kind==2)View.Owner.Craft(quick);
            else if(Kind==4)View.Owner.ClickArmor(Index,quick);
            else if(Kind==3)View.Owner.ClickFurnaceSlot(Index,split,quick);
            else if(Kind==5)View.Owner.ClickChestSlot(Index,split,quick);
            else View.Owner.ClickSlot(Kind==1,Index,split,quick);
        }
        public void OnPointerClick(PointerEventData e)
        {
            if(dragged||View==null)return;
            // Slots in the open desktop inventory are handled exclusively by
            // InventoryView.ProcessDesktopMouse. UI events still serve touch
            // devices and the closed-inventory hotbar.
            if(View.Owner.Opened && View.UsesDesktopMouse)return;
            bool split=e.button==PointerEventData.InputButton.Right||View.SplitMode;
            bool quick=Keyboard.current!=null&&(Keyboard.current.leftShiftKey.isPressed||Keyboard.current.rightShiftKey.isPressed);
            Activate(split,quick);
            if(View.Owner.Opened)View.MoveGhost(e.position,false);
        }
        public void OnBeginDrag(PointerEventData e)
        {
            dragged=false;
            if(View==null||!View.Owner.Opened||View.UsesDesktopMouse||Hud||Kind==2 || e.button!=PointerEventData.InputButton.Left)return;
            if(View.Owner.Model.held.Empty)Activate(false,false);
            dragged=!View.Owner.Model.held.Empty;
            if(dragged){e.eligibleForClick=false;View.MoveGhost(e.position);}
        }
        public void OnDrag(PointerEventData e){if(dragged)View.MoveGhost(e.position);}
        public void OnEndDrag(PointerEventData e)
        {
            if(!dragged||View==null||View.UsesDesktopMouse)return;
            var target=e.pointerCurrentRaycast.gameObject;
            var slot=target?target.GetComponentInParent<InventorySlotView>():null;
            if(!slot || slot.View!=View || slot.Hud || slot.Kind==2 || !slot.gameObject.activeInHierarchy)slot=View.SlotAt(e.position);
            if(slot && slot.View==View && !slot.Hud && slot.Kind!=2 && slot!=this)slot.Activate(false,false);
            else if(View.OutsidePanel(e.position))View.Owner.DropHeld(true);
            e.eligibleForClick=false;
            View.EndDrag();
            dragged=false;
        }
    }
}
