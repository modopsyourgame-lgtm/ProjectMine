using System.Text;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 깎은 구멍의 **메쉬(= 충돌면)** 가 밀도 장의 구와 얼마나 같은가. 밀도 장은 구면이 중심에서 r 에 오게 깎지만
    /// (TerrainCarveTests), 걷는 것은 메쉬 위다 — Surface Nets 정점은 셀 안 모서리 교점들의 평균이라 볼록·오목 곡면에서 곡률 방향으로 조금 물러난다.
    /// 이동 갈래 실측에서 곡괭이 구(r=0.8)의 충돌 반지름이 0.68~0.71m 로 나와 설계("범위 표시 고리의 반지름 = 실제로 파이는 반지름")와 어긋났다.
    /// 여기서는 구멍 둘레 메쉬 정점의 중심까지 거리를 직접 잰다. 정점을 밀도 등치면으로 투영(<see cref="SurfaceNetsMesher.ProjectionSteps"/>)한 뒤
    /// 곡괭이 구 0.694 → 0.719m, 드릴 구 1.565 → 1.570m.
    /// </summary>
    public class TerrainMeshFidelityTests
    {
        GameObject host;
        VoxelWorld world;
        TerrainCarver carver;
        CarveResult result;

        static readonly Vector3 BoxMin = new Vector3(8f, -20f, 8f);
        static readonly Vector3 BoxMax = new Vector3(32f, -2f, 32f);

        [SetUp]
        public void Setup()
        {
            world = TerrainTestHelpers.NewWorld(out host);
            carver = new TerrainCarver();
            result = new CarveResult();
            TerrainTestHelpers.SolidBox(world, BoxMin, BoxMax, BlockType.WeakStone);
        }

        [TearDown]
        public void TearDown()
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        // 허용 오차: 곡괭이 구는 표본 3개 폭이라 0.5m 격자가 곡면을 못 따라가서 작게 나온다(정점 투영 전 -13%, 후 -10%). 남은 몫은 격자의 한계이고
        // 마음에 안 들면 `PlayerMiner.pickaxeRadius` 를 키워 맞춘다(사용자 조절 값). 드릴 구(표본 6개 폭)는 -2% 안쪽이다.
        [TestCase(0.8f, PickaxeTier.Wood, "곡괭이", 0.12f)]
        [TestCase(1.6f, PickaxeTier.Drill, "드릴", 0.04f)]
        public void 구멍_메쉬_정점의_중심까지_거리는_반지름에_가깝다(float radius, PickaxeTier tier, string label, float tolerance)
        {
            var centers = new[]
            {
                new Vector3(20f, -10f, 20f),            // 표본 모서리
                new Vector3(20.25f, -9.75f, 20.25f),    // 표본 중심
                new Vector3(20.25f, -10f, 20f),
                new Vector3(20.13f, -10.21f, 20.37f),
            };

            var sb = new StringBuilder($"[검증] {label} 구(r={radius}m) 구멍 메쉬 정점의 중심까지 거리 (밀도 장 구면 = {radius:0.00}m)\n");
            float worstMean = 0f;
            foreach (var center in centers)
            {
                int guard = 0;
                do { carver.Carve(world, center, radius, 5f, tier, null, null, result); } while (result.ChangedSamples > 0 && guard++ < 200);
                world.FlushDirtyChunks();

                var surface = TerrainDiagnostics.CollectSurface(world);
                double sum = 0; int n = 0; float min = float.MaxValue, max = 0f;
                foreach (var p in surface.Positions)
                {
                    float d = Vector3.Distance(p, center);
                    if (d > radius + 0.6f) continue;   // 구멍 벽 정점만 (구 둘레 ±0.6m)
                    sum += d; n++;
                    if (d < min) min = d;
                    if (d > max) max = d;
                }
                Assert.Greater(n, 20, $"중심 {center}: 구멍 벽 정점이 너무 적다");
                float mean = (float)(sum / n);
                worstMean = Mathf.Max(worstMean, Mathf.Abs(mean - radius));
                sb.AppendLine($"        중심 {center}: 정점 {n}개, 거리 평균 {mean:0.000} / 최소 {min:0.000} / 최대 {max:0.000} (평균 {(mean / radius - 1f) * 100f:+0.0;-0.0}%)");

                Assert.AreEqual(radius, mean, radius * tolerance, $"{label} 중심 {center}: 메쉬 구멍의 평균 반지름이 밀도 장 구와 {tolerance * 100f:0}% 넘게 다르다");

                TerrainTestHelpers.SolidBox(world, BoxMin, BoxMax, BlockType.WeakStone);
                world.FlushDirtyChunks();
            }
            Debug.Log(sb.ToString());
        }
    }
}
