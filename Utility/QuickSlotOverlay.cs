using System.Collections.Generic;
using QuickSlotsPlus.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UWE;

namespace QuickSlotsPlus.Utility
{
    /*
     * The item wheel mode's full overlay: every quick slot in a grid, empty ones included, over a
     * dimmed screen. Like the PDA it frees the cursor and stops the player (it is a uGUI_InputGroup),
     * and it can pause the game; but it is never open together with the PDA: it won't open while the
     * PDA is in use, and opening the PDA closes it (PDA_Open_Patch).
     *
     * Mouse: hover and click. Controller: D-pad or left stick to move, Submit to choose, Cancel to close.
     * Choosing a filled slot equips it and closes the overlay; choosing an empty one lists the items in
     * the inventory that can go on the quickbar, and choosing one of those binds it to that slot.
     */
    public class QuickSlotOverlay : uGUI_InputGroup, IPointerDownHandler
    {
        // Takes the press, so FPSInputModule keeps this group selected instead of looking for another one.
        // Update reads the click itself.
        public void OnPointerDown(PointerEventData eventData) { }

        private const float CellSize = 76f;
        private const float CellStep = 112f;
        private const int PickerColumns = 8;
        private const int PickerMax = 32;

        public const string TitleKey = "OverlayTitle";
        private const string TitleEnglish = "Quick Slots";

        private RectTransform panel;
        private TextMeshProUGUI title;
        private TextMeshProUGUI itemName;
        private TextMeshProUGUI prompt;
        private WheelPointer arrow;
        private Vector2 aimPoint;
        private bool aimFromStick;
        private readonly StickFilter stick = new();
        private float ringRadius;
        private readonly List<WheelIcon> cells = new();
        private readonly List<WheelIcon> pickerIcons = new();
        private uGUI_QuickSlots bar;
        private bool paused;
        private bool closing;
        private bool fromPad;
        private bool padReleased;
        private float openedAt;

        /*
         * The overlay's own FreezeTime id. The game's ids are each set every frame by their owner (the
         * PDA clears Id.PDA whenever it is closed, and Id.TextInput was cleared too), so a borrowed id
         * unpaused the game again at once. FreezeTime looks each id up in freezerInfo, so it gets an
         * entry there, with the PDA's pause bus so the sound pauses the way it does in the PDA.
         */
        public static readonly FreezeTime.Id PauseId = RegisterPauseId();

        private static FreezeTime.Id RegisterPauseId()
        {
            var id = (FreezeTime.Id)0x5153;
            if (!FreezeTime.freezerInfo.ContainsKey(id))
            {
                FreezeTime.freezerInfo[id] = new FreezeTime.Info
                {
                    bus = FreezeTime.freezerInfo.TryGetValue(FreezeTime.Id.PDA, out FreezeTime.Info pda) ? pda.bus : null,
                    pauseMusic = false,
                };
            }
            return id;
        }

        public bool IsOpen { get; private set; }
        public bool Paused => paused;
        public int Hovered { get; private set; } = -1;
        /// <summary>The empty slot the item picker is filling, or -1 while the slot grid shows.</summary>
        public int PickingFor { get; private set; } = -1;
        public List<InventoryItem> PickerItems { get; } = new();
        /// <summary>A stick has aimed since it opened.</summary>
        public bool Aimed { get; private set; }
        internal WheelPointer Pointer => arrow;
        internal float RingRadius => ringRadius;
        internal float CellSizeNow => CellSize;
        internal string PromptText => prompt != null ? prompt.text : "";
        internal IReadOnlyList<WheelIcon> Cells => cells;
        internal void HoverForTest(int index) => Hovered = index;
        internal (float x, float y) CellPosition(int slot) => (cells[slot].root.anchoredPosition.x, cells[slot].root.anchoredPosition.y);
        internal bool CellHasLabel(int slot) => cells[slot].label != null && cells[slot].label.gameObject.activeSelf;
        /// <summary>Texts drawn on each slot cell: the hotkey label only, no separate slot number.</summary>
        internal int CellTextCount(int slot) => cells[slot].root.GetComponentsInChildren<TextMeshProUGUI>(true).Length;

