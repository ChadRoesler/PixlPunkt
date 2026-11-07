namespace PixlPunkt.Tests;

using System;
using FluentAssertions;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.Selection;
using PixlPunkt.Core.Tools.Selection;
using Windows.Graphics;

/// <summary>
/// A region's local mask can be larger than the document (a shape scaled past the canvas grows it,
/// and it never shrinks) and can sit at any offset. Combining two regions means combining what they
/// select in the document, whatever their local masks look like.
/// </summary>
[TestFixture]
public class SelectionRegionCombineTests
{
    private static RectInt32 R(int x, int y, int w, int h) => new() { X = x, Y = y, Width = w, Height = h };

    private static SelectionRegion Region(int w, int h, int offsetX, int offsetY, params RectInt32[] localRects)
    {
        var r = new SelectionRegion();
        r.EnsureSize(w, h);
        r.SetOffset(offsetX, offsetY);
        foreach (var rect in localRects) r.AddRect(rect);
        return r;
    }

    // The reported crash: wand select, rotate and scale past the canvas, deselect, undo the deselect,
    // undo the transform, deselect, then wand select again.
    [Test]
    public void WandAfterAShapeWasScaledPastTheCanvas_DoesNotCrash_AndSelectsTheFill()
    {
        var doc = new CanvasDocument("t", 32, 32, new SizeInt32 { Width = 16, Height = 16 }, new SizeInt32 { Width = 2, Height = 2 });
        var layer = doc.Layers[0];
        doc.Selection.EnsureSize(32, 32);
        doc.Selection.Clear();
        doc.Selection.AddRect(R(10, 10, 6, 3));
        doc.Selection.AddRect(R(10, 13, 3, 3));
        doc.History.Push(FloatingSelectionOps.Lift(doc, layer)!);

        var f = doc.Floating!;
        f.ScaleX = 8.0; f.ScaleY = 8.0;
        f.AngleDeg = 90.0;
        SelectionRegionBuilders.RebuildFromMask(doc.Selection, f, 32, 32);
        doc.Selection.Width.Should().BeGreaterThan(32, "the scale has to have grown the mask past the document for this to be the crash");

        doc.History.Push(FloatingSelectionOps.Commit(doc)!);       // deselect
        doc.History.Undo().Should().BeTrue();                      // undo the deselect
        doc.Floating!.ScaleX = 1.0; doc.Floating!.ScaleY = 1.0;    // the transform undone
        doc.Floating!.AngleDeg = 0.0;
        doc.History.Push(FloatingSelectionOps.Commit(doc)!);       // deselect again
        doc.Selection.Clear();

        var wand = new WandSelectionTool(() => layer, () => doc.Selection, () => { }, () => (32, 32));

        wand.Invoking(t => t.PerformWandSelection(0, 0)).Should().NotThrow();

        doc.Selection.Contains(0, 0).Should().BeTrue("the blank layer is one big fill");
        doc.Selection.Contains(31, 31).Should().BeTrue();
    }

    [Test]
    public void Add_OversizedRegion_TakesADocumentSizedOne()
    {
        var big = Region(100, 80, 0, 0, R(50, 50, 4, 4));
        var doc = Region(32, 32, 0, 0, R(2, 3, 2, 2));

        big.AddRegion(doc);

        big.Contains(2, 3).Should().BeTrue();
        big.Contains(50, 50).Should().BeTrue("what was already selected stays");
        (big.Bounds.X, big.Bounds.Y, big.Bounds.Width, big.Bounds.Height).Should().Be((2, 3, 52, 51));
    }

    [Test]
    public void Add_RespectsBothOffsets()
    {
        var region = Region(32, 32, 5, 7, R(0, 0, 2, 2));          // selects (5,7)..(6,8)
        var other = Region(32, 32, 0, 0, R(20, 20, 1, 1));

        region.AddRegion(other);

        region.Contains(20, 20).Should().BeTrue("the added pixel is where it was asked for");
        region.Contains(25, 27).Should().BeFalse("not where its raw mask position plus our offset would put it");
        region.Contains(5, 7).Should().BeTrue();
    }

    [Test]
    public void Add_GrowsToReachPixelsOutsideTheMask()
    {
        var region = Region(10, 10, 20, 20, R(0, 0, 2, 2));        // mask covers (20,20)..(29,29)
        var other = Region(32, 32, 0, 0, R(1, 2, 1, 1));

        region.AddRegion(other);

        region.Contains(1, 2).Should().BeTrue("left of and above the old mask");
        region.Contains(20, 20).Should().BeTrue("the old selection does not move");
        region.Contains(21, 21).Should().BeTrue();
        region.Contains(22, 22).Should().BeFalse();
        (region.Bounds.X, region.Bounds.Y, region.Bounds.Width, region.Bounds.Height).Should().Be((1, 2, 21, 20));
    }

    [Test]
    public void Subtract_OversizedRegion_AndOffsets()
    {
        var region = Region(100, 80, 5, 5, R(0, 0, 10, 10));       // selects (5,5)..(14,14)
        var other = Region(32, 32, 0, 0, R(5, 5, 5, 10));          // takes the left half

        region.SubtractRegion(other);

        region.Contains(9, 9).Should().BeFalse();
        region.Contains(10, 9).Should().BeTrue();
        (region.Bounds.X, region.Bounds.Y, region.Bounds.Width, region.Bounds.Height).Should().Be((10, 5, 5, 10));
    }

    [Test]
    public void Intersect_OversizedRegion_AndOffsets()
    {
        var region = Region(100, 80, 5, 5, R(0, 0, 10, 10));       // selects (5,5)..(14,14)
        var other = Region(32, 32, 0, 0, R(12, 12, 10, 10));       // overlap is (12,12)..(14,14)

        region.IntersectRegion(other);

        (region.Bounds.X, region.Bounds.Y, region.Bounds.Width, region.Bounds.Height).Should().Be((12, 12, 3, 3));
    }

    [Test]
    public void Add_EmptyRegion_ChangesNothing()
    {
        var region = Region(32, 32, 3, 3, R(1, 1, 2, 2));
        var before = region.Bounds;

        region.AddRegion(Region(64, 64, 0, 0));

        region.Bounds.Should().Be(before);
    }
}
