using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Creates a touch UI at runtime. No scene Canvas or prefabs required.
public sealed class MobileTouchControls : MonoBehaviour
{
    public Vector2 Move { get; private set; }
    public bool Running { get; private set; }
    private bool jumpQueued;
    private bool inventoryOpen;
    private bool jumpHeld, downHeld, flying;
    private Text jumpLabel;
    private GameObject downButton;
    public float FlightVertical => (jumpHeld ? 1f : 0f) - (downHeld ? 1f : 0f);
    public void SetFlying(bool value) {
        if (flying == value) return;
        flying = value;
        if (jumpLabel) jumpLabel.text = value ? "UP\n2x EXIT" : "JUMP";
        if (downButton) downButton.SetActive(value);
        if (!value) downHeld = false;
    }
    public static MobileTouchControls Active { get; private set; }
    private bool digQueued, buildQueued, actionModeChanged;
    // Mining starts at the tapped screen position, not the DIG button.
    public bool DigHeld => false;
    public bool BuildMode { get; private set; }
    public bool ConsumeActionModeChanged() { bool changed=actionModeChanged; actionModeChanged=false; return changed; }
    private int brushIndex = 1;
    private int brushQueued = -1;
    private Text brushLabel, gridLabel;
    private Image digModeButton, buildModeButton;
    private Vector2? buildPosition;
    // Compatibility with callers of the legacy GRID-only property.
    public bool GridTapBuild => BuildMode;
    private Image gridBackground;
    public Vector2? GridAimPosition { get; private set; }
    private void RefreshGridLabel() {
        bool enabled = Unlimited.HybridWorld.GridBrush.Enabled;
        if (gridLabel) gridLabel.text = enabled ? "[X] GRID" : "[ ] GRID";
        if (gridBackground) gridBackground.color = enabled ? new Color(0.1f,0.45f,0.38f,0.85f) : new Color(0f,0f,0f,0.55f);
    }
    private Vector2? digPosition;
    public bool ConsumeDig(out Vector2? position) { bool v = digQueued; position = digPosition; digQueued = false; digPosition = null; return v; }
    private void QueueDig(Vector2? position) { digPosition = position; digQueued = true; }
    public bool ConsumeBuild(out Vector2? position) { bool v = buildQueued; position=buildPosition; buildQueued=false; buildPosition=null; return v; }
    public bool ConsumeBuild() => ConsumeBuild(out _);
    private void QueueBuild(Vector2? position) { buildPosition=position; buildQueued=true; }
    private void QueueTap(Vector2 position)
    {
        if(inventoryOpen || Unlimited.Items.InventoryRuntime.IsOpen || Unlimited.RuntimePerformance.IsOpen || Unlimited.WorldStartupGate.Loading)return;
        if (BuildMode)
        {
            QueueBuild(position);
            return; // Terrain mode only; interactive targets are resolved in the world router.
        }
        // Resolve the touch once against the actual camera when the world consumes it.
        QueueDig(position);
    }
    private void SelectActionMode(bool build)
    {
        if (BuildMode != build)
        {
            BuildMode=build;
            actionModeChanged=true;
            digQueued=buildQueued=false;
            digPosition=buildPosition=null;
            Unlimited.Mobs.PlayerCombat.ClearHeldAttackTarget();
            // Switching the terrain mode does not release an existing mob lock.
        }
        RefreshActionMode();
    }
    private void RefreshActionMode()
    {
        var selected=new Color(.10f,.45f,.38f,.85f);
        var normal=new Color(0f,0f,0f,.45f);
        if(digModeButton)digModeButton.color=BuildMode?normal:selected;
        if(buildModeButton)buildModeButton.color=BuildMode?selected:normal;
    }
    public int ConsumeBrush() { int v = brushQueued; brushQueued = -1; return v; }
    private void OnEnable() { Active = this; }
    private void OnDisable() { if (Active == this) Active = null; digQueued = buildQueued = jumpHeld = downHeld = jumpQueued = false; Running = false; Move = Vector2.zero; }
    private void Update() {
        if(inventoryOpen)return;
        RefreshGridLabel();
        // The density controller owns mining timing, not a second repeat timer.
    }
    // An inventory is a modal UI. Hide only the gameplay canvas and disable
    // its raycaster; keep Active and the mobile mode alive. Cancel old fingers
    // so closing the pack cannot restart a previous dig, jump or camera drag.
    internal void SetInventoryOpen(bool open)
    {
        if(inventoryOpen==open)return;
        inventoryOpen=open;
        foreach(var area in GetComponentsInChildren<TouchArea>(true))area.CancelPointer();
        ResetStick();
        Running=false;
        jumpQueued=jumpHeld=downHeld=digQueued=buildQueued=false;
        digPosition=buildPosition=GridAimPosition=null;
        lookDelta=Vector2.zero;
        brushQueued=-1;
        GetComponent<GraphicRaycaster>().enabled=!open;
        GetComponent<Canvas>().enabled=!open;
    }

