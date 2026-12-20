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
     * It has its own canvas, so it can sort over the HUD's compass markers or the PDA; a backdrop (a
     * near-black disc, or the screen behind blurred) reaching BackdropPadding past the icons; the PDA
     * tab marker and two faint lines for where the pointer is; the hovered item's name in the middle
     * and the button prompts under the ring.
     *
     * The pointer runs from the middle: the stick sets its direction (through StickFilter), the mouse
     * moves it (the cursor is hidden and held still while the ring is open), and whichever item's
     * sector, the cone from the middle through it, holds the pointer is the hovered one.
     */
    internal sealed class WheelRing
    {
        public const float IconSize = 72f;
        public const float HoveredSize = IconSize * 1.2f;
        public const float BackdropPadding = 5f;
        // Icons sit this many icon widths apart (with the quarter Radius adds), so a full ring has room.
        private const float Spread = 1.45f;
        private const float CentreSize = IconSize * 1.25f;
        private const float LabelBelowIcon = 24f;
        private const float DiscFeather = 4f;
        // How far the mouse moves the pointer for each unit of its look delta.
        private const float MouseScale = 12f;
        // Inside this share of the radius the mouse pointer hovers nothing.
        private const float MouseDeadZone = 0.3f;
        private static readonly Color DarkColour = new(0.01f, 0.02f, 0.03f, 0.94f);
        private static readonly Color BlurTint = new(0.01f, 0.02f, 0.03f, 0.45f);

        private static Sprite discSprite;
        private static RenderTexture blurTexture;

        public readonly RectTransform Root;
        private readonly Canvas canvas;
        private readonly CanvasGroup group;
        private readonly Image catcher;
        private readonly Image dark;
        private readonly RectTransform blurMask;
        private readonly RawImage blur;
        private readonly Image blurTint;
        private readonly WheelPointer pointerView;
        private readonly List<WheelIcon> icons = new();
        private readonly TextMeshProUGUI name;
        private readonly TextMeshProUGUI prompt;
        private readonly StickFilter stick = new();
        private bool iconsShown = true;
        private float backdropRadius;
        private Coroutine capturing;
        private bool cursorHeld;
        private bool cursorLockWas;
        private readonly WheelIcon centre;

        public WheelRing(Transform parent, uGUI_QuickSlots bar, string objectName)
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            Root = (RectTransform)go.transform;
            RectTransformExtensions.SetParams(Root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), parent);
            canvas = go.AddComponent<Canvas>();
            go.AddComponent<uGUI_GraphicRaycaster>().guiCameraSpace = true;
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
            prompt = LabelUtil.NewText(Root, "Prompt", 22f);
            go.SetActive(false);
        }

        private Image NewImage(string objectName, Transform parent)
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            go.layer = Root.gameObject.layer;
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
        /// <summary>The ring position the pointer is in, or -1 in the middle.</summary>
        public int Hovered { get; private set; } = -1;
        public IReadOnlyList<WheelIcon> Icons => icons;
        public WheelPointer PointerView => pointerView;
        public Canvas Canvas => canvas;
        public string PromptText => prompt.text;
        public float BackdropRadius => backdropRadius;
        public bool Blurred => blurMask.gameObject.activeSelf;
        /// <summary>How far the icons and their labels reach from the middle.</summary>
        public float OuterEdge => Radius + HoveredSize / 2f + LabelBelowIcon;
        /// <summary>The cursor is hidden and held still while the ring is open.</summary>
        public bool CursorHidden => cursorHeld;

        /*
         * Opens with count slots. wide: the PDA's ring, wider so it sits clear of the item grid's
         * middle. catchClicks: take the clicks around it. sortOver: the canvases to draw above (none:
         * sort with the parent's canvas). startAt: the ring position the pointer starts towards.
         */
        public void Open(MonoBehaviour host, int count, bool wide, bool catchClicks, int startAt, params Component[] sortOver)
        {
            Count = Mathf.Min(count, icons.Count);
            Radius = WheelGeometry.Radius(Count, IconSize * Spread, wide ? 230f : 150f);
            // Never wider than the screen leaves room for, with the prompt under it (the PDA's 20 slots
            // ran off the bottom); the icons still sit apart at the smallest radius that allows.
            Radius = Mathf.Max(WheelGeometry.Radius(Count, IconSize * 1.05f, 150f), Mathf.Min(Radius, MaxRadius()));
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
            SetBackdropRadius(OuterEdge + BackdropPadding);
            prompt.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 900f);
            name.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Radius * 1.4f);
            SetPromptBelow(OuterEdge);
            catcher.gameObject.SetActive(catchClicks);
            SetName("");
            SetCentreItem(null);

            // Starts towards the equipped item, half way out, so opening and letting go changes nothing.
            Pointer = startAt >= 0 && startAt < Count ? ToVector(WheelGeometry.Position(startAt, Count, Radius)) * 0.5f : Vector2.zero;
            Hovered = -1;
            Aimed = false;
            StickHeld = false;
            stick.Reset();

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

        // Half the canvas height, less the prompt, the hovered icon, the backdrop's edge and the helmet's
        // frame along the bottom of the screen, which covered the PDA wheel's prompt at 20 slots.
        private float MaxRadius()
        {
            Canvas rootCanvas = Root.parent != null ? Root.parent.GetComponentInParent<Canvas>()?.rootCanvas : null;
            float half = rootCanvas != null ? ((RectTransform)rootCanvas.transform).rect.height / 2f : 540f;
            return half - (HoveredSize / 2f + LabelBelowIcon + BackdropPadding + 34f + 145f);
        }

        public void Close()
        {
            HoldCursor(false);
            pointerView.Hide();
            Root.gameObject.SetActive(false);
            Hovered = -1;
        }

        /// <summary>Kept for the owners' LateUpdate; the game's own cursor lock keeps the cursor hidden.</summary>
        public void LateUpdate()
        {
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

        /// <summary>The ring belongs to a screen of its own (the overlay), which puts the cursor back itself as it closes.</summary>
        public bool UiOwner { get; set; }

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
            SetNameAt(show ? -(CentreSize / 2f + 20f) : 0f);
        }

        public bool CentreShown => centre.Active;

        // ------------------------------------------------------------------------------------ content

        public void SetIcon(int index, InventoryItem item, string label)
        {
            if (index < 0 || index >= Count)
            {
                return;
            }
            WheelIcon icon = icons[index];
            icon.SetItem(item);
            if (icon.label != null)
            {
                bool show = !string.IsNullOrEmpty(label);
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

        public void SetPrompt(string text)
        {
            if (prompt.text != text)
            {
                prompt.text = text;
            }
        }

        /// <summary>Puts the prompt just below distance from the middle.</summary>
        public void SetPromptBelow(float distance) => prompt.rectTransform.anchoredPosition = new Vector2(0f, -(distance + 34f));

        public void SetNameAt(float y) => name.rectTransform.anchoredPosition = new Vector2(0f, y);

        public void SetBackdropRadius(float radius)
        {
            backdropRadius = radius;
            // Solid out to radius; its last few pixels fade so the edge is not jagged.
            float size = (radius + DiscFeather) * 2f;
            dark.rectTransform.sizeDelta = new Vector2(size, size);
            blurMask.sizeDelta = new Vector2(size, size);
            blurTint.rectTransform.sizeDelta = new Vector2(size, size);
        }

        // ------------------------------------------------------------------------------------ pointing

        /// <summary>Points at ring position index, as the D-pad or a test does.</summary>
        public void PointAt(int index)
        {
            if (index >= 0 && index < Count)
            {
                Pointer = ToVector(WheelGeometry.Position(index, Count, Radius));
                Aimed = true;
            }
        }

        public void SetPointer(Vector2 position)
        {
            Pointer = position;
            Aimed = true;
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
            if (WheelInput.Gamepad && stick.Update(raw.x, raw.y, WheelInput.StickDeadZone, Time.unscaledTime))
            {
                Pointer = new Vector2(stick.Direction.x, stick.Direction.y) * Radius;
                moved = true;
            }
            else
            {
                Vector2 delta = WheelInput.PointerDelta() * MouseScale;
                if (delta != Vector2.zero)
                {
                    var (x, y) = WheelGeometry.MovePointer(Pointer.x, Pointer.y, delta.x, delta.y, Radius);
                    Pointer = new Vector2(x, y);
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

        public void UpdateHovered()
        {
            Hovered = WheelGeometry.StickyIndexAt(Pointer.x, Pointer.y, Count, Radius * MouseDeadZone, Hovered);
        }

        /*
         * Draws the ring: the hovered icon bigger with its ring, the equipped one and the hovered one at
         * full strength, the others a little faded and empty slots dimmer still; and the pointer.
         */
        public void Draw(int current, System.Func<int, bool> isEmpty)
        {
            if (!iconsShown)
            {
                return;
            }
            for (int i = 0; i < Count; i++)
            {
                WheelIcon icon = icons[i];
                bool hovered = i == Hovered;
                icon.SetRing(hovered);
                icon.SetSize(hovered ? HoveredSize : IconSize);
                float alpha = hovered || i == current ? 1f : 0.7f;
                if (!hovered && isEmpty(i))
                {
                    alpha = 0.45f;
                }
                icon.SetAlpha(alpha);
            }
            if (Hovered >= 0)
            {
                pointerView.Show(Pointer, Hovered, Count, Radius, IconSize, HoveredSize);
            }
            else
            {
                pointerView.Hide();
            }
        }

        public (float x, float y) Position(int index) => WheelGeometry.Position(index, Count, Radius);

        private static Vector2 ToVector((float x, float y) p) => new(p.x, p.y);

        // ------------------------------------------------------------------------------------ sorting

        /*
         * Sorts the ring above every canvas under the given components (the HUD and its compass
         * markers, or the PDA), by sorting layer first and order second; with none, with its parent's.
         */
        private void SortOver(Component[] over)
        {
            var others = (over ?? new Component[0]).Where(c => c != null).ToList();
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
            discSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            discSprite.name = "QuickSlotsPlusDisc";
            return discSprite;
        }
    }
}