        internal void Build(Transform parent, uGUI_QuickSlots quickSlots)
        {
            bar = quickSlots;
            var rect = (RectTransform)transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;

            // Its own canvas and raycaster, with the dimmed backdrop as a raycast target: a click that hits
            // nothing in an input group makes FPSInputModule deselect the group, which closed the overlay.
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = 100;
            // The HUD canvas is world space, drawn by the GUI camera: the game's raycaster knows that camera.
            gameObject.AddComponent<uGUI_GraphicRaycaster>().guiCameraSpace = true;
            var dim = gameObject.AddComponent<Image>();
            dim.color = new Color(0f, 0.02f, 0.05f, 0.82f);
            dim.raycastTarget = true;

            var panelObject = new GameObject("Panel", typeof(RectTransform));
            panelObject.layer = gameObject.layer;
            panel = (RectTransform)panelObject.transform;
            RectTransformExtensions.SetParams(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), rect);

            arrow = new WheelPointer(panel);
            title = LabelUtil.NewText(panel, "Title", 40f);
            itemName = LabelUtil.NewText(panel, "ItemName", 28f);
            prompt = LabelUtil.NewText(panel, "Prompt", 22f);
            for (int i = 0; i < 20; i++)
            {
                cells.Add(new WheelIcon(panel, bar, "Slot" + (i + 1), true));
            }
            for (int i = 0; i < PickerMax; i++)
            {
                pickerIcons.Add(new WheelIcon(panel, bar, "Pick" + i, false));
            }
        }

        internal void Layout()
        {
            foreach (WheelIcon cell in cells)
            {
                cell.SetSize(CellSize);
            }
            foreach (WheelIcon icon in pickerIcons)
            {
                icon.SetSize(CellSize * 0.8f);
            }
        }

        private static QuickSlots Slots => Inventory.main != null ? Inventory.main.quickSlots : null;

        private int Count => Slots != null ? Mathf.Min(Slots.slotCount, cells.Count) : 0;

        // ------------------------------------------------------------------------------------ open / close

        /*
         * fromPad: opened by a controller's Cycle previous, the moment it was pressed. Letting go
         * quickly without aiming closes it again and steps to the previous item, so tapping still
         * steps; with quick select, letting go after aiming picks the slot aimed at.
         */
        public bool Open(bool fromPad = false)
        {
            Player player = Player.main;
            if (IsOpen || player == null || Slots == null || player.GetMode() != Player.Mode.Normal || player.cinematicModeActive)
            {
                return false;
            }
            PDA pda = player.GetPDA();
            if (pda != null && pda.isInUse)
            {
                return false;
            }
            if (FPSInputModule.current != null && FPSInputModule.current.lastGroup != null)
            {
                return false; // another menu has the input
            }

            IsOpen = true;
            closing = false;
            PickingFor = -1;
            this.fromPad = fromPad;
            padReleased = !fromPad;
            openedAt = Time.unscaledTime;
            Aimed = false;
            stick.Reset();
            Hovered = Mathf.Clamp(ItemWheel.CurrentSlot(Slots), 0, Mathf.Max(0, Count - 1));
            gameObject.SetActive(true);
            transform.SetAsLastSibling();
            ShowSlots();
            Select(lockMovement: true);

            if (OverlayRules.ShouldPause(QuickSlotsPlus.Options.Pause, MiscSettings.pdaPause))
            {
                FreezeTime.Begin(PauseId);
                paused = true;
            }
            // The key or button that opened it must not also count as a press inside it.
            GameInput.ClearInput();
            return true;
        }

        public void Close()
        {
            if (!IsOpen || closing)
            {
                return;
            }
            closing = true;
            IsOpen = false;
            PickingFor = -1;
            arrow?.Hide();
            if (paused)
            {
                FreezeTime.End(PauseId);
                paused = false;
            }
            Deselect();
            gameObject.SetActive(false);
            GameInput.ClearInput();
            closing = false;
        }

        // Escape (uGUI_InputGroup.Update) and anything else that takes the input away.
        public override void OnDeselect()
        {
            base.OnDeselect();
            Close();
        }

        public override void OnDisable()
        {
            base.OnDisable();
            Close();
        }

        private void OnDestroy()
        {
            if (paused)
            {
                FreezeTime.End(PauseId);
                paused = false;
            }
        }

