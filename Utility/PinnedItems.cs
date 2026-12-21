using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Utility
{
    /*
     * In the PDA, a green pin on every item in the inventory (and in a storage opened beside it) whose item is pinned
     * to a quick slot, in the icon's top right corner, as the bar and the overlay show it. ReservedSlots calls Refresh
     * every frame while the PDA inventory is open, with the item reserved for each slot. A pin is made the first time
     * an icon needs one and only turned on and off after that, so nothing makes garbage while nothing changes.
     */
    internal static class PinnedItems
    {
        private const float PinSize = 22f, PinInset = 3f;
        private const int TidyAbove = 256;

        private static readonly Dictionary<uGUI_ItemIcon, Image> pins = new();
        private static readonly HashSet<TechType> pinned = new();
        private static readonly List<uGUI_ItemIcon> dead = new();

        internal static void Refresh(TechType[] reserved)
        {
            pinned.Clear();
            foreach (TechType techType in reserved)
            {
                if (techType != TechType.None)
                {
                    pinned.Add(techType);
                }
            }
            if (uGUI_PDA.main == null || !(uGUI_PDA.main.tabInventory is uGUI_InventoryTab tab))
            {
                return;
            }
            Mark(tab.inventory);
            Mark(tab.storage);
            if (pins.Count > TidyAbove)
            {
                Tidy();
            }
        }

        /// <summary>Whether this inventory icon shows the pin (for the self-test).</summary>
        internal static bool Shown(uGUI_ItemIcon icon) => icon != null && pins.TryGetValue(icon, out Image pin) && pin != null && pin.enabled;

        /// <summary>The PDA inventory's icon for this item, or null (for the self-test).</summary>
        internal static uGUI_ItemIcon IconOf(InventoryItem item)
        {
            var tab = uGUI_PDA.main != null ? uGUI_PDA.main.tabInventory as uGUI_InventoryTab : null;
            return tab != null && tab.inventory != null && tab.inventory.items != null && item != null
                && tab.inventory.items.TryGetValue(item, out uGUI_ItemIcon icon) ? icon : null;
        }

        private static void Mark(uGUI_ItemsContainer container)
        {
            if (container == null || container.items == null)
            {
                return;
            }
            foreach (KeyValuePair<InventoryItem, uGUI_ItemIcon> pair in container.items)
            {
                uGUI_ItemIcon icon = pair.Value;
                if (icon == null)
                {
                    continue;
                }
                bool on = pair.Key != null && pinned.Contains(pair.Key.techType);
                if (!pins.TryGetValue(icon, out Image pin) || pin == null)
                {
                    if (!on)
                    {
                        continue;
                    }
                    pin = pins[icon] = Make(icon);
                }
                if (pin.enabled != on)
                {
                    pin.enabled = on;
                }
            }
        }

        private static Image Make(uGUI_ItemIcon icon)
        {
            var go = new GameObject("QuickSlotsPlus pin", typeof(RectTransform));
            go.layer = icon.gameObject.layer;
            var pin = go.AddComponent<Image>();
            pin.sprite = PinSprite.Get();
            pin.color = WheelIcon.PinnedColor;
            pin.raycastTarget = false;
            var rect = pin.rectTransform;
            rect.SetParent(icon.transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one;
            rect.sizeDelta = new Vector2(PinSize, PinSize);
            rect.anchoredPosition = new Vector2(-PinInset, -PinInset);
            rect.SetAsLastSibling();
            return pin;
        }

        // Icons the game has destroyed (a storage closed, the save left).
        private static void Tidy()
        {
            dead.Clear();
            foreach (KeyValuePair<uGUI_ItemIcon, Image> pair in pins)
            {
                if (pair.Key == null || pair.Value == null)
                {
                    dead.Add(pair.Key);
                }
            }
            foreach (uGUI_ItemIcon icon in dead)
            {
                pins.Remove(icon);
            }
        }
    }
}
