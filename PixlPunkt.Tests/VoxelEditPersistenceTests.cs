namespace PixlPunkt.Tests;

using System.IO;
using FluentAssertions;
using PixlPunkt.Core.Document;
using PixlPunkt.Core.Voxel;
using PixlPunkt.Core.Voxel.Editing;
using Windows.Graphics;

/// <summary>
/// Voxels added or deleted by hand: that they are in the file, that the document says they are
/// there to be kept, and what one stroke of the create or delete tool may touch.
/// </summary>
/// <remarks>
/// Two bugs of 24 Dec 2026. Hand edits "did not save": they were saved, and the voxel pane
/// rebuilt the model from the tiles as it opened the document, replacing them. And one click
/// created or deleted several voxels: the tool is applied on the press, on every pointer move
/// and (then) on the release, and each time it picked against the model it had just changed.
/// The pane's own code is not reachable from here; these pin what it now relies on.
/// </remarks>
[TestFixture]
public sealed class VoxelEditPersistenceTests
{
    private static CanvasDocument NewDoc() =>
        new("t", 64, 64, new SizeInt32 { Width = 16, Height = 16 }, new SizeInt32 { Width = 4, Height = 4 });

    /// <summary>A solid cube, as a build from the tiles leaves it: a model, and not edited.</summary>
    private static VoxelVolume SolidCube(int size)
    {
        var v = new VoxelVolume(size);
        for (int z = 0; z < size; z++)
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    v.Occupancy[v.Index(x, y, z)] = 1;
        return v;
    }

    private static CanvasDocument Generated(int size = 4)
    {
        var doc = NewDoc();
        doc.VoxelModel.SetFromVoxelVolume(SolidCube(size));
        doc.VoxelModel.DirtyFromSource = false;
        return doc;
    }

    private static CanvasDocument RoundTrip(CanvasDocument doc)
    {
        using var ms = new MemoryStream(DocumentIO.SaveToBytes(doc));
        return DocumentIO.Load(ms);
    }

    // ── the file ──────────────────────────────────────────────────────

    [Test]
    public void AModelStraightFromTheTiles_HasNothingToKeep()
    {
        var doc = Generated();
        doc.VoxelModel.HasManualEdits.Should().BeFalse("opening it may rebuild it: a rebuild gives the same thing");
        RoundTrip(doc).VoxelModel.HasManualEdits.Should().BeFalse();
    }

    [Test]
    public void VoxelsDeletedAndCreatedByHand_AreInTheFile_AndMarkedToBeKept()
    {
        var doc = Generated(4);
        var engine = new VoxelEditEngine(doc.VoxelModel, doc.History);

        engine.DeleteVoxel(0, 0, 0).Should().BeTrue();
        engine.DeleteVoxel(3, 3, 3).Should().BeTrue();
        doc.VoxelModel.HasManualEdits.Should().BeTrue();

        var opened = RoundTrip(doc);

        opened.VoxelModel.HasManualEdits.Should().BeTrue(
            "this is what tells the voxel pane to show the saved model and not regenerate it");
        opened.VoxelModel.IsOccupied(0, 0, 0).Should().BeFalse();
        opened.VoxelModel.IsOccupied(3, 3, 3).Should().BeFalse();
        opened.VoxelModel.IsOccupied(1, 1, 1).Should().BeTrue();

        opened.VoxelModel.TryCreateVoxelVolume(out var shown).Should().BeTrue();
        shown!.OccupiedCount.Should().Be(4 * 4 * 4 - 2, "the volume put on screen is the edited one");
    }

    [Test]
    public void ACreatedVoxel_KeepsItsColourThroughTheFile()
    {
        var doc = Generated(4);
        var engine = new VoxelEditEngine(doc.VoxelModel, doc.History);
        engine.DeleteVoxel(2, 2, 0).Should().BeTrue();
        engine.CreateVoxel(2, 2, 0, 0xFF3366CC).Should().BeTrue();

        var opened = RoundTrip(doc);

        opened.VoxelModel.IsOccupied(2, 2, 0).Should().BeTrue();
        opened.VoxelModel.GetFaceColorBgra(2, 2, 0, Face.Top).Should().Be(0xFF3366CC);
    }

    [Test]
    public void UndoingEveryEdit_StillLeavesTheModelMarked_SoNothingIsEverRegeneratedByMistake()
    {
        // Erring on the side of keeping: a model that was touched and put back is shown as saved.
        // It is the same model a rebuild would give, so nothing is lost either way.
        var doc = Generated(4);
        var engine = new VoxelEditEngine(doc.VoxelModel, doc.History);
        engine.DeleteVoxel(0, 0, 0);
        engine.Undo().Should().BeTrue();

        doc.VoxelModel.IsOccupied(0, 0, 0).Should().BeTrue();
        doc.VoxelModel.HasManualEdits.Should().BeTrue();
    }

