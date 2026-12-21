using System;
using System.Collections.Generic;
using System.Linq;
using QuickSlotsPlus.Core;
using Xunit;

namespace QuickSlotsPlus.Tests
{
    public class SlotCycleTests
    {
        // Slots 1, 3 and 6 (0-based 0, 2, 5) hold items; the rest are empty.
        private static readonly bool[] Bar = { true, false, true, false, false, true, false };

        [Theory]
        [InlineData(5, 5)]   // the last item is still on the bar: that one
        [InlineData(2, 2)]
        [InlineData(-1, 0)]  // no longer on the bar: the first filled slot
        [InlineData(1, 0)]   // its slot is empty now
        [InlineData(9, 0)]   // past the bar (the slot count went down)
        public void ResumeBringsBackTheLastItemOrTheFirstFilledSlot(int lastSlot, int expected)
        {
            Assert.Equal(expected, SlotCycle.Resume(lastSlot, Bar));
        }

        [Fact]
        public void ResumeOnAnEmptyBarIsNothing()
        {
            Assert.Equal(-1, SlotCycle.Resume(0, new bool[5]));
            Assert.Equal(-1, SlotCycle.Resume(-1, new bool[0]));
        }

        [Fact]
        public void FilledListsOnlyBoundSlotsInOrder()
        {
            Assert.Equal(new[] { 0, 2, 5 }, SlotCycle.Filled(Bar));
            Assert.Empty(SlotCycle.Filled(new bool[0]));
            Assert.Empty(SlotCycle.Filled(new bool[20]));
        }

        [Theory]
        [InlineData(0, 1, 2)]
        [InlineData(2, 1, 5)]
        [InlineData(5, 1, 0)]   // wraps past the end
        [InlineData(0, -1, 5)]  // wraps past the start
        [InlineData(5, -1, 2)]
        [InlineData(-1, 1, 0)]  // nothing equipped: next is the first item
        [InlineData(-1, -1, 5)] // ...and previous the last
        [InlineData(3, 1, 5)]   // equipped slot that is now empty: carry on from there
        [InlineData(3, -1, 2)]
        public void StepSkipsEmptySlotsAndWraps(int active, int direction, int expected)
        {
            Assert.Equal(expected, SlotCycle.Step(active, Bar, direction));
        }

        [Fact]
        public void StepWithOneItemStaysOnIt()
        {
            var bar = new[] { false, false, true };
            Assert.Equal(2, SlotCycle.Step(2, bar, 1));
            Assert.Equal(2, SlotCycle.Step(2, bar, -1));
            Assert.Equal(2, SlotCycle.Step(-1, bar, 1));
        }

        [Fact]
        public void StepWithNothingBoundGivesMinusOne()
        {
            Assert.Equal(-1, SlotCycle.Step(-1, new bool[10], 1));
            Assert.Equal(-1, SlotCycle.Step(3, new bool[10], -1));
            Assert.Equal(-1, SlotCycle.Step(-1, new bool[0], 1));
        }

        [Fact]
        public void StepVisitsEveryFilledSlotOnceAroundTheBar()
        {
            var bar = new bool[20];
            foreach (int slot in new[] { 1, 4, 9, 19 })
            {
                bar[slot] = true;
            }
            var seen = new List<int>();
            int active = 1;
            for (int i = 0; i < 4; i++)
            {
                active = SlotCycle.Step(active, bar, 1);
                seen.Add(active);
            }
            Assert.Equal(new[] { 4, 9, 19, 1 }, seen);
        }

        [Fact]
        public void NeighboursCentreOnTheEquippedItem()
        {
            var bar = Enumerable.Repeat(true, 10).ToArray();
            Assert.Equal(new[] { 2, 3, 4, 5, 6 }, SlotCycle.Neighbours(4, bar, 2));
            Assert.Equal(new[] { 8, 9, 0, 1, 2 }, SlotCycle.Neighbours(0, bar, 2)); // wraps both ways
        }

