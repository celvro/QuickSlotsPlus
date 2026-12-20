using QuickSlotsPlus.Core;
using Xunit;

namespace QuickSlotsPlus.Tests
{
    public class StickTests
    {
        private const float Dead = 0.4f;

        [Fact]
        public void PushingOutTakesTheDirection()
        {
            var stick = new StickFilter();
            Assert.False(stick.Update(0.2f, 0f, Dead, 0f));
            Assert.False(stick.HasDirection);
            Assert.True(stick.Update(0.9f, 0f, Dead, 0.02f));
            Assert.Equal((1f, 0f), stick.Direction);
        }

        [Fact]
        public void LettingGoKeepsTheLastDirection()
        {
            var stick = new StickFilter();
            stick.Update(0f, 1f, Dead, 0f);
            // Springing back towards the middle, a little off to one side: still up.
            Assert.False(stick.Update(0.3f, 0.6f, Dead, 0.016f));
            Assert.False(stick.Update(0.2f, 0.3f, Dead, 0.032f));
            Assert.Equal((0f, 1f), stick.Direction);
        }

        [Fact]
        public void TheReboundPastTheMiddleIsIgnored()
        {
            var stick = new StickFilter();
            stick.Update(0f, 1f, Dead, 0f);
            stick.Update(0f, 0.1f, Dead, 0.03f);
            // Overshoots to the other side for a frame.
            Assert.False(stick.Update(0f, -0.5f, Dead, 0.05f));
            stick.Update(0f, 0f, Dead, 0.07f);
            Assert.Equal((0f, 1f), stick.Direction);
        }

        [Fact]
        public void AFirmPushRightAfterLettingGoStillCounts()
        {
            var stick = new StickFilter();
            stick.Update(0f, 1f, Dead, 0f);
            stick.Update(0f, 0f, Dead, 0.03f);
            Assert.True(stick.Update(0f, -0.95f, Dead, 0.06f));
            Assert.Equal((0f, -1f), stick.Direction);
        }

        [Fact]
        public void APushAfterTheReboundTimeCounts()
        {
            var stick = new StickFilter();
            stick.Update(0f, 1f, Dead, 0f);
            stick.Update(0f, 0f, Dead, 0.03f);
            Assert.True(stick.Update(0.5f, 0f, Dead, 0.03f + StickFilter.ReboundSeconds + 0.01f));
        }

        [Fact]
        public void TurningAtTheRimFollows()
        {
            var stick = new StickFilter();
            stick.Update(1f, 0f, Dead, 0f);
            Assert.True(stick.Update(0.7f, 0.68f, Dead, 0.016f));
            Assert.True(stick.Update(0f, 0.97f, Dead, 0.032f));
        }

        [Theory]
        [InlineData(4)]
        [InlineData(8)]
        public void AnEdgeDoesNotFlicker(int count)
        {
            float sector = 360f / count;
            // Just past the edge between items 0 and 1 (clockwise from the top): item 0 stays.
            float edge = 90f - sector / 2f;
            float past = (edge - WheelGeometry.Hysteresis / 2f) * (float)System.Math.PI / 180f;
            float x = (float)System.Math.Cos(past) * 100f, y = (float)System.Math.Sin(past) * 100f;
            Assert.Equal(1, WheelGeometry.IndexAt(x, y, count, 0f));
            Assert.Equal(0, WheelGeometry.StickyIndexAt(x, y, count, 0f, 0));
            // Well past it, item 1 takes over.
            float far = (edge - WheelGeometry.Hysteresis * 2f) * (float)System.Math.PI / 180f;
            Assert.Equal(1, WheelGeometry.StickyIndexAt((float)System.Math.Cos(far) * 100f, (float)System.Math.Sin(far) * 100f, count, 0f, 0));
            // Nothing hovered yet: the plain sector.
            Assert.Equal(1, WheelGeometry.StickyIndexAt(x, y, count, 0f, -1));
        }
    }
}
