using System;

namespace QuickSlotsPlus.Core
{
    /// <summary>The HUD popup: fully shown for hold seconds, then fading out over fade seconds.</summary>
    /*
     * The short slide of the popup when previous / next steps: each item starts one spot along the arc
     * (where it stood before the step) and eases into its new spot, so the arc visibly turns the way
     * the step went. A slot picked with its own hotkey jumps instead.
     */
    public static class PopupSwipe
    {
        public const float Seconds = 0.09f;

        /// <summary>0 at the start of the slide, 1 when it is done; eased out so it settles softly.</summary>
        public static float Progress(float elapsed, float seconds = Seconds)
        {
            if (seconds <= 0f || elapsed >= seconds)
            {
                return 1f;
            }
            if (elapsed <= 0f)
            {
                return 0f;
            }
            float t = elapsed / seconds;
            return 1f - (1f - t) * (1f - t);
        }

        /// <summary>The arc spot an item starts its slide from, after a step in direction (+1 next, -1 previous).</summary>
        public static int FromIndex(int index, int direction) => index + Math.Sign(direction);
    }

    public static class PopupFade
    {
        public static float Alpha(float elapsed, float hold, float fade)
        {
            if (elapsed < 0f)
            {
                return 0f;
            }
            if (elapsed <= hold)
            {
                return 1f;
            }
            if (fade <= 0f)
            {
                return 0f;
            }
            float alpha = 1f - (elapsed - hold) / fade;
            return alpha < 0f ? 0f : alpha;
        }
    }
}
