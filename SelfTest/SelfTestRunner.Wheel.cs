#if SELFTEST
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using System.Reflection;
using Newtonsoft.Json;
using QuickSlotsPlus.Patches;
using QuickSlotsPlus.Utility;
using TMPro;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace QuickSlotsPlus.SelfTest
{
    // The item wheel tests: the wheel, the HUD popup, the overlay and its picker, the PDA, vehicles, memory.
    public partial class SelfTestRunner
    {
        // ---------------------------------------------------------------- item wheel

        private const double BudgetWheelUpdateMs = 0.2;
        // The glow's mesh is refilled every frame it shows, for the ripple: a few hundred vertices.
        private const double BudgetGlowMeshMs = 0.25;

        private static ItemWheel Wheel => ItemWheel.Instance;

        // Puts tools on slots 1, 3, 5 and 8 of a 10-slot bar, leaving the rest empty. Returns false (and
        // skips) when the inventory has fewer than 4 tools.
        private bool SetUpWheelBar(out int[] filled)
        {
            filled = new[] { 0, 2, 4, 7 };
            Options.slotCount = 10;
            Options.quickbarStyle = (int)Core.QuickbarStyle.ItemWheel;
            Options.wheelBackdrop = (int)Core.WheelBackdrop.Dark;
            QuickSlotsPlus.RedrawQuickSlots();
            List<InventoryItem> tools = Inventory.main.container.Where(item => item.item != null && IsEquippable(item)).Take(4).ToList();
            if (tools.Count < 4)
            {
                Skip("Fewer than 4 tools in the inventory (knife, scanner, flashlight...). Carry 4 to test the item wheel.");
                return false;
            }
            QuickSlots.DeselectImmediate();
            for (int i = 0; i < 10; i++)
            {
                QuickSlots.Unbind(i);
            }
            for (int i = 0; i < 4; i++)
            {
                QuickSlots.Bind(filled[i], tools[i]);
            }
            return true;
        }

        private IEnumerator WheelHud()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(3);
            if (!Check(Wheel != null, "ItemWheel is on the quickbar HUD"))
            {
                yield break;
            }
            CanvasGroup group = Hud.GetComponent<CanvasGroup>();
            Check(Wheel.BarHidden && group != null && group.alpha == 0f, $"classic bar hidden (alpha {group?.alpha})");
            Check(Wheel.HudSlot == -1, $"nothing equipped: HUD shows no slot (got {Wheel.HudSlot + 1})");
            Check(!Wheel.HudIcon.Active, "nothing equipped: no HUD icon at all");

            QuickSlots.Select(filled[1]);
            yield return Frames(3);
            Check(Wheel.HudSlot == filled[1], $"HUD shows slot {filled[1] + 1} once it is equipped (got {Wheel.HudSlot + 1})");
            Check(Wheel.HudIcon.Active, "the HUD icon shows once something is equipped");
            QuickSlots.DeselectImmediate();
        }

        private IEnumerator WheelHudLayouts()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            QuickSlots.Select(filled[0]);
            foreach (Core.HudPosition position in Enum.GetValues(typeof(Core.HudPosition)))
            {
                foreach (float size in new[] { 40f, 88f, 160f })
                {
                    Options.hudPosition = (int)position;
                    Options.hudIconSize = size;
                    yield return Redraw();
                    Wheel.Step(1);
                    yield return SwipeDone();
                    // In the full-screen root's own space, so it holds whatever the canvas scaling is.
                    RectTransform root = Wheel.Root;
                    var corners = new Vector3[4];
                    var off = new List<string>();
                    int icons = 0;
                    foreach (RectTransform rect in root.GetComponentsInChildren<RectTransform>())
                    {
                        if (!(rect.name.StartsWith("Popup") && rect.name != "Popup" || rect.name == "Equipped"))
                        {
                            continue;
                        }
                        icons++;
                        rect.GetWorldCorners(corners);
                        Vector3 centre = root.InverseTransformPoint((corners[0] + corners[2]) / 2f);
                        if (!root.rect.Contains(centre))
                        {
                            off.Add($"{rect.name} at {centre}");
                        }
                    }
                    Check(off.Count == 0 && icons >= 2, $"{position}, size {size}: HUD icon and {icons - 1} popup icons on screen" +
                        (off.Count > 0 ? $"; off screen {string.Join(", ", off)} (root {root.rect})" : ""));
                }
            }
            QuickSlots.DeselectImmediate();
        }

        private IEnumerator WheelPopup()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            Options.hudPopupSeconds = 0.5f;
            yield return Redraw();
            // Start on the first slot (with nothing out, a step brings back the last item: WheelResume).
            QuickSlots.Select(filled[0]);
            yield return Frames(3);

            int[] expected = { filled[1], filled[2], filled[3], filled[0] }; // wraps past the end
            foreach (int slot in expected)
            {
                Wheel.Step(1);
                yield return Frames(2);
                Check(ItemWheel.CurrentSlot(QuickSlots) == slot, $"next goes to slot {slot + 1} (got {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            }
            Wheel.Step(-1);
            yield return Frames(2);
            Check(ItemWheel.CurrentSlot(QuickSlots) == filled[3], $"previous wraps back to slot {filled[3] + 1} (got {ItemWheel.CurrentSlot(QuickSlots) + 1})");

            Check(Wheel.PopupAlpha == 1f, $"popup shown after previous/next (alpha {Wheel.PopupAlpha})");
            Check(Wheel.PopupSlots.Count == 4 && Wheel.PopupSlots.All(slot => Array.IndexOf(filled, slot) >= 0),
                $"popup holds the 4 filled slots (got {string.Join(",", Wheel.PopupSlots.Select(s => s + 1))})");
            float start = UnityEngine.Time.unscaledTime;
            while (UnityEngine.Time.unscaledTime - start < 0.75f)
            {
                yield return null;
            }
            Check(Wheel.PopupAlpha > 0f && Wheel.PopupAlpha < 1f, $"popup fading 0.25 s after its time (alpha {Wheel.PopupAlpha})");
            while (UnityEngine.Time.unscaledTime - start < 1.2f)
            {
                yield return null;
            }
            Check(Wheel.PopupAlpha == 0f, $"popup gone after time + fade (alpha {Wheel.PopupAlpha})");
            QuickSlots.DeselectImmediate();
        }

        private IEnumerator WheelPick()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(2);
            if (!Check(Wheel.OpenWheel(), "wheel opens"))
            {
                yield break;
            }
            Check(Wheel.WheelSlots.SequenceEqual(filled), $"wheel holds slots {string.Join(",", filled.Select(s => s + 1))} (got {string.Join(",", Wheel.WheelSlots.Select(s => s + 1))})");
            Check(!MainCameraControl.main.mouseLookEnabled, "camera look is off while the wheel is open");

            for (int i = 0; i < filled.Length; i++)
            {
                var (x, y) = Wheel.WheelPosition(i);
                Wheel.SetPointer(x, y);
                Check(Wheel.HoveredSlot == filled[i], $"pointing at wheel item {i} hovers slot {filled[i] + 1} (got {Wheel.HoveredSlot + 1})");
            }
            Wheel.SetPointer(0f, 0f);
            Check(Wheel.HoveredSlot == -1, "centre of the wheel hovers nothing");

            var (px, py) = Wheel.WheelPosition(2);
            Wheel.SetPointer(px, py);
            Wheel.CloseWheel(true);
            yield return Frames(30);
            Check(ItemWheel.CurrentSlot(QuickSlots) == filled[2], $"closing on slot {filled[2] + 1} equips it (got {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            Check(MainCameraControl.main.mouseLookEnabled, "camera look is back after closing");

            Wheel.OpenWheel();
            Wheel.SetPointer(0f, 0f);
            Wheel.CloseWheel(true);
            yield return Frames(5);
            Check(ItemWheel.CurrentSlot(QuickSlots) == filled[2], "closing on the centre keeps the equipped item");

            // A slot's hotkey with the wheel open equips that slot and closes it, whatever is hovered.
            Wheel.OpenWheel();
            var (hx, hy) = Wheel.WheelPosition(1);
            Wheel.SetPointer(hx, hy);
            QuickSlots.SlotKeyDown(filled[0]);
            yield return Frames(30);
            Check(!Wheel.WheelOpen && ItemWheel.CurrentSlot(QuickSlots) == filled[0],
                $"slot {filled[0] + 1}'s hotkey equips it and closes the wheel, though slot {filled[1] + 1} was hovered (got {ItemWheel.CurrentSlot(QuickSlots) + 1})");

            QuickSlots.DeselectImmediate();
            for (int i = 0; i < 10; i++)
            {
                QuickSlots.Unbind(i);
            }
            Check(!Wheel.OpenWheel() && !Wheel.WheelOpen, "with nothing on the bar the wheel does not open");
        }

        private IEnumerator WheelOverlay()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(2);
            bool pdaPause = MiscSettings.pdaPause;
            int pauseSetting = Options.overlayPause;
            try
            {
                foreach (var (setting, pda, paused) in new[] {
                    (Core.OverlayPause.SameAsPda, false, false), (Core.OverlayPause.SameAsPda, true, true),
                    (Core.OverlayPause.Always, false, true), (Core.OverlayPause.Never, true, false) })
                {
                    Options.overlayPause = (int)setting;
                    MiscSettings.pdaPause = pda;
                    if (!Check(Wheel.OpenOverlay(), $"overlay opens ({setting}, PDA pause {pda})"))
                    {
                        continue;
                    }
                    yield return null;
                    Check(Wheel.Overlay.Paused == paused && UWE.FreezeTime.Contains(QuickSlotOverlay.PauseId) == paused,
                        $"{setting} with PDA pause {pda}: paused {paused} (got {Wheel.Overlay.Paused})");
                    Check(FPSInputModule.current.lastGroup == Wheel.Overlay, "overlay has the input");
                    Wheel.Overlay.Close();
                    yield return null;
                    Check(!UWE.FreezeTime.Contains(QuickSlotOverlay.PauseId), "closing unpauses");

                    // The quick wheel never pauses, whatever the setting.
                    if (!Check(Wheel.OpenWheel(), $"wheel opens ({setting}, PDA pause {pda})"))
                    {
                        continue;
                    }
                    yield return null;
                    Check(!UWE.FreezeTime.Contains(QuickSlotOverlay.PauseId), $"the quick wheel with {setting}, PDA pause {pda}: not paused");
                    Wheel.CloseWheel(false);
                    yield return null;
                }
            }
            finally
            {
                MiscSettings.pdaPause = pdaPause;
                Options.overlayPause = pauseSetting;
            }

            // Opening the PDA closes the overlay; the overlay won't open over the PDA.
            Wheel.OpenOverlay();
            yield return null;
            PDA pdaObject = Player.main.GetPDA();
            pdaObject.Open();
            yield return Frames(5);
            Check(!Wheel.Overlay.IsOpen, "opening the PDA closes the overlay");
            Check(!Wheel.OpenOverlay(), "the overlay does not open while the PDA is open");
            pdaObject.Close();
            yield return Frames(40);

            // Choosing a filled slot equips it and closes the overlay.
            Wheel.OpenOverlay();
            yield return null;
            Wheel.Overlay.Choose(filled[3]);
            yield return Frames(30);
            Check(!Wheel.Overlay.IsOpen && ItemWheel.CurrentSlot(QuickSlots) == filled[3],
                $"choosing slot {filled[3] + 1} equips it and closes (open {Wheel.Overlay.IsOpen}, equipped {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            QuickSlots.DeselectImmediate();
        }

        private IEnumerator WheelOverlayPicker()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            QuickSlots.Unbind(filled[3]); // frees one tool to pick
            yield return Frames(2);
            Wheel.OpenOverlay();
            yield return null;
            Wheel.Overlay.Choose(1); // slot 2 is empty
            if (!Check(Wheel.Overlay.PickingFor == 1 && Wheel.Overlay.PickerItems.Count > 0,
                $"choosing empty slot 2 lists bindable items (picking for {Wheel.Overlay.PickingFor + 1}, {Wheel.Overlay.PickerItems.Count} items)"))
            {
                Wheel.Overlay.Close();
                yield break;
            }
            Check(Wheel.Overlay.PickerItems.All(item => QuickSlots.GetSlotByItem(item) < 0), "the picker lists only items not on the bar");
            yield return null;
            CheckTextsApart(Wheel.Overlay, "the picker");
            // Drawn over the backdrop, with both backdrops: the blur one once hid the items.
            foreach (Core.WheelBackdrop look in new[] { Core.WheelBackdrop.Dark, Core.WheelBackdrop.Blur })
            {
                Transform backdrop = Wheel.Overlay.Ring.Root.Find(look == Core.WheelBackdrop.Blur ? "BlurMask" : "Backdrop");
                Transform firstPick = Wheel.Overlay.Ring.Root.Find("Pick0");
                Check(backdrop != null && firstPick != null && firstPick.gameObject.activeInHierarchy && firstPick.GetSiblingIndex() > backdrop.GetSiblingIndex(),
                    $"the picker's items are drawn over the {look} backdrop");
            }
            Check(Wheel.Overlay.Ring.BackdropIsBox, $"the picker sits in a rounded box, not the ring's disc ({Wheel.Overlay.Ring.BackdropDrawnBox.x:0}x{Wheel.Overlay.Ring.BackdropDrawnBox.y:0} px)");

            // With keyboard and mouse the cursor shows and is free to move, the item under it is hovered,
            // and a click picks it; a click between items does nothing.
            int picks = Wheel.Overlay.PickerItems.Count;
            InventoryItem picked = Wheel.Overlay.PickerItems[picks > 1 ? 1 : 0];
            GameInput.Device device = SetDevice(GameInput.Device.Keyboard);
            try
            {
                var target = (RectTransform)Wheel.Overlay.Ring.Root.Find(picks > 1 ? "Pick1" : "Pick0");
                WheelRing.MouseForTest = target.anchoredPosition + new Vector2(10f, -8f);
                yield return Frames(2);
                Check(!Wheel.Overlay.Ring.CursorHidden && !UWE.Utils.lockCursor, "the cursor shows in the item picker, unlocked");
                Check(Wheel.Overlay.Hovered == (picks > 1 ? 1 : 0),
                    $"the mouse over an item hovers it (hovered {Wheel.Overlay.Hovered})");
                WheelRing.MouseForTest = new Vector2(5000f, 5000f);
                yield return Frames(2);
                Check(Wheel.Overlay.Hovered == (picks > 1 ? 1 : 0), "off the items, the last item hovered stays");
                WheelInput.SubmitForTest = true;
                yield return Frames(2);
                Check(Wheel.Overlay.PickingFor == 1 && QuickSlots.binding[1] == null, "a click between items picks nothing");
#if SUBNAUTICA
                // The real mouse, moved onto the item: the screen-to-ring maths, which the test position skips.
                WheelRing.MouseForTest = null;
                Vector2 screen = Wheel.Overlay.Ring.ScreenPointOf(target);
                UnityEngine.InputSystem.Mouse.current?.WarpCursorPosition(screen);
                yield return Frames(4);
                Log($"    mouse at {Input.mousePosition.x:0},{Input.mousePosition.y:0} (sent {screen.x:0},{screen.y:0}): ring {Wheel.Overlay.Ring.MouseInRing()}, item at {target.anchoredPosition}");
#else
                WheelRing.MouseForTest = target.anchoredPosition;
                yield return Frames(2);
#endif
                Check(Wheel.Overlay.PickerItems.IndexOf(picked) == Wheel.Overlay.Hovered, $"the mouse (the real one in Subnautica) over the item hovers it (hovered {Wheel.Overlay.Hovered})");
                WheelInput.SubmitForTest = true;
                yield return Frames(2);
            }
            finally
            {
                WheelRing.MouseForTest = null;
                WheelInput.SubmitForTest = false;
                SetDevice(device);
            }
            Check(QuickSlots.binding[1] == picked && Wheel.Overlay.IsOpen && Wheel.Overlay.PickingFor == -1,
                $"clicking binds {Describe(picked)} to slot 2 and goes back to the slots (got {Describe(QuickSlots.binding[1])})");
            yield return null;
            Check(!Wheel.Overlay.Ring.BackdropIsBox, "back on the slots, the disc again");
            yield return Frames(2);
            Check(Wheel.Overlay.Ring.CursorHidden, "back on the slots, the cursor is hidden again");
            CheckTextsApart(Wheel.Overlay, "the overlay's slots");
            Wheel.Overlay.Close();
            yield return Frames(2);
            Check(UWE.Utils.lockCursor, "closed, the cursor is locked to the world again");
        }

        /*
         * With a controller, either stick steps through the item picker like the d-pad: one item per
         * push left or right, in order, wrapping at the ends, again while held; not by its direction
         * from the middle as on the slot ring. The stick held as the picker opens steps nothing.
         */
        private IEnumerator WheelPickerStick()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            QuickSlots.Unbind(filled[3]);
            QuickSlots.Unbind(filled[2]);
            QuickSlots.Unbind(filled[0]); // frees tools to pick
            yield return Frames(2);
            Vector2 rightPush = new(0.95f, 0.05f), leftPush = new(-0.95f, 0.05f);
            try
            {
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                Wheel.OpenOverlay();
                yield return null;
                WheelInput.SticksForTest = (Vector2.zero, rightPush); // still held as the picker opens
                Wheel.Overlay.Choose(filled[0]);
                int count = Wheel.Overlay.PickerItems.Count;
                if (!Check(Wheel.Overlay.PickingFor == filled[0] && count >= 3, $"the picker opens with at least 3 items ({count})"))
                {
                    yield break;
                }
                yield return Frames(3);
                Check(Wheel.Overlay.Hovered == 0, $"a stick held as the picker opens steps nothing (hovered {Wheel.Overlay.Hovered + 1})");
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                yield return Frames(2);

                WheelInput.SticksForTest = (Vector2.zero, rightPush);
                yield return Frames(2);
                Check(Wheel.Overlay.Hovered == 1, $"pushing the right stick right steps to the second item (hovered {Wheel.Overlay.Hovered + 1})");
                yield return Frames(3);
                Check(Wheel.Overlay.Hovered == 1, $"held, it doesn't step again at once (hovered {Wheel.Overlay.Hovered + 1})");
                yield return new WaitForSecondsRealtime(Core.StickStepper.RepeatDelay + 0.05f);
                Check(Wheel.Overlay.Hovered == 2, $"held past {Core.StickStepper.RepeatDelay} s, it steps again (hovered {Wheel.Overlay.Hovered + 1})");
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                yield return Frames(2);

                // Back to the first, then left wraps to the last; right from the last wraps to the first.
                for (int i = 0; i < 2; i++)
                {
                    WheelInput.SticksForTest = (leftPush, Vector2.zero);
                    yield return Frames(2);
                    WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                    yield return Frames(2);
                }
                Check(Wheel.Overlay.Hovered == 0, $"the left stick steps back left, one item a push (hovered {Wheel.Overlay.Hovered + 1})");
                WheelInput.SticksForTest = (leftPush, Vector2.zero);
                yield return Frames(2);
                Check(Wheel.Overlay.Hovered == count - 1, $"left from the first item wraps to the last ({count}; hovered {Wheel.Overlay.Hovered + 1})");
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                yield return Frames(2);
                WheelInput.SticksForTest = (Vector2.zero, rightPush);
                yield return Frames(2);
                Check(Wheel.Overlay.Hovered == 0, $"right from the last item wraps to the first (hovered {Wheel.Overlay.Hovered + 1})");
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                yield return Frames(2);

                // Pointing up-right, as on the ring, is a step along the stronger axis, not a sector.
                WheelInput.SticksForTest = (Vector2.zero, new Vector2(0.7f, 0.6f));
                yield return Frames(2);
                Check(Wheel.Overlay.Hovered == 1, $"a diagonal push steps along its stronger axis (hovered {Wheel.Overlay.Hovered + 1})");
                Check(Wheel.Overlay.PickingFor == filled[0], "stepping with the stick picks nothing by itself");
            }
            finally
            {
                WheelInput.SticksForTest = null;
                if (Wheel.Overlay.IsOpen)
                {
                    Wheel.Overlay.Close();
                }
            }
        }

        // Makes the game take device as the one last used (keyboard and mouse, or a pad); returns the one before.
        private static GameInput.Device SetDevice(GameInput.Device device)
        {
#if SUBNAUTICA
            if (!(GameInput.input is GameInputSystem system))
            {
                return device;
            }
            GameInput.Device was = system.lastDevice;
            system.lastDevice = device;
#else
            GameInput.Device was = GameInput.lastDevice;
            GameInput.lastDevice = device;
#endif
            return was;
        }

        // The hovered icon's ring, background and item share one centre.
        private void CheckRingCentred(WheelIcon icon, string where)
        {
            var parts = icon.PartCentres().ToList();
            foreach (var part in parts)
            {
                Log($"    {where} part {part.name}: off {part.offset.x:0.0},{part.offset.y:0.0} size {part.size.x:0}x{part.size.y:0}");
            }
            float worst = parts.Count == 0 ? 0f : parts.Max(p => p.offset.magnitude);
            Check(icon.RingOn && worst < 1f, $"{where}: the ring and the icon share a centre (worst part {worst:0.0} px off)");
        }

        /*
         * Points at each corner of the hovered item's cone in turn, a few px in from its sides and its
         * inner or outer end, and samples the glow there: the light comes from that corner, so it is
         * the brightest of the four and clearly lit, and a few px outside the cone next to it there is
         * nothing.
         */
        private IEnumerator CheckGlow(WheelRing ring, string where)
        {
            const float px = 4f;
            WheelCone cone = ring.PointerView.Cone;
            int hovered = ring.Hovered;
            float inner = cone.Inner + px, outer = cone.Outer - px;
            // A cone distance back to the pointer distance that lights it (ConeGlow.Reach the other way).
            float PointerAt(float reach) => ring.DeadZoneRadius + (reach - cone.Inner) / (cone.Outer - cone.Inner) * (ring.Radius - ring.DeadZoneRadius);
            float SideAngle(float distance, int sign, float extra) => cone.Centre + sign * (cone.HalfWidth - (px - extra) / distance * Mathf.Rad2Deg);
            var corners = new (float angle, float distance, string name)[]
            {
                (SideAngle(inner, -1, 0f), inner, "inner clockwise"), (SideAngle(inner, 1, 0f), inner, "inner anticlockwise"),
                (SideAngle(outer, -1, 0f), outer, "outer clockwise"), (SideAngle(outer, 1, 0f), outer, "outer anticlockwise"),
            };
            for (int k = 0; k < corners.Length; k++)
            {
                var (angle, distance, name) = corners[k];
                float d = PointerAt(distance), radians = angle * Mathf.Deg2Rad;
                ring.SetPointer(new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * d);
                yield return null;
                float[] alphas = corners.Select(c => cone.AlphaAt(c.angle, c.distance)).ToArray();
                int sign = k % 2 == 0 ? -1 : 1;
                float endOutside = k < 2 ? cone.AlphaAt(angle, cone.Inner - px) : cone.AlphaAt(angle, cone.Outer + px);
                float sideOutside = cone.AlphaAt(SideAngle(distance, sign, 2f * px), distance);
                string values = string.Join("/", alphas.Select(a => a.ToString("0.00", CultureInfo.InvariantCulture)));
                bool brightest = alphas[k] > 0.5f * cone.color.a && alphas.Where((a, i) => i != k).All(a => a < alphas[k] - 0.05f);
                Check(ring.Hovered == hovered && brightest,
                    $"{where}: pointing at the cone's {name} corner lights it most (corners {values})");
                Check(endOutside == 0f && sideOutside == 0f,
                    $"{where}: and {px} px past that corner's end and side there is no glow ({endOutside:0.00}, {sideOutside:0.00})");
            }
        }

        /*
         * Inside the dead zone: nothing hovered, no cone, and the same glow in the centre disc instead,
         * lit from where the pointer is (towards the item along, then the very middle) and gone a few px
         * past the disc's edge.
         */
        private IEnumerator CheckCentreGlow(WheelRing ring, Vector2 along, string where)
        {
            const float px = 4f;
            WheelCone disc = ring.PointerView.CentreGlow;
            float deadZone = ring.DeadZoneRadius;
            float towards = Core.WheelRules.ArrowAngle(along.x, along.y);
            ring.SetPointer(along * deadZone * 0.6f);
            yield return null;
            float near = disc.AlphaAt(towards, deadZone * 0.6f), far = disc.AlphaAt(towards + 180f, deadZone * 0.6f);
            Check(ring.Hovered < 0 && !ring.PointerView.ConeShown && ring.PointerView.CentreShown && Mathf.Abs(disc.Outer - deadZone) < 0.5f,
                $"{where}: inside the dead zone nothing is hovered, and the glow moves into a centre circle of radius {disc.Outer:0} px instead of a cone");
            float nameBottom = ring.NameRect.anchoredPosition.y - ring.NameRect.rect.height * ring.NameRect.pivot.y;
            if (ring.NameAboveRing)
            {
                Check(nameBottom >= ring.BackdropRadius, $"{where}: the item name sits above the whole ring (its bottom {nameBottom:0} px up, backdrop {ring.BackdropRadius:0} px)");
            }
            else
            {
                Check(nameBottom > deadZone, $"{where}: the item name sits above the centre circle (its bottom {nameBottom:0} px up, circle {deadZone:0} px)");
            }
            WheelCircleLine line = ring.PointerView.CentreLine;
            Check(line.gameObject.activeInHierarchy && Mathf.Abs(line.Radius - deadZone) < 0.5f && line.color.a < 0.5f,
                $"{where}: a faint circle marks the centre circle's edge ({line.Radius:0} px, alpha {line.color.a:0.00})");
            WheelCone cone = ring.PointerView.Cone;
            Check(near > 0.5f * disc.color.a && near > far + 0.1f && Mathf.Abs(disc.LightLength - (cone.Outer - cone.Inner)) < 0.5f,
                $"{where}: the centre circle is lit where the pointer is in it ({near:0.00} there, {far:0.00} opposite), by a light as big as the cone's");
            ring.SetPointer(Vector2.zero);
            yield return null;
            float middle = disc.AlphaAt(90f, 0f), outside = disc.AlphaAt(towards, deadZone + px);
            Check(middle > 0.9f * disc.color.a && disc.EmitterDistance < 0.5f && disc.AlphaAt(towards, deadZone - px) < middle && outside == 0f,
                $"{where}: centred, it is lit in the very middle ({middle:0.00}), dimmer towards its edge and dark {px} px past it");
        }

        /*
         * The ripple: with the pointer half way out, the glow at one spot of the cone rises and falls
         * over a couple of seconds, never above the still glow there; refilling the cone's mesh each
         * frame stays cheap.
         */
        private IEnumerator CheckRipple(WheelRing ring, Vector2 along)
        {
            WheelCone glow = ring.PointerView.Cone;
            float half = (ring.DeadZoneRadius + ring.Radius) / 2f;
            ring.SetPointer(along * half);
            yield return null;
            float angle = Core.WheelRules.ArrowAngle(along.x, along.y), at = glow.EmitterDistance;
            float still = glow.AlphaAt(angle, at);
            WheelCone.Rippling = true;
            float low = 1f, high = 0f, firstTime = -1f;
            var stepWatch = System.Diagnostics.Stopwatch.StartNew();
            while (stepWatch.Elapsed.TotalSeconds < 2.5)
            {
                yield return null;
                ring.SetPointer(along * half);
                float a = glow.AlphaAt(angle, at);
                low = Mathf.Min(low, a);
                high = Mathf.Max(high, a);
                firstTime = firstTime < 0f ? glow.RippleTime : firstTime;
            }
            Check(glow.RippleTime > firstTime && high - low > 0.05f && high <= still + 1e-4f && low >= still * (1f - Core.GlowRipple.Depth) - 1e-4f,
                $"the glow ripples slowly: {low:0.00}-{high:0.00} at one spot over 2.5 s (still {still:0.00})");
            var vh = new UnityEngine.UI.VertexHelper();
            Time("refilling the rippling cone's mesh", 500, BudgetGlowMeshMs, () => glow.FillForTest(vh));
            ring.SetPointer(Vector2.zero);
            yield return null;
            Time("refilling the rippling centre circle's mesh", 500, BudgetGlowMeshMs, () => ring.PointerView.CentreGlow.FillForTest(vh));
            vh.Dispose();
        }

        // Where text is drawn, in the overlay's own space: its glyphs, not its box.
        private static Rect DrawnRect(TMPro.TextMeshProUGUI text, Transform space)
        {
            text.ForceMeshUpdate();
            Bounds b = text.textBounds;
            Vector3 min = space.InverseTransformPoint(text.rectTransform.TransformPoint(b.min));
            Vector3 max = space.InverseTransformPoint(text.rectTransform.TransformPoint(b.max));
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        // The title, the item name and the button prompt never overlap, and the name stays inside the backdrop.
        private void CheckTextsApart(QuickSlotOverlay overlay, string where)
        {
            Transform space = overlay.Ring.Root;
            var texts = new[] { ("title", overlay.TitleText), ("name", overlay.Ring.NameText), ("prompt", overlay.Ring.PromptLabel) }
                .Where(t => t.Item2 != null && t.Item2.gameObject.activeInHierarchy && !string.IsNullOrEmpty(t.Item2.text))
                .Select(t => (t.Item1, DrawnRect(t.Item2, space))).ToList();
            var clashes = new List<string>();
            for (int i = 0; i < texts.Count; i++)
            {
                for (int j = i + 1; j < texts.Count; j++)
                {
                    if (texts[i].Item2.Overlaps(texts[j].Item2))
                    {
                        clashes.Add($"{texts[i].Item1}/{texts[j].Item1}");
                    }
                }
            }
            string layout = string.Join(", ", texts.Select(t => $"{t.Item1} {t.Item2.yMin:0}..{t.Item2.yMax:0}"));
            Check(clashes.Count == 0, $"{where}: no text overlaps another ({layout}{(clashes.Count > 0 ? "; overlapping " + string.Join(", ", clashes) : "")})");
            var name = texts.FirstOrDefault(t => t.Item1 == "name");
            if (name.Item1 != null)
            {
                float edge = overlay.Ring.BackdropRadius;
                if (overlay.Ring.BackdropIsBox)
                {
                    Check(name.Item2.yMin > -edge && name.Item2.yMax < edge, $"{where}: the name is inside the picker's box ({name.Item2.yMin:0}..{name.Item2.yMax:0}, edge {edge:0})");
                }
                else
                {
                    Check(name.Item2.yMin >= edge, $"{where}: the name is above the ring, as on the wheels ({name.Item2.yMin:0}..{name.Item2.yMax:0}, backdrop {edge:0})");
                    Check(overlay.TitleText == null || string.IsNullOrEmpty(overlay.TitleText.text), $"{where}: no title over the slot ring (\"{overlay.TitleText?.text}\")");
                }
            }
        }

        // The backdrop is drawn the size the ring says, round its icons' labels with the padding to spare.
        private void CheckBackdrop(WheelRing ring, string where)
        {
            float expected = Core.RingLayout.BackdropRadius(ring.Radius);
            Check(Mathf.Abs(ring.BackdropRadius - expected) < 0.5f && Mathf.Abs(ring.BackdropDrawnSize / 2f - expected - 4f) < 0.5f,
                $"{where}: the backdrop is drawn {Core.RingLayout.BackdropPadding} px past the labels ({ring.BackdropDrawnSize / 2f:0} px incl. its fade, expected {expected:0})");
        }

        // The cursor stays hidden and locked every frame for a while, not just the first (it used to flicker).
        private IEnumerator CheckCursorHidden(WheelRing ring, string where)
        {
            bool hidden = true, focused = true;
            for (int i = 0; i < 15; i++)
            {
                yield return null;
                hidden &= !Cursor.visible && Cursor.lockState == CursorLockMode.Locked;
                focused &= Application.isFocused;
            }
            // Windows keeps the cursor locked only for the window in front: with another one in front
            // (someone using the PC during the run) the lock can't be seen, only that the ring asked for it.
            if (!focused && ring.CursorHidden && !hidden)
            {
                Skip($"{where}: the game window isn't in front, so the cursor lock can't be checked (the ring holds it: {ring.CursorHidden})");
                yield break;
            }
            Check(ring.CursorHidden && hidden, $"{where}: the cursor stays hidden and still for 15 frames (ring holds it {ring.CursorHidden}, visible {Cursor.visible}, {Cursor.lockState}, focused {focused})");
        }

        private IEnumerator WheelOpenState()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(2);
            Wheel.HoldForTest = true; // as if the wheel button were held down
            if (!Check(Wheel.OpenWheel(), "wheel opens"))
            {
                Wheel.HoldForTest = false;
                yield break;
            }
            yield return null;
            Check(Wheel.WheelOpen, "the wheel stays open while its button is held");
            Check(Wheel.InputBlocked && !AvatarInputHandler.main.IsEnabled(), "the open wheel holds the input stack: the player neither moves nor uses the tool");
            Check(Wheel.CrosshairHidden, "the crosshair is hidden while the wheel is open");
            Check(Wheel.Ring.PromptText.Contains(Language.main.Get("Close")), $"the wheel shows a close prompt (\"{Wheel.Ring.PromptText}\")");

            // Off to one side of the item, still in its sector: the glow fills the item's whole cone,
            // centred on the item, not a spot following the pointer.
            int count = Wheel.WheelSlots.Count;
            WheelRing quickRing = Wheel.Ring;
            WheelCone glow = quickRing.PointerView.Cone;
            float itemDegrees = Core.WheelGeometry.AngleOf(1, count);
            float off = itemDegrees + 120f / count;
            Wheel.SetPointer(Mathf.Cos(off * Mathf.Deg2Rad) * 200f, Mathf.Sin(off * Mathf.Deg2Rad) * 200f);
            yield return null;
            Check(Wheel.HoveredSlot == Wheel.WheelSlots[1] && Mathf.Abs(Mathf.DeltaAngle(glow.Centre, itemDegrees)) < 0.5f
                && Mathf.Approximately(glow.HalfWidth, Core.ConeGlow.HalfWidth(count)),
                $"pointing off to one side of item 2, the glow fills its cone ({glow.Centre:0} +-{glow.HalfWidth:0} degrees, item at {itemDegrees:0})");
            Check(!float.IsNaN(quickRing.PointerView.EdgeAngles.first) && quickRing.PointerView.CentreLine.gameObject.activeInHierarchy
                && Mathf.Abs(quickRing.PointerView.CentreLine.Radius - quickRing.DeadZoneRadius) < 0.5f,
                "faint lines mark the hovered item's sector, and a faint circle the dead zone's edge");
            CheckRingCentred(quickRing.Icons[1], "quick select");
            WheelCone.Rippling = false; // the glow's shape first, then the ripple through it

            // The cone always spans the dead zone's edge to the backdrop's; its light sits where the
            // pointer is: half way out along it at half way to the ring, at its outer end at the ring.
            float glowEnd = quickRing.BackdropRadius - Core.ConeGlow.EdgeGap;
            float itemAngle = itemDegrees * Mathf.Deg2Rad;
            Vector2 along = new(Mathf.Cos(itemAngle), Mathf.Sin(itemAngle));
            Wheel.SetPointer(along.x * (quickRing.DeadZoneRadius + quickRing.Radius) / 2f, along.y * (quickRing.DeadZoneRadius + quickRing.Radius) / 2f);
            yield return null;
            float halfGlow = (quickRing.DeadZoneRadius + glowEnd) / 2f;
            Check(Mathf.Abs(glow.Inner - quickRing.DeadZoneRadius) < 0.5f && Mathf.Abs(glow.Outer - glowEnd) < 0.5f && Mathf.Abs(glow.EmitterDistance - halfGlow) < 0.5f,
                $"half way out, the cone spans {glow.Inner:0}-{glow.Outer:0} px and is lit from half way along it ({glow.EmitterDistance:0} vs {halfGlow:0} px)");
            Check(glow.AlphaAt(itemDegrees, halfGlow) > glow.AlphaAt(itemDegrees, glow.Inner + 4f) && glow.AlphaAt(itemDegrees, halfGlow) > glow.AlphaAt(itemDegrees, glow.Outer - 4f),
                "and is brighter there than at either end of its centre line");
            Wheel.SetPointer(along.x * quickRing.Radius, along.y * quickRing.Radius);
            yield return null;
            Check(Mathf.Abs(glow.EmitterDistance - glowEnd) < 0.5f, $"at the ring, it is lit from the backdrop's edge ({glow.EmitterDistance:0} vs {glowEnd:0} px)");
            yield return CheckGlow(quickRing, "quick select");

            yield return CheckCentreGlow(quickRing, along, "quick select");
            yield return CheckRipple(quickRing, along);

            Options.wheelDeadZone = 200;
            float most = WheelInput.StickDeadZone;
            Options.wheelDeadZone = 0;
            float least = WheelInput.StickDeadZone;
            Options.wheelDeadZone = 40;
            Check(Mathf.Approximately(most, 0.9f) && Mathf.Approximately(least, 0.05f), $"the Stick Dead Zone option is held to 5-90% ({least:0.00}-{most:0.00})");

            Wheel.HoldForTest = false;
            yield return null;
            Check(!Wheel.WheelOpen, "letting go of the wheel button closes it (quick select)");
            Wheel.CloseWheel(false);
            yield return Frames(3);
            Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), "closing gives the input back to the player");
            Check(!Wheel.CrosshairHidden, "closing shows the crosshair again");
            QuickSlots.DeselectImmediate();
        }

        /*
         * Quick select with a controller (the sticks fed in by the test): letting the stick go puts
         * the pointer back in the middle, so letting go of the wheel button then selects nothing;
         * holding a direction and letting go of the button equips that item. The stick still held
         * out after that moves neither the player nor the camera until it is let go or turned 45°.
         */
        private IEnumerator WheelPadRelease()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            QuickSlots.Select(filled[0]);
            yield return Frames(2);
            try
            {
                Wheel.HoldForTest = true;
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                Check(Wheel.OpenWheel(), "the wheel opens for the controller");
                yield return Frames(2);
                int count = Wheel.WheelSlots.Count;
                float item = Core.WheelGeometry.AngleOf(1, count) * Mathf.Deg2Rad;
                Vector2 towards = new(Mathf.Cos(item), Mathf.Sin(item));
                WheelInput.SticksForTest = (Vector2.zero, towards * 0.95f);
                yield return Frames(2);
                Check(Wheel.HoveredSlot == Wheel.WheelSlots[1], $"the right stick towards item 2 hovers it (hovered slot {Wheel.HoveredSlot + 1})");
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                yield return Frames(3);
                Check(Wheel.HoveredSlot < 0 && Wheel.Ring.Pointer == Vector2.zero && Wheel.Ring.PointerView.CentreShown,
                    $"letting the stick go puts the pointer back in the middle, on nothing (hovered slot {Wheel.HoveredSlot + 1})");
                Wheel.HoldForTest = false;
                yield return Frames(2);
                Check(!Wheel.WheelOpen && ItemWheel.CurrentSlot(QuickSlots) == filled[0] && !ItemWheel.StickLatch.Latched,
                    $"then letting go of the wheel button selects nothing (still slot {ItemWheel.CurrentSlot(QuickSlots) + 1}), and no stick is held back");

                // Holding a direction and letting go of the button selects it.
                Wheel.HoldForTest = true;
                Wheel.OpenWheel();
                yield return Frames(2);
                WheelInput.SticksForTest = (Vector2.zero, towards * 0.95f);
                yield return Frames(2);
                Wheel.HoldForTest = false;
                yield return Frames(2);
                Check(!Wheel.WheelOpen && ItemWheel.CurrentSlot(QuickSlots) == Wheel.WheelSlots[1],
                    $"letting go of the button with the stick held towards item 2 equips it (slot {ItemWheel.CurrentSlot(QuickSlots) + 1})");
                Check(ItemWheel.StickLatch.Blocks(false) && GameInput.GetLookDelta() == Vector2.zero,
                    "and the right stick, still held, does not turn the camera");
                // A little further round, still under 45 degrees: still held back.
                float nearly = item + 30f * Mathf.Deg2Rad;
                WheelInput.SticksForTest = (Vector2.zero, new Vector2(Mathf.Cos(nearly), Mathf.Sin(nearly)) * 0.95f);
                yield return Frames(2);
                Check(ItemWheel.StickLatch.Blocks(false), "turned 30 degrees it is still held back");
                float away = item + 60f * Mathf.Deg2Rad;
                WheelInput.SticksForTest = (Vector2.zero, new Vector2(Mathf.Cos(away), Mathf.Sin(away)) * 0.95f);
                yield return Frames(2);
                Check(!ItemWheel.StickLatch.Latched, "turned 60 degrees the camera has it back");

                // The left stick likewise for walking, given back once it is let go.
                QuickSlots.Select(filled[0]);
                Wheel.HoldForTest = true;
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                Wheel.OpenWheel();
                yield return Frames(2);
                WheelInput.SticksForTest = (towards * 0.95f, Vector2.zero);
                yield return Frames(2);
                Wheel.HoldForTest = false;
                yield return Frames(2);
                Check(ItemWheel.StickLatch.Blocks(true) && GameInput.GetMoveDirection() == Vector3.zero, "aimed with the left stick, it does not walk the player once the wheel closes");
                // Let go, it springs back past the middle: still held through that, given back once it rests.
                WheelInput.SticksForTest = (-towards * 0.3f, Vector2.zero);
                yield return Frames(2);
                Check(ItemWheel.StickLatch.Blocks(true), "springing back past the middle it is still held back (no snapback)");
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                yield return new WaitForSecondsRealtime(Core.StickLatch.RestSeconds + 0.1f);
                Check(!ItemWheel.StickLatch.Latched, "resting in the middle, the player has it back");
            }
            finally
            {
                Wheel.HoldForTest = false;
                WheelInput.SticksForTest = null;
                ItemWheel.StickLatch.Clear();
                Wheel.CloseWheel(false);
            }
        }

        /*
         * Letting go of the quick wheel to take an item leaves the camera and the player where they
         * were: the right stick that aimed it, still held out, doesn't turn the camera, the left one
         * doesn't walk the player, and the mouse moved to aim doesn't turn the camera after closing.
         * While the wheel or the overlay is open the move stick doesn't walk or swim the player either
         * (the game's PlayerMotor reads it whatever the input stack holds).
         * The game is fed that input through GetLookDelta / GetMoveDirection, and the mod reads the
         * stick where it reads the pad (PadForTest, which in Below Zero reads 0 after ClearInput, as
         * the game does: reading it after ClearInput is what let Below Zero's camera turn). So this
         * checks the camera's look angles and the player's position, not only the latch. A control pass first
         * feeds the same input with the wheel shut: the camera has to turn and the player move.
         */
        private IEnumerator WheelReleaseStill()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return ToOpenWater();
            QuickSlots.Select(filled[0]);
            yield return Frames(3);
            MainCameraControl camera = MainCameraControl.main;
            Transform player = Player.main.transform;
            float Turned(Vector2 from) => Mathf.Abs(Mathf.DeltaAngle(from.x, camera.rotationX)) + Mathf.Abs(Mathf.DeltaAngle(from.y, camera.rotationY));
            Vector2 Look() => new(camera.rotationX, camera.rotationY);
            const int frames = 20;
            const float lookSpeed = 3f;
            try
            {
                // Drift: what the water does to a player with no input over the same frames.
                yield return UntilStill(player);
                Vector3 at = player.position;
                yield return Frames(frames);
                float drift = Vector3.Distance(at, player.position);

                // The control: the fed input reaches the camera and the player.
                Vector2 look = Look();
                at = player.position;
                GameInput_GetLookDelta_Patch.LookForTest = new Vector2(lookSpeed, 0f);
                GameInput_GetMoveDirection_Patch.MoveForTest = Vector3.forward;
                yield return Frames(2 * frames); // the player is slow to get going under water
                GameInput_GetLookDelta_Patch.LookForTest = null;
                GameInput_GetMoveDirection_Patch.MoveForTest = null;
                float controlTurn = Turned(look), controlMove = Vector3.Distance(at, player.position) - 2f * drift;
                Log($"    control: {2 * frames} frames of fed input turn the camera {controlTurn:0.0} degrees and move the player {controlMove:0.00} m beyond a {drift:0.00} m drift");
                bool cameraFed = controlTurn > 5f, playerFed = controlMove > 0.1f;
                if (!cameraFed)
                {
                    Skip($"the fed look input turned the camera only {controlTurn:0.0} degrees, so the camera checks prove nothing");
                }
                if (!playerFed)
                {
                    Skip($"the fed move input moved the player only {controlMove:0.00} m, so the player checks prove nothing");
                }
                // Under water the player glides on after the control pass: wait until it rests.
                yield return UntilStill(player);

                int count = Wheel.WheelSlots.Count;
                float item = Core.WheelGeometry.AngleOf(1, count) * Mathf.Deg2Rad;
                Vector2 towards = new(Mathf.Cos(item), Mathf.Sin(item));

                // The right stick aims, the button is let go, the stick stays out.
                Wheel.HoldForTest = true;
                WheelInput.PadForTest = (Vector2.zero, Vector2.zero);
                Check(Wheel.OpenWheel(), "the wheel opens for the right stick");
                yield return Frames(2);
                look = Look();
                WheelInput.PadForTest = (Vector2.zero, towards * 0.95f);
                GameInput_GetLookDelta_Patch.LookForTest = towards * lookSpeed;
                yield return HeldPastTap();
                if (cameraFed)
                {
                    Check(Turned(look) < 0.5f, $"aiming with the right stick doesn't turn the camera while the wheel is open ({Turned(look):0.00} degrees)");
                }
                look = Look();
                Wheel.HoldForTest = false;
                yield return Frames(frames);
                Check(!Wheel.WheelOpen && ItemWheel.CurrentSlot(QuickSlots) == Wheel.WheelSlots[1], $"letting go with the right stick out equips item 2 (slot {ItemWheel.CurrentSlot(QuickSlots) + 1})");
                if (cameraFed)
                {
                    Check(Turned(look) < 0.5f, $"the right stick still held after letting go doesn't turn the camera ({Turned(look):0.00} degrees over {frames} frames)");
                }
                GameInput_GetLookDelta_Patch.LookForTest = null;
                WheelInput.PadForTest = (Vector2.zero, Vector2.zero);
                yield return new WaitForSecondsRealtime(Core.StickLatch.RestSeconds + 0.1f);

                // The left stick likewise, for walking.
                QuickSlots.Select(filled[0]);
                Wheel.HoldForTest = true;
                Check(Wheel.OpenWheel(), "the wheel opens for the left stick");
                yield return Frames(2);
                at = player.position;
                WheelInput.PadForTest = (towards * 0.95f, Vector2.zero);
                GameInput_GetMoveDirection_Patch.MoveForTest = new Vector3(towards.x, 0f, towards.y);
                yield return HeldPastTap();
                float movedOpen = Vector3.Distance(at, player.position);
                at = player.position;
                Wheel.HoldForTest = false;
                yield return Frames(frames);
                float moved = Vector3.Distance(at, player.position);
                Check(!Wheel.WheelOpen && ItemWheel.CurrentSlot(QuickSlots) == Wheel.WheelSlots[1], $"letting go with the left stick out equips item 2 (slot {ItemWheel.CurrentSlot(QuickSlots) + 1})");
                if (playerFed)
                {
                    Check(movedOpen <= drift * 0.3f + 0.02f, $"aiming with the left stick doesn't move the player while the wheel is open ({movedOpen:0.000} m)");
                    Check(moved <= drift * 1.5f + 0.05f, $"the left stick still held after letting go doesn't move the player ({moved:0.000} m over {frames} frames, drift {drift:0.00} m)");
                }
                GameInput_GetMoveDirection_Patch.MoveForTest = null;
                WheelInput.PadForTest = (Vector2.zero, Vector2.zero);
                yield return new WaitForSecondsRealtime(Core.StickLatch.RestSeconds + 0.1f);
                WheelInput.PadForTest = null;

                // The mouse: moved to aim, then still once the button is let go.
                SetDevice(GameInput.Device.Keyboard);
                QuickSlots.Select(filled[0]);
                Wheel.HoldForTest = true;
                Check(Wheel.OpenWheel(), "the wheel opens for the mouse");
                yield return Frames(2);
                look = Look();
                GameInput_GetLookDelta_Patch.LookForTest = towards * 40f;
                for (int i = 0; i < 30 && Wheel.HoveredSlot != Wheel.WheelSlots[1]; i++)
                {
                    yield return null;
                }
                GameInput_GetLookDelta_Patch.LookForTest = null;
                yield return HeldPastTap();
                if (cameraFed)
                {
                    Check(Turned(look) < 0.5f, $"moving the mouse to aim doesn't turn the camera while the wheel is open ({Turned(look):0.00} degrees)");
                }
                Check(Wheel.HoveredSlot == Wheel.WheelSlots[1], $"moving the mouse towards item 2 hovers it (hovered slot {Wheel.HoveredSlot + 1})");
                look = Look();
                Wheel.HoldForTest = false;
                yield return Frames(frames);
                Check(!Wheel.WheelOpen && ItemWheel.CurrentSlot(QuickSlots) == Wheel.WheelSlots[1],
                    $"letting go after aiming with the mouse equips item 2 (slot {ItemWheel.CurrentSlot(QuickSlots) + 1})");
                if (cameraFed)
                {
                    Check(Turned(look) < 0.5f, $"the camera doesn't catch up on the aiming once the wheel closes ({Turned(look):0.00} degrees over {frames} frames)");
                }

                // The overlay likewise: the move stick doesn't walk the player while it is open.
                yield return UntilStill(player);
                at = player.position;
                GameInput_GetMoveDirection_Patch.MoveForTest = Vector3.forward;
                if (Check(Wheel.OpenOverlay(), "the overlay opens"))
                {
                    yield return HeldPastTap();
                    float overlayMoved = Vector3.Distance(at, player.position);
                    if (playerFed)
                    {
                        Check(overlayMoved <= drift * 0.3f + 0.02f, $"the move stick doesn't move the player while the overlay is open ({overlayMoved:0.000} m)");
                    }
                    Wheel.Overlay.Close();
                }
                GameInput_GetMoveDirection_Patch.MoveForTest = null;
            }
            finally
            {
                GameInput_GetLookDelta_Patch.LookForTest = null;
                GameInput_GetMoveDirection_Patch.MoveForTest = null;
                Wheel.HoldForTest = false;
                WheelInput.PadForTest = null;
                ItemWheel.StickLatch.Clear();
                Wheel.CloseWheel(false);
                QuickSlots.DeselectImmediate();
            }
        }

        // Held longer than a tap, in real time: a shorter hold is a tap, which steps instead of taking
        // the pointed item, and a frame count is a different time at every frame rate.
        private static IEnumerator HeldPastTap() => new WaitForSecondsRealtime(ItemWheel.TapTime + 0.1f);

        // Until the player moves under 2 mm a frame for 10 frames running (at most 5 s).
        private static IEnumerator UntilStill(Transform player)
        {
            float until = UnityEngine.Time.realtimeSinceStartup + 5f;
            int still = 0;
            Vector3 last = player.position;
            while (still < 10 && UnityEngine.Time.realtimeSinceStartup < until)
            {
                yield return null;
                still = Vector3.Distance(last, player.position) < 0.002f ? still + 1 : 0;
                last = player.position;
            }
        }

        /*
         * Spawns each vehicle next to the player (the game's own "spawn" command), gets in, checks the
         * vehicle's own bar is back and the wheel is off, gets out, checks the wheel is back on the
         * player's bar with the same item, and removes the vehicle again.
         */
        private IEnumerator WheelVehicles()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            // Spawning and the enter and exit animations take real time: up to about 15 s a vehicle.
            AllowMore(40);
            yield return ToOpenWater();
            QuickSlots.Select(filled[1]);
            yield return Frames(3);
