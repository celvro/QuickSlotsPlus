using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace QuickSlotsPlus.Core
{
    /*
     * The self-test's timeout, which grows with the run: it remembers how long the last runs that
     * passed took and allows half as long again on top of their average (at least Minimum, and never
     * under 10 s of slack), so new tests never trip it just by making the run longer. With no passed run
     * remembered (a new install, or the file deleted) nothing is known, so the first run gets FirstRun:
     * a full run takes about a minute, and since only a passed run is remembered, a shorter first timeout
     * could never let one pass.
     */
    public static class RunTimeout
    {
        public const double Minimum = 15;
        public const double FirstRun = 300;
        public const int Remembered = 10;

        public static double For(IEnumerable<double> passedRuns)
        {
            var runs = passedRuns?.Where(s => s > 0 && !double.IsNaN(s) && !double.IsInfinity(s)).ToList() ?? new List<double>();
            if (runs.Count == 0)
            {
                return FirstRun;
            }
            double average = runs.Average();
            return Math.Max(Minimum, Math.Max(average * 1.5, average + 10));
        }

        /// <summary>The history file's lines (one run's seconds each), newest last; bad lines are skipped.</summary>
        public static List<double> Parse(string text)
        {
            var runs = new List<double>();
            foreach (string line in (text ?? "").Split('\n'))
            {
                if (double.TryParse(line.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && seconds > 0)
                {
                    runs.Add(seconds);
                }
            }
            return runs;
        }

        /// <summary>The history with a passing run added, keeping the newest Remembered.</summary>
        public static string Add(List<double> runs, double seconds)
        {
            var kept = new List<double>(runs) { seconds };
            if (kept.Count > Remembered)
            {
                kept.RemoveRange(0, kept.Count - Remembered);
            }
            return string.Join("\n", kept.Select(s => s.ToString("0.00", CultureInfo.InvariantCulture))) + "\n";
        }
    }
}
