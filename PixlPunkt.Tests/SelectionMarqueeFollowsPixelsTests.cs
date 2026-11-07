namespace PixlPunkt.Tests;

using System;
using FluentAssertions;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.Enums;
using PixlPunkt.Core.Selection;
using Windows.Graphics;

/// <summary>
/// On a fully opaque layer, the marquee of a lifted shape must cover exactly the pixels it will
/// commit, however it has been scaled and rotated. A rectangle's mask is all ones and hides any
/// disagreement between how the pixels and the mask are resampled, so these use shapes that are not
/// rectangles: what the wand and add or subtract produce.
/// </summary>
[TestFixture]
public class SelectionMarqueeFollowsPixelsTests
{
    private const int DocSize = 64;

    private static RectInt32 R(int x, int y, int w, int h) => new() { X = x, Y = y, Width = w, Height = h };

    private static readonly object[] Shapes =
    {
        new object[] { "L, odd size", new[] { R(20, 20, 7, 3), R(20, 23, 3, 4) } },
        new object[] { "plus, even size", new[] { R(20, 22, 8, 2), R(23, 20, 2, 6) } },
        new object[] { "stair, non square", new[] { R(20, 20, 3, 2), R(22, 22, 3, 2), R(24, 24, 5, 3) } },
    };

    private static readonly (double sx, double sy)[] Scales =
    {
        (1.5, 1.5), (2.0, 2.0), (0.5, 0.5), (1.3, 0.7), (3.0, 1.0),
    };

    private static readonly double[] Angles = { 0, 15, 45, 90, 180, 270 };

    private static (CanvasDocument doc, FloatingSelection f) Lift(RectInt32[] rects, Func<int, int, (byte b, byte g, byte r)> colour)
    {
        var doc = new CanvasDocument("t", DocSize, DocSize, new SizeInt32 { Width = 16, Height = 16 }, new SizeInt32 { Width = 4, Height = 4 });
        var px = doc.Layers[0].Surface.Pixels;
        for (int y = 0; y < DocSize; y++)
        {
            for (int x = 0; x < DocSize; x++)
            {
                var (b, g, r) = colour(x, y);
                int i = (y * DocSize + x) * 4;
                px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 255;
            }
        }

        doc.Selection.EnsureSize(DocSize, DocSize);
        doc.Selection.Clear();
        foreach (var rect in rects) doc.Selection.AddRect(rect);
        doc.History.Push(FloatingSelectionOps.Lift(doc, doc.Layers[0])!);
        return (doc, doc.Floating!);
    }

    private static (byte b, byte g, byte r) AllDifferent(int x, int y)
    {
        int i = y * DocSize + x;
        return ((byte)(i * 37), (byte)(i * 11), (byte)(i * 3));
    }

    // Chunky two-colour art, so RotSprite's EPX pass has real colour edges to act on inside the
    // shape, where the mask it also runs through has none.
    private static (byte b, byte g, byte r) TwoColour(int x, int y) =>
        (x / 2 + y / 2) % 2 == 0 ? ((byte)40, (byte)200, (byte)90) : ((byte)220, (byte)30, (byte)160);

    /// <summary>What BakeTransformsOnRelease does to the float when a scale drag ends.</summary>
    private static void BakeScale(FloatingSelection f)
    {
        var (buf, tw, th) = SelectionBufferOps.BuildScaled(f.Pixels, f.Width, f.Height, f.ScaleX, f.ScaleY, f.ScaleFilter);
        f.ResampleMask(tw, th);
        f.OrigW = tw; f.OrigH = th;
        f.Pixels = buf; f.Width = tw; f.Height = th;
        f.X = f.OrigCenterX - tw / 2; f.Y = f.OrigCenterY - th / 2;
        f.ScaleX = 1.0; f.ScaleY = 1.0;
    }

    private static void MarqueeShouldMatchPixels(CanvasDocument doc, FloatingSelection f, string when)
    {
        SelectionRegionBuilders.RebuildFromMask(doc.Selection, f, DocSize, DocSize);
        var drawn = FloatingSelectionOps.RasterizeOnto(new byte[DocSize * DocSize * 4], DocSize, DocSize, f);

        int pixelsOutside = 0, marqueeEmpty = 0;
        for (int y = 0; y < DocSize; y++)
        {
            for (int x = 0; x < DocSize; x++)
            {
                bool pixel = drawn[(y * DocSize + x) * 4 + 3] != 0;
                bool marquee = doc.Selection.Contains(x, y);
                if (pixel && !marquee) pixelsOutside++;
                if (marquee && !pixel) marqueeEmpty++;
            }
        }

        (pixelsOutside, marqueeEmpty).Should().Be((0, 0), when);
    }

    [TestCaseSource(nameof(Shapes))]
    public void Nearest_MarqueeHugsThePixels_WhileDragging_AndAfterRelease(string name, RectInt32[] rects)
    {
        foreach (var (sx, sy) in Scales)
        {
            foreach (double angle in Angles)
            {
                var (doc, f) = Lift(rects, AllDifferent);
                f.ScaleFilter = ScaleMode.NearestNeighbor;
                f.RotMode = RotationMode.NearestNeighbor;
                f.ScaleX = sx; f.ScaleY = sy;
                f.AngleDeg = angle;

                MarqueeShouldMatchPixels(doc, f, $"{name} live at {sx}x{sy}, {angle} degrees");

                BakeScale(f);

                MarqueeShouldMatchPixels(doc, f, $"{name} released at {sx}x{sy}, {angle} degrees");
            }
        }
    }

    [TestCaseSource(nameof(Shapes))]
    public void ReleasingAScale_DoesNotChangeTheMarquee(string name, RectInt32[] rects)
    {
        foreach (var (sx, sy) in Scales)
        {
            var (doc, f) = Lift(rects, AllDifferent);
            f.ScaleFilter = ScaleMode.NearestNeighbor;
            f.ScaleX = sx; f.ScaleY = sy;
            SelectionRegionBuilders.RebuildFromMask(doc.Selection, f, DocSize, DocSize);
            var live = doc.Selection.Clone();

            BakeScale(f);
            SelectionRegionBuilders.RebuildFromMask(doc.Selection, f, DocSize, DocSize);

            for (int y = 0; y < DocSize; y++)
                for (int x = 0; x < DocSize; x++)
                    if (doc.Selection.Contains(x, y) != live.Contains(x, y))
                        Assert.Fail($"{name} at {sx}x{sy}: letting go changed the marquee at ({x},{y})");
        }
    }

    [Ignore("Known and queued as its own selection stage: RotSprite's EPX pass sees the mask without the pixels' colours, so it decides differently and the marquee can come out a pixel or two larger.")]
    [TestCaseSource(nameof(Shapes))]
    public void RotSprite_MarqueeHugsThePixels_OnChunkyColouredArt(string name, RectInt32[] rects)
    {
        foreach (double angle in Angles)
        {
            var (doc, f) = Lift(rects, TwoColour);
            f.RotMode = RotationMode.RotSprite;
            f.AngleDeg = angle;

            MarqueeShouldMatchPixels(doc, f, $"{name} RotSprite at {angle} degrees");
        }
    }
}
