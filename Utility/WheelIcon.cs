using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Utility
{
    /*
     * One display-only quick slot icon for the item wheel mode: the game's own uGUI_ItemIcon with the
     * quickbar's round background, an optional selection ring behind it and an optional label under it.
     * It has no icon manager and takes no clicks; the wheel and the overlay do their own hit tests.
     */
    internal sealed class WheelIcon
    {
        public readonly RectTransform root;
        private readonly uGUI_ItemIcon icon;
        private readonly Image ring;
        public readonly TextMeshProUGUI label;
        private TechType shown = TechType.None;

        // The charge bar, read again at most BarEvery seconds: GetBarValue looks up up to three components.
        private const float BarEvery = 0.25f;
        private InventoryItem barItem;
        private float barValue = float.NaN, barReadAt;

        private float alpha = 1f;
        private float size;

        // A reserved slot's item drawn faint and grey (SetItem's faint), and the pin on a reserved slot.
        private const float FaintAlpha = 0.28f;
        private bool faintShown;
        private Image pin;

        public WheelIcon(Transform parent, uGUI_QuickSlots bar, string name, bool withLabel, bool withBackground = true)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            root = (RectTransform)go.transform;
            RectTransformExtensions.SetParams(root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), parent);

            var ringObject = new GameObject("Ring", typeof(RectTransform));
            ringObject.layer = go.layer;
            ring = ringObject.AddComponent<Image>();
            // Drawn here rather than the bar's selection sprite, whose art sits a few pixels off its centre.
            ring.sprite = RingSprite();
            ring.color = new Color(0.92f, 0.98f, 1f, 0.95f);
            ring.raycastTarget = false;
            RectTransformExtensions.SetParams(ring.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), root);
            ring.enabled = false;

            var iconObject = new GameObject("Icon", typeof(RectTransform));
            iconObject.layer = go.layer;
            icon = iconObject.AddComponent<uGUI_ItemIcon>();
            icon.Init(null, root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            icon.SetBackgroundSprite(withBackground ? bar.spriteNormal : null);
            icon.SetBackgroundBlending(Blending.Additive);
            icon.raycastTarget = false;

            if (withLabel)
            {
                label = LabelUtil.NewText(root, "Label", 20f);
            }
        }

        public bool Active
        {
            get => root.gameObject.activeSelf;
            set
            {
                if (root.gameObject.activeSelf != value)
                {
                    root.gameObject.SetActive(value);
                }
            }
        }

        public void SetSize(float newSize)
        {
            if (Mathf.Approximately(size, newSize))
            {
                return;
            }
            size = newSize;
            // The quickbar's icons are 58 px on a 60 px background, with a 66 px "active" area.
            float scale = newSize / 60f;
            icon.SetActiveSize(66f * scale, 66f * scale);
            icon.SetForegroundSize(58f * scale, 58f * scale);
            icon.SetBackgroundSize(60f * scale, 60f * scale);
            icon.SetBarSize(new Vector2(60f * scale, 60f * scale));
            icon.SetBarRadius(30f * scale);
            PlacePin();
            ring.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 74f * scale);
            ring.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 74f * scale);
            if (label != null)
            {
                // Under the icon, sized with it; the classic bar's label offsets are for its row of slots.
                label.fontSize = 20f * Mathf.Clamp(scale, 0.7f, 1.6f);
                label.rectTransform.anchoredPosition = new Vector2(0f, -38f * scale);
            }
        }


        public void SetPosition(float x, float y) => root.anchoredPosition = new Vector2(x, y);

        /// <summary>Shows item, or with none, faint (a reserved slot's item) faint and grey.</summary>
        public void SetItem(InventoryItem item, TechType faint = TechType.None)
        {
            TechType techType = item != null ? item.techType : faint;
            if (techType != shown)
            {
                shown = techType;
                icon.SetForegroundSprite(techType != TechType.None ? SpriteManager.Get(techType) : null);
            }
            bool isFaint = item == null && faint != TechType.None;
            if (isFaint != faintShown)
            {
                faintShown = isFaint;
                icon.SetForegroundChroma(isFaint ? 0f : 1f);
                icon.SetForegroundAlpha(isFaint ? alpha * FaintAlpha : alpha);
            }
            if (item != barItem || Time.unscaledTime - barReadAt >= BarEvery)
            {
                barItem = item;
                barReadAt = Time.unscaledTime;
                float value = item != null ? TooltipFactory.GetBarValue(item) : -1f;
                if (value != barValue)
                {
                    barValue = value;
                    icon.SetBarValue(value);
                }
            }
        }

        public void SetRing(bool on) => ring.enabled = on;

        /// <summary>Whether the item is shown faint and grey (for the self-test).</summary>
        internal bool Faint => faintShown;

        /// <summary>What the pin in the top right corner shows: nothing, the grey hint that Pin would pin the item, or green, pinned.</summary>
        internal enum PinMark { None, Hint, Pinned }

        internal static readonly Color PinnedColor = new(0.45f, 1f, 0.42f, 1f);
        private static readonly Color HintColor = new(0.82f, 0.84f, 0.86f, 0.85f);

        /// <summary>The pin shown now (for the self-test).</summary>
        internal PinMark Pin { get; private set; }

        /// <summary>Whether the green pin shows (for the self-test).</summary>
        internal bool Pinned => Pin == PinMark.Pinned;

        /// <summary>The pin in the top right corner, where the game puts its pinned recipe's.</summary>
        public void SetPin(PinMark mark)
        {
            if (mark == Pin && (pin != null || mark == PinMark.None))
            {
                return;
            }
            Pin = mark;
            if (pin == null)
            {
                var pinObject = new GameObject("Pin", typeof(RectTransform));
                pinObject.layer = root.gameObject.layer;
                pin = pinObject.AddComponent<Image>();
                pin.sprite = PinSprite.Get();
                pin.raycastTarget = false;
                RectTransformExtensions.SetParams(pin.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), root);
                PlacePin();
            }
            pin.enabled = mark != PinMark.None;
            pin.color = mark == PinMark.Pinned ? PinnedColor : HintColor;
            pin.canvasRenderer.SetAlpha(alpha);
        }

        private void PlacePin()
        {
            if (pin == null)
            {
                return;
            }
            float scale = (size > 0f ? size : 60f) / 60f;
            pin.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 22f * scale);
            pin.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 22f * scale);
            pin.rectTransform.anchoredPosition = new Vector2(22f * scale, 22f * scale);
            pin.transform.SetAsLastSibling();
        }

        private static Sprite ringSprite;

        // A thin, evenly lit, anti-aliased circle: 3 px wide at the 128 px texture size, faintly glowing inward.
        private static Sprite RingSprite()
        {
            if (ringSprite != null)
            {
                return ringSprite;
            }
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "QuickSlotsPlusRing" };
            var pixels = new Color32[size * size];
            float centre = size / 2f, outer = size / 2f - 1f, width = 3.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x + 0.5f - centre) * (x + 0.5f - centre) + (y + 0.5f - centre) * (y + 0.5f - centre));
                    float line = Mathf.Clamp01(outer - d + 0.5f) * Mathf.Clamp01(d - (outer - width) + 0.5f);
                    float glow = d < outer - width ? Mathf.Clamp01(1f - (outer - width - d) / 6f) * 0.25f : 0f;
                    float a = Mathf.Max(line, glow);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            ringSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            ringSprite.name = "QuickSlotsPlusRing";
            return ringSprite;
        }

        public bool RingOn => ring.enabled;

        /*
         * Each drawn part's centre (its rect, and for a sprite the sprite's visible pixels within it)
         * relative to the icon's own centre, for checking the ring, background and item line up.
         */
        public System.Collections.Generic.IEnumerable<(string name, Vector2 offset, Vector2 size)> PartCentres()
        {
            foreach (Graphic graphic in root.GetComponentsInChildren<Graphic>(false))
            {
                // The hotkey label (and the glyphs TMP draws for it) sits under the icon on purpose.
                if (graphic == label || label != null && graphic.transform.IsChildOf(label.transform) || !graphic.enabled)
                {
                    continue;
                }
                RectTransform rt = graphic.rectTransform;
                Rect rect = rt.rect;
                Vector2 centre = rect.center;
                if (graphic is Image image && image.sprite != null)
                {
                    // Uneven transparent padding in a tightly packed sprite moves what is drawn.
                    Vector4 padding = UnityEngine.Sprites.DataUtility.GetPadding(image.sprite);
                    Vector2 spriteSize = image.sprite.rect.size;
                    if (spriteSize.x > 0f && spriteSize.y > 0f)
                    {
                        centre += new Vector2((padding.x - padding.z) / spriteSize.x * rect.width, (padding.y - padding.w) / spriteSize.y * rect.height) / 2f;
                    }
                }
                Vector3 world = rt.TransformPoint(centre);
                Vector2 local = root.InverseTransformPoint(world);
                yield return (graphic.name + (graphic is Image i2 && i2.sprite != null ? "(" + i2.sprite.name + " " + i2.sprite.rect.size + " pad " + UnityEngine.Sprites.DataUtility.GetPadding(i2.sprite) + ")" : ""), local, rect.size);
            }
        }

        public void SetLabel(string text)
        {
            if (label != null && label.text != text)
            {
                label.text = text;
            }
        }

        public void SetAlpha(float value)
        {
            // uGUI_ItemIcon.SetAlpha recolours its graphics without a check, which dirties the canvas.
            if (value != alpha)
            {
                alpha = value;
                icon.SetAlpha(value, value, value);
                if (faintShown)
                {
                    icon.SetForegroundAlpha(value * FaintAlpha);
                }
                if (pin != null)
                {
                    pin.canvasRenderer.SetAlpha(value);
                }
            }
        }
    }
}
