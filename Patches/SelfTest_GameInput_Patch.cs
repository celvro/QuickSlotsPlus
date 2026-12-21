#if SELFTEST
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace QuickSlotsPlus.Patches
{
    /*
     * Self-test builds only: buttons the self-test presses, seen by everything that reads GameInput.GetButtonDown /
     * Held / Up, as a real press would be. Both games read the vehicle slot keys and the mouse buttons there (the bar's
     * HandleInput, Below Zero's Player.GetLeftHandDown...), so the vehicle tests go through the game's own input path,
     * QuickSlots+'s patches included. Below Zero's legacy input can't be fed real key events.
     */
    internal static class FakeButtons
    {
        // Per button: the frame it goes down, and the frame it goes up (int.MaxValue while held).
        private static readonly Dictionary<GameInput.Button, (int down, int up)> presses = new();

        internal static bool Any => presses.Count > 0;

        // Pressed from the next frame on: a coroutine runs after this frame's Update, which read its input already.
        internal static void Down(GameInput.Button button) => presses[button] = (Time.frameCount + 1, int.MaxValue);

        // Let go on the next frame.
        internal static void Up(GameInput.Button button)
        {
            if (presses.TryGetValue(button, out var press))
            {
                presses[button] = (press.down, Time.frameCount + 1);
            }
        }

        internal static void Clear() => presses.Clear();

        // "Any key" on one frame, for screens that wait for one (the new game's "Press any button to continue").
        internal static int AnyKeyFrame = -1;
        internal static void AnyKey() => AnyKeyFrame = Time.frameCount + 1;

        internal static bool IsDown(GameInput.Button button) => presses.TryGetValue(button, out var p) && p.down == Time.frameCount;
        internal static bool IsHeld(GameInput.Button button) => presses.TryGetValue(button, out var p) && p.down <= Time.frameCount && Time.frameCount < p.up;
        internal static bool IsUp(GameInput.Button button) => presses.TryGetValue(button, out var p) && p.up == Time.frameCount;
    }

#if SUBNAUTICA // a property here; Below Zero has no new-game run
    [HarmonyPatch(typeof(GameInput), nameof(GameInput.AnyKeyDown), MethodType.Getter)]
    internal static class GameInput_AnyKeyDown_SelfTest
    {
        static void Postfix(ref bool __result) => __result |= FakeButtons.AnyKeyFrame == Time.frameCount;
    }
#endif

    [HarmonyPatch(typeof(GameInput), nameof(GameInput.GetButtonDown), typeof(GameInput.Button))]
    internal static class GameInput_GetButtonDown_SelfTest
    {
        static void Postfix(GameInput.Button __0, ref bool __result) => __result |= FakeButtons.Any && FakeButtons.IsDown(__0);
    }

    [HarmonyPatch(typeof(GameInput), nameof(GameInput.GetButtonHeld), typeof(GameInput.Button))]
    internal static class GameInput_GetButtonHeld_SelfTest
    {
        static void Postfix(GameInput.Button __0, ref bool __result) => __result |= FakeButtons.Any && FakeButtons.IsHeld(__0);
    }

    [HarmonyPatch(typeof(GameInput), nameof(GameInput.GetButtonUp), typeof(GameInput.Button))]
    internal static class GameInput_GetButtonUp_SelfTest
    {
        static void Postfix(GameInput.Button __0, ref bool __result) => __result |= FakeButtons.Any && FakeButtons.IsUp(__0);
    }
}
#endif
