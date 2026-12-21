#if SELFTEST
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using QuickSlotsPlus.Patches;
using QuickSlotsPlus.Utility;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace QuickSlotsPlus.SelfTest
{
    // Items leaving the inventory: a fish dropped from the hand, pins brought back by a pickup, and dying.
    public partial class SelfTestRunner
    {
        /*
         * A small fish the player carries none of: the game binds a pickup only when it is the first of its kind
         * in the inventory (QuickSlots.OnAddItem), pinned or not.
         */
        private static TechType PickFish()
        {
#if SUBNAUTICA
            string[] kinds = { "Peeper", "Bladderfish", "Boomerang", "GarryFish", "HoleFish", "Hoverfish", "Reginald", "Spadefish", "Eyeye", "Oculus", "Spinefish" };
#else
            // Not the Spinefish: its hand tool takes the right mouse button itself, so it is never let go.
            string[] kinds = { "ArcticPeeper", "Bladderfish", "Boomerang", "Hoopfish", "Symbiote", "ArrowRay", "NootFish", "Triops", "SpinnerFish", "Discusfish" };
#endif
            foreach (string kind in kinds)
            {
                if (Enum.TryParse(kind, out TechType tech) && Inventory.main.GetPickupCount(tech) == 0)
                {
                    return tech;
                }
            }
            return TechType.None;
        }

        /*
         * A live fish, held from its slot, is let go with the right mouse button (the game's own drop, RightHand):
         * its slot empties, and the bar or the wheel's HUD shows nothing in hand. Before that the slot is pinned
         * to the fish with the real Pin button (Reload, read through GameInput): on the classic bar with the PDA
         * inventory open and the slot under the pointer (the pointer-enter event the game's EventSystem sends),
         * and in the overlay with the slot pointed at. Picking the fish up again puts it back in its pinned slot
         * with Do Not Add New Items to Empty Slots on.
         */
        private IEnumerator ItemDrop()
        {
            string path = ItemHelper.FilePath;
            string fileWas = ReadOrNull(path);
            var spawned = new List<Pickupable>();
            try
            {
                foreach (var style in new[] { Core.QuickbarStyle.ItemWheel, Core.QuickbarStyle.Classic })
                {
                    WriteOrDelete(path, "{}");
                    ItemHelper.Invalidate();
                    Options.quickbarStyle = (int)style;
                    Options.slotCount = 10;
                    Options.disableBindToEmpty = true;
                    yield return Redraw();
                    QuickSlots.DeselectImmediate();
                    string name = style.ToString();

                    TechType fishKind = PickFish();
                    if (fishKind == TechType.None)
                    {
                        Skip("The player carries some of every small fish; the game binds a pickup only when it is the first of its kind.");
                        yield break;
                    }
                    var made = new InventoryItem[1];
                    yield return Catch(fishKind, made);
                    InventoryItem fish = made[0];
                    if (!Check(fish != null, $"{name}: a {fishKind} is caught"))
                    {
                        yield break;
                    }
                    Pickupable fishBody = fish.item;
                    spawned.Add(fishBody);
                    if (!Inventory.CanDropItemHere(fishBody, false) && CoolWater(out Vector3 openWater, out string openName))
                    {
                        // Out of the lifepod or vehicle the save starts in, into open water.
                        yield return Goto(openWater, openName);
                    }
                    if (!Inventory.CanDropItemHere(fishBody, false))
                    {
                        Skip("Items can't be dropped here (the lifepod, or a vehicle); stand in a base or in the water.");
                        yield break;
                    }
                    int slot = Array.FindLastIndex(QuickSlots.binding, b => b == null);
                    if (!Check(slot >= 0, $"{name}: an empty slot for the fish"))
                    {
                        yield break;
                    }
                    QuickSlots.Bind(slot, fish);

                    if (style == Core.QuickbarStyle.Classic)
                    {
                        yield return PinOnBar(name, slot);
                    }
                    else
                    {
                        yield return PinInOverlay(name, slot);
                    }
                    Check(Core.AllowItems.Parse(ReadOrNull(path) ?? "{}").TryGetValue(fishKind.ToString(), out int pinned) && pinned == slot + 1,
                        $"{name}: the Pin button writes \"{fishKind}\": {slot + 1} to allowItems.json (got {pinned})");

                    QuickSlots.SelectImmediate(slot);
                    yield return Frames(20);
                    if (!Check(QuickSlots.heldItem == fish, $"{name}: slot {slot + 1} puts the fish in hand"))
                    {
                        continue;
                    }
                    // Held for the first time, the player looks it over first (the game ignores the hands meanwhile),
                    // then a moment in hand, as a player sees it there before letting go.
                    float looked = 0f;
                    for (; looked < 10f && Inspecting(); looked += 0.1f)
                    {
                        yield return new WaitForSecondsRealtime(0.1f);
                    }
                    // And drawn: the fish's drop tool takes the press before then, but lets go only through its
                    // drawn animation, so an early press is lost (as it would be for a player).
                    PlayerTool tool = fishBody.GetComponent<PlayerTool>();
                    for (; looked < 10f && tool != null && !tool.isDrawn; looked += 0.1f)
                    {
                        yield return new WaitForSecondsRealtime(0.1f);
                    }
                    Log($"    looked the {fishKind} over and drew it in {looked:0.0} s (drawn {tool?.isDrawn})");
                    yield return new WaitForSecondsRealtime(0.5f);
                    // Frame by frame, what the game's hand sees of the press (logged only if it is lost).
                    var seen = new List<string>();
                    GUIHand guiHand = Player.main.GetComponent<GUIHand>();
                    FakeButtons.Down(GameInput.Button.RightHand);
                    for (int f = 0; f < 4; f++)
                    {
                        yield return null;
                        guiHand.inputState.TryGetValue(GameInput.Button.RightHand, out var state);
                        seen.Add($"[{UnityEngine.Time.frameCount}: down {GameInput.GetButtonDown(GameInput.Button.RightHand)}, hand {state}, free {Player.main.IsFreeToInteract()}, avatar {AvatarInputHandler.main.IsEnabled()}, pda {Player.main.GetPDA().isInUse}, carried {Inventory.main.container.Contains(fish)}]");
                    }
                    FakeButtons.Up(GameInput.Button.RightHand);
                    yield return Frames(3);
                    if (Inventory.main.container.Contains(fish))
                    {
                        Log($"    the press, frame by frame: {string.Join(" ", seen)}");
                    }
                    for (float waited = 0f; waited < 3f && Inventory.main.container.Contains(fish); waited += 0.1f)
                    {
                        yield return new WaitForSecondsRealtime(0.1f);
                    }
                    yield return Frames(5);
                    if (!Check(!Inventory.main.container.Contains(fish) && fishBody != null && fishBody.gameObject.activeInHierarchy,
                        $"{name}: one press of the right mouse button lets the fish go into the world"))
                    {
                        GUIHand hand = Player.main.GetComponent<GUIHand>();
                        Log($"    in hand {QuickSlots.heldItem?.techType}, actions {Inventory.main.GetAllItemActions(fish)}, can drop {Inventory.CanDropItemHere(fishBody, false)}, avatar input {AvatarInputHandler.main.IsEnabled()}, "
                            + $"cursor locked {UWE.Utils.lockCursor}, hand tool {hand?.GetTool()?.name}, target {hand?.GetActiveTarget()?.name}, wheel open {Wheel?.WheelOpen} overlay {Wheel?.Overlay?.IsOpen}; pressing again");
                        yield return Tap(GameInput.Button.RightHand);
                        yield return new WaitForSecondsRealtime(1f);
                        Log($"    after a second press: still carried {Inventory.main.container.Contains(fish)}");
                    }
                    Check(QuickSlots.binding[slot] == null && QuickSlots.heldItem == null, $"{name}: its slot is empty and nothing is in hand");
                    if (style == Core.QuickbarStyle.Classic)
                    {
                        Check(Hud.icons[slot].foreground == null || !Hud.icons[slot].foreground.enabled || Hud.icons[slot].foreground.sprite == null,
                            $"{name}: the bar shows no item in slot {slot + 1}");
                        ReservedSlots.Instance?.Refresh(true);
                        WheelIcon mark = ReservedSlots.Instance?.MarkAt(slot);
                        Check(mark != null && mark.Active && mark.Faint, $"{name}: the pinned slot shows the {fishKind} faint, as none is carried");
                    }
                    else
                    {
                        Check(!Wheel.HudIcon.Active && Wheel.HudSlot == -1, $"{name}: the HUD shows nothing in hand (slot {Wheel.HudSlot + 1})");
                    }

                    // Caught again the way the hand picks things up: back in its pinned slot.
                    bool picked = Inventory.main.Pickup(fishBody);
                    yield return Frames(5);
                    Check(picked && QuickSlots.binding[slot]?.item == fishBody, $"{name}: caught again, the fish goes back to its pinned slot {slot + 1} (in slot {QuickSlots.GetSlotByItem(QuickSlots.binding.FirstOrDefault(b => b?.item == fishBody)) + 1})");
                    QuickSlots.DeselectImmediate();
                    QuickSlots.Unbind(slot);
                }
            }
            finally
            {
                WriteOrDelete(path, fileWas);
                ItemHelper.Invalidate();
                ReservedSlots.PdaForTest = null;
                ReservedSlots.HoverForTest = null;
                FakeButtons.Clear();
                foreach (Pickupable body in spawned.Where(b => b != null))
                {
                    InventoryItem held = Inventory.main.container.FirstOrDefault(i => i.item == body);
                    if (held != null)
                    {
                        Inventory.main.container.RemoveItem(body, true);
                    }
                    Object.Destroy(body.gameObject);
                }
            }
        }

        // The console's item command, as a cheat gives it: into the inventory, where it stays.
        private static IEnumerator Catch(TechType techType, InventoryItem[] result)
        {
            var before = new HashSet<InventoryItem>(Inventory.main.container.GetItems(techType) ?? new List<InventoryItem>());
            DevConsole.SendConsoleCommand("item " + techType.ToString().ToLowerInvariant());
            result[0] = null;
            for (float waited = 0f; waited < 5f && result[0] == null; waited += 0.25f)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                result[0] = Inventory.main.container.GetItems(techType)?.FirstOrDefault(i => !before.Contains(i));
            }
        }

        // The classic bar: the PDA inventory open, the pointer over the slot, then the Pin button.
        private IEnumerator PinOnBar(string name, int slot)
        {
            PDA pda = Player.main.GetPDA();
            pda.Open(PDATab.Inventory);
            yield return Frames(20);
            try
            {
                GameObject icon = Hud.icons[slot].gameObject;
                var pointer = new PointerEventData(EventSystem.current);
                ExecuteEvents.Execute(icon, pointer, ExecuteEvents.pointerEnterHandler);
                yield return null;
                Check(ReferenceEquals(ReservedSlots.PointerIcon, Hud.icons[slot]), $"{name}: with the PDA open, the pointer over slot {slot + 1} hovers it");
                yield return Tap(GameInput.Button.Reload);
                yield return Frames(2);
                ExecuteEvents.Execute(icon, pointer, ExecuteEvents.pointerExitHandler);
            }
            finally
            {
                pda.Close();
            }
            yield return Frames(20);
        }

        // The overlay: open, the slot pointed at, then the Pin button.
        private IEnumerator PinInOverlay(string name, int slot)
        {
            if (!Check(Wheel.OpenOverlay(), $"{name}: the overlay opens"))
            {
                yield break;
            }
            yield return Frames(2);
            Wheel.Overlay.HoverForTest(slot);
            yield return null;
            Check(Wheel.Overlay.Hovered == slot, $"{name}: pointing at slot {slot + 1} hovers it");
            yield return Tap(GameInput.Button.Reload);
            yield return Frames(2);
            Wheel.Overlay.Close();
            yield return Frames(2);
        }

        /*
         * A click as the game's input module makes one: a raycast at the screen point through every raycaster,
         * then down, up and click (and the start of a drag) on what is on top. Returns what took it (with press false,
         * only what a click would hit).
         */
        private static GameObject RealClick(RectTransform at, bool press = true)
        {
            Canvas canvas = at.GetComponentInParent<Canvas>();
            BaseRaycaster raycaster = canvas == null ? null : canvas.rootCanvas.GetComponent<BaseRaycaster>() ?? canvas.GetComponentInParent<BaseRaycaster>();
            Camera camera = canvas == null || canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null
                : raycaster != null && raycaster.eventCamera != null ? raycaster.eventCamera : canvas.rootCanvas.worldCamera;
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(camera, at.TransformPoint(at.rect.center));
            var pointer = new PointerEventData(EventSystem.current) { position = screen, button = PointerEventData.InputButton.Left, pressPosition = screen, clickCount = 1 };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            if (hits.Count == 0)
            {
                Log($"    click at {screen} (camera {camera?.name ?? "none"}, canvas {canvas?.rootCanvas.name} {canvas?.rootCanvas.renderMode}, raycaster {raycaster?.GetType().Name ?? "none"} enabled {raycaster != null && raycaster.isActiveAndEnabled}, "
                    + $"screen {Screen.width}x{Screen.height}) hit nothing");
                return null;
            }
            GameObject top = hits[0].gameObject;
            if (!press)
            {
                return top;
            }
            pointer.pointerCurrentRaycast = pointer.pointerPressRaycast = hits[0];
            GameObject pressed = ExecuteEvents.ExecuteHierarchy(top, pointer, ExecuteEvents.pointerDownHandler) ?? top;
            pointer.pointerPress = pressed;
            ExecuteEvents.ExecuteHierarchy(top, pointer, ExecuteEvents.initializePotentialDrag);
            ExecuteEvents.ExecuteHierarchy(top, pointer, ExecuteEvents.beginDragHandler);
            ExecuteEvents.ExecuteHierarchy(top, pointer, ExecuteEvents.endDragHandler);
            ExecuteEvents.ExecuteHierarchy(top, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.ExecuteHierarchy(top, pointer, ExecuteEvents.pointerClickHandler);
            return top;
        }

        /*
         * Dying, in Survival: first out of air (the oxygen emptied, so the player suffocates as in the game), then
         * with 5 health swimming in the hottest water the goto command knows (the lava zone), from its heat. After
         * each respawn the quickbar holds only what the player still carries, its hotkeys work again, and the HUD
         * and labels are whole. While dead the extra slots' keys do nothing, as the game's 1-5 do. Never in
         * Hardcore (a death there deletes the save). Run by name, last: nothing is saved after it, so the next run
         * loads the save from before the deaths.
         */
        private IEnumerator Deaths()
        {
#if SUBNAUTICA
            bool permadeath = GameModeUtils.IsPermadeath();
#else
            bool permadeath = GameModeManager.GetOption<bool>(GameOption.PermanentDeath);
#endif
            if (permadeath)
            {
                Skip("Hardcore: a death would delete the save.");
                yield break;
            }
            LiveMixin life = Player.main.liveMixin;
            bool invincibleWas = life.invincible;
            life.invincible = false;
            // Survival for the deaths (oxygen runs out, damage counts), whatever the save's mode; it is never saved.
#if SUBNAUTICA
            GameModeUtils.GetGameMode(out GameModeOption modeWas, out GameModeOption cheatsWas);
            GameModeUtils.SetGameMode(GameModeOption.Survival, GameModeOption.None);
#else
            var presetField = HarmonyLib.AccessTools.Field(typeof(GameModeManager), "currentPresetId");
            var optionsField = HarmonyLib.AccessTools.Field(typeof(GameModeManager), "gameOptionsManager");
            object presetWas = presetField.GetValue(null), optionsWas = optionsField.GetValue(null);
            GameModeManager.SetGameOptions(GameModePresetId.Survival);
#endif
            Log($"    game mode set to Survival for the deaths, and back after");
            AllowMore(240);
            try
            {
                Options.slotCount = 20;
                Options.quickbarStyle = (int)Core.QuickbarStyle.Classic;
                yield return Redraw();

                if (!Check(CoolWater(out Vector3 water, out string waterName), "a goto location in open water"))
                {
                    yield break;
                }
                yield return Goto(water, waterName);
                // The carried items in random slots first (a new seed each run), so the check after respawning
                // compares against a layout no save already had.
                ShuffleBar();
                yield return Frames(2);
                yield return Die("suffocating", () => Player.main.oxygenMgr.RemoveOxygen(Player.main.GetOxygenAvailable()));
                yield return AfterDeath("suffocating");

#if SUBNAUTICA
                // The lava, from 5 health: from 4 m above the lava pool under the Sea Dragon Leviathan, in the
                // active lava zone, the player looks straight down and dives in. (The goto "vent" locations are
                // 14-23 °C, and the lava zone's 70 °C water barely hurts through a reinforced suit.) Below Zero has
                // no lava a goto reaches, and its vents' water (50 °C at most) does not hurt, so it only suffocates.
                var dragon = new Vector3[1];
                yield return FindSeaDragon(dragon);
                if (!Check(dragon[0] != default, "the Sea Dragon Leviathan is found in the active lava zone"))
                {
                    yield break;
                }
                yield return Goto(dragon[0] + new Vector3(40f, 10f, 0f), "beside the Sea Dragon Leviathan");
                // The lava pool below is a trigger volume; the rock under it has no collider this far out.
                yield return new WaitForSecondsRealtime(1f);
                RaycastHit lava = Physics.RaycastAll(Player.main.transform.position + Vector3.down, Vector3.down, 300f, ~0, QueryTriggerInteraction.Collide)
                    .Where(h => h.collider.name.IndexOf("Lava", StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderBy(h => h.distance).FirstOrDefault();
                if (lava.collider != null)
                {
                    Log($"    {lava.collider.name} is {lava.distance + 1f:0} m below; starting 4 m above it");
                    Player.main.SetPosition(lava.point + Vector3.up * 4f);
                    yield return new WaitForSecondsRealtime(0.5f);
                }
                else
                {
                    Log("    no lava pool found below; diving from here");
                }
                var took = new float[1];
                yield return SwimDownToDie("into the lava", took);
                if (took[0] > 0f)
                {
                    yield return AfterDeath("burning in the lava");
                }
#endif
            }
            finally
            {
                life.invincible = invincibleWas;
#if SUBNAUTICA
                GameModeUtils.SetGameMode(modeWas, cheatsWas);
#else
                presetField.SetValue(null, presetWas);
                optionsField.SetValue(null, optionsWas);
#endif
            }
        }

        private static IEnumerator Goto(Vector3 position, string name)
        {
            Log($"    going to {name} {position}");
            GotoConsoleCommand.main.GotoPosition(position, true);
            yield return new WaitForSecondsRealtime(2f);
            for (float waited = 0f; waited < 60f && (WaitScreen.IsWaiting || !LargeWorldStreamer.main.IsWorldSettled()); waited += 0.5f)
            {
                yield return new WaitForSecondsRealtime(0.5f);
            }
            yield return new WaitForSecondsRealtime(2f);
        }

        // A goto location in open water away from the heat, to drown in.
        private static bool CoolWater(out Vector3 position, out string name)
        {
            position = default;
            name = null;
            var sim = WaterTemperatureSimulation.main;
            var pick = GotoConsoleCommand.main?.data?.locations?
                .Where(l => l.position.y < -8f && l.name.IndexOf("lava", StringComparison.OrdinalIgnoreCase) < 0 && (sim == null || sim.GetTemperature(l.position) < 35f))
                .OrderBy(l => l.position.y < -60f ? 1 : 0).ThenBy(l => l.name).FirstOrDefault();
            if (pick == null)
            {
                return false;
            }
            position = pick.position;
            name = pick.name;
            return true;
        }

        // The game's own test for lava under a contact point, as TemperatureDamage.OnCollisionStay makes it.
        private static bool IsLava(TemperatureDamage burns, RaycastHit hit)
        {
#if SUBNAUTICA
            return burns != null && burns.lavaDatabase != null && burns.lavaDatabase.IsLava(hit.point, hit.normal);
#else
            return MaterialDatabase.IsLava(hit.point, hit.normal);
#endif
        }

#if SUBNAUTICA
        // The Sea Dragon Leviathan: loaded only near it, so looked for from a few points of the active lava zone.
        private static IEnumerator FindSeaDragon(Vector3[] found)
        {
            var prison = GotoConsoleCommand.main.data.locations.FirstOrDefault(l => l.name == "prison");
            if (prison == null)
            {
                yield break;
            }
            foreach (Vector3 offset in new[] { Vector3.zero, new Vector3(-250f, 60f, 0f), new Vector3(0f, 60f, -250f), new Vector3(-250f, 60f, -250f), new Vector3(150f, 60f, -150f) })
            {
                yield return Goto(prison.position + offset, $"the active lava zone {offset}");
                SeaDragon dragon = Object.FindObjectsOfType<SeaDragon>().FirstOrDefault(d => d.liveMixin == null || d.liveMixin.IsAlive());
                if (dragon != null)
                {
                    found[0] = dragon.transform.position;
                    Log($"    Sea Dragon Leviathan at {found[0]}");
                    yield break;
                }
            }
        }
#endif

        // From 5 health, looks straight down and swims forward until dead or 60 s; how long it took, or 0 if it lived.
        private IEnumerator SwimDownToDie(string where, float[] took)
        {
            LiveMixin life = Player.main.liveMixin;
            took[0] = 0f;
            beforeDeath = (InventoryItem[])QuickSlots.binding.Clone();
            life.health = 5f;
            float start = UnityEngine.Time.realtimeSinceStartup, last = -10f;
            try
            {
                // Looking straight down and swimming forward: a dive head first.
                MainCameraControl.main.rotationY = -89f;
                yield return null;
                GameInput_GetMoveDirection_Patch.MoveForTest = Vector3.forward;
                while (life.IsAlive() && UnityEngine.Time.realtimeSinceStartup - start < 60f)
                {
                    yield return null;
                    if (UnityEngine.Time.realtimeSinceStartup - last >= 5f)
                    {
                        last = UnityEngine.Time.realtimeSinceStartup;
                        Log($"    {where}: health {life.health:0.0}, {WaterTemperatureSimulation.main.GetTemperature(Player.main.transform.position):0} °C, at {Player.main.transform.position}");
                    }
                }
            }
            finally
            {
                GameInput_GetMoveDirection_Patch.MoveForTest = null;
            }
            float seconds = UnityEngine.Time.realtimeSinceStartup - start;
            bool died = !life.IsAlive();
            Check(died, $"diving {where} kills the player ({(died ? $"in {seconds:0.0} s, {life.damageInfo?.type}" : $"still alive after {seconds:0} s, health {life.health:0.0}")})");
            if (!died)
            {
                life.health = life.maxHealth;
                yield break;
            }
            took[0] = seconds;
            yield return new WaitForSecondsRealtime(1f);
        }

        // Every bindable carried item into random distinct slots of the 20, at least half of them, from a logged seed.
        private void ShuffleBar()
        {
            int seed = Environment.TickCount;
            var random = new System.Random(seed);
            QuickSlots.DeselectImmediate();
            var bindable = Inventory.main.container.Where(i => i?.item != null && Inventory.main.GetCanBindItem(i)).ToList();
            for (int slot = 0; slot < QuickSlots.binding.Length; slot++)
            {
                QuickSlots.Unbind(slot);
            }
            int most = Math.Min(QuickSlots.binding.Length, bindable.Count);
            int count = most < 2 ? most : random.Next(Math.Max(2, most / 2), most + 1);
            var slots = Enumerable.Range(0, QuickSlots.binding.Length).OrderBy(_ => random.Next()).Take(count).ToList();
            var items = bindable.OrderBy(_ => random.Next()).Take(count).ToList();
            for (int i = 0; i < count; i++)
            {
                QuickSlots.Bind(slots[i], items[i]);
            }
            Log($"    seed {seed}: {count} items in random slots ({string.Join(", ", slots.Select((s, i) => $"{s + 1}: {items[i].techType}"))})");
        }

        private static bool Inspecting()
        {
#if SUBNAUTICA
            return Player.main.armsController.inspectObject != null;
#else
            return Player.main.armsController.IsInspectingObject();
#endif
        }

        private InventoryItem[] beforeDeath;

        private IEnumerator Die(string how, Action each)
        {
            beforeDeath = (InventoryItem[])QuickSlots.binding.Clone();
            LiveMixin life = Player.main.liveMixin;
            Check(Player.main.IsUnderwater(), $"{how}: the player is in the water ({Player.main.transform.position})");
            for (float waited = 0f; waited < 90f && life.IsAlive(); waited += 0.1f)
            {
                each?.Invoke();
                yield return new WaitForSecondsRealtime(0.1f);
                if (Mathf.Repeat(waited, 10f) < 0.1f)
                {
                    Log($"    {how}: health {life.health:0.0}, oxygen {Player.main.GetOxygenAvailable():0}, swimming {Player.main.IsSwimming()}, at {Player.main.transform.position}");
                }
            }
            if (!Check(!life.IsAlive(), $"the player dies {how} (health {life.health:0})"))
            {
                yield break;
            }
            yield return new WaitForSecondsRealtime(1f);
#if SUBNAUTICA
            // Dead, the hotkeys are off: the game's own 1-5, and the extra slots' keys with them.
            int extra = Array.FindIndex(QuickSlots.binding, 5, b => b != null);
            if (extra >= 0)
            {
                int active = QuickSlots.activeSlot;
                yield return Tap(QuickSlotsPlus.ExtraSlotButtons[extra - 5]);
                yield return Frames(5);
                Check(QuickSlots.activeSlot == active, $"while dead, slot {extra + 1}'s key equips nothing (active slot {QuickSlots.activeSlot + 1})");
            }
#endif
        }

        private IEnumerator AfterDeath(string how)
        {
            Player player = Player.main;
            // Back once alive, on foot, the world streamed in and the hotkeys on again (the game turns them back on last; its own
            // "respawning" screen stays enabled while hidden, so it can't be waited on).
            float waited = 0f;
            for (; waited < 90f && !(player.liveMixin.IsAlive() && player.GetMode() == Player.Mode.Normal && !WaitScreen.IsWaiting
                && LargeWorldStreamer.main.IsWorldSettled() && !player.cinematicModeActive && !QuickSlots.ignoreHotkeyInput); waited += 0.25f)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                if (Mathf.Repeat(waited, 5f) < 0.25f)
                {
                    Log($"    respawning {waited:0} s: alive {player.liveMixin.IsAlive()}, mode {player.GetMode()}, waiting {WaitScreen.IsWaiting}, settled {LargeWorldStreamer.main.IsWorldSettled()}, "
                        + $"cinematic {player.cinematicModeActive}, hotkeys off {QuickSlots.ignoreHotkeyInput}, time scale {UnityEngine.Time.timeScale}, frozen {UWE.FreezeTime.HasFreezers()}, at {player.transform.position}");
                }
            }
            Log($"    respawned {waited:0.0} s after dying");
            yield return new WaitForSecondsRealtime(0.5f);
            if (!Check(player.liveMixin.IsAlive(), $"after {how}, the player respawns"))
            {
                yield break;
            }
            var gone = Enumerable.Range(0, QuickSlots.binding.Length).Where(s => QuickSlots.binding[s] != null && !Inventory.main.container.Contains(QuickSlots.binding[s])).ToList();
            Check(gone.Count == 0, $"after {how}: the bar holds only items still carried" + (gone.Count > 0 ? $" (not: slots {string.Join(", ", gone.Select(s => s + 1))})" : ""));
            int kept = Enumerable.Range(0, beforeDeath.Length).Count(s => beforeDeath[s] != null && Inventory.main.container.Contains(beforeDeath[s]));
            int keptInPlace = Enumerable.Range(0, Math.Min(beforeDeath.Length, QuickSlots.binding.Length)).Count(s => beforeDeath[s] != null && QuickSlots.binding[s] == beforeDeath[s]);
            Check(keptInPlace == kept, $"after {how}: the items still carried stay in their slots ({keptInPlace} of {kept}; {beforeDeath.Count(b => b != null) - kept} lost)");
            CheckBar(20, $"after {how}");
            int filled = Array.FindIndex(QuickSlots.binding, b => b != null);
            if (filled >= 0)
            {
                QuickSlots.SlotKeyDown(filled);
                yield return Frames(30);
                Check(QuickSlots.activeSlot == filled || QuickSlots.desiredSlot == filled, $"after {how}: slot {filled + 1}'s key equips again (active {QuickSlots.activeSlot + 1})");
                QuickSlots.DeselectImmediate();
            }
            else
            {
                Skip($"after {how}: nothing left on the bar to equip");
            }
        }
    }
}
#endif