        [Fact]
        public void NeighboursNeverRepeatAnItem()
        {
            Assert.Equal(new[] { 5, 0, 2 }, SlotCycle.Neighbours(0, Bar, 3));
            Assert.Equal(new[] { 0, 2 }, SlotCycle.Neighbours(0, new[] { true, false, true }, 3));
            Assert.Equal(new[] { 2 }, SlotCycle.Neighbours(2, new[] { false, false, true }, 3));
            Assert.Empty(SlotCycle.Neighbours(-1, new bool[5], 3));
        }

        [Fact]
        public void NeighboursWithNothingEquippedCentreOnTheNextItem()
        {
            Assert.Equal(new[] { 5, 0, 2 }, SlotCycle.Neighbours(-1, Bar, 1));
        }
    }

    public class WheelGeometryTests
    {
        [Theory]
        [InlineData(0, 4, 90f)]
        [InlineData(1, 4, 0f)]
        [InlineData(2, 4, 270f)]
        [InlineData(3, 4, 180f)]
        [InlineData(0, 1, 90f)]
        [InlineData(1, 3, 330f)]
        public void FirstItemAtTheTopThenClockwise(int index, int count, float expected)
        {
            Assert.Equal(expected, WheelGeometry.AngleOf(index, count), 3);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(7)]
        [InlineData(20)]
        public void PointingAtAnItemPicksIt(int count)
        {
            for (int i = 0; i < count; i++)
            {
                var (x, y) = WheelGeometry.Position(i, count, 100f);
                Assert.Equal(i, WheelGeometry.IndexAt(x, y, count, 10f));
            }
        }

        [Fact]
        public void SectorBoundariesSitHalfwayBetweenItems()
        {
            // Four items: top owns 45..135 degrees.
            Assert.Equal(0, Index(134f, 4));
            Assert.Equal(3, Index(136f, 4));
            Assert.Equal(0, Index(46f, 4));
            Assert.Equal(1, Index(44f, 4));
            Assert.Equal(1, Index(-44f, 4));
            Assert.Equal(2, Index(-46f, 4));
        }

        [Fact]
        public void DeadZoneAndNoItemsGiveMinusOne()
        {
            Assert.Equal(-1, WheelGeometry.IndexAt(3f, 4f, 6, 5f));   // length 5 is still inside
            Assert.Equal(0, WheelGeometry.IndexAt(0f, 5.1f, 6, 5f));
            Assert.Equal(-1, WheelGeometry.IndexAt(0f, 100f, 0, 5f));
        }

        [Fact]
        public void RadiusGrowsSoIconsDoNotOverlap()
        {
            Assert.Equal(150f, WheelGeometry.Radius(1, 64f, 150f));
            Assert.Equal(150f, WheelGeometry.Radius(4, 64f, 150f));
            float radius = WheelGeometry.Radius(20, 64f, 150f);
            var (x0, y0) = WheelGeometry.Position(0, 20, radius);
            var (x1, y1) = WheelGeometry.Position(1, 20, radius);
            double gap = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            Assert.True(gap >= 64f, $"neighbouring icons {gap} apart");
        }

        [Fact]
        public void PointerStaysInsideTheRadius()
        {
            var (x, y) = WheelGeometry.MovePointer(0f, 0f, 300f, 400f, 100f);
            Assert.Equal(60f, x, 3);
            Assert.Equal(80f, y, 3);
            (x, y) = WheelGeometry.MovePointer(10f, 0f, 5f, 0f, 100f);
            Assert.Equal(15f, x, 3);
            Assert.Equal(0f, y, 3);
        }

        private static int Index(float degrees, int count)
        {
            double radians = degrees * Math.PI / 180.0;
            return WheelGeometry.IndexAt((float)Math.Cos(radians) * 100f, (float)Math.Sin(radians) * 100f, count, 10f);
        }
    }

    public class HudLayoutTests
    {
        [Theory]
        [InlineData(HudPosition.BottomCenter, 90f)]
        [InlineData(HudPosition.BottomRight, 135f)]
        [InlineData(HudPosition.BottomLeft, 45f)]
        [InlineData(HudPosition.TopLeft, 315f)]
        [InlineData(HudPosition.TopRight, 225f)]
        public void PopupFacesTheMiddleOfTheScreen(HudPosition position, float expected)
        {
            Assert.Equal(expected, HudLayout.Facing(position), 3);
        }

