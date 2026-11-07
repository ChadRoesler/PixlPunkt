namespace PixlPunkt.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using PixlPunkt.Core.Enums;
using PixlPunkt.Core.Tools.Tile;

/// <summary>
/// The tile modifier transforms a tile in place, about the tile's centre. The centre of a w-pixel
/// tile, counted in pixel indices, is (w - 1) / 2: using w / 2 shifts the result a pixel and
/// loses a row off the far edge.
/// </summary>
[TestFixture]
public class TileModifierPixelsTests
{
    private static byte[] Unique(int w, int h)
    {
        var buf = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            buf[i * 4 + 0] = (byte)i;
            buf[i * 4 + 1] = (byte)(i >> 8);
            buf[i * 4 + 2] = 7;
            buf[i * 4 + 3] = 255;
        }
        return buf;
    }

    private static void AssertSamePixel(byte[] a, int ai, byte[] b, int bi, string because)
    {
        for (int c = 0; c < 4; c++)
            if (a[ai + c] != b[bi + c])
                Assert.Fail(because);
    }

    [TestCase(16, 1)]
    [TestCase(16, 2)]
    [TestCase(16, 3)]
    [TestCase(15, 1)]
    [TestCase(15, 2)]
    [TestCase(15, 3)]
    [TestCase(8, 1)]
    [TestCase(5, 3)]
    public void SquareTile_RightAngles_MoveEveryPixelExactly(int n, int turns)
    {
        var src = Unique(n, n);

        var dst = TileModifierHandler.RotatePixels(src, n, n, turns * Math.PI / 2, RotationMode.NearestNeighbor);

        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                (int sx, int sy) = turns switch
                {
                    1 => (y, n - 1 - x),
                    2 => (n - 1 - x, n - 1 - y),
                    _ => (n - 1 - y, x),
                };
                AssertSamePixel(dst, (y * n + x) * 4, src, (sy * n + sx) * 4,
                    $"{n}x{n} at {turns * 90} degrees: pixel ({x},{y}) should have come from ({sx},{sy})");
            }
        }
    }

    [Test]
    public void SquareTile_SnappedAngleNoise_StillExact()
    {
        // ConstrainRotation builds a right angle as 6 x 15 degrees, which is not exactly pi / 2.
        double snap = 15.0 * Math.PI / 180.0;
        var src = Unique(16, 16);

        var dst = TileModifierHandler.RotatePixels(src, 16, 16, 6 * snap, RotationMode.NearestNeighbor);

        AssertSamePixel(dst, 0, src, (15 * 16 + 0) * 4, "top-left comes from bottom-left at 90 degrees");
    }

    [TestCase(5, 4)]
    [TestCase(4, 5)]
    [TestCase(7, 4)]
    public void NonSquareTile_OddDifference_RightAngleDoesNotClump(int w, int h)
    {
        var src = Unique(w, h);

        var dst = TileModifierHandler.RotatePixels(src, w, h, Math.PI / 2, RotationMode.NearestNeighbor);

        // The rotated picture does not fit, so some pixels fall off. None may appear twice.
        var seen = new Dictionary<int, int>();
        for (int i = 0; i < w * h; i++)
        {
            if (dst[i * 4 + 3] == 0) continue;
            int key = dst[i * 4] | dst[i * 4 + 1] << 8;
            seen[key] = seen.GetValueOrDefault(key) + 1;
        }
        seen.Values.Where(v => v > 1).Should().BeEmpty("a right angle has no reason to double a pixel");
    }

    [TestCase(4)]
    [TestCase(8)]
    [TestCase(16)]
    public void Scale_StaysCentred_MirroredInputGivesMirroredOutput(int n)
    {
        var src = Unique(n, 1);
        var mirrored = new byte[src.Length];
        for (int x = 0; x < n; x++)
            Array.Copy(src, (n - 1 - x) * 4, mirrored, x * 4, 4);

        // 2x on an even width: no sample lands on a tie, so the result can be exactly symmetric.
        var a = TileModifierHandler.ScalePixels(src, n, 1, 2.0, 1.0, ScaleMode.NearestNeighbor);
        var b = TileModifierHandler.ScalePixels(mirrored, n, 1, 2.0, 1.0, ScaleMode.NearestNeighbor);

        for (int x = 0; x < n; x++)
            AssertSamePixel(a, x * 4, b, (n - 1 - x) * 4, $"a scale about the centre is symmetric: column {x}");
    }

    [Test]
    public void Scale_AtOne_ChangesNothing()
    {
        var src = Unique(9, 6);

        var dst = TileModifierHandler.ScalePixels(src, 9, 6, 1.0, 1.0, ScaleMode.NearestNeighbor);

        dst.Should().Equal(src);
    }
}
