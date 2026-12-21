using System.Collections.Generic;
using Newtonsoft.Json;
using QuickSlotsPlus.Core;
using Xunit;

namespace QuickSlotsPlus.Tests
{
    public class AllowItemsTests
    {
        [Fact]
        public void ParsesReadmeExample()
        {
            var allowed = AllowItems.Parse("{\n    \"Knife\": 5,\n    \"Flare\": -1\n}");
            Assert.Equal(5, allowed["Knife"]);
            Assert.Equal(-1, allowed["Flare"]);
        }

        [Fact]
        public void StripsLineAndBlockComments()
        {
            string json = "{\n" +
                          "  // \"Knife\": 1,\n" +
                          "  \"Flare\": 2,\n" +
                          "  /*\n  \"Scanner\": 3,\n  */\n" +
                          "  \"Builder\": 4\n" +
                          "}";
            var allowed = AllowItems.Parse(json);
            Assert.Equal(new[] { "Builder", "Flare" }, Sorted(allowed.Keys));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   \n  ")]
        [InlineData("null")]
        [InlineData("// \"Knife\": 1")]
        [InlineData("/*\n\"Knife\": 1\n*/")]
        public void EmptyOrAllCommentsGivesEmptyNotNull(string json)
        {
            // Used to deserialize to null, and the next pickup threw NullReferenceException.
            var allowed = AllowItems.Parse(json);
            Assert.NotNull(allowed);
            Assert.Empty(allowed);
        }

        [Theory]
        [InlineData("{ \"Knife\": 1, }x")]
        [InlineData("{ \"Knife\": }")]
        [InlineData("{ \"Knife\" 1 }")]
        [InlineData("[1, 2]")]
        public void MalformedThrowsJsonException(string json)
        {
            Assert.ThrowsAny<JsonException>(() => AllowItems.Parse(json));
        }

        [Fact]
        public void NonNumericSlotThrowsJsonException()
        {
            Assert.ThrowsAny<JsonException>(() => AllowItems.Parse("{ \"Knife\": \"five\" }"));
        }

        private static List<string> Sorted(IEnumerable<string> keys)
        {
            var list = new List<string>(keys);
            list.Sort(System.StringComparer.Ordinal);
            return list;
        }
    }

    public class SlotPickerTests
    {
        private static readonly Dictionary<string, int> None = new();

        private static bool[] Slots(int count, params int[] occupiedIndexes)
        {
            var slots = new bool[count];
            foreach (int i in occupiedIndexes)
            {
                slots[i] = true;
            }
            return slots;
        }

        [Fact]
        public void EnabledGoesToFirstEmpty()
        {
            Assert.Equal(2, SlotPicker.PickSlot("Knife", false, None, Slots(10, 0, 1)));
        }

        [Fact]
        public void DisabledLeavesUnlistedItemsOff()
        {
            Assert.Equal(-1, SlotPicker.PickSlot("Knife", true, None, Slots(10)));
        }

        [Fact]
        public void DisabledStillBindsListedItems()
        {
            var allowed = new Dictionary<string, int> { ["Flare"] = -1 };
            Assert.Equal(0, SlotPicker.PickSlot("Flare", true, allowed, Slots(10)));
        }

        [Fact]
        public void ReservedSlotIsUsedEvenWhenOccupied()
        {
            var allowed = new Dictionary<string, int> { ["Knife"] = 5 };
            Assert.Equal(4, SlotPicker.PickSlot("Knife", true, allowed, Slots(10, 4)));
        }

        [Fact]
        public void MustBindIgnoresTheOption()
        {
            Assert.Equal(0, SlotPicker.PickSlot("FireExtinguisher", true, None, Slots(5), mustBind: true));
        }