        [Fact]
        public void BottomCenterArcRunsLeftToRight()
        {
            // Previous items on the left, next on the right, the ends lifted clear of the mask's rim.
            Assert.Equal(180f - HudLayout.CentreArcLift, HudLayout.ArcAngle(0, 5, HudPosition.BottomCenter), 3);
            Assert.Equal(90f, HudLayout.ArcAngle(2, 5, HudPosition.BottomCenter), 3);  // equipped item straight up
            Assert.Equal(HudLayout.CentreArcLift, HudLayout.ArcAngle(4, 5, HudPosition.BottomCenter), 3);
            Assert.InRange(HudLayout.CentreArcLift, 15f, 40f);
            Assert.Equal(90f, HudLayout.ArcAngle(0, 1, HudPosition.BottomCenter), 3);
        }

        [Theory]
        [InlineData(HudPosition.BottomRight)]
        [InlineData(HudPosition.BottomLeft)]
        [InlineData(HudPosition.TopLeft)]
        [InlineData(HudPosition.TopRight)]
        public void CornerArcsStayOnScreen(HudPosition position)
        {
            // Every popup icon must lie inwards of the HUD icon on at least one axis, and never more than a
            // little outwards on the other, so a margin of half an icon keeps it on screen.
            var (anchorX, anchorY) = HudLayout.Anchor(position);
            float inX = anchorX < 0.5f ? 1f : -1f;
            float inY = anchorY < 0.5f ? 1f : -1f;
            for (int i = 0; i < 7; i++)
            {
                var (x, y) = HudLayout.ArcPosition(i, 7, position, 100f);
                Assert.True(x * inX >= -30f && y * inY >= -30f, $"{position} item {i} at ({x}, {y})");
            }
        }

        [Fact]
        public void IconSitsInsideTheCorner()
        {
            Assert.Equal((-60f, 60f), HudLayout.IconOffset(HudPosition.BottomRight, 80f, 20f));
            Assert.Equal((0f, 60f), HudLayout.IconOffset(HudPosition.BottomCenter, 80f, 20f));
            Assert.Equal((60f, -60f), HudLayout.IconOffset(HudPosition.TopLeft, 80f, 20f));
            Assert.Equal((-60f, -60f), HudLayout.IconOffset(HudPosition.TopRight, 80f, 20f));
        }

        [Theory]
        [InlineData(4)]
        [InlineData(7)]
        [InlineData(10)]
        public void SectorEdgesBoundTheItemsSector(int count)
        {
            for (int i = 0; i < count; i++)
            {
                var (a, b) = WheelGeometry.SectorEdges(i, count);
                Assert.Equal(360f / count, WheelGeometry.Normalize(b - a), 2);
                // Just inside each edge is this item; just outside, its neighbour.
                float inside = (a + 1f) * (float)System.Math.PI / 180f, outside = (a - 1f) * (float)System.Math.PI / 180f;
                int there = WheelGeometry.IndexAt((float)System.Math.Cos(inside) * 100f, (float)System.Math.Sin(inside) * 100f, count, 0f);
                int next = WheelGeometry.IndexAt((float)System.Math.Cos(outside) * 100f, (float)System.Math.Sin(outside) * 100f, count, 0f);
                Assert.Equal(i, there);
                Assert.NotEqual(i, next);
            }
        }

        [Fact]
        public void BottomCentreGivesThePopupMoreRoom()
        {
            float corner = HudLayout.PopupRadius(HudPosition.BottomRight, 88f, 52f, 5);
            float centre = HudLayout.PopupRadius(HudPosition.BottomCenter, 88f, 52f, 5);
            Assert.True(centre > corner, $"{centre} vs {corner}");
            // Well clear of the 91 px it had before, which put its icons right against the HUD icon.
            Assert.True(centre >= 115f, $"{centre}");
            // The gap between the HUD icon's edge and a popup icon's edge fits a prompt glyph (about 32 px).
            Assert.True(centre - 44f - 26f >= 40f);
            // Neighbours along the flat arc do not overlap: 5 icons over 180 degrees.
            float chord = 2f * centre * (float)System.Math.Sin(System.Math.PI / 4 / 2);
            Assert.True(chord >= 52f * 1.4f, $"{chord}");
        }

