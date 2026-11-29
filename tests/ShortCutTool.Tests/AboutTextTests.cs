using ShortCutTool;
using Xunit;

namespace ShortCutTool.Tests;

public class AboutTextTests
{
    private static string Build(HoldTrigger trigger, int count = 3) =>
        TrayApplicationContext.BuildAboutText("1.2.0", "Copyright © 2026 Chris Moir", trigger, count, @"C:\Users\me\AppData\Roaming\ShortCutTool\shortcuts.json");

    [Fact]
    public void ShowsVersionKeysSettingsAndLicense()
    {
        var text = Build(HoldTrigger.None);

        Assert.Contains("Version 1.2.0", text);
        Assert.Contains("Meh (Ctrl+Alt+Shift) + key", text);
        Assert.Contains("Hyper (Ctrl+Alt+Shift+Win) + key", text);
        Assert.Contains("3 shortcuts active", text);
        Assert.Contains(@"Settings: C:\Users\me\AppData\Roaming\ShortCutTool\shortcuts.json", text);
        Assert.Contains("Copyright © 2026 Chris Moir", text);
        Assert.Contains("MIT License", text);
    }

    [Theory]
    [InlineData(HoldTrigger.Escape, "Held key: Escape + key, Escape + Shift + key to reverse")]
    [InlineData(HoldTrigger.CapsLock, "Held key: Caps Lock + key, Caps Lock + Shift + key to reverse")]
    [InlineData(HoldTrigger.None, "Held key: off")]
    public void DescribesTheActiveHoldTrigger(HoldTrigger trigger, string expected)
    {
        Assert.Contains(expected, Build(trigger));
    }

    [Fact]
    public void UsesSingularForOneShortcut()
    {
        Assert.Contains("1 shortcut active", Build(HoldTrigger.None, count: 1));
    }

    [Fact]
    public void ShowsTheTriggerTheAppStartedWith_NotAnUnsavedChange()
    {
        RunSta(() =>
        {
            var config = new AppShortcutConfig { HoldTrigger = HoldTrigger.Escape };
            using var context = new TrayApplicationContext(config);

            config.HoldTrigger = HoldTrigger.CapsLock; // changed in the Shortcut Manager but not saved/restarted

            var field = typeof(TrayApplicationContext).GetField("_activeHoldTrigger",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            Assert.Equal(HoldTrigger.Escape, field.GetValue(context));
        });
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
