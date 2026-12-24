namespace PixlPunkt.Tests;

using System.Collections.Generic;
using FluentAssertions;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.History;
using PixlPunkt.Core.Selection;
using PixlPunkt.Core.Tools;
using PixlPunkt.Core.Tools.Settings;
using PixlPunkt.UI.CanvasHost.Selection;
using Windows.Graphics;
using static PixlPunkt.UI.CanvasHost.Selection.SelectionSubsystem;

/// <summary>
/// The rest of the Options bar work of 23 Dec 2026: one bar for many canvases, a typed transform
/// as a history step of its own, and an angle the bar can show without sending it back changed.
/// </summary>
[TestFixture]
public class SelectionBarOwnerAndTypedTransformTests
{
    private static ToolState NewToolState() => new(ToolRegistry.Shared);

    private static CanvasDocument NewDoc() =>
        new("t", 64, 64, new SizeInt32 { Width = 16, Height = 16 }, new SizeInt32 { Width = 4, Height = 4 });

    // ── one bar, many canvases ─────────────────────────────────────────

    [Test]
    public void UntilSomebodyClaimsTheBar_EveryCanvasOwnsIt()
    {
        var tools = NewToolState();
        object a = new(), b = new();

        tools.OwnsSelectionBar(a).Should().BeTrue("a lone canvas that never claimed must still work");
        tools.OwnsSelectionBar(b).Should().BeTrue();
    }

    [Test]
    public void TheBarIsAboutOneCanvasAtATime()
    {
        var tools = NewToolState();
        object a = new(), b = new();

        tools.ClaimSelectionBar(a).Should().BeTrue("a change of owner, so the new one reports");
        tools.OwnsSelectionBar(a).Should().BeTrue();
        tools.OwnsSelectionBar(b).Should().BeFalse();
        tools.ClaimSelectionBar(a).Should().BeFalse("already the owner: nothing to report again");

        tools.ClaimSelectionBar(b).Should().BeTrue();
        tools.OwnsSelectionBar(a).Should().BeFalse();
        tools.OwnsSelectionBar(b).Should().BeTrue();
    }

    [Test]
    public void ACanvasInTheBackground_DoesNotRewriteTheBar()
    {
        var tools = NewToolState();
        object front = new(), back = new();
        var docFront = NewDoc(); var docBack = NewDoc();
        var sFront = new SelectionSubsystem(docFront.Selection) { ToolState = tools, BarOwner = front, Active = true };
        var sBack = new SelectionSubsystem(docBack.Selection) { ToolState = tools, BarOwner = back, Active = true };

        tools.ClaimSelectionBar(front);
        sFront.ScaleX = 2.0; sFront.ScaleY = 2.0;
        sFront.NotifyToolState();

        sBack.ScaleX = 0.5; sBack.ScaleY = 0.5;
        sBack.NotifyToolState();                    // its selection changed, but nobody is looking at it

        tools.SelScalePercentX.Should().Be(200, "the bar is about the canvas in front");

        tools.ClaimSelectionBar(back);              // the user presses the other canvas
        sBack.NotifyToolState();

        tools.SelScalePercentX.Should().Be(50);
    }

    // ── the angle the bar shows ────────────────────────────────────────

    [TestCase(0, 0)]
    [TestCase(180, 180)]
    [TestCase(190, -170)]
    [TestCase(270, -90)]
    [TestCase(360, 0)]
    [TestCase(-190, 170)]
    [TestCase(-270, 90)]
    [TestCase(-180, 180)]
    [TestCase(725, 5)]
    public void AnAngleIsShownWithinTheBoxsRange_AsTheSameTurn(double angle, double shown)
    {
        SelectionToolSettings.ForDisplay(angle).Should().BeApproximately(shown, 1e-9);
    }

    [Test]
    public void AHandleTurnedPastHalfWay_IsShownAsTheSameTurn_AndAsksForNothing()
    {
        // 190 would not fit the bar's box (-180..180). Shown as 190 the box cut it to 180 and
        // sent 180 back as if typed, and the selection stuck there.
        var tools = NewToolState();
        var requests = new List<SelectionTransformRequest>();
        tools.SelectionTransformRequested += requests.Add;

        tools.SetRotationAngle(190);
        tools.RotationAngleDeg.Should().Be(-170);

        tools.ShowSelection(true, true, 100, 100, 270);
        tools.RotationAngleDeg.Should().Be(-90);

        requests.Should().BeEmpty();
    }