        [Fact]
        public void SwipeIsShortAndEasesOut()
        {
            Assert.True(PopupSwipe.Seconds <= 0.1f);
            Assert.Equal(0f, PopupSwipe.Progress(0f));
            Assert.Equal(1f, PopupSwipe.Progress(PopupSwipe.Seconds));
            Assert.Equal(1f, PopupSwipe.Progress(5f));
            // Eased out: past halfway at half time, and never going backwards.
            Assert.True(PopupSwipe.Progress(PopupSwipe.Seconds / 2f) > 0.5f);
            float last = 0f;
            for (float t = 0f; t <= PopupSwipe.Seconds; t += 0.005f)
            {
                float p = PopupSwipe.Progress(t);
                Assert.True(p >= last);
                last = p;
            }
            Assert.Equal(1f, PopupSwipe.Progress(0.01f, 0f));
        }

        [Fact]
        public void SwipeStartsWhereTheItemWasBeforeTheStep()
        {
            // Stepping to next moves every item one spot toward the previous end, so each comes from one spot further on.
            Assert.Equal(4, PopupSwipe.FromIndex(3, +1));
            Assert.Equal(2, PopupSwipe.FromIndex(3, -1));
        }

        [Fact]
        public void CornersMoveInFromTheMask()
        {
            Assert.Equal((-180f, 60f), HudLayout.IconOffset(HudPosition.BottomRight, 80f, 20f, 0f, 120f));
            Assert.Equal((180f, 60f), HudLayout.IconOffset(HudPosition.BottomLeft, 80f, 20f, 0f, 120f));
            Assert.Equal((180f, -60f), HudLayout.IconOffset(HudPosition.TopLeft, 80f, 20f, 0f, 120f));
            Assert.Equal((-180f, -60f), HudLayout.IconOffset(HudPosition.TopRight, 80f, 20f, 0f, 120f));
            // Bottom centre stays in the middle.
            Assert.Equal((0f, 60f), HudLayout.IconOffset(HudPosition.BottomCenter, 80f, 20f, 0f, 120f));
        }

        [Fact]
        public void LabelRoomOnlyAtTheBottom()
        {
            // The label under the HUD icon was cut off by the bottom edge: bottom positions move up by its height.
            Assert.Equal((-60f, 90f), HudLayout.IconOffset(HudPosition.BottomRight, 80f, 20f, 30f));
            Assert.Equal((0f, 90f), HudLayout.IconOffset(HudPosition.BottomCenter, 80f, 20f, 30f));
            Assert.Equal((60f, 90f), HudLayout.IconOffset(HudPosition.BottomLeft, 80f, 20f, 30f));
            // At the top it already hangs inwards.
            Assert.Equal((60f, -60f), HudLayout.IconOffset(HudPosition.TopLeft, 80f, 20f, 30f));
            Assert.Equal((-60f, -60f), HudLayout.IconOffset(HudPosition.TopRight, 80f, 20f, 30f));
        }

        [Fact]
        public void PromptSitsMidGapOnTheLineToItsItem()
        {
            // Item 100 px up: HUD edge at 40, item edge at 100 - 25 = 75, so the middle of the gap is 57.5.
            var (x, y) = HudLayout.PromptPosition(0f, 100f, 80f, 50f);
            Assert.Equal(0f, x, 3);
            Assert.Equal(57.5f, y, 3);
            // Diagonal: same distance along the same line.
            var (dx, dy) = HudLayout.PromptPosition(-60f, 80f, 80f, 50f);
            Assert.Equal(-0.6f * 57.5f, dx, 3);
            Assert.Equal(0.8f * 57.5f, dy, 3);
            // Icons overlapping: halfway to the item instead.
            Assert.Equal((0f, 20f), HudLayout.PromptPosition(0f, 40f, 80f, 50f));
        }

