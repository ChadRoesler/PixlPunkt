namespace PixlPunkt.Tests;

using FluentAssertions;
using PixlPunkt.Core.Voxel;

/// <summary>
/// The picture on a cage wall and the model standing in front of it must read the same way
/// round, from every side.
/// </summary>
/// <remarks>
/// 25 Dec 2026. Two things were wrong. The front tile was laid on its wall with its first column
/// at the wrong end, so from the side you normally look from the model had the raised hand on one
/// side and the picture behind it had it on the other. And the three walls that had no tile of
/// their own (back, right, bottom in three-face mode, or a six-face slot left empty) showed the
/// near tile as drawn, when the model's far side shows it mirrored.
///
/// The snap names are the camera's, and they are not the tile names: the FRONT tile reads as
/// drawn from the "back" snap (camera on -Z, which is also the side the default view is on), the
/// side tile from "right", the top tile from "top".
/// </remarks>
[TestFixture]
public sealed class VoxelBackdropOrientationTests
{
    private const int Size = 8;
    private const int View = 256;

    /// <summary>A grey tile with a red block in its top-left corner: lopsided both ways.</summary>
    private static ImageData CornerMarked()
    {
        var img = new ImageData(Size, Size);
        for (int row = 0; row < Size; row++)
            for (int col = 0; col < Size; col++)
                img.SetPixel(col, row, col < 3 && row < 3 ? Rgba32.Opaque(255, 0, 0) : Rgba32.Opaque(128, 128, 128));
        return img;
    }

    private static OrbitCamera Looking(string view)
    {
        var camera = new OrbitCamera(Size);
        camera.ConfigureForVolume(Size);
        camera.ResizeViewport(View, View);
        camera.SetView("front", animated: false);        // top and bottom keep the spin they are given: square it up first
        camera.SetView(view, animated: false);
        return camera;
    }

    /// <summary>Where the red corner sits relative to the middle of everything drawn.</summary>
    private static (double dx, double dy) Marker(byte[] bgra)
    {
        double rx = 0, ry = 0, ax = 0, ay = 0; int reds = 0, drawn = 0;
        for (int i = 0, p = 0; i < bgra.Length; i += 4, p++)
        {
            byte b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
            if (r == 0x1E && g == 0x1E && b == 0x1E) continue;          // the clear colour
            int x = p % View, y = p / View;
            ax += x; ay += y; drawn++;
            if (r > 2 * g + 20 && r > 2 * b + 20) { rx += x; ry += y; reds++; }
        }
        reds.Should().BeGreaterThan(0, "the red corner has to be on screen");
        return (rx / reds - ax / drawn, ry / reds - ay / drawn);
    }

    private static (double dx, double dy) ModelFrom(string view, ImageData? front, ImageData? side, ImageData? top)
    {
        var model = OrthoVoxelBuilder.BuildFromOrtho(front, side, top, Rgba32.Opaque(128, 128, 128));
        var buffer = new byte[View * View * 4];
        VoxelRenderer.Render(model, Looking(view), View, View, buffer);
        return Marker(buffer);
    }

    private static (double dx, double dy) WallFrom(string view, BackdropWalls walls)
    {
        var buffer = new byte[View * View * 4];
        VoxelRenderer.Render(new VoxelVolume(Size), Looking(view), View, View, buffer, options: new VoxelRenderer.RenderOptions
        {
            DrawBackdropProjectionTiles = true,
            BackdropFrontProjection = walls.Front,
            BackdropBackProjection = walls.Back,
            BackdropLeftProjection = walls.Left,
            BackdropRightProjection = walls.Right,
            BackdropTopProjection = walls.Top,
            BackdropBottomProjection = walls.Bottom,
        });
        return Marker(buffer);
    }

    [TestCase("front", "back")]
    [TestCase("front", "front")]
    [TestCase("side", "right")]
    [TestCase("side", "left")]
    [TestCase("top", "top")]
    [TestCase("top", "bottom")]
    public void TheWallBehindTheModel_ReadsTheSameWayRoundAsTheModel(string tileName, string view)
    {
        var tile = CornerMarked();
        ImageData? front = tileName == "front" ? tile : null;
        ImageData? side = tileName == "side" ? tile : null;
        ImageData? top = tileName == "top" ? tile : null;

        var model = ModelFrom(view, front, side, top);
        var wall = WallFrom(view, BackdropWalls.From(front, side, top));

        Math.Sign(wall.dx).Should().Be(Math.Sign(model.dx),
            $"looking from \"{view}\", the {tileName} tile on the wall has its marked corner on the same side as the model's");
        Math.Sign(wall.dy).Should().Be(Math.Sign(model.dy),
            $"looking from \"{view}\", the {tileName} tile on the wall is the same way up as the model");
    }

    [Test]
    public void TheFrontTile_OnTheWallBehindTheModel_ReadsAsItWasDrawn()
    {
        var wall = WallFrom("back", BackdropWalls.From(CornerMarked(), null, null));

        wall.dx.Should().BeLessThan(0, "the tile's left edge is on the left");
        wall.dy.Should().BeLessThan(0, "and its top is at the top");
    }

    [Test]
    public void AWallWithATileOfItsOwn_ShowsThatTileAsItWasDrawn()
    {
        // Six-face mode. A back tile is drawn as the back looks, so it goes up untouched; only a
        // wall borrowing the near tile gets the mirror.
        var back = CornerMarked();
        var walls = BackdropWalls.From(front: new ImageData(Size, Size), side: null, top: null, back: back);

        walls.Back.Should().BeSameAs(back);
        var wall = WallFrom("front", walls);
        wall.dx.Should().BeLessThan(0);
        wall.dy.Should().BeLessThan(0);
    }

    [Test]
    public void MirroringATile_SwapsItsColumnsAndLeavesTheOriginalAlone()
    {
        var tile = CornerMarked();

        var mirrored = tile.MirroredLeftToRight();

        mirrored.GetPixel(Size - 1, 0).Should().Be(Rgba32.Opaque(255, 0, 0));
        mirrored.GetPixel(0, 0).Should().Be(Rgba32.Opaque(128, 128, 128));
        tile.GetPixel(0, 0).Should().Be(Rgba32.Opaque(255, 0, 0));
    }
}
