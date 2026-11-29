using System.Drawing;
using System.Windows.Forms;
using ShortCutTool;
using Xunit;

namespace ShortCutTool.Tests;

/// <summary>
/// The Shortcut Manager's buttons were cut off at high display scaling because they had fixed
/// pixel sizes while their text scaled. These tests build the real window and check that every
/// button stays inside it and fits its text, including with much larger text.
/// </summary>
public class ShortcutManagerLayoutTests
{
    private static readonly string[] ExpectedButtons = { "Add Shortcut", "Edit", "Remove", "Save & Restart", "Close" };

    [Theory]
    [InlineData(900, 600, 9f)]    // default size
    [InlineData(640, 400, 9f)]    // minimum size
    [InlineData(900, 600, 18f)]   // text twice as large, as on a high-DPI display without scaling
    public void AllButtonsAreInsideTheWindowAndFitTheirText(int width, int height, float fontSize)
    {
        RunSta(() =>
        {
            using var form = CreateForm();
            form.Font = new Font("Segoe UI", fontSize);
            form.Size = new Size(width, height);
            form.PerformLayout();

            var buttons = Buttons(form);
            Assert.Equal(ExpectedButtons, buttons.Select(b => b.Text.Replace("&&", "&")));

            foreach (var button in buttons)
            {
                var bounds = BoundsInForm(button, form);
                Assert.True(form.ClientRectangle.Contains(bounds), $"'{button.Text}' {bounds} is outside the window {form.ClientRectangle}");

                var textWidth = TextRenderer.MeasureText(button.Text, button.Font).Width;
                Assert.True(textWidth <= button.Width, $"'{button.Text}' text ({textWidth}px) is wider than the button ({button.Width}px)");
            }
        });
    }

    [Fact]
    public void SaveAndClose_SitNextToTheListButtons()
    {
        RunSta(() =>
        {
            using var form = CreateForm();
            form.PerformLayout();

            var buttons = Buttons(form).Select(b => BoundsInForm(b, form)).ToList();
            Assert.All(buttons, b => Assert.Equal(buttons[0].Top, b.Top)); // one row

            var remove = buttons[2];
            var save = buttons[3];
            var gap = save.Left - remove.Right;
            Assert.InRange(gap, 0, 40);
        });
    }

    [Theory]
    [InlineData(HoldTrigger.None, 0)]
    [InlineData(HoldTrigger.Escape, 1)]
    [InlineData(HoldTrigger.CapsLock, 2)]
    public void TriggerDropdown_ShowsAndUpdatesTheSetting(HoldTrigger initial, int expectedIndex)
    {
        RunSta(() =>
        {
            var config = new AppShortcutConfig { HoldTrigger = initial };
            using var context = new TrayApplicationContext(config);
            using var form = context.CreateShortcutManagerForm();

            var combo = All(form).OfType<ComboBox>().Single(c => c.Name == "triggerCombo");
            var info = All(form).OfType<Label>().Single(l => l.Name == "infoLabel");
            Assert.Equal(expectedIndex, combo.SelectedIndex);

            combo.SelectedIndex = 2;
            Assert.Equal(HoldTrigger.CapsLock, config.HoldTrigger);
            Assert.Contains("hold Caps Lock", info.Text);
        });
    }

    [Fact]
    public void DescribeTriggers_ExplainsTheHeldKey()
    {
        Assert.DoesNotContain("hold", TrayApplicationContext.DescribeTriggers(HoldTrigger.None));
        Assert.Contains("Escape + Shift + key reverse", TrayApplicationContext.DescribeTriggers(HoldTrigger.Escape));
    }

    private static Form CreateForm()
    {
        var config = new AppShortcutConfig
        {
            Shortcuts = { new() { Key = "N", ApplicationPath = @"C:\Windows\System32\notepad.exe" } }
        };
        // The context is only needed to build the form; the form keeps working after it is disposed.
        using var context = new TrayApplicationContext(config);
        return context.CreateShortcutManagerForm();
    }

    private static List<Button> Buttons(Form form) =>
        All(form).OfType<Button>().OrderBy(b => BoundsInForm(b, form).Top).ThenBy(b => BoundsInForm(b, form).Left).ToList();

    // The form is never shown, so screen coordinates aren't available; add up parent offsets instead.
    private static Rectangle BoundsInForm(Control control, Form form)
    {
        var bounds = control.Bounds;
        for (var parent = control.Parent; parent != null && parent != form; parent = parent.Parent)
            bounds.Offset(parent.Location);
        return bounds;
    }

    private static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));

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
