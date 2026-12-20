using System.Collections.Generic;
using Newtonsoft.Json;

namespace QuickSlotsPlus.Core
{
    /*
     * Turns key names into the short text drawn under each quick slot.
     * This class uses no Unity or game types, so the unit tests can run it.
     */
    public static class LabelText
    {
        /// <summary>Parses customLabels.json. Throws JsonException when it is malformed; never returns null.</summary>
        public static Dictionary<string, string> ParseCustomLabels(string json)
        {
            return JsonConvert.DeserializeObject<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();
        }

        /// <summary>Custom labels first, then the built-in symbol labels, then the key name itself.</summary>
        public static string KeyCodeToString(string keyCode, IReadOnlyDictionary<string, string> customLabels)
        {
            if (keyCode == null)
            {
                return "";
            }
            if (customLabels != null && customLabels.TryGetValue(keyCode, out string custom))
            {
                return custom;
            }
            if (DefaultLabels.TryGetValue(keyCode, out char label))
            {
                return label.ToString();
            }
            return keyCode;
        }

        /* https://gist.github.com/b-cancel/c516990b8b304d47188a7fa8be9a1ad9
         *
         * You'd think a method exists for this...
         */
        /*
         * In the Prawn Suit the first two slots are its arms, on the left and right hand buttons, and the
         * rest follow slot 1's binding on: the label index (as LabelUtil.GetSlotKeyText reads it, with
         * LeftHand -4, RightHand -3, CycleNext -2, CyclePrev -1 and Slot1 0) for icon index.
         */
        public static int ExosuitLabelIndex(int index) => index < 2 ? index - 4 : index - 2;

        public static readonly Dictionary<string, char> DefaultLabels = new Dictionary<string, char>()
        {
          //-------------------------LOGICAL mappings-------------------------
          {"None", ' ' },

          //KeyPad Numbers
          {"Keypad1", '1'},
          {"Keypad2", '2'},
          {"Keypad3", '3'},
          {"Keypad4", '4'},
          {"Keypad5", '5'},
          {"Keypad6", '6'},
          {"Keypad7", '7'},
          {"Keypad8", '8'},
          {"Keypad9", '9'},
          {"Keypad0", '0'},

          //Other Symbols
          {"Exclaim", '!'},
          {"At", '@'},
          {"Hash", '#'},
          {"Dollar", '$'},
          {"Caret", '^'},
          {"Ampersand", '&'},
          {"Asterisk", '*'},
          {"LeftParen", '('},
          {"RightParen", ')'},
          {"Plus", '+'},
          {"Comma", ','},
          {"Minus", '-'},
          {"Period", '.'},
          {"Slash", '/'},
          {"Colon", ':'},
          {"Semicolon", ';'},
          {"Less", '<'},
          {"Equals", '='},
          {"Greater", '>'},
          {"Question", '?'},
          {"LeftBracket", '['},
          {"Backslash", '\\' },
          {"RightBracket", ']'},
          {"Underscore", '_'},
          {"BackQuote", '`'},
          {"Quote", '\'' },
          {"DoubleQuote", '"'},

          //-------------------------NON-LOGICAL mappings-------------------------

          //Alpha Numbers
          {"Alpha1", '1'},
          {"Alpha2", '2'},
          {"Alpha3", '3'},
          {"Alpha4", '4'},
          {"Alpha5", '5'},
          {"Alpha6", '6'},
          {"Alpha7", '7'},
          {"Alpha8", '8'},
          {"Alpha9", '9'},
          {"Alpha0", '0'},

          {"KeypadPeriod", '.'},
          {"KeypadDivide", '/'},
          {"KeypadMultiply", '*'},
          {"KeypadMinus", '-'},
          {"KeypadPlus", '+'},
          {"KeypadEquals", '='},
        };
    }
}
