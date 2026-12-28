namespace PixlPunkt.Core.Voxel.Tools
{
    /// <summary>Built-in voxel tool identifiers.</summary>
    public static class VoxelToolIds
    {
        public const string FacePaint = "pixlpunkt.voxel.facepaint";
        public const string FaceDropper = "pixlpunkt.voxel.facedropper";
        public const string FaceEraseOverride = "pixlpunkt.voxel.faceeraseoverride";
        /// <summary>The bucket: floods a face colour over the surface.</summary>
        public const string FaceFill = "pixlpunkt.voxel.facefill";
        /// <summary>The replacer: a brush that turns faces of the background colour into the foreground colour.</summary>
        public const string FaceReplace = "pixlpunkt.voxel.facereplace";
        public const string VoxelCreate = "pixlpunkt.voxel.create";
        public const string VoxelDelete = "pixlpunkt.voxel.delete";
        public const string VoxelSelect = "pixlpunkt.voxel.select";
        public const string VoxelMove = "pixlpunkt.voxel.move";
        public const string Lighting = "pixlpunkt.voxel.lighting";
        /// <summary>Left-drag moves the view. The voxel counterpart of the pixel Pan tool.</summary>
        public const string Pan = "pixlpunkt.voxel.pan";
        /// <summary>Click zooms in, Alt-click out. The voxel counterpart of the pixel Zoom tool.</summary>
        public const string Zoom = "pixlpunkt.voxel.zoom";
    }
}
