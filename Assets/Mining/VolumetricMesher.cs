using System.Collections.Generic;
using UnityEngine;

namespace Archeology.Mining
{
    /// <summary>
    /// Watertight 3D surface extractor using alternating-parity Marching Tetrahedra.
    /// Supports arbitrary 3D topology including deep shafts, side pockets, overhangs, and tunnels.
    /// </summary>
    public static class VolumetricMesher
    {
        private static readonly Vector3Int[] CornerOffsets =
        {
            new Vector3Int(0, 0, 0), // 0
            new Vector3Int(1, 0, 0), // 1
            new Vector3Int(1, 0, 1), // 2
            new Vector3Int(0, 0, 1), // 3
            new Vector3Int(0, 1, 0), // 4
            new Vector3Int(1, 1, 0), // 5
            new Vector3Int(1, 1, 1), // 6
            new Vector3Int(0, 1, 1), // 7
        };

        // Even parity ((x + y + z) & 1) == 0: 5 tetrahedra with matching neighbor face diagonals
        private static readonly int[,] EvenTets =
        {
            { 0, 1, 2, 5 },
            { 0, 2, 3, 7 },
            { 0, 4, 5, 7 },
            { 2, 5, 6, 7 },
            { 0, 2, 5, 7 },
        };

        // Odd parity ((x + y + z) & 1) == 1: complementary 5 tetrahedra so adjacent cells share diagonals
        private static readonly int[,] OddTets =
        {
            { 1, 0, 3, 4 },
            { 1, 2, 3, 6 },
            { 1, 4, 5, 6 },
            { 3, 4, 6, 7 },
            { 1, 3, 4, 6 },
        };

        private static readonly Vector3[] CubePos = new Vector3[8];
        private static readonly float[] CubeVal = new float[8];

        private static readonly Vector3[] InPos = new Vector3[4];
        private static readonly float[] InVal = new float[4];
        private static readonly Vector3[] OutPos = new Vector3[4];
        private static readonly float[] OutVal = new float[4];

        private static readonly List<Color> ScratchColors = new List<Color>(2048);

        /// <summary>
        /// Extracts a smooth 3D mesh for the iso-surface <paramref name="density"/> &gt;= <paramref name="isoLevel"/>
        /// across the full volume, optionally baking 3D voxel sky-light into vertex colors.
        /// </summary>
        public static void BuildMesh(
            float[,,] density,
            float voxelSize,
            Vector3 originOffset,
            float isoLevel,
            List<Vector3> outVertices,
            List<Vector3> outNormals,
            List<Vector2> outUvs,
            List<int> outTriangles,
            Mesh targetMesh,
            float[,,] skyLight = null)
        {
            BuildMeshRange(
                density,
                0, density.GetLength(0) - 1,
                0, density.GetLength(1) - 1,
                0, density.GetLength(2) - 1,
                voxelSize,
                originOffset,
                isoLevel,
                outVertices,
                outNormals,
                outUvs,
                outTriangles,
                targetMesh,
                skyLight
            );
        }