    // ── a typed transform is a history step ────────────────────────────

    private static (CanvasDocument doc, SelectionSubsystem s, SelectionTransformOps ops, ToolState tools) Lifted()
    {
        var doc = NewDoc();
        var p = doc.Layers[0].Surface.Pixels;
        for (int i = 3; i < p.Length; i += 4) { p[i] = 255; p[i - 1] = 200; }   // an opaque layer to lift from
        doc.Selection.EnsureSize(doc.PixelWidth, doc.PixelHeight);
        doc.Selection.Clear();
        doc.Selection.AddRect(new RectInt32 { X = 20, Y = 20, Width = 10, Height = 10 });
        doc.History.Push(FloatingSelectionOps.Lift(doc, doc.Layers[0])!);

        var tools = NewToolState();
        var s = new SelectionSubsystem(doc.Selection) { ToolState = tools, Lifted = doc.Floating, Active = true, State = SelectionState.Armed };
        doc.SelectionChanged += () =>
        {
            s.Rect = doc.Selection.Bounds;
            s.Lifted = doc.Floating;
            if (!s.Floating) s.ResetFrameToRect();
            s.Active = !doc.Selection.IsEmpty || s.Floating;
            s.NotifyToolState();
        };
        return (doc, s, new SelectionTransformOps(s), tools);
    }

    /// <summary>What the host does with a scale typed in the bar: apply, and record a step.</summary>
    private static void TypeScale(CanvasDocument doc, SelectionSubsystem s, SelectionTransformOps ops, double px, double py)
    {
        var before = s.CaptureTransformSnapshot(includeBuffer: true);
        ops.SetScale(px, py, link: false);
        SelectionRegionBuilders.RebuildFromMask(doc.Selection, s.Lifted!, doc.PixelWidth, doc.PixelHeight);
        var item = new SelectionTransformItem(doc, SelectionTransformItem.TransformKind.Scale, before, s.CaptureTransformSnapshot(includeBuffer: true));
        if (item.HasChanges) doc.History.Push(item);
        s.NotifyToolState();
    }

    /// <summary>What the host does with a rotation typed in the bar.</summary>
    private static void TypeRotation(CanvasDocument doc, SelectionSubsystem s, double angle)
    {
        var before = s.CaptureTransformSnapshot(includeBuffer: true);
        s.AngleDeg = angle;
        SelectionRegionBuilders.RebuildFromMask(doc.Selection, s.Lifted!, doc.PixelWidth, doc.PixelHeight);
        var item = new SelectionTransformItem(doc, SelectionTransformItem.TransformKind.Rotate, before, s.CaptureTransformSnapshot(includeBuffer: true));
        if (item.HasChanges) doc.History.Push(item);
        s.NotifyToolState();
    }

    /// <summary>A scale handle dragged and let go: the scale is baked into the buffer, with its own step.</summary>
    private static void HandleScale(CanvasDocument doc, SelectionSubsystem s, double sx, double sy)
    {
        var before = s.CaptureTransformSnapshot(includeBuffer: true);
        s.ScaleX = sx; s.ScaleY = sy;
        int cx = s.OrigCenterX, cy = s.OrigCenterY;
        var (buf, tw, th) = SelectionBufferOps.BuildScaled(s.Buffer!, s.BufferWidth, s.BufferHeight, s.ScaleX, s.ScaleY, s.ScaleFilter);
        s.Lifted!.ResampleMask(tw, th);
        s.OrigW = tw; s.OrigH = th;
        s.Buffer = buf; s.BufferWidth = tw; s.BufferHeight = th;
        s.FloatX = cx - tw / 2; s.FloatY = cy - th / 2;
        s.ScaleX = 1.0; s.ScaleY = 1.0;
        SelectionRegionBuilders.RebuildFromMask(doc.Selection, s.Lifted, doc.PixelWidth, doc.PixelHeight);
        var item = new SelectionTransformItem(doc, SelectionTransformItem.TransformKind.Scale, before, s.CaptureTransformSnapshot(includeBuffer: true));
        doc.History.Push(item);
        s.NotifyToolState();
    }

