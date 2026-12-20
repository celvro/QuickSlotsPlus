using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Utility
{
    /*
     * A thin circle round the middle: the edge of the wheel's dead zone, drawn like the sector lines,
     * so the pointer's way into the centre circle shows before it crosses it. Its own mesh, a band of
     * quads round the circle, so it stays the same thickness at any size.
     */
    internal sealed class WheelCircleLine : MaskableGraphic
    {
        private const int Segments = 64;

        public float Radius { get; private set; }
        public float Thickness { get; private set; }

        public void Set(float radius, float thickness)
        {
            if (radius == Radius && thickness == Thickness)
            {
                return;
            }
            Radius = radius;
            Thickness = thickness;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (Radius <= Thickness)
            {
                return;
            }
            float inner = Radius - Thickness / 2f, outer = Radius + Thickness / 2f;
            Color32 tint = color;
            for (int i = 0; i <= Segments; i++)
            {
                float radians = 2f * Mathf.PI * i / Segments;
                var direction = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
                vh.AddVert(direction * inner, tint, Vector2.zero);
                vh.AddVert(direction * outer, tint, Vector2.zero);
                if (i > 0)
                {
                    int v = i * 2;
                    vh.AddTriangle(v - 2, v - 1, v + 1);
                    vh.AddTriangle(v - 2, v + 1, v);
                }
            }
        }
    }
}
