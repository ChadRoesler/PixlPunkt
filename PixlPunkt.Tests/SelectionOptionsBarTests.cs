namespace PixlPunkt.Tests;

using System.Collections.Generic;
using FluentAssertions;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.Selection;
using PixlPunkt.Core.Tools;
using PixlPunkt.Core.Tools.Settings;
using PixlPunkt.UI.CanvasHost.Selection;
using Windows.Graphics;
using static PixlPunkt.UI.CanvasHost.Selection.SelectionSubsystem;

/// <summary>
/// The Options bar's scale and rotation are a display and a request, by two roads.
/// </summary>
/// <remarks>
/// The bug these pin (23 Dec 2026): scale or rotate a selection from the Options bar, and the
/// number stayed in the bar after the selection was committed or cancelled. The canvas compared
/// the bar with the selection on every option change and applied any difference, so the stale
/// number was applied again on click-off (to the pixels just committed), to the next selection
/// made, and to selections on other canvases; and when an undo brought a selection back, it was
/// lifted and pushed to history in the middle of the undo. Handles did not show it, because a
/// handle drag resets the bar itself on release.
/// Now only what the user types raises a request; what the canvas reports raises none.
/// </remarks>
[TestFixture]
public class SelectionOptionsBarTests
{
    private static ToolState NewToolState() => new(ToolRegistry.Shared);

    private static CanvasDocument NewDoc() =>
        new("t", 64, 64, new SizeInt32 { Width = 16, Height = 16 }, new SizeInt32 { Width = 4, Height = 4 });

    private sealed class Listener
    {
        public readonly List<SelectionTransformRequest> Requests = new();
        public int Changes;
        public Listener(ToolState tools)
        {
            tools.SelectionTransformRequested += Requests.Add;
            tools.OptionsChanged += () => Changes++;
        }
    }

    // ── what the user types is a request ───────────────────────────────

    [Test]
    public void TypingAScale_IsARequest()
    {
        var tools = NewToolState(); var heard = new Listener(tools);

        tools.Selection.SetScaleX(200);
        tools.Selection.SetScaleY(50);

        heard.Requests.Should().Equal(SelectionTransformRequest.Scale, SelectionTransformRequest.Scale);
        tools.SelScalePercentX.Should().Be(200);
        tools.SelScalePercentY.Should().Be(50);
    }

    [Test]
    public void TypingARotation_IsARequest_ForRotationOnly()
    {
        var tools = NewToolState(); var heard = new Listener(tools);

        tools.Selection.RequestRotationAngle(45);

        heard.Requests.Should().Equal(SelectionTransformRequest.Rotation);
        tools.RotationAngleDeg.Should().Be(45);
    }

    [Test]
    public void TypingTheNumberAlreadyThere_AsksForNothing()
    {
        // The bar's number boxes call back when the bar itself sets their value, so a report
        // from the canvas comes back through here as "typing" with the same number.
        var tools = NewToolState();
        tools.ShowSelection(active: true, floating: true, 200, 200, 30);
        var heard = new Listener(tools);

        tools.Selection.SetScaleX(200);
        tools.Selection.SetScaleY(200);
        tools.Selection.RequestRotationAngle(30);

        heard.Requests.Should().BeEmpty();
        heard.Changes.Should().Be(0);
    }

    [Test]
    public void LinkingTheScale_AsksForAScaleOnlyWhenItChangesTheNumbers()
    {
        var tools = NewToolState();
        tools.ShowSelection(true, true, 200, 100, 0);
        var heard = new Listener(tools);

        tools.Selection.SetScaleLink(true);         // 200 and 100 become 200 and 200

        heard.Requests.Should().Equal(SelectionTransformRequest.Scale);
        tools.SelScalePercentY.Should().Be(200);

        tools.Selection.SetScaleLink(false);
        tools.Selection.SetScaleLink(true);         // already equal: a preference, nothing to do

        heard.Requests.Should().HaveCount(1);
    }

    // ── what the canvas reports is not ─────────────────────────────────

    [Test]
    public void TheCanvasReporting_IsNeverARequest()
    {
        var tools = NewToolState(); var heard = new Listener(tools);

        tools.ShowSelection(true, true, 200, 150, 45);      // the selection as it is
        tools.SetSelectionScale(300, 300, link: false);     // a handle being dragged
        tools.SetRotationAngle(90);                         // a rotate handle being dragged
        tools.SetSelectionPresence(true, false);
        tools.ShowSelection(false, false, 100, 100, 0);     // deselected

        heard.Requests.Should().BeEmpty("nobody typed anything");
        heard.Changes.Should().BeGreaterThan(0, "the bar still has to redraw");
    }

    [Test]
    public void ShowSelection_IsOneChange_SoNobodySeesTheNewSelectionBesideTheOldNumbers()
    {
        var tools = NewToolState();
        tools.ShowSelection(true, true, 200, 200, 45);      // a float, scaled and turned in the bar

        var seen = new List<(bool floating, double x, double y, double angle)>();
        tools.OptionsChanged += () => seen.Add((tools.SelFloating, tools.SelScalePercentX, tools.SelScalePercentY, tools.RotationAngleDeg));

        tools.ShowSelection(true, false, 100, 100, 0);      // committed: an armed marquee again

        seen.Should().Equal(new[] { (false, 100.0, 100.0, 0.0) },
            "four setters in a row let a listener run at 'not floating, still 200%', which read as a scale to apply");
    }

