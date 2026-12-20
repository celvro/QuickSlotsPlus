using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using QuickSlotsPlus.Core;
using Xunit;
using Xunit.Abstractions;

namespace QuickSlotsPlus.Tests
{
    /*
     * Budgets for the code that runs on every item pickup and every label redraw.
     *
     * The budgets are per call and deliberately generous (several times what a normal PC measures), so
     * they only fail on a real regression, such as parsing the file on every call again. Each test prints
     * its timing; run with  dotnet test Tests\QuickSlotsPlus.Tests --logger "console;verbosity=detailed"
     * to see them. The in-game self-test (qsp_selftest) times the parts that need the game.
     */
    [Collection("Performance")]
    public sealed class PerformanceTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly string dir = Path.Combine(Path.GetTempPath(), "QuickSlotsPlusPerf", Guid.NewGuid().ToString("N"));

        public PerformanceTests(ITestOutputHelper output)
        {
            this.output = output;
            Directory.CreateDirectory(dir);
        }

        public void Dispose()
        {
            Directory.Delete(dir, true);
        }

        private double MicrosecondsPerCall(string name, int calls, Action action)
        {
            for (int i = 0; i < Math.Min(calls, 100); i++)
            {
                action(); // warm up the JIT and the file cache
            }

            var watch = Stopwatch.StartNew();
            for (int i = 0; i < calls; i++)
            {
                action();
            }
            watch.Stop();

            double perCall = watch.Elapsed.TotalMilliseconds * 1000.0 / calls;
            output.WriteLine($"{name}: {perCall:0.000} us/call over {calls} calls");
            return perCall;
        }

        private static string BigAllowItems()
        {
            var json = new StringBuilder("{\n");
            for (int i = 0; i < 200; i++)
            {
                json.Append("  // a comment line players often leave in\n");
                json.Append($"  \"TechType{i}\": {(i % 20) + 1},\n");
            }
            json.Append("  \"Knife\": 5\n}");
            return json.ToString();
        }

        [Fact]
        public void CachedAllowItemsLookupIsCheap()
        {
            string path = Path.Combine(dir, "allowItems.json");
            File.WriteAllText(path, BigAllowItems());
            var file = new CachedJsonFile<Dictionary<string, int>>(path, AllowItems.Parse, () => new Dictionary<string, int>());

            double perCall = MicrosecondsPerCall("cached allowItems.json Get()", 20000, () => file.Get());
            Assert.Equal(1, file.ReadCount);
            // A file timestamp check, not a parse. Parsing this file takes hundreds of microseconds.
            Assert.True(perCall < 100, $"cached Get() took {perCall:0.0} us per call, budget 100 us");
        }

        [Fact]
        public void CacheBeatsReparsingByAWideMargin()
        {
            string path = Path.Combine(dir, "allowItems.json");
            File.WriteAllText(path, BigAllowItems());
            var file = new CachedJsonFile<Dictionary<string, int>>(path, AllowItems.Parse, () => new Dictionary<string, int>());

            double cached = MicrosecondsPerCall("cached", 2000, () => file.Get());
            double reparsed = MicrosecondsPerCall("read + parse (old behaviour)", 2000, () => AllowItems.Parse(File.ReadAllText(path)));
            output.WriteLine($"speed-up: {reparsed / cached:0.0}x");
            Assert.True(reparsed > cached * 2, $"cache {cached:0.0} us vs reparse {reparsed:0.0} us");
        }

        [Fact]
        public void PickSlotOnAFullTwentySlotBarIsCheap()
        {
            var allowed = AllowItems.Parse(BigAllowItems());
            var occupied = new bool[20];
            for (int i = 0; i < 19; i++)
            {
                occupied[i] = true;
            }

            double perCall = MicrosecondsPerCall("PickSlot, 20 slots, 201 allowed items", 20000,
                () => SlotPicker.PickSlot("Flare", false, allowed, occupied));
            Assert.True(perCall < 50, $"PickSlot took {perCall:0.0} us per call, budget 50 us");
        }

        [Fact]
        public void LabelLookupIsCheap()
        {
            var custom = new Dictionary<string, string> { ["Alpha6"] = "Six" };
            string[] keys = { "Alpha6", "Alpha7", "Minus", "F5", "Keypad1" };
            double perCall = MicrosecondsPerCall("KeyCodeToString x5", 20000, () =>
            {
                foreach (string key in keys)
                {
                    LabelText.KeyCodeToString(key, custom);
                }
            });
            Assert.True(perCall < 20, $"label lookup took {perCall:0.0} us per call, budget 20 us");
        }

        [Fact]
        public void ResizeIsCheap()
        {
            var old = new object[20];
            double perCall = MicrosecondsPerCall("Bindings.Resize 20 -> 10", 20000, () => Bindings.Resize(old, 10));
            Assert.True(perCall < 10, $"Resize took {perCall:0.0} us per call, budget 10 us");
        }
    }
}
