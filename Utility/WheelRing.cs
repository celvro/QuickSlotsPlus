using System.Collections;
using System.Collections.Generic;
using System.Linq;
using QuickSlotsPlus.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Utility
{
    /*
     * The ring of slots that all three wheels draw: quick select on foot, the PDA's assign wheel and
     * the full overlay. One look and one way of pointing for all of them; only what they show in the
     * prompt and what letting go or choosing does differ, and that stays with their owners.
     *
     * It has its own canvas, so it can sort over the HUD's compass markers or the PDA; a backdrop (the
     * screen behind blurred, or a near-black disc) reaching RingLayout.BackdropPadding past the icons'
     * labels; the cone glow and two faint lines for where the pointer is (WheelPointer); the hovered
     * item's name in the middle and the button prompts under the backdrop. Sizes are RingLayout's.
     *
     * The pointer runs from the middle: the stick sets its direction (through StickFilter), the mouse
     * moves it (the cursor is hidden and held still while the ring is open), and whichever item's
     * sector, the cone from the middle through it, holds the pointer is the hovered one.
     */
    internal sealed class WheelRing
    {
        public const float IconSize = RingLayout.IconSize;
        public const float HoveredSize = RingLayout.HoveredSize;
        private const float CentreSize = IconSize * 1.25f;
        private const float DiscFeather = 4f;
        // How far the mouse moves the pointer for each unit of its look delta.
        private const float MouseScale = 12f;
        private static readonly Color DarkColour = new(0.01f, 0.02f, 0.03f, 0.94f);
        private static readonly Color BlurTint = new(0.01f, 0.02f, 0.03f, 0.45f);

        private static Sprite discSprite;
        private static RenderTexture blurTexture;

        public readonly RectTransform Root;
        private readonly Canvas canvas;
        private readonly uGUI_GraphicRaycaster raycaster;
        private readonly CanvasGroup group;
        private readonly Image catcher;
        private readonly Image dark;
        private readonly RectTransform blurMask;
        private readonly Image blurMaskImage;
        // The box backdrop's corner radius (px), when it is a box rather than a disc.
        private const float BoxCorner = 22f;
        private readonly RawImage blur;
        private readonly Image blurTint;
        private readonly WheelPointer pointerView;
        private readonly List<WheelIcon> icons = new();
        // Each position's reserved item to show faint while it is empty (the overlay's), or None.
        private TechType[] faintAt = new TechType[0];
        // Each position's pin (the overlay's): Pinned always shows, Hint (Pin would pin the item) only while hovered.
        private WheelIcon.PinMark[] pinAt = new WheelIcon.PinMark[0];
        private readonly WheelIcon centre;
        private readonly TextMeshProUGUI name;
        private readonly TextMeshProUGUI prompt;
        private readonly StickFilter stick = new();
        private bool iconsShown = true;
        private float backdropRadius;
        private float stickPush;
        // How far out the stick last put the glow, smoothed; and whether the stick moved the pointer last.
        private readonly StickGlow stickGlow = new();
        private bool pointerFromStick;

        /// <summary>Quick select with a controller: letting the stick go puts the pointer back in the middle, on nothing.</summary>
        public bool StickReturnsToCentre { get; set; }
        private Coroutine capturing;
        private bool cursorHeld;
        private bool cursorLockWas;

        public WheelRing(Transform parent, uGUI_QuickSlots bar, string objectName)
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            Root = (RectTransform)go.transform;
            RectTransformExtensions.SetParams(Root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), parent);
            canvas = go.AddComponent<Canvas>();
            raycaster = go.AddComponent<uGUI_GraphicRaycaster>();
            raycaster.guiCameraSpace = true;
            group = go.AddComponent<CanvasGroup>();

            // Takes the clicks around the ring (in the PDA, so none reach the items under it).
            catcher = NewImage("Catcher", Root);
            catcher.color = Color.clear;
            catcher.raycastTarget = true;
            catcher.rectTransform.sizeDelta = new Vector2(8000f, 8000f);

            dark = NewImage("Backdrop", Root);
            dark.sprite = DiscSprite();
            dark.color = DarkColour;

            // Blur: the screen as it was when the ring opened, blurred, cut to the disc and darkened a little.
            Image mask = NewImage("BlurMask", Root);
            mask.sprite = DiscSprite();
            mask.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            blurMask = mask.rectTransform;
            blurMaskImage = mask;
            var blurObject = new GameObject("Blur", typeof(RectTransform));
            blurObject.layer = go.layer;
            blur = blurObject.AddComponent<RawImage>();
            blur.raycastTarget = false;
            RectTransformExtensions.SetParams(blur.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), blurMask);
            blurTint = NewImage("Tint", blurMask);
            blurTint.sprite = DiscSprite();
            blurTint.color = BlurTint;

            pointerView = new WheelPointer(Root);
            // Behind the pointer and the icons: the backdrops, and the catcher under everything.
            blurMask.SetAsFirstSibling();
            dark.rectTransform.SetAsFirstSibling();
            catcher.rectTransform.SetAsFirstSibling();
            for (int i = 0; i < 20; i++)
            {
                var icon = new WheelIcon(Root, bar, "Slot" + (i + 1), true);
                icon.SetSize(IconSize);
                icons.Add(icon);
            }
            // In the PDA's assign wheel: the item being bound, in the middle, with its name under it.
            centre = new WheelIcon(Root, bar, "Centre", false);
            centre.SetSize(CentreSize);
            centre.SetPosition(0f, 0f);
            centre.Active = false;
            name = LabelUtil.NewText(Root, "Name", 26f);
            // Placed by its bottom edge, so a name long enough to wrap grows up, away from the centre circle.
            name.alignment = TextAlignmentOptions.Bottom;
            name.rectTransform.pivot = new Vector2(0.5f, 0f);
            name.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 70f);
            prompt = LabelUtil.NewText(Root, "Prompt", 22f);
            go.SetActive(false);
        }

        /// <summary>A plain image centred in parent that takes no clicks.</summary>
        internal static Image NewImage(string objectName, Transform parent)
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var image = go.AddComponent<Image>();
            image.raycastTarget = false;
            RectTransformExtensions.SetParams(image.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), parent);
            return image;
        }

        public bool IsOpen => Root.gameObject.activeSelf;
        public int Count { get; private set; }
        public float Radius { get; private set; }
        /// <summary>Where the pointer is, from the middle.</summary>
        public Vector2 Pointer { get; private set; }
        /// <summary>The stick or the mouse has moved the pointer since the ring opened.</summary>
        public bool Aimed { get; private set; }
        /// <summary>The stick is held out right now (rather than the pointer resting where it was left).</summary>
        public bool StickHeld { get; private set; }
        /// <summary>How far out the pointer is for the glow: the mouse pointer's distance, or the stick's push.</summary>
        public float GlowDistance { get; private set; }
        /// <summary>Which way the pointer points, in degrees as WheelGeometry gives them.</summary>
        public float GlowAngle { get; private set; }
        public float DeadZoneRadius => RingLayout.DeadZone(Radius);
        /// <summary>The ring position the pointer is in, or -1 in the middle.</summary>
        public int Hovered { get; private set; } = -1;
        public IReadOnlyList<WheelIcon> Icons => icons;
        public WheelPointer PointerView => pointerView;
        public Canvas Canvas => canvas;
        public string PromptText => prompt.text;
        public float BackdropRadius => backdropRadius;
        /// <summary>The size the backdrop is drawn at (it fades over its last few pixels).</summary>
        public float BackdropDrawnSize => (Blurred ? blurMask.sizeDelta.x : dark.rectTransform.sizeDelta.x);
        public bool Blurred => blurMask.gameObject.activeSelf;
        public bool DarkShown => dark.gameObject.activeSelf;
        public RectTransform CentreIcon => centre.root;
        public bool CentreShown => centre.Active;
        /// <summary>The cursor is hidden and held still while the ring is open.</summary>
        public bool CursorHidden => cursorHeld;
        /// <summary>The ring belongs to a screen of its own (the overlay), which puts the cursor back itself as it closes.</summary>
        public bool UiOwner { get; set; }

        /*
         * Opens with count slots. wide: the PDA's ring, wider so it sits clear of the item grid's
         * middle. catchClicks: take the clicks around it. sortOver: the canvases to draw above (none:
         * sort with the parent's canvas). startAt: the ring position the pointer starts towards.
         */
        public void Open(MonoBehaviour host, int count, bool wide, bool catchClicks, int startAt, params Component[] sortOver)
        {
            this.wide = wide;
            LayOut(count);
            catcher.gameObject.SetActive(catchClicks);
            SetName("");
            SetCentreItem(null);

            // Starts towards the equipped item, half way out, so opening and letting go changes nothing.
            Pointer = startAt >= 0 && startAt < Count ? ToVector(WheelGeometry.Position(startAt, Count, Radius)) * 0.5f : Vector2.zero;
            Hovered = -1;
            Aimed = false;
            StickHeld = false;
            stick.Reset();
            stickGlow.Reset(RingLayout.DeadZone(Radius));
            pointerFromStick = false;

            bool useBlur = QuickSlotsPlus.Options.Backdrop == WheelBackdrop.Blur;
            dark.gameObject.SetActive(!useBlur);
            blurMask.gameObject.SetActive(useBlur);
            Root.gameObject.SetActive(true);
            Root.SetAsLastSibling();
            // Only once it is active: an inactive canvas drops overrideSorting.
            SortOver(sortOver);
            if (capturing != null)
            {
                host.StopCoroutine(capturing);
                capturing = null;
            }
            group.alpha = 1f;
            if (useBlur)
            {
                // Hidden for the frame the screen is captured in, so the ring is not in its own backdrop.
                group.alpha = 0f;
                capturing = host.StartCoroutine(CaptureBlur());
            }
            HoldCursor(true);
        }

        private bool wide;

        /// <summary>The open ring with count positions now (the bar changed under it): laid out again, nothing hovered.</summary>
        public void Resize(int count)
        {
            LayOut(count);
            Hovered = -1;
            Pointer = Vector2.zero;
        }

        // Count positions round the ring, spread to fit, and the backdrop, name and prompt round them.
        private void LayOut(int count)
        {
            Count = Mathf.Min(count, icons.Count);
            Radius = RingLayout.FitRadius(Count, wide, HalfHeight());
            for (int i = 0; i < icons.Count; i++)
            {
                icons[i].Active = i < Count;
                if (i < Count)
                {
                    var (x, y) = WheelGeometry.Position(i, Count, Radius);
                    icons[i].SetPosition(x, y);
                    icons[i].SetRing(false);
                    icons[i].SetSize(IconSize);
                }
            }
            iconsShown = true;
            prompt.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 900f);
            // Above the ring it has the width of the prompt under it; in the middle, the ring's inside.
            name.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, NameAboveRing ? 900f : Radius * 1.4f);
            ResetLayout();
        }

        /// <summary>The ring's own layout: the backdrop round the icons, the name in the middle, the prompt under the backdrop.</summary>
        public void ResetLayout()
        {
            SetBackdropRadius(RingLayout.BackdropRadius(Radius));
            SetNameAt(NameY);
        }

        /// <summary>The item name goes above the whole ring (the wheels), not in its middle (the overlay, whose title is up there).</summary>
        public bool NameAboveRing { get; set; }

        // The name's bottom edge: just clear of the backdrop's soft edge above the ring, or just above
        // the centre circle (clear of its line and of the centre icon) inside it.
        private float NameY => NameAboveRing ? backdropRadius + DiscFeather + NameAboveCircle : DeadZoneRadius + NameAboveCircle;
        private const float NameAboveCircle = 6f;

        // Half the root canvas's height, which the ring and its prompt must fit in.
        private float HalfHeight()
        {
            Canvas rootCanvas = Root.parent != null ? Root.parent.GetComponentInParent<Canvas>()?.rootCanvas : null;
            return rootCanvas != null ? ((RectTransform)rootCanvas.transform).rect.height / 2f : 540f;
        }

        public void Close()
        {
            HoldCursor(false);
            pointerView.Hide();
            Root.gameObject.SetActive(false);
            Hovered = -1;
        }

        /*
         * Shows the cursor while the ring stays open (the overlay's item picker, a grid the mouse points
         * at directly), or hides and holds it again.
         */
        public void ShowCursor(bool show)
        {
            if (show)
            {
                HoldCursor(false);
                // Free to move too: the game's lock, whatever it was, keeps a cursor in the middle.
                UWE.Utils.lockCursor = false;
            }
            else if (Root.gameObject.activeSelf)
            {
                HoldCursor(true);
            }
        }

        /// <summary>Where on screen (pixels, as the mouse reports them) part of the ring is drawn.</summary>
        public Vector2 ScreenPointOf(RectTransform part)
        {
            Camera camera = canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : raycaster.eventCamera;
            return RectTransformUtility.WorldToScreenPoint(camera, part.position);
        }

        /// <summary>For the self-test: where the mouse is, in ring coordinates, instead of the real one.</summary>
        internal static Vector2? MouseForTest = null;

        /// <summary>The mouse's position in the ring's own coordinates (its middle at 0, 0).</summary>
        public Vector2 MouseInRing()
        {
            if (MouseForTest.HasValue)
            {
                return MouseForTest.Value;
            }
            // The camera the game's own clicks go through (its GUI camera), not the root canvas's.
            Camera camera = canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : raycaster.eventCamera;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(Root, Input.mousePosition, camera, out Vector2 local);
            return local;
        }

        /*
         * Hides and holds the cursor through the game's own lock (UWE.Utils.lockCursor), not Cursor
         * directly: FPSInputModule re-applies that lock every frame, which unlocked and showed the
         * cursor again each frame, so it jumped back and flickered over the middle of the ring.
         */
        private void HoldCursor(bool hold)
        {
            if (hold == cursorHeld)
            {
                return;
            }
            if (hold)
            {
                cursorLockWas = UWE.Utils.lockCursor;
                UWE.Utils.lockCursor = true;
            }
            else if (cursorLockWas || UiOwner || Player.main == null || Player.main.GetPDA() == null || Player.main.GetPDA().isInUse)
            {
                // Back as it was, unless the PDA closed under the ring (then the world's lock stays).
                UWE.Utils.lockCursor = cursorLockWas;
            }
            cursorHeld = hold;
        }

        /*
         * The PDA unlocks the cursor when its opening animation ends (PDA.Activated), so a ring opened
         * just after it was opened showed the cursor over the ring a moment later, and closing put back
         * the world's lock, holding the cursor in the PDA. Held, the ring locks it again, and remembers
         * that the cursor is to be free once it closes.
         */
        private void KeepCursor()
        {
            if (cursorHeld && !UWE.Utils.alwaysLockCursor && Cursor.visible)
            {
                cursorLockWas = false;
                UWE.Utils.lockCursor = true;
            }
        }

        /// <summary>Shows item in the middle of the ring (the PDA's assign wheel), or nothing.</summary>
        public void SetCentreItem(InventoryItem item)
        {
            bool show = item != null;
            centre.Active = show;
            if (show)
            {
                centre.SetItem(item);
                centre.SetAlpha(1f);
            }
            SetNameAt(NameY);
        }

        // ------------------------------------------------------------------------------------ content

        /// <summary>Puts item on ring position index, with its hotkey label when the Show Labels option is on.</summary>
        public void SetIcon(int index, InventoryItem item, string label, TechType faint = TechType.None, WheelIcon.PinMark pin = WheelIcon.PinMark.None)
        {
            if (index < 0 || index >= Count)
            {
                return;
            }
            if (faintAt.Length < icons.Count)
            {
                System.Array.Resize(ref faintAt, icons.Count);
                System.Array.Resize(ref pinAt, icons.Count);
            }
            faintAt[index] = faint;
            pinAt[index] = pin;
            WheelIcon icon = icons[index];
            icon.SetItem(item, faint);
            icon.SetPin(PinShown(index, index == Hovered));
            if (icon.label != null)
            {
                bool show = QuickSlotsPlus.Options.wheelShowLabels && !string.IsNullOrEmpty(label);
                if (icon.label.gameObject.activeSelf != show)
                {
                    icon.label.gameObject.SetActive(show);
                }
                icon.SetLabel(show ? label : "");
            }
        }

        /// <summary>Shows or hides the ring's icons and pointer (the overlay's item picker shows instead).</summary>
        public void ShowIcons(bool show)
        {
            iconsShown = show;
            for (int i = 0; i < Count; i++)
            {
                icons[i].Active = show;
            }
            if (!show)
            {
                pointerView.Hide();
            }
        }

        public void SetName(string text)
        {
            if (name.text != text)
            {
                name.text = text;
            }
        }

        /// <summary>For the self-test: where the item name is.</summary>
        internal RectTransform NameRect => name.rectTransform;
        /// <summary>For the self-test: the name and the prompt, to see that they do not overlap.</summary>
        internal TextMeshProUGUI NameText => name;
        internal TextMeshProUGUI PromptLabel => prompt;

        public void SetNameFor(InventoryItem item) => SetName(item != null ? Language.main.Get(item.techType.AsString()) : "");

        public void SetPrompt(string text)
        {
            if (prompt.text != text)
            {
                prompt.text = text;
            }
        }

        public void SetNameAt(float y) => name.rectTransform.anchoredPosition = new Vector2(0f, y);

        /// <summary>Sizes the backdrop and puts the prompt under it.</summary>
        public void SetBackdropRadius(float radius)
        {
            backdropRadius = radius;
            BackdropIsBox = false;
            // Solid out to radius; its last few pixels fade so the edge is not jagged.
            float size = (radius + DiscFeather) * 2f;
            SetBackdropShape(Image.Type.Simple, new Vector2(size, size));
            prompt.rectTransform.anchoredPosition = new Vector2(0f, -(radius + RingLayout.PromptGap));
        }

        /// <summary>A rounded box backdrop instead of the disc, halfWidth by halfHeight from the middle, with the prompt under it.</summary>
        public void SetBackdropBox(float halfWidth, float halfHeight)
        {
            backdropRadius = halfHeight;
            BackdropIsBox = true;
            SetBackdropShape(Image.Type.Sliced, new Vector2(halfWidth + DiscFeather, halfHeight + DiscFeather) * 2f);
            prompt.rectTransform.anchoredPosition = new Vector2(0f, -(halfHeight + RingLayout.PromptGap));
        }

        /// <summary>The backdrop is the picker's rounded box, not the ring's disc.</summary>
        public bool BackdropIsBox { get; private set; }
        /// <summary>The backdrop's drawn size (px, with its soft edge).</summary>
        public Vector2 BackdropDrawnBox => Blurred ? blurMask.sizeDelta : dark.rectTransform.sizeDelta;

        // The disc sprite drawn whole is the disc; nine-sliced, its quarters are a box's rounded corners.
        private void SetBackdropShape(Image.Type type, Vector2 size)
        {
            foreach (Image image in new[] { dark, blurMaskImage, blurTint })
            {
                image.type = type;
                image.pixelsPerUnitMultiplier = DiscSprite().rect.width / 2f / BoxCorner;
                image.rectTransform.sizeDelta = size;
            }
        }

        // ------------------------------------------------------------------------------------ pointing

        /// <summary>Points at ring position index, as the D-pad or a test does, and hovers it.</summary>
        public void PointAt(int index)
        {
            if (index >= 0 && index < Count)
            {
                SetPointer(ToVector(WheelGeometry.Position(index, Count, Radius)));
            }
        }

        /// <summary>Puts the pointer at position from the middle and works out the hovered item.</summary>
        public void SetPointer(Vector2 position)
        {
            Pointer = position;
            Aimed = true;
            StickHeld = false;
            pointerFromStick = false;
            UpdateHovered();
        }

        /*
         * Reads the stick and the mouse into the pointer, then works out the hovered ring position.
         * Returns true when the stick or the mouse moved it this frame.
         */
        public bool UpdatePointer()
        {
            bool moved = false;
            Vector2 raw = WheelInput.AimRaw();
            StickHeld = WheelInput.Gamepad && raw.magnitude > WheelInput.StickDeadZone;
            stickPush = raw.magnitude;
            if (WheelInput.Gamepad && stick.Update(raw.x, raw.y, WheelInput.StickDeadZone, Time.unscaledTime))
            {
                Pointer = new Vector2(stick.Direction.x, stick.Direction.y) * Radius;
                pointerFromStick = true;
                moved = true;
            }
            else if (WheelInput.Gamepad && pointerFromStick && !StickHeld && StickReturnsToCentre)
            {
                // Let go: back to the middle, so releasing the wheel button now selects nothing.
                if (Pointer != Vector2.zero)
                {
                    Pointer = Vector2.zero;
                    moved = true;
                }
            }
            else
            {
                Vector2 delta = WheelInput.PointerDelta() * MouseScale;
                if (delta != Vector2.zero)
                {
                    var (x, y) = WheelGeometry.MovePointer(Pointer.x, Pointer.y, delta.x, delta.y, Radius);
                    Pointer = new Vector2(x, y);
                    pointerFromStick = false;
                    moved = true;
                }
            }
            if (moved)
            {
                Aimed = true;
            }
            UpdateHovered();
            return moved;
        }

        /// <summary>Works out the hovered ring position from the pointer, and how far out the glow is.</summary>
        public void UpdateHovered()
        {
            Hovered = WheelGeometry.StickyIndexAt(Pointer.x, Pointer.y, Count, DeadZoneRadius, Hovered);
            // The stick's glow follows its push while it is held out, then stays where it was when let go.
            if (pointerFromStick)
            {
                if (StickHeld)
                {
                    stickGlow.Follow(ConeGlow.StickDistance(stickPush, WheelInput.StickDeadZone, Radius), Time.unscaledDeltaTime);
                }
                GlowDistance = stickGlow.Distance;
            }
            else
            {
                GlowDistance = Pointer.magnitude;
            }
            GlowAngle = WheelRules.ArrowAngle(Pointer.x, Pointer.y);
        }

        /*
         * Draws the ring with itemAt(i) on ring position i: the hovered icon bigger with its ring, the
         * equipped one (current) and the hovered one at full strength, the others a little faded and
         * empty slots dimmer still; and the pointer's glow.
         */
        public void Draw(System.Func<int, InventoryItem> itemAt, int current)
        {
            KeepCursor();
            if (!iconsShown)
            {
                return;
            }
            for (int i = 0; i < Count; i++)
            {
                WheelIcon icon = icons[i];
                InventoryItem item = itemAt(i);
                icon.SetItem(item, i < faintAt.Length ? faintAt[i] : TechType.None);
                bool hovered = i == Hovered;
                icon.SetPin(PinShown(i, hovered));
                icon.SetRing(hovered);
                icon.SetSize(hovered ? HoveredSize : IconSize);
                icon.SetAlpha(hovered || i == current ? 1f : item == null ? 0.45f : 0.7f);
            }
            if (Hovered >= 0)
            {
                pointerView.Show(Hovered, Count, Radius, GlowAngle, GlowDistance, backdropRadius, IconSize);
            }
            else
            {
                pointerView.ShowCentre(Pointer, DeadZoneRadius, backdropRadius);
            }
        }

        public (float x, float y) Position(int index) => WheelGeometry.Position(index, Count, Radius);

        private WheelIcon.PinMark PinShown(int index, bool hovered)
        {
            WheelIcon.PinMark mark = index < pinAt.Length ? pinAt[index] : WheelIcon.PinMark.None;
            return mark == WheelIcon.PinMark.Hint && !hovered ? WheelIcon.PinMark.None : mark;
        }

        private static Vector2 ToVector((float x, float y) p) => new(p.x, p.y);

        // ------------------------------------------------------------------------------------ sorting

        /*
         * Sorts the ring above every canvas under the given components (the HUD and its compass
         * markers, or the PDA), by sorting layer first and order second; with none, with its parent's.
         */
        private void SortOver(Component[] over)
        {
            var others = over.Where(c => c != null).ToList();
            if (others.Count == 0)
            {
                canvas.overrideSorting = false;
                return;
            }
            Canvas top = null;
            foreach (Canvas other in others.SelectMany(c => c.GetComponentsInParent<Canvas>(true).Concat(c.GetComponentsInChildren<Canvas>(true))))
            {
                if (other == canvas || other.transform.IsChildOf(Root) || other.GetComponentInParent<QuickSlotOverlay>() != null)
                {
                    continue;
                }
                if (top == null || SortsAbove(other, top))
                {
                    top = other;
                }
            }
            canvas.overrideSorting = true;
            canvas.sortingLayerID = top != null ? top.sortingLayerID : 0;
            canvas.sortingOrder = (top != null ? top.sortingOrder : 0) + 50;
        }

        internal static bool SortsAbove(Canvas a, Canvas b)
        {
            int la = SortingLayer.GetLayerValueFromID(a.sortingLayerID), lb = SortingLayer.GetLayerValueFromID(b.sortingLayerID);
            return la != lb ? la > lb : a.sortingOrder > b.sortingOrder;
        }

        // ------------------------------------------------------------------------------------ backdrop

        /*
         * The blur backdrop: at the end of the frame the ring opened in (drawn invisible), the screen is
         * copied, shrunk in halves to a 32nd of its size and grown back to an 8th, which smears it into
         * a strong, smooth blur. It stays as it was when the ring opened.
         */
        private IEnumerator CaptureBlur()
        {
            yield return new WaitForEndOfFrame();
            int width = Screen.width, height = Screen.height;
            RenderTexture screen = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(screen);
            RenderTexture current = screen;
            int w = width, h = height;
            for (int i = 0; i < 5; i++)
            {
                w = Mathf.Max(1, w / 2);
                h = Mathf.Max(1, h / 2);
                RenderTexture smaller = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                smaller.filterMode = FilterMode.Bilinear;
                Graphics.Blit(current, smaller);
                RenderTexture.ReleaseTemporary(current);
                current = smaller;
            }
            if (blurTexture == null || blurTexture.width != width / 8 || blurTexture.height != height / 8)
            {
                if (blurTexture != null)
                {
                    blurTexture.Release();
                    Object.Destroy(blurTexture);
                }
                blurTexture = new RenderTexture(Mathf.Max(1, width / 8), Mathf.Max(1, height / 8), 0, RenderTextureFormat.ARGB32) { filterMode = FilterMode.Bilinear, name = "QuickSlotsPlusBlur" };
            }
            RenderTexture middle = RenderTexture.GetTemporary(Mathf.Max(1, width / 16), Mathf.Max(1, height / 16), 0, RenderTextureFormat.ARGB32);
            middle.filterMode = FilterMode.Bilinear;
            Graphics.Blit(current, middle);
            Graphics.Blit(middle, blurTexture);
            RenderTexture.ReleaseTemporary(middle);
            RenderTexture.ReleaseTemporary(current);

            blur.texture = blurTexture;
            // The captured screen comes upside down where textures start at the top (Direct3D).
            blur.uvRect = SystemInfo.graphicsUVStartsAtTop ? new Rect(0f, 1f, 1f, -1f) : new Rect(0f, 0f, 1f, 1f);
            AlignBlur();
            group.alpha = 1f;
            capturing = null;
        }

        // The blurred screen covers the whole canvas, lined up with the screen, wherever the ring sits.
        private void AlignBlur()
        {
            Canvas rootCanvas = canvas.rootCanvas;
            if (rootCanvas == null || rootCanvas == canvas)
            {
                rootCanvas = Root.parent != null ? Root.parent.GetComponentInParent<Canvas>()?.rootCanvas : null;
            }
            if (rootCanvas == null)
            {
                return;
            }
            var canvasRect = (RectTransform)rootCanvas.transform;
            Vector2 size = canvasRect.rect.size;
            Vector3 centre = canvasRect.TransformPoint(canvasRect.rect.center);
            Vector3 local = blurMask.InverseTransformPoint(centre);
            blur.rectTransform.sizeDelta = size;
            blur.rectTransform.anchoredPosition = new Vector2(local.x, local.y);
        }

        // A filled circle with an anti-aliased edge.
        private static Sprite DiscSprite()
        {
            if (discSprite != null)
            {
                return discSprite;
            }
            const int size = 256;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "QuickSlotsPlusDisc" };
            var pixels = new Color32[size * size];
            float radius = size / 2f, edge = 2f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x + 0.5f - radius) * (x + 0.5f - radius) + (y + 0.5f - radius) * (y + 0.5f - radius));
                    float a = Mathf.Clamp01((radius - d) / edge);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            // Borders just short of the middle, so sliced it is four rounded corners and straight edges.
            float border = size / 2f - 1f;
            discSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(border, border, border, border));
            discSprite.name = "QuickSlotsPlusDisc";
            return discSprite;
        }
    }
}
