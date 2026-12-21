#if SELFTEST && SUBNAUTICA
using System.Collections;
using System.Linq;
using QuickSlotsPlus.Patches;
using UnityEngine;
using Object = UnityEngine.Object;

namespace QuickSlotsPlus.SelfTest
{
    public partial class SelfTestRunner
    {
        /*
         * Subnautica's real opening, from a new game (tools\Run-SelfTest.ps1 -NewGame starts one and lets the cutscene
         * play): the lifepod is on fire, and the extinguisher knocked off its wall during the cutscene lies on the floor.
         * The player looks down at it and picks it up with a left click, as a player does; it must go on the bar and into
         * the hand whatever QuickSlots+ is set to, or the fire can't be put out. The first pickup is the real one, with the
         * hardest settings (the option on and every slot pinned to items a new game hasn't got); then it is dropped and
         * picked up again for each other setting and both styles, and last it sprays. The intro can't be saved, so the run
         * never saves.
         */
        // Diagnostics: what the game's bar sees when its OnBind throws.
        private static System.Exception OnBindFinalizer(System.Exception __exception, uGUI_QuickSlots __instance, int slotID, TechType techType, bool state)
        {
            if (__exception != null)
            {
                uGUI_ItemIcon[] icons = __instance.icons;
                Log($"      OnBind threw: slot {slotID}, {techType}, state {state}; bar {__instance.name} (id {__instance.GetInstanceID()}, active {__instance.isActiveAndEnabled}), "
                    + $"target ours {ReferenceEquals(__instance.target, Inventory.main.quickSlots)}, icons {icons?.Length ?? -1}, icon null {(icons != null && slotID < icons.Length ? (icons[slotID] == null).ToString() : "out of range")}, "
                    + $"HUD bar id {Hud?.GetInstanceID()}, binding {Inventory.main.quickSlots.binding.Length}; {__exception.GetType().Name}");
            }
            return __exception;
        }

