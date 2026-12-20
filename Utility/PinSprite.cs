using System.Text.RegularExpressions;
using UnityEngine;

namespace QuickSlotsPlus.Utility
{
    /*
     * The pin shown on a reserved (pinned) quick slot. The game's pinned recipes draw their pin from the
     * crafting menu's prefab, so it may not be loaded when the HUD is: a loaded sprite named like a pin
     * is used if there is one, else a push pin drawn here, white so it can be tinted.
     */
    internal static class PinSprite
    {
        private static Sprite sprite;
        private static readonly Regex PinName = new(@"^(icon_?|ui_?)?pin(ned)?(_?icon)?$", RegexOptions.IgnoreCase);

        /// <summary>Whether the pin is the game's own sprite (else it was drawn), for the self-test.</summary>
        internal static bool FromGame { get; private set; }

        public static Sprite Get()
        {
            if (sprite != null)
            {
                return sprite;
            }
            foreach (Sprite loaded in Resources.FindObjectsOfTypeAll<Sprite>())
            {
                if (loaded != null && PinName.IsMatch(loaded.name))
                {
                    FromGame = true;
                    return sprite = loaded;
                }
            }
            FromGame = false;
            return sprite = Draw();
        }

        // A push pin tilted 45 degrees: a round head, a collar and a needle, anti-aliased.
        private static Sprite Draw()
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "QuickSlotsPlusPin" };
            var pixels = new Color32[size * size];
            const float c = 0.70710678f; // cos 45, sin 45
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Into the pin's own frame: centred, turned so the pin points to the bottom left.
                    float px = x + 0.5f - size / 2f, py = y + 0.5f - size / 2f;
                    float u = c * px - c * py, v = c * px + c * py;
                    float head = 11f - Mathf.Sqrt(u * u + (v - 12f) * (v - 12f));
                    float collar = Mathf.Min(9f - Mathf.Abs(u), 3f - Mathf.Abs(v - 1f));
                    float needle = Mathf.Min(1.6f - Mathf.Abs(u), Mathf.Min(v + 26f, 2f - v));
                    float inside = Mathf.Max(head, Mathf.Max(collar, needle));
                    // A darker rim on the head, so the pin reads on a light icon too.
                    float shade = head > 0f && head < 2.5f ? 0.75f : 1f;
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(inside + 0.5f) * 255f);
                    byte g = (byte)Mathf.RoundToInt(255f * shade);
                    pixels[y * size + x] = new Color32(g, g, g, a);
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            Sprite drawn = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            drawn.name = "QuickSlotsPlusPin";
            return drawn;
        }
    }
}