        [Theory]
        [InlineData(HudPosition.BottomRight)]
        [InlineData(HudPosition.BottomCenter)]
        [InlineData(HudPosition.BottomLeft)]
        [InlineData(HudPosition.TopLeft)]
        [InlineData(HudPosition.TopRight)]
        public void PromptsSitBetweenTheHudAndTheNeighbours(HudPosition position)
        {
            // 7-slot arc, equipped in the middle (index 3): previous is index 2, next index 4.
            var (px, py) = HudLayout.ArcPosition(2, 7, position, 100f);
            var (nx, ny) = HudLayout.ArcPosition(4, 7, position, 100f);
            var (ppx, ppy) = HudLayout.PromptPosition(px, py, 80f, 40f);
            var (npx, npy) = HudLayout.PromptPosition(nx, ny, 80f, 40f);
            float Length(float a, float b) => (float)Math.Sqrt(a * a + b * b);
            Assert.InRange(Length(ppx, ppy), 40f, 80f);
            Assert.InRange(Length(npx, npy), 40f, 80f);
            Assert.True(npx > ppx, $"{position}: next prompt right of the previous one");
        }

        [Fact]
        public void EveryPositionHasAnAnchor()
        {
            foreach (HudPosition position in Enum.GetValues(typeof(HudPosition)))
            {
                var (x, y) = HudLayout.Anchor(position);
                Assert.InRange(x, 0f, 1f);
                Assert.InRange(y, 0f, 1f);
                Assert.False(x == 0.5f && y == 0.5f, $"{position} would cover the crosshair");
                Assert.False(x == 0.5f && y == 1f, $"{position} would cover the compass");
            }
        }

        [Fact]
        public void OffersTheCornersAndBottomCentreOnly()
        {
            Assert.Equal(new[] { HudPosition.BottomRight, HudPosition.BottomCenter, HudPosition.BottomLeft, HudPosition.TopLeft, HudPosition.TopRight },
                (HudPosition[])Enum.GetValues(typeof(HudPosition)));
        }

        // Next items sit on the end of the arc further to the right, so Cycle next (D-pad right) moves
        // the way the popup reads on screen, in every position.
        [Theory]
        [InlineData(HudPosition.BottomRight)]
        [InlineData(HudPosition.BottomCenter)]
        [InlineData(HudPosition.BottomLeft)]
        [InlineData(HudPosition.TopLeft)]
        [InlineData(HudPosition.TopRight)]
        public void NextEndIsFurtherRight(HudPosition position)
        {
            var (prevX, _) = HudLayout.ArcPosition(0, 7, position, 100f);
            var (nextX, _) = HudLayout.ArcPosition(6, 7, position, 100f);
            Assert.True(nextX > prevX, $"{position}: next at x {nextX}, previous at x {prevX}");
        }

        [Theory]
        [InlineData(HudPosition.BottomRight, true)]   // previous to the left, next up
        [InlineData(HudPosition.BottomLeft, true)]    // previous up, next to the right
        [InlineData(HudPosition.BottomCenter, true)]  // previous left, next right
        [InlineData(HudPosition.TopLeft, false)]      // previous down, next to the right
        [InlineData(HudPosition.TopRight, false)]     // previous to the left, next down
        public void ArcDirectionPerPosition(HudPosition position, bool clockwise)
        {
            Assert.Equal(clockwise, HudLayout.NextIsClockwise(position));
        }

        [Theory]
        [InlineData(HudPosition.BottomRight)]
        [InlineData(HudPosition.TopLeft)]
        [InlineData(HudPosition.BottomCenter)]
        public void ButtonPromptsSitOneStepPastEachEnd(HudPosition position)
        {
            float step = HudLayout.ArcSpan(position) / 6f;
            float first = HudLayout.ArcAngle(0, 7, position), before = HudLayout.ArcAngle(-1, 7, position);
            float last = HudLayout.ArcAngle(6, 7, position), after = HudLayout.ArcAngle(7, 7, position);
            Assert.Equal(step, AngleBetween(first, before), 2);
            Assert.Equal(step, AngleBetween(last, after), 2);
            Assert.Equal(2 * step, AngleBetween(before, HudLayout.ArcAngle(1, 7, position)), 2);
        }

        private static float AngleBetween(float a, float b)
        {
            float d = Math.Abs(WheelGeometry.Normalize(a - b));
            return d > 180f ? 360f - d : d;
        }
    }

