using QuickSlotsPlus.Core;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Utility
{
    /*
     * What every wheel shows of where the stick or mouse points: a glow in the hovered item's cone
     * (WheelCone, ConeGlow), from the dead zone's edge to the backdrop's, lit from the spot in it
     * nearest the pointer; and two faint lines at the edges of the hovered item's sector that set it
     * apart from the others. With nothing hovered, the pointer in the middle, the same glow shows in
     * a disc the dead zone's size instead, from where the pointer is in it. A faint circle like the
     * sector lines marks the dead zone's edge, so it shows before the pointer crosses it.
     */
    internal sealed class WheelPointer
    {
        private static readonly Color GlowColour = new(0.3f, 0.78f, 1f, 0.8f);
        private static readonly Color LineColour = new(0.75f, 0.97f, 1f, 0.22f);
        private const float LineThickness = 2f;

        private readonly RectTransform root;
        private readonly WheelCone cone;
        private readonly WheelCone centre;
        private readonly WheelCircleLine divider;
        private readonly RectTransform[] edges = new RectTransform[2];

        public WheelPointer(Transform parent)
        {
            var go = new GameObject("Pointer", typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            root = (RectTransform)go.transform;
            RectTransformExtensions.SetParams(root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), parent);
            root.SetAsFirstSibling();

            cone = NewGlow("Glow", root);
            centre = NewGlow("CentreGlow", root);
            var dividerObject = new GameObject("CentreLine", typeof(RectTransform));
            dividerObject.layer = go.layer;
            divider = dividerObject.AddComponent<WheelCircleLine>();
            divider.raycastTarget = false;
            divider.color = LineColour;
            RectTransformExtensions.SetParams(divider.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), root);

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
        public WheelCone CentreGlow => centre;
        /// <summary>The faint circle at the dead zone's edge.</summary>
        public WheelCircleLine CentreLine => divider;
        public bool ConeShown => Visible && cone.gameObject.activeSelf;
        public bool CentreShown => Visible && centre.gameObject.activeSelf;

        private static WheelCone NewGlow(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            WheelCone glow = go.AddComponent<WheelCone>();
            glow.raycastTarget = false;
            glow.color = GlowColour;
            RectTransformExtensions.SetParams(glow.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), parent);
            return glow;
        }

        private static void SetShown(Component part, bool on)
        {
            if (part.gameObject.activeSelf != on)
            {
                part.gameObject.SetActive(on);
            }
        }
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
         * angle and distance: where the pointer is; backdropRadius: where the cone ends.
         */
        public void Show(int hovered, int count, float radius, float angle, float distance, float backdropRadius, float iconSize)
        {
            SetShown(root, true);
            SetShown(cone, true);
            SetShown(centre, false);
            float line = WheelGeometry.AngleOf(hovered, count), halfWidth = ConeGlow.HalfWidth(count);
            divider.Set(RingLayout.DeadZone(radius), LineThickness);
            cone.SetCone(line, halfWidth, RingLayout.DeadZone(radius), ConeGlow.OuterEnd(backdropRadius),
                ConeGlow.EmitterAngle(angle, line, halfWidth), ConeGlow.Reach(distance, radius, backdropRadius));

            bool lines = count >= 2 && hovered >= 0;
            var (a, b) = lines ? WheelGeometry.SectorEdges(hovered, count) : (float.NaN, float.NaN);
            EdgeAngles = (a, b);
            PlaceEdge(edges[0], a, radius, iconSize);
            PlaceEdge(edges[1], b, radius, iconSize);
        }

        /// <summary>Nothing hovered: the glow in the centre disc of radius deadZone, from pointer, as big as the cone's to backdropRadius.</summary>
        public void ShowCentre(Vector2 pointer, float deadZone, float backdropRadius)
        {
            SetShown(root, true);
            SetShown(cone, false);
            SetShown(centre, true);
            EdgeAngles = (float.NaN, float.NaN);
            PlaceEdge(edges[0], float.NaN, 0f, 0f);
            PlaceEdge(edges[1], float.NaN, 0f, 0f);
            divider.Set(deadZone, LineThickness);
            var (x, y) = ConeGlow.CentreEmitter(pointer.x, pointer.y, deadZone);
            centre.SetDisc(deadZone, new Vector2(x, y), ConeGlow.OuterEnd(backdropRadius) - deadZone);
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
