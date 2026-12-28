using System.Collections.Generic;
using PixlPunkt.Core.Tools;
using PixlPunkt.PluginSdk.Voxel;

namespace PixlPunkt.Core.Voxel.Tools
{
    /// <summary>The sections of the voxel tool rail, top to bottom.</summary>
    public enum VoxelRailSection
    {
        Utility,
        Selection,
        Brush,
        Lighting,
    }

    /// <summary>
    /// One place on the voxel tool rail.
    /// </summary>
    /// <param name="Section">The section it sits in.</param>
    /// <param name="Label">Its name.</param>
    /// <param name="ToolId">
    /// The voxel tool it selects, or null when the tool is in the plan and not built yet: the
    /// place is still shown, greyed out, so the rail has its final shape from the start.
    /// </param>
    /// <param name="PixelTwinId">
    /// The pixel tool it is the voxel counterpart of, whose icon it wears so the two rails read
    /// as one. Null for a tool with no pixel counterpart (add a voxel, the light).
    /// </param>
    /// <param name="Hint">A line for the tooltip: what the modifiers do, or what it will do.</param>
    public sealed record VoxelRailSlot(
        VoxelRailSection Section,
        string Label,
        string? ToolId,
        string? PixelTwinId = null,
        string? Hint = null)
    {
        /// <summary>False for a place whose tool is planned and not built.</summary>
        public bool IsBuilt => ToolId != null;
    }

    /// <summary>
    /// What is on the voxel tool rail and in what order.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 27 Dec 2026, Chad, over a screenshot of the pixel rail: "for the tool rail i think we need
    /// to hit a bit of an organization part here first". He ringed the swatches, Utility and
    /// Selection (they stay), left the pencil and the replacer standing in Brush and crossed out
    /// the rest of it, and crossed out Tile and Shape whole. With his toolbox of the same day
    /// (voxel add and remove under Brushes, a Lighting section with the two masks and the light)
    /// that gives the table below: the voxel rail is the pixel rail with the parts that mean
    /// nothing on a voxel model taken out and the parts only a voxel model has put in.
    /// </para>
    /// <para>
    /// The eraser is crossed out and Face Erase is parked ("erase face could mean many things
    /// here so we can skip the face erase for now"): the existing Face Erase tool is left off
    /// this rail (<see cref="LeftOff"/>) and stays on the strip across the top of the viewport.
    /// </para>
    /// </remarks>
    public static class VoxelToolRailLayout
    {
        /// <summary>The sections in order, with the label each is headed by.</summary>
        public static IReadOnlyList<(VoxelRailSection Section, string Label)> Sections { get; } =
        [
            (VoxelRailSection.Utility, "Utility"),
            (VoxelRailSection.Selection, "Selection"),
            (VoxelRailSection.Brush, "Brush"),
            (VoxelRailSection.Lighting, "Lighting"),
        ];

        /// <summary>Every place on the rail, in the order it is laid out (two to a row).</summary>
        public static IReadOnlyList<VoxelRailSlot> Slots { get; } =
        [
            // Utility: the pixel rail's five, for a voxel model.
            new(VoxelRailSection.Utility, "Fill", VoxelToolIds.FaceFill, ToolIds.Fill, "Click a face to flood its colour over the surface\nRight-click: pick up a colour"),
            new(VoxelRailSection.Utility, "Pan", VoxelToolIds.Pan, ToolIds.Pan, "Drag to move the view"),
            new(VoxelRailSection.Utility, "Zoom", VoxelToolIds.Zoom, ToolIds.Zoom, "Click to zoom in, Alt-click to zoom out"),
            new(VoxelRailSection.Utility, "Dropper", VoxelToolIds.FaceDropper, ToolIds.Dropper, "Click a face to pick up its colour"),
            new(VoxelRailSection.Utility, "Symmetry", null, ToolIds.Symmetry, "Mirrors edits across the model. Not built for voxels yet."),

            // Selection: the pixel rail's four, selecting voxels, and the move that goes with them.
            new(VoxelRailSection.Selection, "Rectangle Select", null, ToolIds.SelectRect, "Not built for voxels yet."),
            new(VoxelRailSection.Selection, "Magic Wand", null, ToolIds.Wand, "Selects by face colour. Not built for voxels yet."),
            new(VoxelRailSection.Selection, "Lasso", null, ToolIds.Lasso, "Not built for voxels yet."),
            new(VoxelRailSection.Selection, "Paint Select", VoxelToolIds.VoxelSelect, ToolIds.PaintSelect, "Click or drag over voxels to select them\nShift: add   Ctrl: toggle   Alt: remove"),
            new(VoxelRailSection.Selection, "Move Selection", VoxelToolIds.VoxelMove),

            // Brush: the pencil and the replacer from the pixel rail, and the two only voxels have.
            new(VoxelRailSection.Brush, "Face Paint", VoxelToolIds.FacePaint, ToolIds.Brush, "Shift: paint the whole voxel\nRight-click: pick up a colour"),
            new(VoxelRailSection.Brush, "Replacer", VoxelToolIds.FaceReplace, ToolIds.Replacer, "Brush over faces: the ones in the background colour turn to the foreground colour\nRight-click: pick up a colour"),
            new(VoxelRailSection.Brush, "Voxel Add", VoxelToolIds.VoxelCreate, null, "Right-click: pick up a colour"),
            new(VoxelRailSection.Brush, "Voxel Remove", VoxelToolIds.VoxelDelete),

            // Lighting: only a voxel model has any.
            new(VoxelRailSection.Lighting, "Light", VoxelToolIds.Lighting, null, "Colour, intensity, where the fade starts and stops"),
            new(VoxelRailSection.Lighting, "Highlight Mask", null, null, "Paints where highlights are allowed. Not built yet."),
            new(VoxelRailSection.Lighting, "Shadow Mask", null, null, "Paints where shadows are allowed. Not built yet."),
        ];

        /// <summary>
        /// Built-in voxel tools that exist and are deliberately not on this rail. They are not
        /// plug-ins, and must not be swept into a section as if they were.
        /// </summary>
        public static IReadOnlySet<string> LeftOff { get; } = new HashSet<string>
        {
            VoxelToolIds.FaceEraseOverride,
        };

        /// <summary>
        /// The voxel tool that stands in for a pixel tool, so the pixel tool's shortcut can pick
        /// it while the voxel workspace is the one being worked in (Chad, 28 Dec 2026: "shortcuts
        /// that are pixel should be for voxel as well").
        /// </summary>
        /// <returns>
        /// The voxel tool's id; null when the pixel tool has no voxel counterpart, or has one
        /// that is not built yet.
        /// </returns>
        public static string? VoxelToolForPixelTool(string? pixelToolId)
        {
            if (string.IsNullOrWhiteSpace(pixelToolId))
                return null;

            foreach (var slot in Slots)
            {
                if (slot.PixelTwinId == pixelToolId)
                    return slot.ToolId;
            }
            return null;
        }

        /// <summary>The section a tool that is not in <see cref="Slots"/> (a plug-in's) is added to.</summary>
        public static VoxelRailSection SectionFor(VoxelToolCategory category)
            => category == VoxelToolCategory.Utility ? VoxelRailSection.Utility : VoxelRailSection.Brush;
    }
}