    private void CycleBrush() {
        brushIndex = (brushIndex + 1) % 4; brushQueued = brushIndex;
        if (brushLabel) brushLabel.text = new[] { "HEMI", "SPHERE", "ROUND\nCUBE", "SHARP\nCUBE" }[brushIndex];
    }
    private Vector2 lookDelta;
    private RectTransform joystickKnob;
    private RectTransform joystickBase;
    private float joystickRadius = 130f;
    private const float JoystickBaseDiameter=420f;
    private const float JoystickKnobDiameter=200f;
    private Sprite joystickCircle;
    private Texture2D joystickCircleTexture;

    // Both discs share one tiny runtime sprite. No additional assets,
    // shader, or per-frame texture generation is needed.
    private Sprite JoystickCircle()
    {
        if(joystickCircle)return joystickCircle;
        const int size=256;
        joystickCircleTexture=new Texture2D(size,size,TextureFormat.RGBA32,false)
        {
            name="Mobile joystick disc",
            filterMode=FilterMode.Bilinear,
            wrapMode=TextureWrapMode.Clamp
        };
        var pixels=new Color32[size*size];
        float radius=size*.5f-1f;
        for(int y=0;y<size;y++)for(int x=0;x<size;x++)
        {
            float dx=x+.5f-size*.5f,dy=y+.5f-size*.5f;
            float alpha=Mathf.Clamp01(radius+.5f-Mathf.Sqrt(dx*dx+dy*dy));
            pixels[y*size+x]=new Color32(255,255,255,(byte)Mathf.RoundToInt(alpha*255f));
        }
        joystickCircleTexture.SetPixels32(pixels);
        // Keep the texture readable so Image can reject transparent corners.
        joystickCircleTexture.Apply(false,false);
        joystickCircle=Sprite.Create(joystickCircleTexture,new Rect(0,0,size,size),
            new Vector2(.5f,.5f),100f,0,SpriteMeshType.FullRect);
        joystickCircle.name="Mobile joystick circle";
        return joystickCircle;
    }

    private void OnDestroy()
    {
        if(joystickCircle)Destroy(joystickCircle);
        if(joystickCircleTexture)Destroy(joystickCircleTexture);
    }

    public Vector2 ConsumeLookDelta()
    {
        Vector2 result = lookDelta;
        lookDelta = Vector2.zero;
        return result;
    }

    public bool ConsumeJump()
    {
        bool result = jumpQueued;
        jumpQueued = false;
        return result;
    }

    public static MobileTouchControls Create()
    {
        var root = new GameObject("MobileTouchControls", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(MobileTouchControls));
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        if (FindFirstObjectByType<EventSystem>() == null)
        {
            var events = new GameObject("MobileEventSystem", typeof(EventSystem));
#if ENABLE_INPUT_SYSTEM
            events.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            events.AddComponent<StandaloneInputModule>();
#endif
        }
        var ui = root.GetComponent<MobileTouchControls>();
        ui.Build(root.transform);
        return ui;
    }

    private static RectTransform Panel(Transform parent, string name, Vector2 anchor, Vector2 size, Vector2 offset, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        rt.anchoredPosition = offset;
        go.GetComponent<Image>().color = color;
        return rt;
    }