    public class PopupAndGestureTests
    {
        [Theory]
        [InlineData(-1f, 0f)]
        [InlineData(0f, 1f)]
        [InlineData(2f, 1f)]
        [InlineData(2.5f, 0.5f)]
        [InlineData(3f, 0f)]
        [InlineData(10f, 0f)]
        public void PopupHoldsThenFades(float elapsed, float expected)
        {
            Assert.Equal(expected, PopupFade.Alpha(elapsed, 2f, 1f), 3);
        }

        [Fact]
        public void PopupWithNoFadeDisappearsAtOnce()
        {
            Assert.Equal(1f, PopupFade.Alpha(2f, 2f, 0f));
            Assert.Equal(0f, PopupFade.Alpha(2.01f, 2f, 0f));
        }

        [Theory]
        [InlineData(0.1f, false, true)]   // quick, no aim: a step
        [InlineData(0.1f, true, false)]   // quick but aimed: a selection
        [InlineData(0.5f, false, false)]  // held: a selection
        public void TapIsQuickAndUnaimed(float held, bool aimed, bool tap)
        {
            Assert.Equal(tap, WheelRules.IsTap(held, aimed, 0.3f));
        }

        [Theory]
        [InlineData(WheelSelectMode.QuickRelease, true, 0.1f, false, WheelRelease.Step)]
        [InlineData(WheelSelectMode.Confirm, true, 0.1f, false, WheelRelease.Step)]
        [InlineData(WheelSelectMode.QuickRelease, true, 0.5f, false, WheelRelease.Apply)]
        [InlineData(WheelSelectMode.QuickRelease, true, 0.1f, true, WheelRelease.Apply)]
        [InlineData(WheelSelectMode.Confirm, true, 0.5f, false, WheelRelease.StayOpen)]
        [InlineData(WheelSelectMode.Confirm, true, 0.1f, true, WheelRelease.StayOpen)]
        // The keyboard's wheel key never steps, however short the press.
        [InlineData(WheelSelectMode.QuickRelease, false, 0.05f, false, WheelRelease.Apply)]
        [InlineData(WheelSelectMode.Confirm, false, 0.05f, false, WheelRelease.StayOpen)]
        public void ReleaseFollowsTheSelectMode(WheelSelectMode mode, bool tappable, float held, bool aimed, WheelRelease expected)
        {
            Assert.Equal(expected, WheelRules.OnRelease(mode, tappable, held, aimed, 0.3f));
        }

        [Fact]
        public void EitherStickAims()
        {
            Assert.Equal((0f, 0f), WheelRules.Aim(0.1f, 0.1f, -0.1f, 0f, 0.3f));
            Assert.Equal((0f, 1f), WheelRules.Aim(0f, 1f, 0f, 0f, 0.3f));        // left stick
            Assert.Equal((-1f, 0f), WheelRules.Aim(0.1f, 0f, -1f, 0f, 0.3f));    // right stick
        }

        [Fact]
        public void TheStickPushedFurtherWins()
        {
            Assert.Equal((0f, 0.9f), WheelRules.Aim(0f, 0.9f, 0.5f, 0f, 0.3f));
            Assert.Equal((0.8f, 0.6f), WheelRules.Aim(0.4f, 0f, 0.8f, 0.6f, 0.3f));
        }

        [Theory]
        [InlineData(1f, 0f, 0f)]
        [InlineData(0f, 1f, 90f)]     // stick up, arrow up: no invert-look flip
        [InlineData(-1f, 0f, 180f)]
        [InlineData(0f, -1f, 270f)]
        public void ArrowPointsAlongTheStick(float x, float y, float expected)
        {
            Assert.Equal(expected, WheelRules.ArrowAngle(x, y), 3);
        }

        [Theory]
        [InlineData(OverlayPause.SameAsPda, true, true)]
        [InlineData(OverlayPause.SameAsPda, false, false)]
        [InlineData(OverlayPause.Always, false, true)]
        [InlineData(OverlayPause.Never, true, false)]
        public void OverlayPausesPerSetting(OverlayPause setting, bool pdaPauses, bool expected)
        {
            Assert.Equal(expected, OverlayRules.ShouldPause(setting, pdaPauses));
        }
    }

