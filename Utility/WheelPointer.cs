using System.Linq;
using QuickSlotsPlus.Core;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Utility
{
    /*
     * What the item wheel and the overlay ring show of where the stick or mouse points: the PDA tab
     * bar's selection marker on a circle inside the ring, at exactly the pointer's angle (no easing,
     * no snapping), and two faint lines at the edges of the hovered item's sector that set it apart
     * from the others.
     */
    internal sealed class WheelPointer
    {
        private static readonly Color MarkerColour = new(0.75f, 0.97f, 1f, 0.95f);
        private static readonly Color LineColour = new(0.75f, 0.97f, 1f, 0.22f);
        private const float LineThickness = 2f;
        /// <summary>The gap between the marker and the inner edge of the hovered icon, on every wheel.</summary>
        internal const float MarkerGap = 12f;
        private static readonly Vector2 MarkerSize = new Vector2(28f, 19f) * 1.2f;

        /// <summary>From the hovered icon's inner edge to the marker's centre.</summary>
        internal static float MarkerEdgeGap => MarkerGap + MarkerSize.y / 2f;
        private static Sprite markerSprite;
        private static bool markerSearched;

        private readonly RectTransform root;
        private readonly Image marker;
        private readonly RectTransform[] edges = new RectTransform[2];

        public WheelPointer(Transform parent)
        {
            var go = new GameObject("Pointer", typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            root = (RectTransform)go.transform;
            RectTransformExtensions.SetParams(root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), parent);
            root.SetAsFirstSibling();
            for (int i = 0; i < edges.Length; i++)
            {
                Image line = NewImage("Edge" + i);
                line.color = LineColour;
                line.rectTransform.pivot = new Vector2(0f, 0.5f);
                edges[i] = line.rectTransform;
            }
            marker = NewImage("Marker");
            marker.sprite = MarkerSprite();
            marker.color = MarkerColour;
            go.SetActive(false);
        }

        private Image NewImage(string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = root.gameObject.layer;
            var image = go.AddComponent<Image>();
            image.raycastTarget = false;
            RectTransformExtensions.SetParams(image.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), root);
            return image;
        }

        public bool Visible => root.gameObject.activeSelf;

        /// <summary>The marker's angle, in degrees as WheelRules.ArrowAngle gives them.</summary>
        public float Angle { get; private set; }

        /// <summary>The angles of the two sector lines, or NaN while there are none.</summary>
        public (float first, float second) EdgeAngles { get; private set; } = (float.NaN, float.NaN);

        public void Hide()
        {
            if (root.gameObject.activeSelf)
            {
                root.gameObject.SetActive(false);
            }
        }

        /*
         * pointer: where the stick or mouse points, from the middle. hovered and count: the hovered
         * item's index on a ring of count items of iconSize at radius.
         */
        /// <summary>From the middle to the marker's centre, set by the last Show.</summary>
        public float MarkerDistance { get; private set; }

        // hoveredSize: how big the hovered icon is drawn, so the marker keeps MarkerGap from its edge.
        public void Show(Vector2 pointer, int hovered, int count, float radius, float iconSize, float hoveredSize)
        {
            if (!root.gameObject.activeSelf)
            {
                root.gameObject.SetActive(true);
            }
            Angle = WheelRules.ArrowAngle(pointer.x, pointer.y);
            float radians = Angle * Mathf.Deg2Rad;
            Vector2 direction = new(Mathf.Cos(radians), Mathf.Sin(radians));
            marker.rectTransform.sizeDelta = MarkerSize;
            MarkerDistance = radius - hoveredSize / 2f - MarkerGap - MarkerSize.y / 2f;
            marker.rectTransform.anchoredPosition = direction * MarkerDistance;
            // The tab marker points up at its tab; here it points out at the ring.
            marker.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Angle - 90f);

            bool lines = count >= 2 && hovered >= 0;
            var (a, b) = lines ? WheelGeometry.SectorEdges(hovered, count) : (float.NaN, float.NaN);
            EdgeAngles = (a, b);
            PlaceEdge(edges[0], a, radius, iconSize);
            PlaceEdge(edges[1], b, radius, iconSize);
        }

        private static void PlaceEdge(RectTransform edge, float angle, float radius, float iconSize)
        {
            bool on = !float.IsNaN(angle);
            if (edge.gameObject.activeSelf != on)
            {
                edge.gameObject.SetActive(on);
            }
            if (!on)
            {
                return;
            }
            float inner = radius - iconSize * 0.6f, outer = radius + iconSize * 0.6f;
            float radians = angle * Mathf.Deg2Rad;
            edge.anchoredPosition = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * inner;
            edge.sizeDelta = new Vector2(outer - inner, LineThickness);
            edge.localRotation = Quaternion.Euler(0f, 0f, angle);
        }

        // The PDA tab bar's selection marker (Toolbar/SelectionMarker); a plain bar if it isn't loaded.
        private static Sprite MarkerSprite()
        {
            if (!markerSearched)
            {
                markerSearched = true;
                markerSprite = Resources.FindObjectsOfTypeAll<Sprite>().FirstOrDefault(s => s.name == "TabSelectionMarker");
            }
            return markerSprite;
        }
    }
}