#if SUBNAUTICA
            string[] vehicles = { "seamoth", "exosuit" };
#else
            string[] vehicles = { "exosuit" }; // Below Zero has no Seamoth; its Seatruck is not a Vehicle
#endif
            foreach (string kind in vehicles)
            {
                var before = new HashSet<Vehicle>(Object.FindObjectsOfType<Vehicle>());
                DevConsole.SendConsoleCommand("spawn " + kind);
                Vehicle vehicle = null;
                for (float waited = 0f; waited < 10f && vehicle == null; waited += 0.25f)
                {
                    yield return new WaitForSecondsRealtime(0.25f);
                    vehicle = Object.FindObjectsOfType<Vehicle>().FirstOrDefault(v => !before.Contains(v));
                }
                if (!Check(vehicle != null, $"{kind}: spawned next to the player"))
                {
                    continue;
                }
                yield return new WaitForSecondsRealtime(1f);
                vehicle.OnHandClick(Player.main.guiHand);
                for (float waited = 0f; waited < 6f && Player.main.GetVehicle() != vehicle; waited += 0.25f)
                {
                    yield return new WaitForSecondsRealtime(0.25f);
                }
                yield return new WaitForSecondsRealtime(1.5f);
                bool inside = Player.main.GetVehicle() == vehicle;
                Check(inside, $"{kind}: the player gets in");
                if (inside)
                {
                    CanvasGroup group = Hud.GetComponent<CanvasGroup>();
                    Check(!Wheel.BarHidden && (group == null || group.alpha == 1f), $"{kind}: inside, the vehicle's own bar shows (alpha {group?.alpha})");
                    Wheel.HoldForTest = true;
                    Check(!Wheel.OpenWheel() && !Wheel.WheelOpen, $"{kind}: inside, the wheel does not open");
                    Wheel.HoldForTest = false;
                    Check(!Wheel.OpenOverlay() && !Wheel.Overlay.IsOpen, $"{kind}: nor the overlay");
                    Player.main.TryEject();
                    for (float waited = 0f; waited < 6f && Player.main.GetMode() != Player.Mode.Normal; waited += 0.25f)
                    {
                        yield return new WaitForSecondsRealtime(0.25f);
                    }
                    yield return new WaitForSecondsRealtime(1f);
                    Check(Player.main.GetMode() == Player.Mode.Normal && Player.main.GetVehicle() == null, $"{kind}: the player gets out");
                    Check(Wheel.BarHidden && Wheel.HudSlot == ItemWheel.CurrentSlot(QuickSlots),
                        $"{kind}: out again, the wheel's HUD is back on the player's bar (HUD slot {Wheel.HudSlot + 1}, equipped {ItemWheel.CurrentSlot(QuickSlots) + 1})");
                    Wheel.HoldForTest = true;
                    Check(Wheel.OpenWheel(), $"{kind}: and the wheel opens again");
                    Wheel.HoldForTest = false;
                    Wheel.CloseWheel(false);
                    yield return Frames(2);
                    Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), $"{kind}: with the input the player's");
                }
                Object.Destroy(vehicle.gameObject);
                yield return Frames(2);
            }