    private static void Label(RectTransform parent, string label)
    {
        var go = new GameObject("Label", typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var text = go.GetComponent<Text>();
        text.text = label;
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 34;
        text.fontStyle = FontStyle.Bold;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = Color.white;
        text.raycastTarget = false;
    }

    private void Build(Transform root)
    {
        // Full-screen look surface is created first, behind the joystick and buttons.
        var look = Panel(root, "LookArea", new Vector2(0.75f, 0.5f), new Vector2(960f, 1080f), Vector2.zero, new Color(0, 0, 0, 0));
        look.anchorMin = Vector2.zero; look.anchorMax = Vector2.one; look.offsetMin = look.offsetMax = Vector2.zero;
        var lookHandler = look.gameObject.AddComponent<TouchArea>();
        lookHandler.owner = this;
        lookHandler.kind = TouchArea.Kind.Look;

        joystickBase = Panel(root, "JoystickBase", new Vector2(0f, 0f), Vector2.one*JoystickBaseDiameter, new Vector2(240f, 245f), new Color(0f, 0f, 0f, 0.38f));
        joystickKnob = Panel(joystickBase, "JoystickKnob", new Vector2(0.5f, 0.5f), Vector2.one*JoystickKnobDiameter, Vector2.zero, new Color(1f, 1f, 1f, 0.55f));
        var circle=JoystickCircle();
        var baseImage=joystickBase.GetComponent<Image>();
        baseImage.sprite=circle;
        baseImage.type=Image.Type.Simple;
        baseImage.alphaHitTestMinimumThreshold=.5f; // outside the circle: touch goes to LookArea
        var knobImage=joystickKnob.GetComponent<Image>();
        knobImage.sprite=circle;
        knobImage.type=Image.Type.Simple;
        knobImage.raycastTarget=false;
        var stick = joystickBase.gameObject.AddComponent<TouchArea>();
        stick.owner = this;
        stick.kind = TouchArea.Kind.Joystick;

        var run = Panel(root, "RunButton", new Vector2(0f, 0f), new Vector2(130f, 130f), new Vector2(240f, 535f), new Color(0f, 0f, 0f, 0.45f));
        Label(run, "RUN");
        var runHandler = run.gameObject.AddComponent<TouchArea>();
        runHandler.owner = this;
        runHandler.kind = TouchArea.Kind.Run;

        var jump = Panel(root, "JumpButton", new Vector2(1f, 0f), new Vector2(155f, 155f), new Vector2(-155f, 160f), new Color(0f, 0f, 0f, 0.45f));
        Label(jump, "JUMP");
        jumpLabel = jump.GetComponentInChildren<Text>();
        var jumpHandler = jump.gameObject.AddComponent<TouchArea>();
        jumpHandler.owner = this;
        jumpHandler.kind = TouchArea.Kind.Jump;
        digModeButton = AddAction(root, "DigButton", "DIG", new Vector2(-155f, 350f), TouchArea.Kind.Dig).transform.parent.GetComponent<Image>();
        buildModeButton = AddAction(root, "BuildButton", "BUILD", new Vector2(-155f, 515f), TouchArea.Kind.Build).transform.parent.GetComponent<Image>();
        RefreshActionMode();
        brushLabel = AddAction(root, "BrushButton", "SPHERE", new Vector2(-155f, 680f), TouchArea.Kind.Brush);
        var grid = Panel(root, "GridToggle", new Vector2(0f,1f), new Vector2(230f,100f), new Vector2(140f,-72f), new Color(0f,0f,0f,0.55f));
        Label(grid,"[ ] GRID");
        gridLabel=grid.GetComponentInChildren<Text>(); gridBackground=grid.GetComponent<Image>();
        var gridHandler=grid.gameObject.AddComponent<TouchArea>(); gridHandler.owner=this; gridHandler.kind=TouchArea.Kind.Grid;
        RefreshGridLabel();
        var home = Panel(root, "HomeButton", new Vector2(0f,1f), new Vector2(150f,90f), new Vector2(350f,-72f), new Color(0,0,0,.65f));
        Label(home,"HOME");
        var homeHandler=home.gameObject.AddComponent<TouchArea>(); homeHandler.owner=this; homeHandler.kind=TouchArea.Kind.Home;
        var downLabel = AddAction(root, "DownButton", "DOWN", new Vector2(-325f, 160f), TouchArea.Kind.Down);
        downButton = downLabel.transform.parent.gameObject;
        downButton.SetActive(false);
    }

    private Text AddAction(Transform root, string name, string label, Vector2 offset, TouchArea.Kind kind) {
        var panel = Panel(root, name, new Vector2(1f, 0f), new Vector2(150f, 140f), offset, new Color(0f,0f,0f,0.45f));
        Label(panel, label);
        var handler = panel.gameObject.AddComponent<TouchArea>(); handler.owner = this; handler.kind = kind;
        return panel.GetComponentInChildren<Text>();
    }
    internal void SetStick(Vector2 screenPosition, Camera eventCamera)
    {
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(joystickBase, screenPosition, eventCamera, out Vector2 local))
        {
            Vector2 clamped = Vector2.ClampMagnitude(local, joystickRadius);
            Move = clamped / joystickRadius;
            // Keep the same 130-unit input radius; only the visual knob
            // travel is reduced to stay entirely inside the outer circle.
            float visualRadius=(JoystickBaseDiameter-JoystickKnobDiameter)*.5f;
            joystickKnob.anchoredPosition=Move*visualRadius;
        }
    }
    internal void ResetStick()
    {
        Move = Vector2.zero;
        if(joystickKnob)joystickKnob.anchoredPosition = Vector2.zero;
    }
    internal void AddLook(Vector2 delta) { lookDelta += delta * 2f; }
    internal void SetRun(bool value) { Running = value; }
    internal void Jump() { jumpQueued = true; }

