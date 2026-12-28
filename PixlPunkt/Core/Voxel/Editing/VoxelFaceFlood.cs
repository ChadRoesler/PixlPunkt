using System;
using System.Collections.Generic;

namespace PixlPunkt.Core.Voxel.Editing
{
    /// <summary>One face of one voxel.</summary>
    public readonly record struct VoxelFaceRef(int X, int Y, int Z, Face Face);

    /// <summary>
    /// The voxel bucket: which faces a fill started on one face reaches.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 27 Dec 2026, Chad's toolbox: "bucket works like bucket but for face color". The pixel
    /// bucket floods across touching pixels of one colour; this floods across touching FACES of
    /// one colour, over the model's surface. Two faces touch when they share an edge, and the
    /// surface goes round corners, so by default the fill does too: along the flat, over the
    /// edge of a block onto its side, and up the wall where a block stands on another.
    /// <c>samePlaneOnly</c> keeps it on the flat it started on.
    /// </para>
    /// <para>
    /// Only exposed faces count (a face with another voxel against it is not part of the
    /// surface). Which way each <see cref="Face"/> points is the renderer's, which is not what
    /// the enum's own comments say: <see cref="Face.Back"/> is +Z and <see cref="Face.Front"/>
    /// is -Z.
    /// </para>
    /// </remarks>
    public static class VoxelFaceFlood
    {
        private static readonly (int X, int Y, int Z)[] Normals = BuildNormals();

        private static (int X, int Y, int Z)[] BuildNormals()
        {
            var n = new (int, int, int)[6];
            n[(int)Face.Front] = (0, 0, -1);
            n[(int)Face.Back] = (0, 0, 1);
            n[(int)Face.Left] = (-1, 0, 0);
            n[(int)Face.Right] = (1, 0, 0);
            n[(int)Face.Top] = (0, 1, 0);
            n[(int)Face.Bottom] = (0, -1, 0);
            return n;
        }

        /// <summary>The way a face points, as the renderer draws it.</summary>
        public static (int X, int Y, int Z) Normal(Face face) => Normals[(int)face];

        /// <summary>The face that points along an axis direction.</summary>
        public static Face FaceToward(int x, int y, int z)
        {
            for (int i = 0; i < Normals.Length; i++)
            {
                if (Normals[i].X == x && Normals[i].Y == y && Normals[i].Z == z)
                    return (Face)i;
            }
            throw new ArgumentException("Not an axis direction.");
        }

        /// <summary>True when the two colours are within <paramref name="tolerance"/> on every channel.</summary>
        public static bool Matches(Rgba32 a, Rgba32 b, int tolerance = 0, bool ignoreAlpha = false)
        {
            return Math.Abs(a.R - b.R) <= tolerance &&
                   Math.Abs(a.G - b.G) <= tolerance &&
                   Math.Abs(a.B - b.B) <= tolerance &&
                   (ignoreAlpha || Math.Abs(a.A - b.A) <= tolerance);
        }

        /// <summary>True when the voxel is there and nothing stands against that face of it.</summary>
        public static bool IsExposed(VoxelVolume volume, int x, int y, int z, Face face)
        {
            if (!Occupied(volume, x, y, z)) return false;
            var n = Normal(face);
            return !Occupied(volume, x + n.X, y + n.Y, z + n.Z);
        }