#if BELOWZERO
            yield return Snowfox();
#endif
        }

        /*
         * A player reported Seamoth upgrades (sonar, the defence system) not working. The game reads a
         * vehicle's slot keys in uGUI_QuickSlots.Update, after it rebuilds the bar for the vehicle, so an
         * exception there, or anything that keeps the keys from it, breaks every upgrade. Fits a sonar
         * module to a spawned Seamoth, gets in and presses the real Slot 1 key (a keyboard event through
         * the Input System, so the game's own input path runs), then checks the sonar fired.
         */
        private IEnumerator VehicleUpgrades()
        {
#if SUBNAUTICA
            string binding = GameInput.GetBinding(GameInput.Device.Keyboard, GameInput.Button.Slot1, GameInput.BindingSet.Primary);
            var keyControl = UnityEngine.InputSystem.InputSystem.FindControl(binding ?? "") as UnityEngine.InputSystem.Controls.KeyControl;
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyControl == null || keyboard == null)
            {
                Skip($"Slot 1 is not bound to a keyboard key ({binding}), so it can't be pressed.");
                yield break;
            }
            AllowMore(60);
            yield return ToOpenWater();

            // Control: the same key press on foot equips slot 1, so a failure in the Seamoth is not the test's key press.
            Options.slotCount = 12;
            Options.quickbarStyle = (int)Core.QuickbarStyle.Classic;
            QuickSlotsPlus.RedrawQuickSlots();
            InventoryItem tool = Inventory.main.container.FirstOrDefault(item => item.item != null && IsEquippable(item));
            if (tool != null)
            {
                QuickSlots.DeselectImmediate();
                QuickSlots.Bind(0, tool);
                yield return Frames(3);
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState(keyControl.keyCode));
                yield return Frames(3);
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState());
                yield return Frames(3);
                Check(QuickSlots.activeSlot == 0, $"control: on foot, pressing {binding} equips slot 1 (active slot {QuickSlots.activeSlot + 1}, key held now {keyControl.isPressed})");
                QuickSlots.DeselectImmediate();
                yield return Frames(10);
            }

            var cases = new (Core.QuickbarStyle style, bool pilotLabels)[]
            {
                (Core.QuickbarStyle.Classic, true), (Core.QuickbarStyle.Classic, false), (Core.QuickbarStyle.ItemWheel, false),
            };
            foreach (var (style, pilotLabels) in cases)
            {
                string name = $"{style}, labels while piloting {(pilotLabels ? "on" : "off")}";
                Options.slotCount = 12;
                Options.quickbarStyle = (int)style;
                Options.showLabels = true;
                Options.showLabelsWhilePiloting = pilotLabels;
                QuickSlotsPlus.RedrawQuickSlots();

                DevConsole.SendConsoleCommand("item seamothsonarmodule");
                InventoryItem module = null;
                for (float waited = 0f; waited < 5f && module == null; waited += 0.25f)
                {
                    yield return new WaitForSecondsRealtime(0.25f);
                    module = Inventory.main.container.GetItems(TechType.SeamothSonarModule)?.FirstOrDefault();
                }
                var before = new HashSet<Vehicle>(Object.FindObjectsOfType<Vehicle>());
                DevConsole.SendConsoleCommand("spawn seamoth");
                Vehicle vehicle = null;
                for (float waited = 0f; waited < 10f && vehicle == null; waited += 0.25f)
                {
                    yield return new WaitForSecondsRealtime(0.25f);
                    vehicle = Object.FindObjectsOfType<Vehicle>().FirstOrDefault(v => !before.Contains(v));
                }
                if (!Check(module != null && vehicle != null, $"{name}: a sonar module and a Seamoth (module {module != null}, Seamoth {vehicle != null})"))
                {
                    if (vehicle != null) Object.Destroy(vehicle.gameObject);
                    continue;
                }
                yield return new WaitForSecondsRealtime(1f);
                Inventory.main.container.RemoveItem(module.item, true);
                Check(vehicle.modules.AddItem("SeamothModule1", module, true), $"{name}: the sonar goes in the Seamoth's first upgrade slot");
                vehicle.OnHandClick(Player.main.guiHand);
                for (float waited = 0f; waited < 6f && Player.main.GetVehicle() != vehicle; waited += 0.25f)
                {
                    yield return new WaitForSecondsRealtime(0.25f);
                }
                yield return new WaitForSecondsRealtime(1.5f);
                if (Check(Player.main.GetVehicle() == vehicle, $"{name}: the player gets in"))
                {
                    uGUI_QuickSlots bar = Hud;
                    Check(bar != null && ReferenceEquals(bar.target, vehicle) && bar.icons != null && bar.icons.Length == 4,
                        $"{name}: the bar shows the Seamoth's 4 upgrade slots (target is the Seamoth {ReferenceEquals(bar?.target, vehicle)}, icons {bar?.icons?.Length})");
                    float usedBefore = vehicle.quickSlotTimeUsed[0];
                    QuickSlotType type = vehicle.GetQuickSlotType(0, out TechType inSlot);
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState(keyControl.keyCode));
                    bool sawDown = false;
                    for (int f = 0; f < 3; f++)
                    {
                        yield return null;
                        sawDown |= GameInput.GetButtonDown(GameInput.Button.Slot1);
                    }
                    UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState());
                    yield return Frames(3);
                    // The sonar is a Selectable module: its key selects it and the left mouse button fires it.
                    Check(vehicle.activeSlot == 0, $"{name}: pressing {binding} selects the sonar (active slot {vehicle.activeSlot + 1}, slot 1 holds {inSlot} ({type}), "
                        + $"the game saw Slot1 down {sawDown}, can use items {Player.main.GetCanItemBeUsed()}, focused {Application.isFocused})");
                    var mouse = UnityEngine.InputSystem.Mouse.current;
                    if (mouse != null)
                    {
                        Vector2 at = mouse.position.ReadValue();
                        UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState { position = at }.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                        yield return Frames(3);
                        UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState { position = at });
                        yield return Frames(3);
                        Check(vehicle.quickSlotTimeUsed[0] != usedBefore && vehicle.GetQuickSlotCooldown(0) < 1f,
                            $"{name}: and the left mouse button fires it (used at {usedBefore:0.00} -> {vehicle.quickSlotTimeUsed[0]:0.00}, cooldown {vehicle.GetQuickSlotCooldown(0):0.00}, "
                            + $"avatar input on {AvatarInputHandler.main != null && AvatarInputHandler.main.IsEnabled()}, powered {vehicle.IsPowered()})");
                    }
                    Player.main.TryEject();
                    for (float waited = 0f; waited < 6f && Player.main.GetMode() != Player.Mode.Normal; waited += 0.25f)
                    {
                        yield return new WaitForSecondsRealtime(0.25f);
                    }
                    yield return new WaitForSecondsRealtime(1f);
                }
                Object.Destroy(vehicle.gameObject);
                yield return Frames(2);
            }
