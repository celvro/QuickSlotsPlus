using QuickSlotsPlus.Core;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Utility
{
    /*
     * The glow in the hovered item's cone (ConeGlow has the rules): from the dead zone's edge out as
     * far as the pointer is out along the sector's centre line, brightest on that line and at its front.
     *
     * Drawn as its own mesh: a band of quads across the cone (Angular) and along it (Radial), each
     * vertex coloured by ConeGlow.Alpha, so there is no texture to scale out of shape.
     */
    internal sealed class WheelCone : MaskableGraphic
    {
        private const int Angular = 24;
        private const int Radial = 10;

        /// <summary>The cone's centre line, in degrees as WheelGeometry gives them.</summary>
        public float Centre { get; private set; }
        public float HalfWidth { get; private set; }
        public float Inner { get; private set; }
        public float Outer { get; private set; }

        public void Set(float centre, float halfWidth, float inner, float outer)
        {
            Centre = centre;
            HalfWidth = halfWidth;
            Inner = inner;
            Outer = Mathf.Max(inner, outer);
            SetVerticesDirty();
        }

        /// <summary>How bright the glow is drawn at angle and distance from the middle (0 outside it).</summary>
        public float AlphaAt(float angle, float distance)
        {
            float length = Outer - Inner;
            if (length < 1f || HalfWidth <= 0f)
            {
                return 0f;
            }
            float across = (Mathf.DeltaAngle(Centre, angle) + HalfWidth) / (2f * HalfWidth);
            return color.a * ConeGlow.Alpha(across, (distance - Inner) / length);
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            float length = Outer - Inner;
            if (length < 1f || HalfWidth <= 0f)
            {
                return;
            }
            Color tint = color;
            for (int r = 0; r <= Radial; r++)
            {
                float along = (float)r / Radial;
                float distance = Inner + along * length;
                for (int a = 0; a <= Angular; a++)
                {
                    float across = (float)a / Angular;
                    float angle = Centre - HalfWidth + across * 2f * HalfWidth;
                    float radians = angle * Mathf.Deg2Rad;
                    var position = new Vector3(Mathf.Cos(radians) * distance, Mathf.Sin(radians) * distance);
                    vh.AddVert(position, new Color(tint.r, tint.g, tint.b, tint.a * ConeGlow.Alpha(across, along)), Vector2.zero);
                }
            }
            int row = Angular + 1;
            for (int r = 0; r < Radial; r++)
            {
                for (int a = 0; a < Angular; a++)
                {
                    int i = r * row + a;
                    vh.AddTriangle(i, i + row, i + row + 1);
                    vh.AddTriangle(i, i + row + 1, i + 1);
                }
            }
        }
    }
}
