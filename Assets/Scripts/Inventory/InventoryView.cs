using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Unlimited.Items
{
    // An original Unlimited field-pack UI, built in uGUI at runtime.
    // No scene prefabs, external sprites, or additional packages.
    internal sealed class InventoryView
    {
        internal InventoryRuntime Owner {get;}
        internal bool SplitMode {get;private set;}
        readonly GameObject root;
        readonly CanvasScaler scaler;
        readonly Canvas rootCanvas;
        GUIStyle heldGuiCount;
        readonly RectTransform rootRect;
        readonly Font font;
        readonly Dictionary<ItemId,Sprite> icons=new Dictionary<ItemId,Sprite>();
        readonly List<InventorySlotView> views=new List<InventorySlotView>();
        RectTransform content,hud,menuButton,graphicsButton,modal,inventoryPanel,ghostLayer,ghost,craftingPanel,furnacePanel;
        RectTransform normalPanel,chestPanel,chestPlayerPanel;
        readonly RectTransform[] chestSections=new RectTransform[ChestState.MaxSections];
        Text chestTitle,chestCapacity,chestHeld,chestSplit,chestDrop;
        Image ghostIcon;
        Text ghostCount,heldLabel,title,craftLabel,status,hudTitle,splitLabel,dropLabel,combatWarning;
        Text furnaceStatus,igniteLabel;
        bool portrait;
        // One inventory gesture owns the finger until release. The held
        // item's position is independent from inventory/model refreshes.
        const int NoTouchPointer=int.MinValue;
        int touchPointer=NoTouchPointer;
        InventorySlotView touchSource;
        bool touchDragged,touchPickedUp,touchSplit,touchQuick,touchPositionKnown;
        bool touchStartedHeld,touchCanHold,touchHoldCommitted,touchDistribute;
        const float TouchHoldSeconds=.35f;
        float touchDownTime;
        Vector2 touchPosition;
        // A right-button-style sweep deposits only once per distinct cell.
        readonly HashSet<InventorySlotView> touchVisited=new HashSet<InventorySlotView>();
        bool IsMobileUI => Application.isMobilePlatform || global::MobileTouchControls.Active!=null;
        void ResetTouchGesture()
        {
            touchPointer=NoTouchPointer;
            touchSource=null;
            touchDragged=touchPickedUp=touchSplit=touchQuick=false;
            touchStartedHeld=touchCanHold=touchHoldCommitted=touchDistribute=false;
            touchVisited.Clear();
        }
        // Mouse uses one authoritative input path, independent of EventSystem's
        // click/drag threshold and pointer raycasts.
        internal bool UsesDesktopMouse => !IsMobileUI && Mouse.current!=null;
        InventorySlotView mousePickupSource;
        InventorySlotView mouseCraftSource;
        ItemId mouseCraftOutput;
        float mouseCraftDeadline;
        const float MouseCraftHoldSeconds=.35f;
        Vector2 mousePressPosition;
        bool mousePickup,mouseMoved,mousePressedOutside;
        int mouseReadyFrame;
        const float DragThreshold=10f;
        void ResetMouseGesture()
        {
            mousePickupSource=null;
            mouseCraftSource=null;
            mouseCraftOutput=ItemId.None;
            mousePickup=false;
            mouseMoved=false;
            mousePressedOutside=false;
        }
        float messageUntil,combatWarningUntil;
        string statusMessage="";
        bool statusDirty=true;
        // Reuse the existing centered pickup status text. Aggregate items
        // actually received by the inventory, not items created on death.
        const float PickupNoticeSeconds=4f;
        sealed class PickupNotice
        {
            internal ItemId item;
            internal int durability, amount;
            internal float expires;
        }
        readonly List<PickupNotice> pickupNotices=new List<PickupNotice>();
        const float Slot=64f, Gap=5f;
        static readonly Color PanelColor=new Color(.065f,.095f,.115f,.985f);
        static readonly Color Accent=new Color(.40f,.90f,.77f);
        static readonly Color Muted=new Color(.70f,.81f,.83f);
        static readonly Color ButtonColor=new Color(.16f,.25f,.28f);
        internal InventoryView(InventoryRuntime owner)
        {
            Owner=owner;
            font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            root=new GameObject("Unlimited Field Pack UI",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,owner.gameObject.scene);
            rootCanvas=root.GetComponent<Canvas>();rootCanvas.renderMode=RenderMode.ScreenSpaceOverlay;rootCanvas.sortingOrder=160;
            scaler=root.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
            rootRect=root.GetComponent<RectTransform>();
            if(!UnityEngine.Object.FindFirstObjectByType<EventSystem>()) {
                var e=new GameObject("Unlimited Inventory Event System",typeof(EventSystem));
                e.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(e,owner.gameObject.scene);
            }
            portrait=Screen.height>Screen.width;
            Rebuild();
        }
        internal void CheckOrientation()
        {
            bool p=Screen.height>Screen.width;
            if(p==portrait)return;
            portrait=p;Rebuild();
        }
        RectTransform Rect(Transform parent,string name,Vector2 anchor,Vector2 pivot,Vector2 size,Vector2 pos)
        {
            var g=new GameObject(name,typeof(RectTransform));var r=g.GetComponent<RectTransform>();
            r.SetParent(parent,false);r.anchorMin=r.anchorMax=anchor;r.pivot=pivot;r.sizeDelta=size;r.anchoredPosition=pos;
            return r;
        }
        RectTransform At(Transform parent,string name,float x,float y,float w,float h)
            =>Rect(parent,name,new Vector2(0,1),new Vector2(0,1),new Vector2(w,h),new Vector2(x,-y));
        RectTransform Stretch(Transform parent,string name)
        {
            var r=Rect(parent,name,Vector2.zero,Vector2.one*.5f,Vector2.zero,Vector2.zero);
            r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=r.offsetMax=Vector2.zero;return r;
        }
        Image Paint(RectTransform r,Color c,bool raycast=false)
        {
            var i=r.gameObject.AddComponent<Image>();i.color=c;i.raycastTarget=raycast;return i;
        }
        Text Label(RectTransform parent,string value,int fontSize,Color color,TextAnchor anchor=TextAnchor.MiddleLeft,bool bold=false)
        {
            var r=Stretch(parent,"Text");var t=r.gameObject.AddComponent<Text>();
            t.font=font;t.text=value;t.fontSize=fontSize;t.alignment=anchor;t.color=color;
            t.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;t.raycastTarget=false;
            t.horizontalOverflow=HorizontalWrapMode.Wrap;t.verticalOverflow=VerticalWrapMode.Truncate;
            return t;
        }
        Text Caption(Transform parent,string value,float x,float y,float w,float h,int fs,Color c,bool bold=false)
            =>Label(At(parent,value,x,y,w,h),value,fs,c,TextAnchor.MiddleLeft,bold);
        Text Button(RectTransform rect,string label,Action fn)
        {
            var bg=Paint(rect,ButtonColor,true);var b=rect.gameObject.AddComponent<UnityEngine.UI.Button>();b.targetGraphic=bg;
            var colors=b.colors;colors.normalColor=Color.white;colors.highlightedColor=new Color(.80f,1,.96f);
            colors.pressedColor=new Color(.60f,.88f,.80f);b.colors=colors;
            b.onClick.AddListener(()=>{
                // A second finger must not DROP or RETURN a stack that the
                // first finger is still dragging across the inventory.
                if(!UsesDesktopMouse && touchPointer!=NoTouchPointer)return;
                Owner.BlockTap();fn();
            });
            return Label(rect,label,17,Color.white,TextAnchor.MiddleCenter,true);
        }
        InventorySlotView Tile(Transform parent,int kind,int index,float x,float y,bool hudOnly=false,float visualSize=Slot)
        {
            var r=At(parent,"Slot "+kind+" "+index,x,y,Slot,Slot);
            r.localScale=Vector3.one*(visualSize/Slot);
            var slot=r.gameObject.AddComponent<InventorySlotView>();slot.View=this;slot.Kind=kind;slot.Index=index;slot.Hud=hudOnly;
            slot.Border=Paint(r,new Color(.30f,.40f,.43f),true);
            var inset=At(r,"Interior",3,3,Slot-6,Slot-6);
            slot.Fill=Paint(inset,new Color(.11f,.17f,.20f));
            var icon=At(r,"Icon",12,5,40,39);slot.Icon=Paint(icon,Color.white);
            slot.Icon.preserveAspect=true;slot.Icon.enabled=false;
            slot.KeyLabel=Label(At(r,"Key",5,2,18,15),kind==0&&index<9?(index+1).ToString():"",11,Muted,TextAnchor.UpperLeft);
            slot.Count=Label(At(r,"Amount",18,1,42,18),"",14,Color.white,TextAnchor.UpperRight,true);
            slot.DurabilityBar=Paint(At(r,"Durability",5,40,54,3),Accent);
            slot.NameLabel=Label(At(r,"Item",3,43,58,18),"",11,Color.white,TextAnchor.MiddleCenter);
            views.Add(slot);return slot;
        }
        void Rebuild()
        {
            if(content){content.gameObject.SetActive(false);UnityEngine.Object.Destroy(content.gameObject);}
            views.Clear();ResetTouchGesture();touchPositionKnown=false;
            chestPanel=null;chestPlayerPanel=null;
            Array.Clear(chestSections,0,chestSections.Length);
            scaler.referenceResolution=portrait?new Vector2(720,1280):new Vector2(1280,720);
            content=Stretch(rootRect,"Inventory layout");
            // Hotbar floats between the existing mobile movement and action buttons.
            hud=Rect(content,"Hotbar",new Vector2(.5f,portrait?1:0),new Vector2(.5f,portrait?1:0),
                new Vector2(9*(Slot+Gap)+12,Slot+38),new Vector2(0,portrait?-76:12));
            Paint(hud,new Color(.035f,.06f,.07f,.82f));
            hudTitle=Caption(hud,"",12,0,hud.sizeDelta.x-24,25,13,Accent,true);
            for(int i=0;i<9;i++)Tile(hud,0,i,8+i*(Slot+Gap),26,true);
            bool mobile=IsMobileUI;
            menuButton=Rect(content,"Open field pack",new Vector2(mobile?1:0,1),new Vector2(mobile?1:0,1),
                new Vector2(125,48),new Vector2(mobile?-16:16,-12));
            Button(menuButton,mobile?"PACK":"PACK [E]",Owner.Toggle);
            graphicsButton=null;
            if(mobile)
            {
                // Both buttons use identical anchors, safe spacing and Canvas
                // scaling. No independent IMGUI HUD button can cover PACK.
                graphicsButton=Rect(content,"Graphics button",Vector2.one,Vector2.one,
                    new Vector2(125,48),new Vector2(-155,-12));
                Button(graphicsButton,"GRAPHICS",Unlimited.Rendering.UnlimitedRenderScale.ToggleMenu);
            }

            status=Label(Rect(content,"Pickup status",new Vector2(.5f,.74f),new Vector2(.5f,.5f),
                new Vector2(500,44),Vector2.zero),"",19,Accent,TextAnchor.MiddleCenter,true);
            combatWarning=Label(Rect(content,"Combat warning",new Vector2(.5f,1),new Vector2(.5f,1),
                new Vector2(portrait?670:750,60),new Vector2(0,-40)),"",22,new Color(1f,.30f,.26f),TextAnchor.MiddleCenter,true);
            combatWarning.gameObject.SetActive(false);
            modal=Stretch(content,"Inventory modal");Paint(modal,new Color(.015f,.025f,.035f,.70f),true);
            modal.gameObject.AddComponent<InventoryDropBackground>().View=this;
            float pw=portrait?716:1210,ph=portrait?1100:620;
            var panel=Rect(modal,"Unlimited field pack",Vector2.one*.5f,Vector2.one*.5f,new Vector2(pw,ph),Vector2.zero);
            inventoryPanel=normalPanel=panel;
            Paint(panel,PanelColor,true);
            Paint(At(panel,"Accent line",0,0,pw,4),Accent);
            title=Caption(panel,"UNLIMITED  /  FIELD PACK",28,14,pw-140,40,26,Color.white,true);
            Caption(panel,"36 slots  ·  stack 64  ·  tools stack 1",30,56,pw-140,24,14,Muted);
            Button(At(panel,"Close",pw-84,19,60,38),"CLOSE",Owner.Close);

            float sx=portrait?85:108,sy=portrait?110:111;
            float armorX=portrait?12:29;
            Caption(panel,"ARMOR",armorX,sy-26,70,25,13,Accent,true);
            for(int i=0;i<4;i++)Tile(panel,4,i,armorX,sy+i*(Slot+Gap));
            Caption(panel,"BACKPACK",sx,sy-26,400,25,16,Accent,true);
            for(int i=0;i<27;i++)Tile(panel,0,i+9,sx+i%9*(Slot+Gap),sy+i/9*(Slot+Gap));
            float hotY=sy+3*(Slot+Gap)+37;
            Caption(panel,"HOTBAR",sx,hotY-27,420,25,16,Accent,true);
            for(int i=0;i<9;i++)Tile(panel,0,i,sx+i*(Slot+Gap),hotY);

            float cx=portrait?28:765,cy=portrait?445:111;
            craftingPanel=Stretch(panel,"Crafting controls");
            furnacePanel=Stretch(panel,"Furnace controls");
            craftLabel=Caption(craftingPanel,"HAND CRAFT / 2×2",cx,cy-32,400,28,18,Accent,true);
            for(int i=0;i<9;i++)Tile(craftingPanel,1,i,cx+i%3*(Slot+Gap),cy+i/3*(Slot+Gap));
            Caption(craftingPanel,"→",cx+216,cy+72,42,46,32,Accent,true);
            Tile(craftingPanel,2,0,cx+264,cy+69);
            Caption(craftingPanel,"RESULT",cx+250,cy+140,108,24,13,Muted,true);

            float tipsX=portrait?28:765,tipsY=portrait?690:340,tipsW=portrait?660:416;
            Caption(craftingPanel,"RECIPES",tipsX,tipsY,200,24,17,Accent,true);
            Button(At(craftingPanel,"Recipe page",tipsX+tipsW-145,tipsY-3,145,28),"TOOLS / BASIC",()=>{toolRecipes=!toolRecipes;RefreshRecipeTips();});
            recipeTips=Caption(craftingPanel,"",tipsX,tipsY+29,tipsW,portrait?153:152,15,Muted);
            RefreshRecipeTips();
            Caption(furnacePanel,"FURNACE / SMELTING",cx,cy-32,395,28,18,Accent,true);
            Caption(furnacePanel,"FIRE",cx,cy,190,23,16,Muted,true);
            Caption(furnacePanel,"LOG / COAL / PELT",cx+12,cy+26,210,19,13,Muted,true);
            Tile(furnacePanel,3,FurnaceState.Fuel,cx+65,cy+48);
            Caption(furnacePanel,"STICK + (LEAVES / PELT)",cx,cy+120,220,24,13,Muted,true);
            Tile(furnacePanel,3,FurnaceState.IgnitionA,cx+23,cy+150);
            Tile(furnacePanel,3,FurnaceState.IgnitionB,cx+107,cy+150);
            Caption(furnacePanel,"ORE / DUST",cx+253,cy+26,130,22,14,Muted,true);
            Tile(furnacePanel,3,FurnaceState.Ore,cx+253,cy+48);
            Caption(furnacePanel,"↓",cx+273,cy+112,40,34,25,Accent,true);
            Tile(furnacePanel,3,FurnaceState.Output,cx+253,cy+150);
            Caption(furnacePanel,"INGOT",cx+238,cy+218,140,22,13,Muted,true);
            igniteLabel=Button(At(furnacePanel,"Ignite",cx+12,cy+231,180,40),"IGNITE",Owner.IgniteFurnace);
            furnaceStatus=Caption(furnacePanel,"",cx,cy+279,390,48,16,Accent,true);
            Caption(furnacePanel,"Log / fox pelt: 20 s · Coal: 160 s\nBronze: 40 s · Iron: 120 s (stone furnace)\nIron furnace: 5x speed / same fuel per item",cx,cy+330,390,64,14,Muted);
            float by=portrait?999:557;
            splitLabel=Button(At(panel,"Split",28,by,150,43),mobile?"HALF / 1: OFF":"SPLIT / 1: OFF",()=>{SplitMode=!SplitMode;Refresh();});
            Button(At(panel,"Return",188,by,170,43),"RETURN INPUTS",Owner.ReturnInputs);
            Button(At(craftingPanel,"All",368,by,152,43),"CRAFT ALL",()=>Owner.Craft(true));
            dropLabel=Button(At(panel,"Drop",530,by,120,43),"DROP ALL",Owner.DropButton);
            heldLabel=Caption(panel,"Held: empty",portrait?28:34,portrait?965:490,portrait?624:620,32,17,Color.white,true);
            Caption(panel,mobile?"Tap: stack  •  Hold: half / 1  •  Hold + swipe: 1 per cell":"Q: drop 1  •  Ctrl+Q: drop stack  •  drag outside: drop stack",
                portrait?28:34,portrait?1051:523,portrait?624:620,30,14,Muted);
            
            status.rectTransform.SetAsLastSibling();combatWarning.rectTransform.SetAsLastSibling();
            statusDirty=true;
            RefreshStatus();
            // Touch devices keep a separate, non-interactive sorting layer.
            // Desktop draws the held stack directly in screen pixels (OnGUI),
            // independent of Canvas layout and pointer raycasts.
            ghostLayer=Stretch(content,"Held item overlay");
            var overlay=ghostLayer.gameObject.AddComponent<Canvas>();
            overlay.overrideSorting=true;
            overlay.sortingOrder=32000;
            ghost=Rect(ghostLayer,"Held item",Vector2.one*.5f,Vector2.one*.5f,new Vector2(53,53),Vector2.zero);
            ghostIcon=Paint(ghost,Color.white);ghostIcon.preserveAspect=true;
            // The held stack must never intercept slot clicks.
            var ghostGroup=ghost.gameObject.AddComponent<CanvasGroup>();
            ghostGroup.blocksRaycasts=false;ghostGroup.interactable=false;
            ghost.SetAsLastSibling();
            ghostCount=Label(At(ghost,"Held amount",0,30,53,20),"",14,Color.white,TextAnchor.MiddleRight,true);
            ghost.gameObject.SetActive(false);
            SetOpen(Owner.Opened);
        }
        // The storage layout is built lazily on the first chest interaction.
        // It reuses the same slot and pointer handling as the regular pack
        // and shows all 81 cells without scrolling or inaccessible hit targets.
        void EnsureChestPanel()
        {
            if(chestPanel)return;
            float pw=portrait?716:1210,ph=portrait?1190:652;
            chestPanel=Rect(modal,"Storage panel",Vector2.one*.5f,Vector2.one*.5f,new Vector2(pw,ph),Vector2.zero);
            Paint(chestPanel,PanelColor,true);
            Paint(At(chestPanel,"Accent line",0,0,pw,4),new Color(.82f,.60f,.32f));
            chestTitle=Caption(chestPanel,"CHEST",28,12,pw-140,40,26,Color.white,true);
            chestCapacity=Caption(chestPanel,"",30,52,pw-140,24,14,Muted);
            Button(At(chestPanel,"Close",pw-84,19,60,38),"CLOSE",Owner.Close);
            float size=portrait?64f:56f,step=size+4f;
            float cx=portrait?54:628,cy=86;
            for(int section=0;section<ChestState.MaxSections;section++)
            {
                var group=At(chestPanel,"Storage section "+(section+1),cx,cy+section*(3*step+6),9*step-4,3*step-4);
                chestSections[section]=group;
                Paint(At(group,"Section divider",-10,0,3,3*step-4),new Color(.65f,.43f,.22f));
                for(int i=0;i<ChestState.SlotsPerSection;i++)
                    Tile(group,5,section*ChestState.SlotsPerSection+i,i%9*step,i/9*step,false,size);
            }
            if(!portrait)Paint(At(chestPanel,"Column separator",605,85,2,547),new Color(.25f,.36f,.38f));
            chestPlayerPanel=At(chestPanel,"Player inventory",portrait?0:30,portrait?731:100,portrait?716:550,portrait?459:548);
            float sx=portrait?54:0,sy=29;
            Caption(chestPlayerPanel,"BACKPACK",sx,0,400,25,16,Accent,true);
            for(int i=0;i<27;i++)Tile(chestPlayerPanel,0,i+9,sx+i%9*step,sy+i/9*step,false,size);
            float hotY=portrait?265:246;
            Caption(chestPlayerPanel,"HOTBAR",sx,hotY-27,400,25,16,Accent,true);
            for(int i=0;i<9;i++)Tile(chestPlayerPanel,0,i,sx+i*step,hotY,false,size);
            chestHeld=Caption(chestPlayerPanel,"Held: empty",sx,portrait?337:318,portrait?608:550,32,17,Color.white,true);
            float by=portrait?376:362;
            chestSplit=Button(At(chestPlayerPanel,"Split",sx,by,150,43),IsMobileUI?"HALF / 1: OFF":"SPLIT / 1: OFF",()=>{SplitMode=!SplitMode;Refresh();});
            Button(At(chestPlayerPanel,"Return",sx+159,by,170,43),"RETURN HELD",Owner.ReturnInputs);
            chestDrop=Button(At(chestPlayerPanel,"Drop",sx+339,by,128,43),"DROP ALL",Owner.DropButton);
            Caption(chestPlayerPanel,IsMobileUI?"Tap: stack  •  Hold: half / 1  •  Hold + swipe: 1 per cell":"Shift+click: transfer  •  Right click: split  •  Q: drop 1\nCtrl+Q: drop stack  •  Esc / E: close",
                sx,by+55,portrait?608:550,portrait?30:64,14,Muted);
        }
        void UpdateChestPanel(ChestRowInventory chest)
        {
            if(chest==null){
                if(chestPanel)chestPanel.gameObject.SetActive(false);
                normalPanel.gameObject.SetActive(true);inventoryPanel=normalPanel;
                return;
            }
            EnsureChestPanel();
            normalPanel.gameObject.SetActive(false);chestPanel.gameObject.SetActive(true);inventoryPanel=chestPanel;
            int count=chest.SectionCount;
            chestTitle.text="UNLIMITED  /  "+(count==1?"CHEST":count==2?"DOUBLE CHEST":"TRIPLE CHEST");
            chestCapacity.text=chest.Count+" storage slots  ·  "+count+(count==1?" section":" sections")+"  ·  stack 64";
            for(int i=0;i<chestSections.Length;i++)chestSections[i].gameObject.SetActive(i<count);
            if(portrait){
                float reduction=(ChestState.MaxSections-count)*210f;
                chestPanel.sizeDelta=new Vector2(716,1190-reduction);
                chestPlayerPanel.anchoredPosition=new Vector2(0,-(731-reduction));
            }
        }
        internal void SetOpen(bool open)
        {
            ResetMouseGesture();
            ResetTouchGesture();
            touchPositionKnown=false;
            // Do not interpret the same mouse press that opened the pack as
            // a slot click. The next new press is handled normally.
            mouseReadyFrame=Time.frameCount+1;
            modal.gameObject.SetActive(open);hud.gameObject.SetActive(!open);menuButton.gameObject.SetActive(!open);
            if(graphicsButton)graphicsButton.gameObject.SetActive(!open);
            if(open && IsMobileUI)Unlimited.Rendering.UnlimitedRenderScale.HideMenu();
            if(!open){SplitMode=false;ghost.gameObject.SetActive(false);}
            var controls=global::MobileTouchControls.Active;
            if(controls)controls.SetInventoryOpen(open);
            Refresh();
        }
        internal void Refresh()
        {
            if(!content)return;
            var m=Owner.Model;
            var furnace=Owner.ActiveFurnace;
            var chest=Owner.ActiveChest;
            UpdateChestPanel(chest);
            craftingPanel.gameObject.SetActive(furnace==null);
            furnacePanel.gameObject.SetActive(furnace!=null);
            title.text=furnace==null?"UNLIMITED  /  FIELD PACK":furnace.ironFurnace?"UNLIMITED  /  IRON FURNACE":"UNLIMITED  /  FURNACE";
            if(furnace!=null){
                furnaceStatus.text=furnace.Status;
                igniteLabel.text=furnace.Lit?"LIT":"IGNITE";
                igniteLabel.color=furnace.CanIgnite||furnace.Lit?Accent:Color.white;
            }
            var recipe=RecipeBook.Match(m.craft,Owner.CraftWidth);
            foreach(var s in views)
            {
                if(!s||!s.gameObject.activeInHierarchy)continue;
                if(s.Kind==5){if(chest!=null)s.Render(chest.Get(s.Index),false,false);}
                else if(s.Kind==0)s.Render(m.slots[s.Index],m.selected==s.Index,false);
                else if(s.Kind==1)s.Render(m.craft[s.Index],false,
                    s.Index%3>=Owner.CraftWidth||s.Index/3>=Owner.CraftWidth);
                else if(s.Kind==2)s.Render(recipe==null?default:recipe.output,false,false);
                else if(s.Kind==4)s.Render(m.armor[s.Index],false,false);
                else if(s.Kind==3 && furnace!=null)s.Render(furnace.slots[s.Index],false,false);
            }
            var selected=m.slots[m.selected];
            hudTitle.text=selected.Empty?"EMPTY HAND  ·  HOLD LMB: MINE  ·  G: GRID":
                ItemCatalog.Name(selected.item).ToUpperInvariant()+(ItemCatalog.MaxDurability(selected.item)>0?"  "+selected.Durability.ToString():"  ×"+selected.amount)+
                (ItemCatalog.IsStaff(selected.item)?"  ·  HOLD LMB: FIREBALL":selected.item==ItemId.HealSlice?((Application.isMobilePlatform || global::MobileTouchControls.Active!=null)?"  ·  TAP: EAT (+"+ItemCatalog.HealingOintmentHp+" HP)":"  ·  RMB: EAT (+"+ItemCatalog.HealingOintmentHp+" HP)"):ItemCatalog.IsTool(selected.item)?"  ·  HOLD LMB: USE TOOL":selected.item==ItemId.WoodenChest?"   ·  RMB: PLACE  ·  SHIFT+RMB: EXTEND ROW":ItemCatalog.Placeable(selected.item)?"   ·  RMB: BUILD  ·  HOLD LMB: MINE":"  ·  CRAFT INGREDIENT");
            craftLabel.text=Owner.CraftWidth==3?"WORKBENCH / 3×3":"HAND CRAFT / 2×2";
            heldLabel.text=m.held.Empty?"Held: empty":"Held: "+ItemCatalog.Name(m.held.item)+(ItemCatalog.MaxDurability(m.held.item)>0?" "+m.held.Durability.ToString():" ×"+m.held.amount);
            dropLabel.text=SplitMode?"DROP 1":"DROP ALL";
            splitLabel.text=(IsMobileUI?"HALF / 1: ":"SPLIT / 1: ")+(SplitMode?"ON":"OFF");
            splitLabel.color=IsMobileUI&&SplitMode?Accent:Color.white;
            if(chest!=null){
                chestHeld.text=heldLabel.text;
                chestSplit.text=splitLabel.text;chestSplit.color=splitLabel.color;
                chestDrop.text=dropLabel.text;
            }
            RefreshHeldDisplay();
        }
        void RefreshHeldDisplay()
        {
            if(!Owner.Opened || Owner.Model.held.Empty)
            {
                ghost.gameObject.SetActive(false);
                return;
            }
            if(UsesDesktopMouse)
            {
                // No duplicate icon: the desktop renderer is DrawDesktopHeld.
                ghost.gameObject.SetActive(false);
                return;
            }
            var stack=Owner.Model.held;
            var sprite=IconFor(stack.item);
            if(ghostIcon.sprite!=sprite)ghostIcon.sprite=sprite;
            ghostIcon.enabled=true;
            ghostIcon.color=Color.white;
            bool durable=ItemCatalog.MaxDurability(stack.item)>0;
            ghostCount.resizeTextForBestFit=false;ghostCount.fontSize=14;
            string count=durable?stack.Durability.ToString():stack.amount==1?"":stack.amount.ToString();
            if(ghostCount.text!=count)ghostCount.text=count;
            // Never park an item in the bottom "Held" strip. Keep the last
            // real touch point on screen, including after an idle refresh.
            // A saved held stack with no touch yet appears near the header.
            if(!touchPositionKnown)
            {
                touchPosition=new Vector2(Screen.width*.5f,Screen.height*.90f);
                touchPositionKnown=true;
            }
            PositionTouchGhost();
        }
        // Called only from InventoryRuntime.OnGUI. A repaint-only overlay
        // has no input handlers and cannot consume a click or intercept a slot.
        internal void DrawDesktopHeld()
        {
            if(!Owner.Opened || !UsesDesktopMouse || Owner.Model.held.Empty ||
                Event.current==null || Event.current.type!=EventType.Repaint)return;
            var stack=Owner.Model.held;
            var sprite=IconFor(stack.item);
            if(!sprite || !sprite.texture)return;

            Vector2 screen=Mouse.current.position.ReadValue();
            float scale=Mathf.Max(.5f,rootCanvas.scaleFactor);
            float size=53f*scale;
            var rect=new UnityEngine.Rect(screen.x-size*.5f,Screen.height-screen.y-size*.5f,size,size);
            Color oldColor=GUI.color;
            Matrix4x4 oldMatrix=GUI.matrix;
            int oldDepth=GUI.depth;
            try
            {
                GUI.matrix=Matrix4x4.identity;
                GUI.depth=-10000;
                GUI.color=Color.white;
                GUI.DrawTexture(rect,sprite.texture,ScaleMode.ScaleToFit,true);
                string count=ItemCatalog.MaxDurability(stack.item)>0?stack.Durability.ToString():
                    stack.amount>1?stack.amount.ToString():"";
                if(count.Length>0)
                {
                    if(heldGuiCount==null)heldGuiCount=new GUIStyle(GUI.skin.label){
                        font=font,alignment=TextAnchor.LowerRight,fontStyle=FontStyle.Bold,
                        clipping=TextClipping.Overflow,padding=new RectOffset(0,0,0,0)
                    };
                    heldGuiCount.fontSize=Mathf.Max(8,Mathf.RoundToInt(15f*scale));
                    heldGuiCount.normal.textColor=Color.black;
                    GUI.Label(new UnityEngine.Rect(rect.x+1,rect.y+1,rect.width,rect.height),count,heldGuiCount);
                    heldGuiCount.normal.textColor=Color.white;
                    GUI.Label(rect,count,heldGuiCount);
                }
            }
            finally { GUI.depth=oldDepth;GUI.matrix=oldMatrix;GUI.color=oldColor; }
        }
        internal void Message(string text)
        {
            statusMessage=text??"";messageUntil=Time.unscaledTime+2.5f;
            statusDirty=true;RefreshStatus();
        }
        internal void RecordPickup(ItemId item,int amount,int durability)
        {
            if(amount<=0 || !ItemCatalog.Valid(item))return;
            float now=Time.unscaledTime;
            ExpirePickups(now);
            int value=ItemCatalog.MaxDurability(item)>0?durability:0;
            PickupNotice notice=null;
            foreach(var entry in pickupNotices)
                if(entry.item==item && entry.durability==value){notice=entry;break;}
            if(notice==null)
            {
                notice=new PickupNotice{item=item,durability=value};
                pickupNotices.Add(notice);
            }
            notice.amount+=amount;
            // Keep the whole recent pickup batch on screen while collecting
            // several drops in sequence, including shell + blade from a mantis.
            foreach(var entry in pickupNotices)entry.expires=now+PickupNoticeSeconds;
            statusDirty=true;
        }
        void ExpirePickups(float now)
        {
            for(int i=pickupNotices.Count-1;i>=0;i--)
                if(now>=pickupNotices[i].expires)
                {pickupNotices.RemoveAt(i);statusDirty=true;}
        }
        void RefreshStatus()
        {
            if(!status)return;
            float now=Time.unscaledTime;
            ExpirePickups(now);
            if(statusMessage.Length>0 && now>=messageUntil)
            {statusMessage="";statusDirty=true;}
            if(!statusDirty)return;
            statusDirty=false;
            var lines=new System.Text.StringBuilder();
            foreach(var entry in pickupNotices)
            {
                if(lines.Length>0)lines.Append('\n');
                lines.Append("+").Append(entry.amount).Append(" ").Append(ItemCatalog.Name(entry.item));
                if(ItemCatalog.MaxDurability(entry.item)>0)lines.Append("  ").Append(entry.durability);
            }
            // Ordinary build/inventory messages still use this same place
            // but cannot overwrite a list of items that were just collected.
            if(statusMessage.Length>0)
            {
                if(lines.Length>0)lines.Append('\n');
                lines.Append(statusMessage);
            }
            status.text=lines.ToString();
            var parent=(RectTransform)status.transform.parent;
            // Grow the original text area downwards from the same top edge;
            // no extra panel, header, image or background is created.
            float height=Mathf.Max(44f,status.preferredHeight+12f);
            parent.sizeDelta=new Vector2(parent.sizeDelta.x,height);
            parent.anchoredPosition=new Vector2(0f,(44f-height)*.5f);
            status.gameObject.SetActive(lines.Length>0);
        }
        internal void CombatWarning(string message)
        {
            if(!combatWarning)return;
            combatWarning.text=message;combatWarningUntil=Time.unscaledTime+2.5f;
            combatWarning.gameObject.SetActive(true);
        }
        internal bool OutsidePanel(Vector2 screen) => Owner.Opened && inventoryPanel &&
            !RectTransformUtility.RectangleContainsScreenPoint(inventoryPanel,screen,null);
        internal InventorySlotView HoveredInventorySlot()
        {
            if(!Owner.Opened||Mouse.current==null)return null;
            var pos=Mouse.current.position.ReadValue();
            foreach(var slot in views)
                if(slot && slot.gameObject.activeInHierarchy && !slot.Hud && (slot.Kind==0||slot.Kind==1||slot.Kind==5) &&
                    RectTransformUtility.RectangleContainsScreenPoint((RectTransform)slot.transform,pos,null))return slot;
            return null;
        }
        internal void Tick()
        {
            if(combatWarning && Time.unscaledTime>combatWarningUntil)combatWarning.gameObject.SetActive(false);
            RefreshStatus();
            if(!Owner.Opened)return;
            if(!Application.isFocused)ResetTouchGesture();
            if(UsesDesktopMouse)ProcessDesktopMouse();
            else TryCommitTouchHold();
            // Never rely on a slot's PointerClick/OnDrag to show a held stack.
            // The model is the only source of truth, including crafting, armor,
            // quick transfers and held items loaded from a save.
            RefreshHeldDisplay();
        }
        void ProcessDesktopMouse()
        {
            var mouse=Mouse.current;
            if(mouse==null || Time.frameCount<mouseReadyFrame || Unlimited.RuntimePerformance.IsOpen || !Application.isFocused)
            {
                ResetMouseGesture();
                return;
            }
            Vector2 pos=mouse.position.ReadValue();
            var keyboard=Keyboard.current;
            bool quick=keyboard!=null && (keyboard.leftShiftKey.isPressed||keyboard.rightShiftKey.isPressed);
            if(mouse.leftButton.wasPressedThisFrame)
            {
                ResetMouseGesture();
                mousePressPosition=pos;
                var slot=SlotAt(pos,true);
                if(slot)
                {
                    var before=Owner.Model.held;
                    bool wasEmpty=before.Empty;
                    slot.Activate(SplitMode,quick);
                    var after=Owner.Model.held;
                    // Keep the ordinary click (exactly one recipe). Only
                    // a successful non-shift result pickup arms the hold.
                    // Releasing early or leaving the tile cancels the batch.
                    if(slot.Kind==2 && !quick && !after.Empty &&
                        (wasEmpty || (before.item==after.item && after.amount>before.amount)))
                    {
                        mouseCraftSource=slot;
                        mouseCraftOutput=after.item;
                        mouseCraftDeadline=Time.unscaledTime+MouseCraftHoldSeconds;
                    }
                    // A new pickup is committed once, on press. A release in
                    // the same slot (even after moving) must never undo it.
                    if(wasEmpty && !quick && !Owner.Model.held.Empty)
                    {
                        mousePickup=true;
                        mousePickupSource=slot;
                    }
                }
                else mousePressedOutside=OutsidePanel(pos);
            }
            if(mouse.rightButton.wasPressedThisFrame)
            {
                ResetMouseGesture();
                var slot=SlotAt(pos,true);
                if(slot)slot.Activate(true,quick);
                else if(OutsidePanel(pos))Owner.DropHeld(false);
            }
            // Commit at most one bounded batch, not one recipe per frame.
            // The normal release/drag path remains authoritative for moving
            // the crafted stack to another slot.
            if(mouseCraftSource)
            {
                if(!mouseCraftSource.gameObject.activeInHierarchy ||
                    !RectTransformUtility.RectangleContainsScreenPoint((RectTransform)mouseCraftSource.transform,pos,null) ||
                    Owner.Model.held.Empty || Owner.Model.held.item!=mouseCraftOutput ||
                    (!mouse.leftButton.isPressed && !mouse.leftButton.wasReleasedThisFrame))
                    mouseCraftSource=null;
                else if(Time.unscaledTime>=mouseCraftDeadline)
                {
                    var output=mouseCraftOutput;
                    mouseCraftSource=null;
                    Owner.CraftHeldStack(output);
                }
            }
            if(mousePickup)
            {
                float threshold=DragThreshold*rootCanvas.scaleFactor;
                if((pos-mousePressPosition).sqrMagnitude>=threshold*threshold)mouseMoved=true;
            }
            if(mouse.leftButton.wasReleasedThisFrame)
            {
                if(mousePickup && mouseMoved && !Owner.Model.held.Empty)
                {
                    var destination=SlotAt(pos,false);
                    if(destination && destination!=mousePickupSource)destination.Activate(false,false);
                    else if(OutsidePanel(pos))Owner.DropHeld(!SplitMode);
                }
                else if(mousePressedOutside && OutsidePanel(pos))Owner.DropHeld(!SplitMode);
                ResetMouseGesture();
            }
        }
        internal bool PointerOverHud()
        {
            if(Owner.Opened||IsMobileUI||Cursor.lockState==CursorLockMode.Locked||Mouse.current==null)return false;
            Vector2 p=Mouse.current.position.ReadValue();
            return RectTransformUtility.RectangleContainsScreenPoint(hud,p,null)
                || RectTransformUtility.RectangleContainsScreenPoint(menuButton,p,null);
        }
        void RememberTouchPosition(Vector2 screen)
        {
            touchPosition=screen;
            touchPositionKnown=true;
            if(!Owner.Model.held.Empty)PositionTouchGhost();
        }
        void PositionTouchGhost()
        {
            if(!Owner.Opened || Owner.Model.held.Empty || UsesDesktopMouse)
            {
                if(ghost.gameObject.activeSelf)ghost.gameObject.SetActive(false);
                return;
            }
            // Overlay canvas uses bottom-left screen coordinates; RectTransformUtility
            // converts them once into the scaled canvas's centered local space.
            if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(ghostLayer,touchPosition,null,out Vector2 p))return;
            // Lift the held icon just above the fingertip so the destination
            // square, item count and recipe are not hidden by the finger.
            // Hit tests keep using the actual finger, never this visual offset.
            p.y+=40f;
            var bounds=ghostLayer.rect;
            float margin=28f;
            p.x=Mathf.Clamp(p.x,bounds.xMin+margin,bounds.xMax-margin);
            p.y=Mathf.Clamp(p.y,bounds.yMin+margin,bounds.yMax-margin);
            if(ghost.anchoredPosition!=p)ghost.anchoredPosition=p;
            if(!ghost.gameObject.activeSelf)ghost.gameObject.SetActive(true);
        }
        bool OwnsTouch(PointerEventData e) => Owner.Opened && !UsesDesktopMouse &&
            touchPointer==e.pointerId;
        internal void TouchDown(InventorySlotView source,PointerEventData e)
        {
            if(!Owner.Opened || UsesDesktopMouse || touchPointer!=NoTouchPointer ||
                e.button==PointerEventData.InputButton.Middle)return;
            ResetTouchGesture();
            touchPointer=e.pointerId;
            touchSource=source;
            touchStartedHeld=!Owner.Model.held.Empty;
            touchCanHold=e.button==PointerEventData.InputButton.Left;
            touchDownTime=Time.unscaledTime;
            touchSplit=SplitMode||e.button==PointerEventData.InputButton.Right;
            var keyboard=Keyboard.current;
            touchQuick=keyboard!=null&&(keyboard.leftShiftKey.isPressed||keyboard.rightShiftKey.isPressed);
            RememberTouchPosition(e.position);
            Owner.BlockTap();
        }
        // A deliberate touch hold is the mobile equivalent of desktop RMB:
        // empty hand -> take half; held stack -> place one.
        // Trigger while the finger is still down (and on release as a fallback
        // if a slow frame missed the threshold). Never wait for PointerClick.
        void TryCommitTouchHold()
        {
            if(!Owner.Opened || UsesDesktopMouse || touchPointer==NoTouchPointer ||
                !touchCanHold || touchDragged || touchHoldCommitted ||
                Time.unscaledTime-touchDownTime<TouchHoldSeconds)return;
            touchHoldCommitted=true;
            if(touchStartedHeld)
            {
                touchDistribute=true;
                PlaceTouchSingle(touchSource);
            }
            else if(touchSource && touchSource.gameObject.activeInHierarchy && Owner.Model.held.Empty)
            {
                touchSource.Activate(true,false);
                touchPickedUp=!Owner.Model.held.Empty;
            }
            RefreshHeldDisplay();
        }
        void PlaceTouchSingle(InventorySlotView slot)
        {
            if(!slot || slot.Hud || !slot.gameObject.activeInHierarchy || Owner.Model.held.Empty)return;
            // Only deposit into storage/input slots. RESULT and furnace OUTPUT
            // can take more items into the hand; armor can swap an entire item.
            // Those are valid for ordinary taps, not a one-per-cell sweep.
            if(slot.Kind==2 || slot.Kind==4 ||
                (slot.Kind==3 && slot.Index==FurnaceState.Output))return;
            if(!touchVisited.Add(slot))return;
            slot.Activate(true,false);
        }
        void DistributeTouchStroke(Vector2 from,Vector2 to)
        {
            if(Owner.Model.held.Empty)return;
            // Sample the path at less than half a scaled slot width so a fast
            // swipe visits the cells crossed between two input events as well.
            float step=Mathf.Max(8f,Slot*rootCanvas.scaleFactor*.35f);
            int n=Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(from,to)/step),1,64);
            for(int i=1;i<=n && !Owner.Model.held.Empty;i++)
                PlaceTouchSingle(SlotAt(Vector2.Lerp(from,to,(float)i/n)));
        }
        internal void TouchBeginDrag(PointerEventData e)
        {
            if(!OwnsTouch(e) || touchDragged || e.button!=PointerEventData.InputButton.Left)return;
            TryCommitTouchHold();
            touchDragged=true;
            var previous=touchPosition;
            RememberTouchPosition(e.position);
            if(touchStartedHeld)
            {
                // Either hold before moving, or use the optional persistent
                // SPLIT / 1 toggle for repeated rapid single-item sweeps.
                if(touchSplit)touchDistribute=true;
                if(touchDistribute)
                {
                    PlaceTouchSingle(touchSource);
                    DistributeTouchStroke(previous,e.position);
                }
            }
            else if(!touchHoldCommitted && Owner.Model.held.Empty &&
                touchSource && touchSource.gameObject.activeInHierarchy)
            {
                touchSource.Activate(touchSplit,false);
                touchPickedUp=!Owner.Model.held.Empty;
            }
            e.eligibleForClick=false;
        }
        internal void TouchDrag(PointerEventData e)
        {
            if(!OwnsTouch(e) || !touchDragged)return;
            var previous=touchPosition;
            RememberTouchPosition(e.position);
            if(touchDistribute)DistributeTouchStroke(previous,e.position);
        }
        internal void TouchUp(PointerEventData e)
        {
            if(!OwnsTouch(e))return;
            // A finger released on another slot before Unity's drag threshold
            // callback must not activate a long hold on the initial slot.
            if(!touchDragged && SlotAt(e.position,true)==touchSource)
                TryCommitTouchHold();
            var previous=touchPosition;
            RememberTouchPosition(e.position);
            var source=touchSource;
            var destination=SlotAt(e.position,!touchDragged);
            bool wasDrag=touchDragged, pickedUp=touchPickedUp, split=touchSplit, quick=touchQuick;
            bool heldLong=touchHoldCommitted, distribute=touchDistribute;
            if(distribute && wasDrag)DistributeTouchStroke(previous,e.position);
            // PointerUp and EndDrag may both report the same release.
            // Invalidate ownership before doing any ordinary slot operation.
            ResetTouchGesture();
            e.eligibleForClick=false;
            if(!distribute)
            {
                if(wasDrag)
                {
                    if(!Owner.Model.held.Empty && destination &&
                        !(pickedUp && destination==source))
                    {
                        // Hold-to-pickup takes half, then a drag can move that
                        // half as a whole. A deliberate SPLIT toggle still
                        // places one upon an ordinary drag release.
                        destination.Activate(split&&!heldLong,false);
                    }
                }
                else if(!heldLong && source && destination==source)
                {
                    source.Activate(split,quick);
                }
            }
            // Gap, outside and invalid destinations retain the held items.
            // Only the explicit DROP button throws a mobile inventory stack.
            RefreshHeldDisplay();
        }
        internal InventorySlotView SlotAt(Vector2 pos,bool includeResult=false){
            foreach(var slot in views)
                if(slot && slot.gameObject.activeInHierarchy && !slot.Hud && (includeResult||slot.Kind!=2) &&
                    RectTransformUtility.RectangleContainsScreenPoint((RectTransform)slot.transform,pos,null))return slot;
            return null;
        }
        Text recipeTips;
        bool toolRecipes;
        void RefreshRecipeTips()
        {
            if(!recipeTips)return;
            recipeTips.text=toolRecipes?
                "F = Flint / Mist / Bloodstone ingot / Crab claw / Bronze ingot / Iron ingot; T = Stick\nPickaxe: FFF / .T. / .T.\nAxe: FF / FT / .T   (mirrored too)\nShovel: F / T / T\nHoe: FF / .T / .T   (mirrored too)\nSword: F / F / T":
                "Log → 4 Planks\n2 vertical Planks → 4 Sticks\n2×2 Planks → Workbench\nBench: PPP / P·P / PPP → Chest\n2×2 Stone / Gravel → 4 Bricks / Aggregate\nBench: SSS / P·P / SSS → Reinforced\nBench: PTP / PTP → Wood lattice\nBench: SSS / S·S / SSS → Furnace (8 iron ingots → Iron furnace)\nIron ore → Iron ingot (smelt)\n9 Bloodstone piles → 1 dust (smelt)\n3 Copper dust + 1 Tin dust → 4 Bronze dust (smelt)\nJelly slice + leaves (any cells) → Healing ointment (+300 HP)\n9 Ophanim essence → Ophanim stone\nOphanim staff: Stone / Stick / Stick\nBeetle shell: armor patterns\nBench: Mantis blade / Mantis blade / Stick (vertical) → Mantis sword";
        }
        internal Sprite IconFor(ItemId id)
        {
            if(icons.TryGetValue(id,out var sprite))return sprite;
            if(id==ItemId.FoxPelt)
            {
                sprite=CreateFoxPeltIcon();
                icons[id]=sprite;
                return sprite;
            }
            if(BloodstoneDustVisual.IsDust(id))
            {
                sprite=BloodstoneDustVisual.CreateIcon(id);
                if(sprite){icons[id]=sprite;return sprite;}
            }
            if(id==ItemId.CopperDust || id==ItemId.TinDust || id==ItemId.BronzeDust)
            {
                sprite=CreateMineralPowderIcon(id);
                icons[id]=sprite;
                return sprite;
            }
            const int n=48;
            var tex=new Texture2D(n,n,TextureFormat.RGBA32,false){name="Unlimited icon "+id,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            var colors=new Color32[n*n];Color baseColor=ItemCatalog.Tint(id);
            bool tool=ItemCatalog.IsTool(id);
            Vector2[] head=null;
            switch(ItemCatalog.ToolShape(id)) {
                case ItemId.OphanimStaff: head=new[]{new Vector2(25,32),new Vector2(30,43),new Vector2(39,45),new Vector2(45,36),new Vector2(41,28),new Vector2(33,27)};break;
                case ItemId.FlintPickaxe: head=new[]{new Vector2(12,34),new Vector2(21,43),new Vector2(33,42),new Vector2(42,32),new Vector2(44,21),new Vector2(37,27),new Vector2(32,35),new Vector2(23,37)};break;
                case ItemId.FlintAxe: head=new[]{new Vector2(20,39),new Vector2(30,43),new Vector2(42,35),new Vector2(39,23),new Vector2(31,25),new Vector2(25,33),new Vector2(19,31)};break;
                case ItemId.FlintShovel: head=new[]{new Vector2(22,32),new Vector2(30,42),new Vector2(41,41),new Vector2(43,30),new Vector2(33,22),new Vector2(26,25)};break;
                case ItemId.FlintHoe: head=new[]{new Vector2(23,39),new Vector2(31,43),new Vector2(42,32),new Vector2(42,22),new Vector2(35,25),new Vector2(29,34),new Vector2(24,33)};break;
                case ItemId.FlintSword: head=new[]{new Vector2(17,23),new Vector2(34,40),new Vector2(43,44),new Vector2(40,33),new Vector2(24,16)};break;
            }
            var claw=new[]{new Vector2(8,5),new Vector2(17,5),new Vector2(23,12),new Vector2(32,15),
                new Vector2(40,21),new Vector2(44,31),new Vector2(41,42),new Vector2(37,44),
                new Vector2(37,32),new Vector2(29,25),new Vector2(23,27),new Vector2(26,35),
                new Vector2(33,42),new Vector2(26,44),new Vector2(15,38),new Vector2(11,29),
                new Vector2(13,18),new Vector2(7,13)};
            // Hooked, chitinous mantis cutting limb: narrow root, sweeping
            // edge and pale sharpened tip, clearly distinct from an ingot.
            var mantis=new[]{new Vector2(11,7),new Vector2(19,5),new Vector2(26,13),
                new Vector2(32,23),new Vector2(36,35),new Vector2(43,45),
                new Vector2(32,41),new Vector2(25,34),new Vector2(22,25),
                new Vector2(13,19),new Vector2(8,12)};
            if(id==ItemId.MantisSword)head=new[]{new Vector2(17,23),new Vector2(24,17),new Vector2(34,25),
                new Vector2(40,35),new Vector2(45,46),new Vector2(35,42),new Vector2(27,34),new Vector2(23,28)};
            var flint=new[]{new Vector2(6,17),new Vector2(13,34),new Vector2(29,41),new Vector2(42,28),new Vector2(35,10),new Vector2(18,6)};
            var top=new[]{new Vector2(5,29),new Vector2(24,41),new Vector2(43,29),new Vector2(24,17)};
            var left=new[]{new Vector2(5,29),new Vector2(24,17),new Vector2(24,3),new Vector2(5,15)};
            var right=new[]{new Vector2(24,17),new Vector2(43,29),new Vector2(43,15),new Vector2(24,3)};
            for(int y=0;y<n;y++)for(int x=0;x<n;x++){
                var p=new Vector2(x+.5f,y+.5f);
                float shade=0;
                Color pixelBase=baseColor;
                if(ItemCatalog.IsArmor(id)) {
                    float ax=Mathf.Abs(x-24); int k=ItemCatalog.ArmorSlot(id);
                    bool inside=k==0?(ax<15 && y>15 && y<39 && !(y<24 && ax<9)):k==1?(y>8 && y<40 && ax<(y>29?20:13)):k==2?(y>5 && y<40 && ax<16 && (y>25||ax>3)):(y>6 && y<31 && ax<18 && ax>3);
                    if(inside)shade=.7f+.4f*y/48f;
                } else if(tool) {
                    if(DistanceSegment(p,new Vector2(8,7),new Vector2(32,33))<2.8f) {
                        pixelBase=new Color(.57f,.36f,.16f);shade=1f;
                    }
                    if(ItemCatalog.ToolShape(id)==ItemId.FlintSword&&DistanceSegment(p,new Vector2(13,29),new Vector2(29,13))<2.5f) {
                        pixelBase=new Color(.62f,.43f,.22f);shade=1f;
                    }
                    if(head!=null&&InPolygon(p,head)) {
                        pixelBase=baseColor;shade=p.x+p.y>63?1.15f:.78f;
                    }
                }else if(id==ItemId.MantisBlade) {
                    if(InPolygon(p,mantis)){
                        float ridge=Mathf.Abs(p.x-(13f+.55f*(p.y-7f)));
                        shade=.65f+.43f*Mathf.Clamp01(1f-ridge/9f);
                        if(p.x>13f+.65f*(p.y-7f))pixelBase=new Color(.79f,.87f,.47f);
                    }
                }else if(id==ItemId.BeetleShell) {
                    float dx=(p.x-24f)/16f,dy=(p.y-24f)/20f;
                    if(dx*dx+dy*dy<1f) {
                        shade=.60f+.58f*Mathf.Sqrt(Mathf.Max(0,1-dx*dx-dy*dy));
                        if(Mathf.Abs(dx)<.05f || Mathf.Abs(Mathf.Repeat((y+x*.15f)/8f,1f)-.5f)<.06f)shade*=.61f;
                    }
                }else if(id==ItemId.JellySlice || id==ItemId.HealSlice) {
                    float dx=(p.x-24f)/17f,dy=(p.y-23f)/12f;
                    if(dx*dx+dy*dy<1f) {
                        shade=.65f+.47f*Mathf.Clamp01((p.y-10)/24f);
                        if((p-new Vector2(16,28)).sqrMagnitude<13f)pixelBase=Color.white;
                        if(id==ItemId.HealSlice && ((Mathf.Abs(x-24)<2&&Mathf.Abs(y-23)<7)||(Mathf.Abs(y-23)<2&&Mathf.Abs(x-24)<7)))pixelBase=Color.white;
                    }
                }else if(id==ItemId.OphanimEssence || id==ItemId.OphanimStone) {
                    float dx=Mathf.Abs(p.x-24f),dy=Mathf.Abs(p.y-24f);
                    if(id==ItemId.OphanimEssence?dx+dy*.65f<10f:dx/15f+dy/19f<1f) {
                        shade=p.x+p.y>49?1.2f:.78f;
                        if(dx+dy<5f)pixelBase=new Color(1f,.75f,.47f);
                    }
                }else if(id==ItemId.CrabClaw) {
                    // Pincer with two curved tips, a broad palm and narrow wrist.
                    if(InPolygon(p,claw)){
                        float grain=(unchecked((x*73856093)^(y*19349663))&15)*.009f;
                        shade=.62f+.46f*Mathf.Clamp01((p.y-p.x*.42f)/32f)+grain;
                        if(DistanceSegment(p,new Vector2(12,16),new Vector2(23,12))<1f)shade*=.65f;
                        if(p.x>35 && p.y>30 || p.y>39)pixelBase=new Color(.48f,.82f,.71f);
                    }
                }else if(id==ItemId.BloodstoneDustPile || id==ItemId.BloodstoneDust || id==ItemId.CopperDust || id==ItemId.TinDust || id==ItemId.BronzeDust) {
                    float dx=p.x-24f,dy=p.y-17f;
                    float width=id==ItemId.BloodstoneDustPile?14f:19f;
                    float height=id==ItemId.BloodstoneDustPile?8f:15f;
                    int grainHash=unchecked((x*73856093)^(y*19349663));
                    float radius=dx*dx/(width*width)+dy*dy/(height*height);
                    if(radius<.90f+(grainHash&7)*.03f && dy>-height*.7f)
                        shade=(.73f+.38f*Mathf.Clamp01((dy+height)/(2f*height)))*(.75f+(grainHash&15)*.025f);
                }else if(id==ItemId.MistIngot || id==ItemId.BloodstoneIngot || id==ItemId.BronzeIngot || id==ItemId.IronIngot || id==ItemId.ObsidianIngot) {
                    if(p.y>=9 && p.y<=31 && p.x>=5 && p.x<=43 &&
                        p.x>=5+Mathf.Max(0,p.y-19)*.55f && p.x<=43-Mathf.Max(0,p.y-19)*.55f)
                        shade=p.y>22?1.23f:p.x<15?.65f:.93f;
                }else if(id==ItemId.DryLeaves) {
                    Vector2 a=p-new Vector2(17,19),b=p-new Vector2(29,29);
                    if(Mathf.Abs(a.x+a.y*.45f)/10+Mathf.Abs(a.y-a.x*.5f)/13<1)
                        shade=.84f;
                    if(Mathf.Abs(b.x-b.y*.5f)/11+Mathf.Abs(b.y+b.x*.4f)/13<1)
                        shade=1.12f;
                    if(shade>0 && DistanceSegment(p,new Vector2(12,8),new Vector2(36,40))<1)shade*=.6f;
                }else if(id==ItemId.LiquidObsidian) {
                    // Glossy purple molten droplet, distinct from an ore block or ingot.
                    float py=p.y-14f,px=p.x-24f;
                    float radius=py<7f?13f*Mathf.Sqrt(Mathf.Max(0f,1f-(py-3f)*(py-3f)/144f)):13f*Mathf.Clamp01((26f-py)/19f);
                    if(py>=-9f&&py<=26f&&Mathf.Abs(px)<radius){
                        shade=.68f+.64f*Mathf.Clamp01((px+radius)/(radius*2f+.001f));
                        if(Mathf.Abs(px+radius*.38f)<1.6f&&py>=0f&&py<12f)pixelBase=new Color(.83f,.53f,1f);
                    }
                }else if(id==ItemId.Flint || id==ItemId.Coal || id==ItemId.ObsidianOre) {
                    if(InPolygon(p,flint))shade=p.y>27?1.25f:p.x>25?.65f:.91f;
                }else if(id==ItemId.Stick) {
                    if(DistanceSegment(p,new Vector2(9,8),new Vector2(38,39))<3f)shade=1.05f;
                }else if(InPolygon(p,top))shade=1.25f;
                else if(InPolygon(p,left))shade=.76f;
                else if(InPolygon(p,right))shade=.95f;
                if(shade==0)continue;
                int rng=unchecked((x*73856093)^(y*19349663)^((int)(id==ItemId.IronOre?ItemId.MiststoneOre:id)*83492791));
                float noise=.91f+((rng&15)/15f)*.18f;
                if(id==ItemId.Planks||id==ItemId.Log||id==ItemId.Workbench||id==ItemId.WoodLattice) {
                    if((y+(x/2))%8==0)noise*=.66f;
                }
                if(id==ItemId.MiststoneOre || id==ItemId.IronOre) {
                    // Identical stone silhouette, texture and inclusion mask;
                    // iron replaces only the blue mineral inclusions.
                    Color vein=id==ItemId.IronOre?new Color(.58f,.27f,.22f):new Color(.42f,.60f,.76f);
                    pixelBase=((x/4+y/5*3)%5==0)?vein:new Color(.48f,.47f,.44f);
                }
                if(id==ItemId.WoodenChest){
                    // Isometric oiled oak, solid lid band, dark iron rails
                    // and the two small bronze hasps on the front face.
                    pixelBase=new Color(.66f,.43f,.24f);
                    if(InPolygon(p,top)){
                        Vector2 a=new Vector2(5,29),b=new Vector2(24,17);
                        Vector2 c=new Vector2(24,41),d=new Vector2(43,29);
                        for(int rail=0;rail<3;rail++){
                            float u=.12f+rail*.38f;
                            if(DistanceSegment(p,Vector2.Lerp(a,b,u),Vector2.Lerp(c,d,u))<1.25f)
                                pixelBase=new Color(.25f,.25f,.24f);
                        }
                        if(((x+y*2)%7)==0)noise*=.83f;
                    }else{
                        bool front=InPolygon(p,right);
                        float level=front?p.y-(3f+(p.x-24f)*12f/19f):p.y-(15f-(p.x-5f)*12f/19f);
                        if(level<1.8f||level>10.3f&&level<12.1f)pixelBase=new Color(.33f,.21f,.12f);
                        if(x<7||x>41||Mathf.Abs(x-24)<1.4f)pixelBase=new Color(.23f,.23f,.24f);
                        if(front&&(Mathf.Abs(p.x-30f)<1.5f||Mathf.Abs(p.x-38f)<1.5f)&&level>7f&&level<13f)
                            pixelBase=new Color(.81f,.61f,.29f);
                        if(Mathf.Abs(Mathf.Repeat(level,4.2f))<.6f)noise*=.78f;
                    }
                }
                if(ItemCatalog.IsFurnace(id) && InPolygon(p,right) && x>28 && x<40 && y>10 && y<21)
                    pixelBase=new Color(.07f,.07f,.07f);
                if(id==ItemId.Workbench){
                    shade*=1.12f;
                    // Tiny iron heads on the inventory icon echo the original boards.
                    if(((x+2*(y/8))%12==3||(x+2*(y/8))%12==4) && (y%8==2||y%8==3)){
                        pixelBase=new Color(.17f,.18f,.19f);shade=1f;
                    }
                }
                if(id==ItemId.StoneBrick&&((y%7==0)||(x+(y/7%2)*6)%12==0))noise*=.55f;
                colors[x+y*n]=new Color(Mathf.Clamp01(pixelBase.r*shade*noise),Mathf.Clamp01(pixelBase.g*shade*noise),Mathf.Clamp01(pixelBase.b*shade*noise),1);
            }
            tex.SetPixels32(colors);tex.Apply(false,false);
            sprite=Sprite.Create(tex,new UnityEngine.Rect(0,0,n,n),Vector2.one*.5f);icons.Add(id,sprite);
            return sprite;
        }
        static Sprite CreateFoxPeltIcon()
        {
            // Source asset uses a readable, uncompressed RGBA texture. Own
            // a runtime copy, because InventoryDropGeometry reads pixels and
            // InventoryView.Dispose destroys its icon textures.
            var source=Resources.Load<Texture2D>("UnlimitedItems/FoxPelt");
            bool ready=source && source.isReadable;
            var texture=new Texture2D(ready?source.width:48,ready?source.height:48,TextureFormat.RGBA32,false)
            {name="Unlimited fox pelt icon",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            if(ready)texture.SetPixels32(source.GetPixels32());
            else
            {
                Debug.LogWarning("[Inventory] Fox pelt asset missing or unreadable; using temporary silhouette.");
                const int n=48;
                var pixels=new Color32[n*n];
                Vector2[] outline={new Vector2(20,44),new Vector2(28,44),new Vector2(31,39),
                    new Vector2(41,43),new Vector2(44,37),new Vector2(34,32),new Vector2(30,24),
                    new Vector2(40,20),new Vector2(37,13),new Vector2(29,18),new Vector2(26,13),
                    new Vector2(41,12),new Vector2(44,6),new Vector2(37,2),new Vector2(27,5),
                    new Vector2(21,14),new Vector2(18,18),new Vector2(8,12),new Vector2(5,18),
                    new Vector2(15,24),new Vector2(16,32),new Vector2(5,36),new Vector2(7,43),
                    new Vector2(17,39)};
                for(int y=0;y<n;y++)for(int x=0;x<n;x++)
                    if(InPolygon(new Vector2(x+.5f,y+.5f),outline))
                    {
                        float grain=.83f+.17f*(unchecked((x*73856093)^(y*19349663))&15)/15f;
                        Color c=y<7?new Color(.91f,.83f,.66f):
                            (x<10||x>39)&&y>12?new Color(.26f,.15f,.09f):new Color(.82f,.36f,.12f);
                        pixels[x+y*n]=new Color(c.r*grain,c.g*grain,c.b*grain,1f);
                    }
                texture.SetPixels32(pixels);
            }
            texture.Apply(false,false);
            return Sprite.Create(texture,new UnityEngine.Rect(0,0,texture.width,texture.height),Vector2.one*.5f,
                100f,0,SpriteMeshType.FullRect);
        }
        static Sprite CreateMineralPowderIcon(ItemId id)
        {
            const int size=96;
            bool tin=id==ItemId.TinDust,bronze=id==ItemId.BronzeDust;
            var texture=new Texture2D(size,size,TextureFormat.RGBA32,false)
            {name=bronze?"Unlimited bronze powder":tin?"Unlimited tin powder":"Unlimited copper powder",
                filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            var pixels=new Color32[size*size];
            // Identical seed, silhouette, grains and lighting for all three
            // powders; only the bronze colour palette differs from copper.
            Color dark=tin?new Color(.30f,.31f,.33f):bronze?new Color(.22f,.125f,.045f):new Color(.25f,.095f,.038f);
            Color lightColor=tin?new Color(.91f,.93f,.95f):bronze?new Color(.82f,.59f,.30f):new Color(.94f,.49f,.25f);
            var random=new System.Random(6719);
            // Independent irregular grains, concentrated in a low loose mound.
            for(int i=0;i<9500;i++)
            {
                float x=(float)random.NextDouble()*2f-1f;
                float y=(float)random.NextDouble();
                float edge=1f-Mathf.Abs(x);
                float height=0.12f+0.83f*Mathf.Pow(edge,0.72f);
                if(y>height)continue;
                int px=Mathf.RoundToInt(48+x*40);
                int py=Mathf.RoundToInt(19+y*52);
                float tone=(float)random.NextDouble();
                float light=0.65f+0.35f*y+0.13f*(1f-x);
                Color grain=Color.Lerp(dark,lightColor,tone)*light;
                grain.a=1f;
                pixels[px+py*size]=grain;
                if(i%9==0 && px+1<size) pixels[px+1+py*size]=grain;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false,true);
            return Sprite.Create(texture,new UnityEngine.Rect(0,0,size,size),Vector2.one*.5f);
        }
        static bool InPolygon(Vector2 p,Vector2[] poly)
        {
            bool inside=false;
            for(int i=0,j=poly.Length-1;i<poly.Length;j=i++){
                var a=poly[i];var b=poly[j];
                if((a.y>p.y)!=(b.y>p.y)&&p.x<(b.x-a.x)*(p.y-a.y)/(b.y-a.y)+a.x)inside=!inside;
            }
            return inside;
        }
        static float DistanceSegment(Vector2 p,Vector2 a,Vector2 b){
            Vector2 d=b-a;return (p-a-d*Mathf.Clamp01(Vector2.Dot(p-a,d)/d.sqrMagnitude)).magnitude;
        }
        internal void Dispose()
        {
            var controls=global::MobileTouchControls.Active;
            if(Owner.Opened&&controls)controls.SetInventoryOpen(false);
            ResetTouchGesture();
            if(root)UnityEngine.Object.Destroy(root);
            foreach(var icon in icons.Values)if(icon){var tex=icon.texture;UnityEngine.Object.Destroy(icon);if(tex)UnityEngine.Object.Destroy(tex);}
            icons.Clear();
        }
    }
}