        private IEnumerator IntroExtinguisher()
        {
            var harmony = new HarmonyLib.Harmony("qsp.selftest.intro");
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(uGUI_QuickSlots), "OnBind"), finalizer: new HarmonyLib.HarmonyMethod(typeof(SelfTestRunner), nameof(OnBindFinalizer)));
            try
            {
                yield return IntroExtinguisherCases();
            }
            finally
            {
                harmony.UnpatchSelf();
            }
        }

        private IEnumerator IntroExtinguisherCases()
        {
            if (!IntroLifepodDirector.IsActive)
            {
                Skip("Not in the intro: run tools\\Run-SelfTest.ps1 -NewGame, which starts a new game for this test.");
                yield break;
            }
            string path = ItemHelper.FilePath;
            string fileWas = ReadOrNull(path);
            int styleWas = Options.quickbarStyle, countWas = Options.slotCount;
            bool bindWas = Options.disableBindToEmpty;
            string allPinned = "{\n" + string.Join(",\n", new[] { "Knife", "Scanner", "Flashlight", "Builder", "Seaglide" }.Select((t, i) => $"    \"{t}\": {i + 1}")) + "\n}\n";
            var cases = new (string what, bool keepOff, bool pinAll)[]
            {
                ("Do Not Add New Items to Empty Slots on and every slot pinned to other items", true, true),
                ("defaults", false, false),
                ("Do Not Add New Items to Empty Slots on", true, false),
                ("every slot pinned to other items", false, true),
            };
            try
            {
                bool first = true;
                foreach (Core.QuickbarStyle style in new[] { Core.QuickbarStyle.Classic, Core.QuickbarStyle.ItemWheel })
                {
                    foreach (var (what, keepOff, pinAll) in cases)
                    {
                        string name = $"{(first ? "the real pickup, " : "")}{style}, {what}";
                        Options.quickbarStyle = (int)style;
                        Options.slotCount = 5;
                        Options.disableBindToEmpty = keepOff;
                        WriteOrDelete(path, pinAll ? allPinned : "{}");
                        ItemHelper.Invalidate();
                        yield return Redraw();
                        var ok = new bool[1];
                        if (first)
                        {
                            yield return PickUpExtinguisher(name, ok);
                        }
                        else
                        {
                            yield return GiveExtinguisherAgain(name, ok);
                        }
                        first = false;
                        if (!ok[0])
                        {
                            yield break;
                        }
                    }
                }
                // Last, with the defaults: given again and held, it sprays.
                Options.quickbarStyle = styleWas;
                Options.disableBindToEmpty = false;
                WriteOrDelete(path, "{}");
                ItemHelper.Invalidate();
                yield return Redraw();
                var held = new bool[1];
                yield return GiveExtinguisherAgain("with the defaults again", held);
                if (held[0] && Inventory.main.GetHeldTool() is FireExtinguisher extinguisher)
                {
                    yield return new WaitForSecondsRealtime(1.5f); // the draw animation
                    // It sprays while the right mouse button is held (the intro spends no fuel, so its own flag is watched).
                    int spraying = 0, frames = 0;
                    FakeButtons.Down(GameInput.Button.RightHand);
                    for (float t = 0f; t < 1.5f; t += UnityEngine.Time.unscaledDeltaTime, frames++)
                    {
                        yield return null;
                        if (extinguisher.usedThisFrame) spraying++;
                    }
                    FakeButtons.Up(GameInput.Button.RightHand);
                    yield return Frames(3);
                    Check(spraying > frames / 2, $"holding the right mouse button sprays it ({spraying} of {frames} frames)");
                }
            }
            finally
            {
                FakeButtons.Clear();
                WriteOrDelete(path, fileWas);
                ItemHelper.Invalidate();
                Options.quickbarStyle = styleWas;
                Options.slotCount = countWas;
                Options.disableBindToEmpty = bindWas;
                QuickSlotsPlus.RedrawQuickSlots();
            }
        }

        /*
         * The game won't drop items inside the lifepod and the floor's extinguisher is single use, so for the other
         * settings the one carried is taken away and given again the way the floor's prop gives it when clicked
         * (CraftData.AddToInventory), still in the intro.
         */
        private IEnumerator GiveExtinguisherAgain(string name, bool[] ok)
        {
            QuickSlots.DeselectImmediate();
            yield return Frames(3);
            Pickupable carried;
            while ((carried = Inventory.main.container.RemoveItem(TechType.FireExtinguisher)) != null)
            {
                Object.Destroy(carried.gameObject);
            }
            yield return Frames(3);
            CraftData.AddToInventory(TechType.FireExtinguisher);
            yield return CheckExtinguisherTaken(name, "given as the lifepod's prop gives it, it is in the inventory", ok);
        }

        // The extinguisher on the floor: the camera turned to it, and a left click, the way a player picks it up.
        private IEnumerator PickUpExtinguisher(string name, bool[] ok)
        {
            // The first time it is the cutscene's prop on the floor (it gives the item when clicked, then goes; a loaded
            // save never has it), later the item dropped for the next setting.
            GameObject lying = null;
            for (float waited = 0f; waited < 15f && lying == null; waited += 0.5f)
            {
                IntroFireExtinguisherHandTarget prop = Object.FindObjectOfType<IntroFireExtinguisherHandTarget>();
                lying = prop != null ? prop.gameObject : Object.FindObjectsOfType<Pickupable>()
                    .Where(p => p.GetTechType() == TechType.FireExtinguisher && p.isPickupable && !p.attached && p.inventoryItem == null)
                    .OrderBy(p => (p.transform.position - Player.main.transform.position).sqrMagnitude)
                    .Select(p => p.gameObject)
                    .FirstOrDefault();
                if (lying == null)
                {
                    yield return new WaitForSecondsRealtime(0.5f);
                }
            }
            if (!Check(lying != null, $"{name}: the fire extinguisher lies in the lifepod"))
            {
                Log($"      the hand points at {GUIHand_Target()?.name ?? "nothing"}; intro {IntroLifepodDirector.IsActive}, cinematic {Player.main.cinematicModeActive}");
                yield break;
            }
            Transform camera = MainCameraControl.main.transform;
            Collider collider = lying.GetComponentInChildren<Collider>();
            Vector3 aim = collider != null ? collider.bounds.center : lying.transform.position;
            float distance = Vector3.Distance(camera.position, aim);
            // Reach is 2 m (GUIHand): a step towards it if it rolled further.
            if (distance > 1.8f)
            {
                Vector3 flat = aim - Player.main.transform.position;
                flat.y = 0f;
                Player.main.transform.position += flat.normalized * Mathf.Min(flat.magnitude - 0.6f, distance - 1.4f);
                yield return Frames(3);
            }
            for (int attempt = 0; attempt < 30 && !PointsAt(lying); attempt++)
            {
                Vector3 to = aim - camera.position;
                Vector3 flat = new Vector3(to.x, 0f, to.z);
                Player.main.transform.rotation = Quaternion.LookRotation(flat.sqrMagnitude > 0.0001f ? flat : Player.main.transform.forward, Vector3.up);
                MainCameraControl.main.rotationX = 0f;
                MainCameraControl.main.rotationY = Mathf.Asin(Mathf.Clamp(to.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
                yield return Frames(2);
            }
            GameObject target = GUIHand_Target();
            Log($"      {name}: extinguisher {Vector3.Distance(camera.position, aim):0.00} m away, looking {MainCameraControl.main.rotationY:0} degrees down/up, hand target {(target != null ? target.name : "none")}");
            Log($"      {name}: it is {lying.name}");
            if (!Check(PointsAt(lying), $"{name}: looking at the extinguisher, the hand points at it"))
            {
                yield break;
            }
            yield return Tap(GameInput.Button.LeftHand);
            yield return CheckExtinguisherTaken(name, "a left click picks it up", ok);
        }

        private IEnumerator CheckExtinguisherTaken(string name, string how, bool[] ok)
        {
            InventoryItem item = null;
            for (float waited = 0f; waited < 5f && (item == null || Inventory.main.GetHeld() == null); waited += 0.1f)
            {
                yield return new WaitForSecondsRealtime(0.1f);
                item = Inventory.main.container.GetItems(TechType.FireExtinguisher)?.FirstOrDefault();
            }
            int slot = item != null ? QuickSlots.GetSlotByItem(item) : -1;
            Check(item != null, $"{name}: {how}");
            Check(slot >= 0, $"{name}: it goes on the bar (slot {slot + 1})");
            ok[0] = Check(Inventory.main.GetHeld()?.GetTechType() == TechType.FireExtinguisher,
                $"{name}: and into the hand, to put the fire out (holding {Inventory.main.GetHeld()?.GetTechType().ToString() ?? "nothing"})");
        }

        private static bool PointsAt(GameObject thing)
        {
            GameObject target = GUIHand_Target();
            return target != null && (target == thing || target.transform.IsChildOf(thing.transform) || thing.transform.IsChildOf(target.transform));
        }

        private static GameObject GUIHand_Target()
        {
            GUIHand hand = Player.main.guiHand;
            return hand != null ? hand.activeTarget : null;
        }
    }
}
#endif