    [Test]
    public void ATypedScale_IsAStepOfItsOwn_AndUndoLeavesTheSelectionLifted()
    {
        var (doc, s, ops, tools) = Lifted();

        TypeScale(doc, s, ops, 200, 200);

        doc.History.UndoCount.Should().Be(2, "the lift, and the scale");
        doc.History.UndoDescription.Should().Be("Scale Selection");

        doc.History.Undo();

        doc.Floating.Should().NotBeNull("undo takes back what was typed, not the lift under it");
        doc.Floating!.ScaleX.Should().Be(1.0);
        tools.SelScalePercentX.Should().Be(100, "and the bar follows");

        doc.History.Redo();

        doc.Floating!.ScaleX.Should().Be(2.0);
        tools.SelScalePercentX.Should().Be(200);
    }

    [Test]
    public void SpinningTheBox_IsOneStep()
    {
        var (doc, s, ops, _) = Lifted();

        foreach (var pct in new[] { 110.0, 120, 130, 140, 150 })
            TypeScale(doc, s, ops, pct, pct);

        doc.History.UndoCount.Should().Be(2, "five numbers on the way to one scale are one thing to undo");

        doc.History.Undo();
        doc.Floating!.ScaleX.Should().Be(1.0, "back to before the first of them");

        doc.History.Redo();
        doc.Floating!.ScaleX.Should().Be(1.5, "forward to the last");
    }

    [Test]
    public void ATypedRotation_IsItsOwnStep_SeparateFromAScale()
    {
        var (doc, s, ops, tools) = Lifted();

        TypeScale(doc, s, ops, 200, 200);
        TypeRotation(doc, s, 45);

        doc.History.UndoCount.Should().Be(3, "lift, scale, rotate");

        doc.History.Undo();
        doc.Floating!.AngleDeg.Should().Be(0);
        doc.Floating.ScaleX.Should().Be(2.0, "the rotation went, the scale stayed");
        tools.RotationAngleDeg.Should().Be(0);
        tools.SelScalePercentX.Should().Be(200);
    }

    [Test]
    public void AHandleScaleThenATypedScale_FoldIntoOneStep_ThatUndoesAndRedoesOnTheRightPixels()
    {
        // The reason a typed transform is recorded with its buffer: the fold keeps the first
        // item's "before" and the last item's "after". The handle drag baked the pixels to
        // 20x20; the typed scale then set 150% on that. Redo must restore both.
        var (doc, s, ops, _) = Lifted();

        HandleScale(doc, s, 2.0, 2.0);
        doc.Floating!.Width.Should().Be(20);
        TypeScale(doc, s, ops, 150, 150);

        doc.History.UndoCount.Should().Be(2, "the lift, and one folded scale");

        doc.History.Undo();
        doc.Floating!.Width.Should().Be(10, "the original buffer");
        doc.Floating.ScaleX.Should().Be(1.0);

        doc.History.Redo();
        doc.Floating!.Width.Should().Be(20, "the baked buffer the typed scale was applied to");
        doc.Floating.ScaleX.Should().Be(1.5);
    }

    [Test]
    public void ATypedScaleThenAHandleScale_FoldTheOtherWayRoundToo()
    {
        var (doc, s, ops, _) = Lifted();

        TypeScale(doc, s, ops, 200, 200);           // live 200% on the 10x10 buffer
        HandleScale(doc, s, 2.0, 2.0);              // the handle bakes that: 20x20 at 100%

        doc.History.UndoCount.Should().Be(2);

        doc.History.Undo();
        doc.Floating!.Width.Should().Be(10);
        doc.Floating.ScaleX.Should().Be(1.0);

        doc.History.Redo();
        doc.Floating!.Width.Should().Be(20);
        doc.Floating.ScaleX.Should().Be(1.0);
    }

    [Test]
    public void CommitAfterATypedScale_UndoesBackThroughEachStep()
    {
        var (doc, s, ops, tools) = Lifted();
        TypeScale(doc, s, ops, 200, 200);
        doc.History.Push(FloatingSelectionOps.Commit(doc)!);
        tools.SelScalePercentX.Should().Be(100, "committed: the bar is back on a plain marquee");

        doc.History.Undo();                         // the commit
        doc.Floating!.ScaleX.Should().Be(2.0);
        tools.SelScalePercentX.Should().Be(200);

        doc.History.Undo();                         // the typed scale
        doc.Floating!.ScaleX.Should().Be(1.0);
        tools.SelScalePercentX.Should().Be(100);

        doc.History.Undo();                         // the lift
        doc.Floating.Should().BeNull();
        doc.History.UndoCount.Should().Be(0);
        doc.History.RedoCount.Should().Be(3, "and all three are still there to redo");
    }
}
