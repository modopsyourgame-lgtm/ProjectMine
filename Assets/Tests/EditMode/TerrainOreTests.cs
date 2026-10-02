using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-1 광석 덩어리(<see cref="TerrainGenerator"/>)와 광맥 재질 영역 검증.
    ///  - 깊이별 광석 **부피 비율** 이 옛 칸당 확률(OreDistribution.ChanceAt)과 같다 → 같은 부피를 깎으면 같은 기대 개수(경제 보존).
    ///  - 광석은 호스트 지층에만, 등장 깊이 이후에만 있다. 암반층에는 광석·광맥이 없다.
    ///  - 덩어리 크기 분포 (소/중/대).
    ///  - 광맥 3x3x3 자리는 광맥 재질로 칠해져 있고 깎이지 않는다.
    /// 옛 OreDistributionTests 의 "칸마다 해시 5시그마" 검증은 칸 단위 생성이 없어져 대체됐다 (확률 곡선 자체의 순수 함수 테스트는 거기 남아 있다).
    /// </summary>
    public class TerrainOreTests
    {
        GameObject host;
        VoxelWorld world;

        [OneTimeSetUp]
        public void CreateWorld() => world = TerrainTestHelpers.NewWorld(out host);

        [OneTimeTearDown]
        public void DestroyWorld()
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        [Test]
        public void 깊이별_광석_부피_비율이_옛_확률_곡선과_같다()
        {
            var sb = new StringBuilder("[검증] 광석 부피 비율 (호스트 고체 표본 대비) — 깊이 구간별 실측 / 의도(옛 칸당 확률 평균)\n");
            sb.AppendLine("        광종        깊이 구간     호스트 표본    광석 표본   실측 %   의도 %   오차(상대)");

            int[] cuts = { 3, 8, 12, 20, 27, 33, 40, 50, 62 };
            foreach (var band in OreDistribution.Bands)
            {
                for (int c = 0; c < cuts.Length - 1; c++)
                {
                    int d0 = Mathf.Max(cuts[c], band.MinDepth), d1 = cuts[c + 1] - 1;
                    if (d0 > d1) continue;

                    long host = 0, ore = 0;
                    double expected = 0;
                    for (int d = d0; d <= d1; d++)
                    {
                        int h = TerrainDiagnostics.CountHostSamplesInDepth(world, d);
                        host += h;
                        ore += TerrainDiagnostics.CountMaterialInDepth(world, d, band.Ore);
                        expected += OreDistribution.ChanceAt(band, d) * h;
                    }
                    if (host == 0) continue;

                    double actualPct = ore * 100.0 / host, expectedPct = expected * 100.0 / host;
                    double rel = expected > 0 ? ore / expected - 1 : 0;
                    sb.AppendLine($"        {band.Ore,-11} {d0,3}~{d1,-3}     {host,10:N0}   {ore,9:N0}   {actualPct,6:0.00}   {expectedPct,6:0.00}   {rel * 100,+6:0.0;-0.0}%");

                    Assert.AreEqual(expected, ore, expected * 0.06 + 40, $"{band.Ore} 깊이 {d0}~{d1}: 광석 부피 비율이 의도와 다르다");
                }
            }
            Debug.Log(sb.ToString());
        }

        [Test]
        public void 광석은_등장_깊이_이후_호스트_지층에만_있다()
        {
            var f = world.Field;
            var firstDepth = new Dictionary<BlockType, int>();
            int inBedrock = 0;
            for (int j = 0; j < DensityField.SY; j++)
            {
                int depth = TerrainGenerator.DepthOfLayer(j);
                BlockType stratum = WorldSettings.BlockAtDepth(depth);
                int start = j * DensityField.SX * DensityField.SZ;
                for (int n = 0; n < DensityField.SX * DensityField.SZ; n++)
                {
                    var m = (BlockType)f.Material[start + n];
                    bool special = OreDistribution.IsOre(m) || VeinDistribution.IsVein(m);
                    if (!special) continue;
                    if (!OreDistribution.CanHostOre(stratum)) inBedrock++;
                    if (OreDistribution.IsOre(m) && (!firstDepth.TryGetValue(m, out int d) || depth < d)) firstDepth[m] = depth;
                }
            }

            var sb = new StringBuilder("[검증] 광석 최초 등장 깊이: ");
            foreach (var band in OreDistribution.Bands)
            {
                Assert.IsTrue(firstDepth.TryGetValue(band.Ore, out int first), $"{band.Ore} 가 하나도 없다");
                sb.Append($"{band.Ore} {first} (규칙 {band.MinDepth})  ");
                Assert.GreaterOrEqual(first, band.MinDepth, $"{band.Ore} 가 등장 깊이보다 얕은 곳에 있다");
                Assert.LessOrEqual(first, band.MinDepth + 2, $"{band.Ore} 가 등장 깊이 근처에서 시작하지 않는다");
            }
            Debug.Log(sb.ToString() + $"/ 암반층 안의 광석·광맥 표본 {inBedrock}개");
            Assert.AreEqual(0, inBedrock, "암반층(A/B/C/바닥)에 광석이나 광맥이 있다");
        }

        [Test]
        public void 광석_덩어리_크기_분포를_측정한다()
        {
            var lumps = TerrainDiagnostics.OreLumps(world);
            var volumes = lumps.Select(l => l.samples * WorldSettings.SampleVolume).OrderBy(v => v).ToArray();
            double total = volumes.Sum();

            // 크기 등급(부피 m³): ~0.5 / 0.5~2 / 2~6 / 6~18 / 18+
            double[] edges = { 0.5, 2, 6, 18, double.MaxValue };
            string[] names = { "≤0.5m³ (표본 1~4개)", "0.5~2m³", "2~6m³", "6~18m³", "18m³ 이상" };
            var sb = new StringBuilder($"[검증] 광석 덩어리 {volumes.Length:N0}개 (같은 종류 6방향 연결 성분), 광석 총 부피 {total:N0}m³\n");
            sb.AppendLine("        등급                 개수      개수 %    부피 합(m³)   부피 %");
            double lo = 0;
            for (int e = 0; e < edges.Length; e++)
            {
                var inBin = volumes.Where(v => v > lo && v <= edges[e]).ToArray();
                sb.AppendLine($"        {names[e],-18} {inBin.Length,7:N0}   {inBin.Length * 100.0 / volumes.Length,6:0.0}   {inBin.Sum(),12:N0}   {inBin.Sum() * 100.0 / total,6:0.0}");
                lo = edges[e];
            }
            double median = volumes[volumes.Length / 2];
            sb.AppendLine($"        중앙값 {median:0.00}m³ / 평균 {total / volumes.Length:0.00}m³ / 최대 {volumes[volumes.Length - 1]:0.0}m³");

            // 종류별 요약
            foreach (var band in OreDistribution.Bands)
            {
                var v = lumps.Where(l => l.type == band.Ore).Select(l => l.samples * WorldSettings.SampleVolume).ToArray();
                if (v.Length == 0) continue;
                sb.AppendLine($"        {band.Ore,-11} 덩어리 {v.Length,6:N0}개, 평균 {v.Average():0.00}m³, 최대 {v.Max():0.0}m³");
            }
            Debug.Log(sb.ToString());

            // "크기가 다양하다": 작은 것이 많고 큰 것도 실제로 있어야 한다. (같은 종류가 맞닿으면 한 덩어리로 세므로 큰 쪽이 부풀 수 있다)
            Assert.Greater(volumes.Count(v => v <= 2.0), volumes.Length * 0.25, "작은 덩어리(2m³ 이하)가 너무 적다");
            Assert.Greater(volumes.Count(v => v >= 6.0), 20, "큰 덩어리(6m³ 이상)가 거의 없다 — 큰 덩어리를 찾는 재미가 없다");
            Assert.Greater(volumes[volumes.Length - 1], 10.0, "가장 큰 덩어리가 너무 작다");
        }

        [Test]
        public void 같은_시드는_같은_지형_다른_시드는_다른_지형이다()
        {
            var again = TerrainTestHelpers.NewWorld(out var h2);
            var other = TerrainTestHelpers.NewWorld(out var h3, seed: 777);
            try
            {
                Assert.AreEqual(world.PristineFingerprint, again.PristineFingerprint, "같은 시드인데 지형 지문이 다르다");
                Assert.IsTrue(TerrainTestHelpers.SameDensity(world, again, out string first), first);
                CollectionAssert.AreEqual(world.Field.Material, again.Field.Material, "같은 시드인데 재질이 다르다");
                Assert.AreNotEqual(world.PristineFingerprint, other.PristineFingerprint, "다른 시드인데 지문이 같다");
            }
            finally { Object.DestroyImmediate(h2); Object.DestroyImmediate(h3); }
        }

        [Test]
        public void 광맥_자리는_광맥_재질로_칠해져_있고_호스트_지층_안에만_있다()
        {
            // 옛 VeinDistribution 해시가 정한 3x3x3 자리마다 중심 표본이 그 광맥 재질이어야 한다.
            int expectedVeins = 0, wrong = 0;
            int cyMin = Mathf.FloorToInt(WorldSettings.MinY / (float)VeinDistribution.CellY);
            int cyMax = Mathf.FloorToInt((WorldSettings.MaxYExclusive - 1) / (float)VeinDistribution.CellY);
            for (int cy = cyMin; cy <= cyMax; cy++)
            for (int cz = 0; cz < 11; cz++)
            for (int cx = 0; cx < 11; cx++)
            {
                if (!VeinDistribution.TryGetVein(new Vector3Int(cx, cy, cz), world.seed, out var origin, out var type)) continue;
                expectedVeins++;
                var c = new Vector3(origin.x + 1.5f, origin.y + 1.5f, origin.z + 1.5f);
                var m = world.Field.MaterialNear(c);
                if (m != type) wrong++;
                Assert.AreEqual(type, world.GetBlock(origin.x + 1, origin.y + 1, origin.z + 1), $"광맥 {origin} 의 가운데 칸(레거시 칸 읽기)");
            }
            Debug.Log($"[검증] 해시가 정한 광맥 {expectedVeins}개 — 중심 표본 재질이 광맥이 아닌 것 {wrong}개 (옛 실측: 436개)");
            Assert.Greater(expectedVeins, 300);
            Assert.AreEqual(0, wrong);

            // 광맥은 깎이지 않는 덩어리다: 모든 광맥 재질 표본이 Unbreakable
            Assert.AreEqual(BlockDatabase.Unbreakable, BlockDatabase.RequiredTier(BlockType.CopperVein));
        }

        [Test]
        public void 손_채굴_광석_부피_비율이_추출기_상한_여유_안에_있다()
        {
            // SPEC 11장: 대형 추출기는 손 채굴보다 느려야 한다 — 깊이 20 철 광맥 0.92배, 깊이 37 금 광맥 0.80배가 상한이다.
            // 손 채굴 기대 개수(= 광석 부피 비율 x 배율/경도)가 옛 값보다 8% / 20% 넘게 줄면 추출기가 손을 앞지른다.
            // 그래서 이 두 밴드는 일반 허용오차(±6%)보다 좁게 "옛 확률 대비 비율" 을 따로 본다 (오차 +/-가 아니라 하한).
            foreach (var (ore, depthFrom, depthTo, minRatio) in new[]
            {
                (BlockType.IronOre, 17, 23, 0.97),    // 깊이 20 둘레 — 상한 여유 8%
                (BlockType.GoldOre, 34, 39, 0.92),    // 깊이 37 둘레 — 상한 여유 20%
            })
            {
                var band = System.Array.Find(OreDistribution.Bands, b => b.Ore == ore);
                double oreSum = 0, expected = 0;
                for (int d = depthFrom; d <= depthTo; d++)
                {
                    int host = TerrainDiagnostics.CountHostSamplesInDepth(world, d);
                    oreSum += TerrainDiagnostics.CountMaterialInDepth(world, d, ore);
                    expected += OreDistribution.ChanceAt(band, d) * host;
                }
                double ratio = oreSum / expected;
                Debug.Log($"[검증] {ore} 깊이 {depthFrom}~{depthTo}: 광석 부피 {oreSum:N0}표본 / 옛 확률 기대 {expected:N0}표본 = {ratio:0.000} (하한 {minRatio})");
                Assert.GreaterOrEqual(ratio, minRatio, $"{ore}: 손 채굴 기대 개수가 추출기 상한 여유 밖으로 줄었다");
            }
        }

        [Test]
        public void 광석_개수_환산이_옛_확률과_같은_기대값을_낸다()
        {
            // 경제 보존: 광석 1개 = 광석 재질 1m³. 깊이 d 의 호스트 1m³ 를 깎으면 기대 개수 = Σ ChanceAt(band, d).
            // 깊이 5(구리 5.7%)·깊이 20(구리 12.4%+철 ...)·깊이 37 에서 실측 광석 부피 비율의 합 = 옛 칸당 확률의 합이어야 한다.
            foreach (int depth in new[] { 5, 20, 37 })
            {
                int host = TerrainDiagnostics.CountHostSamplesInDepth(world, depth);
                double expected = 0, actual = 0;
                foreach (var band in OreDistribution.Bands)
                {
                    expected += OreDistribution.ChanceAt(band, depth);
                    actual += TerrainDiagnostics.CountMaterialInDepth(world, depth, band.Ore) / (double)host;
                }
                Debug.Log($"[검증] 깊이 {depth}: 호스트 1m³ 당 기대 광석 {expected:0.0000}개 (옛 칸당 확률 합) / 새 지형 실측 {actual:0.0000}개");
                Assert.AreEqual(expected, actual, expected * 0.2 + 0.01, $"깊이 {depth} 의 광석 부피 비율 합이 다르다");
            }
        }
    }
}
