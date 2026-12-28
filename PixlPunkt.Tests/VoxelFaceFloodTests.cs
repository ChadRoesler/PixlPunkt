namespace PixlPunkt.Tests;

using System.Linq;
using FluentAssertions;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.Voxel;
using PixlPunkt.Core.Voxel.Editing;

/// <summary>
/// The voxel bucket floods a face colour over the SURFACE of the model: across the flat, over the
/// edge of a block onto its side, and up the wall where one block stands on another.
/// </summary>
/// <remarks>
/// 27 Dec 2026, Chad's toolbox: "bucket works like bucket but for face color".
/// </remarks>
[TestFixture]
public sealed class VoxelFaceFloodTests
{
    private static readonly Rgba32 Grey = Rgba32.Opaque(128, 128, 128);
    private static readonly Rgba32 Red = Rgba32.Opaque(200, 30, 30);

    /// <summary>A grey block of w x h x d voxels in the corner of a volume big enough to have air round it.</summary>
    private static VoxelVolume Block(int w, int h, int d, int size = 8)
    {
        var v = new VoxelVolume(size);
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
                for (int z = 0; z < d; z++)
                    v.SetVoxel(x + 1, y + 1, z + 1, Grey);
        return v;
    }

    private static void Paint(VoxelVolume v, int x, int y, int z, Face face, Rgba32 c)
    {
        var t = new Rgba32[6];
        for (int f = 0; f < 6; f++) t[f] = v.GetFaceColor(x, y, z, (Face)f);
        t[(int)face] = c;
        v.SetVoxel(x, y, z, t[(int)Face.Front], t[(int)Face.Back], t[(int)Face.Left], t[(int)Face.Right], t[(int)Face.Top], t[(int)Face.Bottom]);
    }

    private static VoxelFaceRef TopOf(int x, int z, int y = 3) => new(x, y, z, Face.Top);

    [Test]
    public void EveryFaceDirection_PointsAlongItsOwnAxis_AndBackAgain()
    {
        foreach (Face face in System.Enum.GetValues<Face>())
        {
            var n = VoxelFaceFlood.Normal(face);
            (System.Math.Abs(n.X) + System.Math.Abs(n.Y) + System.Math.Abs(n.Z)).Should().Be(1);
            VoxelFaceFlood.FaceToward(n.X, n.Y, n.Z).Should().Be(face);
        }
        VoxelFaceFlood.Normal(Face.Top).Should().Be((0, 1, 0));
        VoxelFaceFlood.Normal(Face.Back).Should().Be((0, 0, 1), "the renderer draws Back on +Z, whatever the enum's comment says");
    }

    [Test]
    public void OnACubeAllOneColour_TheFillGoesRoundEveryCorner()
    {
        var cube = Block(3, 3, 3);

        var reached = VoxelFaceFlood.Collect(cube, TopOf(2, 2));

        reached.Should().HaveCount(6 * 9, "all six sides of a 3 cube, nine faces each");
        reached.Should().OnlyHaveUniqueItems();
        reached.Should().OnlyContain(f => VoxelFaceFlood.IsExposed(cube, f.X, f.Y, f.Z, f.Face));
    }

    [Test]
    public void ThisPlaneOnly_StaysOnTheFlatThatWasClicked()
    {
        var cube = Block(3, 3, 3);

        var reached = VoxelFaceFlood.Collect(cube, TopOf(2, 2), samePlaneOnly: true);

        reached.Should().HaveCount(9);
        reached.Should().OnlyContain(f => f.Face == Face.Top && f.Y == 3);
    }

    [Test]
    public void AFaceOfAnotherColour_IsNotFilled_AndStopsTheFillGettingPastIt()
    {
        // A 5 x 1 x 1 bar; the middle voxel's top is red. Flooding the top from one end with
        // "this plane only" cannot get past the red face to the two tops beyond it.
        var bar = Block(5, 1, 1);
        Paint(bar, 3, 1, 1, Face.Top, Red);

        var reached = VoxelFaceFlood.Collect(bar, new VoxelFaceRef(1, 1, 1, Face.Top), samePlaneOnly: true);

        reached.Select(f => f.X).Should().BeEquivalentTo(new[] { 1, 2 });
    }

    [Test]
    public void RoundTheCorners_TheFillFindsItsWayPastABlockedFlat()
    {
        // The same bar without "this plane only": the far tops are reached by going down the
        // side, along, and back up. Everything but the one red face.
        var bar = Block(5, 1, 1);
        Paint(bar, 3, 1, 1, Face.Top, Red);

        var reached = VoxelFaceFlood.Collect(bar, new VoxelFaceRef(1, 1, 1, Face.Top));

        int surface = (5 * 4) + 2;      // four long sides of five, two ends
        reached.Should().HaveCount(surface - 1);
        reached.Should().NotContain(new VoxelFaceRef(3, 1, 1, Face.Top));
        reached.Should().Contain(new VoxelFaceRef(5, 1, 1, Face.Top));
    }

