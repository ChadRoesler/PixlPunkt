namespace PixlPunkt.Tests;

using System.Linq;
using System.Reflection;
using FluentAssertions;
using PixlPunkt.Core.Tools;
using PixlPunkt.Core.Voxel.Tools;
using PixlPunkt.PluginSdk.Voxel;

/// <summary>
/// The voxel tool rail is the pixel rail with the parts that mean nothing on a voxel model taken
/// out and the parts only a voxel model has put in.
/// </summary>
/// <remarks>
/// 27 Dec 2026, Chad's markup of the pixel rail: swatches, Utility and Selection ringed to stay;
/// in Brush only the pencil and the replacer left standing; Tile and Shape crossed out whole.
/// With his toolbox of the same day (voxel add / remove, a Lighting section).
/// </remarks>
[TestFixture]
public sealed class VoxelToolRailLayoutTests
{
    private static string[] Labels(VoxelRailSection section)
        => VoxelToolRailLayout.Slots.Where(s => s.Section == section).Select(s => s.Label).ToArray();

    [Test]
    public void TheSections_AreUtilitySelectionBrushLighting_InThatOrder()
    {
        VoxelToolRailLayout.Sections.Select(s => s.Label)
            .Should().Equal("Utility", "Selection", "Brush", "Lighting");
    }

    [Test]
    public void Utility_IsThePixelRailsFive()
    {
        VoxelToolRailLayout.Slots.Where(s => s.Section == VoxelRailSection.Utility).Select(s => s.PixelTwinId)
            .Should().Equal(ToolIds.Fill, ToolIds.Pan, ToolIds.Zoom, ToolIds.Dropper, ToolIds.Symmetry);
    }

    [Test]
    public void Selection_IsThePixelRailsFour_AndTheMoveThatGoesWithThem()
    {
        VoxelToolRailLayout.Slots.Where(s => s.Section == VoxelRailSection.Selection).Select(s => s.PixelTwinId)
            .Should().Equal(ToolIds.SelectRect, ToolIds.Wand, ToolIds.Lasso, ToolIds.PaintSelect, null);
        Labels(VoxelRailSection.Selection).Last().Should().Be("Move Selection");
    }

    [Test]
    public void Brush_IsThePencilAndTheReplacer_AndTheTwoOnlyVoxelsHave()
    {
        Labels(VoxelRailSection.Brush).Should().Equal("Face Paint", "Replacer", "Voxel Add", "Voxel Remove");
    }

    [Test]
    public void Lighting_IsTheLightAndTheTwoMasks()
    {
        Labels(VoxelRailSection.Lighting).Should().Equal("Light", "Highlight Mask", "Shadow Mask");
    }

    [Test]
    public void NothingCrossedOut_IsOnTheRail()
    {
        string[] crossedOut =
        [
            ToolIds.Eraser, ToolIds.Blur, ToolIds.Jumble, ToolIds.Smudge, ToolIds.Gradient,
        ];

        VoxelToolRailLayout.Slots.Select(s => s.PixelTwinId).Should().NotContain(crossedOut);
        VoxelToolRailLayout.Slots.Select(s => s.ToolId).Should().NotContain(VoxelToolIds.FaceEraseOverride,
            "the eraser is crossed out and Face Erase is parked");
        VoxelToolRailLayout.LeftOff.Should().Contain(VoxelToolIds.FaceEraseOverride,
            "and it must not be swept into a section as if it were a plug-in's tool");
    }

    [Test]
    public void EveryPlaceThatSelectsATool_NamesARealOne_AndNoToolIsOnTheRailTwice()
    {
        var known = typeof(VoxelToolIds)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToHashSet();
        var onTheRail = VoxelToolRailLayout.Slots.Where(s => s.IsBuilt).Select(s => s.ToolId!).ToArray();

        onTheRail.Should().OnlyContain(id => known.Contains(id));
        onTheRail.Should().OnlyHaveUniqueItems();
    }

    [Test]
    public void EveryBuiltInVoxelTool_IsEitherOnTheRail_OrLeftOffOnPurpose()
    {
        var known = typeof(VoxelToolIds)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (string)f.GetRawConstantValue()!);
        var accountedFor = VoxelToolRailLayout.Slots.Where(s => s.IsBuilt).Select(s => s.ToolId!)
            .Concat(VoxelToolRailLayout.LeftOff)
            .ToHashSet();

        known.Should().OnlyContain(id => accountedFor.Contains(id),
            "a new built-in tool has to be given a place, or it lands wherever its category sends a plug-in's");
    }

    [Test]
    public void APlaceWithNoToolYet_SaysSo()
    {
        foreach (var slot in VoxelToolRailLayout.Slots.Where(s => !s.IsBuilt))
            slot.Hint.Should().Contain("Not built", $"\"{slot.Label}\" is greyed out and its tooltip is the only thing that says why");
    }

    [Test]
    public void APixelToolsShortcut_PicksItsVoxelCounterpart()
    {
        // 28 Dec 2026, Chad: "shortcuts that are pixel should be for voxel as well". The key is
        // looked up among the pixel tools; this says which voxel tool that pixel tool stands for.
        VoxelToolRailLayout.VoxelToolForPixelTool(ToolIds.Brush).Should().Be(VoxelToolIds.FacePaint);
        VoxelToolRailLayout.VoxelToolForPixelTool(ToolIds.Fill).Should().Be(VoxelToolIds.FaceFill);
        VoxelToolRailLayout.VoxelToolForPixelTool(ToolIds.Replacer).Should().Be(VoxelToolIds.FaceReplace);
        VoxelToolRailLayout.VoxelToolForPixelTool(ToolIds.Dropper).Should().Be(VoxelToolIds.FaceDropper);
        VoxelToolRailLayout.VoxelToolForPixelTool(ToolIds.Pan).Should().Be(VoxelToolIds.Pan);
        VoxelToolRailLayout.VoxelToolForPixelTool(ToolIds.Zoom).Should().Be(VoxelToolIds.Zoom);
        VoxelToolRailLayout.VoxelToolForPixelTool(ToolIds.PaintSelect).Should().Be(VoxelToolIds.VoxelSelect);
    }

    [Test]
    public void APixelToolWithNoVoxelCounterpart_OrOneNotBuiltYet_PicksNothing()
    {
        VoxelToolRailLayout.VoxelToolForPixelTool(ToolIds.Eraser).Should().BeNull("there is no voxel eraser on the rail");
        VoxelToolRailLayout.VoxelToolForPixelTool(ToolIds.Wand).Should().BeNull("the voxel wand is not built yet");
        VoxelToolRailLayout.VoxelToolForPixelTool(null).Should().BeNull();
    }

    [Test]
    public void APlugInsTool_GoesWithTheUtilities_OrWithTheBrushes()
    {
        VoxelToolRailLayout.SectionFor(VoxelToolCategory.Utility).Should().Be(VoxelRailSection.Utility);
        VoxelToolRailLayout.SectionFor(VoxelToolCategory.Face).Should().Be(VoxelRailSection.Brush);
        VoxelToolRailLayout.SectionFor(VoxelToolCategory.Edit).Should().Be(VoxelRailSection.Brush);
    }
}