#else
            Skip("Below Zero has no Seamoth.");
            yield break;
#endif
        }

        /*
         * Somewhere a vehicle can be spawned and driven: a player in a base or a sub (the test saves'
         * usual spot) is moved out into open water first. Below Zero: beside the Seatruck, which is in
         * water; else above the drop pod. Subnautica: under the lifepod. The save was made before the
         * tests, so the next load is back where the player was.
         */
        private IEnumerator ToOpenWater()
        {
            Player player = Player.main;
            if (!player.IsInside() && player.IsUnderwater())
            {
                yield break;
            }
            Vector3? to = null;
#if BELOWZERO
            SeaTruckMotor truck = SeaTruckCab();
            if (truck != null)
            {
                to = truck.transform.position + truck.transform.right * 15f;
            }
            else if (Object.FindObjectOfType<LifepodDrop>() is LifepodDrop pod)
            {
                to = pod.transform.position + Vector3.up * 3f + pod.transform.forward * 10f;
            }
            player.ExitCurrentInterior();
#else
            if (EscapePod.main != null)
            {
                to = EscapePod.main.transform.position + Vector3.down * 8f;
            }
            player.SetCurrentSub(null);
#endif
            if (to == null)
            {
                Log("    no Seatruck, drop pod or lifepod to move out to: vehicles spawn where the player is");
                yield break;
            }
            player.SetPosition(to.Value);
            Log($"    moved the player out to open water at {to.Value}");
            yield return new WaitForSecondsRealtime(2f);
        }

#if BELOWZERO
        // The Seatruck's front cab, or null.
        private static SeaTruckMotor SeaTruckCab() =>
            Object.FindObjectsOfType<SeaTruckMotor>().FirstOrDefault(m => m.truckSegment != null && m.truckSegment.isMainCab);

        // The Snowfox has no quick slots of its own: riding it, the wheel stays off; off it, it is back.
        private IEnumerator Snowfox()
        {
            var before = new HashSet<Hoverbike>(Object.FindObjectsOfType<Hoverbike>());
            DevConsole.SendConsoleCommand("spawn hoverbike");
            Hoverbike bike = null;
            for (float waited = 0f; waited < 10f && bike == null; waited += 0.25f)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                bike = Object.FindObjectsOfType<Hoverbike>().FirstOrDefault(b => !before.Contains(b));
            }
            if (!Check(bike != null, "Snowfox: spawned next to the player"))
            {
                yield break;
            }
            yield return new WaitForSecondsRealtime(1f);
            bike.EnterVehicle();
            yield return new WaitForSecondsRealtime(1.5f);
            Check(Player.main.inHovercraft, $"Snowfox: the player gets on (mode {Player.main.GetMode()})");
            Wheel.HoldForTest = true;
            Check(!Wheel.OpenWheel() && !Wheel.WheelOpen && !Wheel.OpenOverlay(), "Snowfox: riding it, neither the wheel nor the overlay opens");
            Wheel.HoldForTest = false;
            Check(!Wheel.BarHidden, "Snowfox: and the wheel HUD gives the bar back, as the game shows it");
            bike.ExitVehicle();
            yield return new WaitForSecondsRealtime(1.5f);
            Check(!Player.main.inHovercraft && Player.main.GetMode() == Player.Mode.Normal, "Snowfox: the player gets off");
            Check(Wheel.BarHidden, "Snowfox: off it, the wheel HUD is back");
            Wheel.HoldForTest = true;
            Check(Wheel.OpenWheel(), "Snowfox: and the wheel opens again");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(2);
            Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), "Snowfox: with the input the player's");
            Object.Destroy(bike.gameObject);
            yield return Frames(2);
        }
#endif

        /*
         * What TeleportationTool does to the player and the quickbar, step by step (OnToolActionStart,
         * MovePlayer, then Player.CompleteTeleportation), without the Seatruck and its teleporter
         * module it needs to really go. The game turns the hotkeys off on Inventory.main.quickSlots at
         * the start and on again on whatever object is there at the end; death does the same.
         */
        private IEnumerator WheelTeleport()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            InventoryItem tool = null;
#if BELOWZERO
            tool = Inventory.main.container.FirstOrDefault(i => i.techType == TechType.TeleportationTool);
            if (tool == null)
            {
                DevConsole.SendConsoleCommand("item TeleportationTool");
                yield return new WaitForSecondsRealtime(0.5f);
                tool = Inventory.main.container.FirstOrDefault(i => i.techType == TechType.TeleportationTool);
            }
            Check(tool != null, "the Seatruck teleportation tool is in the inventory");
#endif
            if (tool == null)
            {
                tool = QuickSlots.binding[filled[1]];
            }
            QuickSlots.Bind(1, tool);
            QuickSlots.Select(1);
            yield return Frames(3);
            Wheel.HoldForTest = true;
            Check(Wheel.OpenWheel(), "the wheel is open when the teleport starts");

            // OnToolActionStart.
            Player player = Player.main;
            player.forceCinematicMode = true;
            player.playerController.SetEnabled(false);
            Inventory.main.quickSlots.SetIgnoreHotkeyInput(true);
            player.GetPDA().SetIgnorePDAInput(true);
            try
            {
                yield return Frames(2);
                Check(!Wheel.WheelOpen, "the teleport closes the open wheel");
                Check(!Wheel.OpenWheel() && !Wheel.OpenOverlay() && !Wheel.Overlay.IsOpen, "and neither the wheel nor the overlay opens while teleporting");
                int equipped = ItemWheel.CurrentSlot(QuickSlots);
                QuickSlots.SlotNext();
                QuickSlots.SlotKeyDown(0);
                yield return null;
                Check(ItemWheel.CurrentSlot(QuickSlots) == equipped, $"previous/next and the hotkeys do nothing while teleporting (slot {ItemWheel.CurrentSlot(QuickSlots) + 1}, was {equipped + 1})");

                // A redraw in the middle (an option changed, a key rebound) must keep the hotkeys off.
                yield return Redraw();
                Check(Inventory.main.quickSlots.ignoreHotkeyInput, "a redraw while teleporting keeps the game's hotkeys off");
                QuickSlots.SlotKeyDown(0);
                yield return null;
                Check(ItemWheel.CurrentSlot(QuickSlots) != 0, "so a hotkey after the redraw still does nothing");

                // MovePlayer: the tool goes back in the inventory.
#if BELOWZERO
                Inventory.main.ReturnHeld();
#else
                QuickSlots.DeselectImmediate();
#endif
                yield return Frames(2);
                Check(ItemWheel.CurrentSlot(QuickSlots) == -1, $"the tool put away (slot {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            }
            finally
            {
                Wheel.HoldForTest = false;
                // Player.CompleteTeleportation, without the teleport effects.
                Inventory.main.quickSlots.SetIgnoreHotkeyInput(false);
                player.GetPDA().SetIgnorePDAInput(false);
                player.playerController.inputEnabled = true;
                player.cinematicModeActive = false;
                player.playerController.SetEnabled(true);
            }
            yield return Frames(2);
            // The HUD is hidden while the player is in cinematic mode, and shows the bar again after.
            Check(Wheel.HudSlot == -1, $"after the teleport the HUD shows nothing equipped (HUD slot {Wheel.HudSlot + 1})");
            Check(QuickSlots.binding[1] == tool, "the tool keeps its slot");
            Wheel.HoldForTest = true;
            Check(Wheel.OpenWheel(), "after the teleport the wheel opens again");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(3);
            QuickSlots.SlotKeyDown(1);
            yield return Frames(3);
            Check(ItemWheel.CurrentSlot(QuickSlots) == 1 && Wheel.HudSlot == 1,
                $"and the hotkeys work again (slot {ItemWheel.CurrentSlot(QuickSlots) + 1}, HUD {Wheel.HudSlot + 1}; input {AvatarInputHandler.main.IsEnabled()}, mode {Player.main.GetMode()}, hotkeys off {QuickSlots.ignoreHotkeyInput}, cinematic {Player.main.cinematicModeActive})");
            Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), "with the input the player's");
#if BELOWZERO
            yield return RealTeleport(tool);
#endif
        }

