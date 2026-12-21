#if SELFTEST
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using QuickSlotsPlus.Patches;
using QuickSlotsPlus.Utility;
using UnityEngine;
using Object = UnityEngine.Object;

namespace QuickSlotsPlus.SelfTest
{
    /*
     * Every usable vehicle module and every Prawn arm still works with QuickSlots+ in the vehicle.
     *
     * In each vehicle (Subnautica: Seamoth and Prawn Suit; Below Zero: Prawn Suit and Seatruck) each module whose
     * slot type does something when used (selectable, chargeable, toggled, instant) is fitted in turn to the first
     * module slot. Its slot key, and for selectable ones the left mouse button, are pressed through GameInput
     * (FakeButtons), so the game's bar reads them in its own HandleInput with QuickSlots+'s patches in place. The
     * module must then be used: the game's OnUpgradeModuleUse is called with it, or the module is toggled on and off.
     * Each Prawn arm is fitted to the left and then the right side, and the matching mouse button, held a moment, must
     * reach that arm (pressed, held and let go). Torpedo modules and arms are loaded and must fire one. Every vehicle is
     * spawned from the same open-water spot, since the Prawn leaves the player on the sea floor. Subnautica's Cyclops
     * (the save's own, or a spawned one) is piloted with its sonar, shield, decoy and fire suppression upgrades fitted,
     * and each one's helm button is clicked (the click goes to the button: piloting aims with the camera). Run with the
     * classic bar and with the item wheel style.
     */
    public partial class SelfTestRunner
    {
        private static readonly List<TechType> ModuleUses = new();
        private static readonly List<object> ArmUses = new(), ArmHolds = new(), ArmLets = new();
        private static Vector3 spawnSpot;

        // Items the game still defines but no fabricator makes, and that do nothing when fitted.
        private static readonly TechType[] CutContent = { TechType.LootSensorMetal, TechType.LootSensorLithium, TechType.LootSensorFragment };

        private static void CountModuleUse(object[] __args) => ModuleUses.Add((TechType)__args[0]);
        private static void CountArmUse(object __instance) => ArmUses.Add(__instance);
        private static void CountArmHold(object __instance) => ArmHolds.Add(__instance);
        private static void CountArmLet(object __instance) => ArmLets.Add(__instance);

        private static readonly QuickSlotType[] UsableSlotTypes =
        {
            QuickSlotType.Selectable, QuickSlotType.SelectableChargeable, QuickSlotType.Toggleable, QuickSlotType.Instant, QuickSlotType.Chargeable,
        };

        // The game's own TechTypes only (its enum's fields: not other mods' added values), that fit a slot of this type.
        private static List<TechType> TechTypesFor(EquipmentType slotType, bool usableOnly) => typeof(TechType)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (TechType)f.GetValue(null))
            .Where(t => t != TechType.None && Equipment.IsCompatible(TechData.GetEquipmentType(t), slotType)
                        && (!usableOnly || UsableSlotTypes.Contains(TechData.GetSlotType(t)))
                        && Array.IndexOf(CutContent, t) < 0)
            .Distinct()
            .ToList();

        private IEnumerator VehicleModules()
        {
            AllowMore(240);
            var harmony = new Harmony("qsp.selftest.vehicles");
            var count = new HarmonyMethod(typeof(SelfTestRunner), nameof(CountModuleUse));
            foreach (Type type in new[] { typeof(Vehicle), AccessTools.TypeByName("SeaMoth"), AccessTools.TypeByName("SeaTruckUpgrades") })
            {
                MethodInfo use = type == null ? null : AccessTools.DeclaredMethod(type, "OnUpgradeModuleUse");
                if (use != null)
                {
                    harmony.Patch(use, prefix: count);
                }
            }
            var countArm = new HarmonyMethod(typeof(SelfTestRunner), nameof(CountArmUse));
            foreach (Type arm in typeof(IExosuitArm).Assembly.GetTypes().Where(t => typeof(IExosuitArm).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract))
            {
                foreach (var (method, counter) in new[] { ("OnUseDown", countArm), ("OnUseHeld", new HarmonyMethod(typeof(SelfTestRunner), nameof(CountArmHold))),
                                                          ("OnUseUp", new HarmonyMethod(typeof(SelfTestRunner), nameof(CountArmLet))) })
                {
                    MethodInfo target = AccessTools.Method(arm, "IExosuitArm." + method);
                    if (target != null)
                    {
                        harmony.Patch(target, prefix: counter);
                    }
                }
            }
            int styleBefore = Options.quickbarStyle;
            try
            {
                yield return ToOpenWater();
                spawnSpot = ClearWater(Player.main.transform.position, 8f, null);
                Log($"    vehicles spawn at {spawnSpot} (the player was at {Player.main.transform.position})");
                foreach (Core.QuickbarStyle style in new[] { Core.QuickbarStyle.Classic, Core.QuickbarStyle.ItemWheel })
                {
                    Options.quickbarStyle = (int)style;
                    QuickSlotsPlus.RedrawQuickSlots();
                    yield return Frames(3);
#if SUBNAUTICA
                    yield return VehicleModulesIn("seamoth", style);
#endif
                    yield return VehicleModulesIn("exosuit", style);
#if BELOWZERO
                    yield return SeaTruckModules(style);
#else
                    yield return CyclopsUpgrades(style);
#endif
                }
            }
            finally
            {
                Player player = Player.main;
                Check(player.GetMode() == Player.Mode.Normal && !player.cinematicModeActive && !QuickSlots.ignoreHotkeyInput,
                    $"afterwards the player is on foot again (mode {player.GetMode()}, cinematic {player.cinematicModeActive}, hotkeys held back {QuickSlots.ignoreHotkeyInput})");
                FakeButtons.Clear();
                harmony.UnpatchSelf();
                Options.quickbarStyle = styleBefore;
                QuickSlotsPlus.RedrawQuickSlots();
            }
        }

