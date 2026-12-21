using System.Collections.Generic;
using QuickSlotsPlus.Core;
using QuickSlotsPlus.Patches;
using UnityEngine;

namespace QuickSlotsPlus.Utility
{
    /*
     * Reserved slots (allowItems.json, or pinned with Pin) on the classic bar. While a reserved slot is
     * empty and none of its item is carried, the item shows in it faint and grey, so you can see what
     * goes there. While the PDA inventory is open the bar shows pins too, as the overlay does: green on a
     * slot pinned to its item, the grey hint on the hovered slot holding an unpinned item, and Pin
     * (Reload) on the hovered slot pins or unpins it. That is how Classic Bar players pin. The inventory's
     * own items of a pinned kind get the green pin too (PinnedItems).
     *
     * Lives on the uGUI_QuickSlots object, next to ItemWheel. In play it looks at the slots four times a
     * second and at the file once a second (or at once after a pin); with the PDA open every frame, for
     * the hover. Marks are made only for slots that need one, and nothing makes garbage while nothing changes.
     */
    internal sealed class ReservedSlots : MonoBehaviour
    {
        private const float SlotsEvery = 0.25f, FileEvery = 1f;

        /// <summary>The bar's icon under the mouse (uGUI_QuickSlots_Hover_Patch), or null.</summary>
        internal static uGUI_ItemIcon PointerIcon;

        /// <summary>For the self-test: act as if the PDA inventory were open, or closed (null: as it is).</summary>
        internal static bool? PdaForTest = null;

        /// <summary>For the self-test: the hovered slot while the PDA is open, in place of the pointer (-1: none).</summary>
        internal static int? HoverForTest = null;

        private uGUI_QuickSlots bar;
        private uGUI_ItemIcon[] madeFor;
        private WheelIcon[] marks = new WheelIcon[0];
        private TechType[] reserved = new TechType[0];
        private IReadOnlyDictionary<string, int> table;
        private int version = -1;
        private float slotsAt, fileAt;

        public static ReservedSlots Instance { get; private set; }

        internal static void Attach(uGUI_QuickSlots bar)
        {
            ReservedSlots slots = bar.GetComponent<ReservedSlots>() ?? bar.gameObject.AddComponent<ReservedSlots>();
            slots.bar = bar;
            Instance = slots;
            slots.Refresh(true);
        }

        /// <summary>For the self-test: the mark over the bar's slot (its pin and faint item), or null.</summary>
        internal WheelIcon MarkAt(int slot) => slot >= 0 && slot < marks.Length ? marks[slot] : null;

        private void Update()
        {
            bool pda = PdaOpen();
            if (pda && WheelInput.PinDown && Pin(Hovered()))
            {
                return;
            }
            if (pda || Time.unscaledTime >= slotsAt || version != ItemHelper.Version)
            {
                Refresh(false);
            }
        }

        private static bool PdaOpen()
        {
            if (PdaForTest.HasValue)
            {
                return PdaForTest.Value;
            }
            PDA pda = Player.main != null ? Player.main.GetPDA() : null;
            return pda != null && pda.isInUse && uGUI_PDA.main != null && uGUI_PDA.main.currentTabType == PDATab.Inventory;
        }

        // The slot under the mouse, or the one a controller has selected, or -1.
        private int Hovered()
        {
            if (HoverForTest.HasValue)
            {
                return HoverForTest.Value;
            }
            uGUI_ItemIcon[] icons = bar != null ? bar.icons : null;
            if (icons == null)
            {
                return -1;
            }
            uGUI_ItemIcon hovered = PointerIcon != null ? PointerIcon : UISelection.selected as uGUI_ItemIcon;
            return hovered != null ? System.Array.IndexOf(icons, hovered) : -1;
        }

