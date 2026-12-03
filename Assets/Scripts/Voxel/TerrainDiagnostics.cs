using System.Collections.Generic;
using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// 밀도 지형 검증용 측정. **표본을 직접** 읽는다 — 1m 칸 단위 다수결·평균이 결과를 가리지 않게 하려는 것이다
    /// (B-1 에서 임시로 두었던 칸 단위 호환 층은 B-2 에서 걷혔다). 게임 로직은 쓰지 않고 테스트·로그·스크린샷 스크립트만 쓴다.
    /// </summary>
    public static class TerrainDiagnostics
    {
        /// <summary>표본 열 (i,k) 을 위에서 아래로 훑어 연속된 같은 재질 구간으로 묶는다. 깊이는 m 단위(구간 길이 / 표본 간격).</summary>
        public struct Layer
        {
            public BlockType Type;
            public int FirstSample;   // 위쪽 끝 표본 층 인덱스 (j, 큰 값이 위)
            public int LastSample;    // 아래쪽 끝 표본 층 인덱스
            public int Samples => FirstSample - LastSample + 1;
            public float TopY => WorldSettings.SampleCenterY(FirstSample) + WorldSettings.SampleSize * 0.5f;
            public float BottomY => WorldSettings.SampleCenterY(LastSample) - WorldSettings.SampleSize * 0.5f;
        }

        /// <param name="foldOre">참이면 광석·광맥 표본을 그 깊이의 모암(지층 표)으로 접어서 센다 — 광석이 많아 광석 없는 열이 없을 때 지층 구성만 보려고.</param>
        public static List<Layer> ScanColumn(VoxelWorld world, int i, int k, bool foldOre = false)
        {
            var result = new List<Layer>();
            for (int j = DensityField.SY - 1; j >= 0; j--)
            {
                int n = DensityField.Index(i, j, k);
                BlockType type = world.Field.Density[n] >= DensityScale.Iso ? (BlockType)world.Field.Material[n] : BlockType.Air;
                if (foldOre && (OreDistribution.IsOre(type) || VeinDistribution.IsVein(type)))
                    type = WorldSettings.BlockAtDepth(TerrainGenerator.DepthOfLayer(j));
                if (result.Count > 0 && result[result.Count - 1].Type == type)
                {
                    var last = result[result.Count - 1];
                    last.LastSample = j;
                    result[result.Count - 1] = last;
                }
                else result.Add(new Layer { Type = type, FirstSample = j, LastSample = j });
            }
            return result;
        }

        /// <summary>깊이(m) 층 하나의 재질별 고체 표본 수 합계 (광석 포함).</summary>
        public static int CountMaterialInDepth(VoxelWorld world, int depth, BlockType material)
        {
            int count = 0;
            var f = world.Field;
            for (int s = 0; s < WorldSettings.SamplesPerMeter; s++)
            {
                int j = (WorldSettings.Depth - 1 - depth) * WorldSettings.SamplesPerMeter + s;
                int start = j * DensityField.SX * DensityField.SZ;
                for (int n = 0; n < DensityField.SX * DensityField.SZ; n++)
                    if (f.Material[start + n] == (byte)material && f.Density[start + n] >= DensityScale.Iso) count++;
            }
            return count;
        }

        /// <summary>깊이(m) 층에서 광석을 품을 수 있었던(호스트 지층 또는 이미 광석·광맥인) 고체 표본 수.</summary>
        public static int CountHostSamplesInDepth(VoxelWorld world, int depth)
        {
            int count = 0;
            var f = world.Field;
            BlockType stratum = WorldSettings.BlockAtDepth(depth);
            if (!OreDistribution.CanHostOre(stratum)) return 0;
            for (int s = 0; s < WorldSettings.SamplesPerMeter; s++)
            {
                int j = (WorldSettings.Depth - 1 - depth) * WorldSettings.SamplesPerMeter + s;
                int start = j * DensityField.SX * DensityField.SZ;
                for (int n = 0; n < DensityField.SX * DensityField.SZ; n++)
                    if (f.Density[start + n] >= DensityScale.Iso && !VeinDistribution.IsVein((BlockType)f.Material[start + n])) count++;
            }
            return count;
        }

        /// <summary>
        /// 같은 광석 재질 표본의 6방향 연결 덩어리 크기(표본 수) 목록. 광석 덩어리 크기 분포 측정용.
        /// 서로 다른 종류가 맞닿은 건 별개 덩어리로 센다.
        /// </summary>
        public static List<(BlockType type, int samples)> OreLumps(VoxelWorld world)
        {
            var f = world.Field;
            var visited = new bool[f.Density.Length];
            var result = new List<(BlockType, int)>();
            var stack = new Stack<int>();

            for (int n0 = 0; n0 < f.Density.Length; n0++)
            {
                if (visited[n0]) continue;
                var type = (BlockType)f.Material[n0];
                if (!OreDistribution.IsOre(type) || f.Density[n0] < DensityScale.Iso) continue;

                int size = 0;
                stack.Push(n0);
                visited[n0] = true;
                while (stack.Count > 0)
                {
                    int n = stack.Pop();
                    size++;
                    int j = n / (DensityField.SX * DensityField.SZ);
                    int k = n / DensityField.SX % DensityField.SZ;
                    int i = n % DensityField.SX;
                    Visit(f, visited, stack, type, i - 1, j, k);
                    Visit(f, visited, stack, type, i + 1, j, k);
                    Visit(f, visited, stack, type, i, j - 1, k);
                    Visit(f, visited, stack, type, i, j + 1, k);
                    Visit(f, visited, stack, type, i, j, k - 1);
                    Visit(f, visited, stack, type, i, j, k + 1);
                }
                result.Add((type, size));
            }
            return result;
        }

        static void Visit(DensityField f, bool[] visited, Stack<int> stack, BlockType type, int i, int j, int k)
        {
            if (!DensityField.InRange(i, j, k)) return;
            int n = DensityField.Index(i, j, k);
            if (visited[n] || f.Material[n] != (byte)type || f.Density[n] < DensityScale.Iso) return;
            visited[n] = true;
            stack.Push(n);
        }

        /// <summary>
        /// 모든 청크 메쉬를 월드 좌표 삼각형으로 모은다 (정점 위치 → 용접 인덱스). 메쉬 검증(물이 새는가·감김)용.
        /// </summary>
        public sealed class WeldedSurface
        {
            public readonly List<Vector3> Positions = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<int> Indices = new List<int>();
            readonly Dictionary<(int, int, int), int> lookup = new Dictionary<(int, int, int), int>();

            /// <summary>
            /// 같은 위치(1mm)의 정점은 하나로 합친다. 합쳐진 정점의 법선은 합쳐진 법선들의 **합**이다(길이는 의미 없고 방향만 쓴다) —
            /// 플랫 음영 메쉬는 한 위치에 면마다 다른 법선의 정점이 겹쳐 있어, 처음 본 하나만 고르면 감김 검사가 면 법선과 엇갈려 틀리게 나온다.
            /// 부드러운 메쉬는 같은 위치의 정점 법선이 비트까지 같아 합쳐도 방향이 그대로다.
            /// </summary>
            public int Add(Vector3 p, Vector3 n)
            {
                var key = (Mathf.RoundToInt(p.x * 1000f), Mathf.RoundToInt(p.y * 1000f), Mathf.RoundToInt(p.z * 1000f));
                if (lookup.TryGetValue(key, out int index))
                {
                    Normals[index] += n;
                    return index;
                }
                index = Positions.Count;
                lookup.Add(key, index);
                Positions.Add(p);
                Normals.Add(n);
                return index;
            }
        }

        public static WeldedSurface CollectSurface(VoxelWorld world)
        {
            var surface = new WeldedSurface();
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            foreach (var chunk in world.Chunks)
            {
                if (chunk == null || !chunk.HasSurface || chunk.GameObject == null) continue;
                var mesh = chunk.GameObject.GetComponent<MeshFilter>().sharedMesh;
                mesh.GetVertices(verts);
                mesh.GetNormals(normals);
                mesh.GetTriangles(tris, 0);

                var map = new int[verts.Count];
                for (int v = 0; v < verts.Count; v++)
                    map[v] = surface.Add(verts[v] + chunk.Origin, normals[v]);
                for (int t = 0; t < tris.Count; t++) surface.Indices.Add(map[tris[t]]);
            }
            return surface;
        }

        /// <summary>
        /// 용접한 표면에서 삼각형 하나만 쓰는 모서리(열린 모서리)를 센다. 맵 경계 근처(바깥 solid 규칙으로 닫히지 않는 가장자리)는
        /// margin 안쪽만 센다. 청크 이음매 틈·Dirty 전파 누락이 있으면 이 수가 0 이 아니다.
        /// </summary>
        public static int CountOpenEdges(WeldedSurface surface, float margin, out string firstOpen)
        {
            var edges = new Dictionary<(int, int), int>();
            for (int t = 0; t < surface.Indices.Count; t += 3)
            {
                Count(edges, surface.Indices[t], surface.Indices[t + 1]);
                Count(edges, surface.Indices[t + 1], surface.Indices[t + 2]);
                Count(edges, surface.Indices[t + 2], surface.Indices[t]);
            }

            int open = 0;
            firstOpen = "";
            foreach (var kv in edges)
            {
                if (kv.Value != 1) continue;
                Vector3 a = surface.Positions[kv.Key.Item1], b = surface.Positions[kv.Key.Item2];
                if (NearBoundary(a, margin) || NearBoundary(b, margin)) continue;
                if (open == 0) firstOpen = $"{a} -> {b}";
                open++;
            }
            return open;
        }

        static void Count(Dictionary<(int, int), int> edges, int a, int b)
        {
            var key = a < b ? (a, b) : (b, a);
            edges.TryGetValue(key, out int c);
            edges[key] = c + 1;
        }

        static bool NearBoundary(Vector3 p, float margin) =>
            p.x < margin || p.x > WorldSettings.SizeX - margin ||
            p.z < margin || p.z > WorldSettings.SizeZ - margin ||
            p.y < WorldSettings.MinY + margin;
    }
}