    private sealed class TouchArea : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler
    {
        internal enum Kind { Look, Joystick, Run, Jump, Dig, Build, Brush, Down, Grid, Home }
        internal Kind kind;
        internal MobileTouchControls owner;
        private int activePointer = int.MinValue;
        private Vector2 startPosition;
        private float startTime;
        private bool dragged;
        private static float TapSlop => Mathf.Clamp(Mathf.Min(Screen.width,Screen.height)*.018f,12f,24f);

        public void OnPointerDown(PointerEventData eventData)
        {
            if (owner.inventoryOpen || Unlimited.Items.InventoryRuntime.IsOpen || Unlimited.RuntimePerformance.IsOpen || Unlimited.WorldStartupGate.Loading || activePointer != int.MinValue) return;
            activePointer = eventData.pointerId;
            startPosition = eventData.position; startTime = Time.unscaledTime; dragged = false;
            if (kind == Kind.Look) owner.GridAimPosition=eventData.position;
            if (kind == Kind.Joystick) owner.SetStick(eventData.position, eventData.pressEventCamera);
            else if (kind == Kind.Run) owner.SetRun(true);
            else if (kind == Kind.Jump) { owner.jumpHeld = true; owner.Jump(); }
            else if (kind == Kind.Down) owner.downHeld = true;
            else if (kind == Kind.Home) { var player=FindFirstObjectByType<PlayerController>(); if(player && !Unlimited.Items.InventoryRuntime.IsOpen) player.TeleportHome(); }
            else if (kind == Kind.Dig) owner.SelectActionMode(false);
            else if (kind == Kind.Build) owner.SelectActionMode(true);
            else if (kind == Kind.Brush) owner.CycleBrush();
            else if (kind == Kind.Grid) { Unlimited.HybridWorld.GridBrush.Enabled = !Unlimited.HybridWorld.GridBrush.Enabled; owner.RefreshGridLabel(); }
        }
        public void OnDrag(PointerEventData eventData)
        {
            if (owner.inventoryOpen || activePointer != eventData.pointerId) return;
            if (kind == Kind.Joystick) owner.SetStick(eventData.position, eventData.pressEventCamera);
            else if (kind == Kind.Look)
            {
                // Unity may start a drag after just a few pixels. Keep a real
                // thumb-sized dead zone before converting a tap into look.
                if (!dragged)
                {
                    Vector2 total=eventData.position-startPosition;
                    if(total.sqrMagnitude<=TapSlop*TapSlop)return;
                    dragged=true;
                    owner.GridAimPosition=null;
                    owner.AddLook(total);
                }
                else owner.AddLook(eventData.delta);
            }
        }
        public void OnPointerUp(PointerEventData eventData)
        {
            if (owner.inventoryOpen || activePointer != eventData.pointerId) return;
            activePointer = int.MinValue;
            if (kind == Kind.Look) owner.GridAimPosition=null;
            if (kind == Kind.Joystick) owner.ResetStick();
            else if (kind == Kind.Run) owner.SetRun(false);
            else if (kind == Kind.Jump) owner.jumpHeld = false;
            else if (kind == Kind.Down) owner.downHeld = false;
            else if (kind == Kind.Look && !dragged && Time.unscaledTime - startTime <= 0.55f && (eventData.position-startPosition).sqrMagnitude <= TapSlop*TapSlop) owner.QueueTap(eventData.position);
        }
        private void OnDisable() => CancelPointer();
        internal void CancelPointer()
        {
            activePointer = int.MinValue;
            if (owner == null) return;
            if (kind == Kind.Look) owner.GridAimPosition=null;
            if (kind == Kind.Joystick) owner.ResetStick();
            if (kind == Kind.Run) owner.SetRun(false);
            if (kind == Kind.Jump) owner.jumpHeld = false;
            if (kind == Kind.Down) owner.downHeld = false;
        }
    }
}
