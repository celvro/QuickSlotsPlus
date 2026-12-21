using System;
using System.Linq;
using QuickSlotsPlus.Core;
using Xunit;

namespace QuickSlotsPlus.Tests
{
    public class InputGlyphsTests
    {
        private const string Sprite = "<sprite name=\"MouseButtonMiddle\">";

        [Theory]
        [InlineData("middleButton")]
        [InlineData("MiddleButton")]
        [InlineData("MouseButtonMiddle")]
        [InlineData("Mouse2")]
        public void TheMiddleButtonsWordBecomesItsGlyph(string word) => Assert.Equal(Sprite, InputGlyphs.Glyphs(word));

        [Fact]
        public void TheTextsColourMovesOntoTheGlyph() =>
            Assert.Equal("<sprite name=\"MouseButtonMiddle\" color=#ADF8FF> Close",
                InputGlyphs.Glyphs("<color=#ADF8FF>middleButton</color> Close"));

        [Fact]
        public void ASpriteTagAlreadyThereIsLeftAlone() => Assert.Equal(Sprite, InputGlyphs.Glyphs(Sprite));

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("<sprite name=\"MouseButtonLeft\"> Select")]
        [InlineData("Middleware")] // "iddle" but not the word
        public void OtherTextIsUnchanged(string text) => Assert.Equal(text, InputGlyphs.Glyphs(text));

        [Fact]
        public void EveryMentionInALineIsReplaced() =>
            Assert.Equal($"{Sprite} / {Sprite}", InputGlyphs.Glyphs("middleButton / Mouse2"));
    }

    public class PickerGridTests
    {
        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 1)]
        [InlineData(8, 1)]
        [InlineData(9, 2)]
        [InlineData(32, 4)]
        public void RowsOfEight(int count, int rows) => Assert.Equal(rows, PickerGrid.Rows(count));

        [Fact]
        public void EachRowIsCentredAndTheFirstIsOnTop()
        {
            // Ten items: a row of eight, then two centred under it.
            var first = PickerGrid.Position(0, 10, 0f);
            var eighth = PickerGrid.Position(7, 10, 0f);
            var ninth = PickerGrid.Position(8, 10, 0f);
            var tenth = PickerGrid.Position(9, 10, 0f);
            Assert.Equal(-eighth.x, first.x, 3);
            Assert.Equal(-tenth.x, ninth.x, 3);
            Assert.Equal(PickerGrid.Step, ninth.y - tenth.y + PickerGrid.Step, 3);
            Assert.True(first.y > ninth.y);
            Assert.Equal(PickerGrid.Step / 2f, first.y, 3); // two rows, centred on 0
        }

        [Fact]
        public void TheOffsetMovesTheWholeGrid() =>
            Assert.Equal(PickerGrid.Position(3, 5, 0f).y + 22f, PickerGrid.Position(3, 5, 22f).y, 3);

        [Fact]
        public void APointOnAnItemFindsIt()
        {
            for (int count = 1; count <= PickerGrid.Max; count++)
            {
                for (int i = 0; i < count; i++)
                {
                    var (x, y) = PickerGrid.Position(i, count, 22f);
                    Assert.Equal(i, PickerGrid.ItemAt(x + 30f, y - 30f, count, 22f));
                }
            }
        }

        [Fact]
        public void APointOutsideTheGridFindsNothing()
        {
            Assert.Equal(-1, PickerGrid.ItemAt(5000f, 5000f, 10, 0f));
            var (x, y) = PickerGrid.Position(9, 10, 0f); // the last item of a short row
            Assert.Equal(-1, PickerGrid.ItemAt(x + PickerGrid.Step, y, 10, 0f));
        }

        [Theory]
        [InlineData(-1, 1, 0, 10, 0)]  // nothing hovered: the first
        [InlineData(0, 1, 0, 10, 1)]
        [InlineData(0, -1, 0, 10, 9)]  // left from the first wraps to the last
        [InlineData(9, 1, 0, 10, 0)]   // right from the last wraps to the first
        [InlineData(7, 1, 0, 10, 8)]   // right from a row's end goes on to the next row
        [InlineData(0, 1, 0, 1, 0)]    // one item: stays
        [InlineData(2, 0, 1, 10, 9)]   // down from the third: past the end, held on the last
        [InlineData(1, 0, -1, 10, 1)]  // up from the top row: held
        [InlineData(9, 0, -1, 10, 1)]  // up a row
        [InlineData(3, 0, 0, 0, -1)]   // an empty picker
        public void ArrowsMoveAlongAndBetweenRows(int index, int dx, int dy, int count, int expected) =>
            Assert.Equal(expected, PickerGrid.Move(index, dx, dy, count));
    }

    public class NitroxButtonsTests
    {
        [Fact]
        public void OnlyNitroxButtonsNotInTheListAreAdded() =>
            Assert.Equal(new[] { 1001, 1003 }, NitroxButtons.Missing(new[] { 0, 5, 1000, 1001, 1002, 1003 }, new[] { 0, 5, 1000, 1002 }));

        [Fact]
        public void NoneMissingGivesNone() => Assert.Empty(NitroxButtons.Missing(new[] { 0, 1, 1000 }, new[] { 0, 1, 1000 }));

        [Fact]
        public void TheGamesOwnButtonsAreNeverAdded() => Assert.Empty(NitroxButtons.Missing(new[] { 0, 1, 2, 999 }, new int[0]));

        [Fact]
        public void ADuplicatedValueIsAddedOnce() => Assert.Equal(new[] { 1000 }, NitroxButtons.Missing(new[] { 1000, 1000 }, new int[0]));
    }

    public class ExosuitLabelTests
    {
        [Theory]
        [InlineData(0, -4)] // left arm: LeftHand
        [InlineData(1, -3)] // right arm: RightHand
        [InlineData(2, 0)]  // the first module slot: Slot1's key
        [InlineData(3, 1)]
        [InlineData(5, 3)]
        public void TheArmsUseTheHandButtonsAndTheRestFollowSlotOne(int icon, int label) =>
            Assert.Equal(label, LabelText.ExosuitLabelIndex(icon));
    }

    public class StickGlowTests
    {
        [Fact]
        public void ItFollowsOutQuicklyAndBackSlowly()
        {
            var glow = new StickGlow();
            glow.Reset(0f);
            float outAfter = glow.Follow(100f, 0.1f);
            glow.Reset(100f);
            float inAfter = 100f - glow.Follow(0f, 0.1f);
            Assert.True(outAfter > 70f, $"out {outAfter}");
            Assert.True(inAfter < 25f, $"in {inAfter}");
        }

        [Fact]
        public void ItSettlesOnTheTarget()
        {
            var glow = new StickGlow();
            for (int i = 0; i < 300; i++)
            {
                glow.Follow(60f, 1f / 60f);
            }
            Assert.Equal(60f, glow.Distance, 2);
        }

        [Fact]
        public void ItNeverOvershootsAndANegativeStepDoesNothing()
        {
            var glow = new StickGlow();
            glow.Reset(10f);
            Assert.Equal(10f, glow.Follow(80f, -1f));
            Assert.True(glow.Follow(80f, 10f) <= 80f);
        }

        [Fact]
        public void TheSameTimeInSmallerStepsEndsInTheSamePlace()
        {
            var once = new StickGlow();
            var many = new StickGlow();
            once.Follow(100f, 0.2f);
            for (int i = 0; i < 20; i++)
            {
                many.Follow(100f, 0.01f);
            }
            Assert.Equal(once.Distance, many.Distance, 2);
        }
    }
}