        // ------------------------------------------------------------------------------------ per frame

        public override void Update()
        {
            base.Update();
            if (!IsOpen)
            {
                return;
            }
            Player player = Player.main;
            PDA pda = player != null ? player.GetPDA() : null;
            if (player == null || Slots == null || player.GetMode() != Player.Mode.Normal || (pda != null && pda.isInUse))
            {
                Close();
                return;
            }

            // Right click / triangle empties the hovered slot; while picking an item it backs out instead.
            if (WheelInput.ClearDown(fromPad) && PickingFor < 0)
            {
                ClearSlot(Hovered);
                return;
            }
            if (WheelInput.OverlayDown || GameInput.GetButtonDown(GameInput.Button.UICancel) || (PickingFor >= 0 && Input.GetMouseButtonDown(1)))
            {
                if (PickingFor >= 0)
                {
                    PickingFor = -1;
                    ShowSlots();
                }
                else
                {
                    Close();
                }
                return;
            }

            int count = PickingFor >= 0 ? PickerItems.Count : Count;
            int moved = Navigate(count);
            bool mouseMoved = Input.GetAxisRaw("Mouse X") != 0f || Input.GetAxisRaw("Mouse Y") != 0f;
            if (moved < 0 && mouseMoved)
            {
                int under = IndexUnderMouse(count);
                if (under >= 0)
                {
                    Hovered = under;
                }
            }
            AimWithStick(count);

            bool heldForTest = ItemWheel.Instance != null && ItemWheel.Instance.HoldForTest;
            if (fromPad && !padReleased && !heldForTest && !GameInput.GetButtonHeld(GameInput.Button.CyclePrev))
            {
                padReleased = true;
                float heldFor = Time.unscaledTime - openedAt;
                switch (WheelRules.OnRelease(QuickSlotsPlus.Options.SelectMode, true, heldFor, Aimed, ItemWheel.TapTime))
                {
                    case WheelRelease.Step:
                        Close();
                        ItemWheel.Instance?.Step(-1);
                        return;
                    case WheelRelease.Apply:
                        Choose(Hovered);
                        if (!IsOpen)
                        {
                            return;
                        }
                        break;
                }
            }

            // UISubmit is also the left mouse button, so a mouse click counts only on a slot, and only
            // a controller's Submit chooses the highlighted one.
            int clicked = Input.GetMouseButtonDown(0) ? IndexUnderMouse(count) : -1;
            bool submit = WheelInput.Gamepad && GameInput.GetButtonDown(GameInput.Button.UISubmit);
            if (clicked >= 0 || submit)
            {
                Choose(clicked >= 0 ? clicked : Hovered);
                if (!IsOpen)
                {
                    return;
                }
            }
            Refresh();
        }

        /*
         * Either stick points at a slot on the ring, as on the item wheel; while picking an item, at
         * the item whose direction from the middle is closest. Up is up whatever invert-look says.
         */
        private void AimWithStick(int count)
        {
            Vector2 raw = WheelInput.AimRaw();
            bool changed = stick.Update(raw.x, raw.y, WheelInput.StickDeadZone, Time.unscaledTime);
            // The marker follows the stick only while it is held out; the D-pad moves the hover otherwise.
            aimFromStick = count > 0 && stick.HasDirection && raw.magnitude > WheelInput.StickDeadZone;
            if (!changed || count <= 0)
            {
                return;
            }
            Vector2 aim = new(stick.Direction.x, stick.Direction.y);
            Aimed = true;
            if (PickingFor < 0)
            {
                Hovered = WheelGeometry.StickyIndexAt(aim.x, aim.y, count, 0f, Hovered);
                aimPoint = aim.normalized * ringRadius;
                return;
            }
            Vector2 direction = aim.normalized;
            float best = -2f;
            for (int i = 0; i < count && i < pickerIcons.Count; i++)
            {
                Vector2 position = pickerIcons[i].root.anchoredPosition;
                float dot = position.sqrMagnitude < 1f ? 0f : Vector2.Dot(direction, position.normalized);
                if (dot > best)
                {
                    best = dot;
                    Hovered = i;
                }
            }
            aimFromStick = false;
        }

