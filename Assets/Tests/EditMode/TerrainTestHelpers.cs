using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>B-1 밀도 지형 테스트가 같이 쓰는 도우미. 월드 생성·지형 제어·측정 한 줄짜리들.</summary>
    public static class TerrainTestHelpers
    {
        public const int DefaultSeed = 20260902;

        public static VoxelWorld NewWorld(out GameObject host, int seed = DefaultSeed)
        {
            host = new GameObject("TerrainTestWorld");
            var world = host.AddComponent<VoxelWorld>();
            world.logStatsOnGenerate = false;
            world.seed = seed;
            world.Generate();
            return world;
        }

        /// <summary>
        /// 표본 중심이 상자 안인 표본의 재질을 mat 으로 바꾼다 (밀도는 그대로). 광석 덩어리 같은 무작위 요소를 치우고
        /// "균질한 재질" 에서 깎기 수치를 재려는 용도 — 측정이 지형 생성 시드에 안 흔들린다.
        /// </summary>
        public static void FillMaterial(VoxelWorld world, Vector3 min, Vector3 max, BlockType mat)
        {
            ForEachSample(min, max, (n, i, j, k) => world.Field.Material[n] = (byte)mat);
        }

        /// <summary>상자 안 표본을 꽉 채우고(밀도 1) 재질을 mat 으로 — 맵 가장자리 효과 없이 깎아 볼 고체 덩어리를 만든다.</summary>
        public static void SolidBox(VoxelWorld world, Vector3 min, Vector3 max, BlockType mat)
        {
            ForEachSample(min, max, (n, i, j, k) =>
            {
                world.Field.Density[n] = DensityScale.Full;
                world.Field.Material[n] = (byte)mat;
            });
            world.MarkAllDirty();
        }

        /// <summary>
        /// 상자 안 표본마다 action. **양끝 포함**(SampleIndexOf(min)..SampleIndexOf(max)) 규약이라 정수 max 면 표본 층이 하나 더 포함된다 —
        /// 깎기 측정엔 무해하지만 칸 정렬 무대엔 틀리다(그건 <see cref="CellStage"/>). 구현은 TestSupport 의 <see cref="SampleStage"/> 와 공유한다.
        /// </summary>
        public static void ForEachSample(Vector3 min, Vector3 max, System.Action<int, int, int, int> action) =>
            SampleStage.ForEachInclusive(min, max, action);

        /// <summary>(x,z) 위에서 아래로 밀도 장을 마칭해 첫 표면 높이. 못 맞히면 NaN.</summary>
        public static float SurfaceY(VoxelWorld world, float x, float z, float fromY = 5f)
        {
            return VoxelRaycast.Raycast(world, new Vector3(x, fromY, z), Vector3.down, 80f, out var hit) ? hit.Point.y : float.NaN;
        }

        /// <summary>밀도가 파이프라인 규약(정수 비교)대로 두 월드에서 전부 같은가. 다르면 첫 불일치 표본을 알려 준다.</summary>
        public static bool SameDensity(VoxelWorld a, VoxelWorld b, out string firstMismatch)
        {
            for (int n = 0; n < a.Field.Density.Length; n++)
            {
                if (a.Field.Density[n] == b.Field.Density[n]) continue;
                int j = n / (DensityField.SX * DensityField.SZ);
                int k = n / DensityField.SX % DensityField.SZ;
                int i = n % DensityField.SX;
                firstMismatch = $"표본 ({i},{j},{k}): {a.Field.Density[n]} != {b.Field.Density[n]}";
                return false;
            }
            firstMismatch = "";
            return true;
        }

        /// <summary>재질이 두 월드에서 전부 같은가 (밀도가 0 인 표본의 재질도 비교한다). 다르면 첫 불일치 표본을 알려 준다.</summary>
        public static bool SameMaterial(VoxelWorld a, VoxelWorld b, out string firstMismatch)
        {
            for (int n = 0; n < a.Field.Material.Length; n++)
            {
                if (a.Field.Material[n] == b.Field.Material[n]) continue;
                int j = n / (DensityField.SX * DensityField.SZ);
                int k = n / DensityField.SX % DensityField.SZ;
                int i = n % DensityField.SX;
                firstMismatch = $"표본 ({i},{j},{k}): {(BlockType)a.Field.Material[n]} != {(BlockType)b.Field.Material[n]}";
                return false;
            }
            firstMismatch = "";
            return true;
        }

        /// <summary>표본 밀도의 총합 x 표본 부피 (m³). 깎인 양 검증에 쓴다.</summary>
        public static double Mass(VoxelWorld world) => world.Field.TotalMass();

        /// <summary>표본 중심이 구 안에 있는 표본의 질량(밀도 합 x 표본 부피, m³).</summary>
        public static double MassInSphere(VoxelWorld world, Vector3 center, float radius)
        {
            double sum = 0;
            ForEachSample(center - Vector3.one * radius, center + Vector3.one * radius, (n, i, j, k) =>
            {
                float dx = WorldSettings.SampleCenter(i) - center.x;
                float dy = WorldSettings.SampleCenterY(j) - center.y;
                float dz = WorldSettings.SampleCenter(k) - center.z;
                if (dx * dx + dy * dy + dz * dz >= radius * radius) return;
                sum += world.Field.Density[n] * (double)DensityScale.Inverse * WorldSettings.SampleVolume;
            });
            return sum;
        }
    }
}
