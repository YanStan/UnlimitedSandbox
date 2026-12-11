using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Creates a touch UI at runtime. No scene Canvas or prefabs required.
public sealed class MobileTouchControls : MonoBehaviour
{
    public Vector2 Move { get; private set; }
    public bool Running { get; private set; }
    private bool jumpQueued;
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
    private bool digQueued, buildQueued, digHeld;
    public bool DigHeld => digHeld;
    private int brushIndex = 1;
    private int brushQueued = -1;
    private Text brushLabel, gridLabel, tapLabel;
    private GameObject tapButton;
    private Vector2? buildPosition;
    private bool tapBuild;
    public bool GridTapBuild => Unlimited.HybridWorld.GridBrush.Enabled && tapBuild;
    private Image gridBackground;
    public Vector2? GridAimPosition { get; private set; }
    private void RefreshGridLabel() {
        bool enabled = Unlimited.HybridWorld.GridBrush.Enabled;
        if (!enabled) tapBuild=false;
        if (tapButton && tapButton.activeSelf!=enabled) tapButton.SetActive(enabled);
        if (tapLabel) tapLabel.text = tapBuild ? "TAP: BUILD" : "TAP: DIG";
        if (gridLabel) gridLabel.text = enabled ? "[X] GRID" : "[ ] GRID";
        if (gridBackground) gridBackground.color = enabled ? new Color(0.1f,0.45f,0.38f,0.85f) : new Color(0f,0f,0f,0.55f);
    }
    private Vector2? digPosition;
    public bool ConsumeDig(out Vector2? position) { bool v = digQueued; position = digPosition; digQueued = false; digPosition = null; return v; }
    private void QueueDig(Vector2? position) { digPosition = position; digQueued = true; }
    public bool ConsumeBuild(out Vector2? position) { bool v = buildQueued; position=buildPosition; buildQueued=false; buildPosition=null; return v; }
    public bool ConsumeBuild() => ConsumeBuild(out _);
    private void QueueBuild(Vector2? position) { buildPosition=position; buildQueued=true; }
    private void QueueTap(Vector2 position) { if(Unlimited.Mobs.PlayerCombat.SelectMobileTap(position)) { QueueDig(position); return; } if(GridTapBuild) QueueBuild(position); else QueueDig(position); }
    public int ConsumeBrush() { int v = brushQueued; brushQueued = -1; return v; }
    private void OnEnable() { Active = this; }
    private void OnDisable() { if (Active == this) Active = null; digHeld = digQueued = buildQueued = jumpHeld = downHeld = jumpQueued = false; Running = false; Move = Vector2.zero; }
    private void Update() {
        RefreshGridLabel();
        // The density controller owns mining timing, not a second repeat timer.
    }
    private void SetDig(bool held) {
        digHeld = held;
        if (held) QueueDig(null);
    }
    private void CycleBrush() {
        brushIndex = (brushIndex + 1) % 4; brushQueued = brushIndex;
        if (brushLabel) brushLabel.text = new[] { "HEMI", "SPHERE", "ROUND\nCUBE", "SHARP\nCUBE" }[brushIndex];
    }
    private Vector2 lookDelta;
    private RectTransform joystickKnob;
    private RectTransform joystickBase;
    private float joystickRadius = 65f;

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

        joystickBase = Panel(root, "JoystickBase", new Vector2(0f, 0f), new Vector2(210f, 210f), new Vector2(170f, 165f), new Color(0f, 0f, 0f, 0.38f));
        joystickKnob = Panel(joystickBase, "JoystickKnob", new Vector2(0.5f, 0.5f), new Vector2(100f, 100f), Vector2.zero, new Color(1f, 1f, 1f, 0.55f));
        joystickKnob.GetComponent<Image>().raycastTarget = false;
        var stick = joystickBase.gameObject.AddComponent<TouchArea>();
        stick.owner = this;
        stick.kind = TouchArea.Kind.Joystick;