    public class OverlayRingTests
    {
        [Theory]
        [InlineData(10, 1, 0, 1)]     // right from the top: the next slot clockwise
        [InlineData(10, -1, 0, 9)]    // left from the top: the last slot
        [InlineData(10, 0, 1, 5)]     // down from the top: the slot opposite
        [InlineData(20, 0, 1, 10)]
        [InlineData(8, 1, 0, 1)]
        public void MovesFromTheTop(int count, int dx, int dy, int expected)
        {
            Assert.Equal(expected, OverlayRing.Move(0, dx, dy, count));
        }

        [Theory]
        [InlineData(0, 1, 10, 1)]
        [InlineData(9, 1, 10, 0)]    // wraps past the last
        [InlineData(0, -1, 10, 9)]   // and before the first
        [InlineData(-1, 1, 10, 0)]   // no selection: right starts at the first
        [InlineData(-1, -1, 10, 9)]  // left at the last
        [InlineData(0, 1, 1, 0)]
        [InlineData(0, 1, 0, -1)]
        public void StepsInOrder(int index, int direction, int count, int expected)
        {
            Assert.Equal(expected, OverlayRing.Step(index, direction, count));
        }

        [Fact]
        public void FollowsTheRingDownTheRightSide()
        {
            // 10 slots: 2 and 3 sit either side of the right-hand middle.
            Assert.Equal(3, OverlayRing.Move(2, 0, 1, 10));
            Assert.Equal(2, OverlayRing.Move(3, 0, -1, 10));
        }

        [Fact]
        public void NoSelectionStartsAtTheFirstSlot()
        {
            Assert.Equal(0, OverlayRing.Move(-1, 1, 0, 10));
            Assert.Equal(-1, OverlayRing.Move(0, 1, 0, 0));
            Assert.Equal(0, OverlayRing.Move(0, 1, 0, 1));
        }

