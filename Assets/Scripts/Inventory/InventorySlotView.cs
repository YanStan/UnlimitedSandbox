using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Unlimited.Items
{
    public sealed class InventorySlotView : MonoBehaviour, IPointerClickHandler,
        IPointerDownHandler, IPointerUpHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        internal InventoryView View;
        internal int Kind, Index; // 0 player, 1 input, 2 result, 3 furnace, 4 armor, 5 storage
        internal bool Hud;
        internal Image Border, Icon, Fill, DurabilityBar;
        internal Text Count, NameLabel, KeyLabel;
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
        // In the open inventory there are only two input paths: the existing
        // desktop mouse controller, or the shared touch gesture controller.
        // PointerClick remains only for selecting the closed hotbar.
        public void OnPointerClick(PointerEventData e)
        {
            if(View==null||View.Owner.Opened||!Hud)return;
            Activate(false,false);
        }
        public void OnPointerDown(PointerEventData e)
        {
            if(View!=null&&!Hud)View.TouchDown(this,e);
        }
        public void OnBeginDrag(PointerEventData e)
        {
            if(View!=null&&!Hud)View.TouchBeginDrag(e);
        }
        public void OnDrag(PointerEventData e)
        {
            if(View!=null&&!Hud)View.TouchDrag(e);
        }
        public void OnPointerUp(PointerEventData e)
        {
            if(View!=null&&!Hud)View.TouchUp(e);
        }
        public void OnEndDrag(PointerEventData e)
        {
            if(View!=null&&!Hud)View.TouchUp(e);
        }
    }
}