        private IEnumerator Tap(GameInput.Button button)
        {
            FakeButtons.Down(button);
            yield return Frames(3);
            FakeButtons.Up(button);
            yield return Frames(3);
        }

        private IEnumerator Hold(GameInput.Button button, float seconds)
        {
            FakeButtons.Down(button);
            yield return new WaitForSecondsRealtime(seconds);
            FakeButtons.Up(button);
            yield return Frames(3);
        }

        // A new item of this type in the inventory (the game's "item" command), or null.
        private IEnumerator GiveItem(TechType techType, InventoryItem[] result)
        {
            var before = new HashSet<InventoryItem>(Inventory.main.container.GetItems(techType) ?? new List<InventoryItem>());
            DevConsole.SendConsoleCommand("item " + techType.ToString().ToLowerInvariant());
            result[0] = null;
            for (float waited = 0f; waited < 5f && result[0] == null; waited += 0.25f)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                result[0] = Inventory.main.container.GetItems(techType)?.FirstOrDefault(i => !before.Contains(i));
            }
            if (result[0] != null)
            {
                Inventory.main.container.RemoveItem(result[0].item, true);
            }
        }

        private IEnumerator SpawnAndEnter(string kind, Vehicle[] result)
        {
            Player.main.SetPosition(spawnSpot);
            yield return new WaitForSecondsRealtime(1f);
            var before = new HashSet<Vehicle>(Object.FindObjectsOfType<Vehicle>());
            DevConsole.SendConsoleCommand("spawn " + kind);
            Vehicle vehicle = null;
            for (float waited = 0f; waited < 10f && vehicle == null; waited += 0.25f)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                vehicle = Object.FindObjectsOfType<Vehicle>().FirstOrDefault(v => !before.Contains(v));
            }
            result[0] = vehicle;
            if (vehicle == null)
            {
                yield break;
            }
            // The console puts it in front of the camera, which can be the sea floor or a Seatruck: move it to clear water.
            Place(vehicle.gameObject, ClearWater(spawnSpot, 8f, vehicle.gameObject));
            yield return new WaitForSecondsRealtime(1f);
            vehicle.OnHandClick(Player.main.guiHand);
            for (float waited = 0f; waited < 6f && Player.main.GetVehicle() != vehicle; waited += 0.25f)
            {
                yield return new WaitForSecondsRealtime(0.25f);
            }
            yield return new WaitForSecondsRealtime(1.5f);
        }

        /*
         * A point under water near `near` with nothing solid within `radius` (terrain, bases, the save's Seatruck or
         * Cyclops), searched on rings around it and upwards; `near` itself if none is found. The player and `ignore`
         * (the vehicle being placed) don't count.
         */
        private static Vector3 ClearWater(Vector3 near, float radius, GameObject ignore)
        {
            const float surface = 0f;
            float top = surface - radius - 2f;
            for (int ring = 0; ring <= 6; ring++)
            {
                int steps = ring == 0 ? 1 : 8;
                for (int step = 0; step < steps; step++)
                {
                    float angle = step * Mathf.PI * 2f / steps;
                    Vector3 flat = near + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * ring * radius * 1.5f;
                    for (float rise = 0f; rise <= 40f; rise += radius)
                    {
                        Vector3 at = flat + Vector3.up * rise;
                        if (at.y > top)
                        {
                            break;
                        }
                        if (Clear(at, radius, ignore))
                        {
                            return at;
                        }
                    }
                }
            }
            Log($"    no clear water within reach of {near}; using it as it is");
            return near;
        }

        private static bool Clear(Vector3 at, float radius, GameObject ignore)
        {
            foreach (Collider hit in Physics.OverlapSphere(at, radius, ~0, QueryTriggerInteraction.Ignore))
            {
                if (Solid(hit, ignore))
                {
                    return false;
                }
            }
            // Not just above the floor either: the vehicle settles a little after it is placed.
            foreach (RaycastHit hit in Physics.RaycastAll(at, Vector3.down, radius + 4f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (Solid(hit.collider, ignore))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool Solid(Collider hit, GameObject ignore) =>
            !(ignore != null && hit.transform.IsChildOf(ignore.transform)) && !hit.transform.IsChildOf(Player.main.transform);

        // Placed upright, facing the heading with the most open water ahead (a Prawn's arms reach forward).
        private static void Place(GameObject thing, Vector3 at)
        {
            float bestYaw = thing.transform.eulerAngles.y, bestClear = -1f;
            for (int i = 0; i < 16; i++)
            {
                float yaw = i * 22.5f;
                Vector3 ahead = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                float clear = 60f;
                foreach (RaycastHit hit in Physics.RaycastAll(at, ahead, 60f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (Solid(hit.collider, thing) && hit.distance < clear)
                    {
                        clear = hit.distance;
                    }
                }
                if (clear > bestClear)
                {
                    bestClear = clear;
                    bestYaw = yaw;
                }
            }
            thing.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, bestYaw, 0f));
            if (thing.GetComponent<Rigidbody>() is Rigidbody body)
            {
                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            Player.main.SetPosition(at + Vector3.up * 3f);
        }

        private IEnumerator LeaveVehicle(Vehicle vehicle)
        {
            if (Player.main.GetVehicle() == vehicle)
            {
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

        private IEnumerator VehicleModulesIn(string kind, Core.QuickbarStyle style)
        {
            // Something in hand on the way in, to find it again on the way out.
            int heldSlot = Array.FindIndex(QuickSlots.binding, b => b != null && b.item.GetComponent<PlayerTool>() != null);
            if (heldSlot >= 0)
            {
                QuickSlots.SelectImmediate(heldSlot);
                yield return Frames(5);
            }
            InventoryItem heldBefore = QuickSlots.heldItem;
            InventoryItem[] barBefore = (InventoryItem[])QuickSlots.binding.Clone();
            var spawned = new Vehicle[1];
            yield return SpawnAndEnter(kind, spawned);
            Vehicle vehicle = spawned[0];
            string name = $"{style}, {kind}";
            if (!Check(vehicle != null && Player.main.GetVehicle() == vehicle, $"{name}: spawned and the player is in it"))
            {
                if (vehicle != null) yield return LeaveVehicle(vehicle);
                yield break;
            }
            Check(ReferenceEquals(Hud?.target, vehicle), $"{name}: the bar is the vehicle's");
            string[] slots = vehicle.slotIDs;
            int[] moduleSlots = Enumerable.Range(0, slots.Length).Where(i => Equipment.GetSlotType(slots[i]) != EquipmentType.ExosuitArm).ToArray();
            var modules = TechTypesFor(Equipment.GetSlotType(slots[moduleSlots[0]]), true);
            Log($"    {name}: {modules.Count} usable modules for its {moduleSlots.Length} upgrade slots: {string.Join(", ", modules)}");
            foreach (var batch in Batches(moduleSlots, modules))
            {
                // Every upgrade slot filled at once from outside, then each one's key, from one climb-in.
                var items = new List<(string, InventoryItem)>();
                var used = new List<(int slot, TechType module)>();
                foreach (var (slot, module) in batch)
                {
                    var item = new InventoryItem[1];
                    yield return GiveItem(module, item);
                    if (Check(item[0] != null, $"{name}, {module}: the item is made"))
                    {
                        items.Add((slots[slot], item[0]));
                        used.Add((slot, module));
                    }
                }
                var fitted = new bool[1];
                yield return Refit(vehicle, items.ToArray(), fitted);
                Check(fitted[0] && Player.main.GetVehicle() == vehicle, $"{name}: {string.Join(", ", used.Select(u => $"{u.module} in slot {u.slot + 1}"))} fitted from outside, and back in");
                foreach (var (slot, module) in used)
                {
                    Check(IconShows(slot, module), $"{name}, {module}: its bar shows the module in slot {slot + 1}");
                    ResetSlot(vehicle.quickSlotTimeUsed, vehicle.quickSlotCooldown, vehicle.quickSlotCharge, slot);
                    ItemsContainer ammo = vehicle.GetStorageInSlot(slot, module);
                    if (ammo != null)
                    {
                        yield return LoadTorpedoes(name, module, ammo);
                    }
                    int at = slot;
                    yield return UseModule(name, module, slot, () => vehicle.activeSlot, () => vehicle.quickSlotToggled[at], ammo);
                }
            }
            yield return Refit(vehicle, moduleSlots.Select(i => (slots[i], (InventoryItem)null)).ToArray(), new bool[1]);
            yield return VehicleLabels(name, vehicle is Exosuit);
            if (vehicle is Exosuit exosuit)
            {
                yield return PrawnArms(name, exosuit);
            }
            yield return LeaveVehicle(vehicle);
            yield return Frames(10);
            Check(barBefore.SequenceEqual(QuickSlots.binding), $"{name}: after getting out, the quickbar holds what it did before");
            // Both games put the tool away on the way in (Player.EnterLockedMode) and leave it away on the way out;
            // its slot brings the same one back.
            if (heldBefore != null)
            {
                QuickSlots.SelectImmediate(heldSlot);
                yield return Frames(5);
                Check(QuickSlots.heldItem == heldBefore, $"{name}: and its slot brings back the item that was in hand ({heldBefore.item.GetTechType()} before, {QuickSlots.heldItem?.item.GetTechType().ToString() ?? "nothing"} now)");
                QuickSlots.DeselectImmediate();
            }
        }

        /*
         * Show labels while piloting: off, no labels on the vehicle's bar; on, one per slot showing its key (the Prawn
         * Suit's arms as the mouse buttons). The Cyclops has no bar of its own: none of the player's labels show at its helm.
         */
        private IEnumerator VehicleLabels(string name, bool exosuit = false, bool noBar = false)
        {
            bool showWas = Options.showLabels, pilotingWas = Options.showLabelsWhilePiloting;
            try
            {
                Options.showLabels = true;
                Options.showLabelsWhilePiloting = false;
                QuickSlotsPlus.RedrawQuickSlots();
                yield return Frames(3);
                Check(ShownLabels() == 0, $"{name}: Show labels while piloting off: no labels on its bar (got {ShownLabels()})");
                Options.showLabelsWhilePiloting = true;
                QuickSlotsPlus.RedrawQuickSlots();
                yield return Frames(3);
                if (noBar)
                {
                    Check(ShownLabels() == 0, $"{name}: on: no quickbar labels show at the helm (got {ShownLabels()})");
                    yield break;
                }
                var labels = Labels();
                int slots = Hud?.icons?.Length ?? 0;
                Check(slots > 0 && labels.Count == slots, $"{name}: on: a label on each of its {slots} slots (got {labels.Count})");
                var expected = Enumerable.Range(0, labels.Count)
                    .Select(i => LabelUtil.GetSlotKeyText(exosuit ? Core.LabelText.ExosuitLabelIndex(i) : i)).ToList();
                var wrong = Enumerable.Range(0, labels.Count).Where(i => labels[i].text != expected[i]).Select(i => $"{i + 1}: \"{labels[i].text}\" not \"{expected[i]}\"").ToList();
                Check(labels.Count > 0 && wrong.Count == 0, $"{name}: each label shows its slot's key" + (wrong.Count > 0 ? ": " + string.Join(", ", wrong) : ""));
                if (exosuit && labels.Count >= 2)
                {
                    Check(expected[0] != LabelUtil.GetSlotKeyText(0), $"{name}: the arms' labels are the mouse buttons (\"{labels[0].text}\", \"{labels[1].text}\")");
                }
            }
            finally
            {
                Options.showLabels = showWas;
                Options.showLabelsWhilePiloting = pilotingWas;
                QuickSlotsPlus.RedrawQuickSlots();
            }
        }

        // Labels drawn and on screen: the bar's own canvas group hides them in the PDA or when the bar is hidden.
        private static int ShownLabels()
        {
            var hud = Hud;
            if (hud == null || !hud.isActiveAndEnabled)
            {
                return 0;
            }
            var group = hud.GetComponent<CanvasGroup>();
            return group != null && group.alpha == 0f ? 0 : Labels().Count(l => l.isActiveAndEnabled);
        }

        /*
         * The modules spread over every upgrade slot, a batch per climb-in: each slot gets one in every batch (the
         * list repeated when it is shorter than the slots), and every module comes up at least once.
         */
        private static IEnumerable<List<(int slot, TechType module)>> Batches(int[] slots, List<TechType> modules)
        {
            if (modules.Count == 0)
            {
                yield break;
            }
            int batches = (modules.Count + slots.Length - 1) / slots.Length;
            for (int b = 0; b < batches; b++)
            {
                var batch = new List<(int, TechType)>();
                for (int i = 0; i < slots.Length; i++)
                {
                    batch.Add((slots[i], modules[(b * slots.Length + i) % modules.Count]));
                }
                yield return batch;
            }
        }

        /*
         * Fits an item (or none) to a vehicle's slot as a player does: from outside, then gets back in. Changed while
         * piloting, the game's bar keeps the old icons, since a vehicle never tells it about a new module.
         */
        private IEnumerator Refit(Vehicle vehicle, string slotId, InventoryItem item, bool[] fitted) =>
            Refit(vehicle, new[] { (slotId, item) }, fitted);

        // Several slots at once, so one climb-in serves them all.
        private IEnumerator Refit(Vehicle vehicle, (string slotId, InventoryItem item)[] fits, bool[] fitted)
        {
            if (Player.main.GetVehicle() == vehicle)
            {
                Player.main.TryEject();
                for (float waited = 0f; waited < 6f && Player.main.GetMode() != Player.Mode.Normal; waited += 0.25f)
                {
                    yield return new WaitForSecondsRealtime(0.25f);
                }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            fitted[0] = true;
            foreach (var (slotId, item) in fits)
            {
                InventoryItem old = vehicle.modules.RemoveItem(slotId, true, false);
                if (old != null) Object.Destroy(old.item.gameObject);
                fitted[0] &= item != null && vehicle.modules.AddItem(slotId, item, true);
            }
            if (vehicle is Exosuit exosuit)
            {
                exosuit.MarkArmsDirty();
            }
            yield return Frames(3);
            Player.main.SetPosition(vehicle.transform.position + Vector3.up * 3f);
            vehicle.OnHandClick(Player.main.guiHand);
            // The Prawn takes no arm input until its climb-in animation is over (playerFullyEntered).
            for (float waited = 0f; waited < 8f && (Player.main.GetVehicle() != vehicle || vehicle is Exosuit { playerFullyEntered: false }); waited += 0.25f)
            {
                yield return new WaitForSecondsRealtime(0.25f);
            }
            yield return new WaitForSecondsRealtime(0.5f);
        }

        // Whether the game's bar draws this item's icon in the slot.
        private bool IconShows(int slot, TechType techType)
        {
            uGUI_ItemIcon[] icons = Hud != null ? Hud.icons : null;
            return icons != null && slot >= 0 && slot < icons.Length && icons[slot] != null && icons[slot].foreground != null
                && icons[slot].foreground.sprite == SpriteManager.Get(techType);
        }

        private static void ResetSlot(float[] timeUsed, float[] cooldown, float[] charge, int slot)
        {
            timeUsed[slot] = 0f;
            cooldown[slot] = 0f;
            charge[slot] = 0f;
        }

        // Presses a module's key (and the left mouse button for a selectable one) and checks the game used it.
        private IEnumerator UseModule(string name, TechType module, int slot, Func<int> activeSlot, Func<bool> toggled, ItemsContainer ammo = null)
        {
            int loaded = ammo?.count ?? 0;
            QuickSlotType type = TechData.GetSlotType(module);
            GameInput.Button key = GameInput.Button.Slot1 + slot;
            string what = $"{name}, {module} ({type}) in slot {slot + 1}";
            if (slot >= 5)
            {
                Skip($"{what}: the game has slot keys for slots 1-5 only");
                yield break;
            }
            int uses = ModuleUses.Count(t => t == module);
            switch (type)
            {
                case QuickSlotType.Selectable:
                case QuickSlotType.SelectableChargeable:
                    yield return Tap(key);
                    Check(activeSlot() == slot, $"{what}: its key selects it (active slot {activeSlot() + 1})");
                    if (type == QuickSlotType.Selectable)
                    {
                        yield return Tap(GameInput.Button.LeftHand);
                    }
                    else
                    {
                        yield return Hold(GameInput.Button.LeftHand, 3f);
                    }
                    Check(ModuleUses.Count(t => t == module) > uses, $"{what}: the left mouse button uses it");
                    if (ammo != null)
                    {
                        Check(ammo.count < loaded, $"{what}: and fires a torpedo ({loaded} loaded, {ammo.count} left)");
                        yield return new WaitForSecondsRealtime(2f); // the torpedo is made asynchronously: not under a vehicle being removed
                    }
                    if (activeSlot() == slot)
                    {
                        yield return Tap(key); // deselect
                    }
                    break;
                case QuickSlotType.Toggleable:
                    if (toggled == null)
                    {
                        Skip($"{what}: this vehicle has no toggled modules");
                        break;
                    }
                    yield return Tap(key);
                    bool on = toggled();
                    yield return Tap(key);
                    Check(on && !toggled(), $"{what}: its key turns it on and off again (on {on}, then {toggled()})");
                    break;
                case QuickSlotType.Instant:
                    yield return Tap(key);
                    Check(ModuleUses.Count(t => t == module) > uses, $"{what}: its key uses it");
                    break;
                case QuickSlotType.Chargeable:
                    yield return Hold(key, 3f);
                    Check(ModuleUses.Count(t => t == module) > uses, $"{what}: holding its key charges it and letting go uses it");
                    break;
            }
        }

        private IEnumerator PrawnArms(string name, Exosuit exosuit)
        {
            var arms = TechTypesFor(EquipmentType.ExosuitArm, false);
            Log($"    {name}: {arms.Count} arms: {string.Join(", ", arms)}");
            var item = new InventoryItem[1];
            var second = new InventoryItem[1];
            foreach (TechType arm in arms)
            {
                // The same arm on both sides, fitted from outside in one go; then each mouse button.
                yield return GiveItem(arm, item);
                yield return GiveItem(arm, second);
                if (!Check(item[0] != null && second[0] != null, $"{name}, {arm}: two of it are made"))
                {
                    continue;
                }
                yield return Refit(exosuit, new[] { ("ExosuitArmLeft", item[0]), ("ExosuitArmRight", second[0]) }, new bool[1]);
                foreach (bool left in new[] { true, false })
                {
                    string side = left ? "ExosuitArmLeft" : "ExosuitArmRight";
                    TechType fitted = left ? exosuit.leftArmType : exosuit.rightArmType;
                    if (!Check(fitted == arm && Player.main.GetVehicle() == exosuit, $"{name}, {arm} on the {(left ? "left" : "right")}: fitted from outside, and back in ({fitted})"))
                    {
                        continue;
                    }
                    int slot = exosuit.GetSlotIndex(side);
                    Check(IconShows(slot, arm), $"{name}, {arm} on the {(left ? "left" : "right")}: the bar shows the arm in slot {slot + 1}");
                    ResetSlot(exosuit.quickSlotTimeUsed, exosuit.quickSlotCooldown, exosuit.quickSlotCharge, slot);
                    // Counted by the arm's kind: the Prawn may rebuild its arm objects as the player gets in.
                    object armObject = left ? exosuit.leftArm : exosuit.rightArm;
                    Type armType = armObject.GetType();
                    string what = $"{name}, {arm} on the {(left ? "left" : "right")}";
                    ItemsContainer ammo = exosuit.GetStorageInSlot(slot, arm);
                    if (ammo != null)
                    {
                        yield return LoadTorpedoes(what, arm, ammo);
                    }
                    int loaded = ammo?.count ?? 0;
                    int uses = ArmUses.Count(a => a.GetType() == armType);
                    int holds = ArmHolds.Count(a => a.GetType() == armType);
                    int lets = ArmLets.Count(a => a.GetType() == armType);
                    GameInput.Button button = left ? GameInput.Button.LeftHand : GameInput.Button.RightHand;
                    // Held a moment, as the drill, the grappling hook and the propulsion cannon need.
                    // Watched every frame of the hold: a hook that hits something close is back on the arm quickly.
                    FakeButtons.Down(button);
                    bool working = false;
                    for (float until = UnityEngine.Time.unscaledTime + 1.2f; UnityEngine.Time.unscaledTime < until;)
                    {
                        yield return null;
                        working |= (left ? exosuit.leftArm : exosuit.rightArm) switch
                        {
                            ExosuitDrillArm drill => drill.drilling,
                            ExosuitPropulsionArm cannon => cannon.usingTool,
                            ExosuitGrapplingArm grapple => grapple.GetIsGrappling() || grapple.hook != null && Vector3.Distance(grapple.hook.transform.position, grapple.front.position) > 1f,
                            _ => true,
                        };
                    }
                    FakeButtons.Up(button);
                    yield return Frames(3);
                    yield return new WaitForSecondsRealtime(0.3f);
                    // Only the arms used by holding get the held calls: the others start a cooldown on the press.
                    bool heldArm = armObject is ExosuitDrillArm || armObject is ExosuitPropulsionArm;
                    if (!Check(ArmUses.Count(a => a.GetType() == armType) > uses && (!heldArm || ArmHolds.Count(a => a.GetType() == armType) > holds)
                        && ArmLets.Count(a => a.GetType() == armType) > lets,
                        $"{what}: the {(left ? "left" : "right")} mouse button presses{(heldArm ? ", holds" : "")} and lets go of it"))
                    {
                        Log($"      state: in {Player.main.GetVehicle()?.name}, mode {Player.main.GetMode()}, fully entered {exosuit.playerFullyEntered}, avatar input {AvatarInputHandler.main.IsEnabled()}, "
                            + $"ignore input {exosuit.ignoreInput}, powered {exosuit.IsPowered()}, cooldown {exosuit.GetQuickSlotCooldown(slot):0.00}, bar target {Hud?.target}, "
                            + $"wheel open {Wheel?.WheelOpen}, overlay open {Wheel?.Overlay?.IsOpen}, cinematic {Player.main.cinematicModeActive}, "
                            + $"same arm object {ReferenceEquals(armObject, left ? exosuit.leftArm : exosuit.rightArm)}, slot type {exosuit.GetQuickSlotType(slot, out TechType slotTech)} {slotTech}, "
                            + $"uses {ArmUses.Count(a => a.GetType() == armType) - uses}/{ArmHolds.Count(a => a.GetType() == armType) - holds}/{ArmLets.Count(a => a.GetType() == armType) - lets}");
                    }
                    Check(working, $"{what}: and while it is held the arm works (drilling, launching, the cannon on)");
                    if (ammo != null)
                    {
                        Check(ammo.count < loaded, $"{what}: and fires a torpedo ({loaded} loaded, {ammo.count} left)");
                        yield return new WaitForSecondsRealtime(2f); // the torpedo is made asynchronously: not under a vehicle being removed
                    }
                    InventoryItem removed = exosuit.modules.RemoveItem(side, true, false);
                    if (removed != null) Object.Destroy(removed.item.gameObject);
                    exosuit.MarkArmsDirty();
                    yield return Frames(3);
                }
            }
        }

        // Two torpedoes into a torpedo module's or arm's own storage.
        private IEnumerator LoadTorpedoes(string name, TechType holder, ItemsContainer ammo)
        {
            var item = new InventoryItem[1];
            for (int i = 0; i < 2; i++)
            {
                yield return GiveItem(TechType.WhirlpoolTorpedo, item);
                if (item[0] != null)
                {
                    ammo.AddItem(item[0].item);
                }
            }
            Check(ammo.count > 0, $"{name}, {holder}: loaded with {ammo.count} torpedoes");
        }

#if SUBNAUTICA
        private static readonly TechType[] CyclopsAbilities =
        {
            TechType.CyclopsSonarModule, TechType.CyclopsShieldModule, TechType.CyclopsDecoyModule, TechType.CyclopsFireSuppressionModule,
        };

        // The helm buttons take the left mouse button while pointed at (LeftHandButton): point, press, look away.
        private IEnumerator Click(Component button)
        {
            LeftHandButton hand = button.GetComponent<LeftHandButton>() ?? button.GetComponentInChildren<LeftHandButton>(true) ?? button.GetComponentInParent<LeftHandButton>();
            if (hand == null)
            {
                // Fire suppression is a plain UI button, clicked with the cursor the helm shows.
                UnityEngine.UI.Button ui = button.GetComponent<UnityEngine.UI.Button>() ?? button.GetComponentInChildren<UnityEngine.UI.Button>(true);
                if (Check(ui != null && ui.IsInteractable(), $"{button.GetType().Name} is a button that can be pressed"))
                {
                    ui.OnPointerClick(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current) { button = UnityEngine.EventSystems.PointerEventData.InputButton.Left });
                    yield return Frames(3);
                }
                yield break;
            }
            button.SendMessage("OnMouseEnter", SendMessageOptions.DontRequireReceiver);
            hand.OnMouseEnter();
            yield return Tap(GameInput.Button.LeftHand);
            hand.OnMouseExit();
            button.SendMessage("OnMouseExit", SendMessageOptions.DontRequireReceiver);
        }

        // The save's Cyclops, or a spawned one: piloted, each activated upgrade fitted and its helm button clicked.
        private IEnumerator CyclopsUpgrades(Core.QuickbarStyle style)
        {
            string name = $"{style}, Cyclops";
            SubRoot sub = Object.FindObjectsOfType<SubRoot>().FirstOrDefault(s => s.isCyclops && s.live != null && s.live.IsAlive() && s.upgradeConsole != null);
            bool spawned = false;
            if (sub == null)
            {
                Player.main.SetPosition(spawnSpot);
                var before = new HashSet<SubRoot>(Object.FindObjectsOfType<SubRoot>());
                DevConsole.SendConsoleCommand("sub cyclops");
                for (float waited = 0f; waited < 15f && sub == null; waited += 0.5f)
                {
                    yield return new WaitForSecondsRealtime(0.5f);
                    sub = Object.FindObjectsOfType<SubRoot>().FirstOrDefault(s => s.isCyclops && !before.Contains(s) && s.upgradeConsole != null);
                }
                spawned = sub != null;
                if (spawned)
                {
                    Place(sub.gameObject, ClearWater(spawnSpot + Vector3.down * 10f, 30f, sub.gameObject));
                }
                yield return new WaitForSecondsRealtime(2f);
            }
            if (!Check(sub != null, $"{name}: the save's Cyclops, or a spawned one"))
            {
                yield break;
            }
            Log($"    {name}: {(spawned ? "spawned" : "the save's own")}");
            Equipment console = sub.upgradeConsole.modules;
            // The console's slots as they were, to put back.
            var was = new Dictionary<string, InventoryItem>();
            var item = new InventoryItem[1];
            var fitted = new List<string>();
            PilotingChair chair = sub.GetComponentInChildren<PilotingChair>(true);
            try
            {
                for (int i = 0; i < CyclopsAbilities.Length; i++)
                {
                    string slot = $"Module{i + 1}";
                    InventoryItem old = console.RemoveItem(slot, true, false);
                    if (old != null)
                    {
                        was[slot] = old;
                    }
                    yield return GiveItem(CyclopsAbilities[i], item);
                    if (Check(item[0] != null && console.AddItem(slot, item[0], true), $"{name}: {CyclopsAbilities[i]} fitted to {slot}"))
                    {
                        fitted.Add(slot);
                    }
                }
                CyclopsDecoyLoadingTube tube = sub.GetComponentInChildren<CyclopsDecoyLoadingTube>(true);
                yield return Frames(5);
                if (tube != null && tube.decoySlots != null && tube.decoySlots.GetFreeSlot(EquipmentType.DecoySlot, out string decoySlot))
                {
                    yield return GiveItem(TechType.CyclopsDecoy, item);
                    if (item[0] != null)
                    {
                        tube.decoySlots.AddItem(decoySlot, item[0], true);
                    }
                }

                Player.main.SetCurrentSub(sub, true);
                Player.main.SetPosition(chair.transform.position);
                yield return Frames(3);
                chair.OnHandClick(Player.main.guiHand);
                for (float waited = 0f; waited < 8f && Player.main.GetMode() != Player.Mode.Piloting; waited += 0.25f)
                {
                    yield return new WaitForSecondsRealtime(0.25f);
                }
                yield return new WaitForSecondsRealtime(1f);
                if (!Check(Player.main.GetMode() == Player.Mode.Piloting, $"{name}: the player pilots it (mode {Player.main.GetMode()})"))
                {
                    yield break;
                }
                Wheel.HoldForTest = true;
                Check(!Wheel.OpenWheel() && !Wheel.OpenOverlay(), $"{name}: piloting, neither the wheel nor the overlay opens");
                Wheel.HoldForTest = false;
                int activeBefore = QuickSlots.activeSlot;
                yield return Tap(GameInput.Button.Slot1);
                Check(QuickSlots.activeSlot == activeBefore, $"{name}: and Slot 1 equips nothing (active slot {QuickSlots.activeSlot + 1})");
                yield return VehicleLabels(name, noBar: true);

                CyclopsSonarButton sonar = sub.GetComponentInChildren<CyclopsSonarButton>(true);
                CyclopsShieldButton shield = sub.GetComponentInChildren<CyclopsShieldButton>(true);
                CyclopsDecoyLaunchButton decoy = sub.GetComponentInChildren<CyclopsDecoyLaunchButton>(true);
                CyclopsFireSuppressionSystemButton fire = sub.GetComponentInChildren<CyclopsFireSuppressionSystemButton>(true);
                if (Check(sonar != null && sonar.isActiveAndEnabled, $"{name}: the sonar button shows (found {sonar != null})"))
                {
                    yield return Click(sonar);
                    yield return Frames(3);
                    Check(sonar._sonarActive, $"{name}: clicking it turns the sonar on");
                    yield return Click(sonar);
                    yield return Frames(3);
                }
                if (Check(shield != null && shield.isActiveAndEnabled, $"{name}: the shield button shows (found {shield != null})"))
                {
                    yield return Click(shield);
                    yield return Frames(3);
                    Check(shield.active, $"{name}: clicking it turns the shield on");
                    yield return Click(shield);
                    yield return Frames(3);
                }
                if (Check(decoy != null && decoy.isActiveAndEnabled, $"{name}: the decoy button shows (found {decoy != null})"))
                {
                    int decoys = decoy.decoyManager.decoyCount;
                    yield return Click(decoy);
                    yield return Frames(3);
                    Check(decoys > 0 && decoy.decoyManager.decoyCount < decoys, $"{name}: clicking it launches a decoy ({decoys} -> {decoy.decoyManager.decoyCount})");
                    int out_ = CyclopsDecoyManager.decoyList.Count;
                    for (float waited = 0f; waited < 6f && CyclopsDecoyManager.decoyList.Count <= out_; waited += 0.25f)
                    {
                        yield return new WaitForSecondsRealtime(0.25f);
                    }
                    Check(CyclopsDecoyManager.decoyList.Count > out_, $"{name}: and the decoy leaves its tube into the water");
                }
                if (Check(fire != null && fire.isActiveAndEnabled, $"{name}: the fire suppression button shows (found {fire != null})"))
                {
                    if (!fire.active || fire.subFire.fireSuppressionActive)
                    {
                        // Still recharging from the last pass (its cooldown is minutes): end it, as waiting would.
                        fire.subFire.SendMessage("CancelFireSuppression", SendMessageOptions.DontRequireReceiver);
                        fire.CancelInvoke();
                        fire.active = true;
                        fire.button.enabled = true;
                        yield return Frames(2);
                    }
                    yield return Click(fire);
                    // The system starts after its 3 s announcement.
                    for (float waited = 0f; waited < 5f && !fire.subFire.fireSuppressionActive; waited += 0.25f)
                    {
                        yield return new WaitForSecondsRealtime(0.25f);
                    }
                    Check(fire.subFire.fireSuppressionActive, $"{name}: clicking it starts the fire suppression");
                }

                yield return Tap(GameInput.Button.Exit);
                for (float waited = 0f; waited < 6f && Player.main.GetMode() == Player.Mode.Piloting; waited += 0.25f)
                {
                    yield return new WaitForSecondsRealtime(0.25f);
                }
                Check(Player.main.GetMode() != Player.Mode.Piloting, $"{name}: the Exit key leaves the helm (mode {Player.main.GetMode()})");
            }
            finally
            {
                if (Player.main.GetMode() == Player.Mode.Piloting)
                {
                    Player.main.ExitPilotingMode();
                }
                foreach (string slot in fitted)
                {
                    InventoryItem ours = console.RemoveItem(slot, true, false);
                    if (ours != null) Object.Destroy(ours.item.gameObject);
                }
                foreach (var pair in was)
                {
                    console.AddItem(pair.Key, pair.Value, true);
                }
                if (spawned)
                {
                    Object.Destroy(sub.gameObject);
                }
                Player.main.SetCurrentSub(null, true);
                Player.main.SetPosition(spawnSpot);
            }
            yield return new WaitForSecondsRealtime(1.5f);
        }
#endif

#if BELOWZERO
        // The save's Seatruck: piloted from its cab, with each usable Seatruck module fitted to an empty upgrade slot.
        private IEnumerator SeaTruckModules(Core.QuickbarStyle style)
        {
            string name = $"{style}, Seatruck";
            SeaTruckMotor motor = SeaTruckCab();
            if (motor == null || motor.upgrades == null)
            {
                Skip($"{name}: this save has no Seatruck");
                yield break;
            }
            SeaTruckUpgrades upgrades = motor.upgrades;
            string[] slots = SeaTruckUpgrades.slotIDs;
            int[] all = Enumerable.Range(0, slots.Length).ToArray();
            // The save's own upgrades come out for the test and go back afterwards.
            var saved = new Dictionary<string, InventoryItem>();
            foreach (string slot in slots)
            {
                InventoryItem own = upgrades.modules.RemoveItem(slot, true, false);
                if (own != null)
                {
                    saved[slot] = own;
                }
            }
            Vector3 from = Player.main.transform.position;
            Player.main.EnterInterior(motor.truckSegment);
            try
            {
                var modules = TechTypesFor(Equipment.GetSlotType(slots[0]), true);
                Log($"    {name}: {modules.Count} usable modules for its {slots.Length} upgrade slots: {string.Join(", ", modules)}");
                foreach (var batch in Batches(all, modules))
                {
                    // Fitted standing in the cab, as at its upgrade panel; then the steering wheel is clicked.
                    var used = new List<(int slot, TechType module)>();
                    foreach (var (slot, module) in batch)
                    {
                        var item = new InventoryItem[1];
                        yield return GiveItem(module, item);
                        if (Check(item[0] != null && upgrades.modules.AddItem(slots[slot], item[0], true), $"{name}, {module}: made and fitted to slot {slot + 1}"))
                        {
                            used.Add((slot, module));
                        }
                    }
                    if (!Player.main.IsInside())
                    {
                        Player.main.EnterInterior(motor.truckSegment);
                    }
                    Player.main.SetPosition(motor.pilotPosition.position);
                    yield return Frames(3);
                    motor.OnClickSteeringWheel(null);
                    for (float waited = 0f; waited < 5f && (!motor.IsPiloted() || motor.IsBusyAnimating()); waited += 0.25f)
                    {
                        yield return new WaitForSecondsRealtime(0.25f);
                    }
                    yield return new WaitForSecondsRealtime(2f); // the hands move onto the controls over 1.5 s
                    if (Check(motor.IsPiloted() && ReferenceEquals(Hud?.target, upgrades), $"{name}: clicking the steering wheel pilots it, and the bar is its upgrades (piloted {motor.IsPiloted()})"))
                    {
                        var arms = Player.main.armsController;
                        // The game points the arms' IK at the controls' hand targets and blends it in.
                        var effector = arms.ik.solver.leftHandEffector;
                        Check(arms.leftWorldTarget == motor.leftHandTarget && arms.rightWorldTarget == motor.rightHandTarget && effector.positionWeight > 0.9f,
                            $"{name}: the player's hands are on the controls (IK aimed at them {arms.leftWorldTarget == motor.leftHandTarget}, weight {effector.positionWeight:0.00}, "
                            + $"hand {Vector3.Distance(arms.leftHand.position, motor.leftHandTarget.position):0.00} m, attach {Vector3.Distance(arms.leftHandAttach.position, motor.leftHandTarget.position):0.00} m from the handle)");
                        if (style == Core.QuickbarStyle.Classic && used.Count > 0 && used[0].slot == 0)
                        {
                            yield return Shot("readme-", "seatruck-seated"); // to look at where the hands are
                        }
                        foreach (var (slot, module) in used)
                        {
                            Check(IconShows(slot, module), $"{name}, {module}: the bar shows it in slot {slot + 1}");
                            ResetSlot(upgrades.quickSlotTimeUsed, upgrades.quickSlotCooldown, upgrades.quickSlotCharge, slot);
                            yield return UseModule(name, module, slot, () => upgrades.activeSlot, null);
                        }
                        yield return VehicleLabels(name);
                        yield return Tap(GameInput.Button.Exit);
                        for (float waited = 0f; waited < 5f && (motor.IsPiloted() || Player.main.cinematicModeActive); waited += 0.25f)
                        {
                            yield return new WaitForSecondsRealtime(0.25f);
                        }
                        Check(!motor.IsPiloted() && Player.main.GetMode() == Player.Mode.Normal, $"{name}: the Exit key leaves the steering wheel");
                    }
                    foreach (string slot in slots)
                    {
                        InventoryItem removed = upgrades.modules.RemoveItem(slot, true, false);
                        if (removed != null) Object.Destroy(removed.item.gameObject);
                    }
                    yield return Frames(2);
                }
            }
            finally
            {
                if (motor.IsPiloted())
                {
                    motor.StopPiloting();
                }
                if (Player.main.GetMode() != Player.Mode.Normal)
                {
                    Player.main.ExitPilotingMode();
                }
                foreach (var pair in saved)
                {
                    upgrades.modules.AddItem(pair.Key, pair.Value, true);
                }
                Player.main.ExitCurrentInterior();
                Player.main.SetPosition(from);
            }
            // Leaving the pilot seat plays a short animation in cinematic mode; the next vehicle waits for it to end.
            for (float waited = 0f; waited < 6f && Player.main.cinematicModeActive; waited += 0.25f)
            {
                yield return new WaitForSecondsRealtime(0.25f);
            }
            if (Player.main.cinematicModeActive)
            {
                Log("    Seatruck: the cinematic mode was still on 6 s after leaving the pilot seat; turned off");
                Player.main.cinematicModeActive = false;
            }
            yield return new WaitForSecondsRealtime(1f);
        }
#endif
    }
}
#endif