    // ── one stroke ────────────────────────────────────────────────────

    /// <summary>The first voxel a ray down the z axis meets, as the pane's pick does for one screen point.</summary>
    private static (int x, int y, int z)? FirstAlongZ(VoxelVolume v, int x, int y)
    {
        for (int z = 0; z < v.Size; z++)
            if (v.IsOccupied(x, y, z)) return (x, y, z);
        return null;
    }

    [Test]
    public void AimingAtTheModelAsItIs_OneHeldClickDrillsStraightThrough()
    {
        // What it used to do, kept as the reason for the test below.
        var doc = Generated(4);
        var engine = new VoxelEditEngine(doc.VoxelModel, doc.History);

        for (int applied = 0; applied < 4; applied++)       // press, two twitches of the hand, release
        {
            doc.VoxelModel.TryCreateVoxelVolume(out var now).Should().BeTrue();
            var hit = FirstAlongZ(now!, 1, 1);
            if (hit is { } h) engine.DeleteVoxel(h.x, h.y, h.z);
        }

        for (int z = 0; z < 4; z++)
            doc.VoxelModel.IsOccupied(1, 1, z).Should().BeFalse("each application found the voxel behind the last");
    }

    [Test]
    public void AimingAtTheModelAsItWasWhenTheButtonWentDown_OneHeldClickIsOneVoxel()
    {
        var doc = Generated(4);
        var engine = new VoxelEditEngine(doc.VoxelModel, doc.History);
        int before = doc.History.UndoCount;

        doc.VoxelModel.TryCreateVoxelVolume(out var atPress).Should().BeTrue();   // the stroke's snapshot
        for (int applied = 0; applied < 3; applied++)       // press and two twitches; the release applies nothing
        {
            var hit = FirstAlongZ(atPress!, 1, 1);
            if (hit is { } h) engine.DeleteVoxel(h.x, h.y, h.z);
        }

        doc.VoxelModel.IsOccupied(1, 1, 0).Should().BeFalse("the one the user could see");
        for (int z = 1; z < 4; z++)
            doc.VoxelModel.IsOccupied(1, 1, z).Should().BeTrue("everything behind it was not there to be clicked");
        (doc.History.UndoCount - before).Should().Be(1, "and it is one thing to undo: deleting an empty cell is nothing");
    }

    [Test]
    public void TheSameGoesForCreate_OneHeldClickPutsDownOneVoxelNotATower()
    {
        var doc = NewDoc();
        var floor = new VoxelVolume(4);
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
                floor.Occupancy[floor.Index(x, y, 3)] = 1;  // a slab at the back, empty in front of it
        doc.VoxelModel.SetFromVoxelVolume(floor);
        var engine = new VoxelEditEngine(doc.VoxelModel, doc.History);

        doc.VoxelModel.TryCreateVoxelVolume(out var atPress).Should().BeTrue();
        for (int applied = 0; applied < 3; applied++)
        {
            var hit = FirstAlongZ(atPress!, 1, 1);          // always the slab: the snapshot does not grow
            if (hit is { } h) engine.CreateVoxel(h.x, h.y, h.z - 1, 0xFF000000);
        }

        doc.VoxelModel.IsOccupied(1, 1, 2).Should().BeTrue("one voxel on the face that was clicked");
        doc.VoxelModel.IsOccupied(1, 1, 1).Should().BeFalse();
        doc.VoxelModel.IsOccupied(1, 1, 0).Should().BeFalse();
    }

    [Test]
    public void ADragIsOneLayer()
    {
        var doc = Generated(4);
        var engine = new VoxelEditEngine(doc.VoxelModel, doc.History);

        doc.VoxelModel.TryCreateVoxelVolume(out var atPress).Should().BeTrue();
        foreach (int x in new[] { 0, 0, 1, 1, 1, 2, 3, 3 })  // across the front, lingering here and there
        {
            var hit = FirstAlongZ(atPress!, x, 2);
            if (hit is { } h) engine.DeleteVoxel(h.x, h.y, h.z);
        }

        for (int x = 0; x < 4; x++)
        {
            doc.VoxelModel.IsOccupied(x, 2, 0).Should().BeFalse();
            doc.VoxelModel.IsOccupied(x, 2, 1).Should().BeTrue("the layer underneath is the next stroke's");
        }
    }
}