        [Fact]
        public void EveryMoveStaysInRangeAndEverySlotCanBeLeft()
        {
            for (int count = 1; count <= 20; count++)
            {
                for (int i = 0; i < count; i++)
                {
                    bool moved = false;
                    foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        int next = OverlayRing.Move(i, dx, dy, count);
                        Assert.InRange(next, 0, count - 1);
                        moved |= next != i;
                    }
                    Assert.True(count == 1 || moved, $"slot {i} of {count} is stuck");
                }
            }
        }

    }

    public class StickStepperTests
    {
        [Fact]
        public void APushStepsOnceThenRepeatsWhileHeld()
        {
            var stepper = new StickStepper();
            Assert.Equal((1, 0), stepper.Update(0.9f, 0.1f, 0.4f, 0f));
            Assert.Equal((0, 0), stepper.Update(0.9f, 0.1f, 0.4f, 0.2f));
            Assert.Equal((1, 0), stepper.Update(0.9f, 0.1f, 0.4f, StickStepper.RepeatDelay));
            Assert.Equal((0, 0), stepper.Update(0.9f, 0.1f, 0.4f, StickStepper.RepeatDelay + 0.05f));
            Assert.Equal((1, 0), stepper.Update(0.9f, 0.1f, 0.4f, StickStepper.RepeatDelay + StickStepper.RepeatInterval));
        }

        [Fact]
        public void LettingGoAndPushingAgainStepsAtOnce()
        {
            var stepper = new StickStepper();
            stepper.Update(-0.9f, 0f, 0.4f, 0f);
            Assert.Equal((0, 0), stepper.Update(0.1f, 0f, 0.4f, 0.05f));
            Assert.Equal((-1, 0), stepper.Update(-0.9f, 0f, 0.4f, 0.1f));
        }

        [Theory]
        [InlineData(0.2f, 0.9f, 0, -1)]   // up on the stick: a row up
        [InlineData(0.2f, -0.9f, 0, 1)]
        [InlineData(-0.9f, 0.5f, -1, 0)]  // the stronger axis wins
        [InlineData(0.3f, 0.2f, 0, 0)]    // inside the dead zone
        public void TheStrongerAxisPicksTheStep(float x, float y, int dx, int dy) =>
            Assert.Equal((dx, dy), new StickStepper().Update(x, y, 0.4f, 0f));

        [Fact]
        public void AStickHeldFromBeforeStepsOnlyOnceLetGo()
        {
            var stepper = new StickStepper();
            stepper.WaitForRelease();
            Assert.Equal((0, 0), stepper.Update(0.9f, 0f, 0.4f, 0f));
            Assert.Equal((0, 0), stepper.Update(0.9f, 0f, 0.4f, 1f)); // no repeat either
            stepper.Update(0f, 0f, 0.4f, 1.1f);
            Assert.Equal((1, 0), stepper.Update(0.9f, 0f, 0.4f, 1.2f));
        }

        [Fact]
        public void TurningToAnotherDirectionStepsAtOnce()
        {
            var stepper = new StickStepper();
            stepper.Update(0.9f, 0f, 0.4f, 0f);
            Assert.Equal((0, 1), stepper.Update(0f, -0.9f, 0.4f, 0.05f));
        }
    }

    public class StickLatchTests
    {
        [Fact]
        public void AStickLeftInItsDeadZoneIsNotHeldBack()
        {
            var latch = new StickLatch();
            latch.Latch(false, 0.05f, 0.05f, 0.4f);
            Assert.False(latch.Latched);
        }

        [Fact]
        public void HeldBackUntilItRestsInTheMiddle()
        {
            var latch = new StickLatch();
            latch.Latch(true, 0f, 0.9f, 0.4f);
            Assert.True(latch.Blocks(true));
            Assert.False(latch.Blocks(false)); // only the stick that aimed
            latch.Update(0.2f, 0.7f, 0.4f, 0f);    // still out, under 45 degrees off
            Assert.True(latch.Latched);
            latch.Update(0f, 0.3f, 0.4f, 0.02f);   // springing back, inside the dead zone
            Assert.True(latch.Latched);
            latch.Update(0f, -0.3f, 0.4f, 0.04f);  // overshooting the middle the other way
            Assert.True(latch.Latched);
            latch.Update(0f, 0.05f, 0.4f, 0.06f);  // resting...
            Assert.True(latch.Latched);
            latch.Update(0f, 0f, 0.4f, 0.06f + StickLatch.RestSeconds); // ...long enough
            Assert.False(latch.Latched);
            latch.Update(0f, 0.9f, 0.4f, 1f);      // out again: it is the player's now
            Assert.False(latch.Latched);
        }

        [Fact]
        public void ABriefPassThroughTheMiddleDoesNotLetGo()
        {
            var latch = new StickLatch();
            latch.Latch(false, 0.9f, 0f, 0.4f);
            latch.Update(0.1f, 0f, 0.4f, 0f);
            latch.Update(-0.35f, 0f, 0.4f, 0.05f); // the overshoot resets the rest
            latch.Update(0f, 0f, 0.4f, 0.1f);
            latch.Update(0f, 0f, 0.4f, 0.1f + StickLatch.RestSeconds * 0.9f);
            Assert.True(latch.Latched);
        }

        [Theory]
        [InlineData(40f, true)]
        [InlineData(-40f, true)]
        [InlineData(50f, false)]
        [InlineData(-50f, false)]
        [InlineData(180f, false)]
        public void HeldBackUntilItTurnsFortyFiveDegrees(float turn, bool stillHeld)
        {
            var latch = new StickLatch();
            // Released pointing up-left, across the 180 degree line, so the turn wraps round.
            float start = 170f * (float)Math.PI / 180f;
            latch.Latch(false, (float)Math.Cos(start), (float)Math.Sin(start), 0.4f);
            float now = (170f + turn) * (float)Math.PI / 180f;
            latch.Update((float)Math.Cos(now), (float)Math.Sin(now), 0.4f, 0f);
            Assert.Equal(stillHeld, latch.Latched);
        }
    }

    public class PopupIconSizeTests
    {
        [Theory]
        [InlineData(88f, 52f)]  // the default: the popup's old default size
        [InlineData(40f, 24f)]  // the slider's ends give the old popup slider's range
        [InlineData(160f, 95f)]
        public void PopupScalesWithTheEquippedIcon(float hud, float popup) =>
            Assert.Equal(popup, QuickSlotsPlus.Core.HudLayout.PopupIconSize(hud));
    }
}
