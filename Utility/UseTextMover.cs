using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Utility
{
    /*
     * Moves the game's tool and vehicle prompt (HandReticle's use text) up under the compass while the
     * item wheel's HUD sits at the bottom centre, where the prompt would be, and puts it back after.
     * ItemWheel owns one and calls Move each frame just before the canvases are drawn.
     */
    internal sealed class UseTextMover
    {
        private const float UseTextBelowTop = 190f;
        // Half a prompt line: the top line's middle sits on UseTextBelowTop, its top edge this much above.
        private const float UseLineHalf = 16f;
        // What was moved to put the prompt under the compass, and where it was; null while nothing is moved.
        private RectTransform useMover, useSub;
        private Vector3 useMoverHome, useSubHome;
        // The subscript's place among the prompt lines before it was put first, or -1.
        private int useSubIndex = -1;
        private string useLastText, useLastSub;
        private static readonly Vector3[] Corners = new Vector3[4];

        /*
         * Called just before the canvases are drawn, with up while the HUD is at the bottom centre.
         * The game's tool and vehicle prompt at the bottom of the screen ("Release (R2)" with a fish in
         * hand, "Power 100 %" under the Seaglide's) sits where the bottom-centre HUD is. With that
         * layout it moves up under the compass. The subscript line (a tool's power) goes first there, so
         * it stays put while the line under it comes and goes as tools are cycled. The game lays the
         * lines out again when their text changes, so when it has this lays them out at once and puts
         * the top of the block back on its mark, rather than a frame late.
         */
        internal void Move(bool up)
        {
            if (!up && useMover == null)
            {
                return; // nothing moved, nothing to put back
            }
            HandReticle reticle = HandReticle.main;
            if (reticle == null || reticle.compTextUse == null)
            {
                return;
            }
            Canvas canvas = reticle.compTextUse.canvas != null ? reticle.compTextUse.canvas.rootCanvas : null;
            if (canvas == null)
            {
                return;
            }
            RectTransform canvasRect = (RectTransform)canvas.transform;
            RectTransform line = reticle.compTextUse.rectTransform;
            // The lines sit in a layout group (UseCanvas) that places them again when their text changes:
            // move the group, which nothing lays out, and both lines go with it.
            RectTransform mover = line;
            if (line.parent is RectTransform group && group.GetComponent<LayoutGroup>() != null && group != canvasRect)
            {
                mover = group;
            }
            RectTransform subLine = reticle.compTextUseSubscript != null ? reticle.compTextUseSubscript.rectTransform : null;
            bool inGroup = mover != line && subLine != null && subLine.parent == mover;
            RectTransform sub = subLine != null && !subLine.IsChildOf(mover) ? subLine : null;
            if (!up)
            {
                if (useMover != null)
                {
                    if (useSubIndex >= 0 && subLine != null && subLine.parent == useMover)
                    {
                        subLine.SetSiblingIndex(useSubIndex);
                    }
                    useSubIndex = -1;
                    useMover.localPosition = useMoverHome;
                    if (useSub != null)
                    {
                        useSub.localPosition = useSubHome;
                    }
                    useMover = useSub = null;
                }
                return;
            }
            if (useMover != mover)
            {
                useMover = mover;
                useMoverHome = mover.localPosition;
                useSub = sub;
                useSubHome = sub != null ? sub.localPosition : Vector3.zero;
            }
            if (inGroup)
            {
                if (useSubIndex < 0)
                {
                    useSubIndex = subLine.GetSiblingIndex();
                }
                if (subLine.GetSiblingIndex() > line.GetSiblingIndex())
                {
                    subLine.SetSiblingIndex(line.GetSiblingIndex());
                }
                // Lay the block out now when its text changed, so it is measured as it will be drawn.
                string text = reticle.compTextUse.text, subText = reticle.compTextUseSubscript.text;
                if (text != useLastText || subText != useLastSub)
                {
                    useLastText = text;
                    useLastSub = subText;
                    LayoutRebuilder.ForceRebuildLayoutImmediate(mover);
                }
                // The block's top edge on the mark, whichever lines are showing.
                mover.GetWorldCorners(Corners);
                float top = canvasRect.InverseTransformPoint(Corners[1]).y;
                Nudge(canvasRect, mover, canvasRect.rect.yMax - UseTextBelowTop + UseLineHalf - top);
                return;
            }
            // Put the tool line itself on the mark, whatever the group's size and pivot.
            float dy = canvasRect.rect.yMax - UseTextBelowTop - CanvasY(canvasRect, line);
            Nudge(canvasRect, mover, dy);
            if (sub != null)
            {
                Nudge(canvasRect, sub, dy);
            }
        }

        private static float CanvasY(RectTransform canvasRect, RectTransform rect) => canvasRect.InverseTransformPoint(rect.position).y;

        private static void Nudge(RectTransform canvasRect, RectTransform rect, float dy)
        {
            if (Mathf.Abs(dy) >= 0.5f)
            {
                rect.position += canvasRect.TransformVector(new Vector3(0f, dy, 0f));
            }
        }

        /// <summary>For the self-test: where the tool prompt's subscript line is, from the root canvas's top edge.</summary>
        internal static float SubscriptFromTop
        {
            get => FromTop(HandReticle.main != null ? HandReticle.main.compTextUseSubscript : null);
        }

        /// <summary>For the self-test: where the tool prompt is, in the root canvas, from its top edge.</summary>
        internal static float TextFromTop
        {
            get => FromTop(HandReticle.main != null ? HandReticle.main.compTextUse : null);
        }

        private static float FromTop(TextMeshProUGUI text)
        {
            if (text == null || text.canvas == null)
            {
                return -1f;
            }
            RectTransform canvasRect = (RectTransform)text.canvas.rootCanvas.transform;
            return canvasRect.rect.yMax - CanvasY(canvasRect, text.rectTransform);
        }
    }
}