        private int Navigate(int count)
        {
            int dx = 0, dy = 0;
            if (GameInput.GetButtonDown(GameInput.Button.UILeft)) dx = -1;
            else if (GameInput.GetButtonDown(GameInput.Button.UIRight)) dx = 1;
            else if (GameInput.GetButtonDown(GameInput.Button.UIUp)) dy = -1;
            else if (GameInput.GetButtonDown(GameInput.Button.UIDown)) dy = 1;
            if (dx == 0 && dy == 0)
            {
                return -1;
            }
            Hovered = PickingFor >= 0 ? PickerMove(Hovered, dx, dy, count) : OverlayRing.Move(Hovered, dx, dy, count);
            return Hovered;
        }

        private static int PickerMove(int index, int dx, int dy, int count)
        {
            if (count <= 0)
            {
                return -1;
            }
            int next = index < 0 ? 0 : index + dx + dy * PickerColumns;
            return Mathf.Clamp(next, 0, count - 1);
        }

        private int IndexUnderMouse(int count)
        {
            Camera camera = SNCameraRoot.main != null ? SNCameraRoot.main.guiCam : MainCamera.camera;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(panel, Input.mousePosition, camera, out Vector2 local))
            {
                return -1;
            }
            List<WheelIcon> icons = PickingFor >= 0 ? pickerIcons : cells;
            float half = (PickingFor >= 0 ? CellSize * 0.8f : CellSize) * 0.6f;
            for (int i = 0; i < count && i < icons.Count; i++)
            {
                Vector2 centre = icons[i].root.anchoredPosition;
                if (Mathf.Abs(local.x - centre.x) <= half && Mathf.Abs(local.y - centre.y) <= half)
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>Empties a slot, as the clear button does on the hovered one.</summary>
        public void ClearSlot(int index)
        {
            QuickSlots slots = Slots;
            if (!IsOpen || slots == null || index < 0 || index >= slots.slotCount || slots.binding[index] == null)
            {
                return;
            }
            slots.Unbind(index);
            ShowSlots();
            Hovered = index;
        }

        /// <summary>When a held controller button opened the overlay, its release is timed from the press.</summary>
        internal void PressedAt(float time)
        {
            if (IsOpen)
            {
                openedAt = time;
            }
        }

        /// <summary>Choose a slot (or, while picking, an item), as a click or Submit does.</summary>
        public void Choose(int index)
        {
            QuickSlots slots = Slots;
            if (slots == null || index < 0)
            {
                return;
            }
            if (PickingFor >= 0)
            {
                if (index < PickerItems.Count)
                {
                    slots.Bind(PickingFor, PickerItems[index]);
                    Hovered = PickingFor;
                }
                PickingFor = -1;
                ShowSlots();
                return;
            }
            if (index >= Count)
            {
                return;
            }
            if (slots.binding[index] != null)
            {
                if (ItemWheel.IsSelectable(slots, index))
                {
                    ItemWheel.Equip(slots, index);
                }
                Close();
                return;
            }
            ShowPicker(index);
        }

        // ------------------------------------------------------------------------------------ drawing

        private void ShowSlots()
        {
            int count = Count;
            // A ring like the item wheel's: the first slot at the top, the rest clockwise.
            float radius = OverlayRing.Radius(count, CellStep);
            ringRadius = radius;
            for (int i = 0; i < cells.Count; i++)
            {
                WheelIcon cell = cells[i];
                cell.Active = i < count;
                if (i >= count)
                {
                    continue;
                }
                var (x, y) = WheelGeometry.Position(i, count, radius);
                cell.SetPosition(x, y);
                cell.SetLabel(LabelUtil.GetSlotKeyText(i));
            }
            foreach (WheelIcon icon in pickerIcons)
            {
                icon.Active = false;
            }
            // The title above the ring, the hovered item's name in its middle.
            SetText(title, Translations.Get(TitleKey, TitleEnglish), radius + CellSize / 2f + 50f);
            SetText(itemName, "", 0f);
            SetText(prompt, WheelInput.Prompt(WheelInput.SubmitText(), WheelInput.ClearText(fromPad)), -(radius + CellSize / 2f + 50f));
            Refresh();
        }

        private void ShowPicker(int slot)
        {
            QuickSlots slots = Slots;
            PickerItems.Clear();
            var seen = new HashSet<TechType>();
            foreach (InventoryItem item in Inventory.main.container)
            {
                if (item == null || slots.GetSlotByItem(item) >= 0 || !Inventory.main.GetCanBindItem(item) || !seen.Add(item.techType))
                {
                    continue;
                }
                PickerItems.Add(item);
                if (PickerItems.Count >= PickerMax)
                {
                    break;
                }
            }
            if (PickerItems.Count == 0)
            {
                return; // nothing to put there
            }

            PickingFor = slot;
            Hovered = 0;
            arrow.Hide();
            foreach (WheelIcon cell in cells)
            {
                cell.Active = false;
            }
            int count = PickerItems.Count;
            int columns = Mathf.Min(PickerColumns, count);
            int rows = (count + PickerColumns - 1) / PickerColumns;
            float step = CellStep * 0.85f;
            for (int i = 0; i < pickerIcons.Count; i++)
            {
                WheelIcon icon = pickerIcons[i];
                icon.Active = i < count;
                if (i >= count)
                {
                    continue;
                }
                int column = i % PickerColumns, row = i / PickerColumns;
                int inRow = Mathf.Min(columns, count - row * PickerColumns);
                icon.SetPosition((column - (inRow - 1) / 2f) * step, ((rows - 1) / 2f - row) * step);
                icon.SetItem(PickerItems[i]);
            }
            float top = rows / 2f * step;
            // The game's own "Slot N" (OptionSlot1-5; this mod registers OptionSlot6-20).
            SetText(title, Language.main.Get("OptionSlot" + (slot + 1)), top + 50f);
            SetText(itemName, "", -top - 30f);
            SetText(prompt, WheelInput.Prompt(WheelInput.SubmitText()), -top - 80f);
            Refresh();
        }

        private static void SetText(TextMeshProUGUI text, string value, float y)
        {
            if (text == null)
            {
                return;
            }
            text.text = value;
            text.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 900f);
            text.rectTransform.anchoredPosition = new Vector2(0f, y);
        }

