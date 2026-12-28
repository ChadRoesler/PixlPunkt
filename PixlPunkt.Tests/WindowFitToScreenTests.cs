namespace PixlPunkt.Tests;

using FluentAssertions;
using PixlPunkt.UI.Helpers;

/// <summary>
/// A tool window sized to its content is never made bigger than the screen it is on, and never
/// left hanging off the edge of it.
/// </summary>
/// <remarks>
/// 27 Dec 2026, Chad, of the Settings window: "that expanded the box so the buttons for save and
/// cancel and apply are cut off". The General page had grown taller than his 1080 screen's work
/// area (1032), and the sizing helper made the window as tall as the page with no ceiling: it
/// took a "max fraction of the screen" argument and never read it.
/// </remarks>
[TestFixture]
public sealed class WindowFitToScreenTests
{
    // Chad's primary monitor: 1920 x 1080, taskbar leaving 1032.
    private const int WorkW = 1920, WorkH = 1032;
    private const int ChromeW = 4, ChromeH = 34;

    [Test]
    public void ContentThatFits_IsLeftAsItIs()
    {
        var fit = WindowHost.FitToWorkArea(760, 620, WorkW, WorkH, scale: 1.0, maxScreenFraction: 0.90, ChromeW, ChromeH);

        fit.Should().Be((760d, 620d));
    }

    [Test]
    public void APageTallerThanTheScreen_IsCappedSoTheWholeWindowIsOnIt()
    {
        var fit = WindowHost.FitToWorkArea(760, 1480, WorkW, WorkH, scale: 1.0, maxScreenFraction: 0.90, ChromeW, ChromeH);

        fit.Width.Should().Be(760, "the width fitted and is not touched");
        (fit.Height + ChromeH).Should().BeLessThanOrEqualTo(WorkH * 0.90, "the window with its title bar fits in nine tenths of the work area");
        fit.Height.Should().BeGreaterThan(800, "and it is not shrunk further than it has to be");
    }

    [Test]
    public void OnAScaledDisplay_TheCapIsWorkedOutInTheUnitsTheContentIsLaidOutIn()
    {
        // 150%: 1032 physical pixels of work area is 688 DIPs, before chrome and the fraction.
        var fit = WindowHost.FitToWorkArea(760, 1480, WorkW, WorkH, scale: 1.5, maxScreenFraction: 0.90, ChromeW, ChromeH);

        ((fit.Height * 1.5) + ChromeH).Should().BeLessThanOrEqualTo(WorkH * 0.90);
        fit.Height.Should().BeLessThan(620);
    }

    [Test]
    public void ANonsenseFraction_StillLeavesAWindowOnTheScreen()
    {
        WindowHost.FitToWorkArea(760, 1480, WorkW, WorkH, 1.0, maxScreenFraction: 5.0, ChromeW, ChromeH)
            .Height.Should().BeLessThanOrEqualTo(WorkH - ChromeH, "more than the whole screen is the whole screen");
        WindowHost.FitToWorkArea(760, 1480, WorkW, WorkH, 1.0, maxScreenFraction: double.NaN, ChromeW, ChromeH)
            .Height.Should().BeLessThanOrEqualTo(WorkH * 0.90);
        WindowHost.FitToWorkArea(760, 1480, WorkW, WorkH, 1.0, maxScreenFraction: 0.0, ChromeW, ChromeH)
            .Height.Should().BeGreaterThan(0);
    }

    [Test]
    public void AWindowThatOpenedTooLow_IsPulledUpUntilItsBottomIsOnTheScreen()
    {
        // 900 tall, opened 300 down a 1032 work area: the bottom 168 pixels are off it.
        WindowHost.KeepOnScreen(position: 300, length: 900, screenStart: 0, screenLength: WorkH).Should().Be(132);
    }

    [Test]
    public void AWindowAlreadyOnTheScreen_StaysWhereItIs()
    {
        WindowHost.KeepOnScreen(position: 60, length: 900, screenStart: 0, screenLength: WorkH).Should().Be(60);
    }

    [Test]
    public void OnASecondMonitor_TheWindowIsKeptOnThatMonitor()
    {
        // His portrait monitor sits to one side: its work area does not start at zero.
        WindowHost.KeepOnScreen(position: -200, length: 700, screenStart: -1080, screenLength: 1080).Should().Be(-700);
        WindowHost.KeepOnScreen(position: -1300, length: 700, screenStart: -1080, screenLength: 1080).Should().Be(-1080);
    }

    [Test]
    public void AWindowLongerThanTheScreen_StartsAtTheScreensEdge()
    {
        WindowHost.KeepOnScreen(position: 40, length: 1400, screenStart: 0, screenLength: WorkH).Should().Be(0);
    }
}
