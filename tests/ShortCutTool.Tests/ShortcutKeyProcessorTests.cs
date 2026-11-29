using System.Windows.Forms;
using ShortCutTool;
using Xunit;

namespace ShortCutTool.Tests;

public class ShortcutKeyProcessorTests
{
    private static readonly ShortcutMapping Code = new() { Key = "C", UseMeh = true, UseHyperForReverse = true, ApplicationPath = @"C:\code.exe" };
    private static readonly ShortcutMapping Notepad = new() { Key = "N", UseMeh = true, UseHyperForReverse = false, ApplicationPath = @"C:\notepad.exe" };
    private static readonly ShortcutMapping Terminal = new() { Key = "1", UseMeh = true, UseHyperForReverse = true, ApplicationPath = @"C:\wt.exe" };

    private static ShortcutKeyProcessor Create(HoldTrigger trigger = HoldTrigger.None)
    {
        var processor = new ShortcutKeyProcessor(trigger);
        processor.Register(Code);
        processor.Register(Notepad);
        processor.Register(Terminal);
        return processor;
    }

    private static KeyDecision Down(ShortcutKeyProcessor p, Keys key, bool extended = false) => p.Process(key, isKeyDown: true, extended);
    private static KeyDecision Up(ShortcutKeyProcessor p, Keys key) => p.Process(key, isKeyDown: false);

    private static void PressMeh(ShortcutKeyProcessor p)
    {
        Down(p, Keys.LControlKey);
        Down(p, Keys.LMenu);
        Down(p, Keys.LShiftKey);
    }

    private static void AssertPassThrough(KeyDecision d)
    {
        Assert.False(d.Suppress);
        Assert.Null(d.Shortcut);
        Assert.Null(d.Inject);
    }

    private static void AssertFires(KeyDecision d, ShortcutMapping expected, bool reverse)
    {
        Assert.True(d.Suppress);
        Assert.Same(expected, d.Shortcut);
        Assert.Equal(reverse, d.Reverse);
        Assert.Null(d.Inject);
    }

    // ---- Meh / Hyper (unchanged behaviour) ----

    [Fact]
    public void Meh_PlusKey_FiresForward()
    {
        var p = Create();
        PressMeh(p);
        AssertFires(Down(p, Keys.C), Code, reverse: false);
    }

    [Fact]
    public void Hyper_PlusKey_FiresReverse()
    {
        var p = Create();
        PressMeh(p);
        Down(p, Keys.LWin);
        AssertFires(Down(p, Keys.C), Code, reverse: true);
    }

    [Fact]
    public void Hyper_OnShortcutWithoutReverse_PassesThrough()
    {
        var p = Create();
        PressMeh(p);
        Down(p, Keys.LWin);
        AssertPassThrough(Down(p, Keys.N));
    }

    [Fact]
    public void KeyWithoutModifiers_PassesThrough()
    {
        AssertPassThrough(Down(Create(), Keys.C));
    }

    [Theory]
    [InlineData(Keys.D1)]
    [InlineData(Keys.NumPad1)]
    public void DigitShortcuts_Fire(Keys key)
    {
        // Regression: digits used to be matched by enum name ("D1") and never fired.
        var p = Create();
        PressMeh(p);
        AssertFires(Down(p, key), Terminal, reverse: false);
    }

    [Fact]
    public void Popup_IsDismissed_WhenMehFullyReleased()
    {
        var p = Create();
        PressMeh(p);
        Down(p, Keys.C);
        Assert.False(Up(p, Keys.C).DismissPopup);
        Assert.False(Up(p, Keys.LControlKey).DismissPopup);
        Assert.False(Up(p, Keys.LMenu).DismissPopup);
        Assert.True(Up(p, Keys.LShiftKey).DismissPopup);
    }

    [Fact]
    public void WithoutHoldTrigger_EscapeIsUntouched()
    {
        var p = Create();
        AssertPassThrough(Down(p, Keys.Escape));
        AssertPassThrough(Up(p, Keys.Escape));
    }

    // ---- Hold Escape ----

    [Fact]
    public void Escape_TappedAlone_IsReplayedOnRelease()
    {
        var p = Create(HoldTrigger.Escape);

        Assert.True(Down(p, Keys.Escape).Suppress);
        var up = Up(p, Keys.Escape);

        Assert.True(up.Suppress);
        Assert.Equal(new[] { new SyntheticKey(Keys.Escape, false), new SyntheticKey(Keys.Escape, true) }, up.Inject);
        Assert.False(p.TriggerHeld);
    }

    [Fact]
    public void Escape_PlusKey_FiresForward_AndEscapeIsSwallowed()
    {
        var p = Create(HoldTrigger.Escape);

        Down(p, Keys.Escape);
        AssertFires(Down(p, Keys.C), Code, reverse: false);
        Assert.False(Up(p, Keys.C).DismissPopup); // popup stays while Escape is held

        var up = Up(p, Keys.Escape);
        Assert.True(up.Suppress);
        Assert.Null(up.Inject);          // no stray Escape reaches the app
        Assert.True(up.DismissPopup);
    }

