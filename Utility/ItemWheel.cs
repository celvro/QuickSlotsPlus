using System.Collections.Generic;
using System.Linq;
using QuickSlotsPlus.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Utility
{
    /*
     * Item wheel mode (QuickbarStyle.ItemWheel): replaces the long quickbar with one icon for the
     * equipped item, a popup of the neighbouring items when stepping with Cycle next / Cycle previous,
     * a radial wheel on a hold key, and the full overlay (QuickSlotOverlay) on another key.
     *
     * It lives on the uGUI_QuickSlots object, and only takes over while the bar shows the player's own
     * quick slots on foot with the PDA closed. In the PDA (where items are dragged onto the bar) and in
     * vehicles the classic bar comes back.
     *
     * Controllers: Cycle next opens the wheel and Cycle previous the overlay as soon as they are
     * pressed; aim with either stick. A quick tap without aiming steps to the next / previous item.
     * Wheel selection (WheelSelectMode) decides whether letting go equips or a Submit press does.
     */
    public class ItemWheel : MonoBehaviour
    {
        public static ItemWheel Instance { get; private set; }

        public static bool Enabled => QuickSlotsPlus.Options.Style == QuickbarStyle.ItemWheel;

        // A controller press shorter than this, without aiming, is a step rather than a selection.
        internal const float TapTime = 0.3f;
        // How much further in from the side a corner HUD sits, clear of the diving mask's rounded rim
        // (in the 1920x1080 reference canvas).
        private const float CornerInset = 150f;
        private const float PopupFadeSeconds = 0.5f;
        private const float HudMargin = 24f;
        private const float WheelIconSize = 72f;
        private const float MouseScale = 12f;
        private const int PopupPerSide = 2;

        private uGUI_QuickSlots bar;
        private CanvasGroup barGroup;
        private RectTransform root;

        private WheelIcon hud;
        private RectTransform popupRoot;
        private CanvasGroup popupGroup;
        private readonly List<WheelIcon> popupIcons = new();
        private TextMeshProUGUI popupPrevious;
        private TextMeshProUGUI popupNext;
        private float popupShownAt = -100f;
        // The slide after previous / next: each icon eases from swipeFrom to swipeTo.
        private float swipeStartedAt = -100f;
        private readonly List<Vector2> swipeFrom = new();
        private readonly List<Vector2> swipeTo = new();

        private RectTransform wheelRoot;
        private readonly List<WheelIcon> wheelIcons = new();
        private TextMeshProUGUI wheelName;
        private TextMeshProUGUI wheelPrompt;
        private WheelPointer wheelGlow;
        private Image wheelDim;
        private Image wheelBackdrop;
        private static Sprite discSprite;

        /// <summary>The disc behind the PDA's wheel reaches this far past the icons and their labels.</summary>
        internal const float BackdropPadding = 12f;
        private const float LabelBelowIcon = 24f;

        internal float BackdropRadius => wheelBackdrop != null ? wheelBackdrop.rectTransform.sizeDelta.x / 2f : 0f;
        internal float WheelOuterEdge => wheelRadius + HoveredIconSize / 2f + LabelBelowIcon;
        private Vector3 lastMouse;
        internal const float HoveredIconSize = WheelIconSize * 1.2f;
        internal float WheelRadius => wheelRadius;
        private readonly StickFilter stick = new();
        private float wheelRadius;
        private Vector2 pointer;
        private bool cameraWasEnabled;
        private GameObject inputBlocker;
        private bool crosshairHidden;

        private bool wheelFromPad;
        private float wheelOpenedAt;
        private bool wheelReleased;
        // Set while the wheel is open in the PDA to bind this item to the slot picked.
        private InventoryItem assignItem;
        // A controller's Cycle next / previous that is down but not yet a tap or a hold: +1, -1 or 0.
        private int holdDirection;
        private float holdStartedAt;

        private QuickSlotOverlay overlay;

        private bool[] selectable = new bool[0];
        private bool takenOver;

        /// <summary>The slots on the open wheel, in wheel order (first at the top, clockwise).</summary>
        public List<int> WheelSlots { get; } = new();
        /// <summary>The slots on the popup arc, previous ... equipped ... next; the equipped one is not drawn.</summary>
        public List<int> PopupSlots { get; } = new();
        public bool WheelOpen { get; private set; }
        /// <summary>Open and waiting for a Submit press (Confirm mode, after the wheel button was let go).</summary>
        public bool WheelAwaitingConfirm => WheelOpen && wheelReleased;
        /// <summary>The wheel is open in the PDA, binding an item to a slot.</summary>
        public bool Assigning => WheelOpen && assignItem != null;
        /// <summary>The stick (or the mouse) has aimed since the wheel opened.</summary>
        public bool WheelAimed { get; private set; }
        public int HoveredSlot { get; private set; } = -1;
        public int HudSlot { get; private set; } = -1;
        public float PopupAlpha => popupGroup != null ? popupGroup.alpha : 0f;
        public bool BarHidden => takenOver;
        public QuickSlotOverlay Overlay => overlay;
        internal RectTransform Root => root;
        internal WheelPointer Pointer => wheelGlow;
        internal Canvas WheelCanvas => wheelRoot != null ? wheelRoot.GetComponent<Canvas>() : null;
        internal bool WheelDimmed => wheelDim != null && wheelDim.gameObject.activeInHierarchy;
        internal string PromptText => wheelPrompt != null ? wheelPrompt.text : "";
        internal TextMeshProUGUI PopupPreviousText => popupPrevious;
        internal TextMeshProUGUI PopupNextText => popupNext;
        internal IReadOnlyList<WheelIcon> PopupIcons => popupIcons;
        internal IReadOnlyList<WheelIcon> WheelIcons => wheelIcons;
        internal WheelIcon HudIcon => hud;
        internal bool Swiping => swipeStartedAt > 0f;
        internal bool InputBlocked => inputBlocker != null && inputBlocker.activeSelf;
        internal bool CrosshairHidden => crosshairHidden;
        /// <summary>For the self-test: treat the wheel button as held, so the wheel stays open between frames.</summary>
        internal bool HoldForTest { get; set; }

        internal static void Attach(uGUI_QuickSlots bar)
        {
            ItemWheel wheel = bar.GetComponent<ItemWheel>() ?? bar.gameObject.AddComponent<ItemWheel>();
            wheel.Rebuild(bar);
        }

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            MoveUseText(false);
            CloseWheel(false);
            if (root != null)
            {
                Destroy(root.gameObject);
            }
            if (overlay != null)
            {
                Destroy(overlay.gameObject);
            }
            if (inputBlocker != null)
            {
                Destroy(inputBlocker);
            }
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private static QuickSlots PlayerSlots => Inventory.main != null ? Inventory.main.quickSlots : null;

        /// <summary>The slot that is equipped, or being drawn.</summary>
        public static int CurrentSlot(QuickSlots slots)
        {
            if (slots == null)
            {
                return -1;
            }
            // A hotkey on an empty slot asks for it for a frame or two before the game puts the tool away:
            // treat that as nothing equipped, or its label flashed up and vanished again.
            int desired = slots.desiredSlot;
            if (desired >= 0)
            {
                return desired < slots.slotCount && slots.binding[desired] != null ? desired : -1;
            }
            return slots.activeSlot;
        }

        // ------------------------------------------------------------------------------------ building

        /*
         * Called from uGUI_QuickSlots.Init, i.e. whenever the bar is rebuilt: on load, on every option
         * change, and when the bar switches between the player and a vehicle.
         */
        internal void Rebuild(uGUI_QuickSlots quickSlots)
        {
            bar = quickSlots;
            barGroup = bar.GetComponent<CanvasGroup>() ?? bar.gameObject.AddComponent<CanvasGroup>();
            CloseWheel(false);

            if (root == null)
            {
                Canvas canvas = bar.GetComponentInParent<Canvas>();
                Transform parent = canvas != null ? canvas.transform : bar.transform.parent;
                var go = new GameObject("QuickSlotsPlus ItemWheel", typeof(RectTransform));
                go.layer = bar.gameObject.layer;
                root = (RectTransform)go.transform;
                root.SetParent(parent, false);
                root.anchorMin = Vector2.zero;
                root.anchorMax = Vector2.one;
                root.offsetMin = Vector2.zero;
                root.offsetMax = Vector2.zero;

                hud = new WheelIcon(root, bar, "Equipped", true);

                var popup = new GameObject("Popup", typeof(RectTransform));
                popup.layer = go.layer;
                popupRoot = (RectTransform)popup.transform;
                popupRoot.SetParent(root, false);
                popupGroup = popup.AddComponent<CanvasGroup>();
                popupGroup.blocksRaycasts = false;
                popupGroup.interactable = false;
                for (int i = 0; i < 2 * PopupPerSide + 1; i++)
                {
                    popupIcons.Add(new WheelIcon(popupRoot, bar, "Popup" + i, true));
                }
                // The Cycle previous / next buttons, one step past each end of the arc.
                popupPrevious = LabelUtil.NewText(popupRoot, "Previous", 28f);
                popupNext = LabelUtil.NewText(popupRoot, "Next", 28f);

                var wheel = new GameObject("Wheel", typeof(RectTransform));
                wheel.layer = go.layer;
                wheelRoot = (RectTransform)wheel.transform;
                RectTransformExtensions.SetParams(wheelRoot, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), root);
                // Its own canvas, so the assign wheel can sort over the PDA (SortOver); in the world it sorts with the HUD.
                wheel.AddComponent<Canvas>();
                wheel.AddComponent<uGUI_GraphicRaycaster>().guiCameraSpace = true;
                // Dims the PDA behind its assign wheel, and takes the clicks so none reach the items under it.
                var dimObject = new GameObject("Dim", typeof(RectTransform));
                dimObject.layer = go.layer;
                wheelDim = dimObject.AddComponent<Image>();
                RectTransformExtensions.SetParams(wheelDim.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), wheelRoot);
                wheelDim.rectTransform.sizeDelta = new Vector2(8000f, 8000f);
                wheelDim.color = new Color(0f, 0.02f, 0.05f, 0.7f);
                wheelDim.raycastTarget = true;
                // A near-black disc right behind the wheel, so it reads clearly against the world and the busy PDA.
                var backdropObject = new GameObject("Backdrop", typeof(RectTransform));
                backdropObject.layer = go.layer;
                wheelBackdrop = backdropObject.AddComponent<Image>();
                wheelBackdrop.sprite = DiscSprite();
                wheelBackdrop.color = new Color(0.01f, 0.02f, 0.03f, 0.94f);
                wheelBackdrop.raycastTarget = false;
                RectTransformExtensions.SetParams(wheelBackdrop.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), wheelRoot);
                dimObject.SetActive(false);
                wheelGlow = new WheelPointer(wheelRoot);
                // The pointer puts itself first; the disc goes under it and the dim under both.
                backdropObject.transform.SetAsFirstSibling();
                dimObject.transform.SetAsFirstSibling();
                for (int i = 0; i < 20; i++)
                {
                    wheelIcons.Add(new WheelIcon(wheelRoot, bar, "Wheel" + (i + 1), true));
                }
                wheelName = LabelUtil.NewText(wheelRoot, "Name", 26f);
                wheelPrompt = LabelUtil.NewText(wheelRoot, "Prompt", 22f);
                wheel.SetActive(false);

                var overlayObject = new GameObject("Overlay", typeof(RectTransform));
                overlayObject.layer = go.layer;
                overlayObject.SetActive(false);
                overlay = overlayObject.AddComponent<QuickSlotOverlay>();
                // Under the root canvas, not next to the bar: FPSInputModule hands a click on anything
                // inside uGUI_QuickSlots to the PDA's input group, which deselected (closed) the overlay.
                overlay.Build(canvas != null ? canvas.rootCanvas.transform : root, bar);

                // Pushed on the game's input stack while the wheel is open, as the PDA does: the player
                // then neither moves, looks, jumps nor uses the tool in hand, so the sticks and Submit
                // only work the wheel.
                inputBlocker = new GameObject("QuickSlotsPlus WheelInput");
                inputBlocker.SetActive(false);
                DontDestroyOnLoad(inputBlocker);
            }

            Layout();
        }

        private void Layout()
        {
            var options = QuickSlotsPlus.Options;
            HudPosition position = options.Position;
            var (ax, ay) = HudLayout.Anchor(position);
            // Room for the hotkey label under the icon, which the bottom edge of the screen cut off.
            // The HUD icon has no label (the popup's items have theirs), so it needs no room for one.
            var (ox, oy) = HudLayout.IconOffset(position, options.hudIconSize, HudMargin, 0f, CornerInset);

            foreach (RectTransform rect in new[] { hud.root, popupRoot })
            {
                rect.anchorMin = rect.anchorMax = new Vector2(ax, ay);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(ox, oy);
            }
            hud.SetSize(options.hudIconSize);
            foreach (WheelIcon icon in popupIcons)
            {
                icon.SetSize(options.hudPopupIconSize);
                if (icon.label != null)
                {
                    icon.label.gameObject.SetActive(options.wheelShowLabels);
                }
            }
            foreach (WheelIcon icon in wheelIcons)
            {
                icon.SetSize(WheelIconSize);
            }
            if (hud.label != null)
            {
                hud.label.gameObject.SetActive(false);
            }
            // A popup that is showing is redrawn in the new layout rather than cut short.
            QuickSlots slots = PlayerSlots;
            if (popupGroup.alpha > 0f && slots != null)
            {
                float shownAt = popupShownAt;
                UpdateSelectable(slots);
                ShowPopup(CurrentSlot(slots));
                popupShownAt = shownAt;
            }
            overlay.Layout();
        }

        // ------------------------------------------------------------------------------------ per frame

        public void Update()
        {
            if (bar == null || root == null)
            {
                return;
            }

            QuickSlots slots = PlayerSlots;
            bool wheelMode = Enabled && slots != null && ReferenceEquals(bar.target, slots);
            bool on = wheelMode && OnFoot();
            bool inPda = wheelMode && !on && PdaOpen();
            if (WheelOpen && !(Assigning ? inPda : on))
            {
                CloseWheel(false);
            }

            SetTakenOver(on, inPda);
            if (inPda)
            {
                MoveUseText(false);
                UpdateSelectable(slots);
                HandlePdaInput(slots);
                if (WheelOpen)
                {
                    UpdateWheel(slots);
                }
                return;
            }
            if (!on)
            {
                MoveUseText(false);
                return;
            }

            UpdateSelectable(slots);
            UpdateHold(slots);
            HandleInput(slots);
            UpdateHud(slots);
            UpdatePopup(slots);
            if (WheelOpen)
            {
                UpdateWheel(slots);
            }
        }

        private static bool OnFoot()
        {
            Player player = Player.main;
            // Not on the loading screen either, where the empty HUD ring showed over the loading art.
            return player != null && !WaitScreen.IsWaiting && player.GetMode() == Player.Mode.Normal && !player.cinematicModeActive
                && (player.GetPDA() == null || !player.GetPDA().isInUse);
        }

        private static bool PdaOpen()
        {
            Player player = Player.main;
            return player != null && !WaitScreen.IsWaiting && player.GetPDA() != null && player.GetPDA().isInUse;
        }

        /*
         * on: on foot, the HUD replaces the bar. inPda: the PDA is open, where the bar is hidden too
         * (items are bound through the wheel instead) and the HUD icon is not drawn.
         */
        private void SetTakenOver(bool on, bool inPda = false)
        {
            takenOver = on;
            bool hideBar = on || inPda;
            float barAlpha = hideBar ? 0f : 1f;
            if (barGroup.alpha != barAlpha)
            {
                barGroup.alpha = barAlpha;
                // Hidden, it must not stay an invisible drop target for dragged items in the PDA either.
                barGroup.blocksRaycasts = !hideBar;
                barGroup.interactable = !hideBar;
            }
            if (root.gameObject.activeSelf != hideBar)
            {
                root.gameObject.SetActive(hideBar);
            }
            hud.Active = on && !overlay.IsOpen;
            if (inPda && popupGroup.alpha != 0f)
            {
                popupGroup.alpha = 0f;
            }
        }

        /*
         * In the PDA: the wheel button over an item opens the wheel to bind it (a controller gets there
         * through the game's own Assign button, see QuickSlots_BeginAssign_Patch).
         */
        private void HandlePdaInput(QuickSlots slots)
        {
            if (WheelOpen)
            {
                HandleWheelInput();
                return;
            }
            if (!WheelInput.Gamepad && WheelInput.WheelDown)
            {
                InventoryItem item = ItemDragManager.hoveredItem;
                if (item != null && Inventory.main != null && Inventory.main.GetCanBindItem(item))
                {
                    OpenAssignWheel(item, false);
                }
            }
        }

        private void UpdateSelectable(QuickSlots slots)
        {
            int count = slots.slotCount;
            if (selectable.Length != count)
            {
                selectable = new bool[count];
            }
            for (int i = 0; i < count; i++)
            {
                selectable[i] = IsSelectable(slots, i);
            }
        }

        internal static bool IsSelectable(QuickSlots slots, int slot)
        {
            return GameCompat.IsSelectable(slots.GetSlotBinding(slot));
        }

        private void HandleInput(QuickSlots slots)
        {
            if (overlay.IsOpen)
            {
                return;
            }
            if (WheelOpen)
            {
                HandleWheelInput();
                return;
            }
            if (WheelInput.WheelDown && AvatarInputHandler.main != null && AvatarInputHandler.main.IsEnabled())
            {
                OpenWheel(false);
            }
            else if (WheelInput.OverlayDown)
            {
                OpenOverlay(false);
            }
        }

        /*
         * While the wheel is open the bar takes no input (the wheel holds the game's input stack), so
         * Cycle next / previous never reach InterceptCycle and are read here instead.
         */
        private void HandleWheelInput()
        {
            if (GameInput.GetButtonDown(GameInput.Button.UICancel))
            {
                CloseWheel(false);
                return;
            }
            if (Assigning && WheelInput.ClearDown(wheelFromPad))
            {
                ClearHovered();
                if (!WheelOpen)
                {
                    return;
                }
            }
            if (!wheelReleased)
            {
                // Opened from the PDA with a controller there is no button to let go of: confirm with Submit.
                bool held = HoldForTest || (wheelFromPad
                    ? !Assigning && GameInput.GetButtonHeld(GameInput.Button.CycleNext)
                    : WheelInput.WheelHeld);
                if (!held)
                {
                    float heldFor = Time.unscaledTime - wheelOpenedAt;
                    WheelSelectMode mode = Assigning && wheelFromPad ? WheelSelectMode.Confirm : QuickSlotsPlus.Options.SelectMode;
                    switch (WheelRules.OnRelease(mode, wheelFromPad && !Assigning, heldFor, WheelAimed, TapTime))
                    {
                        case WheelRelease.Step:
                            CloseWheel(false);
                            Step(1);
                            return;
                        case WheelRelease.Apply:
                            CloseWheel(true);
                            return;
                        default:
                            wheelReleased = true;
                            break;
                    }
                }
            }
            else
            {
                bool submit = wheelFromPad || WheelInput.Gamepad
                    ? GameInput.GetButtonDown(GameInput.Button.UISubmit)
                    : Input.GetMouseButtonDown(0);
                if (submit)
                {
                    CloseWheel(true);
                    return;
                }
                // The wheel button again cancels.
                if (wheelFromPad ? !Assigning && GameInput.GetButtonDown(GameInput.Button.CycleNext) : WheelInput.WheelDown)
                {
                    CloseWheel(false);
                    return;
                }
            }
            if (GameInput.GetButtonDown(GameInput.Button.CyclePrev))
            {
                MoveHover(-1);
            }
            else if (!wheelFromPad && GameInput.GetButtonDown(GameInput.Button.CycleNext))
            {
                MoveHover(1);
            }
        }

        /*
         * QuickSlots.SlotNext / SlotPrevious, i.e. Cycle next / previous, in item wheel mode. Returns
         * false to let the game's own run (classic mode, a vehicle's bar).
         */
        internal static bool InterceptCycle(QuickSlots slots, int direction)
        {
            ItemWheel wheel = Instance;
            if (Enabled && wheel != null && wheel.WheelOpen && ReferenceEquals(slots, PlayerSlots))
            {
                wheel.MoveHover(direction);
                return true;
            }
            if (!Enabled || wheel == null || !ReferenceEquals(slots, PlayerSlots) || !wheel.takenOver)
            {
                return false;
            }
            if (wheel.overlay.IsOpen)
            {
                return true;
            }
            if (wheel.WheelOpen && ReferenceEquals(slots, PlayerSlots))
            {
                wheel.MoveHover(direction);
                return true;
            }
            if (WheelInput.Gamepad)
            {
                // The popup shows at once; letting go soon steps, holding on opens the wheel or overlay.
                wheel.BeginHold(slots, direction);
                return true;
            }
            wheel.Step(direction);
            return true;
        }

        /*
         * A controller's Cycle next (+1) or previous (-1) went down: show the popup around the equipped
         * item now, and let UpdateHold decide between a step (let go within TapTime) and opening the
         * wheel (next) or the overlay (previous) once it has been held that long.
         */
        internal void BeginHold(QuickSlots slots, int direction)
        {
            if (holdDirection != 0)
            {
                return;
            }
            holdDirection = direction;
            holdStartedAt = Time.unscaledTime;
            int current = CurrentSlot(slots);
            if (current >= 0 && current < selectable.Length && selectable[current])
            {
                ShowPopup(current);
            }
        }

        /// <summary>For the self-test: a controller hold that has not yet become a tap or a hold.</summary>
        internal bool HoldPending => holdDirection != 0;

        private void UpdateHold(QuickSlots slots)
        {
            if (holdDirection == 0)
            {
                return;
            }
            int direction = holdDirection;
            GameInput.Button button = direction > 0 ? GameInput.Button.CycleNext : GameInput.Button.CyclePrev;
            bool held = HoldForTest || GameInput.GetButtonHeld(button);
            float heldFor = Time.unscaledTime - holdStartedAt;
            if (!held && heldFor < TapTime)
            {
                holdDirection = 0;
                Step(direction);
            }
            else if (heldFor >= TapTime || !held)
            {
                holdDirection = 0;
                bool opened = direction > 0 ? OpenWheel(true) : OpenOverlay(true);
                if (opened)
                {
                    // Timed from the press, so letting go now counts as a hold, not a tap.
                    wheelOpenedAt = holdStartedAt;
                    overlay.PressedAt(holdStartedAt);
                }
                else
                {
                    Step(direction);
                }
            }
        }

        /// <summary>Equips the previous (-1) or next (+1) filled slot and shows the popup.</summary>
        public void Step(int direction)
        {
            QuickSlots slots = PlayerSlots;
            if (slots == null)
            {
                return;
            }
            UpdateSelectable(slots);
            int current = CurrentSlot(slots);
            int target = SlotCycle.Step(current, selectable, direction);
            if (target >= 0 && target != current)
            {
                slots.Select(target);
            }
            // Only a step that moved slides; a hotkey or a redraw shows the popup in place.
            ShowPopup(target >= 0 ? target : current, target >= 0 && target != current ? direction : 0);
        }

        internal static void Equip(QuickSlots slots, int slot)
        {
            if (slots == null || slot < 0 || slot >= slots.slotCount || CurrentSlot(slots) == slot)
            {
                return;
            }
            // Select toggles: selecting the slot that is being drawn puts it away again.
            slots.Select(slot);
        }

        // ------------------------------------------------------------------------------------ HUD

        private void UpdateHud(QuickSlots slots)
        {
            int slot = CurrentSlot(slots);
            HudSlot = slot;
            // Nothing equipped: no icon at all, not an empty ring. The equipped one carries no hotkey label.
            hud.Active = takenOver && !overlay.IsOpen && slot >= 0;
            hud.SetItem(slot >= 0 ? slots.binding[slot] : null);
        }

        private void ShowPopup(int centre, int swipe = 0)
        {
            QuickSlots slots = PlayerSlots;
            var options = QuickSlotsPlus.Options;
            PopupSlots.Clear();
            PopupSlots.AddRange(SlotCycle.Neighbours(centre, selectable, PopupPerSide));
            int centreIndex = PopupSlots.IndexOf(centre);

            // Keep the arc's slots evenly spaced as if there were always one more each side than drawn,
            // so the equipped item's gap points at the middle of the screen.
            int perSide = Mathf.Max(centreIndex, PopupSlots.Count - 1 - centreIndex);
            int arcCount = 2 * perSide + 1;
            int offset = perSide - centreIndex;
            HudPosition position = options.Position;
            float spanRadians = HudLayout.ArcSpan(position) * Mathf.Deg2Rad;
            float radius = HudLayout.PopupRadius(position, options.hudIconSize, options.hudPopupIconSize, arcCount);

            bool labels = options.wheelShowLabels;
            Vector2 previousAt = Vector2.zero, nextAt = Vector2.zero;
            swipeFrom.Clear();
            swipeTo.Clear();
            for (int i = 0; i < popupIcons.Count; i++)
            {
                WheelIcon icon = popupIcons[i];
                bool used = i < PopupSlots.Count && i != centreIndex;
                icon.Active = used;
                if (!used)
                {
                    continue;
                }
                var (x, y) = HudLayout.ArcPosition(i + offset, arcCount, position, radius);
                icon.SetPosition(x, y);
                if (swipe != 0)
                {
                    // Where this item stood before the step (the equipped spot, for the item just left).
                    var (fx, fy) = PopupSwipe.FromIndex(i + offset, swipe) == centreIndex + offset
                        ? (0f, 0f)
                        : HudLayout.ArcPosition(PopupSwipe.FromIndex(i + offset, swipe), arcCount, position, radius);
                    while (swipeFrom.Count < i)
                    {
                        swipeFrom.Add(Vector2.zero);
                        swipeTo.Add(Vector2.zero);
                    }
                    swipeFrom.Add(new Vector2(fx, fy));
                    swipeTo.Add(new Vector2(x, y));
                    icon.SetPosition(fx, fy);
                }
                if (i == centreIndex - 1)
                {
                    previousAt = new Vector2(x, y);
                }
                else if (i == centreIndex + 1)
                {
                    nextAt = new Vector2(x, y);
                }
                icon.SetItem(slots.binding[PopupSlots[i]]);
                // The slot's own hotkey, so each one can be picked directly as well as stepped to.
                icon.SetLabel(labels ? LabelUtil.GetSlotKeyText(PopupSlots[i]) : "");
            }

            // Which button steps which way: each sits between the equipped icon and the item it steps to.
            PlacePrompt(popupPrevious, centreIndex > 0, GameInput.Button.CyclePrev, previousAt, options);
            PlacePrompt(popupNext, centreIndex < PopupSlots.Count - 1, GameInput.Button.CycleNext, nextAt, options);

            popupShownAt = Time.unscaledTime;
            swipeStartedAt = swipe != 0 ? Time.unscaledTime : -100f;
            popupGroup.alpha = PopupSlots.Count > 1 ? 1f : 0f;
        }

        private static void PlacePrompt(TextMeshProUGUI text, bool show, GameInput.Button button, Vector2 item, StandardConfig options)
        {
            if (text == null)
            {
                return;
            }
            text.gameObject.SetActive(show);
            if (!show)
            {
                return;
            }
            text.text = WheelInput.Format(button);
            var (x, y) = HudLayout.PromptPosition(item.x, item.y, options.hudIconSize, options.hudPopupIconSize);
            text.rectTransform.anchoredPosition = new Vector2(x, y);
        }

        private const float UseTextBelowTop = 190f;
        // What was moved to put the prompt under the compass, and where it was; null while nothing is moved.
        private RectTransform useMover, useSub;
        private Vector3 useMoverHome, useSubHome;

        /*
         * The game's tool and vehicle prompt at the bottom of the screen ("Release (R2)" with a fish in
         * hand, "Power 100 %" under the Seaglide's) sits where the bottom-centre HUD is. With that
         * layout it moves up under the compass, its subscript line keeping its place below it. The game
         * can lay the lines out again when their text changes, so this checks every frame where they
         * actually are and puts them back on their mark.
         */
        private void MoveUseText(bool up)
        {
            HandReticle reticle = HandReticle.main;
            if (reticle == null || reticle.compTextUse == null)
            {
                return;
            }
            Canvas canvas = reticle.compTextUse.canvas != null ? reticle.compTextUse.canvas.rootCanvas : null;
            if (canvas == null)
            {
                return;
            }
            RectTransform canvasRect = (RectTransform)canvas.transform;
            RectTransform line = reticle.compTextUse.rectTransform;
            // The lines sit in a layout group (UseCanvas) that places them again when their text changes:
            // move the group, which nothing lays out, and both lines go with it.
            RectTransform mover = line;
            if (line.parent is RectTransform group && group.GetComponent<LayoutGroup>() != null && group != canvasRect)
            {
                mover = group;
            }
            RectTransform sub = reticle.compTextUseSubscript != null ? reticle.compTextUseSubscript.rectTransform : null;
            if (sub != null && sub.IsChildOf(mover))
            {
                sub = null;
            }
            if (!up)
            {
                if (useMover != null)
                {
                    useMover.localPosition = useMoverHome;
                    if (useSub != null)
                    {
                        useSub.localPosition = useSubHome;
                    }
                    useMover = useSub = null;
                }
                return;
            }
            if (useMover != mover)
            {
                useMover = mover;
                useMoverHome = mover.localPosition;
                useSub = sub;
                useSubHome = sub != null ? sub.localPosition : Vector3.zero;
            }
            // Put the tool line itself on the mark, whatever the group's size and pivot.
            float dy = canvasRect.rect.yMax - UseTextBelowTop - CanvasY(canvasRect, line);
            Nudge(canvasRect, mover, dy);
            if (sub != null)
            {
                Nudge(canvasRect, sub, dy);
            }
        }

        private static float CanvasY(RectTransform canvasRect, RectTransform rect) => canvasRect.InverseTransformPoint(rect.position).y;

        private static void Nudge(RectTransform canvasRect, RectTransform rect, float dy)
        {
            if (Mathf.Abs(dy) >= 0.5f)
            {
                rect.position += canvasRect.TransformVector(new Vector3(0f, dy, 0f));
            }
        }

        /// <summary>For the self-test: where the tool prompt's subscript line is, from the root canvas's top edge.</summary>
        internal float UseSubscriptFromTop
        {
            get
            {
                HandReticle reticle = HandReticle.main;
                if (reticle == null || reticle.compTextUseSubscript == null || reticle.compTextUseSubscript.canvas == null)
                {
                    return -1f;
                }
                RectTransform canvasRect = (RectTransform)reticle.compTextUseSubscript.canvas.rootCanvas.transform;
                return canvasRect.rect.yMax - CanvasY(canvasRect, reticle.compTextUseSubscript.rectTransform);
            }
        }

        /// <summary>For the self-test: where the tool prompt is, in the root canvas, from its top edge.</summary>
        internal float UseTextFromTop
        {
            get
            {
                HandReticle reticle = HandReticle.main;
                if (reticle == null || reticle.compTextUse == null || reticle.compTextUse.canvas == null)
                {
                    return -1f;
                }
                RectTransform canvasRect = (RectTransform)reticle.compTextUse.canvas.rootCanvas.transform;
                return canvasRect.rect.yMax - canvasRect.InverseTransformPoint(reticle.compTextUse.rectTransform.position).y;
            }
        }

        /*
         * Sorts the wheel above every canvas under over (the PDA), by sorting layer first and order
         * second, or with the HUD again for null. The canvas must be active for overrideSorting to hold.
         */
        private void SortOver(params Component[] over)
        {
            Canvas canvas = WheelCanvas;
            if (canvas == null)
            {
                return;
            }
            Canvas top = null;
            foreach (Canvas other in over.Where(c => c != null).SelectMany(c => c.GetComponentsInParent<Canvas>(true).Concat(c.GetComponentsInChildren<Canvas>(true))))
            {
                // Not itself, nor the overlay, which closes the wheel anyway.
                if (other == canvas || other.transform.IsChildOf(wheelRoot) || overlay != null && other.transform.IsChildOf(overlay.transform))
                {
                    continue;
                }
                if (top == null || SortsAbove(other, top))
                {
                    top = other;
                }
            }
            canvas.overrideSorting = true;
            canvas.sortingLayerID = top != null ? top.sortingLayerID : 0;
            canvas.sortingOrder = (top != null ? top.sortingOrder : 0) + 50;
        }

        private const float DiscFeather = 4f;

        // A filled circle with an anti-aliased edge (DiscFeather of the 512 px size wide).
        private static Sprite DiscSprite()
        {
            if (discSprite != null)
            {
                return discSprite;
            }
            const int size = 256;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "QuickSlotsPlusDisc" };
            var pixels = new Color32[size * size];
            float radius = size / 2f, edge = 2f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x + 0.5f - radius) * (x + 0.5f - radius) + (y + 0.5f - radius) * (y + 0.5f - radius));
                    float a = Mathf.Clamp01((radius - d) / edge);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            discSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            discSprite.name = "QuickSlotsPlusDisc";
            return discSprite;
        }

        internal static bool SortsAbove(Canvas a, Canvas b)
        {
            int la = SortingLayer.GetLayerValueFromID(a.sortingLayerID), lb = SortingLayer.GetLayerValueFromID(b.sortingLayerID);
            return la != lb ? la > lb : a.sortingOrder > b.sortingOrder;
        }

        private void UpdatePopup(QuickSlots slots)
        {
            MoveUseText(QuickSlotsPlus.Options.Position == HudPosition.BottomCenter);
            if (WheelOpen || overlay.IsOpen || HudSlot < 0)
            {
                // With nothing equipped the HUD icon is gone, and its popup goes with it, not after its fade.
                popupGroup.alpha = 0f;
                if (HudSlot < 0)
                {
                    popupShownAt = -100f;
                }
                return;
            }
            float alpha = PopupSlots.Count > 1 ? PopupFade.Alpha(Time.unscaledTime - popupShownAt, QuickSlotsPlus.Options.hudPopupSeconds, PopupFadeSeconds) : 0f;
            if (popupGroup.alpha != alpha)
            {
                popupGroup.alpha = alpha;
            }
            if (alpha > 0f && swipeStartedAt > 0f)
            {
                float t = PopupSwipe.Progress(Time.unscaledTime - swipeStartedAt);
                for (int i = 0; i < swipeTo.Count && i < popupIcons.Count; i++)
                {
                    if (popupIcons[i].Active)
                    {
                        popupIcons[i].root.anchoredPosition = Vector2.LerpUnclamped(swipeFrom[i], swipeTo[i], t);
                    }
                }
                if (t >= 1f)
                {
                    swipeStartedAt = -100f;
                }
            }
            if (alpha > 0f)
            {
                for (int i = 0; i < popupIcons.Count && i < PopupSlots.Count; i++)
                {
                    if (popupIcons[i].Active)
                    {
                        popupIcons[i].SetItem(slots.binding[PopupSlots[i]]);
                    }
                }
            }
        }

        // ------------------------------------------------------------------------------------ wheel

        /*
         * Opens the wheel with every filled slot. fromPad: opened by a controller's Cycle next, whose
         * release (or a quick tap) decides what happens. Does nothing when no slot is filled.
         */
        public bool OpenWheel(bool fromPad = false)
        {
            QuickSlots slots = PlayerSlots;
            if (WheelOpen || slots == null || overlay.IsOpen)
            {
                return false;
            }
            UpdateSelectable(slots);
            WheelSlots.Clear();
            WheelSlots.AddRange(SlotCycle.Filled(selectable));
            if (WheelSlots.Count == 0)
            {
                return false;
            }
            assignItem = null;
            return ShowWheel(slots, fromPad, WheelSlots.IndexOf(CurrentSlot(slots)), true);
        }

        /*
         * Opens the wheel in the PDA with every slot, empty ones too, to bind item to the one picked.
         * It starts on the item's own slot, or the first empty one, as the game's Assign does.
         */
        public bool OpenAssignWheel(InventoryItem item, bool fromPad)
        {
            QuickSlots slots = PlayerSlots;
            if (WheelOpen || slots == null || item == null || overlay.IsOpen)
            {
                return false;
            }
            UpdateSelectable(slots);
            WheelSlots.Clear();
            for (int i = 0; i < slots.slotCount; i++)
            {
                WheelSlots.Add(i);
            }
            if (WheelSlots.Count == 0)
            {
                return false;
            }
            assignItem = item;
            int start = slots.GetSlotByItem(item);
            if (start < 0)
            {
                start = System.Array.IndexOf(slots.binding, null);
            }
            return ShowWheel(slots, fromPad, Mathf.Max(0, start), false);
        }

        private bool ShowWheel(QuickSlots slots, bool fromPad, int startIndex, bool inWorld)
        {
            int count = WheelSlots.Count;
            // The PDA's wheel sits wider, clear of the item grid's middle.
            wheelRadius = inWorld ? WheelGeometry.Radius(count, WheelIconSize, 150f) : WheelGeometry.Radius(count, WheelIconSize * 1.3f, 230f);
            if (wheelDim != null)
            {
                wheelDim.gameObject.SetActive(!inWorld);
            }
            if (wheelBackdrop != null)
            {
                // Solid out to the padding; its last few pixels fade so the edge is not jagged.
                float backdrop = (WheelOuterEdge + BackdropPadding + DiscFeather) * 2f;
                wheelBackdrop.rectTransform.sizeDelta = new Vector2(backdrop, backdrop);
            }
            if (!inWorld)
            {
                uGUI_Tooltip.Clear();
            }
            bool labels = QuickSlotsPlus.Options.wheelShowLabels;
            for (int i = 0; i < wheelIcons.Count; i++)
            {
                WheelIcon icon = wheelIcons[i];
                icon.Active = i < count;
                if (i >= count)
                {
                    continue;
                }
                var (x, y) = WheelGeometry.Position(i, count, wheelRadius);
                icon.SetPosition(x, y);
                icon.SetItem(slots.binding[WheelSlots[i]]);
                icon.SetRing(false);
                if (icon.label != null)
                {
                    icon.label.gameObject.SetActive(labels);
                    icon.SetLabel(labels ? LabelUtil.GetSlotKeyText(WheelSlots[i]) : "");
                }
            }
            wheelPrompt.rectTransform.anchoredPosition = new Vector2(0f, -(wheelRadius + WheelIconSize * 0.9f + 24f));
            wheelPrompt.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 900f);

            // Start on the equipped item, so opening and letting go without aiming changes nothing.
            int current = startIndex;
            pointer = current >= 0 ? ToVector(WheelGeometry.Position(current, count, wheelRadius)) * (inWorld ? 0.5f : 1f) : Vector2.zero;
            HoveredSlot = -1;
            WheelAimed = false;
            stick.Reset();
            wheelFromPad = fromPad;
            wheelReleased = false;
            wheelOpenedAt = Time.unscaledTime;
            lastMouse = Input.mousePosition;

            // In the PDA its own input group keeps the input; taking it would close the PDA.
            MainCameraControl camera = MainCameraControl.main;
            cameraWasEnabled = camera == null || camera.mouseLookEnabled;
            if (inWorld)
            {
                if (camera != null)
                {
                    camera.mouseLookEnabled = false;
                }
                if (InputHandlerStack.main != null && !inputBlocker.activeSelf)
                {
#pragma warning disable CS0618 // the GameObject form, as uGUI_InputGroup itself uses
                    InputHandlerStack.main.Push(inputBlocker);
#pragma warning restore CS0618
                }
                if (HandReticle.main != null && !crosshairHidden)
                {
                    HandReticle.main.RequestCrosshairHide();
                    crosshairHidden = true;
                }
            }
            WheelOpen = true;
            wheelRoot.gameObject.SetActive(true);
            // Only once it is active: an inactive canvas drops overrideSorting.
            if (inWorld)
            {
                // Over the rest of the HUD: the compass, its beacon markers and the bar.
                SortOver(wheelRoot.parent.GetComponentInParent<Canvas>()?.rootCanvas, FindObjectOfType<uGUI_Pings>());
            }
            else
            {
                SortOver(uGUI_PDA.main);
            }
            popupGroup.alpha = 0f;
            UpdateWheel(slots);
            return true;
        }

        /// <summary>Closes the wheel, equipping the hovered item when apply is true.</summary>
        public void CloseWheel(bool apply)
        {
            if (!WheelOpen)
            {
                return;
            }
            WheelOpen = false;
            wheelReleased = false;
            if (wheelRoot != null)
            {
                wheelRoot.gameObject.SetActive(false);
            }
            wheelGlow?.Hide();
            MainCameraControl camera = MainCameraControl.main;
            if (camera != null)
            {
                camera.mouseLookEnabled = cameraWasEnabled;
            }
            if (inputBlocker != null && inputBlocker.activeSelf && InputHandlerStack.main != null)
            {
#pragma warning disable CS0618 // the GameObject form, as uGUI_InputGroup itself uses
                InputHandlerStack.main.Pop(inputBlocker);
#pragma warning restore CS0618
            }
            if (crosshairHidden)
            {
                crosshairHidden = false;
                if (HandReticle.main != null)
                {
                    HandReticle.main.UnrequestCrosshairHide();
                }
            }
            // Whatever was pressed to close it must not also reach the player this frame.
            GameInput.ClearInput();
            InventoryItem item = assignItem;
            assignItem = null;
            if (apply && HoveredSlot >= 0)
            {
                if (item != null)
                {
                    PlayerSlots?.Bind(HoveredSlot, item);
                }
                else
                {
                    Equip(PlayerSlots, HoveredSlot);
                }
            }
        }

        /*
         * The clear button (right click, or the controller's Assign button) empties the hovered slot in
         * the PDA's wheel, which then shows it empty. (Called on the world's wheel it drops the slot
         * from the wheel, and closes it when none is left.)
         */
        public void ClearHovered()
        {
            QuickSlots slots = PlayerSlots;
            if (!WheelOpen || slots == null || HoveredSlot < 0 || slots.binding[HoveredSlot] == null)
            {
                return;
            }
            slots.Unbind(HoveredSlot);
            if (Assigning)
            {
                return;
            }
            Vector2 keep = pointer;
            bool aimed = WheelAimed;
            bool released = wheelReleased;
            bool fromPad = wheelFromPad;
            float openedAt = wheelOpenedAt;
            CloseWheel(false);
            if (OpenWheel(fromPad))
            {
                pointer = keep;
                WheelAimed = aimed;
                wheelReleased = released;
                wheelOpenedAt = openedAt;
                UpdateWheel(slots);
            }
        }

        /// <summary>Points the wheel at (x, y) from its centre, as the mouse or stick would.</summary>
        public void SetPointer(float x, float y)
        {
            pointer = new Vector2(x, y);
            WheelAimed = true;
            if (WheelOpen)
            {
                UpdateWheel(PlayerSlots);
            }
        }

        public (float x, float y) WheelPosition(int index) => WheelGeometry.Position(index, WheelSlots.Count, wheelRadius);

        private void MoveHover(int direction)
        {
            int count = WheelSlots.Count;
            int index = WheelSlots.IndexOf(HoveredSlot);
            index = index < 0 ? (direction > 0 ? 0 : count - 1) : ((index + direction) % count + count) % count;
            pointer = ToVector(WheelGeometry.Position(index, count, wheelRadius));
            WheelAimed = true;
        }

        private void UpdateWheel(QuickSlots slots)
        {
            if (slots == null)
            {
                return;
            }
            // The stick through its filter: letting go keeps the item, and its spring-back is ignored.
            Vector2 raw = WheelInput.AimRaw();
            if (WheelInput.Gamepad && stick.Update(raw.x, raw.y, WheelInput.StickDeadZone, Time.unscaledTime))
            {
                pointer = new Vector2(stick.Direction.x, stick.Direction.y) * wheelRadius;
                WheelAimed = true;
            }
            else if (Assigning)
            {
                // The PDA's cursor is free: once it moves, point where it is.
                Vector3 mouse = Input.mousePosition;
                Camera camera = SNCameraRoot.main != null ? SNCameraRoot.main.guiCam : MainCamera.camera;
                if (!WheelInput.Gamepad && (mouse - lastMouse).sqrMagnitude > 0.25f
                    && RectTransformUtility.ScreenPointToLocalPointInRectangle(wheelRoot, mouse, camera, out Vector2 local))
                {
                    pointer = local;
                    WheelAimed = true;
                }
                lastMouse = mouse;
            }
            else
            {
                Vector2 delta = WheelInput.MouseDelta() * MouseScale;
                if (delta != Vector2.zero)
                {
                    var (x, y) = WheelGeometry.MovePointer(pointer.x, pointer.y, delta.x, delta.y, wheelRadius);
                    pointer = new Vector2(x, y);
                    WheelAimed = true;
                }
            }

            int count = WheelSlots.Count;
            float deadZone = wheelRadius * 0.3f;
            int index = WheelGeometry.StickyIndexAt(pointer.x, pointer.y, count, deadZone, WheelSlots.IndexOf(HoveredSlot));
            HoveredSlot = index >= 0 ? WheelSlots[index] : -1;
            int current = CurrentSlot(slots);
            for (int i = 0; i < count; i++)
            {
                WheelIcon icon = wheelIcons[i];
                bool hovered = i == index;
                icon.SetRing(hovered);
                icon.SetSize(hovered ? HoveredIconSize : WheelIconSize);
                icon.SetAlpha(hovered || WheelSlots[i] == current ? 1f : 0.7f);
                icon.SetItem(slots.binding[WheelSlots[i]]);
                // Empty slots (only in the PDA's wheel) show dimmer, so the filled ones read first.
                if (slots.binding[WheelSlots[i]] == null && !hovered)
                {
                    icon.SetAlpha(0.45f);
                }
            }

            // The marker follows the pointer; faint lines set the hovered item's sector apart.
            if (index >= 0)
            {
                wheelGlow.Show(pointer, index, count, wheelRadius, WheelIconSize, HoveredIconSize);
            }
            else
            {
                wheelGlow.Hide();
            }

            if (wheelName != null)
            {
                InventoryItem item = HoveredSlot >= 0 ? slots.binding[HoveredSlot] : null;
                if (Assigning && item == null)
                {
                    item = assignItem;
                }
                string name = item != null ? Language.main.Get(item.techType.AsString()) : "";
                if (wheelName.text != name)
                {
                    wheelName.text = name;
                }
            }
            // Quick select picks on letting go of the wheel button; Confirm on a Submit press.
            bool confirm = wheelReleased || QuickSlotsPlus.Options.SelectMode == WheelSelectMode.Confirm;
            bool padConfirm = Assigning && wheelFromPad;
            string select = confirm || padConfirm ? WheelInput.SubmitText() : WheelInput.WheelButtonText();
            // Only the PDA's wheel clears slots; on foot that is the overlay's job.
            string prompt = WheelInput.Prompt(select, Assigning ? WheelInput.ClearText(wheelFromPad) : null);
            if (wheelPrompt.text != prompt)
            {
                wheelPrompt.text = prompt;
            }
        }

        private static Vector2 ToVector((float x, float y) p) => new(p.x, p.y);

        // ------------------------------------------------------------------------------------ overlay

        public bool OpenOverlay(bool fromPad = false)
        {
            CloseWheel(false);
            return overlay.Open(fromPad);
        }
    }
}