#if BELOWZERO
        /*
         * The real thing, when the save has a Seatruck with a built, powered teleportation module:
         * the tool's own action, the warp into the Seatruck, then the Seatruck's pilot seat (its own
         * quick slots on the bar, the wheel off) and back up again.
         */
        private IEnumerator RealTeleport(InventoryItem tool)
        {
            SeaTruckTeleporter teleporter = SeaTruckTeleporter.teleporters.FirstOrDefault(t => t != null && t.isPowered && t.isConstructed);
            if (teleporter == null)
            {
                Skip("No Seatruck with a powered teleportation module in this save: the real teleport is not tested (the steps above are).");
                yield break;
            }
            AllowMore(45);
            // Select toggles: only when the tool is not out already.
            if (ItemWheel.CurrentSlot(QuickSlots) != QuickSlots.GetSlotByItem(tool))
            {
                QuickSlots.Select(QuickSlots.GetSlotByItem(tool));
            }
            yield return new WaitForSecondsRealtime(1.5f); // drawn, so the tool is ready to use
            var held = Inventory.main.GetHeldTool() as TeleportationTool;
            if (!Check(held != null, $"the teleportation tool is in hand ({Inventory.main.GetHeldTool()?.GetType().Name ?? "nothing"})"))
            {
                yield break;
            }
            held.OnToolActionStart();
            yield return new WaitForSecondsRealtime(0.5f);
            Check(QuickSlots.ignoreHotkeyInput && !Wheel.OpenWheel() && !Wheel.OpenOverlay(), "real teleport: the game has the hotkeys off, and the wheel and overlay do not open");
            var watch = Stopwatch.StartNew();
            while ((Player.main.cinematicModeActive || QuickSlots.ignoreHotkeyInput) && watch.Elapsed.TotalSeconds < 30)
            {
                yield return new WaitForSecondsRealtime(0.25f);
            }
            yield return new WaitForSecondsRealtime(1f);
            Check(!Player.main.cinematicModeActive && !QuickSlots.ignoreHotkeyInput,
                $"real teleport: finished after {watch.Elapsed.TotalSeconds:0.0} s, hotkeys back on");
            Check(Player.main.IsInside() && Player.main.GetMode() == Player.Mode.Normal, "real teleport: the player is in the Seatruck, on foot");
            Check(Wheel.BarHidden && Wheel.HudSlot == ItemWheel.CurrentSlot(QuickSlots),
                $"real teleport: the wheel HUD is on (HUD slot {Wheel.HudSlot + 1}, equipped {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            Wheel.HoldForTest = true;
            Check(Wheel.OpenWheel(), "real teleport: the wheel opens in the Seatruck");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(3);
            QuickSlots.SlotKeyDown(QuickSlots.GetSlotByItem(tool));
            yield return Frames(3);
            Check(ItemWheel.CurrentSlot(QuickSlots) == QuickSlots.GetSlotByItem(tool), "real teleport: a hotkey equips again");

            SeaTruckMotor motor = SeaTruckCab();
            if (!Check(motor != null, "the Seatruck's cab is found"))
            {
                yield break;
            }
            motor.StartPiloting();
            yield return new WaitForSecondsRealtime(1.5f);
            Check(!ReferenceEquals(Hud.target, QuickSlots) && !Wheel.BarHidden, "Seatruck: piloting, the bar shows the Seatruck's own modules, not the wheel");
            Wheel.HoldForTest = true;
            Check(!Wheel.OpenWheel() && !Wheel.OpenOverlay(), "Seatruck: piloting, neither the wheel nor the overlay opens");
            Wheel.HoldForTest = false;
            motor.SetPiloting(false);
            yield return new WaitForSecondsRealtime(1.5f);
            Check(Player.main.GetMode() == Player.Mode.Normal && Wheel.BarHidden, $"Seatruck: out of the seat, the wheel HUD is back (mode {Player.main.GetMode()})");
            // Sitting down puts the tool away, and with nothing equipped the HUD draws no icon (by design).
            int equipped = ItemWheel.CurrentSlot(QuickSlots);
            Check(Wheel.HudIcon.Active == (equipped >= 0), $"Seatruck: the HUD icon is drawn exactly when something is equipped (equipped {equipped + 1}, icon {(Wheel.HudIcon.Active ? "drawn" : "hidden")})");
            int toolSlot = QuickSlots.GetSlotByItem(tool);
            if (equipped != toolSlot)
            {
                QuickSlots.SlotKeyDown(toolSlot);
            }
            yield return Frames(3);
            Check(Wheel.HudIcon.Active && Wheel.HudSlot == toolSlot, $"Seatruck: equipping after standing up draws the HUD icon again (HUD slot {Wheel.HudSlot + 1}, icon {(Wheel.HudIcon.Active ? "drawn" : "hidden")})");
            Wheel.HoldForTest = true;
            Check(Wheel.OpenWheel(), "Seatruck: and the wheel opens again");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(2);
            Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), "Seatruck: with the input the player's");
        }
