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
     * The item wheel mode's full overlay: every quick slot on the same ring as the item wheel
     * (WheelRing), empty ones included. Like the PDA it frees the cursor and stops the player (it is a uGUI_InputGroup),
     * and it can pause the game; but it is never open together with the PDA: it won't open while the
     * PDA is in use, and opening the PDA closes it (PDA_Open_Patch).
     *
     * Mouse: move the pointer and click; the cursor is hidden on the ring, and shown in the item picker,
     * which picks the item under it. Controller: either stick or the D-pad
     * to move, Submit to choose, Cancel to close.
     * Choosing a filled slot equips it and closes the overlay; choosing an empty one lists the items in
     * the inventory that can go on the quickbar, and choosing one of those binds it to that slot.
     */
    public class QuickSlotOverlay : uGUI_InputGroup, IPointerDownHandler
    {
        // Takes the press, so FPSInputModule keeps this group selected instead of looking for another one.
        // Update reads the click itself.
        public void OnPointerDown(PointerEventData eventData) { }

        private const float PickerSize = WheelRing.IconSize * 0.9f;
        // Room under the picker's grid for the item's name, and the box's least half width, so a name fits on one line.
        private const float PickerNameRoom = 44f;
        private const float PickerMinHalfWidth = 170f;

        private RectTransform panel;
        private TextMeshProUGUI title;
        /// <summary>For the self-test: the picker's "Slot N" title (the slot ring has none, like the wheels).</summary>
        internal TextMeshProUGUI TitleText => title;
        private WheelRing ring;
        private readonly List<WheelIcon> pickerIcons = new();
        private uGUI_QuickSlots bar;
        private bool paused;
        private bool closing;
        private bool fromPad;
        private bool padReleased;
        private readonly StickStepper pickerStick = new();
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
        public bool Aimed => ring != null && ring.Aimed;
        internal WheelRing Ring => ring;
        internal void HoverForTest(int index)
        {
            ring.PointAt(index);
            Hovered = PickingFor >= 0 ? index : ring.Hovered;
        }
        // Draw's item lookup, made once rather than a new closure each frame.
        private System.Func<int, InventoryItem> drawItem;
        /// <summary>Texts drawn on each slot cell: the hotkey label only, no separate slot number.</summary>
        internal int CellTextCount(int slot) => ring.Icons[slot].root.GetComponentsInChildren<TextMeshProUGUI>(true).Length;

        internal void Build(Transform parent, uGUI_QuickSlots quickSlots)
        {
            bar = quickSlots;
            var rect = (RectTransform)transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;

            // Its own canvas and raycaster, with a clear full-screen image as a raycast target: a click that
            // hits nothing in an input group makes FPSInputModule deselect the group, which closed the overlay.
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = 100;
            // The HUD canvas is world space, drawn by the GUI camera: the game's raycaster knows that camera.
            gameObject.AddComponent<uGUI_GraphicRaycaster>().guiCameraSpace = true;
            var catcher = gameObject.AddComponent<Image>();
            catcher.color = Color.clear;
            catcher.raycastTarget = true;

            var panelObject = new GameObject("Panel", typeof(RectTransform));
            panelObject.layer = gameObject.layer;
            panel = (RectTransform)panelObject.transform;
            RectTransformExtensions.SetParams(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), rect);

            // The hovered item's name above the ring, as on both wheels.
            ring = new WheelRing(panel, bar, "Ring") { NameAboveRing = true };
            title = LabelUtil.NewText(panel, "Title", 40f);
            for (int i = 0; i < PickerGrid.Max; i++)
            {
                // In the ring's own root, over its backdrop: on the panel the blur backdrop covered them.
                pickerIcons.Add(new WheelIcon(ring.Root, bar, "Pick" + i, false));
            }
        }

        internal void Layout()
        {
            foreach (WheelIcon icon in pickerIcons)
            {
                icon.SetSize(PickerSize);
            }
        }

        private static QuickSlots Slots => Inventory.main != null ? Inventory.main.quickSlots : null;

        private int Count => Slots != null ? Mathf.Min(Slots.slotCount, ring.Icons.Count) : 0;

        // ------------------------------------------------------------------------------------ open / close

        /*
         * fromPad: opened by a controller's Cycle previous, the moment it was pressed. Letting go
         * quickly without aiming closes it again and steps to the previous item, so tapping still
         * steps; with quick select, letting go after aiming picks the slot aimed at.
         */
        public bool Open(bool fromPad = false)
        {
            if (IsOpen || !ItemWheel.CanShow(Slots))
            {
                return false; // with no slots there is nothing to show or fill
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
            gameObject.SetActive(true);
            transform.SetAsLastSibling();
            // Its input group first: selecting it unlocks the cursor, which the ring then locks and hides.
            Select(lockMovement: true);
            // The pointer starts towards the equipped item.
            ring.UiOwner = true;
            ring.Open(this, Count, false, false, ItemWheel.CurrentSlot(Slots));
            ring.UpdateHovered();
            Hovered = ring.Hovered;
            ShowSlots();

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
            ring?.Close();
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
            if (!ItemWheel.CanShow(Slots))
            {
                Close();
                return;
            }
            // The slot count changed under it (the options, a redraw): lay the ring out again for the new bar.
            if (Mathf.Min(Slots.slotCount, ring.Icons.Count) != ring.Count || PickingFor >= Slots.slotCount)
            {
                PickingFor = -1;
                Hovered = -1;
                ring.Resize(Count);
                ShowSlots();
                return;
            }

            // Right click / triangle empties the hovered slot; while picking an item it backs out instead.
            if (WheelInput.ClearDown(fromPad) && PickingFor < 0)
            {
                ClearSlot(Hovered);
                return;
            }
            // Reload (R / X / square) pins the hovered slot's item to it, or unpins it.
            if (WheelInput.PinDown && PickingFor < 0)
            {
                PinSlot(Hovered);
                return;
            }
            // Closed by its own key, the game's cancel, or (keyboard and mouse) the wheel button, as the
            // prompt shows: right click is Clear here. Right click backs out of the picker.
            if (WheelInput.OverlayDown || GameInput.GetButtonDown(GameInput.Button.UICancel) || (!fromPad && WheelInput.WheelDown)
                || (PickingFor >= 0 && Input.GetMouseButtonDown(1)))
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
            if (Navigate(count) < 0)
            {
                Aim(count);
            }

            bool heldForTest = ItemWheel.Instance != null && ItemWheel.Instance.HoldForTest;
            if (fromPad && !padReleased && !heldForTest && !GameInput.GetButtonHeld(GameInput.Button.CyclePrev))
            {
                padReleased = true;
                float heldFor = Time.unscaledTime - openedAt;
                // Always confirmed with a button; only the quick wheel equips on letting go.
                switch (WheelRules.OnRelease(WheelSelectMode.Confirm, true, heldFor, Aimed, ItemWheel.TapTime))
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

            // A click or a controller's Submit chooses what the pointer is on.
            // In the picker a click counts only on an item.
            bool missed = PickingFor >= 0 && !fromPad && !WheelInput.Gamepad && PickerItemAt(ring.MouseInRing(), PickerItems.Count) < 0;
            if (WheelInput.SubmitDown(fromPad) && !missed)
            {
                Choose(Hovered);
                if (!IsOpen)
                {
                    return;
                }
            }
            Refresh();
        }

        /*
         * The stick or the mouse moves the ring's pointer, as on the item wheel: on the ring the slot
         * whose sector holds it is hovered; while picking an item, the item whose direction from the
         * middle is closest to the pointer's.
         */
        private void Aim(int count)
        {
            if (PickingFor >= 0 && !WheelInput.Gamepad)
            {
                // Mouse in the picker: the cursor shows, and the item under it is hovered.
                ring.ShowCursor(true);
                int under = PickerItemAt(ring.MouseInRing(), count);
                if (under >= 0)
                {
                    Hovered = under;
                }
                return;
            }
            ring.ShowCursor(false);
            if (PickingFor < 0)
            {
                ring.UpdatePointer();
                Hovered = ring.Hovered;
                return;
            }
            // The item grid with a controller: either stick steps along it like the d-pad (left and
            // right in order, wrapping), not by its direction from the middle as on the ring.
            var (left, right) = WheelInput.RawSticks();
            Vector2 stick = left.sqrMagnitude >= right.sqrMagnitude ? left : right;
            var (dx, dy) = pickerStick.Update(stick.x, stick.y, WheelInput.StickDeadZone, Time.unscaledTime);
            if (dx != 0 || dy != 0)
            {
                Hovered = PickerGrid.Move(Hovered, dx, dy, count);
            }
        }

        /// <summary>The picker item whose square (a grid step across) holds point, or -1.</summary>
        private static int PickerItemAt(Vector2 point, int count) => PickerGrid.ItemAt(point.x, point.y, count, PickerNameRoom / 2f);

        private int Navigate(int count)
        {
            // Cycle previous / next (the d-pad's left and right by default) step round in slot order; up and
            // down go by direction. Not UILeft / UIRight, which are the same d-pad buttons and would move twice.
            int dx = 0, dy = 0;
            if (GameInput.GetButtonDown(GameInput.Button.CyclePrev)) dx = -1;
            else if (GameInput.GetButtonDown(GameInput.Button.CycleNext)) dx = 1;
            else if (GameInput.GetButtonDown(GameInput.Button.UIUp)) dy = -1;
            else if (GameInput.GetButtonDown(GameInput.Button.UIDown)) dy = 1;
            if (dx == 0 && dy == 0)
            {
                return -1;
            }
            if (PickingFor >= 0)
            {
                // The item grid: Cycle steps along it, as left and right did.
                Hovered = PickerGrid.Move(Hovered, dx, dy, count);
                return Hovered;
            }
            ring.PointAt(dx != 0 ? OverlayRing.Step(Hovered, dx, count) : OverlayRing.Move(Hovered, dx, dy, count));
            Hovered = ring.Hovered;
            return Hovered;
        }

        /// <summary>Empties a slot, as the clear button does on the hovered one.</summary>
        private static WheelIcon.PinMark PinFor(InventoryItem item, TechType reserved, bool faint)
        {
            if (faint)
            {
                return WheelIcon.PinMark.Pinned;
            }
            if (item == null)
            {
                return WheelIcon.PinMark.None;
            }
            return reserved != TechType.None && item.techType == reserved ? WheelIcon.PinMark.Pinned : WheelIcon.PinMark.Hint;
        }

        // Clearing a slot unpins it too (also a faint one, whose item isn't carried), so the item doesn't come back.
        public void ClearSlot(int index)
        {
            QuickSlots slots = Slots;
            if (!IsOpen || slots == null || index < 0 || index >= slots.slotCount)
            {
                return;
            }
            InventoryItem item = slots.binding[index];
            TechType reserved = ReservedSlots.PerSlot(Patches.ItemHelper.Allowed, index + 1)[index];
            bool pinned = reserved != TechType.None && (item == null || item.techType == reserved);
            if (item == null && !pinned)
            {
                return;
            }
            if (pinned)
            {
                Patches.ItemHelper.TogglePin(reserved, index, out _);
            }
            if (item != null)
            {
                slots.Unbind(index);
            }
            ShowSlots();
            // Stays on the slot just emptied, ready to pick something else for it.
            ring.PointAt(index);
            Hovered = ring.Hovered;
        }

        /*
         * Reserves slot index for the item in it (or, empty, frees the slot): pinned, the item goes back
         * there when picked up again, and other pickups keep out, as allowItems.json entries do (it is
         * written there). Pinning a slot that is already pinned to its item unpins it.
         */
        public void PinSlot(int index)
        {
            QuickSlots slots = Slots;
            if (!IsOpen || slots == null || index < 0 || index >= slots.slotCount)
            {
                return;
            }
            InventoryItem item = slots.binding[index];
            TechType techType = item != null ? item.techType : ReservedSlots.PerSlot(Patches.ItemHelper.Allowed, index + 1)[index];
            if (techType == TechType.None || !Patches.ItemHelper.TogglePin(techType, index, out _))
            {
                return;
            }
            ShowSlots();
            ring.PointAt(index);
            Hovered = ring.Hovered;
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
                int slot = PickingFor;
                if (index < PickerItems.Count)
                {
                    slots.Bind(slot, PickerItems[index]);
                }
                PickingFor = -1;
                ShowSlots();
                ring.PointAt(slot);
                Hovered = ring.Hovered;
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
            QuickSlots slots = Slots;
            ring.ShowIcons(true);
            // A slot pinned to its item shows a green pin; one whose item isn't pinned there shows the grey
            // hint while hovered (Pin pins it). Empty with none carried, a pinned slot shows its item faint
            // and grey. Plain empty slots show no pin: Pin pins what is in the slot.
            TechType[] reserved = ReservedSlots.PerSlot(Patches.ItemHelper.Allowed, count);
            Inventory inventory = Inventory.main;
            for (int i = 0; i < count; i++)
            {
                InventoryItem item = slots.binding[i];
                bool faint = Core.Reservations.ShowFaint(reserved[i] != TechType.None, item == null,
                    item == null && reserved[i] != TechType.None && inventory != null ? inventory.GetPickupCount(reserved[i]) : 1);
                ring.SetIcon(i, item, LabelUtil.GetSlotKeyText(i), faint ? reserved[i] : TechType.None, PinFor(item, reserved[i], faint));
            }
            foreach (WheelIcon icon in pickerIcons)
            {
                icon.Active = false;
            }
            ring.ResetLayout();
            // No title: the hovered item's name goes above the ring, where it is on the wheels.
            SetText(title, "", ring.BackdropRadius + 40f);
            ring.SetPrompt(WheelInput.Prompt(WheelInput.SubmitText(), WheelInput.ClearText(fromPad), WheelInput.PinText()));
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
                if (PickerItems.Count >= PickerGrid.Max)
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
            pickerStick.WaitForRelease(); // the stick that aimed at the slot steps nothing until let go
            ring.ShowIcons(false);
            int count = PickerItems.Count;
            int columns = Mathf.Min(PickerGrid.Columns, count);
            int rows = PickerGrid.Rows(count);
            float step = PickerGrid.Step;
            for (int i = 0; i < pickerIcons.Count; i++)
            {
                WheelIcon icon = pickerIcons[i];
                icon.Active = i < count;
                if (i >= count)
                {
                    continue;
                }
                // The grid sits a little high in the box, leaving the bottom for the name.
                var (x, y) = PickerGrid.Position(i, count, PickerNameRoom / 2f);
                icon.SetPosition(x, y);
                icon.SetItem(PickerItems[i]);
            }
            float top = rows / 2f * step;
            float halfWidth = Mathf.Max((columns - 1) / 2f * step + PickerSize / 2f, PickerMinHalfWidth);
            // A rounded box round the grid and the name under it, the prompt under the box, so no text crosses another.
            ring.SetBackdropBox(halfWidth + RingLayout.BackdropPadding * 3f, top + PickerNameRoom / 2f + RingLayout.BackdropPadding * 2f);
            ring.SetNameAt(-top - PickerNameRoom / 2f + 4f); // the name's bottom edge, under the grid
            // The game's own "Slot N" (OptionSlot1-5; this mod registers OptionSlot6-20).
            SetText(title, Language.main.Get("OptionSlot" + (slot + 1)), ring.BackdropRadius + 40f);
            ring.SetPrompt(WheelInput.Prompt(WheelInput.SubmitText()));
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
                ring.Draw(drawItem ??= i => Slots.binding[i], ItemWheel.CurrentSlot(slots));
                hoveredItem = Hovered >= 0 && Hovered < Count ? slots.binding[Hovered] : null;
            }
            ring.SetNameFor(hoveredItem);
        }
    }
}
