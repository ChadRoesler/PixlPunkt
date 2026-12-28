namespace PixlPunkt.Tests;

using FluentAssertions;
using PixlPunkt.Core.Voxel;

/// <summary>
/// The model's voxel grid has to show on any face: light lines on a dark one, dark lines on a
/// light one, the way the brush outline picks its ink on the pixel canvas.
/// </summary>
/// <remarks>
/// 27 Dec 2026, Chad: "when displaying the model voxel grid, we need to be able to have it change
/// color based on darkness of the color, like we do for the brush outline". The grid was one
/// colour (black at 69%), which is invisible on a dark model.
/// </remarks>
[TestFixture]
public sealed class VoxelSurfaceGridInkTests
{
    private const int Size = 4;
    private const int View = 256;
    private const uint Magenta = 0xFFFF00FF;        // a background no face is

    /// <summary>Half the model near-black, half near-white.</summary>
    private static VoxelVolume HalfDarkHalfLight()
    {
        var volume = new VoxelVolume(Size);
        for (int x = 0; x < Size; x++)
            for (int y = 0; y < Size; y++)
                for (int z = 0; z < Size; z++)
                    volume.SetVoxel(x, y, z, x < Size / 2 ? Rgba32.Opaque(20, 20, 20) : Rgba32.Opaque(235, 235, 235));
        return volume;
    }

    private static byte[] Render(bool grid, bool adaptive = true)
    {
        var camera = new OrbitCamera(Size);
        camera.ConfigureForVolume(Size);
        camera.ResizeViewport(View, View);
        camera.SetView("back", animated: false);
        var buffer = new byte[View * View * 4];
        VoxelRenderer.Render(HalfDarkHalfLight(), camera, View, View, buffer, clearColor: Magenta,
            options: new VoxelRenderer.RenderOptions { DrawSurfaceVoxelGrid = grid, SurfaceVoxelGridAdaptive = adaptive });
        return buffer;
    }

    /// <summary>For every grid pixel, whether it came out brighter or darker than the face under it.</summary>
    private static (int lighterOnDark, int darkerOnDark, int lighterOnLight, int darkerOnLight) GridInk(bool adaptive)
    {
        byte[] plain = Render(grid: false), gridded = Render(grid: true, adaptive);
        int lighterOnDark = 0, darkerOnDark = 0, lighterOnLight = 0, darkerOnLight = 0;
        for (int i = 0; i < plain.Length; i += 4)
        {
            int before = plain[i] + plain[i + 1] + plain[i + 2];
            int after = gridded[i] + gridded[i + 1] + gridded[i + 2];
            if (before == after) continue;                                          // not a grid pixel
            bool background = plain[i] == 0xFF && plain[i + 1] == 0x00 && plain[i + 2] == 0xFF;
            if (background) continue;
            bool darkFace = Math.Max(plain[i], Math.Max(plain[i + 1], plain[i + 2])) < 80;
            bool lightFace = Math.Min(plain[i], Math.Min(plain[i + 1], plain[i + 2])) > 170;
            if (darkFace) { if (after > before) lighterOnDark++; else darkerOnDark++; }
            else if (lightFace) { if (after > before) lighterOnLight++; else darkerOnLight++; }
        }
        return (lighterOnDark, darkerOnDark, lighterOnLight, darkerOnLight);
    }

    [Test]
    public void TheGrid_IsLightOnADarkFace_AndDarkOnALightOne()
    {
        var ink = GridInk(adaptive: true);

        ink.lighterOnDark.Should().BeGreaterThan(0, "there are grid lines on the dark half");
        ink.darkerOnDark.Should().Be(0, "a dark line on a dark face is the line nobody can see");
        ink.darkerOnLight.Should().BeGreaterThan(0, "there are grid lines on the light half");
        ink.lighterOnLight.Should().Be(0);
    }

    [Test]
    public void SwitchedOff_TheGridIsItsOneColourEverywhere()
    {
        var ink = GridInk(adaptive: false);

        ink.darkerOnDark.Should().BeGreaterThan(0, "the old look: black lines on the dark half too");
        ink.lighterOnDark.Should().Be(0);
        ink.darkerOnLight.Should().BeGreaterThan(0);
    }
}
