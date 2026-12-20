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
        public void TheDeadZoneIsNearlyHalfTheRing()
        {
            Assert.Equal(0.45f, RingLayout.CentreDeadZone);
            Assert.Equal(90f, RingLayout.DeadZone(200f), 3);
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
        public void DistanceIsMeasuredAlongTheSectorsCentreLine()
        {
            Assert.Equal(100f, ConeGlow.AlongCentre(0f, 100f, 90f), 3);
            // 60 degrees off the centre line, half as far out along it.
            Assert.Equal(50f, ConeGlow.AlongCentre((float)Math.Cos(Math.PI / 6) * 100f, 50f, 90f), 2);
            Assert.Equal(0f, ConeGlow.AlongCentre(0f, -100f, 90f));
        }

        [Fact]
        public void TheStickReachesTheRingWhenPushedAllTheWay()
        {
            Assert.Equal(RingLayout.DeadZone(200f), ConeGlow.StickDistance(0.4f, 0.4f, 200f), 3);
            Assert.Equal(200f, ConeGlow.StickDistance(1f, 0.4f, 200f), 3);
        }

        [Fact]
        public void BrightestOnTheCentreLineTowardsTheFront()
        {
            float front = ConeGlow.Alpha(0.5f, 0.97f);
            Assert.True(front > ConeGlow.Alpha(0.5f, 0.03f), "front brighter than the inner end");
            Assert.True(front > ConeGlow.Alpha(0.15f, 0.97f) && front > ConeGlow.Alpha(0.85f, 0.97f), "centre line brighter than the sides");
            Assert.Equal(ConeGlow.Alpha(0.2f, 0.6f), ConeGlow.Alpha(0.8f, 0.6f), 4);
            // The corners are the dimmest: inner ones dimmer still.
            foreach (float across in new[] { 0.03f, 0.97f })
            {
                Assert.True(ConeGlow.Alpha(across, 0.03f) < ConeGlow.Alpha(across, 0.97f));
                Assert.True(ConeGlow.Alpha(across, 0.97f) < front * 0.5f);
            }
        }

        [Fact]
        public void NothingOutsideTheCone()
        {
            Assert.Equal(0f, ConeGlow.Alpha(-0.01f, 0.5f));
            Assert.Equal(0f, ConeGlow.Alpha(1.01f, 0.5f));
            Assert.Equal(0f, ConeGlow.Alpha(0.5f, -0.01f));
            Assert.Equal(0f, ConeGlow.Alpha(0.5f, 1.01f));
        }
    }
}