    [Test]
    public void ShowSelection_LeavesTheLinkAlone()
    {
        var tools = NewToolState();
        tools.Selection.SetScaleLink(true);

        tools.ShowSelection(true, false, 100, 100, 0);

        tools.SelScaleLink.Should().BeTrue("the link is the user's preference, not a property of this selection");
    }

    // ── the subsystem tells the bar ────────────────────────────────────

    private static (CanvasDocument doc, SelectionSubsystem s, ToolState tools) Lifted()
    {
        var doc = NewDoc();
        doc.Selection.EnsureSize(doc.PixelWidth, doc.PixelHeight);
        doc.Selection.Clear();
        doc.Selection.AddRect(new RectInt32 { X = 8, Y = 8, Width = 10, Height = 10 });
        doc.History.Push(FloatingSelectionOps.Lift(doc, doc.Layers[0])!);

        var tools = NewToolState();
        var s = new SelectionSubsystem(doc.Selection) { ToolState = tools, Lifted = doc.Floating, Active = true, State = SelectionState.Armed };
        return (doc, s, tools);
    }

    /// <summary>What the host does when the document says the selection changed.</summary>
    private static void SyncFromDocument(CanvasDocument doc, SelectionSubsystem s)
    {
        s.Rect = doc.Selection.Bounds;
        s.Lifted = doc.Floating;
        if (!s.Floating) s.ResetFrameToRect();
        s.Active = !doc.Selection.IsEmpty || s.Floating;
        s.State = s.Active ? SelectionState.Armed : SelectionState.None;
        s.NotifyToolState();
    }

    [Test]
    public void NotifyToolState_ReportsTheSelection_AndAsksForNothing()
    {
        var (_, s, tools) = Lifted();
        var heard = new Listener(tools);
        s.ScaleX = 2.0; s.ScaleY = 1.5; s.AngleDeg = 30;

        s.NotifyToolState();

        tools.SelActive.Should().BeTrue();
        tools.SelFloating.Should().BeTrue();
        tools.SelScalePercentX.Should().Be(200);
        tools.SelScalePercentY.Should().Be(150);
        tools.RotationAngleDeg.Should().Be(30);
        heard.Changes.Should().Be(1);
        heard.Requests.Should().BeEmpty();
    }

    [Test]
    public void CommittingABarScaledSelection_PutsTheBarBackTo100_AndAsksForNothing()
    {
        var (doc, s, tools) = Lifted();
        var heard = new Listener(tools);
        doc.SelectionChanged += () => SyncFromDocument(doc, s);

        // The user types 200% into the bar; the host applies it to the float and reports back.
        tools.Selection.SetScaleX(200);
        tools.Selection.SetScaleY(200);
        s.ScaleX = 2.0; s.ScaleY = 2.0;
        s.NotifyToolState();
        heard.Requests.Clear();

        doc.History.Push(FloatingSelectionOps.Commit(doc)!);

        doc.Floating.Should().BeNull();
        tools.SelScalePercentX.Should().Be(100, "the number belonged to the selection that was committed");
        tools.SelScalePercentY.Should().Be(100);
        tools.SelFloating.Should().BeFalse();
        heard.Requests.Should().BeEmpty("click-off must not scale the committed pixels a second time");
    }

    [Test]
    public void UndoAndRedoOfThatCommit_MoveTheBarWithTheSelection_AndLeaveTheStackAlone()
    {
        var (doc, s, tools) = Lifted();
        doc.SelectionChanged += () => SyncFromDocument(doc, s);
        tools.Selection.SetScaleX(200);
        tools.Selection.SetScaleY(200);
        s.ScaleX = 2.0; s.ScaleY = 2.0;
        s.NotifyToolState();
        doc.History.Push(FloatingSelectionOps.Commit(doc)!);
        var heard = new Listener(tools);

        doc.History.Undo();                         // the float is back, at 200%

        doc.Floating.Should().NotBeNull();
        tools.SelScalePercentX.Should().Be(200, "the bar shows the selection the undo brought back");
        tools.SelFloating.Should().BeTrue();
        doc.History.UndoCount.Should().Be(1, "the lift, and nothing an undo provoked");
        doc.History.RedoCount.Should().Be(1, "the commit is still there to redo");

        doc.History.Redo();

        doc.Floating.Should().BeNull();
        tools.SelScalePercentX.Should().Be(100);
        doc.History.UndoCount.Should().Be(2);
        doc.History.RedoCount.Should().Be(0);
        heard.Requests.Should().BeEmpty("history moving is the canvas reporting, never the user typing");
    }

    [Test]
    public void CancellingABarScaledSelection_LeavesNothingBehindForTheNextOne()
    {
        var (doc, s, tools) = Lifted();
        doc.SelectionChanged += () => SyncFromDocument(doc, s);
        tools.Selection.SetScaleX(300);
        s.ScaleX = 3.0;
        s.NotifyToolState();

        doc.History.Push(FloatingSelectionOps.Cancel(doc)!);

        tools.SelActive.Should().BeFalse();
        tools.SelScalePercentX.Should().Be(100, "the next selection, on this canvas or another, starts from its own numbers");
        tools.RotationAngleDeg.Should().Be(0);
    }
}