#endif

        private IEnumerator WheelResume()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            foreach (int direction in new[] { 1, -1 })
            {
                QuickSlots.Select(filled[2]);
                yield return Frames(3);
                QuickSlots.DeselectImmediate();
                yield return Frames(3);
                Wheel.Step(direction);
                yield return Frames(3);
                Check(ItemWheel.CurrentSlot(QuickSlots) == filled[2],
                    $"{(direction > 0 ? "next" : "previous")} after putting it away brings back slot {filled[2] + 1} (on {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            }

            // The last item moved to another slot: it is found there.
            InventoryItem last = QuickSlots.binding[filled[2]];
            QuickSlots.DeselectImmediate();
            QuickSlots.Bind(1, last);
            yield return Frames(2);
            Wheel.Step(1);
            yield return Frames(3);
            Check(ItemWheel.CurrentSlot(QuickSlots) == 1, $"moved to slot 2, the last item is brought back from there (on {ItemWheel.CurrentSlot(QuickSlots) + 1})");

            // Taken off the bar: the first filled slot.
            QuickSlots.DeselectImmediate();
            QuickSlots.Unbind(1);
            yield return Frames(2);
            Wheel.Step(-1);
            yield return Frames(3);
            Check(ItemWheel.CurrentSlot(QuickSlots) == filled[0], $"taken off the bar, previous equips the first filled slot {filled[0] + 1} (on {ItemWheel.CurrentSlot(QuickSlots) + 1})");
        }

        private IEnumerator WheelEdgeCases()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            InventoryItem tool = QuickSlots.binding[filled[1]];

            // No slots at all.
            Options.slotCount = 0;
            yield return Redraw();
            yield return Frames(2);
            Check(!Wheel.OpenWheel() && !Wheel.WheelOpen, "0 slots: the wheel does not open");
            Wheel.Step(1);
            yield return null;
            Check(Wheel.HudSlot == -1 && Wheel.PopupAlpha == 0f, $"0 slots: previous/next do nothing, no HUD icon and no popup (HUD slot {Wheel.HudSlot + 1}, popup {Wheel.PopupAlpha:0.00})");
            Wheel.OpenOverlay();
            yield return null;
            Check(!Wheel.Overlay.IsOpen && !Wheel.InputBlocked, "0 slots: the overlay does not open either, and the input stays the player's");
            Wheel.Overlay.Close();

            // Slots, but nothing bound to them.
            Options.slotCount = 10;
            yield return Redraw();
            QuickSlots.DeselectImmediate();
            for (int i = 0; i < 10; i++)
            {
                QuickSlots.Unbind(i);
            }
            yield return Frames(2);
            Check(!Wheel.OpenWheel(), "nothing bound: the wheel (filled slots only) does not open");
            Wheel.Step(1);
            Wheel.Step(-1);
            yield return null;
            Check(Wheel.HudSlot == -1 && ItemWheel.CurrentSlot(QuickSlots) < 0, "nothing bound: previous/next equip nothing");
            Check(Wheel.OpenOverlay() && Wheel.Overlay.IsOpen && Wheel.Overlay.Ring.Count == 10,
                $"nothing bound: the overlay still opens with every empty slot, to fill them ({Wheel.Overlay.Ring.Count} slots)");
            Wheel.Overlay.Close();
            yield return null;

            // A single item.
            QuickSlots.Bind(4, tool);
            QuickSlots.Select(4);
            yield return Frames(3);
            Wheel.HoldForTest = true;
            Check(Wheel.OpenWheel() && Wheel.WheelSlots.Count == 1 && Wheel.WheelSlots[0] == 4, $"one item: the wheel opens with just it ({Wheel.WheelSlots.Count} items)");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return null;
            Wheel.Step(1);
            yield return null;
            Check(ItemWheel.CurrentSlot(QuickSlots) == 4 && Wheel.HudSlot == 4, $"one item: next stays on it (slot {ItemWheel.CurrentSlot(QuickSlots) + 1})");

            // Slots taken away while the wheel, then the overlay, is open.
            if (!SetUpWheelBar(out filled))
            {
                yield break;
            }
            yield return Frames(2);
            Wheel.HoldForTest = true;
            Wheel.OpenWheel();
            yield return null;
            Options.slotCount = 3;
            yield return Redraw();
            yield return Frames(2);
            Check(Wheel.WheelSlots.All(s => s < 3) || !Wheel.WheelOpen, $"down to 3 slots with the wheel open: it shows none of the removed ones (wheel {(Wheel.WheelOpen ? "open" : "closed")})");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(2);
            Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), "and closing it gives the input back");
            Options.slotCount = 10;
            yield return Redraw();
            Wheel.OpenOverlay();
            yield return null;
            Options.slotCount = 2;
            yield return Redraw();
            yield return Frames(2);
            Check(!Wheel.Overlay.IsOpen || Wheel.Overlay.Ring.Count == 2, $"down to 2 slots with the overlay open: it shows only those ({(Wheel.Overlay.IsOpen ? Wheel.Overlay.Ring.Count + " slots" : "closed")})");
            Wheel.Overlay.Close();
            yield return Frames(2);
            Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), "and closing it gives the input back");
        }

        private IEnumerator WheelEscape()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(2);
            Wheel.OpenWheel();
            IngameMenu.main.Open();
            yield return Frames(2);
            Check(!Wheel.WheelOpen && !IngameMenu.main.selected, "Esc with the wheel open closes the wheel and no pause menu opens");

            Wheel.OpenOverlay();
            yield return null;
            IngameMenu.main.Open();
            yield return Frames(2);
            Check(!Wheel.Overlay.IsOpen && !IngameMenu.main.selected, "Esc with the overlay open closes the overlay and no pause menu opens");
            if (IngameMenu.main.selected)
            {
                IngameMenu.main.Close();
            }
        }

        private IEnumerator WheelRingLooks()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(2);
            Wheel.OpenWheel();
            yield return null;
            CheckBackdrop(Wheel.Ring, "quick select");
            Canvas wheelCanvas = Wheel.Ring.Canvas;
            uGUI_Pings pings = UnityEngine.Object.FindObjectOfType<uGUI_Pings>();
            Canvas pingsCanvas = pings != null ? pings.GetComponentInParent<Canvas>() : null;
            Check(wheelCanvas != null && wheelCanvas.overrideSorting && pingsCanvas != null && WheelRing.SortsAbove(wheelCanvas, pingsCanvas),
                $"quick select sorts above the compass markers ({wheelCanvas?.sortingLayerName} {wheelCanvas?.sortingOrder} vs {pingsCanvas?.name} {pingsCanvas?.sortingLayerName} {pingsCanvas?.sortingOrder})");

            // The blur backdrop: the screen behind, captured the frame the wheel opens.
            Wheel.CloseWheel(false);
            Options.wheelBackdrop = (int)Core.WheelBackdrop.Blur;
            Wheel.OpenWheel();
            yield return Frames(3);
            var blurImage = Wheel.Ring.Root.GetComponentsInChildren<UnityEngine.UI.RawImage>(true).FirstOrDefault();
            Check(Wheel.Ring.Blurred && blurImage != null && blurImage.texture != null && Wheel.Ring.Root.GetComponent<CanvasGroup>().alpha == 1f,
                "the blur backdrop shows the screen behind, blurred, once captured");
            Wheel.CloseWheel(false);
            Options.wheelBackdrop = (int)Core.WheelBackdrop.Dark;
            Wheel.OpenWheel();
            yield return null;
            Check(!Wheel.Ring.Blurred && Wheel.Ring.DarkShown, "and the dark disc is back with the option");
            Wheel.CloseWheel(false);

            Wheel.OpenOverlay();
            yield return null;
            QuickSlotOverlay overlay = Wheel.Overlay;
            CheckBackdrop(overlay.Ring, "overlay");
            Check(overlay.GetComponent<UnityEngine.UI.Image>().color.a == 0f, "the overlay does not dim the screen: its click catcher is clear");
            // No crowding: even with every slot, hovered icons do not touch and the prompt stays on screen.
            int count = QuickSlots.slotCount;
            WheelRing overlayRing = overlay.Ring;
            float apart = 2f * overlayRing.Radius * Mathf.Sin(Mathf.PI / count);
            Canvas root = overlayRing.Root.GetComponentInParent<Canvas>().rootCanvas;
            float half = ((RectTransform)root.transform).rect.height / 2f;
            Check(apart >= WheelRing.HoveredSize && overlayRing.BackdropRadius + Core.RingLayout.PromptGap <= half,
                $"{count} slots: neighbours {apart:0} px apart (hovered icons {WheelRing.HoveredSize:0} px), backdrop {overlayRing.BackdropRadius:0} of {half:0} px");
            bool oneText = true;
            for (int i = 0; i < count; i++)
            {
                oneText &= overlay.CellTextCount(i) == 1;
            }
            Check(oneText, "each overlay slot has its hotkey label only, no separate slot number");
            overlay.HoverForTest(1);
            yield return Frames(2);
            CheckRingCentred(overlayRing.Icons[1], "overlay");
            WheelCone overlayGlow = overlayRing.PointerView.Cone;
            float overlayEnd = overlayRing.BackdropRadius - Core.ConeGlow.EdgeGap;
            Check(overlayRing.PointerView.Visible && Mathf.Abs(overlayGlow.Inner - overlayRing.DeadZoneRadius) < 0.5f && Mathf.Abs(overlayGlow.Outer - overlayEnd) < 0.5f,
                $"overlay: the same cone, from the dead zone to the backdrop's edge ({overlayGlow.Inner:0}-{overlayGlow.Outer:0} px)");
            WheelCone.Rippling = false;
            yield return CheckGlow(overlayRing, "overlay");
            WheelCone.Rippling = true;
            Check(overlayRing.PromptText.Contains(Language.main.Get("Close")), $"the overlay shows a close prompt (\"{overlayRing.PromptText}\")");
            yield return CheckCursorHidden(overlayRing, "overlay");
            overlay.Close();
        }

        private IEnumerator WheelPopupPrompts()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            Options.wheelShowLabels = true;
            QuickSlots.Select(filled[1]);
            foreach (Core.HudPosition position in Enum.GetValues(typeof(Core.HudPosition)))
            {
                Options.hudPosition = (int)position;
                yield return Redraw();
                Wheel.Step(1); // now on filled[2]: one item each side at least
                yield return SwipeDone();
                var previous = Wheel.PopupPreviousText;
                var next = Wheel.PopupNextText;
                bool shown = previous.gameObject.activeSelf && next.gameObject.activeSelf;
                Check(shown && previous.text == WheelInput.Format(GameInput.Button.CyclePrev) && next.text == WheelInput.Format(GameInput.Button.CycleNext),
                    $"{position}: Cycle previous / next buttons shown at the popup's ends (\"{previous.text}\" / \"{next.text}\")");
                Check(next.rectTransform.anchoredPosition.x > previous.rectTransform.anchoredPosition.x,
                    $"{position}: the next end is further right ({next.rectTransform.anchoredPosition} vs {previous.rectTransform.anchoredPosition})");

                // The item after the equipped one in the popup is the one Cycle next goes to, on the next side.
                int centre = Wheel.PopupSlots.IndexOf(ItemWheel.CurrentSlot(QuickSlots));
                if (Check(centre > 0 && centre + 1 < Wheel.PopupSlots.Count,
                    $"{position}: the equipped item has a previous and a next one in the popup (at {centre} of {Wheel.PopupSlots.Count})"))
                {
                    float nextX = Wheel.PopupIcons[centre + 1].root.anchoredPosition.x;
                    float prevX = Wheel.PopupIcons[centre - 1].root.anchoredPosition.x;
                    Check(nextX > prevX, $"{position}: the next item sits right of the previous one ({nextX:0} vs {prevX:0})");
                    // Each button sits on the line from the equipped icon to the item it steps to, in the gap.
                    foreach (var (prompt, item, which) in new[] { (previous, Wheel.PopupIcons[centre - 1], "previous"), (next, Wheel.PopupIcons[centre + 1], "next") })
                    {
                        Vector2 p = prompt.rectTransform.anchoredPosition, q = item.root.anchoredPosition;
                        float along = Vector2.Dot(p, q.normalized), off = Mathf.Abs(p.x * q.normalized.y - p.y * q.normalized.x);
                        Check(off < 2f && along > Options.hudIconSize / 2f - 1f && along < q.magnitude - Core.HudLayout.PopupIconSize(Options.hudIconSize) / 2f + 1f,
                            $"{position}: the {which} button sits between the equipped icon and its item ({p} toward {q})");
                    }
                }
                bool labels = true;
                for (int i = 0; i < Wheel.PopupSlots.Count; i++)
                {
                    WheelIcon icon = Wheel.PopupIcons[i];
                    if (icon.Active)
                    {
                        labels &= icon.label != null && icon.label.gameObject.activeSelf && icon.label.text == LabelUtil.GetSlotKeyText(Wheel.PopupSlots[i]);
                    }
                }
                Check(labels, $"{position}: every popup item shows its own hotkey");
                Check(Wheel.HudIcon.label == null || !Wheel.HudIcon.label.gameObject.activeInHierarchy,
                    $"{position}: the equipped item shows no hotkey label");
            }
            QuickSlots.DeselectImmediate();
        }

        private IEnumerator WheelSwipe()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Redraw();
            // After the redraw, which puts the tool away: with nothing out, a step brings it back in place.
            QuickSlots.Select(filled[1]);
            yield return Frames(3);
            Wheel.Step(1);
            Check(Wheel.Swiping, "a step slides the popup");
            float started = UnityEngine.Time.unscaledTime;
            while (Wheel.Swiping && UnityEngine.Time.unscaledTime - started < 1f)
            {
                yield return null;
            }
            float took = UnityEngine.Time.unscaledTime - started;
            Check(!Wheel.Swiping && took <= Core.PopupSwipe.Seconds + 0.05f, $"the slide is over within {Core.PopupSwipe.Seconds} s (took {took:0.000} s, one frame of slack)");

            // Ends exactly where the popup lays the items out without a slide.
            var after = Wheel.PopupIcons.Select(i => i.root.anchoredPosition).ToList();
            Wheel.Step(-1);
            Wheel.Step(1);
            yield return Frames(15);
            bool same = Wheel.PopupIcons.Select(i => i.root.anchoredPosition).Zip(after, (a, b) => (a - b).sqrMagnitude < 0.5f).All(x => x);
            Check(same, "the slide ends at the same spots as an unanimated popup");

            // A slot picked with its own hotkey (QuickSlots.Select, as the hotkey does) does not slide.
            QuickSlots.Select(filled[0]);
            yield return null;
            Check(!Wheel.Swiping, "picking a slot directly does not slide");
            QuickSlots.DeselectImmediate();
        }

        private IEnumerator WheelUseText()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            Options.hudPosition = (int)Core.HudPosition.BottomRight;
            yield return Redraw();
            yield return Frames(3);
            float home = Wheel.UseTextFromTop;
            Check(home > 400f, $"a corner HUD leaves the tool prompt where the game puts it ({home:0} px from the top)");

            Options.hudPosition = (int)Core.HudPosition.BottomCenter;
            yield return Redraw();
            yield return Frames(3);
            float moved = Wheel.UseTextFromTop;
            Check(Mathf.Abs(moved - 190f) < 20f, $"bottom centre: the tool prompt moves up under the compass ({moved:0} px from the top)");

            Options.hudPosition = (int)Core.HudPosition.TopLeft;
            yield return Redraw();
            yield return Frames(3);
            float back = Wheel.UseTextFromTop;
            Check(Mathf.Abs(back - home) < 1f, $"leaving bottom centre puts the tool prompt back ({back:0} vs {home:0} px)");

            Options.hudPosition = (int)Core.HudPosition.BottomCenter;
            yield return Redraw();
            yield return Frames(3);
            // With a Seaglide in hand the game writes its power on the subscript line and lays the lines out again.
            InventoryItem glide = Inventory.main.container.FirstOrDefault(i => i.item != null && i.item.GetTechType() == TechType.Seaglide);
            if (glide == null)
            {
                Skip("No Seaglide in the inventory: carry one to test its power line under the compass.");
            }
            else
            {
                QuickSlots.Bind(9, glide);
                QuickSlots.Select(9);
                // Every frame as drawn (end of frame), from the moment it is drawn: the power line is on
                // its mark whenever it shows, never a frame elsewhere first (it used to jump into place).
                float worst = 0f, worstAt = 0f;
                float drawStart = UnityEngine.Time.unscaledTime;
                while (UnityEngine.Time.unscaledTime - drawStart < 1.5f)
                {
                    yield return new WaitForEndOfFrame();
                    TMPro.TextMeshProUGUI sub = HandReticle.main.compTextUseSubscript;
                    if (sub.gameObject.activeInHierarchy && !string.IsNullOrEmpty(sub.text) && sub.alpha > 0f)
                    {
                        float off = Mathf.Abs(Wheel.UseSubscriptFromTop - 190f);
                        if (off > worst)
                        {
                            worst = off;
                            worstAt = Wheel.UseSubscriptFromTop;
                        }
                    }
                }
                Check(worst < 20f, $"the power line is drawn on its mark from its first frame (furthest off: {worstAt:0} px from the top)");
                HandReticle reticle = HandReticle.main;
                for (Transform tr = reticle.compTextUseSubscript.transform; tr != null && tr != reticle.transform.parent; tr = tr.parent)
                {
                    Log($"    prompt line parent {tr.name}: layout {tr.GetComponent<UnityEngine.UI.LayoutGroup>()?.GetType().Name ?? "none"}, fitter {tr.GetComponent<UnityEngine.UI.ContentSizeFitter>() != null}");
                }
                float useAt = Wheel.UseTextFromTop, subAt = Wheel.UseSubscriptFromTop;
                bool useShown = reticle.compTextUse.gameObject.activeInHierarchy;
                Check(Mathf.Abs(subAt - 190f) < 20f && (!useShown || useAt > subAt + 10f && useAt < 300f),
                    $"with the Seaglide out, its power sits first under the compass and the other line below it ({subAt:0} and {useAt:0} px from the top; \"{reticle.compTextUseSubscript.text}\")");
                // Cycling to the knife and back: the power line comes back to the same place.
                QuickSlots.SlotNext();
                yield return Frames(3);
                QuickSlots.Select(9);
                yield return Frames(3);
                float again = Wheel.UseSubscriptFromTop;
                Check(Mathf.Abs(again - subAt) < 1f, $"cycling away and back leaves the power line where it was ({again:0} vs {subAt:0} px)");
                QuickSlots.DeselectImmediate();
                QuickSlots.Unbind(9);
                yield return Frames(3);
            }

        }

        private IEnumerator WheelEmptyHotkey()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            Options.wheelShowLabels = true;
            QuickSlots.Select(filled[1]);
            yield return Frames(5);
            Wheel.Step(1);
            Wheel.Step(-1);
            yield return null;
            Check(Wheel.PopupAlpha > 0f, $"the popup is showing before the empty-slot hotkey (alpha {Wheel.PopupAlpha:0.00})");
            // Slot 2 (index 1) is empty in the test bar: picking it with its hotkey puts the tool away.
            QuickSlots.Select(1);
            bool flashed = false;
            for (int i = 0; i < 15; i++)
            {
                yield return null;
                flashed |= Wheel.HudSlot == 1 || (Wheel.HudIcon.label != null && Wheel.HudIcon.label.text == LabelUtil.GetSlotKeyText(1) && Wheel.HudIcon.label.text != "");
            }
            Check(!flashed, "a hotkey on an empty slot never shows that slot's label on the HUD");
            Check(Wheel.HudSlot == -1, $"and leaves nothing equipped (HUD on slot {Wheel.HudSlot + 1})");
            Check(Wheel.PopupAlpha == 0f, $"the popup goes with the HUD icon at once, not after its fade (alpha {Wheel.PopupAlpha:0.00})");
        }

        // A different item out by any means (a hotkey here) shows the popup in place; putting it away does not.
        private IEnumerator WheelEquipPopup()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            QuickSlots.DeselectImmediate();
            yield return WaitSeconds(QuickSlotsPlus.Options.hudPopupSeconds + PopupGoneAfter);
            Check(Wheel.PopupAlpha == 0f, $"no popup with nothing out (alpha {Wheel.PopupAlpha:0.00})");
            QuickSlots.Select(filled[0]);
            yield return Frames(3);
            Check(Wheel.HudSlot == filled[0] && Wheel.PopupAlpha == 1f, $"equipping slot {filled[0] + 1} by its hotkey shows the popup (alpha {Wheel.PopupAlpha:0.00})");
            yield return WaitSeconds(QuickSlotsPlus.Options.hudPopupSeconds + PopupGoneAfter);
            QuickSlots.Select(filled[2]);
            yield return Frames(3);
            Check(Wheel.HudSlot == filled[2] && Wheel.PopupAlpha == 1f, $"switching to slot {filled[2] + 1} shows it again (alpha {Wheel.PopupAlpha:0.00})");
            yield return WaitSeconds(QuickSlotsPlus.Options.hudPopupSeconds + PopupGoneAfter);
            QuickSlots.Deselect();
            for (int i = 0; i < 30; i++)
            {
                yield return null;
            }
            Check(Wheel.HudSlot == -1 && Wheel.PopupAlpha == 0f, $"putting it away shows no popup (alpha {Wheel.PopupAlpha:0.00})");
        }

        private const float PopupGoneAfter = 0.6f;

        private static IEnumerator WaitSeconds(float seconds)
        {
            float until = UnityEngine.Time.unscaledTime + seconds;
            while (UnityEngine.Time.unscaledTime < until)
            {
                yield return null;
            }
        }

        private IEnumerator WheelClear()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(3); // the rebuilt bar reaches the HUD a frame later

            // Quick select only picks: no clear button there.
            Wheel.HoldForTest = true;
            if (Check(Wheel.OpenWheel(), "wheel opens"))
            {
                yield return null;
                // By the word: the clear button's glyph (right click) is also Close's.
                Check(!Wheel.Ring.PromptText.Contains(Language.main.Get("QuickslotClear")), $"quick select has no clear prompt (\"{Wheel.Ring.PromptText}\")");
            }
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(2);

            // The overlay clears the hovered slot.
            QuickSlotOverlay overlay = Wheel.Overlay;
            if (!Check(Wheel.OpenOverlay(), "overlay opens"))
            {
                yield break;
            }
            yield return null;
            Check(overlay.Ring.PromptText.Contains(WheelInput.ClearText(false)) || overlay.Ring.PromptText.Contains(WheelInput.ClearText(true)),
                $"the overlay's prompt names the clear button (\"{overlay.Ring.PromptText}\")");
            // With keyboard and mouse right click clears here, so the close it shows is the wheel button
            // (middle click), not the game's cancel (right click).
            {
#if SUBNAUTICA
                var system = GameInput.input as GameInputSystem;
                GameInput.Device device = system != null ? system.lastDevice : GameInput.Device.Keyboard;
                if (system != null) system.lastDevice = GameInput.Device.Keyboard;
#else
                GameInput.Device device = GameInput.lastDevice;
                GameInput.lastDevice = GameInput.Device.Keyboard;
#endif
                overlay.Close();
                yield return null;
                Wheel.OpenOverlay();
                yield return null;
                string prompt = overlay.Ring.PromptText, clear = WheelInput.ClearText(false);
                int at = prompt.LastIndexOf(clear, StringComparison.Ordinal);
                string close = at < 0 ? prompt : prompt.Substring(at + clear.Length);
                Check(!WheelInput.Gamepad && close.Contains(WheelInput.WheelButtonText()) && !close.Contains(WheelInput.Format(GameInput.Button.UICancel)),
                    $"the overlay's close is the wheel button with keyboard and mouse (\"{prompt}\")");
#if SUBNAUTICA
                if (system != null) system.lastDevice = device;
#else
                GameInput.lastDevice = device;
#endif
            }
            overlay.ClearSlot(filled[2]);
            yield return null;
            Check(QuickSlots.binding[filled[2]] == null, $"clear empties slot {filled[2] + 1}");
            Check(overlay.IsOpen && overlay.Hovered == filled[2], "the overlay stays open on the now empty slot");
            overlay.Close();
            yield return Frames(30);
        }

        private IEnumerator WheelPadHold()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(3);
            QuickSlots.Select(filled[1]);
            yield return Frames(3);

            // Nothing showing to start with: the popup from Select above fades first.
            float popupGone = Options.hudPopupSeconds + 0.6f;
            AllowMore(2 * popupGone + 3); // it waits for the popup to fade twice
            yield return new WaitForSecondsRealtime(popupGone);

            // A tap: nothing on the press; the step and its popup come on letting go.
            Wheel.HoldForTest = true;
            Wheel.BeginHold(QuickSlots, 1);
            yield return null;
            Check(Wheel.HoldPending && !Wheel.WheelOpen && Wheel.PopupAlpha == 0f, $"pressing next shows no popup yet and does not open the wheel (popup {Wheel.PopupAlpha:0.00})");
            Check(ItemWheel.CurrentSlot(QuickSlots) == filled[1], "and does not step yet");
            Wheel.HoldForTest = false;
            yield return Frames(2);
            Check(!Wheel.WheelOpen && ItemWheel.CurrentSlot(QuickSlots) == filled[2], $"letting go quickly steps to slot {filled[2] + 1} (on {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            Check(Wheel.PopupAlpha > 0f, "and the tap shows the popup");
            yield return new WaitForSecondsRealtime(popupGone);

            // A hold: the wheel opens after TapTime, not before, and no popup shows on the way.
            Wheel.HoldForTest = true;
            Wheel.BeginHold(QuickSlots, 1);
            yield return new WaitForSecondsRealtime(ItemWheel.TapTime * 0.5f);
            Check(!Wheel.WheelOpen && Wheel.PopupAlpha == 0f, $"half of {ItemWheel.TapTime} s in, the wheel is still closed and no popup shows (popup {Wheel.PopupAlpha:0.00})");
            yield return new WaitForSecondsRealtime(ItemWheel.TapTime * 0.7f);
            Check(Wheel.WheelOpen && Wheel.PopupAlpha == 0f, $"after {ItemWheel.TapTime} s held, the wheel is open, with no popup");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(2);
            Check(Wheel.PopupAlpha == 0f, "nor after it closes without a change");

            // Previous held opens the overlay, also without a popup, even one still fading from a tap.
            Wheel.Step(1);
            yield return null;
            Wheel.HoldForTest = true;
            Wheel.BeginHold(QuickSlots, -1);
            yield return new WaitForSecondsRealtime(ItemWheel.TapTime * 1.2f);
            Check(Wheel.Overlay.IsOpen, "holding previous opens the overlay");
            Check(Wheel.PopupAlpha == 0f, $"with the tap's popup gone (popup {Wheel.PopupAlpha:0.00})");
            Wheel.HoldForTest = false;
            Wheel.Overlay.Close();
            yield return Frames(30);
        }

        private IEnumerator WheelPdaAssign()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            InventoryItem item = Inventory.main.container.FirstOrDefault(i => i.item != null && IsEquippable(i) && QuickSlots.GetSlotByItem(i) < 0);
            if (item == null)
            {
                Skip("No fifth tool in the inventory to bind from the PDA.");
                yield break;
            }
            PDA pda = Player.main.GetPDA();
            pda.Open(PDATab.Inventory);
            yield return Frames(20);
            CanvasGroup group = Hud.GetComponent<CanvasGroup>();
            Check(group != null && group.alpha == 0f && !group.blocksRaycasts, $"the PDA shows no quickbar in wheel mode (alpha {group?.alpha})");

            // The game's Assign (a controller's triangle / Y) opens the wheel with every slot.
            QuickSlots.BeginAssign(item);
            yield return null;
            Check(Wheel.Assigning && Wheel.WheelSlots.Count == QuickSlots.slotCount, $"Assign opens the wheel with all {QuickSlots.slotCount} slots ({Wheel.WheelSlots.Count})");
            Check(QuickSlots.assignSlot < 0, "and not the game's own assign on the hidden bar");
            uGUI_Tooltip.Set(null);
            yield return null;
            bool tooltip = uGUI_Tooltip.visible;
            Check(!tooltip, "no item tooltip over the assign wheel");
            Canvas wheelCanvas = Wheel.Ring.Canvas;
            Canvas below = null;
            foreach (Canvas c in uGUI_PDA.main.GetComponentsInChildren<Canvas>(true).Concat(uGUI_PDA.main.GetComponentsInParent<Canvas>(true)))
            {
                if (wheelCanvas == null || !WheelRing.SortsAbove(wheelCanvas, c))
                {
                    below = c;
                }
            }
            Check(wheelCanvas != null && wheelCanvas.overrideSorting && below == null,
                $"the assign wheel sorts over every PDA canvas (layer {wheelCanvas?.sortingLayerName} {wheelCanvas?.sortingOrder}; not over {below?.name} {below?.sortingLayerName} {below?.sortingOrder})");
            Transform backdrop = Wheel.Ring.Root.Find("Backdrop");
            Check(Wheel.Ring.CentreShown && backdrop != null && Wheel.Ring.CentreIcon.GetSiblingIndex() > backdrop.GetSiblingIndex()
                && Wheel.Ring.CentreIcon.GetComponent<CanvasGroup>()?.alpha != 0f,
                "the item being bound shows in the middle of the assign wheel, in front of the backdrop");
            yield return CheckCursorHidden(Wheel.Ring, "the PDA's assign wheel");
            CheckBackdrop(Wheel.Ring, "the PDA's assign wheel");
            int target = 5; // empty in the test bar
            var (x, y) = Wheel.WheelPosition(Wheel.WheelSlots.IndexOf(target));
            Wheel.SetPointer(x, y);
            Check(Wheel.HoveredSlot == target, $"pointing at empty slot {target + 1} hovers it");
            Wheel.CloseWheel(true);
            yield return null;
            Check(QuickSlots.binding[target] == item, $"picking it binds the item to slot {target + 1}");

            // Assigning always selects then confirms: unlike on foot, letting go of the wheel button
            // leaves it open, and the inventory under it takes no click until it is closed.
            int pauseWas = Options.overlayPause;
            Options.overlayPause = (int)Core.OverlayPause.Always;
            bool pdaFrozen = UWE.FreezeTime.Contains(UWE.FreezeTime.Id.PDA);
            bool clickPassed = true;
            // Whether the PDA takes mouse clicks at all before the wheel opens: Below Zero turns its raycaster off
            // while the controller is the last device used.
            InventoryItem anyIcon = Inventory.main.container.FirstOrDefault(i => i != item && PinnedItems.IconOf(i) != null);
            UnityEngine.EventSystems.BaseRaycaster pdaRaycaster = anyIcon == null ? null : PinnedItems.IconOf(anyIcon).canvas.rootCanvas.GetComponent<UnityEngine.EventSystems.BaseRaycaster>();
            bool mouseBefore = pdaRaycaster != null && pdaRaycaster.isActiveAndEnabled;
            if (Check(Wheel.OpenAssignWheel(item, false), "the wheel button opens the assign wheel"))
            {
                yield return Frames(3); // the wheel button is not held: released at once
                Check(Wheel.Assigning, "as on foot, letting go of the wheel button leaves the assign wheel open to confirm");
                // The PDA owns the pause in there: Pause Game in Item Wheel neither adds one nor ends the PDA's.
                Check(!UWE.FreezeTime.Contains(QuickSlotOverlay.PauseId) && UWE.FreezeTime.Contains(UWE.FreezeTime.Id.PDA) == pdaFrozen,
                    $"the assign wheel leaves the pause to the PDA (PDA pause {pdaFrozen})");
                clickPassed = Patches.uGUI_ItemsContainer_Click_Patch.Click(ref clickPassed);
                Check(!clickPassed && !Patches.uGUI_ItemsContainer_Click_Patch.BeginDrag(ref clickPassed),
                    "the inventory under the open assign wheel takes no click or drag (no item picked up onto the cursor)");
                // And a real click on an inventory item under it, sent where the item is on screen.
                InventoryItem under = Inventory.main.container.FirstOrDefault(i => i != item && PinnedItems.IconOf(i) != null);
                if (under != null)
                {
                    GameObject took = RealClick(PinnedItems.IconOf(under).rectTransform);
                    yield return Frames(2);
                    Check(took != null && !ItemDragManager.isDragging && Inventory.main.container.Contains(under) && Wheel.Assigning,
                        $"a real click on the {under.techType} under the assign wheel picks nothing up and leaves the wheel open (hit {took?.name}, dragging {ItemDragManager.isDragging})");
                    if (ItemDragManager.isDragging)
                    {
                        ItemDragManager.DragStop();
                    }
                }
                int confirmSlot = Array.FindIndex(QuickSlots.binding, b => b == null);
                var (cx, cy) = Wheel.WheelPosition(Wheel.WheelSlots.IndexOf(confirmSlot));
                Wheel.SetPointer(cx, cy);
                bool hoveredBefore = Wheel.HoveredSlot == confirmSlot;
                WheelInput.SubmitForTest = true;
                yield return Frames(2);
                Check(!Wheel.WheelOpen && QuickSlots.binding[confirmSlot] == item,
                    $"a click confirms it, binding slot {confirmSlot + 1} (open {Wheel.WheelOpen}, hovered first {hoveredBefore}, click still pending {WheelInput.SubmitForTest}, slot holds {QuickSlots.binding[confirmSlot]?.techType})");
                yield return Frames(2);
                bool passes = false;
                Check(Patches.uGUI_ItemsContainer_Click_Patch.Click(ref passes), "with the buttons up again, the inventory takes clicks");
                Check(pdaRaycaster == null || pdaRaycaster.isActiveAndEnabled == mouseBefore,
                    $"closing it leaves the PDA's mouse clicks as they were (on {mouseBefore})");
                if (under != null && mouseBefore)
                {
                    yield return Frames(10);
                    GameObject hit = RealClick(PinnedItems.IconOf(under).rectTransform, press: false);
                    Check(hit != null && hit.transform.IsChildOf(PinnedItems.IconOf(under).transform.parent),
                        $"and a click there reaches the {under.techType} again (hits {hit?.name}; PDA open {Player.main.GetPDA().isInUse}, icon active {PinnedItems.IconOf(under).isActiveAndEnabled})");
                }
                Check(UWE.FreezeTime.Contains(UWE.FreezeTime.Id.PDA) == pdaFrozen, "closing the assign wheel leaves the PDA's pause as it was");
            }
            Options.overlayPause = pauseWas;

            // A slot's hotkey with the assign wheel open binds to that slot, whatever is hovered.
            int keySlot = Array.FindIndex(QuickSlots.binding, b => b == null);
            if (keySlot >= 0 && Check(Wheel.OpenAssignWheel(item, false), "the assign wheel opens for a hotkey"))
            {
                yield return Frames(2);
                Wheel.SetPointer(x, y); // hovering slot {target + 1}
                QuickSlots.SlotKeyDown(keySlot);
                yield return null;
                Check(!Wheel.WheelOpen && QuickSlots.binding[keySlot] == item,
                    $"slot {keySlot + 1}'s hotkey binds the item there and closes the wheel, though slot {target + 1} was hovered");
            }

            // The tooltip names the wheel button instead of 1-5.
            if (!WheelInput.Gamepad)
            {
                string before = TooltipFactory.stringKeyRange15;
                Patches.TooltipFactory_ItemActions_Patch.Prefix();
                string during = TooltipFactory.stringKeyRange15;
                Patches.TooltipFactory_ItemActions_Patch.Finalizer();
                Check(during == WheelInput.WheelButtonText() && TooltipFactory.stringKeyRange15 == before,
                    $"the PDA tooltip binds with the wheel button (\"{during}\" instead of \"{before}\")");
            }
            // Closing the PDA with the assign wheel still open (its own button, not Cancel): the wheel
            // goes, and the camera turns again (it once put back the PDA's "off" as it closed).
            QuickSlots.BeginAssign(item);
            yield return null;
            Check(Wheel.Assigning, "Assign opens the wheel again");
            pda.Close();
            yield return Frames(40);
            Check(!Wheel.WheelOpen, "closing the PDA leaves no wheel open");
            Check(MainCameraControl.main == null || MainCameraControl.main.mouseLookEnabled, "and mouse look works again after the PDA closed under the assign wheel");

            // Out of the PDA, the game's Assign is the game's own: the wheel only opens in the PDA.
            QuickSlots.BeginAssign(item);
            yield return null;
            Check(!Wheel.WheelOpen, "Assign outside the PDA opens no wheel");
            QuickSlots.EndAssign();

            // Assign straight after opening the PDA, before its opening animation ends and it unlocks the
            // cursor (PDA.Activated): the cursor stays hidden over the wheel, and is free once it closes.
            pda.Open(PDATab.Inventory);
            yield return null;
            QuickSlots.BeginAssign(item);
            if (Check(Wheel.Assigning, "Assign straight after opening the PDA opens the wheel"))
            {
                float until = UnityEngine.Time.unscaledTime + 1.5f; // past the opening animation
                while (UnityEngine.Time.unscaledTime < until)
                {
                    yield return null;
                }
                yield return CheckCursorHidden(Wheel.Ring, "the assign wheel opened before the PDA finished opening");
                Wheel.CloseWheel(false);
                yield return Frames(3);
                // With a controller the game keeps the cursor locked anyway (UWE.Utils.alwaysLockCursor).
                bool free = UWE.Utils.alwaysLockCursor || !Application.isFocused || (Cursor.visible && Cursor.lockState != CursorLockMode.Locked);
                Check(free, $"and once it closes, the PDA's cursor is free (visible {Cursor.visible}, {Cursor.lockState}, device {CurrentDevice()}, always locked {UWE.Utils.alwaysLockCursor})");
            }
            pda.Close();
            yield return Frames(40);
        }

        private IEnumerator WheelOff()
        {
            Options.quickbarStyle = (int)Core.QuickbarStyle.Classic;
            yield return Redraw();
            CanvasGroup group = Hud.GetComponent<CanvasGroup>();
            Check((group == null || group.alpha == 1f) && (Wheel == null || !Wheel.BarHidden), "classic style: bar visible, nothing taken over");
            Options.slotCount = 10;
            yield return Redraw();
            CheckBar(10, "classic style after the wheel");
        }

        /*
         * One round of what redraws the bar and the wheel: slot count, style, labels and backdrop changed,
         * then the wheel, the overlay and its item picker opened and closed.
         */
        private IEnumerator MemoryRound(int round)
        {
            Options.slotCount = round % 2 == 0 ? 20 : 5;
            Options.quickbarStyle = (int)(round % 3 == 2 ? Core.QuickbarStyle.Classic : Core.QuickbarStyle.ItemWheel);
            Options.showLabels = round % 2 == 0;
            Options.wheelBackdrop = round % 2;
            yield return Redraw();
            if (Wheel == null || !ItemWheel.Enabled)
            {
                yield break;
            }
            Wheel.HoldForTest = true;
            try
            {
                if (Wheel.OpenWheel())
                {
                    yield return Frames(2);
                }
            }
            finally
            {
                Wheel.HoldForTest = false;
                Wheel.CloseWheel(false);
            }
            if (Wheel.OpenOverlay())
            {
                yield return Frames(2);
                for (int slot = 0; slot < QuickSlots.slotCount; slot++)
                {
                    if (QuickSlots.binding[slot] == null)
                    {
                        Wheel.Overlay.Choose(slot); // the item picker, if anything can go there
                        yield return Frames(2);
                        break;
                    }
                }
                Wheel.Overlay.Close();
                yield return Frames(2);
            }
        }

        // Collected and unloaded, so only what is still referenced is counted.
        private static IEnumerator Settle()
        {
            GC.Collect();
            yield return Resources.UnloadUnusedAssets();
            yield return Frames(2);
        }

        /*
         * What this mod makes, counted: the HUD's objects and texts (the bar, its labels, the wheel and
         * the overlay all live there), the textures, sprites and materials loaded, and the wheel's own
         * objects, of which there must be exactly one each.
         */
        private static Dictionary<string, int> CountObjects()
        {
            var bar = Object.FindObjectOfType<uGUI_QuickSlots>();
            Transform hud = bar != null ? bar.transform.root : null;
            bool InScene(Component c) => c != null && c.gameObject.scene.IsValid();
            return new Dictionary<string, int>
            {
                ["HUD objects"] = hud != null ? hud.GetComponentsInChildren<Transform>(true).Length : 0,
                ["HUD texts"] = hud != null ? hud.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true).Length : 0,
                ["textures"] = Resources.FindObjectsOfTypeAll<Texture2D>().Length,
                ["render textures"] = Resources.FindObjectsOfTypeAll<RenderTexture>().Length,
                ["sprites"] = Resources.FindObjectsOfTypeAll<Sprite>().Length,
                ["materials"] = Resources.FindObjectsOfTypeAll<Material>().Length,
                ["ItemWheel"] = Resources.FindObjectsOfTypeAll<ItemWheel>().Count(InScene),
                ["QuickSlotOverlay"] = Resources.FindObjectsOfTypeAll<QuickSlotOverlay>().Count(InScene),
                ["WheelInput blocker"] = Resources.FindObjectsOfTypeAll<GameObject>().Count(g => g.name == "QuickSlotsPlus WheelInput" && g.scene.IsValid()),
            };
        }

        // Each count at most slack more than before; the wheel's own objects one each.
        private void CheckCounts(Dictionary<string, int> before, Dictionary<string, int> after, string when, params string[] only)
        {
            foreach (var pair in after)
            {
                if (only.Length > 0 && Array.IndexOf(only, pair.Key) < 0)
                {
                    continue;
                }
                bool single = pair.Key == "ItemWheel" || pair.Key == "QuickSlotOverlay" || pair.Key == "WheelInput blocker";
                int was = before.TryGetValue(pair.Key, out int b) ? b : 0;
                if (single)
                {
                    Check(pair.Value == 1, $"{when}: one {pair.Key} (found {pair.Value})");
                }
                else
                {
                    int slack = pair.Key.StartsWith("HUD", StringComparison.Ordinal) ? 6 : 3;
                    Check(pair.Value <= was + slack, $"{when}: {pair.Key} {was} -> {pair.Value} (at most {slack} more)");
                }
            }
        }

        // Bytes the managed heap grew by per call, over calls calls. A collection in the middle spoils the
        // difference, so a try that saw one is done again (up to five times).
        private static long BytesPerCall(int calls, Action action)
        {
            action();
            long result = 0;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                int collections = GC.CollectionCount(0);
                long before = GC.GetTotalMemory(false);
                for (int i = 0; i < calls; i++)
                {
                    action();
                }
                result = Math.Max(0L, GC.GetTotalMemory(false) - before) / calls;
                if (GC.CollectionCount(0) == collections)
                {
                    break;
                }
            }
            return result;
        }

        private IEnumerator WheelMemory()
        {
            int countWas = Options.slotCount, styleWas = Options.quickbarStyle, backdropWas = Options.wheelBackdrop;
            bool labelsWere = Options.showLabels;
            try
            {
                if (!SetUpWheelBar(out _))
                {
                    yield break;
                }
                yield return MemoryRound(0); // the first round makes what is only made once (sprites, blur texture)
                yield return MemoryRound(1);
                yield return Settle();
                var before = CountObjects();
                for (int round = 0; round < 20; round++)
                {
                    yield return MemoryRound(round);
                }
                yield return Settle();
                var after = CountObjects();
                Log("    counts: " + string.Join(", ", after.Select(p => $"{p.Key} {before[p.Key]} -> {p.Value}")));
                CheckCounts(before, after, "after 20 rounds of redraws");

                // Garbage per frame with the wheel, then the overlay and its picker, open.
                long control = BytesPerCall(100, () => allocSink = new byte[256]);
                // Below Zero's older Mono doesn't count small allocations in GC.GetTotalMemory (it reads 0 for
                // this too), so there the garbage checks would prove nothing.
                bool canMeasure = control >= 256;
                if (!canMeasure)
                {
                    Skip($"This game's runtime doesn't report small allocations (a 256-byte array a call read as {control} bytes), so garbage per frame isn't measured.");
                }
                Options.quickbarStyle = (int)Core.QuickbarStyle.ItemWheel;
                Options.slotCount = 10;
                yield return Redraw();
                if (!SetUpWheelBar(out int[] filled))
                {
                    yield break;
                }
                Wheel.HoldForTest = true;
                try
                {
                    if (Check(Wheel.OpenWheel(), "the wheel opens to measure"))
                    {
                        yield return Frames(2);
                        long perCall = BytesPerCall(500, Wheel.Update);
                        Log($"    wheel open: {perCall} bytes a frame");
                        if (canMeasure) Check(perCall <= BudgetBytesPerFrame, $"the open wheel allocates at most {BudgetBytesPerFrame} bytes a frame ({perCall})");
                    }
                }
                finally
                {
                    Wheel.HoldForTest = false;
                    Wheel.CloseWheel(false);
                }
                yield return Frames(2);
                if (Check(Wheel.OpenOverlay(), "the overlay opens to measure"))
                {
                    yield return Frames(2);
                    long perCall = BytesPerCall(500, Wheel.Overlay.Update);
                    Log($"    overlay open: {perCall} bytes a frame");
                    if (canMeasure) Check(perCall <= BudgetBytesPerFrame, $"the open overlay allocates at most {BudgetBytesPerFrame} bytes a frame ({perCall})");
                    QuickSlots.Unbind(filled[0]);
                    Wheel.Overlay.Choose(filled[0]);
                    yield return Frames(2);
                    if (Wheel.Overlay.PickingFor >= 0)
                    {
                        perCall = BytesPerCall(500, Wheel.Overlay.Update);
                        Log($"    item picker open: {perCall} bytes a frame");
                        if (canMeasure) Check(perCall <= BudgetBytesPerFrame, $"the item picker allocates at most {BudgetBytesPerFrame} bytes a frame ({perCall})");
                    }
                    Wheel.Overlay.Close();
                }
            }
            finally
            {
                Options.slotCount = countWas;
                Options.quickbarStyle = styleWas;
                Options.wheelBackdrop = backdropWas;
                Options.showLabels = labelsWere;
                QuickSlotsPlus.RedrawQuickSlots();
            }
        }

        private static object allocSink;

        /*
         * Mixed input: moving with a controller stick while using the mouse flips the game's last-used
         * device every frame. Before 3.0.0 the mod redrew the quickbar on every flip
         * (GameInput.OnPrimaryDeviceChanged), so with mixed input it redrew constantly. Now nothing may
         * redraw, pile up or allocate. In Subnautica real pad and mouse events go through the input
         * system, so the game itself switches; Below Zero's legacy input can't take a fake device, so
         * there (and in a second pass in Subnautica) the device is flipped directly.
         */
        private IEnumerator MixedInput()
        {
            int countWas = Options.slotCount, styleWas = Options.quickbarStyle;
            GameInput.Device deviceWas = CurrentDevice();
            try
            {
                foreach (var style in new[] { Core.QuickbarStyle.Classic, Core.QuickbarStyle.ItemWheel })
                {
                    if (!SetUpWheelBar(out _))
                    {
                        yield break;
                    }
                    Options.quickbarStyle = (int)style;
                    yield return Redraw();
                    yield return MixedRound(style == Core.QuickbarStyle.Classic ? "classic bar" : "item wheel HUD", false);
                    if (style != Core.QuickbarStyle.ItemWheel)
                    {
                        continue;
                    }
                    Wheel.HoldForTest = true;
                    try
                    {
                        if (Check(Wheel.OpenWheel(), "the wheel opens for mixed input"))
                        {
                            yield return MixedRound("the open wheel", true);
                            Check(Wheel.WheelOpen, "the wheel stays open through mixed input");
                        }
                    }
                    finally
                    {
                        Wheel.HoldForTest = false;
                        Wheel.CloseWheel(false);
                    }
                }
            }
            finally
            {
                WheelInput.SticksForTest = null;
                WheelRing.MouseForTest = null;
                SetDevice(deviceWas);
                Options.slotCount = countWas;
                Options.quickbarStyle = styleWas;
                QuickSlotsPlus.RedrawQuickSlots();
            }
        }

        private IEnumerator MixedRound(string where, bool wheelOpen)
        {
            yield return Settle();
            var before = CountObjects();
            int draws = LabelUtil.DrawCount, redraws = QuickSlotsPlus.RedrawCount;
#if SUBNAUTICA
            // Real events: a pad's left stick one frame, a mouse move the next.
            int switches = 0;
            GameInput.Device last = CurrentDevice();
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var pad = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>("QuickSlotsPlus test pad");
            try
            {
                for (int i = 0; i < 60; i++)
                {
                    if (i % 2 == 0)
                    {
                        UnityEngine.InputSystem.InputSystem.QueueStateEvent(pad, new UnityEngine.InputSystem.LowLevel.GamepadState { leftStick = new Vector2(0f, i % 4 == 0 ? 0.8f : 0.7f) });
                    }
                    else if (mouse != null)
                    {
                        UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState { position = mouse.position.ReadValue(), delta = new Vector2(6f, 0f) });
                    }
                    yield return null;
                    GameInput.Device now = CurrentDevice();
                    if (now != last)
                    {
                        switches++;
                        last = now;
                    }
                }
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(pad, new UnityEngine.InputSystem.LowLevel.GamepadState());
                yield return null;
            }
            finally
            {
                UnityEngine.InputSystem.InputSystem.RemoveDevice(pad);
            }
            if (switches >= 10)
            {
                Log($"    {where}: the game switched device {switches} times over 60 frames of real pad and mouse events");
            }
            else
            {
                Skip($"{where}: the game switched device only {switches} times on queued pad and mouse events, so the real-event pass proves little; the direct pass below still runs.");
            }