        // Pin on the bar's slot: pins its item there, or unpins it (a faint slot too). Whether anything changed.
        private bool Pin(int slot)
        {
            QuickSlots slots = Inventory.main != null ? Inventory.main.quickSlots : null;
            if (slots == null || slot < 0 || slot >= slots.binding.Length || !ReferenceEquals(bar.target, slots))
            {
                return false;
            }
            InventoryItem item = slots.binding[slot];
            TechType techType = item != null ? item.techType : slot < reserved.Length ? reserved[slot] : TechType.None;
            if (techType == TechType.None || !ItemHelper.TogglePin(techType, slot, out _))
            {
                return false;
            }
            Refresh(true);
            return true;
        }

        internal void Refresh(bool readFile)
        {
            slotsAt = Time.unscaledTime + SlotsEvery;
            if (bar == null)
            {
                return;
            }
            if (readFile || version != ItemHelper.Version || Time.unscaledTime >= fileAt)
            {
                fileAt = Time.unscaledTime + FileEvery;
                version = ItemHelper.Version;
                IReadOnlyDictionary<string, int> now = ItemHelper.Allowed;
                if (!ReferenceEquals(now, table))
                {
                    table = now;
                    reserved = PerSlot(table, marks.Length); // the marks stay; only what each slot is for changes
                }
            }
            uGUI_ItemIcon[] icons = bar.icons;
            if (icons == null)
            {
                return;
            }
            if (!ReferenceEquals(icons, madeFor))
            {
                Rebuild(icons);
            }

            Inventory inventory = Inventory.main;
            QuickSlots slots = inventory != null ? inventory.quickSlots : null;
            // The player's own slots only: vehicles show their modules on the same bar.
            bool ours = slots != null && ReferenceEquals(bar.target, slots);
            bool pda = ours && PdaOpen();
            int hovered = pda ? Hovered() : -1;
            for (int i = 0; i < icons.Length; i++)
            {
                TechType techType = i < reserved.Length ? reserved[i] : TechType.None;
                InventoryItem item = ours && i < slots.binding.Length ? slots.binding[i] : null;
                bool faint = ours && techType != TechType.None && i < slots.binding.Length
                    && Reservations.ShowFaint(true, item == null, inventory.GetPickupCount(techType));
                WheelIcon.PinMark pin = WheelIcon.PinMark.None;
                if (pda && (faint || item != null))
                {
                    pin = faint || item.techType == techType ? WheelIcon.PinMark.Pinned
                        : i == hovered ? WheelIcon.PinMark.Hint : WheelIcon.PinMark.None;
                }
                WheelIcon mark = marks[i];
                if (mark == null)
                {
                    if (!faint && pin == WheelIcon.PinMark.None)
                    {
                        continue;
                    }
                    mark = marks[i] = MakeMark(icons[i]);
                    if (mark == null)
                    {
                        continue;
                    }
                }
                mark.Active = faint || pin != WheelIcon.PinMark.None;
                mark.SetItem(null, faint ? techType : TechType.None);
                mark.SetPin(pin);
            }
            if (pda)
            {
                PinnedItems.Refresh(reserved);
            }
        }

        private void Rebuild(uGUI_ItemIcon[] icons)
        {
            foreach (WheelIcon mark in marks)
            {
                if (mark != null && mark.root != null)
                {
                    Destroy(mark.root.gameObject);
                }
            }
            madeFor = icons;
            reserved = PerSlot(table, icons.Length);
            marks = new WheelIcon[icons.Length]; // each made when its slot first needs one
        }

        private WheelIcon MakeMark(uGUI_ItemIcon icon)
        {
            if (icon == null)
            {
                return null;
            }
            var mark = new WheelIcon(icon.transform, bar, "QuickSlotsPlus reserved", withLabel: false, withBackground: false);
            mark.SetSize(60f);
            return mark;
        }

        /// <summary>For each of count slots, the TechType reserved for it, or None (names the game doesn't know too).</summary>
        internal static TechType[] PerSlot(IReadOnlyDictionary<string, int> table, int count)
        {
            string[] names = table != null ? Reservations.PerSlot(table, count) : new string[count];
            var result = new TechType[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                result[i] = names[i] != null && TechTypeExtensions.FromString(names[i], out TechType techType, true) ? techType : TechType.None;
            }
            return result;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }
    }
}