        var run = Panel(root, "RunButton", new Vector2(0f, 0f), new Vector2(130f, 130f), new Vector2(360f, 155f), new Color(0f, 0f, 0f, 0.45f));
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
        AddAction(root, "DigButton", "DIG", new Vector2(-155f, 350f), TouchArea.Kind.Dig);
        AddAction(root, "BuildButton", "BUILD", new Vector2(-155f, 515f), TouchArea.Kind.Build);
        brushLabel = AddAction(root, "BrushButton", "SPHERE", new Vector2(-155f, 680f), TouchArea.Kind.Brush);
        var grid = Panel(root, "GridToggle", new Vector2(0f,1f), new Vector2(230f,100f), new Vector2(140f,-72f), new Color(0f,0f,0f,0.55f));
        Label(grid,"[ ] GRID");
        gridLabel=grid.GetComponentInChildren<Text>(); gridBackground=grid.GetComponent<Image>();
        var gridHandler=grid.gameObject.AddComponent<TouchArea>(); gridHandler.owner=this; gridHandler.kind=TouchArea.Kind.Grid;
        var tap = Panel(root, "GridTouchMode", new Vector2(0f,1f), new Vector2(245f,100f), new Vector2(390f,-72f), new Color(0f,0f,0f,0.55f));
        Label(tap,"TAP: DIG"); tapButton=tap.gameObject; tapLabel=tap.GetComponentInChildren<Text>();
        var tapHandler=tap.gameObject.AddComponent<TouchArea>(); tapHandler.owner=this; tapHandler.kind=TouchArea.Kind.TapMode;
        RefreshGridLabel();
        var home = Panel(root, "HomeButton", new Vector2(0f,0f), new Vector2(150f,90f), new Vector2(360f,315f), new Color(0,0,0,.65f));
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
            joystickKnob.anchoredPosition = clamped;
            Move = clamped / joystickRadius;
        }
    }
    internal void ResetStick()
    {
        Move = Vector2.zero;
        joystickKnob.anchoredPosition = Vector2.zero;
    }
    internal void AddLook(Vector2 delta) { lookDelta += delta; }
    internal void SetRun(bool value) { Running = value; }
    internal void Jump() { jumpQueued = true; }

    private sealed class TouchArea : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler
    {
        internal enum Kind { Look, Joystick, Run, Jump, Dig, Build, Brush, Down, Grid, TapMode, Home }
        internal Kind kind;
        internal MobileTouchControls owner;
        private int activePointer = int.MinValue;
        private Vector2 startPosition;
        private float startTime;
        private bool dragged;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (activePointer != int.MinValue) return;
            activePointer = eventData.pointerId;
            startPosition = eventData.position; startTime = Time.unscaledTime; dragged = false;
            if (kind == Kind.Look) owner.GridAimPosition=eventData.position;
            if (kind == Kind.Joystick) owner.SetStick(eventData.position, eventData.pressEventCamera);
            else if (kind == Kind.Run) owner.SetRun(true);
            else if (kind == Kind.Jump) { owner.jumpHeld = true; owner.Jump(); }
            else if (kind == Kind.Down) owner.downHeld = true;
            else if (kind == Kind.Home) { var player=FindFirstObjectByType<PlayerController>(); if(player && !Unlimited.Items.InventoryRuntime.IsOpen) player.TeleportHome(); }
            else if (kind == Kind.Dig) owner.SetDig(true);
            else if (kind == Kind.Build) owner.QueueBuild(null);
            else if (kind == Kind.Brush) owner.CycleBrush();
            else if (kind == Kind.Grid) { Unlimited.HybridWorld.GridBrush.Enabled = !Unlimited.HybridWorld.GridBrush.Enabled; owner.RefreshGridLabel(); }
            else if (kind == Kind.TapMode) { owner.tapBuild = !owner.tapBuild; owner.RefreshGridLabel(); }
        }
        public void OnDrag(PointerEventData eventData)
        {
            if (activePointer != eventData.pointerId) return;
            if (kind == Kind.Joystick) owner.SetStick(eventData.position, eventData.pressEventCamera);
            else if (kind == Kind.Look) { dragged = true; owner.GridAimPosition=null; owner.AddLook(eventData.delta); }
        }
        public void OnPointerUp(PointerEventData eventData)
        {
            if (activePointer != eventData.pointerId) return;
            activePointer = int.MinValue;
            if (kind == Kind.Look) owner.GridAimPosition=null;
            if (kind == Kind.Joystick) owner.ResetStick();
            else if (kind == Kind.Run) owner.SetRun(false);
            else if (kind == Kind.Jump) owner.jumpHeld = false;
            else if (kind == Kind.Down) owner.downHeld = false;
            else if (kind == Kind.Dig) owner.SetDig(false);
            else if (kind == Kind.Look && !dragged && Time.unscaledTime - startTime <= 0.3f && Vector2.Distance(startPosition, eventData.position) <= 12f) owner.QueueTap(eventData.position);
        }
        private void OnDisable()
        {
            activePointer = int.MinValue;
            if (owner == null) return;
            if (kind == Kind.Look) owner.GridAimPosition=null;
            if (kind == Kind.Joystick) owner.ResetStick();
            if (kind == Kind.Run) owner.SetRun(false);
            if (kind == Kind.Dig) owner.SetDig(false);
            if (kind == Kind.Jump) owner.jumpHeld = false;
            if (kind == Kind.Down) owner.downHeld = false;
        }
    }
}
