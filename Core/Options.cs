namespace QuickSlotsPlus.Core
{
    /// <summary>What is behind the wheels: a near-black disc, or the screen behind them blurred.</summary>
    public enum WheelBackdrop
    {
        Dark,
        Blur,
    }

    /// <summary>How a wheel picks the hovered item: the quick wheel on release, the overlay and the PDA's assign wheel on a press.</summary>
    public enum WheelSelectMode
    {
        /// <summary>Letting go of the wheel button equips the hovered item.</summary>
        QuickRelease,
        /// <summary>The wheel stays open until Submit / a click equips, or Cancel / the wheel button closes it.</summary>
        Confirm,
    }

    public enum WheelRelease
    {
        /// <summary>A quick tap that never aimed: close and step to the next / previous item instead.</summary>
        Step,
        /// <summary>Close and equip the hovered item.</summary>
        Apply,
        /// <summary>Leave it open for a confirm or cancel press.</summary>
        StayOpen,
    }

    public enum OverlayPause
    {
        /// <summary>Pause exactly when the game's own "Pause while PDA is open" setting would.</summary>
        SameAsPda,
        Always,
        Never,
    }

    public enum QuickbarStyle
    {
        Classic,
        ItemWheel,
    }
}
