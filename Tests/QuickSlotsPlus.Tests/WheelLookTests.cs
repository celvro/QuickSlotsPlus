using System;
using QuickSlotsPlus.Core;
using Xunit;

namespace QuickSlotsPlus.Tests
{
    public class RingLayoutTests
    {
        private const float ScreenHalf = 540f;

        private static float NeighbourGap(int count, float radius) => (float)(2 * radius * Math.Sin(Math.PI / count));

        [Theory]
        [InlineData(4)]
        [InlineData(8)]
        [InlineData(12)]
        [InlineData(16)]
        [InlineData(20)]
        public void HoveredIconsNeverTouchTheirNeighbours(int count)
        {
            foreach (bool wide in new[] { false, true })
            {
                float radius = RingLayout.FitRadius(count, wide, ScreenHalf);
                Assert.True(NeighbourGap(count, radius) >= RingLayout.HoveredSize, $"{count} slots, wide {wide}: {NeighbourGap(count, radius)} px apart");
            }
        }

        [Theory]
        [InlineData(4)]
        [InlineData(10)]
        [InlineData(20)]
        public void TheBackdropAndPromptFitOnScreen(int count)
        {
            foreach (bool wide in new[] { false, true })
            {
                float radius = RingLayout.FitRadius(count, wide, ScreenHalf);
                float promptBottom = RingLayout.BackdropRadius(radius) + RingLayout.PromptGap + RingLayout.BottomMargin;
                Assert.True(promptBottom <= ScreenHalf + 0.5f, $"{count} slots, wide {wide}: prompt reaches {promptBottom} px");
            }
        }

        [Fact]
        public void FewSlotsKeepTheMinimumAndThePdaRingIsWider()
        {
            Assert.Equal(RingLayout.MinRadius, RingLayout.FitRadius(4, false, ScreenHalf));
            Assert.Equal(RingLayout.WideMinRadius, RingLayout.FitRadius(4, true, ScreenHalf));
        }

        [Fact]
        public void MoreSlotsSpreadFurtherOut()
        {
            Assert.True(RingLayout.FitRadius(12, false, ScreenHalf) > RingLayout.FitRadius(8, false, ScreenHalf));
        }

        [Fact]
        public void TheBackdropReachesFivePixelsPastTheLabels()
        {
            Assert.Equal(5f, RingLayout.BackdropPadding);
            Assert.Equal(RingLayout.OuterEdge(200f) + 5f, RingLayout.BackdropRadius(200f));
        }

        [Fact]
        public void TheDeadZoneIsAThirdOfTheRingOrLess()
        {
            Assert.InRange(RingLayout.CentreDeadZone, 0.2f, 0.34f);
            Assert.Equal(200f * RingLayout.CentreDeadZone, RingLayout.DeadZone(200f), 3);
        }
    }

    public class ConeGlowTests
    {
        [Fact]
        public void TheConeIsTheSectorButNeverWiderThanFortyDegreesEachSide()
        {
            Assert.Equal(18f, ConeGlow.HalfWidth(10), 3);
            Assert.Equal(ConeGlow.MaxHalfWidth, ConeGlow.HalfWidth(2));
        }

        [Fact]
        public void TheGlowFillsFromTheDeadZoneToTheBackdropsEdge()
        {
            const float radius = 200f, backdrop = 280f;
            float deadZone = RingLayout.DeadZone(radius), edge = backdrop - ConeGlow.EdgeGap;
            Assert.Equal(deadZone, ConeGlow.Reach(deadZone * 0.5f, radius, backdrop), 3);
            Assert.Equal(edge, ConeGlow.Reach(radius, radius, backdrop), 3);
            Assert.Equal((deadZone + edge) / 2f, ConeGlow.Reach((deadZone + radius) / 2f, radius, backdrop), 3);
            Assert.Equal(edge, ConeGlow.Reach(radius * 3f, radius, backdrop), 3);
        }

        [Fact]
        public void TheLightStaysInsideTheConeTowardsThePointer()
        {
            Assert.Equal(100f, ConeGlow.EmitterAngle(100f, 90f, 18f), 3);
            Assert.Equal(108f, ConeGlow.EmitterAngle(150f, 90f, 18f), 3);
            Assert.Equal(72f, ConeGlow.EmitterAngle(30f, 90f, 18f), 3);
            // Across 0 degrees: 350 is 20 degrees off a centre line at 10.
            Assert.Equal(-8f, ConeGlow.EmitterAngle(350f, 10f, 18f), 3);
        }

        [Fact]
        public void TheStickReachesTheRingWhenPushedAllTheWay()
        {
            Assert.Equal(RingLayout.DeadZone(200f), ConeGlow.StickDistance(0.4f, 0.4f, 200f), 3);
            Assert.Equal(200f, ConeGlow.StickDistance(1f, 0.4f, 200f), 3);
            // Half way between the dead zone and all the way, the glow is well under half way out.
            float deadZone = RingLayout.DeadZone(200f);
            float half = ConeGlow.StickDistance(0.7f, 0.4f, 200f);
            Assert.True(half > deadZone && half < deadZone + (200f - deadZone) * 0.35f);
        }

