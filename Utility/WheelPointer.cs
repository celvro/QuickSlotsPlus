using QuickSlotsPlus.Core;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Utility
{
    /*
     * What every wheel shows of where the stick or mouse points: a glow filling the hovered item's
     * cone (WheelCone, ConeGlow) from the dead zone's edge out as far as the pointer is out along the
     * sector's centre line, to the backdrop's edge at the furthest; and two faint lines at the edges
     * of the hovered item's sector that set it apart from the others.
     */
    internal sealed class WheelPointer
    {
        private static readonly Color GlowColour = new(0.3f, 0.78f, 1f, 1f);
        private static readonly Color LineColour = new(0.75f, 0.97f, 1f, 0.22f);
        private const float LineThickness = 2f;

        private readonly RectTransform root;
        private readonly WheelCone cone;
        private readonly RectTransform[] edges = new RectTransform[2];

        public WheelPointer(Transform parent)
        {
            var go = new GameObject("Pointer", typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            root = (RectTransform)go.transform;
            RectTransformExtensions.SetParams(root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), parent);
            root.SetAsFirstSibling();

            var coneObject = new GameObject("Glow", typeof(RectTransform));
            coneObject.layer = go.layer;
            cone = coneObject.AddComponent<WheelCone>();
            cone.raycastTarget = false;
            cone.color = GlowColour;
            RectTransformExtensions.SetParams(cone.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), root);

            for (int i = 0; i < edges.Length; i++)
            {
                Image line = WheelRing.NewImage("Edge" + i, root);
                line.color = LineColour;
                line.rectTransform.pivot = new Vector2(0f, 0.5f);
                edges[i] = line.rectTransform;
            }
            go.SetActive(false);
        }

        public bool Visible => root.gameObject.activeSelf;
        public WheelCone Cone => cone;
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
         * hovered and count: the hovered item's index on a ring of count items of iconSize at radius;
         * distance: how far out the pointer is for the glow; backdropRadius: where the glow ends at the
         * furthest.
         */
        public void Show(int hovered, int count, float radius, float distance, float backdropRadius, float iconSize)
        {
            if (!root.gameObject.activeSelf)
            {
                root.gameObject.SetActive(true);
            }
            cone.Set(WheelGeometry.AngleOf(hovered, count), ConeGlow.HalfWidth(count), RingLayout.DeadZone(radius),
                ConeGlow.Reach(distance, radius, backdropRadius));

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
    }
}