        /// <summary>
        /// Extracts a smooth 3D mesh for a sub-region [xStart..xEnd), [yStart..yEnd), [zStart..zEnd)
        /// of the density field, computing normals inline and optionally baking trilinear sky-light vertex colors.
        /// </summary>
        public static void BuildMeshRange(
            float[,,] density,
            int xStart, int xEnd,
            int yStart, int yEnd,
            int zStart, int zEnd,
            float voxelSize,
            Vector3 originOffset,
            float isoLevel,
            List<Vector3> outVertices,
            List<Vector3> outNormals,
            List<Vector2> outUvs,
            List<int> outTriangles,
            Mesh targetMesh,
            float[,,] skyLight = null)
        {
            outVertices.Clear();
            outNormals.Clear();
            outUvs.Clear();
            outTriangles.Clear();

            int maxX = Mathf.Min(xEnd, density.GetLength(0) - 1);
            int maxY = Mathf.Min(yEnd, density.GetLength(1) - 1);
            int maxZ = Mathf.Min(zEnd, density.GetLength(2) - 1);

            for (int z = Mathf.Max(0, zStart); z < maxZ; z++)
            {
                for (int y = Mathf.Max(0, yStart); y < maxY; y++)
                {
                    for (int x = Mathf.Max(0, xStart); x < maxX; x++)
                    {
                        bool anyInside = false;
                        bool anyOutside = false;

                        for (int c = 0; c < 8; c++)
                        {
                            Vector3Int o = CornerOffsets[c];
                            float val = density[x + o.x, y + o.y, z + o.z];
                            CubeVal[c] = val;
                            if (val >= isoLevel) anyInside = true;
                            else anyOutside = true;
                        }

                        if (!anyInside || !anyOutside)
                            continue;

                        for (int c = 0; c < 8; c++)
                        {
                            Vector3Int o = CornerOffsets[c];
                            CubePos[c] = new Vector3(
                                (x + o.x) * voxelSize + originOffset.x,
                                (y + o.y) * voxelSize + originOffset.y,
                                (z + o.z) * voxelSize + originOffset.z
                            );
                        }

                        int[,] tets = ((x + y + z) & 1) == 0 ? EvenTets : OddTets;
                        for (int t = 0; t < 5; t++)
                        {
                            ProcessTetrahedron(
                                tets[t, 0], tets[t, 1], tets[t, 2], tets[t, 3],
                                isoLevel, outVertices, outNormals, outUvs, outTriangles
                            );
                        }
                    }
                }
            }

            targetMesh.Clear(true);
            if (outVertices.Count > 65535)
            {
                targetMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }
            targetMesh.SetVertices(outVertices);
            targetMesh.SetNormals(outNormals);
            targetMesh.SetUVs(0, outUvs);

            // Bake smooth trilinear 3D voxel sky-light into vertex colors (white = 1.0 full sky light)
            ScratchColors.Clear();
            int vertCount = outVertices.Count;
            if (ScratchColors.Capacity < vertCount)
                ScratchColors.Capacity = vertCount;

            if (skyLight != null)
            {
                int gxMax = skyLight.GetLength(0) - 1;
                int gyMax = skyLight.GetLength(1) - 1;
                int gzMax = skyLight.GetLength(2) - 1;
                float invVoxel = 1f / Mathf.Max(0.0001f, voxelSize);
                float sampleOffset = voxelSize * 0.65f;

                for (int i = 0; i < vertCount; i++)
                {
                    Vector3 samplePos = outVertices[i] + outNormals[i] * sampleOffset;
                    float fx = Mathf.Clamp((samplePos.x - originOffset.x) * invVoxel, 0f, gxMax - 0.001f);
                    float fy = Mathf.Clamp((samplePos.y - originOffset.y) * invVoxel, 0f, gyMax - 0.001f);
                    float fz = Mathf.Clamp((samplePos.z - originOffset.z) * invVoxel, 0f, gzMax - 0.001f);

                    int x0 = (int)fx;
                    int y0 = (int)fy;
                    int z0 = (int)fz;
                    float tx = fx - x0;
                    float ty = fy - y0;
                    float tz = fz - z0;

                    float c000 = skyLight[x0, y0, z0];
                    float c100 = skyLight[x0 + 1, y0, z0];
                    float c010 = skyLight[x0, y0 + 1, z0];
                    float c110 = skyLight[x0 + 1, y0 + 1, z0];
                    float c001 = skyLight[x0, y0, z0 + 1];
                    float c101 = skyLight[x0 + 1, y0, z0 + 1];
                    float c011 = skyLight[x0, y0 + 1, z0 + 1];
                    float c111 = skyLight[x0 + 1, y0 + 1, z0 + 1];

                    float c00 = c000 + (c100 - c000) * tx;
                    float c10 = c010 + (c110 - c010) * tx;
                    float c01 = c001 + (c101 - c001) * tx;
                    float c11 = c011 + (c111 - c011) * tx;

                    float c0 = c00 + (c10 - c00) * ty;
                    float c1 = c01 + (c11 - c01) * ty;
                    float lightVal = Mathf.Clamp01(c0 + (c1 - c0) * tz);

                    ScratchColors.Add(new Color(lightVal, lightVal, lightVal, 1f));
                }
            }
            else
            {
                for (int i = 0; i < vertCount; i++)
                    ScratchColors.Add(Color.white);
            }

            targetMesh.SetColors(ScratchColors);
            targetMesh.SetTriangles(outTriangles, 0, true);
        }