#endif
            // The device the game reports and the stick and mouse the mod reads, flipped every frame.
            for (int i = 0; i < 60; i++)
            {
                FlipInput(i);
                yield return null;
            }
            WheelInput.SticksForTest = null;
            WheelRing.MouseForTest = null;
            SetDevice(GameInput.Device.Keyboard);
            yield return Frames(2);
            Check(LabelUtil.DrawCount == draws, $"{where}: no labels drawn while the device flips ({LabelUtil.DrawCount - draws} draws)");
            Check(QuickSlotsPlus.RedrawCount == redraws, $"{where}: the quickbar isn't rebuilt while the device flips ({QuickSlotsPlus.RedrawCount - redraws} rebuilds)");
            // Unused assets unloaded first, as the memory test does: what is left is held on to.
            yield return Settle();
            CheckCounts(before, CountObjects(), $"{where}, after mixed input", "HUD objects", "HUD texts", "materials");
            if (wheelOpen && BytesPerCall(100, () => allocSink = new byte[256]) >= 256)
            {
                int frame = 0;
                long perCall = BytesPerCall(200, () => { FlipInput(frame++); Wheel.Update(); });
                WheelInput.SticksForTest = null;
                WheelRing.MouseForTest = null;
                SetDevice(GameInput.Device.Keyboard);
                Log($"    {where}: {perCall} bytes a frame while the device flips");
                Check(perCall <= BudgetBytesPerFrame, $"{where}: at most {BudgetBytesPerFrame} bytes a frame while the device flips ({perCall})");
            }
        }

        /*
         * Reserving with the overlay's Pin button: pinning writes allowItems.json (its comments kept) and
         * pressing Pin again unpins; the overlay and the classic bar show a pin; the item shows faint and
         * grey once its slot is empty and none is carried; picked up again, it goes back to its slot.
         */
        private IEnumerator PinnedSlots()
        {
            string path = ItemHelper.FilePath;
            string fileWas = ReadOrNull(path);
            int styleWas = Options.quickbarStyle, countWas = Options.slotCount;
            bool bindWas = Options.disableBindToEmpty;
            var removed = new List<Pickupable>();
            Dictionary<string, int> Table() => Core.AllowItems.Parse(ReadOrNull(path) ?? "{}");
            try
            {
                WriteOrDelete(path, "{\n    // kept: a note\n}\n");
                ItemHelper.Invalidate();
                if (!SetUpWheelBar(out int[] filled))
                {
                    yield break;
                }
                QuickSlots.DeselectImmediate();
                yield return Frames(2);
                int slot = filled[1];
                TechType tech = QuickSlots.binding[slot].techType;
                string name = tech.ToString();

                // Pinning in the overlay.
                if (!Check(Wheel.OpenOverlay(), "the overlay opens to pin"))
                {
                    yield break;
                }
                yield return Frames(2);
                Wheel.Overlay.PinSlot(slot);
                yield return Frames(2);
                WheelIcon icon = Wheel.Overlay.Ring.Icons[slot];
                Check(Table().TryGetValue(name, out int at) && at == slot + 1, $"Pin writes \"{name}\": {slot + 1} to allowItems.json (got {at})");
                Check((ReadOrNull(path) ?? "").Contains("// kept: a note"), "pinning keeps the file's comments");
                Check(icon.Pinned && !icon.Faint, "the overlay shows the green pin; the slot holds its item, so not faint");
                Check(Wheel.Overlay.Ring.Icons[filled[0]].Pin == WheelIcon.PinMark.None, "a slot not hovered and not pinned shows no pin");
                WheelInput.PinForTest = true; // the Pin button, on the hovered slot (the one just pinned)
                yield return Frames(2);
                Check(!Table().ContainsKey(name), "pressing Pin on the pinned slot unpins it");
                Check(icon.Pin == WheelIcon.PinMark.Hint, $"and, still hovered, it shows the grey hint (got {icon.Pin})");
                int empty = Array.FindIndex(QuickSlots.binding, b => b == null);
                if (empty >= 0)
                {
                    Wheel.Overlay.Ring.PointAt(empty);
                    yield return Frames(2);
                    Check(Wheel.Overlay.Ring.Icons[empty].Pin == WheelIcon.PinMark.None, "a hovered empty slot shows no pin");
                }
                InventoryItem pinnedItem = QuickSlots.binding[slot];
                Wheel.Overlay.PinSlot(slot);
                Wheel.Overlay.ClearSlot(slot);
                yield return Frames(2);
                Check(QuickSlots.binding[slot] == null && !Table().ContainsKey(name), "clearing a pinned slot unpins it too");
                QuickSlots.Bind(slot, pinnedItem);
                Wheel.Overlay.PinSlot(slot);
                Wheel.Overlay.Close();
                yield return Frames(2);

                // The classic bar: pins only while the PDA inventory is open; faint once empty with none carried.
                Options.quickbarStyle = (int)Core.QuickbarStyle.Classic;
                yield return Redraw();
                ReservedSlots marks = ReservedSlots.Instance;
                if (!Check(marks != null, "the classic bar has its reserved-slot marks"))
                {
                    yield break;
                }
                marks.Refresh(true);
                WheelIcon mark = marks.MarkAt(slot);
                Check(mark == null || !mark.Active, "in play the classic bar shows no pin, and the slot holds its item, so nothing faint");
                ReservedSlots.PdaForTest = true;
                ReservedSlots.HoverForTest = filled[0];
                marks.Refresh(false);
                mark = marks.MarkAt(slot);
                Check(mark != null && mark.Active && mark.Pinned && !mark.Faint, "with the PDA inventory open, the pinned slot shows the green pin");
                WheelIcon other = marks.MarkAt(filled[0]);
                Check(other != null && other.Pin == WheelIcon.PinMark.Hint, "and the hovered slot with an unpinned item shows the grey hint");
                uGUI_ItemIcon pinnedIcon = PinnedItems.IconOf(QuickSlots.binding[slot]);
                uGUI_ItemIcon otherIcon = PinnedItems.IconOf(QuickSlots.binding[filled[0]]);
                Check(pinnedIcon != null && PinnedItems.Shown(pinnedIcon), $"the PDA inventory shows the green pin on the pinned {name} too (icon {pinnedIcon != null})");
                Check(otherIcon != null && !PinnedItems.Shown(otherIcon), "and none on an item that is not pinned");
                string otherName = QuickSlots.binding[filled[0]].techType.ToString();
                WheelInput.PinForTest = true;
                yield return Frames(2);
                Check(Table().TryGetValue(otherName, out int otherAt) && otherAt == filled[0] + 1 && other.Pinned, $"Pin on the hovered bar slot pins {otherName} there");
                Check(PinnedItems.Shown(otherIcon), $"and its inventory item gets the pin at once");
                WheelInput.PinForTest = true;
                yield return Frames(2);
                Check(!Table().ContainsKey(otherName), "and Pin again unpins it");
                Check(!PinnedItems.Shown(otherIcon), "and its inventory item loses the pin");
                ReservedSlots.PdaForTest = false;
                ReservedSlots.HoverForTest = null;
                QuickSlots.Unbind(slot);
                marks.Refresh(true);
                Check(mark == null || !mark.Active, "emptied while the item is still carried: no pin, not faint");
                mark = null;
                while (Inventory.main.GetPickupCount(tech) > 0)
                {
                    Pickupable taken = Inventory.main.container.RemoveItem(tech);
                    if (taken == null)
                    {
                        break;
                    }
                    removed.Add(taken);
                }
                marks.Refresh(true);
                mark = marks.MarkAt(slot);
                Check(mark != null && mark.Active && mark.Faint && !mark.Pinned, $"none carried: the slot shows {name} faint and grey, with no pin in play");
                yield return Frames(2);
                yield return Shot("readme-", "reserved-faint-bar");
                Options.quickbarStyle = (int)Core.QuickbarStyle.ItemWheel;
                yield return Redraw();
                if (Check(Wheel.OpenOverlay(), "the overlay opens with the item gone"))
                {
                    yield return Frames(2);
                    WheelIcon gone = Wheel.Overlay.Ring.Icons[slot];
                    Check(gone.Pinned && gone.Faint, $"the overlay shows {name} faint, with its green pin");
                    Wheel.Overlay.Ring.PointAt(slot);
                    yield return Frames(3);
                    yield return Shot("readme-", "reserved-faint-overlay");
                    Wheel.Overlay.Close();
                }
                Options.quickbarStyle = (int)Core.QuickbarStyle.Classic;
                yield return Redraw();

                // Picked up again it goes back to its slot, even with new items kept off the bar.
                Options.disableBindToEmpty = true;
                foreach (Pickupable taken in removed)
                {
                    if (!Inventory.main.Pickup(taken, true))
                    {
                        Inventory.main.ForcePickup(taken);
                    }
                }
                removed.Clear();
                yield return Frames(2);
                Check(QuickSlots.binding[slot] != null && QuickSlots.binding[slot].techType == tech, $"picked up again, {name} goes back to slot {slot + 1}");
                marks = ReservedSlots.Instance;
                marks.Refresh(true);
                mark = marks.MarkAt(slot);
                Check(mark == null || !mark.Active, "and the slot isn't faint any more");
                Check(PinSprite.Get() != null, PinSprite.FromGame ? $"the pin is the game's own sprite ({PinSprite.Get().name})" : "the pin is drawn (no loaded game sprite is named pin)");
            }
            finally
            {
                ReservedSlots.PdaForTest = null;
                ReservedSlots.HoverForTest = null;
                WheelInput.PinForTest = false;
                foreach (Pickupable taken in removed)
                {
                    Inventory.main.ForcePickup(taken);
                }
                if (Wheel != null && Wheel.Overlay.IsOpen)
                {
                    Wheel.Overlay.Close();
                }
                WriteOrDelete(path, fileWas);
                ItemHelper.Invalidate();
                Options.quickbarStyle = styleWas;
                Options.slotCount = countWas;
                Options.disableBindToEmpty = bindWas;
                QuickSlotsPlus.RedrawQuickSlots();
            }
        }

        // Even frames a controller pushing its left stick forward, odd frames the mouse moving.
        private static void FlipInput(int frame)
        {
            bool padFrame = frame % 2 == 0;
            SetDevice(padFrame ? GameInput.Device.Controller : GameInput.Device.Keyboard);
            WheelInput.SticksForTest = padFrame ? (new Vector2(0f, 0.8f), Vector2.zero) : null;
            WheelRing.MouseForTest = padFrame ? null : new Vector2(40f + frame % 50, 20f);
#if BELOWZERO
            // Below Zero raises these only from its own input scan, which a set field doesn't reach.
            RaiseGameInputEvent("OnPrimaryDeviceChanged");
            RaiseGameInputEvent("OnBindingsChanged");
#endif
        }