        private void Refresh()
        {
            QuickSlots slots = Slots;
            if (slots == null)
            {
                return;
            }
            InventoryItem hoveredItem = null;
            if (PickingFor >= 0)
            {
                for (int i = 0; i < PickerItems.Count && i < pickerIcons.Count; i++)
                {
                    pickerIcons[i].SetRing(i == Hovered);
                }
                hoveredItem = Hovered >= 0 && Hovered < PickerItems.Count ? PickerItems[Hovered] : null;
            }
            else
            {
                int current = ItemWheel.CurrentSlot(slots);
                int count = Count;
                for (int i = 0; i < count; i++)
                {
                    InventoryItem item = slots.binding[i];
                    cells[i].SetItem(item);
                    cells[i].SetRing(i == Hovered);
                    cells[i].SetAlpha(item != null ? 1f : 0.45f);
                    cells[i].SetSize(i == current ? CellSize * 1.12f : CellSize);
                }
                hoveredItem = Hovered >= 0 && Hovered < count ? slots.binding[Hovered] : null;
                // The marker follows the stick or the mouse (on the D-pad, the slot); lines set the hovered slot's sector apart.
                if (Hovered >= 0 && Hovered < count)
                {
                    Vector2 pointer = cells[Hovered].root.anchoredPosition;
                    Camera camera = SNCameraRoot.main != null ? SNCameraRoot.main.guiCam : MainCamera.camera;
                    if (aimFromStick)
                    {
                        pointer = aimPoint;
                    }
                    else if (!WheelInput.Gamepad && RectTransformUtility.ScreenPointToLocalPointInRectangle(panel, Input.mousePosition, camera, out Vector2 mouse)
                        && mouse.sqrMagnitude > 1f)
                    {
                        pointer = mouse;
                    }
                    arrow.Show(pointer, Hovered, count, ringRadius, CellSize, Hovered == ItemWheel.CurrentSlot(slots) ? CellSize * 1.12f : CellSize);
                }
                else
                {
                    arrow.Hide();
                }
            }
            if (itemName != null)
            {
                string text = hoveredItem != null ? Language.main.Get(hoveredItem.techType.AsString()) : "";
                if (itemName.text != text)
                {
                    itemName.text = text;
                }
            }
        }
    }
}
