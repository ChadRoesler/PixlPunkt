using System;
using System.Collections.Generic;
using PixlPunkt.Core.Tools;
using PixlPunkt.Core.Tools.Settings;

namespace PixlPunkt.Core.Voxel.Tools
{
    /// <summary>
    /// The voxel bucket's options: the pixel bucket's two, and one only a surface needs.
    /// </summary>
    public sealed class VoxelFillToolSettings : ToolSettingsBase
    {
        private int _tolerance = ToolLimits.MinTolerance;
        private bool _contiguous = true;
        private bool _samePlaneOnly;

        public override string DisplayName => "Fill";

        public override string Description => "Flood a face colour over the surface of the model.";

        /// <summary>How far from the clicked face's colour a face may be and still be filled.</summary>
        public int Tolerance
        {
            get => _tolerance;
            set
            {
                int clamped = Math.Clamp(value, ToolLimits.MinTolerance, ToolLimits.MaxTolerance);
                if (_tolerance == clamped) return;
                _tolerance = clamped;
                RaiseChanged();
            }
        }

        /// <summary>Fill only faces joined to the one clicked; off fills every matching face on the model.</summary>
        public bool Contiguous
        {
            get => _contiguous;
            set
            {
                if (_contiguous == value) return;
                _contiguous = value;
                RaiseChanged();
            }
        }

        /// <summary>Stay on the flat that was clicked instead of following the surface round corners.</summary>
        public bool SamePlaneOnly
        {
            get => _samePlaneOnly;
            set
            {
                if (_samePlaneOnly == value) return;
                _samePlaneOnly = value;
                RaiseChanged();
            }
        }

        public override IEnumerable<IToolOption> GetOptions()
        {
            yield return new SliderOption(
                "tolerance", "Tolerance", ToolLimits.MinTolerance, ToolLimits.MaxTolerance, Tolerance,
                v => Tolerance = (int)v, Order: 0, Tooltip: "Color matching tolerance");

            yield return new ToggleOption(
                "contiguous", "Contiguous", Contiguous, v => Contiguous = v, Order: 1,
                Tooltip: "Fill only faces joined to the one you click. Off: every matching face on the model.");

            yield return new ToggleOption(
                "samePlaneOnly", "This plane only", SamePlaneOnly, v => SamePlaneOnly = v, Order: 2,
                Tooltip: "Stay on the flat you click instead of following the surface round corners.");
        }
    }

    /// <summary>
    /// The voxel replacer's options. It is the pixel replacer for faces: a brush that changes
    /// only the faces it passes over whose colour is the background colour, to the foreground.
    /// </summary>
    public sealed class VoxelReplacerToolSettings : ToolSettingsBase
    {
        private int _tolerance = ToolLimits.MinTolerance;

        public override string DisplayName => "Replacer";

        public override string Description => "Replace one face colour with another.";

        /// <summary>How far from the background colour a face may be and still be replaced.</summary>
        public int Tolerance
        {
            get => _tolerance;
            set
            {
                int clamped = Math.Clamp(value, ToolLimits.MinTolerance, ToolLimits.MaxTolerance);
                if (_tolerance == clamped) return;
                _tolerance = clamped;
                RaiseChanged();
            }
        }

        public override IEnumerable<IToolOption> GetOptions()
        {
            yield return new SliderOption(
                "tolerance", "Tolerance", ToolLimits.MinTolerance, ToolLimits.MaxTolerance, Tolerance,
                v => Tolerance = (int)v, Order: 0,
                Tooltip: "How close to the background colour a face has to be to be replaced");
        }
    }
}
