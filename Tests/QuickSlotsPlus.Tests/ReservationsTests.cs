using System.Collections.Generic;
using System.Linq;
using QuickSlotsPlus.Core;
using Xunit;

namespace QuickSlotsPlus.Tests
{
    // Pinning from the overlay, the file it writes back, and when a reserved slot shows faint.
    public class ReservationsTests
    {
        private static Dictionary<string, int> Table(params (string tech, int slot)[] entries) => entries.ToDictionary(e => e.tech, e => e.slot);

        [Fact]
        public void ReservedForFindsTheSlotsItem()
        {
            var table = Table(("Knife", 2), ("Flare", -1), ("Scanner", 5));
            Assert.Equal("Knife", Reservations.ReservedFor(table, 2));
            Assert.Equal("Scanner", Reservations.ReservedFor(table, 5));
            Assert.Null(Reservations.ReservedFor(table, 1));
            Assert.Null(Reservations.ReservedFor(table, 0));
            Assert.Null(Reservations.ReservedFor(table, -1)); // "first empty", not a slot
        }

        [Fact]
        public void PerSlotListsEachSlotsItemWithinTheBar()
        {
            var slots = Reservations.PerSlot(Table(("Knife", 1), ("Flare", -1), ("Scanner", 3), ("Builder", 9)), 4);
            Assert.Equal(new[] { "Knife", null, "Scanner", null }, slots);
        }

        [Fact]
        public void PerSlotKeepsTheFirstOfTwoItemsForOneSlot()
        {
            Assert.Equal("Knife", Reservations.PerSlot(Table(("Knife", 2), ("Scanner", 2)), 3)[1]);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-3)]
        public void PerSlotWithNoSlotsIsEmpty(int count)
        {
            Assert.Empty(Reservations.PerSlot(Table(("Knife", 1)), count));
        }

        [Fact]
        public void PinningAddsTheItem()
        {
            var table = Reservations.TogglePin(Table(("Flare", -1)), "Knife", 3, out bool pinned);
            Assert.True(pinned);
            Assert.Equal(3, table["Knife"]);
            Assert.Equal(-1, table["Flare"]);
        }

        [Fact]
        public void PinningAgainUnpins()
        {
            var table = Reservations.TogglePin(Table(("Knife", 3), ("Flare", -1)), "Knife", 3, out bool pinned);
            Assert.False(pinned);
            Assert.False(table.ContainsKey("Knife"));
            Assert.Equal(-1, table["Flare"]);
        }

        [Fact]
        public void PinningAnotherItemToATakenSlotUnpinsTheFirst()
        {
            var table = Reservations.TogglePin(Table(("Knife", 3)), "Scanner", 3, out bool pinned);
            Assert.True(pinned);
            Assert.Equal(3, table["Scanner"]);
            Assert.False(table.ContainsKey("Knife"));
        }

        [Fact]
        public void PinningAnItemToAnotherSlotMovesIt()
        {
            var table = Reservations.TogglePin(Table(("Knife", 1)), "Knife", 4, out bool pinned);
            Assert.True(pinned);
            Assert.Equal(4, table["Knife"]);
            Assert.Single(table);
        }

        [Fact]
        public void PinningAFirstEmptyItemGivesItASlot()
        {
            var table = Reservations.TogglePin(Table(("Flare", -1)), "Flare", 2, out bool pinned);
            Assert.True(pinned);
            Assert.Equal(2, table["Flare"]);
        }

        [Fact]
        public void TogglePinLeavesTheOldTableAlone()
        {
            var old = Table(("Knife", 3));
            Reservations.TogglePin(old, "Scanner", 3, out _);
            Assert.Equal(3, old["Knife"]);
            Assert.Single(old);
        }

        [Fact]
        public void WrittenFileParsesBackToTheTable()
        {
            var table = Table(("Knife", 2), ("Flare", -1), ("Scanner", 20));
            Assert.Equal(table, AllowItems.Parse(Reservations.Write(null, table)));
        }

        [Fact]
        public void WritingKeepsTheOldComments()
        {
            const string old = "{\r\n    // my notes\r\n    \"Knife\": 2,\r\n    // \"Seaglide\": 4,\r\n    /* block\r\n       comment */\r\n    \"Flare\": -1\r\n}\r\n";
            string written = Reservations.Write(old, Table(("Flare", -1), ("Scanner", 3)));
            Assert.Contains("// my notes", written);
            Assert.Contains("// \"Seaglide\": 4,", written);
            Assert.Contains("/* block", written);
            Assert.DoesNotContain("\"Knife\"", written);
            Assert.Equal(Table(("Flare", -1), ("Scanner", 3)), AllowItems.Parse(written));
        }

        [Fact]
        public void WritingAnEmptyTableIsAnEmptyObject()
        {
            Assert.Empty(AllowItems.Parse(Reservations.Write("", new Dictionary<string, int>())));
        }

        [Fact]
        public void WritingEscapesNames()
        {
            var table = Table(("Odd\"Name", 1));
            Assert.Equal(table, AllowItems.Parse(Reservations.Write(null, table)));
        }

        [Theory]
        [InlineData("Knife", true, 0, true)]   // reserved, empty, none carried
        [InlineData("Knife", true, 1, false)]  // carrying one
        [InlineData("Knife", false, 0, false)] // the slot holds something
        [InlineData(null, true, 0, false)]     // not reserved
        public void FaintOnlyWhenReservedEmptyAndNoneCarried(string reserved, bool empty, int carried, bool faint)
        {
            Assert.Equal(faint, Reservations.ShowFaint(reserved, empty, carried));
        }

        [Fact]
        public void PinnedSlotKeepsOtherPickupsOut()
        {
            // After pinning the knife to slot 1, a scanner picked up goes to slot 2, and the knife to slot 1.
            var table = Reservations.TogglePin(new Dictionary<string, int>(), "Knife", 1, out _);
            var occupied = new bool[3];
            Assert.Equal(1, SlotPicker.PickSlot("Scanner", false, table, occupied));
            Assert.Equal(0, SlotPicker.PickSlot("Knife", true, table, occupied));
            Assert.Equal(-1, SlotPicker.PickSlot("Scanner", true, table, occupied));
        }
    }
}
