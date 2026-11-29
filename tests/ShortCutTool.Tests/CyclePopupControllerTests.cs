using ShortCutTool;
using Xunit;

namespace ShortCutTool.Tests;

/// <summary>
/// Regression for "ObjectDisposedException in CyclePopup.UpdateSelection": a popup that had
/// already closed was reused, and requests could arrive after the keys were released.
/// </summary>
public class CyclePopupControllerTests
{
    private sealed class FakePopup : ICyclePopup
    {
        public FakePopup(List<string> titles, int index)
        {
            WindowCount = titles.Count;
            Selected = index;
        }

        public bool IsAlive { get; set; } = true;
        public int WindowCount { get; }
        public int Selected { get; private set; }
        public bool Shown { get; private set; }
        public int Updates { get; private set; }
        public bool Dismissed { get; private set; }
        public bool Closed { get; private set; }

        public void ShowPopup() => Shown = true;

        public void UpdateSelection(List<string> windowTitles, int selectedIndex)
        {
            if (!IsAlive) throw new ObjectDisposedException(nameof(FakePopup));
            Selected = selectedIndex;
            Updates++;
        }

        public void DismissPopup()
        {
            if (!IsAlive) throw new ObjectDisposedException(nameof(FakePopup));
            Dismissed = true;
            IsAlive = false;
        }

        public void CloseNow()
        {
            Closed = true;
            IsAlive = false;
        }
    }

    private readonly List<FakePopup> _created = new();
    private readonly CyclePopupController _controller;

    public CyclePopupControllerTests()
    {
        _controller = new CyclePopupController((titles, index) =>
        {
            var popup = new FakePopup(titles, index);
            _created.Add(popup);
            return popup;
        });
    }

    private static List<string> Titles(int count) => Enumerable.Range(1, count).Select(i => $"Window {i}").ToList();

    [Fact]
    public void FirstPress_CreatesAndShowsPopup()
    {
        _controller.Show(1, Titles(3), 0);

        var popup = Assert.Single(_created);
        Assert.True(popup.Shown);
        Assert.Equal(0, popup.Selected);
    }

    [Fact]
    public void FurtherPresses_UpdateTheSamePopup()
    {
        _controller.Show(1, Titles(3), 0);
        _controller.Show(2, Titles(3), 1);
        _controller.Show(3, Titles(3), 2);

        var popup = Assert.Single(_created);
        Assert.Equal(2, popup.Updates);
        Assert.Equal(2, popup.Selected);
    }

    [Fact]
    public void Release_DismissesPopup()
    {
        _controller.Show(1, Titles(2), 0);
        _controller.Dismiss(1);

        Assert.True(_created[0].Dismissed);
    }

    [Fact]
    public void RequestArrivingAfterRelease_IsIgnored()
    {
        // Press (sequence 1) then release before the background cycle task posted its popup.
        _controller.Dismiss(1);
        _controller.Show(1, Titles(2), 0);

        Assert.Empty(_created);
    }

    [Fact]
    public void NextPressAfterRelease_ShowsNewPopup()
    {
        _controller.Show(1, Titles(2), 0);
        _controller.Dismiss(1);
        _controller.Show(2, Titles(2), 1);

        Assert.Equal(2, _created.Count);
        Assert.True(_created[1].Shown);
    }

    [Fact]
    public void PopupThatClosedOnItsOwn_IsReplacedNotReused()
    {
        _controller.Show(1, Titles(2), 0);
        _created[0].IsAlive = false; // e.g. closed or disposed outside the controller

        _controller.Show(2, Titles(2), 1); // used to throw ObjectDisposedException

        Assert.Equal(2, _created.Count);
        Assert.Equal(0, _created[0].Updates);
    }

    [Fact]
    public void WindowCountChange_RebuildsTheList()
    {
        _controller.Show(1, Titles(2), 0);
        _controller.Show(2, Titles(3), 1); // a window opened mid-cycle

        Assert.Equal(2, _created.Count);
        Assert.True(_created[0].Closed);
        Assert.Equal(3, _created[1].WindowCount);
    }

    [Fact]
    public void RepeatedDismiss_IsHarmless()
    {
        _controller.Show(1, Titles(2), 0);
        _controller.Dismiss(1);
        _controller.Dismiss(1); // every key-up with no modifiers asks to dismiss

        Assert.True(_created[0].Dismissed);
    }
}