        /// <summary>
        /// The faces a fill started on <paramref name="start"/> reaches, the start included.
        /// </summary>
        /// <param name="volume">The model.</param>
        /// <param name="start">The face clicked.</param>
        /// <param name="tolerance">How far from the clicked face's colour a face may be, per channel.</param>
        /// <param name="contiguous">
        /// True: only faces joined to the start by faces that match. False: every exposed face
        /// that matches, wherever it is on the model.
        /// </param>
        /// <param name="samePlaneOnly">
        /// True: stay on the flat the start is on (same way up, same level) and do not go round
        /// corners.
        /// </param>
        public static List<VoxelFaceRef> Collect(
            VoxelVolume volume,
            VoxelFaceRef start,
            int tolerance = 0,
            bool contiguous = true,
            bool samePlaneOnly = false)
        {
            var reached = new List<VoxelFaceRef>();
            if (volume == null || !Occupied(volume, start.X, start.Y, start.Z))
                return reached;

            tolerance = Math.Clamp(tolerance, 0, 255);
            Rgba32 target = volume.GetFaceColor(start.X, start.Y, start.Z, start.Face);

            if (!contiguous)
            {
                CollectEverywhere(volume, start, target, tolerance, samePlaneOnly, reached);
                return reached;
            }

            int size = volume.Size;
            var seen = new bool[size * size * size * 6];
            var queue = new Queue<VoxelFaceRef>();

            seen[volume.FaceIndex(volume.Index(start.X, start.Y, start.Z), start.Face)] = true;
            queue.Enqueue(start);

            Span<(int X, int Y, int Z)> along = stackalloc (int, int, int)[4];

            while (queue.Count > 0)
            {
                var face = queue.Dequeue();
                reached.Add(face);

                var n = Normal(face.Face);
                Tangents(n, along);

                for (int i = 0; i < 4; i++)
                {
                    var d = along[i];
                    int ax = face.X + d.X, ay = face.Y + d.Y, az = face.Z + d.Z;       // beside it
                    int bx = ax + n.X, by = ay + n.Y, bz = az + n.Z;                   // beside it and one out

                    VoxelFaceRef next;
                    if (Occupied(volume, bx, by, bz))
                    {
                        // A block stands there: the surface turns up its wall.
                        if (samePlaneOnly) continue;
                        next = new VoxelFaceRef(bx, by, bz, FaceToward(-d.X, -d.Y, -d.Z));
                    }
                    else if (Occupied(volume, ax, ay, az))
                    {
                        // The flat carries on.
                        next = new VoxelFaceRef(ax, ay, az, face.Face);
                    }
                    else
                    {
                        // The edge of the block: the surface goes over it onto this voxel's side.
                        if (samePlaneOnly) continue;
                        next = new VoxelFaceRef(face.X, face.Y, face.Z, FaceToward(d.X, d.Y, d.Z));
                    }

                    int at = volume.FaceIndex(volume.Index(next.X, next.Y, next.Z), next.Face);
                    if (seen[at]) continue;
                    seen[at] = true;

                    if (Matches(volume.GetFaceColor(next.X, next.Y, next.Z, next.Face), target, tolerance))
                        queue.Enqueue(next);
                }
            }

            return reached;
        }

        private static void CollectEverywhere(
            VoxelVolume volume, VoxelFaceRef start, Rgba32 target, int tolerance, bool samePlaneOnly,
            List<VoxelFaceRef> reached)
        {
            int size = volume.Size;
            var n = Normal(start.Face);
            int startLevel = (start.X * n.X) + (start.Y * n.Y) + (start.Z * n.Z);

            for (int z = 0; z < size; z++)
            {
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        if (!volume.IsOccupied(x, y, z)) continue;

                        for (int f = 0; f < 6; f++)
                        {
                            var face = (Face)f;
                            if (samePlaneOnly &&
                                (face != start.Face || ((x * n.X) + (y * n.Y) + (z * n.Z)) != startLevel))
                            {
                                continue;
                            }

                            bool isStart = x == start.X && y == start.Y && z == start.Z && face == start.Face;
                            if (!isStart && !IsExposed(volume, x, y, z, face)) continue;
                            if (!Matches(volume.GetFaceColor(x, y, z, face), target, tolerance)) continue;

                            reached.Add(new VoxelFaceRef(x, y, z, face));
                        }
                    }
                }
            }
        }

        /// <summary>The four directions that run along a face: every axis direction but its normal's.</summary>
        private static void Tangents((int X, int Y, int Z) normal, Span<(int X, int Y, int Z)> along)
        {
            int i = 0;
            if (normal.X == 0) { along[i++] = (1, 0, 0); along[i++] = (-1, 0, 0); }
            if (normal.Y == 0) { along[i++] = (0, 1, 0); along[i++] = (0, -1, 0); }
            if (normal.Z == 0) { along[i++] = (0, 0, 1); along[i++] = (0, 0, -1); }
        }

        private static bool Occupied(VoxelVolume volume, int x, int y, int z)
        {
            int size = volume.Size;
            return (uint)x < (uint)size && (uint)y < (uint)size && (uint)z < (uint)size && volume.IsOccupied(x, y, z);
        }
    }
}
