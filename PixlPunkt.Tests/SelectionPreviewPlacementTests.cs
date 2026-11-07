namespace PixlPunkt.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FluentAssertions;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.Enums;
using PixlPunkt.Core.Rendering;
using PixlPunkt.Core.Selection;
using PixlPunkt.UI.CanvasHost.Selection;
using Windows.Foundation;
using Windows.Graphics;
using static PixlPunkt.UI.CanvasHost.Selection.SelectionSubsystem;

/// <summary>
/// What the renderer actually puts on screen while a selection is being transformed must sit
/// exactly under the marquee, and exactly where a commit will land it. Drives the real
/// <see cref="SelectionRenderer"/> and records what it draws.
/// </summary>
[TestFixture]
public class SelectionPreviewPlacementTests
{
    private const int DocSize = 128;
    private const double Zoom = 10.0;

    /// <summary>Stands in for the canvas renderer and keeps what was drawn.</summary>
    public class RecordingRenderer : DispatchProxy
    {
        public (byte[] pixels, int w, int h, Rect dest)? Image;
        public readonly List<(float x1, float y1, float x2, float y2)> Lines = new();

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(ICanvasRenderer.DrawPixels))
                Image = ((byte[])args![0]!, (int)args[1]!, (int)args[2]!, (Rect)args[3]!);
            else if (method.Name == nameof(ICanvasRenderer.DrawLine) && args!.Length == 6)
                Lines.Add(((float)args[0]!, (float)args[1]!, (float)args[2]!, (float)args[3]!));
            return null;
        }
    }

    private static RectInt32 R(int x, int y, int w, int h) => new() { X = x, Y = y, Width = w, Height = h };

    private static readonly RectInt32[] OddL = { R(40, 40, 7, 3), R(40, 43, 3, 4) };
    private static readonly RectInt32[] EvenPlus = { R(40, 42, 8, 2), R(43, 40, 2, 6) };
    private static readonly RectInt32[] OddRect = { R(40, 40, 7, 5) };

    private static (CanvasDocument doc, SelectionSubsystem s, SelectionRenderer r, RecordingRenderer rec, ICanvasRenderer canvas) Lift(RectInt32[] rects, RotationMode mode)
    {
        var doc = new CanvasDocument("t", DocSize, DocSize, new SizeInt32 { Width = 16, Height = 16 }, new SizeInt32 { Width = 8, Height = 8 });
        var px = doc.Layers[0].Surface.Pixels;
        for (int i = 0; i < DocSize * DocSize; i++)
        {
            px[i * 4] = (byte)(i * 37); px[i * 4 + 1] = (byte)(i * 11); px[i * 4 + 2] = (byte)(i * 3); px[i * 4 + 3] = 255;
        }

        doc.Selection.EnsureSize(DocSize, DocSize);
        doc.Selection.Clear();
        foreach (var rect in rects) doc.Selection.AddRect(rect);
        doc.History.Push(FloatingSelectionOps.Lift(doc, doc.Layers[0])!);

        var s = new SelectionSubsystem(doc.Selection) { Lifted = doc.Floating, Active = true, State = SelectionState.Armed };
        s.RotMode = mode;
        var canvas = DispatchProxy.Create<ICanvasRenderer, RecordingRenderer>();
        return (doc, s, new SelectionRenderer(s, null!), (RecordingRenderer)(object)canvas, canvas);
    }

    private static readonly Rect Dest = new(0, 0, DocSize * Zoom, DocSize * Zoom);

    /// <summary>Every pixel drawn has to be inside the marquee, and every marquee pixel drawn.</summary>
    private static void DrawnImageShouldMatchMarquee(CanvasDocument doc, SelectionSubsystem s, SelectionRenderer r, RecordingRenderer rec, ICanvasRenderer canvas, string when)
    {
        SelectionRegionBuilders.RebuildFromMask(doc.Selection, s.Lifted!, DocSize, DocSize);
        r.DrawFloatingSelection(canvas, Dest, Zoom);
        var (pixels, w, h, dest) = rec.Image!.Value;

        double docX = dest.X / Zoom, docY = dest.Y / Zoom;
        (docX % 1.0).Should().Be(0.0, $"{when}: the picture sits on the pixel grid");
        (docY % 1.0).Should().Be(0.0, $"{when}: the picture sits on the pixel grid");

        int x0 = (int)docX, y0 = (int)docY, mismatches = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if ((pixels[(y * w + x) * 4 + 3] != 0) != doc.Selection.Contains(x0 + x, y0 + y))
                    mismatches++;

        mismatches.Should().Be(0, when);
    }

    private static IEnumerable<double> EveryFewDegrees() => Enumerable.Range(1, 359).Where(a => a % 7 == 0 || a % 15 == 0).Select(a => (double)a);

    [Test]
    public void NearestRotation_PictureSitsUnderTheMarquee_AtEveryAngle([Values] bool oddShape)
    {
        foreach (double angle in EveryFewDegrees())
        {
            var (doc, s, r, rec, canvas) = Lift(oddShape ? OddL : EvenPlus, RotationMode.NearestNeighbor);
            s.AngleDeg = angle;
            DrawnImageShouldMatchMarquee(doc, s, r, rec, canvas, $"rotated {angle} degrees");
        }
    }

    [Test]
    public void LiveScale_PictureSitsUnderTheMarquee([Values] bool oddShape)
    {
        foreach (var (sx, sy) in new[] { (1.5, 1.5), (1.3, 0.7), (2.0, 1.0), (0.5, 0.5), (1.15, 1.15) })
        {
            var (doc, s, r, rec, canvas) = Lift(oddShape ? OddL : EvenPlus, RotationMode.NearestNeighbor);
            s.ScaleX = sx; s.ScaleY = sy;
            DrawnImageShouldMatchMarquee(doc, s, r, rec, canvas, $"scaled {sx}x{sy}");
        }
    }

    [Test]
    public void RotationLandsWhereThePreviewShowedIt()
    {
        foreach (double angle in EveryFewDegrees())
        {
            var (_, s, r, rec, canvas) = Lift(OddL, RotationMode.NearestNeighbor);
            s.AngleDeg = angle;
            r.DrawFloatingSelection(canvas, Dest, Zoom);
            var (pixels, w, h, dest) = rec.Image!.Value;

            var committed = FloatingSelectionOps.RasterizeOnto(new byte[DocSize * DocSize * 4], DocSize, DocSize, s.Lifted!);

            int x0 = (int)Math.Floor(dest.X / Zoom), y0 = (int)Math.Floor(dest.Y / Zoom);
            (dest.X / Zoom).Should().Be(x0, $"at {angle} degrees the preview must be on the grid the commit lands on");
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    (pixels[(y * w + x) * 4 + 3] != 0).Should().Be(committed[((y0 + y) * DocSize + x0 + x) * 4 + 3] != 0, $"({x},{y}) at {angle} degrees");
        }
    }

    [Test]
    public void RectangleFrame_StaysCentredOnThePicture_WhileRotating()
    {
        foreach (double angle in EveryFewDegrees())
        {
            var (_, s, r, rec, canvas) = Lift(OddRect, RotationMode.NearestNeighbor);
            s.AngleDeg = angle;
            r.DrawFloatingSelection(canvas, Dest, Zoom);
            var (_, _, _, dest) = rec.Image!.Value;

            r.DrawMarchingAnts(canvas, Dest, Zoom, animated: false);

            rec.Lines.Should().HaveCount(4);
            double frameCentreX = rec.Lines.Average(l => (double)l.x1);
            double frameCentreY = rec.Lines.Average(l => (double)l.y1);
            frameCentreX.Should().BeApproximately(dest.X + dest.Width / 2, 0.01, $"frame centre X at {angle} degrees");
            frameCentreY.Should().BeApproximately(dest.Y + dest.Height / 2, 0.01, $"frame centre Y at {angle} degrees");
        }
    }
}
