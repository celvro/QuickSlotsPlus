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
        private bool shownEmpty;
        private float size;

        public WheelIcon(Transform parent, uGUI_QuickSlots bar, string name, bool withLabel)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            root = (RectTransform)go.transform;
            RectTransformExtensions.SetParams(root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), parent);

            var ringObject = new GameObject("Ring", typeof(RectTransform));
            ringObject.layer = go.layer;
            ring = ringObject.AddComponent<Image>();
            ring.sprite = bar.spriteSelected;
            ring.raycastTarget = false;
            RectTransformExtensions.SetParams(ring.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), root);
            ring.enabled = false;

            var iconObject = new GameObject("Icon", typeof(RectTransform));
            iconObject.layer = go.layer;
            icon = iconObject.AddComponent<uGUI_ItemIcon>();
            icon.Init(null, root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            GameCompat.SetBackground(icon, bar.spriteNormal);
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

        /// <summary>How far an icon of this size's label reaches below the icon's round edge, in px.</summary>
        public static float LabelOverhang(float size)
        {
            float scale = size / 60f;
            float fontSize = 20f * Mathf.Clamp(scale, 0.7f, 1.6f);
            return Mathf.Max(0f, 38f * scale + fontSize * 0.6f - size / 2f);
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
            ring.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 74f * scale);
            ring.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 74f * scale);
            if (label != null)
            {
                // Under the icon, sized with it; the classic bar's label offsets are for its row of slots.
                label.fontSize = 20f * Mathf.Clamp(scale, 0.7f, 1.6f);
                label.rectTransform.anchoredPosition = new Vector2(0f, -38f * scale);
            }
        }

        public float Size => size;

        public void SetPosition(float x, float y) => root.anchoredPosition = new Vector2(x, y);

        public void SetItem(InventoryItem item)
        {
            TechType techType = item != null ? item.techType : TechType.None;
            if (techType != shown || shownEmpty != (item == null))
            {
                shown = techType;
                shownEmpty = item == null;
                GameCompat.SetForeground(icon, techType);
            }
            icon.SetBarValue(item != null ? TooltipFactory.GetBarValue(item) : -1f);
        }

        public void SetRing(bool on) => ring.enabled = on;

        public void SetLabel(string text)
        {
            if (label != null && label.text != text)
            {
                label.text = text;
            }
        }

        public void SetAlpha(float alpha) => icon.SetAlpha(alpha, alpha, alpha);
    }
}
