using System;

namespace PixlPunkt.Core.Voxel
{
    /// <summary>
    /// How the voxel point light fades with distance: full strength out to a START radius, nothing
    /// past an END radius, and a straight fade between the two.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 27 Dec 2026, Chad: "intensity and falloff need to be a visible thing ... 2 3 circle
    /// spheres, circles on x y z, being able to see where the falloff starts and stops (this was
    /// a thing i loved in maya that made lighting soooo much easier)."
    /// </para>
    /// <para>
    /// The light used to fade as <c>1 / (1 + k * distance)</c>: one number, no start and no stop,
    /// a tail that never reaches zero, so there was nothing to draw a ring at. Two radii in voxel
    /// units can be drawn exactly where they act. The fade between them is linear on purpose:
    /// half way between the rings is half the light, which is something you can read off the
    /// picture.
    /// </para>
    /// <para>
    /// A light saved before this has no radii (<c>end &lt;= 0</c>) and still renders with the old
    /// curve until <see cref="FromLegacy"/> has given it some.
    /// </para>
    /// </remarks>
    public static class VoxelLightFalloff
    {
        /// <summary>The radii and what the light's intensity has to be multiplied by to go with them.</summary>
        public readonly record struct Radii(float Start, float End, float IntensityScale);

        /// <summary>True when the light has real radii; false means the old curve is in force.</summary>
        public static bool HasRadii(float end) => end > 0f;

        /// <summary>
        /// The light's strength at <paramref name="distance"/>, 0 to 1.
        /// </summary>
        /// <param name="distance">Distance from the light, in voxel units.</param>
        /// <param name="start">Full strength out to here.</param>
        /// <param name="end">Nothing from here on. Zero or less: no radii, use the old curve.</param>
        /// <param name="legacyFalloff">The old curve's factor, used only when there are no radii.</param>
        public static float Attenuation(float distance, float start, float end, float legacyFalloff)
        {
            if (end <= 0f)
                return 1f / (1f + MathF.Max(0f, legacyFalloff) * MathF.Max(0f, distance));

            if (start < 0f) start = 0f;
            if (distance <= start) return 1f;
            if (distance >= end) return 0f;      // also the hard edge when end <= start
            return (end - distance) / (end - start);
        }

        /// <summary>
        /// Radii that light a model the way its old falloff factor did, as near as a straight fade
        /// can: the fade is laid through the old curve's values at the nearest and farthest parts
        /// of the model, so across the model itself the two agree closely.
        /// </summary>
        /// <param name="legacyFalloff">The saved factor <c>k</c> of <c>1 / (1 + k * d)</c>.</param>
        /// <param name="nearest">Distance from the light to the nearest part of the model.</param>
        /// <param name="farthest">Distance from the light to the farthest part of the model.</param>
        /// <returns>
        /// The radii, and an intensity scale below 1 when the old curve was already well under
        /// full strength at the light itself (which a fade starting at 1 cannot say on its own).
        /// </returns>
        public static Radii FromLegacy(float legacyFalloff, float nearest, float farthest)
        {
            float d1 = MathF.Max(0f, MathF.Min(nearest, farthest));
            float d2 = MathF.Max(nearest, farthest);
            if (d2 - d1 < 1f)
            {
                float mid = (d1 + d2) * 0.5f;
                d1 = MathF.Max(0f, mid - 1f);
                d2 = mid + 1f;
            }

            float k = MathF.Max(0f, legacyFalloff);
            if (k <= 1e-6f)
                return new Radii(d2 * 2f, d2 * 4f, 1f);         // no falloff: the model sits inside full strength

            float a1 = 1f / (1f + k * d1);
            float a2 = 1f / (1f + k * d2);
            float slope = (a1 - a2) / (d2 - d1);                 // how fast it fades, as a positive number
            float atLight = a1 + slope * d1;                     // where the straight fade would be at the light
            float end = d2 + a2 / slope;

            if (atLight >= 1f)
            {
                float start = MathF.Max(0f, d1 - (1f - a1) / slope);
                return new Radii(start, MathF.Max(end, start + 0.5f), 1f);
            }

            return new Radii(0f, MathF.Max(end, 0.5f), atLight);
        }

        /// <summary>
        /// Radii for a light that has never been set up: the near side of the model inside full
        /// strength, the far side well into the fade, and both rings close enough to the model to
        /// be on screen with it.
        /// </summary>
        /// <param name="lightToCentre">Distance from the light to the middle of the model.</param>
        /// <param name="modelRadius">Half the model's longest diagonal.</param>
        public static Radii Recommended(float lightToCentre, float modelRadius)
        {
            float d = MathF.Max(1f, lightToCentre);
            float r = MathF.Max(1f, modelRadius);
            float start = MathF.Max(0.5f, d - r * 0.5f);
            float end = MathF.Max(start + 1f, d + r * 1.5f);
            return new Radii(start, end, 1f);
        }
    }
}
