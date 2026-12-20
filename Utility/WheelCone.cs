using QuickSlotsPlus.Core;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Utility
{
    /*
     * The pointer's glow (ConeGlow has the rules): either the hovered item's cone, from the dead
     * zone's edge to the backdrop's, or the centre disc the dead zone's size; lit from one spot in
     * it, the emitter, nearest the pointer, and fading out within half its length from there.
     *
     * Drawn as its own mesh: a band of quads across the shape (angular) and along it (Radial), each
     * vertex coloured by ConeGlow.Alpha, so there is no texture to scale out of shape. GlowRipple rolls
     * through it: the mesh is refilled each frame it shows, a few hundred vertices.
     */
    internal sealed class WheelCone : MaskableGraphic
    {
        private const int ConeAngular = 24;
        private const int ConeRadial = 16;
        // The disc is small (the dead zone): fewer rows, more lines round it.
        private const int DiscAngular = 32;
        private const int DiscRadial = 8;

        /// <summary>The shape's centre line, in degrees as WheelGeometry gives them (the disc's is 90).</summary>
        public float Centre { get; private set; }
        /// <summary>Degrees either side of the centre line; 180 for the disc.</summary>
        public float HalfWidth { get; private set; }
        public float Inner { get; private set; }
        public float Outer { get; private set; }
        /// <summary>The whole centre disc rather than a cone.</summary>
        public bool Disc { get; private set; }
        /// <summary>Where the light comes from, from the middle.</summary>
        public Vector2 Emitter { get; private set; }
        public float EmitterDistance => Emitter.magnitude;
        /// <summary>The length the light's reach is measured against: the cone's own, and the cone's for the disc too, so both glows are the same size.</summary>
        public float LightLength { get; private set; }
        /// <summary>The ripple's clock (unscaled seconds), so it keeps moving while the game is paused.</summary>
        public float RippleTime { get; private set; }
        /// <summary>Whether the ripple moves; the self-test stops it to check the glow's shape.</summary>
        internal static bool Rippling = true;

        private void LateUpdate()
        {
            if (Rippling)
            {
                RippleTime = Time.unscaledTime;
                SetVerticesDirty();
            }
        }

        /// <summary>Fills vh as the canvas would, for the self-test's timing.</summary>
        internal void FillForTest(VertexHelper vh) => OnPopulateMesh(vh);

        /// <summary>A cone round centre (degrees), from inner to outer px out, lit from emitterAngle and emitterDistance.</summary>
        public void SetCone(float centre, float halfWidth, float inner, float outer, float emitterAngle, float emitterDistance)
        {
            Set(false, centre, halfWidth, inner, outer, Point(emitterAngle, emitterDistance), outer - inner);
        }

        /// <summary>The disc of radius round the middle, lit from emitter with a light as big as a cone lightLength long.</summary>
        public void SetDisc(float radius, Vector2 emitter, float lightLength)
        {
            Set(true, 90f, 180f, 0f, radius, emitter, lightLength);
        }

        private void Set(bool disc, float centre, float halfWidth, float inner, float outer, Vector2 emitter, float lightLength)
        {
            outer = Mathf.Max(inner, outer);
            if (disc == Disc && centre == Centre && halfWidth == HalfWidth && inner == Inner && outer == Outer && emitter == Emitter && lightLength == LightLength)
            {
                return;
            }
            Disc = disc;
            Centre = centre;
            HalfWidth = halfWidth;
            Inner = inner;
            Outer = outer;
            Emitter = emitter;
            LightLength = lightLength;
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
            return color.a * AlphaOf(Mathf.DeltaAngle(Centre, angle), distance, length);
        }

        private float AlphaOf(float off, float distance, float length)
        {
            // The disc has no sides, and no inner end: its middle is lit like the rest.
            float fromSide = Disc ? float.MaxValue : ConeGlow.FromSide(off, HalfWidth, distance);
            float fromEnd = Disc ? Outer - distance : Mathf.Min(distance - Inner, Outer - distance);
            Vector2 point = Point(Centre + off, distance);
            float alpha = ConeGlow.Alpha(fromSide, fromEnd, Vector2.Distance(point, Emitter), LightLength);
            return Rippling && alpha > 0f ? alpha * GlowRipple.At(point.x, point.y, RippleTime) : alpha;
        }

        // Per line out from the middle, worked out once per fill: its angle off the centre line, its
        // direction and the ripple's bend along it.
        private readonly float[] lineOff = new float[DiscAngular + 1];
        private readonly Vector2[] lineDirection = new Vector2[DiscAngular + 1];
        private readonly float[] lineFirst = new float[DiscAngular + 1];
        private readonly float[] lineSecond = new float[DiscAngular + 1];

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            float length = Outer - Inner;
            if (length < 1f || HalfWidth <= 0f)
            {
                return;
            }
            int angular = Disc ? DiscAngular : ConeAngular;
            int radial = Disc ? DiscRadial : ConeRadial;
            for (int a = 0; a <= angular; a++)
            {
                float off = -HalfWidth + 2f * HalfWidth * a / angular;
                float radians = (Centre + off) * Mathf.Deg2Rad;
                lineOff[a] = off;
                lineDirection[a] = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
                (lineFirst[a], lineSecond[a]) = Rippling ? GlowRipple.Wobbles(radians, RippleTime) : (0f, 0f);
            }
            Color32 tint = color;
            for (int r = 0; r <= radial; r++)
            {
                float distance = Inner + length * r / radial;
                float fromEnd = Disc ? Outer - distance : Mathf.Min(distance - Inner, Outer - distance);
                for (int a = 0; a <= angular; a++)
                {
                    Vector2 point = lineDirection[a] * distance;
                    float fromSide = Disc ? float.MaxValue : ConeGlow.FromSide(lineOff[a], HalfWidth, distance);
                    float alpha = ConeGlow.Alpha(fromSide, fromEnd, Vector2.Distance(point, Emitter), LightLength);
                    if (Rippling && alpha > 0f)
                    {
                        alpha *= GlowRipple.At(distance, RippleTime, lineFirst[a], lineSecond[a]);
                    }
                    tint.a = (byte)(color.a * alpha * 255f);
                    vh.AddVert(point, tint, Vector2.zero);
                }
            }
            int row = angular + 1;
            for (int r = 0; r < radial; r++)
            {
                for (int a = 0; a < angular; a++)
                {
                    int i = r * row + a;
                    vh.AddTriangle(i, i + row, i + row + 1);
                    vh.AddTriangle(i, i + row + 1, i + 1);
                }
            }
        }

        private static Vector2 Point(float angle, float distance)
        {
            float radians = angle * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * distance;
        }
    }
}
