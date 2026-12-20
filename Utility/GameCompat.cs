using System.Collections.Generic;
using UnityEngine;
#if BELOWZERO
using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
#endif

namespace QuickSlotsPlus.Utility
{
    /*
     * The few calls the item wheel needs whose signatures changed between Below Zero builds.
     *
     * The BZ GameLibs package this compiles against is older than the current game: there the icon
     * sprites are Atlas.Sprite and the slot type is CraftData.GetQuickSlotType, while the current game
     * uses UnityEngine.Sprite and TechData.GetSlotType. Calling either directly would compile and then
     * throw MissingMethodException in game, so Below Zero looks them up once by name. Subnautica's
     * GameLibs match the game, so it calls them directly.
     */
    internal static class GameCompat
    {
        private static readonly Dictionary<TechType, bool> selectable = new();

        /// <summary>Whether an item on the quickbar is one the player holds (a tool), not a passive one.</summary>
        public static bool IsSelectable(TechType techType)
        {
            if (techType == TechType.None)
            {
                return false;
            }
            if (!selectable.TryGetValue(techType, out bool result))
            {
                string type = SlotType(techType);
                result = type == "Selectable" || type == "SelectableChargeable";
                selectable[techType] = result;
            }
            return result;
        }

#if SUBNAUTICA
        private static string SlotType(TechType techType) => TechData.GetSlotType(techType).ToString();

        public static void SetForeground(uGUI_ItemIcon icon, TechType techType)
        {
            icon.SetForegroundSprite(techType != TechType.None ? SpriteManager.Get(techType) : null);
        }

        public static void SetBackground(uGUI_ItemIcon icon, Sprite sprite) => icon.SetBackgroundSprite(sprite);
#else
        private static readonly MethodInfo slotTypeMethod =
            AccessTools.Method("TechData:GetSlotType", new[] { typeof(TechType) }) ??
            AccessTools.Method("CraftData:GetQuickSlotType", new[] { typeof(TechType) });

        private static readonly MethodInfo spriteGet = typeof(SpriteManager).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == "Get" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(TechType));

        private static readonly MethodInfo setForeground = OneArgument("SetForegroundSprite");
        private static readonly MethodInfo setBackground = OneArgument("SetBackgroundSprite");

        private static MethodInfo OneArgument(string name) => typeof(uGUI_ItemIcon).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == 1);

        private static readonly Dictionary<TechType, object> sprites = new();

        private static string SlotType(TechType techType)
        {
            return slotTypeMethod != null ? slotTypeMethod.Invoke(null, new object[] { techType })?.ToString() : null;
        }

        public static void SetForeground(uGUI_ItemIcon icon, TechType techType)
        {
            if (setForeground == null)
            {
                return;
            }
            object sprite = null;
            if (techType != TechType.None && spriteGet != null && !sprites.TryGetValue(techType, out sprite))
            {
                sprite = spriteGet.Invoke(null, new object[] { techType });
                sprites[techType] = sprite;
            }
            setForeground.Invoke(icon, new[] { sprite });
        }

        public static void SetBackground(uGUI_ItemIcon icon, Sprite sprite)
        {
            if (setBackground == null)
            {
                return;
            }
            Type type = setBackground.GetParameters()[0].ParameterType;
            // Old builds take an Atlas.Sprite, which wraps a UnityEngine.Sprite.
            object argument = type.IsInstanceOfType(sprite) || sprite == null ? sprite : Activator.CreateInstance(type, sprite);
            setBackground.Invoke(icon, new[] { argument });
        }
#endif
    }
}