        [Fact]
        public void TheStickGlowFollowsOutQuicklyAndBackSlowly()
        {
            var glow = new StickGlow();
            glow.Reset(60f);
            // Pushed out: most of the way there in a tenth of a second.
            glow.Follow(200f, 0.1f);
            Assert.True(glow.Distance > 60f + 140f * 0.65f);
            glow.Reset(200f);
            // The stick springing back over 60 ms barely pulls it in.
            for (int i = 0; i < 4; i++)
            {
                glow.Follow(60f, 0.015f);
            }
            Assert.True(glow.Distance > 200f - 140f * 0.2f);
            // No more readings, let go: it stays.
            float held = glow.Distance;
            Assert.Equal(held, glow.Distance);
            Assert.Equal(held, glow.Follow(held, 1f), 3);
        }

        [Fact]
        public void BrightestAtTheEmitterAndFadingAwayFromIt()
        {
            const float length = 200f;
            Assert.Equal(1f, ConeGlow.Light(0f, length), 3);
            Assert.True(ConeGlow.Light(20f, length) > ConeGlow.Light(60f, length));
            // Gone a little past half the cone: it never fills it end to end.
            Assert.InRange(ConeGlow.Falloff, 0.5f, 0.6f);
            Assert.Equal(0f, ConeGlow.Light(length * ConeGlow.Falloff, length), 4);
            Assert.Equal(0f, ConeGlow.Light(length, length), 4);
        }

        [Fact]
        public void TheCentreLightFollowsThePointerInsideTheDisc()
        {
            Assert.Equal((0f, 0f), ConeGlow.CentreEmitter(0f, 0f, 60f));
            Assert.Equal((10f, -20f), ConeGlow.CentreEmitter(10f, -20f, 60f));
            var (x, y) = ConeGlow.CentreEmitter(0f, 500f, 60f);
            Assert.Equal(0f, x, 3);
            Assert.Equal(60f - 2f * ConeGlow.SoftEdge, y, 3);
        }

        [Fact]
        public void ACornerCanBeLitAndTheSidesAreAlike()
        {
            // Four px in from a side and an end, the mask lets most of the light through.
            Assert.True(ConeGlow.Mask(4f, 4f) > 0.75f);
            Assert.Equal(1f, ConeGlow.Mask(ConeGlow.SoftEdge, 50f), 4);
            Assert.Equal(ConeGlow.Mask(4f, 4f) * ConeGlow.Light(10f, 200f), ConeGlow.Alpha(4f, 4f, 10f, 200f), 4);
            // The same px in from either side, however far out.
            Assert.Equal(ConeGlow.FromSide(-15f, 18f, 300f), ConeGlow.FromSide(15f, 18f, 300f), 4);
            Assert.Equal(300f * 3f * (float)Math.PI / 180f, ConeGlow.FromSide(15f, 18f, 300f), 3);
        }

        [Fact]
        public void NothingOutsideTheCone()
        {
            Assert.Equal(0f, ConeGlow.Alpha(-0.01f, 50f, 0f, 200f));
            Assert.Equal(0f, ConeGlow.Alpha(50f, -0.01f, 0f, 200f));
            Assert.True(ConeGlow.FromSide(19f, 18f, 300f) < 0f);
        }
    }

    public class GlowRippleTests
    {
        [Fact]
        public void ItOnlyDimsTheGlowAndNeverByMoreThanItsDepth()
        {
            for (float x = -300f; x <= 300f; x += 37f)
            {
                for (float time = 0f; time < 10f; time += 0.7f)
                {
                    float at = GlowRipple.At(x, x * 0.4f + 20f, time);
                    Assert.InRange(at, 1f - GlowRipple.Depth - 1e-4f, 1f + 1e-4f);
                }
            }
        }

        [Fact]
        public void TheBandsRollInTowardsTheMiddle()
        {
            // The wave a moment later is the same wave, InwardSpeed * dt nearer the middle.
            const float dt = 0.5f;
            foreach (float distance in new[] { 80f, 150f, 260f })
            {
                float now = GlowRipple.Wave(distance, 2f, 0.3f, GlowRipple.Wavelength, GlowRipple.Speed);
                float later = GlowRipple.Wave(distance - GlowRipple.InwardSpeed * dt, 2f + dt, 0.3f, GlowRipple.Wavelength, GlowRipple.Speed);
                Assert.Equal(now, later, 3);
            }
        }

        [Fact]
        public void ItIsSlow()
        {
            // From one frame to the next at 60 fps a point barely changes.
            for (float time = 0f; time < 5f; time += 0.37f)
            {
                Assert.True(Math.Abs(GlowRipple.At(120f, 40f, time) - GlowRipple.At(120f, 40f, time + 1f / 60f)) < 0.03f);
            }
            Assert.True(GlowRipple.Speed <= 0.5f);
        }
    }
}