        private static void ProcessTetrahedron(
            int c0, int c1, int c2, int c3,
            float isoLevel,
            List<Vector3> verts,
            List<Vector3> normals,
            List<Vector2> uvs,
            List<int> tris)
        {
            int inCount = 0;
            int outCount = 0;

            ClassifyCorner(c0, isoLevel, ref inCount, ref outCount);
            ClassifyCorner(c1, isoLevel, ref inCount, ref outCount);
            ClassifyCorner(c2, isoLevel, ref inCount, ref outCount);
            ClassifyCorner(c3, isoLevel, ref inCount, ref outCount);

            if (inCount == 0 || outCount == 0)
                return;

            if (inCount == 1)
            {
                Vector3 p0 = Interpolate(InPos[0], InVal[0], OutPos[0], OutVal[0], isoLevel);
                Vector3 p1 = Interpolate(InPos[0], InVal[0], OutPos[1], OutVal[1], isoLevel);
                Vector3 p2 = Interpolate(InPos[0], InVal[0], OutPos[2], OutVal[2], isoLevel);
                Vector3 outDir = (OutPos[0] + OutPos[1] + OutPos[2]) * (1f / 3f) - InPos[0];
                EmitOrientedTriangle(p0, p1, p2, outDir, verts, normals, uvs, tris);
            }
            else if (inCount == 3)
            {
                Vector3 p0 = Interpolate(InPos[0], InVal[0], OutPos[0], OutVal[0], isoLevel);
                Vector3 p1 = Interpolate(InPos[1], InVal[1], OutPos[0], OutVal[0], isoLevel);
                Vector3 p2 = Interpolate(InPos[2], InVal[2], OutPos[0], OutVal[0], isoLevel);
                Vector3 outDir = OutPos[0] - (InPos[0] + InPos[1] + InPos[2]) * (1f / 3f);
                EmitOrientedTriangle(p0, p1, p2, outDir, verts, normals, uvs, tris);
            }
            else
            {
                Vector3 p00 = Interpolate(InPos[0], InVal[0], OutPos[0], OutVal[0], isoLevel);
                Vector3 p01 = Interpolate(InPos[0], InVal[0], OutPos[1], OutVal[1], isoLevel);
                Vector3 p11 = Interpolate(InPos[1], InVal[1], OutPos[1], OutVal[1], isoLevel);
                Vector3 p10 = Interpolate(InPos[1], InVal[1], OutPos[0], OutVal[0], isoLevel);
                Vector3 outDir = (OutPos[0] + OutPos[1]) * 0.5f - (InPos[0] + InPos[1]) * 0.5f;

                EmitOrientedTriangle(p00, p01, p11, outDir, verts, normals, uvs, tris);
                EmitOrientedTriangle(p00, p11, p10, outDir, verts, normals, uvs, tris);
            }
        }

        private static void ClassifyCorner(int cornerIndex, float isoLevel, ref int inCount, ref int outCount)
        {
            float val = CubeVal[cornerIndex];
            Vector3 pos = CubePos[cornerIndex];
            if (val >= isoLevel)
            {
                InPos[inCount] = pos;
                InVal[inCount] = val;
                inCount++;
            }
            else
            {
                OutPos[outCount] = pos;
                OutVal[outCount] = val;
                outCount++;
            }
        }

        private static Vector3 Interpolate(Vector3 pA, float vA, Vector3 pB, float vB, float isoLevel)
        {
            float denom = vB - vA;
            if (Mathf.Abs(denom) < 1e-5f)
                return (pA + pB) * 0.5f;

            float t = Mathf.Clamp01((isoLevel - vA) / denom);
            return Vector3.LerpUnclamped(pA, pB, t);
        }

        private static void EmitOrientedTriangle(
            Vector3 a, Vector3 b, Vector3 c,
            Vector3 desiredOutwardDir,
            List<Vector3> verts,
            List<Vector3> normals,
            List<Vector2> uvs,
            List<int> tris)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a);
            float sqrMag = normal.sqrMagnitude;
            if (sqrMag < 1e-10f)
                return;

            if (Vector3.Dot(normal, desiredOutwardDir) < 0f)
            {
                Vector3 tmp = b;
                b = c;
                c = tmp;
                normal = -normal;
            }

            Vector3 unitNormal = normal / Mathf.Sqrt(sqrMag);
            Vector3 absN = new Vector3(Mathf.Abs(unitNormal.x), Mathf.Abs(unitNormal.y), Mathf.Abs(unitNormal.z));
            int baseIndex = verts.Count;

            verts.Add(a);
            verts.Add(b);
            verts.Add(c);

            normals.Add(unitNormal);
            normals.Add(unitNormal);
            normals.Add(unitNormal);

            uvs.Add(ProjectUv(a, absN));
            uvs.Add(ProjectUv(b, absN));
            uvs.Add(ProjectUv(c, absN));

            tris.Add(baseIndex);
            tris.Add(baseIndex + 1);
            tris.Add(baseIndex + 2);
        }

        private static Vector2 ProjectUv(Vector3 pos, Vector3 absNormal)
        {
            if (absNormal.y >= absNormal.x && absNormal.y >= absNormal.z)
                return new Vector2(pos.x, pos.z);

            if (absNormal.x >= absNormal.z)
                return new Vector2(pos.z, pos.y);

            return new Vector2(pos.x, pos.y);
        }
    }
}
