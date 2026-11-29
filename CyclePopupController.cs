namespace ShortCutTool;

/// <summary>
/// The parts of <see cref="CyclePopup"/> the controller uses; lets the rules be unit tested.
/// </summary>
internal interface ICyclePopup
{
    /// <summary>False once the popup has started to fade out or has been closed.</summary>
    bool IsAlive { get; }

    int WindowCount { get; }

    void ShowPopup();

    void UpdateSelection(List<string> windowTitles, int selectedIndex);

    /// <summary>Fades out, then closes.</summary>
    void DismissPopup();

    /// <summary>Closes immediately, without fading.</summary>
    void CloseNow();
}

/// <summary>
/// Owns the single cycling popup. Every method must be called on the UI thread, which
/// serialises them; the keyboard hook already runs there and cycle tasks marshal to it.
/// </summary>
/// <remarks>
/// Each fired shortcut gets an increasing sequence number. Releasing the modifiers dismisses
/// everything up to the latest number, so a popup request that arrives after the release (the
/// cycle runs on a background task) is ignored instead of leaving a popup stuck on screen.
/// </remarks>
internal sealed class CyclePopupController
{
    private readonly Func<List<string>, int, ICyclePopup> _createPopup;
    private ICyclePopup? _active;
    private long _dismissedThrough;

    public CyclePopupController(Func<List<string>, int, ICyclePopup> createPopup)
    {
        _createPopup = createPopup;
    }

    /// <summary>
    /// Shows the popup, or updates the one already on screen, for the shortcut press <paramref name="sequence"/>.
    /// </summary>
    public void Show(long sequence, List<string> windowTitles, int selectedIndex)
    {
        if (sequence <= _dismissedThrough)
            return; // the keys were released before this request arrived

        if (_active is { IsAlive: true } popup && popup.WindowCount == windowTitles.Count)
        {
            popup.UpdateSelection(windowTitles, selectedIndex);
            return;
        }

        // None yet, already fading out, or a window opened/closed mid-cycle: start a fresh list.
        _active?.CloseNow();
        _active = _createPopup(windowTitles, selectedIndex);
        _active.ShowPopup();
    }

    /// <summary>
    /// Dismisses the popup and cancels any still-pending request for presses up to <paramref name="throughSequence"/>.
    /// </summary>
    public void Dismiss(long throughSequence)
    {
        _dismissedThrough = Math.Max(_dismissedThrough, throughSequence);

        var popup = _active;
        _active = null;
        if (popup is { IsAlive: true })
            popup.DismissPopup();
    }
}
