using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 면 컬링(face culling) 방식 메쉬 생성기.
    /// 고체 블록의 6면 중 "이웃이 공기인 면"만 사각형으로 뽑는다.
    ///
    /// 성능상 중요한 두 가지:
    ///  1. 이웃 조회를 VoxelWorld 딕셔너리로 하면 청크당 24,576회 해시 조회가 생긴다.
    ///     같은 청크 안 이웃(전체의 대부분)은 배열 인덱스로 직접 읽고,
    ///     경계에서만 미리 잡아둔 이웃 청크 6개를 쓴다.
    ///  2. 6면이 전부 꽉 찬 청크로 둘러싸인 꽉 찬 청크는 면이 하나도 안 나온다.
    ///     스캔 자체를 건너뛴다 (지하 깊숙한 청크 대부분이 여기 해당).
    ///
    /// 리스트는 인스턴스 필드로 재사용해서 재생성마다 GC 할당이 생기지 않게 했다.
    /// </summary>
    public class ChunkMesher
    {
        const int S = Chunk.Size;          // 16
        const int StrideZ = S;             // 로컬 인덱스 = (ly * S + lz) * S + lx
        const int StrideY = S * S;

        // 단위 큐브의 8개 정점
        static readonly Vector3[] CubeVerts =
        {
            new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(0, 1, 0),
            new Vector3(0, 0, 1), new Vector3(1, 0, 1), new Vector3(1, 1, 1), new Vector3(0, 1, 1),
        };

        // 면 6개의 이웃 방향
        static readonly Vector3Int[] FaceDirs =
        {
            new Vector3Int(0, 0, -1), // 0 Back
            new Vector3Int(0, 0,  1), // 1 Front
            new Vector3Int(0, 1,  0), // 2 Top
            new Vector3Int(0, -1, 0), // 3 Bottom
            new Vector3Int(-1, 0, 0), // 4 Left
            new Vector3Int(1, 0,  0), // 5 Right
        };

        // 면별 정점 인덱스 4개 (평탄화). 삼각형은 (0,1,2, 2,1,3) 순서로 감는다.
        static readonly int[] FaceVertIndices =
        {
            0, 3, 1, 2, // Back
            5, 6, 4, 7, // Front
            3, 7, 2, 6, // Top
            1, 5, 0, 4, // Bottom
            4, 7, 0, 3, // Left
            1, 2, 5, 6, // Right
        };

        // 조명 시스템이 없으므로(SPEC 9장은 이번 범위 밖) 면 방향별 밝기를 정점 색에 구워 넣어
        // 입체감을 만든다. 이게 없으면 전부 같은 색 평면으로 보여서 굴착 형태가 안 읽힌다.
        static readonly float[] FaceShade = { 0.62f, 0.62f, 1.00f, 0.42f, 0.78f, 0.78f };

        // (블록종류 x 면) 최종 색을 미리 계산해둔다. 면마다 곱셈하지 않으려고.
        static readonly Color32[] FaceColors = BuildFaceColors();

        static readonly Bounds ChunkBounds =
            new Bounds(new Vector3(S * 0.5f, S * 0.5f, S * 0.5f), new Vector3(S, S, S));

        static Color32[] BuildFaceColors()
        {
            var types = System.Enum.GetValues(typeof(BlockType));
            var table = new Color32[types.Length * 6];
            foreach (BlockType t in types)
            {
                Color32 c = BlockDatabase.Color(t);
                for (int f = 0; f < 6; f++)
                {
                    float s = FaceShade[f];
                    table[(int)t * 6 + f] = new Color32((byte)(c.r * s), (byte)(c.g * s), (byte)(c.b * s), 255);
                }
            }
            return table;
        }

        readonly List<Vector3> vertices = new List<Vector3>(1 << 14);
        readonly List<Vector3> normals = new List<Vector3>(1 << 14);
        readonly List<Color32> colors = new List<Color32>(1 << 14);
        readonly List<int> triangles = new List<int>(1 << 15);
        readonly Chunk[] neighborChunks = new Chunk[6];

        public void Build(Chunk chunk, VoxelWorld world, Mesh target)
        {
            vertices.Clear();
            normals.Clear();
            colors.Clear();
            triangles.Clear();

            if (chunk.SolidCount > 0)
                Emit(chunk, world);

            target.Clear();
            if (vertices.Count > 0)
            {
                target.SetVertices(vertices, 0, vertices.Count, MeshUpdateFlags.DontRecalculateBounds);
                target.SetNormals(normals, 0, normals.Count, MeshUpdateFlags.DontRecalculateBounds);
                target.SetColors(colors, 0, colors.Count, MeshUpdateFlags.DontRecalculateBounds);
                target.SetTriangles(triangles, 0, false);
                target.bounds = ChunkBounds;
            }
        }

        void Emit(Chunk chunk, VoxelWorld world)
        {
            for (int f = 0; f < 6; f++)
                neighborChunks[f] = world.GetChunk(chunk.Coord + FaceDirs[f]);

            if (IsFullyBuried(chunk)) return;

            BlockType[] blocks = chunk.RawBlocks;

            for (int ly = 0; ly < S; ly++)
            for (int lz = 0; lz < S; lz++)
            for (int lx = 0; lx < S; lx++)
            {
                BlockType type = blocks[(ly * StrideZ + lz) * S + lx];
                if (type == BlockType.Air) continue;

                int colorBase = (int)type * 6;

                for (int f = 0; f < 6; f++)
                {
                    Vector3Int d = FaceDirs[f];
                    int nx = lx + d.x, ny = ly + d.y, nz = lz + d.z;

                    BlockType neighbor;
                    if ((uint)nx < S && (uint)ny < S && (uint)nz < S)
                    {
                        neighbor = blocks[(ny * StrideZ + nz) * S + nx];
                    }
                    else
                    {
                        Chunk nc = neighborChunks[f];
                        neighbor = nc == null
                            ? BlockType.Air
                            : nc.RawBlocks[(((ny & (S - 1)) * StrideZ) + (nz & (S - 1))) * S + (nx & (S - 1))];
                    }

                    if (neighbor != BlockType.Air) continue;

                    AddFace(f, lx, ly, lz, FaceColors[colorBase + f]);
                }
            }
        }

        /// <summary>
        /// 자기도 꽉 찼고 6방향 이웃도 전부 꽉 찬 청크는 노출된 면이 하나도 없다.
        /// 맵 가장자리(이웃 없음)와 부분적으로만 채워진 최하단 청크는 여기에 걸리지 않는다.
        /// </summary>
        bool IsFullyBuried(Chunk chunk)
        {
            if (!chunk.IsFull) return false;
            for (int f = 0; f < 6; f++)
            {
                Chunk n = neighborChunks[f];
                if (n == null || !n.IsFull) return false;
            }
            return true;
        }

        void AddFace(int face, int lx, int ly, int lz, Color32 color)
        {
            int v0 = vertices.Count;
            Vector3 normal = FaceDirs[face];
            var origin = new Vector3(lx, ly, lz);
            int fi = face * 4;

            for (int i = 0; i < 4; i++)
            {
                vertices.Add(origin + CubeVerts[FaceVertIndices[fi + i]]);
                normals.Add(normal);
                colors.Add(color);
            }

            triangles.Add(v0 + 0);
            triangles.Add(v0 + 1);
            triangles.Add(v0 + 2);
            triangles.Add(v0 + 2);
            triangles.Add(v0 + 1);
            triangles.Add(v0 + 3);
        }
    }
}