#if BELOWZERO
        private static void RaiseGameInputEvent(string name)
        {
            (AccessTools.Field(typeof(GameInput), name)?.GetValue(null) as Action)?.Invoke();
        }
#endif

        private static GameInput.Device CurrentDevice()
        {
#if SUBNAUTICA
            return GameInput.input is GameInputSystem system ? system.lastDevice : GameInput.Device.Keyboard;
#else
            return GameInput.lastDevice;
#endif
        }

        // Garbage a frame the open wheel or overlay may make: a few small strings at most.
        private const long BudgetBytesPerFrame = 512;

        private static string ReloadFile => Path.Combine(PluginFolder, "..", "..", "QuickSlotsPlus-reload-counts.txt");

        /*
         * Run by name, twice: the first run counts what WheelMemory counts, saves it, and quits to the main
         * menu; once the save is loaded again (Run-SelfTest -Only WheelReload, then load it), the second run
         * counts again. The HUD is made anew, so its objects and the wheel's must come back the same, not
         * stacked on the old ones.
         */
        private IEnumerator WheelReload()
        {
            if (!File.Exists(ReloadFile))
            {
                yield return MemoryRound(0);
                yield return MemoryRound(1);
                yield return Settle();
                var counts = CountObjects();
                File.WriteAllLines(ReloadFile, counts.Select(p => p.Key + "=" + p.Value));
                Log("    counts: " + string.Join(", ", counts.Select(p => $"{p.Key} {p.Value}")));
                SelfTestCommands.RunAfterNextLoad("WheelReload");
                UWE.CoroutineHost.StartCoroutine(QuitToMenuSoon());
                Check(true, "counts saved");
                Log("RELOAD: quitting to the main menu in 3 s; load the save again for the second half");
                yield break;
            }
            var before = File.ReadAllLines(ReloadFile).Select(l => l.Split('=')).Where(f => f.Length == 2)
                .ToDictionary(f => f[0], f => int.Parse(f[1]));
            File.Delete(ReloadFile);
            yield return MemoryRound(0);
            yield return MemoryRound(1);
            yield return Settle();
            var after = CountObjects();
            Log("    counts: " + string.Join(", ", after.Select(p => $"{p.Key} {(before.TryGetValue(p.Key, out int b) ? b : 0)} -> {p.Value}")));
            // The world's own textures and materials differ from load to load; this mod's objects must not.
            CheckCounts(before, after, "after quitting and loading again", "HUD objects", "HUD texts", "render textures", "ItemWheel", "QuickSlotOverlay", "WheelInput blocker");
        }

        private static IEnumerator QuitToMenuSoon()
        {
            yield return new WaitForSecondsRealtime(3f); // after the report
            yield return IngameMenu.QuitToMainMenuAsync();
        }

        /*
         * The equip events of slots 7-20 need names past vanilla's six, so QuickSlots_SlotNames_Patch points
         * every read of QuickSlots.slotNames at its own array. A game update that moves those reads must
         * fail here, not show up as flickering tools in game: each method has the field redirected, and
         * its code as Harmony now runs it reads ours and never vanilla's.
         */
        private IEnumerator SlotNamesPatched()
        {
            FieldInfo vanilla = Patches.QuickSlots_SlotNames_Patch.VanillaField;
            FieldInfo ours = AccessTools.Field(typeof(Patches.QuickSlots_SlotNames_Patch), nameof(Patches.QuickSlots_SlotNames_Patch.SlotNames));
            if (!Check(vanilla != null, "QuickSlots.slotNames still exists"))
            {
                yield break;
            }
            Check(Patches.QuickSlots_SlotNames_Patch.SlotNames.Length == 20, "our slot names cover 20 slots");
            var vanillaNames = (string[])vanilla.GetValue(null);
            for (int i = 0; i < vanillaNames.Length; i++)
            {
                Check(Patches.QuickSlots_SlotNames_Patch.SlotNames[i] == vanillaNames[i], $"slot {i + 1} keeps vanilla's name {vanillaNames[i]}");
            }
            foreach (string name in Patches.QuickSlots_SlotNames_Patch.Methods)
            {
                MethodBase method = AccessTools.Method(typeof(QuickSlots), name);
                Patches.QuickSlots_SlotNames_Patch.Redirected.TryGetValue(name, out int count);
                List<CodeInstruction> code = PatchProcessor.GetCurrentInstructions(method);
                int readsOurs = code.Count(c => c.LoadsField(ours)), readsVanilla = code.Count(c => c.LoadsField(vanilla));
                Check(count > 0 && readsOurs == count && readsVanilla == 0,
                    $"QuickSlots.{name} reads our slot names {readsOurs} times, vanilla's {readsVanilla} (redirected {count})");
            }
            // And in use: select and deselect slot 20 with a tool on it, which threw before.
            Options.slotCount = 20;
            yield return Redraw();
            InventoryItem tool = Inventory.main.container.FirstOrDefault(item => item?.item != null && QuickSlots.GetSlotByItem(item) < 0
                && Inventory.main.GetCanBindItem(item));
            if (tool == null)
            {
                Skip("No bindable item off the bar to put on slot 20.");
                yield break;
            }
            QuickSlots.Bind(19, tool);
            int errors = unityErrors.Count;
            QuickSlots.Select(19);
            yield return Frames(3);
            QuickSlots.Deselect();
            yield return Frames(3);
            Check(unityErrors.Count == errors, $"selecting and putting away slot 20 logs no exception ({string.Join("; ", unityErrors.Skip(errors))})");
            QuickSlots.Unbind(19);
        }

        private IEnumerator WheelPerformance()
        {
            Options.slotCount = 20;
            Options.quickbarStyle = (int)Core.QuickbarStyle.ItemWheel;
            yield return Redraw();
            if (Wheel == null)
            {
                Fail("no ItemWheel");
                yield break;
            }
            Time("ItemWheel.Update, 20 slots", 2000, BudgetWheelUpdateMs, Wheel.Update);
            if (!SetUpWheelBar(out _))
            {
                yield break;
            }
            yield return Frames(2);
            // Held open for the whole timing, or Update closes it on the first call and times the closed path.
            Wheel.HoldForTest = true;
            if (Check(Wheel.OpenWheel(), "the wheel opens for its timing"))
            {
                Time("ItemWheel.Update, wheel open", 2000, BudgetWheelUpdateMs * 2, Wheel.Update);
                Check(Wheel.WheelOpen, "and stays open through it");
            }
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
        }
    }
}
#endif