        [Fact]
        public void MustBindUsesAReservedSlotWhenEveryEmptyOneIsReserved()
        {
            var allowed = new Dictionary<string, int> { ["Knife"] = 1, ["Scanner"] = 2, ["Flashlight"] = 3, ["Builder"] = 4, ["Seaglide"] = 5 };
            Assert.Equal(-1, SlotPicker.PickSlot("FireExtinguisher", false, allowed, Slots(5)));
            Assert.Equal(0, SlotPicker.PickSlot("FireExtinguisher", true, allowed, Slots(5), mustBind: true));
            Assert.Equal(2, SlotPicker.PickSlot("FireExtinguisher", true, allowed, Slots(5, 0, 1), mustBind: true));
        }

        [Fact]
        public void MustBindStillPrefersAFreeSlotThatIsNotReserved()
        {
            var allowed = new Dictionary<string, int> { ["Knife"] = 1 };
            Assert.Equal(1, SlotPicker.PickSlot("FireExtinguisher", true, allowed, Slots(5), mustBind: true));
        }

        [Fact]
        public void MustBindOnAFullBarFindsNothing()
        {
            Assert.Equal(-1, SlotPicker.PickSlot("FireExtinguisher", true, None, Slots(3, 0, 1, 2), mustBind: true));
            Assert.Equal(-1, SlotPicker.PickSlot("FireExtinguisher", true, None, Slots(0), mustBind: true));
        }

        [Fact]
        public void OtherItemsSkipReservedSlots()
        {
            var allowed = new Dictionary<string, int> { ["Knife"] = 1, ["Scanner"] = 2 };
            Assert.Equal(2, SlotPicker.PickSlot("Flare", false, allowed, Slots(10)));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(11)]
        [InlineData(21)]
        public void ReservedSlotOutsideTheBarFallsBackToFirstEmpty(int reserved)
        {
            var allowed = new Dictionary<string, int> { ["Knife"] = reserved };
            Assert.Equal(1, SlotPicker.PickSlot("Knife", true, allowed, Slots(10, 0)));
        }

        [Fact]
        public void FullBarGivesMinusOne()
        {
            Assert.Equal(-1, SlotPicker.PickSlot("Knife", false, None, Slots(3, 0, 1, 2)));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(5)]
        [InlineData(20)]
        public void EverySlotCountFromMinToMax(int count)
        {
            int expected = count == 0 ? -1 : 0;
            Assert.Equal(expected, SlotPicker.PickSlot("Knife", false, None, Slots(count)));

            var allowed = new Dictionary<string, int> { ["Knife"] = count };
            Assert.Equal(count - 1 < 0 ? -1 : count - 1, SlotPicker.PickSlot("Knife", true, allowed, Slots(count)));
        }

        [Fact]
        public void AllSlotsReservedLeavesUnlistedItemsOff()
        {
            var allowed = new Dictionary<string, int>();
            for (int i = 1; i <= 5; i++)
            {
                allowed["Item" + i] = i;
            }
            Assert.Equal(-1, SlotPicker.PickSlot("Knife", false, allowed, Slots(5)));
        }
    }

    public class BindingsTests
    {
        [Fact]
        public void ShrinkingKeepsTheFirstSlots()
        {
            var old = new[] { "a", "b", "c", "d" };
            Assert.Equal(new[] { "a", "b" }, Bindings.Resize(old, 2));
        }

        [Fact]
        public void GrowingPadsWithEmptySlots()
        {
            var old = new[] { "a", "b" };
            Assert.Equal(new[] { "a", "b", null, null }, Bindings.Resize(old, 4));
        }

        [Fact]
        public void ShrinkThenGrowLosesOnlyWhatDidNotFit()
        {
            var old = new[] { "a", "b", "c", "d", "e", "f" };
            Assert.Equal(new[] { "a", "b", "c", null, null, null }, Bindings.Resize(Bindings.Resize(old, 3), 6));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void ZeroOrNegativeGivesEmpty(int count)
        {
            Assert.Empty(Bindings.Resize(new[] { "a" }, count));
        }

        [Fact]
        public void NullOldBindingIsAllowed()
        {
            Assert.Equal(new string[3], Bindings.Resize<string>(null, 3));
        }
    }
}
