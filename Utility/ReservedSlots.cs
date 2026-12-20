using System.Collections.Generic;
using QuickSlotsPlus.Core;
using QuickSlotsPlus.Patches;
using UnityEngine;

namespace QuickSlotsPlus.Utility
{
    /*
     * Reserved slots (allowItems.json, or pinned with the overlay's Pin button) on the classic bar: a pin
     * in the slot's corner, and while the slot is empty and none of its item is carried, the item drawn
     * faint and grey, so you can see what goes there. The overlay does the same for its own icons.
     *
     * Lives on the uGUI_QuickSlots object, next to ItemWheel. It looks at the slots four times a second
     * and at the file once a second (or at once after a pin), and makes no garbage while nothing changes.
     */
    internal sealed class ReservedSlots : MonoBehaviour
    {
        private const float SlotsEvery = 0.25f, FileEvery = 1f;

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
            if (Time.unscaledTime >= slotsAt || version != ItemHelper.Version)
            {
                Refresh(false);
            }
        }

        internal void Refresh(bool readFile)
        {
            slotsAt = Time.unscaledTime + SlotsEvery;
            if (bar == null)
            {
                return;
            }
            bool tableChanged = false;
            if (readFile || version != ItemHelper.Version || Time.unscaledTime >= fileAt)
            {
                fileAt = Time.unscaledTime + FileEvery;
                version = ItemHelper.Version;
                IReadOnlyDictionary<string, int> now = ItemHelper.Allowed;
                tableChanged = !ReferenceEquals(now, table);
                table = now;
            }
            uGUI_ItemIcon[] icons = bar.icons;
            if (icons == null)
            {
                return;
            }
            if (!ReferenceEquals(icons, madeFor) || tableChanged)
            {
                Rebuild(icons);
            }

            Inventory inventory = Inventory.main;
            QuickSlots slots = inventory != null ? inventory.quickSlots : null;
            // The player's own slots only: vehicles show their modules on the same bar.
            bool ours = slots != null && ReferenceEquals(bar.target, slots);
            for (int i = 0; i < marks.Length; i++)
            {
                WheelIcon mark = marks[i];
                if (mark == null)
                {
                    continue;
                }
                TechType techType = i < reserved.Length ? reserved[i] : TechType.None;
                bool show = ours && techType != TechType.None && i < slots.binding.Length;
                mark.Active = show;
                if (!show)
                {
                    continue;
                }
                bool empty = slots.binding[i] == null;
                bool faint = empty && Reservations.ShowFaint(true, true, inventory.GetPickupCount(techType));
                mark.SetItem(null, faint ? techType : TechType.None);
                mark.SetPinned(true);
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
            marks = new WheelIcon[icons.Length];
            for (int i = 0; i < icons.Length; i++)
            {
                if (icons[i] == null || reserved[i] == TechType.None)
                {
                    continue; // made only for reserved slots
                }
                var mark = new WheelIcon(icons[i].transform, bar, "QuickSlotsPlus reserved", withLabel: false, withBackground: false);
                mark.SetSize(60f);
                mark.Active = false;
                marks[i] = mark;
            }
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
