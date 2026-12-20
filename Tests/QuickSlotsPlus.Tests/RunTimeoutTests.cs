using QuickSlotsPlus.Core;
using Xunit;

namespace QuickSlotsPlus.Tests
{
    public class RunTimeoutTests
    {
        [Fact]
        public void NoHistoryAllowsAWholeFirstRun() => Assert.Equal(RunTimeout.FirstRun, RunTimeout.For(new double[0]));

        [Fact]
        public void ShortRunsKeepTheMinimum() => Assert.Equal(RunTimeout.Minimum, RunTimeout.For(new[] { 3.0, 4.0 }));

        [Fact]
        public void TimeoutGrowsWithTheAverage()
        {
            Assert.Equal(22.1, RunTimeout.For(new[] { 12.0, 12.2 }), 3); // 12.1 + 10 s of slack
            Assert.Equal(60, RunTimeout.For(new[] { 40.0 }), 3);       // half as long again
            Assert.True(RunTimeout.For(new[] { 30.0 }) > RunTimeout.For(new[] { 20.0 }));
        }

        [Fact]
        public void HistoryKeepsTheNewestRuns()
        {
            var runs = new System.Collections.Generic.List<double>();
            string text = "";
            for (int i = 1; i <= 15; i++)
            {
                text = RunTimeout.Add(runs, i);
                runs = RunTimeout.Parse(text);
            }
            Assert.Equal(RunTimeout.Remembered, runs.Count);
            Assert.Equal(6, runs[0]);
            Assert.Equal(15, runs[^1]);
        }

        [Fact]
        public void BadLinesAreSkipped() => Assert.Equal(new[] { 12.5, 3 }, RunTimeout.Parse("12.5\r\nnope\n-1\n\n3\n"));
    }
}
