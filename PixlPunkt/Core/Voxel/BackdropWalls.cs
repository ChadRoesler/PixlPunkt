namespace PixlPunkt.Core.Voxel
{
    /// <summary>
    /// The six pictures the cage walls show behind a voxel model, worked out from the tiles the
    /// model is built from.
    /// </summary>
    /// <remarks>
    /// A model built from a front, a side and a top tile carries those same pictures on its far
    /// faces, and from over there they read the other way round. So a far wall (back, right,
    /// bottom) with no tile of its own shows the near tile MIRRORED, which is what the model in
    /// front of it shows. A far wall with its own six-face tile shows that tile untouched: it was
    /// drawn as that side looks.
    /// </remarks>
    public readonly record struct BackdropWalls(
        ImageData? Front, ImageData? Back,
        ImageData? Left, ImageData? Right,
        ImageData? Top, ImageData? Bottom)
    {
        /// <summary>
        /// Works out the six wall pictures. <paramref name="back"/>, <paramref name="right"/> and
        /// <paramref name="bottom"/> are the six-face tiles; leave them null in three-face mode.
        /// </summary>
        public static BackdropWalls From(
            ImageData? front, ImageData? side, ImageData? top,
            ImageData? back = null, ImageData? right = null, ImageData? bottom = null)
        {
            return new BackdropWalls(
                Front: front, Back: back ?? front?.MirroredLeftToRight(),
                Left: side, Right: right ?? side?.MirroredLeftToRight(),
                Top: top, Bottom: bottom ?? top?.MirroredLeftToRight());
        }
    }
}
