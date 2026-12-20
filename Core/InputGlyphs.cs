using System;
using System.Text.RegularExpressions;

namespace QuickSlotsPlus.Core
{
    public static class InputGlyphs
    {
        private static readonly Regex MiddleButton = new Regex(
            @"(?:<color=(#[0-9A-Fa-f]{6,8})>)?(?<!name="")\b(?:middleButton|MouseButtonMiddle|Mouse2)\b(?:</color>)?",
            RegexOptions.IgnoreCase);

        /*
         * The games show the middle mouse button as the word "middleButton", though their sprite font
         * (InputSymbols) has a MouseButtonMiddle glyph next to the left and right buttons' ones. Use it,
         * in the colour the text had. A sprite tag already there (name="MouseButtonMiddle") is left alone.
         */
        public static string Glyphs(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf("iddle", StringComparison.OrdinalIgnoreCase) < 0 && text.IndexOf("Mouse2", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return text;
            }
            return MiddleButton.Replace(text, m => m.Groups[1].Success
                ? $"<sprite name=\"MouseButtonMiddle\" color={m.Groups[1].Value}>"
                : "<sprite name=\"MouseButtonMiddle\">");
        }
    }
}
