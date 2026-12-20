namespace QuickSlotsPlus.Utility
{
    /*
     * Text the mod shows outside the options menu. Every key here must be in each Localization/*.json;
     * tools/Test-Release.ps1 checks that. English is the fallback for when the game's Language isn't up
     * yet (errors during Awake) or a key is missing.
     */
    internal static class Translations
    {
        public const string ErrorReadingFileKey = "ErrorReadingFile";
        private const string ErrorReadingFileEnglish = "Error reading {0}";

        public static string ErrorReadingFile(string fileName, string detail)
        {
            return string.Format(Get(ErrorReadingFileKey, ErrorReadingFileEnglish), fileName) + "\n" + detail;
        }

        public static string Get(string key, string english)
        {
            Language language = Language.main;
            if (language == null)
            {
                return english;
            }

            return language.TryGet(key, out string text) && !string.IsNullOrEmpty(text) ? text : english;
        }
    }
}
