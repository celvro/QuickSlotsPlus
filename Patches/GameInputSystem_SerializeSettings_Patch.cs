#if SUBNAUTICA
using HarmonyLib;

namespace QuickSlotsPlus.Patches
{
    /*
     * Versions before 4.0 gave slots 13-20 the binding path "None", and the game saved it with the player's other
     * bindings. The game's Mod Input tab shows it as text ("None", "Nichts"). When the settings are read, clear a
     * saved "None" on QuickSlots+'s buttons, so they show blank and save empty, like a new install.
     */
    [HarmonyPatch(typeof(GameInputSystem), nameof(GameInputSystem.SerializeSettings))]
    internal static class GameInputSystem_SerializeSettings_Patch
    {
        static void Postfix(GameSettings.ISerializer serializer)
        {
            if (serializer.IsReading())
            {
                ClearSavedNone();
            }
        }

        internal static void ClearSavedNone()
        {
            foreach (GameInput.Button button in QuickSlotsPlus.OwnButtons)
            {
                foreach (GameInput.Device device in GameInput.AllDevices)
                {
                    if (!GameInput.IsBindable(device, button))
                    {
                        continue;
                    }
                    foreach (GameInput.BindingSet set in GameInput.AllBindingSets)
                    {
                        if (string.Equals(GameInput.GetBinding(device, button, set)?.Trim(), "None", System.StringComparison.OrdinalIgnoreCase))
                        {
                            GameInput.SetBinding(device, button, set, "");
                        }
                    }
                }
            }
        }
    }
}
#endif