    [Fact]
    public void Escape_ShiftKey_FiresReverse()
    {
        var p = Create(HoldTrigger.Escape);

        Down(p, Keys.Escape);
        AssertPassThrough(Down(p, Keys.LShiftKey));
        AssertFires(Down(p, Keys.C), Code, reverse: true);
    }

    [Fact]
    public void Escape_HeldAcrossPresses_FiresEachTime()
    {
        var p = Create(HoldTrigger.Escape);

        Down(p, Keys.Escape);
        AssertFires(Down(p, Keys.C), Code, reverse: false);
        Up(p, Keys.C);
        AssertFires(Down(p, Keys.C), Code, reverse: false);
    }

    [Fact]
    public void Escape_AutoRepeat_IsSwallowedWhileHeld()
    {
        var p = Create(HoldTrigger.Escape);

        Down(p, Keys.Escape);
        Assert.True(Down(p, Keys.Escape).Suppress);
        Assert.True(Down(p, Keys.Escape).Suppress);
        Assert.Equal(2, Up(p, Keys.Escape).Inject!.Count); // still a single tap
    }

    [Fact]
    public void Escape_PlusOtherKey_ReplaysEscapeThenKey_AndThenStepsAside()
    {
        var p = Create(HoldTrigger.Escape);

        Down(p, Keys.Escape);
        var x = Down(p, Keys.X, extended: true);

        Assert.True(x.Suppress);
        Assert.Null(x.Shortcut);
        Assert.Equal(new[] { new SyntheticKey(Keys.Escape, false), new SyntheticKey(Keys.X, false, true) }, x.Inject);

        AssertPassThrough(Up(p, Keys.X));
        AssertPassThrough(Down(p, Keys.C));   // Escape has been handed to the app; no more shortcuts
        var up = Up(p, Keys.Escape);
        Assert.False(up.Suppress);            // the app sees the real release
        Assert.Null(up.Inject);
    }

    [Fact]
    public void Escape_WithCtrl_IsNotAShortcut()
    {
        var p = Create(HoldTrigger.Escape);

        Down(p, Keys.Escape);
        Down(p, Keys.LControlKey);
        var c = Down(p, Keys.C);

        Assert.Null(c.Shortcut);
        Assert.Equal(Keys.Escape, c.Inject![0].Key);
    }

    [Fact]
    public void Escape_ShiftOnShortcutWithoutReverse_IsNotAShortcut()
    {
        var p = Create(HoldTrigger.Escape);

        Down(p, Keys.Escape);
        Down(p, Keys.LShiftKey);
        var n = Down(p, Keys.N);

        Assert.Null(n.Shortcut);
        Assert.NotNull(n.Inject);
    }

    [Fact]
    public void Escape_AfterShortcut_OtherKeysPassWithoutReplayingEscape()
    {
        var p = Create(HoldTrigger.Escape);

        Down(p, Keys.Escape);
        Down(p, Keys.C);
        AssertPassThrough(Down(p, Keys.X));
        Assert.Null(Up(p, Keys.Escape).Inject);
    }

    [Fact]
    public void Escape_ReleasedWithoutPress_PassesThrough()
    {
        // e.g. Escape was already down when the app started
        AssertPassThrough(Up(Create(HoldTrigger.Escape), Keys.Escape));
    }

    [Fact]
    public void Escape_Mode_StillSupportsMeh()
    {
        var p = Create(HoldTrigger.Escape);
        PressMeh(p);
        AssertFires(Down(p, Keys.C), Code, reverse: false);
    }

    // ---- Hold Caps Lock ----

    [Fact]
    public void CapsLock_TappedAlone_StillToggles()
    {
        var p = Create(HoldTrigger.CapsLock);

        Assert.True(Down(p, Keys.CapsLock).Suppress);
        Assert.Equal(new[] { new SyntheticKey(Keys.CapsLock, false), new SyntheticKey(Keys.CapsLock, true) }, Up(p, Keys.CapsLock).Inject);
    }

    [Fact]
    public void CapsLock_PlusKey_FiresWithoutToggling()
    {
        var p = Create(HoldTrigger.CapsLock);

        Down(p, Keys.CapsLock);
        AssertFires(Down(p, Keys.C), Code, reverse: false);
        Assert.Null(Up(p, Keys.CapsLock).Inject);
    }

    [Fact]
    public void CapsLock_Mode_LeavesEscapeAlone()
    {
        var p = Create(HoldTrigger.CapsLock);
        AssertPassThrough(Down(p, Keys.Escape));
        AssertPassThrough(Down(p, Keys.C));
    }

    [Theory]
    [InlineData(Keys.A, "A")]
    [InlineData(Keys.Z, "Z")]
    [InlineData(Keys.D0, "0")]
    [InlineData(Keys.D9, "9")]
    [InlineData(Keys.NumPad5, "5")]
    [InlineData(Keys.F1, null)]
    [InlineData(Keys.Escape, null)]
    public void ToShortcutKey_MapsLettersAndDigits(Keys key, string? expected)
    {
        Assert.Equal(expected, ShortcutKeyProcessor.ToShortcutKey(key));
    }
}
