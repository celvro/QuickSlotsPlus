using System.Collections.Generic;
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

        /// <summary>Holds back the stick that aimed the wheel after it closes (GameInput_Look_Patch reads it).</summary>
        internal static readonly StickLatch StickLatch = new();

        public static bool Enabled => QuickSlotsPlus.Options.Style == QuickbarStyle.ItemWheel;

        // A controller press shorter than this, without aiming, is a step rather than a selection.
        internal const float TapTime = 0.3f;
        // How much further in from the side a corner HUD sits, clear of the diving mask's rounded rim
        // (in the 1920x1080 reference canvas).
        private const float CornerInset = 150f;
        private const float PopupFadeSeconds = 0.5f;
        private const float HudMargin = 24f;
        private const int PopupPerSide = 2;

        private uGUI_QuickSlots bar;
        private CanvasGroup barGroup;
        // Whether this hid the bar: only then is its alpha set back, so in Classic it is left alone.
        private bool barHidden;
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

        private WheelRing ring;
        // Set while the world's wheel holds mouse look off; the PDA's wheel leaves it to the PDA.
        private bool mouseLookTaken;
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
        /// <summary>The wheel is open in the PDA, binding an item to a slot.</summary>
        public bool Assigning => WheelOpen && assignItem != null;
        /// <summary>The stick (or the mouse) has aimed since the wheel opened.</summary>
        public bool WheelAimed => ring != null && ring.Aimed;
        public int HoveredSlot { get; private set; } = -1;
        public int HudSlot { get; private set; } = -1;
        public float PopupAlpha => popupGroup != null ? popupGroup.alpha : 0f;
        public bool BarHidden => takenOver;
        public QuickSlotOverlay Overlay => overlay;
        internal RectTransform Root => root;
        internal WheelRing Ring => ring;
        internal TextMeshProUGUI PopupPreviousText => popupPrevious;
        internal TextMeshProUGUI PopupNextText => popupNext;
        internal IReadOnlyList<WheelIcon> PopupIcons => popupIcons;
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

        /*
         * The tool prompt is placed just before the canvases are drawn: HandReticle writes its text in
         * LateUpdate, after this Update, and the layout then moved it for one frame before it was put back.
         */
        private void OnEnable() => Canvas.willRenderCanvases += PlaceUseText;

        private void OnDisable()
        {
            Canvas.willRenderCanvases -= PlaceUseText;
            MoveUseText(false);
        }

        private void PlaceUseText() => MoveUseText(useTextUp);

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
            barHidden = barGroup.alpha == 0f;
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

                ring = new WheelRing(root, bar, "Wheel") { NameAboveRing = true };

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
                icon.SetSize(HudLayout.PopupIconSize(options.hudIconSize));
                if (icon.label != null)
                {
                    icon.label.gameObject.SetActive(options.wheelShowLabels);
                }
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
            if (StickLatch.Latched)
            {
                var (left, right) = WheelInput.RawSticks();
                Vector2 held = StickLatch.LeftStick ? left : right;
                StickLatch.Update(held.x, held.y, WheelInput.StickDeadZone, Time.unscaledTime);
            }
            useTextUp = false; // UpdatePopup sets it while on foot
            if (bar == null || root == null)
            {
                return;
            }

            QuickSlots slots = PlayerSlots;
            bool wheelMode = Enabled && slots != null && ReferenceEquals(bar.target, slots);
            bool on = wheelMode && OnFoot();
            bool inPda = wheelMode && !on && PdaOpen();
            // Closed too while the game has the hotkeys off (teleporting, dying).
            if (WheelOpen && (!(Assigning ? inPda : on) || (!Assigning && slots.ignoreHotkeyInput)))
            {
                CloseWheel(false);
            }

            SetTakenOver(on, inPda);
            if (inPda)
            {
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

        /// <summary>Whether the wheel or the overlay may show: on foot, with slots, and the game not holding the hotkeys back (teleporting, dying).</summary>
        internal static bool CanShow(QuickSlots slots)
        {
            return slots != null && slots.slotCount > 0 && !slots.ignoreHotkeyInput && OnFoot();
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
            if (hideBar != barHidden)
            {
                barHidden = hideBar;
                barGroup.alpha = hideBar ? 0f : 1f;
                // Hidden, it must not stay an invisible drop target for dragged items in the PDA either.
                barGroup.blocksRaycasts = !hideBar;
                barGroup.interactable = !hideBar;
            }
            if (root.gameObject.activeSelf != hideBar)
            {
                root.gameObject.SetActive(hideBar);
            }
            // UpdateHud shows it (on foot, something equipped); here it only goes when the HUD does.
            if (!on)
            {
                hud.Active = false;
            }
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
            // A tool the player holds, not a passive item.
            QuickSlotType type = TechData.GetSlotType(slots.GetSlotBinding(slot));
            return type == QuickSlotType.Selectable || type == QuickSlotType.SelectableChargeable;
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
                if (WheelInput.SubmitDown(wheelFromPad))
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
            // Never with the wheel open: it holds the input then, and HandleWheelInput reads Cycle itself.
            ItemWheel wheel = Instance;
            if (!Enabled || wheel == null || !ReferenceEquals(slots, PlayerSlots) || !wheel.takenOver)
            {
                return false;
            }
            if (wheel.overlay.IsOpen)
            {
                return true;
            }
            if (WheelInput.Gamepad)
            {
                // Letting go soon steps (with the popup); holding on opens the wheel or overlay.
                wheel.BeginHold(slots, direction);
                return true;
            }
            wheel.Step(direction);
            return true;
        }

        /*
         * A controller's Cycle next (+1) or previous (-1) went down: let UpdateHold decide between a
         * step (let go within TapTime), which shows the popup, and opening the wheel (next) or the
         * overlay (previous) once it has been held that long, which does not.
         */
        internal void BeginHold(QuickSlots slots, int direction)
        {
            if (holdDirection != 0)
            {
                return;
            }
            holdDirection = direction;
            holdStartedAt = Time.unscaledTime;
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
            // Nothing out (put away, or after a vehicle seat): either direction brings back the last
            // item, wherever it is on the bar now, or the first filled slot; in place, not as a step.
            bool resuming = current < 0;
            int target = resuming
                ? SlotCycle.Resume(lastEquipped != null ? slots.GetSlotByItem(lastEquipped) : -1, selectable)
                : SlotCycle.Step(current, selectable, direction);
            if (target >= 0 && target != current)
            {
                slots.Select(target);
            }
            // Only a step that moved slides; a hotkey, a redraw or bringing an item back shows the popup in place.
            ShowPopup(target >= 0 ? target : current, !resuming && target >= 0 && target != current ? direction : 0);
        }

        // The item equipped last, for Step to bring back once nothing is equipped.
        private InventoryItem lastEquipped;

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
            if (slot >= 0)
            {
                lastEquipped = slots.binding[slot];
            }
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
            float radius = HudLayout.PopupRadius(position, options.hudIconSize, HudLayout.PopupIconSize(options.hudIconSize), arcCount);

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
            var (x, y) = HudLayout.PromptPosition(item.x, item.y, options.hudIconSize, HudLayout.PopupIconSize(options.hudIconSize));
            text.rectTransform.anchoredPosition = new Vector2(x, y);
        }

        private const float UseTextBelowTop = 190f;
        // Half a prompt line: the top line's middle sits on UseTextBelowTop, its top edge this much above.
        private const float UseLineHalf = 16f;
        // What was moved to put the prompt under the compass, and where it was; null while nothing is moved.
        private RectTransform useMover, useSub;
        private Vector3 useMoverHome, useSubHome;
        // The subscript's place among the prompt lines before it was put first, or -1.
        private int useSubIndex = -1;
        private string useLastText, useLastSub;
        // Whether the prompt goes under the compass this frame (Update decides, PlaceUseText moves it).
        private bool useTextUp;
        private static readonly Vector3[] Corners = new Vector3[4];

        /*
         * The game's tool and vehicle prompt at the bottom of the screen ("Release (R2)" with a fish in
         * hand, "Power 100 %" under the Seaglide's) sits where the bottom-centre HUD is. With that
         * layout it moves up under the compass. The subscript line (a tool's power) goes first there, so
         * it stays put while the line under it comes and goes as tools are cycled. The game lays the
         * lines out again when their text changes, so when it has this lays them out at once and puts
         * the top of the block back on its mark, rather than a frame late.
         */
        private void MoveUseText(bool up)
        {
            if (!up && useMover == null)
            {
                return; // nothing moved, nothing to put back
            }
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
            RectTransform subLine = reticle.compTextUseSubscript != null ? reticle.compTextUseSubscript.rectTransform : null;
            bool inGroup = mover != line && subLine != null && subLine.parent == mover;
            RectTransform sub = subLine != null && !subLine.IsChildOf(mover) ? subLine : null;
            if (!up)
            {
                if (useMover != null)
                {
                    if (useSubIndex >= 0 && subLine != null && subLine.parent == useMover)
                    {
                        subLine.SetSiblingIndex(useSubIndex);
                    }
                    useSubIndex = -1;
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
            if (inGroup)
            {
                if (useSubIndex < 0)
                {
                    useSubIndex = subLine.GetSiblingIndex();
                }
                if (subLine.GetSiblingIndex() > line.GetSiblingIndex())
                {
                    subLine.SetSiblingIndex(line.GetSiblingIndex());
                }
                // Lay the block out now when its text changed, so it is measured as it will be drawn.
                string text = reticle.compTextUse.text, subText = reticle.compTextUseSubscript.text;
                if (text != useLastText || subText != useLastSub)
                {
                    useLastText = text;
                    useLastSub = subText;
                    LayoutRebuilder.ForceRebuildLayoutImmediate(mover);
                }
                // The block's top edge on the mark, whichever lines are showing.
                mover.GetWorldCorners(Corners);
                float top = canvasRect.InverseTransformPoint(Corners[1]).y;
                Nudge(canvasRect, mover, canvasRect.rect.yMax - UseTextBelowTop + UseLineHalf - top);
                return;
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
            get => FromTop(HandReticle.main != null ? HandReticle.main.compTextUseSubscript : null);
        }

        /// <summary>For the self-test: where the tool prompt is, in the root canvas, from its top edge.</summary>
        internal float UseTextFromTop
        {
            get => FromTop(HandReticle.main != null ? HandReticle.main.compTextUse : null);
        }

        private static float FromTop(TextMeshProUGUI text)
        {
            if (text == null || text.canvas == null)
            {
                return -1f;
            }
            RectTransform canvasRect = (RectTransform)text.canvas.rootCanvas.transform;
            return canvasRect.rect.yMax - CanvasY(canvasRect, text.rectTransform);
        }


        private void UpdatePopup(QuickSlots slots)
        {
            useTextUp = QuickSlotsPlus.Options.Position == HudPosition.BottomCenter;
            if (WheelOpen || overlay.IsOpen || HudSlot < 0)
            {
                // With nothing equipped the HUD icon is gone, and its popup goes with it, not after its fade.
                if (popupGroup.alpha != 0f)
                {
                    popupGroup.alpha = 0f;
                }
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
            // On foot only: in a vehicle its own bar is in use, and the wheel would show the player's.
            if (WheelOpen || overlay.IsOpen || !CanShow(slots))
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
            // Only where Update keeps it open: the PDA showing the player's own bar (not a vehicle's).
            if (WheelOpen || slots == null || item == null || overlay.IsOpen || !Enabled || !PdaOpen() || bar == null || !ReferenceEquals(bar.target, slots))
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
            prompt = null; // keys may have been rebound, or the language changed, since it was last open
            if (!inWorld)
            {
                uGUI_Tooltip.Clear();
            }
            HoveredSlot = -1;
            wheelFromPad = fromPad;
            wheelReleased = false;
            wheelOpenedAt = Time.unscaledTime;

            // In the PDA its own input group keeps the input; taking it would close the PDA.
            MainCameraControl camera = MainCameraControl.main;
            if (inWorld)
            {
                if (camera != null && camera.mouseLookEnabled)
                {
                    camera.mouseLookEnabled = false;
                    mouseLookTaken = true;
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
            // On foot over the rest of the HUD (the compass, its beacon markers, the bar); in the PDA over the PDA.
            if (inWorld)
            {
                ring.Open(this, WheelSlots.Count, false, false, startIndex, root.GetComponentInParent<Canvas>()?.rootCanvas, Pings());
            }
            else
            {
                ring.Open(this, WheelSlots.Count, true, true, startIndex, uGUI_PDA.main);
            }
            ring.SetCentreItem(inWorld ? null : assignItem);
            ring.StickReturnsToCentre = inWorld && QuickSlotsPlus.Options.SelectMode == WheelSelectMode.QuickRelease;
            bool labels = QuickSlotsPlus.Options.wheelShowLabels;
            for (int i = 0; i < WheelSlots.Count; i++)
            {
                ring.SetIcon(i, slots.binding[WheelSlots[i]], labels ? LabelUtil.GetSlotKeyText(WheelSlots[i]) : null);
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
            ring?.Close();
            // Only what the wheel turned off: in the PDA the game's input lock owns it (FPSInputModule
            // turns it back on as the PDA closes, which an "off" saved at opening then undid).
            MainCameraControl camera = MainCameraControl.main;
            if (mouseLookTaken)
            {
                mouseLookTaken = false;
                if (camera != null)
                {
                    camera.mouseLookEnabled = true;
                }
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
            // Nor the stick that aimed it, while it is still held out the way it was.
            if (WheelInput.Gamepad)
            {
                var (left, right) = WheelInput.RawSticks();
                bool leftAimed = left.sqrMagnitude > right.sqrMagnitude;
                Vector2 aimed = leftAimed ? left : right;
                StickLatch.Latch(leftAimed, aimed.x, aimed.y, WheelInput.StickDeadZone);
            }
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
         * the PDA's wheel, which then shows it empty. On foot the overlay clears slots, not the wheel.
         */
        public void ClearHovered()
        {
            QuickSlots slots = PlayerSlots;
            if (!WheelOpen || !Assigning || slots == null || HoveredSlot < 0 || slots.binding[HoveredSlot] == null)
            {
                return;
            }
            slots.Unbind(HoveredSlot);
        }

        // The HUD's ping markers, which the open wheel draws over; found once, again if they go.
        private uGUI_Pings pings;

        private uGUI_Pings Pings()
        {
            if (pings == null)
            {
                pings = FindObjectOfType<uGUI_Pings>();
            }
            return pings;
        }

        /// <summary>Points the wheel at (x, y) from its centre, as the mouse or stick would.</summary>
        public void SetPointer(float x, float y)
        {
            ring.SetPointer(new Vector2(x, y));
            if (WheelOpen)
            {
                UpdateWheel(PlayerSlots);
            }
        }

        public (float x, float y) WheelPosition(int index) => ring.Position(index);

        private void MoveHover(int direction)
        {
            int count = WheelSlots.Count;
            int index = WheelSlots.IndexOf(HoveredSlot);
            index = index < 0 ? (direction > 0 ? 0 : count - 1) : ((index + direction) % count + count) % count;
            ring.PointAt(index);
        }

        private void UpdateWheel(QuickSlots slots)
        {
            if (slots == null)
            {
                return;
            }
            // The stick or the mouse moves the pointer; the item whose sector holds it is hovered.
            ring.UpdatePointer();
            int index = ring.Hovered;
            HoveredSlot = index >= 0 && index < WheelSlots.Count ? WheelSlots[index] : -1;
            // Empty slots (only in the PDA's wheel) show dimmer, so the filled ones read first.
            ring.Draw(drawItem ??= i => PlayerSlots.binding[WheelSlots[i]], WheelSlots.IndexOf(CurrentSlot(slots)));
            // The assign wheel names the item being bound, shown in its middle; the others the hovered one.
            ring.SetNameFor(Assigning ? assignItem : HoveredSlot >= 0 ? slots.binding[HoveredSlot] : null);
            // Quick select picks on letting go of the wheel button; Confirm on a Submit press.
            bool confirm = wheelReleased || QuickSlotsPlus.Options.SelectMode == WheelSelectMode.Confirm;
            bool padConfirm = Assigning && wheelFromPad;
            // Built again only when what it says changes (it formats several buttons): once per open,
            // and when the device or the selection mode does.
            var key = (confirm || padConfirm, WheelInput.Gamepad, Assigning, wheelFromPad);
            if (prompt == null || !key.Equals(promptKey))
            {
                promptKey = key;
                string select = confirm || padConfirm ? WheelInput.SubmitText() : WheelInput.WheelButtonText();
                // Only the PDA's wheel clears slots; on foot that is the overlay's job.
                prompt = WheelInput.Prompt(select, Assigning ? WheelInput.ClearText(wheelFromPad) : null);
            }
            ring.SetPrompt(prompt);
        }

        // Draw's item lookup, made once rather than a new closure each frame.
        private System.Func<int, InventoryItem> drawItem;
        private string prompt;
        private (bool, bool, bool, bool) promptKey;

        // ------------------------------------------------------------------------------------ overlay

        public bool OpenOverlay(bool fromPad = false)
        {
            CloseWheel(false);
            if (!overlay.Open(fromPad))
            {
                return false;
            }
            popupGroup.alpha = 0f; // a popup still fading from a step would show through it
            return true;
        }
    }
}
