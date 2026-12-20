using QuickSlotsPlus.Core;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Utility
{
    /*
     * An arrow from the middle of the item wheel or the overlay ring towards where the stick (or the
     * mouse) points: a shaft and a two-stroke head, plain UI rectangles so it needs no sprite.
     */
    internal sealed class WheelArrow
    {
        private static readonly Color Colour = new(0.65f, 0.95f, 1f, 0.9f);
        private const float Thickness = 5f;
        private const float HeadLength = 18f;

        private readonly RectTransform root;
        private readonly RectTransform shaft;
        private readonly RectTransform headLeft;
        private readonly RectTransform headRight;

        public WheelArrow(Transform parent)
        {
            var go = new GameObject("Arrow", typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            root = (RectTransform)go.transform;
            RectTransformExtensions.SetParams(root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), parent);
            root.pivot = new Vector2(0f, 0.5f);
            shaft = Bar(root, "Shaft");
            headLeft = Bar(root, "HeadLeft");
            headRight = Bar(root, "HeadRight");
            go.SetActive(false);
        }

        private static RectTransform Bar(RectTransform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var image = go.AddComponent<Image>();
            image.color = Colour;
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
            return rect;
        }

        public bool Visible => root.gameObject.activeSelf;

        public float Angle { get; private set; }

        public void Hide()
        {
            if (root.gameObject.activeSelf)
            {
                root.gameObject.SetActive(false);
            }
        }

        /// <summary>Points from start to end distance out from the centre, towards (x, y).</summary>
        public void Point(float x, float y, float start, float end)
        {
            if (x * x + y * y < 1e-6f || end <= start)
            {
                Hide();
                return;
            }
            Angle = WheelRules.ArrowAngle(x, y);
            if (!root.gameObject.activeSelf)
            {
                root.gameObject.SetActive(true);
            }
            root.localRotation = Quaternion.Euler(0f, 0f, Angle);
            float length = end - start;
            Place(shaft, start, 0f, length, Thickness, 0f);
            // The two strokes of the head meet at the tip, 40 degrees either side of the shaft.
            Place(headLeft, end - HeadLength * 0.766f, HeadLength * 0.643f, HeadLength, Thickness, -40f);
            Place(headRight, end - HeadLength * 0.766f, -HeadLength * 0.643f, HeadLength, Thickness, 40f);
        }

        private static void Place(RectTransform rect, float x, float y, float length, float thickness, float rotation)
        {
            rect.pivot = new Vector2(0f, 0.5f);
            rect.sizeDelta = new Vector2(length, thickness);
            rect.anchoredPosition = new Vector2(x, y);
            rect.localRotation = Quaternion.Euler(0f, 0f, rotation);
        }
    }
}
