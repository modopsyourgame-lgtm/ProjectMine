using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-1 성능 측정 — 60fps(프레임 16.67ms) 목표에 대한 CPU 쪽 비용. 배치모드(-nographics)라 GPU 는 빠진다.
    ///   · 월드 생성 시간 (지형 데이터 / 첫 메쉬·콜라이더)
    ///   · 곡괭이 연속 깎기 / 드릴 연속 깎기 — 틱(20Hz)마다 깎기 + 영향받은 청크 재메쉬·콜라이더
    ///   · 청크 모서리(8개 청크가 만나는 점)에서 깎기 — 한 틱에 재생성되는 청크가 가장 많은 경우
    /// 같은 코드도 세션마다 최대 3배 흔들리는 잡음이 있어 평균·p95·최악을 함께 남기고, 단언은 프레임 예산(16.67ms)에 대한 여유만 본다.
    /// </summary>
    public class TerrainPerformanceTests
    {
        const float FrameBudgetMs = 16.67f;

        GameObject host;
        VoxelWorld world;

        [SetUp]
        public void Setup() => world = TerrainTestHelpers.NewWorld(out host);

        [TearDown]
        public void TearDown()
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        [Test]
        public void 월드_생성_시간을_잰다()
        {
            var sb = new StringBuilder("[검증] 월드 생성 시간 (5회) — 지형 데이터 생성 / 첫 메쉬+콜라이더 빌드 / 합계 ms, 표면 청크 수\n");
            var totals = new List<double>();
            for (int i = 0; i < 5; i++)
            {
                var w = TerrainTestHelpers.NewWorld(out var h, seed: 100 + i);
                try
                {
                    totals.Add(w.LastGenerateDataMs + w.LastGenerateMeshMs);
                    sb.AppendLine($"        #{i + 1}  데이터 {w.LastGenerateDataMs,7:0.0}   메쉬+콜라이더 {w.LastGenerateMeshMs,7:0.0}   합계 {w.LastGenerateDataMs + w.LastGenerateMeshMs,7:0.0}   표면 청크 {w.SurfaceChunkCount}");
                }
                finally { Object.DestroyImmediate(h); }
            }
            sb.AppendLine($"        평균 합계 {totals.Average():0.0}ms / 최악 {totals.Max():0.0}ms");
            Debug.Log(sb.ToString());
            Assert.Less(totals.Min(), 1500.0, "월드 생성이 너무 오래 걸린다 — 테스트 400여 개가 매번 생성한다");
        }

        [Test]
        public void 처음_메쉬_청크_1개의_비용_분해를_출력한다()
        {
            var mesher = new SurfaceNetsMesher();
            var mesh = new Mesh();
            var go = new GameObject("Probe", typeof(MeshCollider));
            var col = go.GetComponent<MeshCollider>();
            col.cookingOptions = MeshColliderCookingOptions.UseFastMidphase;
            try
            {
                // 지표면 한 겹 청크와 트렌치 청크 (표면이 가장 많은 편)
                var coords = new[] { new Vector3Int(3, 7, 3), new Vector3Int(0, 7, 3), new Vector3Int(1, 6, 3) };
                var sb = new StringBuilder("[검증] 청크 1개 비용 분해 (20회 평균, ms): 메쉬 생성 / 업로드 / 콜라이더 쿠킹, 삼각형·정점 수\n");
                foreach (var c in coords)
                {
                    double meshMs = 0, uploadMs = 0, colMs = 0;
                    const int n = 20;
                    for (int i = 0; i < n; i++)
                    {
                        var t0 = Stopwatch.GetTimestamp();
                        bool surface = mesher.Build(world.Field, c.x, c.y, c.z);
                        var t1 = Stopwatch.GetTimestamp();
                        mesher.Upload(mesh);
                        var t2 = Stopwatch.GetTimestamp();
                        col.sharedMesh = null;
                        if (surface) col.sharedMesh = mesh;
                        var t3 = Stopwatch.GetTimestamp();
                        meshMs += (t1 - t0) * 1000.0 / Stopwatch.Frequency;
                        uploadMs += (t2 - t1) * 1000.0 / Stopwatch.Frequency;
                        colMs += (t3 - t2) * 1000.0 / Stopwatch.Frequency;
                    }
                    sb.AppendLine($"        청크 {c}: 메쉬 {meshMs / n:0.000} / 업로드 {uploadMs / n:0.000} / 콜라이더 {colMs / n:0.000}   (삼각형 {mesher.TriangleCount:N0}, 정점 {mesher.VertexCount:N0})");
                }
                Debug.Log(sb.ToString());
            }
            finally { Object.DestroyImmediate(go); Object.DestroyImmediate(mesh); }
            Assert.Pass();
        }

        [TestCase(PickaxeTier.Wood, 0.8f, 0.15f, "곡괭이 연속 깎기")]
        [TestCase(PickaxeTier.Drill, 1.6f, 0.30f, "드릴 연속 깎기")]
        public void 연속_깎기_틱_비용(PickaxeTier tier, float radius, float stepPerTick, string label)
        {
            // 약한 돌 층(깊이 5, y≈-5.5)에서 한 방향으로 파고 나가며 20Hz 틱마다 깎고 Flush 한다.
            var carver = new TerrainCarver();
            var result = new CarveResult();
            double speed = tier.SpeedMultiplier() * (tier == PickaxeTier.Drill ? 2f : 1f);

            Vector3 p = new Vector3(4f, -5.5f, 40.3f);
            var costs = new List<double>();
            var carveMs = new List<double>();
            var rebuilt = new List<int>();
            const int ticks = 200;
            for (int t = 0; t < ticks; t++)
            {
                var t0 = Stopwatch.GetTimestamp();
                carver.Carve(world, p, radius, (float)(speed * 0.05), tier, null, null, result);
                var t1 = Stopwatch.GetTimestamp();
                int n = world.FlushDirtyChunks();
                var t2 = Stopwatch.GetTimestamp();
                carveMs.Add((t1 - t0) * 1000.0 / Stopwatch.Frequency);
                costs.Add((t2 - t0) * 1000.0 / Stopwatch.Frequency);
                rebuilt.Add(n);
                p.x += stepPerTick;   // 사람이 파면서 앞으로 나아가는 속도 (곡괭이 3m/s, 드릴 6m/s 정도)
                if (p.x > 60f) p.x = 4f;
            }

            Report(label, costs, carveMs, rebuilt, ticks);
            Assert.Less(Percentile(costs, 0.95), FrameBudgetMs, $"{label}: 95% 틱이 프레임 예산을 넘는다");
        }

        [Test]
        public void 청크_모서리에서_깎기_틱_비용()
        {
            // (16,-16,16) 는 청크 8개가 만나는 점이다. 거기서 드릴로 계속 깎으면 한 틱에 가장 많은 청크가 다시 만들어진다.
            var carver = new TerrainCarver();
            var result = new CarveResult();
            var costs = new List<double>();
            var carveMs = new List<double>();
            var rebuilt = new List<int>();
            const int ticks = 120;
            Vector3 c = new Vector3(16f, -16f, 16f);
            for (int t = 0; t < ticks; t++)
            {
                var t0 = Stopwatch.GetTimestamp();
                carver.Carve(world, c, 1.6f, 16f * 0.05f, PickaxeTier.Drill, null, null, result);
                var t1 = Stopwatch.GetTimestamp();
                int n = world.FlushDirtyChunks();
                var t2 = Stopwatch.GetTimestamp();
                carveMs.Add((t1 - t0) * 1000.0 / Stopwatch.Frequency);
                costs.Add((t2 - t0) * 1000.0 / Stopwatch.Frequency);
                rebuilt.Add(n);
            }
            Report("청크 모서리 드릴 깎기", costs, carveMs, rebuilt, ticks);
            Assert.GreaterOrEqual(rebuilt.Max(), 8, "청크 8개가 만나는 점인데 한 틱에 8개 미만만 다시 만들어졌다");
            Assert.Less(Percentile(costs, 0.95), FrameBudgetMs);
        }

        static void Report(string label, List<double> total, List<double> carve, List<int> rebuilt, int ticks)
        {
            var sorted = total.OrderBy(x => x).ToArray();
            var sb = new StringBuilder($"[검증] {label} {ticks}틱 — 틱당 CPU ms (깎기 + 재메쉬 + 콜라이더)\n");
            sb.AppendLine($"        평균 {total.Average():0.00}   p50 {Percentile(total, 0.5):0.00}   p95 {Percentile(total, 0.95):0.00}   최악 {sorted[sorted.Length - 1]:0.00}   (프레임 예산 {FrameBudgetMs}ms)");
            sb.AppendLine($"        그중 깎기 계산만 평균 {carve.Average():0.000}ms / 최악 {carve.Max():0.000}ms");
            sb.AppendLine($"        틱당 다시 만든 청크: 평균 {rebuilt.Average():0.0} / 최대 {rebuilt.Max()}");
            sb.AppendLine($"        20Hz 로 깎으면 초당 비용 = 평균 {total.Average() * 20:0.0}ms (프레임 60개 = 1000ms 중)");
            Debug.Log(sb.ToString());
        }

        static double Percentile(List<double> values, double p)
        {
            var s = values.OrderBy(x => x).ToArray();
            return s[Mathf.Clamp(Mathf.CeilToInt((float)(p * s.Length)) - 1, 0, s.Length - 1)];
        }
    }
}