    [Test]
    public void WhereABlockStandsOnAnother_TheFillClimbsItsWall()
    {
        // A 3 x 1 x 1 floor with one voxel standing on its middle: a step.
        var step = Block(3, 1, 1);
        step.SetVoxel(2, 2, 1, Grey);

        var reached = VoxelFaceFlood.Collect(step, new VoxelFaceRef(1, 1, 1, Face.Top));

        reached.Should().Contain(new VoxelFaceRef(2, 2, 1, Face.Left), "from the floor's top it turns up the wall of the block standing there");
        reached.Should().Contain(new VoxelFaceRef(2, 2, 1, Face.Top), "and over it");
        reached.Should().NotContain(new VoxelFaceRef(2, 1, 1, Face.Top), "the floor face under the standing block is covered: not surface");
    }

    [Test]
    public void TwoBlocksThatDoNotTouch_AreTwoFills_UnlessContiguousIsOff()
    {
        var two = Block(1, 1, 1);
        two.SetVoxel(5, 5, 5, Grey);

        VoxelFaceFlood.Collect(two, new VoxelFaceRef(1, 1, 1, Face.Top))
            .Should().HaveCount(6).And.OnlyContain(f => f.X == 1);
        VoxelFaceFlood.Collect(two, new VoxelFaceRef(1, 1, 1, Face.Top), contiguous: false)
            .Should().HaveCount(12, "every exposed face of that colour, wherever it is");
        VoxelFaceFlood.Collect(two, new VoxelFaceRef(1, 1, 1, Face.Top), contiguous: false, samePlaneOnly: true)
            .Should().Equal(new VoxelFaceRef(1, 1, 1, Face.Top));
    }

    [Test]
    public void Tolerance_LetsNearlyTheSameColourCount()
    {
        var bar = Block(3, 1, 1);
        Paint(bar, 2, 1, 1, Face.Top, Rgba32.Opaque(138, 128, 120));

        VoxelFaceFlood.Collect(bar, new VoxelFaceRef(1, 1, 1, Face.Top), tolerance: 0, samePlaneOnly: true)
            .Should().HaveCount(1);
        VoxelFaceFlood.Collect(bar, new VoxelFaceRef(1, 1, 1, Face.Top), tolerance: 10, samePlaneOnly: true)
            .Should().HaveCount(3);
    }

    [Test]
    public void ClickingNothing_FillsNothing()
    {
        VoxelFaceFlood.Collect(Block(2, 2, 2), new VoxelFaceRef(6, 6, 6, Face.Top)).Should().BeEmpty();
    }

    // ── the replacer's test for "is this the colour to replace" ─────────────

    [Test]
    public void TheReplacerChangesOnlyFacesInTheTargetColour()
    {
        VoxelFaceFlood.Matches(Grey, Grey).Should().BeTrue();
        VoxelFaceFlood.Matches(Red, Grey).Should().BeFalse();
        VoxelFaceFlood.Matches(Rgba32.Opaque(130, 126, 128), Grey, tolerance: 2).Should().BeTrue();
        VoxelFaceFlood.Matches(new Rgba32(128, 128, 128, 0), Grey).Should().BeFalse("alpha counts unless told otherwise");
        VoxelFaceFlood.Matches(new Rgba32(128, 128, 128, 0), Grey, ignoreAlpha: true).Should().BeTrue();
    }

    // ── writing a fill: one step ────────────────────────────────────────────

    [Test]
    public void AFillIsOneUndoStep_HoweverManyFacesItChanged()
    {
        var model = new VoxelModelDocumentState();
        model.SetFromVoxelVolume(Block(3, 3, 3));
        var engine = new VoxelEditEngine(model);
        model.TryCreateVoxelVolume(out var volume).Should().BeTrue();
        int redraws = 0;
        engine.ModelChanged += () => redraws++;

        var reached = VoxelFaceFlood.Collect(volume!, TopOf(2, 2));
        const uint blue = 0xFF2040C0;
        var changed = engine.SetFaceColors(reached, blue);

        changed.Should().HaveCount(54);
        redraws.Should().Be(1, "one redraw for the whole fill, not one a face");
        model.GetFaceColorBgra(2, 3, 2, Face.Top).Should().Be(blue);
        model.GetFaceColorBgra(1, 1, 1, Face.Bottom).Should().Be(blue);
        model.DirtyFromSource.Should().BeTrue("a fill is a hand edit, to be kept");

        engine.Undo().Should().BeTrue();

        model.GetFaceColorBgra(2, 3, 2, Face.Top).Should().NotBe(blue);
        model.GetFaceColorBgra(1, 1, 1, Face.Bottom).Should().NotBe(blue);
        engine.History.CanUndoVoxel.Should().BeFalse("the fill was the one step there was");

        engine.Redo().Should().BeTrue();
        model.GetFaceColorBgra(2, 3, 2, Face.Top).Should().Be(blue);
    }

    [Test]
    public void FillingWithTheColourThatIsAlreadyThere_ChangesNothing_AndLeavesNoStep()
    {
        var model = new VoxelModelDocumentState();
        model.SetFromVoxelVolume(Block(2, 2, 2));
        var engine = new VoxelEditEngine(model);
        model.TryCreateVoxelVolume(out var volume).Should().BeTrue();
        uint asItIs = model.GetFaceColorBgra(1, 2, 1, Face.Top);

        var changed = engine.SetFaceColors(VoxelFaceFlood.Collect(volume!, TopOf(1, 1, y: 2)), asItIs);

        changed.Should().BeEmpty();
        engine.History.CanUndoVoxel.Should().BeFalse();
    }
}
