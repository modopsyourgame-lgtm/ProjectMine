using System.Diagnostics;
using System.Text;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// SPEC 3장 자원 분포 검증.
    /// 확률표를 다시 읽는 게 아니라 실제 생성된 지형을 전부 세어 의도한 확률과 맞는지 본다.
    /// </summary>
    public class OreDistributionTests
    {
        GameObject host;
        VoxelWorld world;

        [OneTimeSetUp]
        public void CreateWorld()
        {
            host = new GameObject("OreWorld");
            world = host.AddComponent<VoxelWorld>();
            world.logStatsOnGenerate = false;

            var sw = Stopwatch.StartNew();
            world.Generate();
            sw.Stop();
            Debug.Log($"[성능] 광석 포함 월드 생성 = {sw.Elapsed.TotalMilliseconds:0.0} ms");
        }

        [OneTimeTearDown]
        public void DestroyWorld()
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        [Test]
        public void 깊이별_광석_등장_비율을_출력한다()
        {
            Debug.Log(WorldDiagnostics.DescribeOreDistribution(world));
            Assert.Pass();
        }

        [Test]
        public void 실측_비율이_의도한_확률과_맞는다()
        {
            var rows = WorldDiagnostics.CountOreByDepth(world);
            var sb = new StringBuilder("[검증] 깊이별 실측 비율과 의도 확률의 차이" + System.Environment.NewLine);
            int checkedDepths = 0;

            foreach (var row in rows)
            {
                if (row.HostBlocks == 0) continue;
                checkedDepths++;

                foreach (var band in OreDistribution.Bands)
                {
                    float expected = OreDistribution.ChanceAt(band, row.Depth);
                    // 2e-1 이전엔 밴드가 3개(구리/철/금)라 "구리도 철도 아니면 금" 이 통했다. 밴드가 5개가
                    // 되면서 그 가정이 다이아몬드·에메랄드를 전부 금으로 잘못 세는 버그였다 — row.For(band.Ore)
                    // 로 광종별 실측치를 직접 찾게 고쳤다.
                    int actual = row.For(band.Ore);
                    float actualRate = actual / (float)row.HostBlocks;

                    // 4,096칸 표본이라 이항분포 표준편차는 sqrt(p(1-p)/n).
                    // p=0.035 에서 약 0.29%p 다. 5 시그마 + 절대 하한 0.3%p 로 잡는다.
                    float sigma = Mathf.Sqrt(Mathf.Max(expected, 1e-6f) * (1f - expected) / row.HostBlocks);
                    float tolerance = Mathf.Max(5f * sigma, 0.003f);

                    Assert.AreEqual(expected, actualRate, tolerance,
                        $"깊이 {row.Depth} 의 {band.Ore}: 의도 {expected * 100f:0.000}% / 실측 {actualRate * 100f:0.000}%");
                }
            }

            sb.AppendLine($"        광석을 품을 수 있는 깊이 {checkedDepths}개 전부에서 의도 확률과 일치 (5시그마 이내)");
            Debug.Log(sb.ToString());
            Assert.Greater(checkedDepths, 30, "검사한 깊이가 너무 적다");
        }

        [Test]
        public void 등장_깊이가_SPEC_표와_같다()
        {
            var rows = WorldDiagnostics.CountOreByDepth(world);
            var sb = new StringBuilder("[검증] 광석별 최초 등장 깊이 (SPEC 3·17장 표)" + System.Environment.NewLine);

            int firstCopper = -1, firstIron = -1, firstGold = -1, firstDiamond = -1, firstEmerald = -1;
            foreach (var row in rows)
            {
                if (firstCopper < 0 && row.Copper > 0) firstCopper = row.Depth;
                if (firstIron < 0 && row.Iron > 0) firstIron = row.Depth;
                if (firstGold < 0 && row.Gold > 0) firstGold = row.Depth;
                if (firstDiamond < 0 && row.Diamond > 0) firstDiamond = row.Depth;
                if (firstEmerald < 0 && row.Emerald > 0) firstEmerald = row.Depth;
            }

            sb.AppendLine($"        구리     최초 깊이 {firstCopper} (SPEC 3)");
            sb.AppendLine($"        철       최초 깊이 {firstIron} (SPEC 12)");
            sb.AppendLine($"        금       최초 깊이 {firstGold} (SPEC 27)");
            sb.AppendLine($"        다이아   최초 깊이 {firstDiamond} (SPEC 17, 40 아래)");
            sb.AppendLine($"        에메랄드 최초 깊이 {firstEmerald} (SPEC 17, 40 아래)");
            Debug.Log(sb.ToString());

            Assert.AreEqual(3, firstCopper, "구리는 깊이 3부터여야 한다");
            Assert.AreEqual(12, firstIron, "철은 깊이 12부터여야 한다");
            Assert.AreEqual(27, firstGold, "금은 깊이 27부터여야 한다");
            Assert.AreEqual(40, firstDiamond, "다이아몬드는 깊이 40부터여야 한다");
            Assert.AreEqual(40, firstEmerald, "에메랄드는 깊이 40부터여야 한다");

            // 등장 깊이 미만에는 하나도 없어야 한다
            foreach (var row in rows)
            {
                if (row.Depth < 3) Assert.AreEqual(0, row.Copper, $"깊이 {row.Depth} 에 구리가 있다");
                if (row.Depth < 12) Assert.AreEqual(0, row.Iron, $"깊이 {row.Depth} 에 철이 있다");
                if (row.Depth < 27) Assert.AreEqual(0, row.Gold, $"깊이 {row.Depth} 에 금이 있다");
                if (row.Depth < 40) Assert.AreEqual(0, row.Diamond, $"깊이 {row.Depth} 에 다이아몬드가 있다");
                if (row.Depth < 40) Assert.AreEqual(0, row.Emerald, $"깊이 {row.Depth} 에 에메랄드가 있다");
            }
        }

        [Test]
        public void 깊을수록_등장_확률이_높아진다()
        {
            var rows = WorldDiagnostics.CountOreByDepth(world);
            var sb = new StringBuilder("[검증] 얕은 구간 vs 깊은 구간 광석 밀도" + System.Environment.NewLine);

            // 표본 흔들림을 줄이려고 구간 단위로 묶어서 비교한다.
            (int cu, int host) shallow = (0, 0), deep = (0, 0);
            foreach (var row in rows)
            {
                if (row.HostBlocks == 0) continue;
                if (row.Depth <= 9) { shallow.cu += row.Copper; shallow.host += row.HostBlocks; }
                else if (row.Depth >= 27) { deep.cu += row.Copper; deep.host += row.HostBlocks; }
            }

            float shallowRate = shallow.cu / (float)shallow.host;
            float deepRate = deep.cu / (float)deep.host;
            sb.AppendLine($"        구리 깊이 3~9  : {shallowRate * 100f:0.000}%");
            sb.AppendLine($"        구리 깊이 27~37: {deepRate * 100f:0.000}%");
            Debug.Log(sb.ToString());

            Assert.Greater(deepRate, shallowRate, "SPEC: 깊을수록 등장 확률이 증가해야 한다");
        }

        [Test]
        public void 암반층에는_광석이_없다()
        {
            var rows = WorldDiagnostics.CountOreByDepth(world);
            foreach (var row in rows)
            {
                var stratum = WorldSettings.BlockAtDepth(row.Depth);
                if (OreDistribution.CanHostOre(stratum)) continue;

                int total = row.Copper + row.Iron + row.Gold + row.Diamond + row.Emerald;
                Assert.AreEqual(0, total, $"깊이 {row.Depth}({stratum}) 에 광석 {total}개가 있다");
            }
            Debug.Log("[검증] 암반층 A/B/바닥에 광석 0개 확인 (통과 관문이 광석으로 뚫리면 안 된다)");
        }

        [Test]
        public void 같은_시드는_항상_같은_지형을_만든다()
        {
            var otherHost = new GameObject("SeedWorld");
            try
            {
                var other = otherHost.AddComponent<VoxelWorld>();
                other.logStatsOnGenerate = false;
                other.seed = world.seed;
                other.Generate();

                int compared = 0;
                for (int depth = 0; depth < WorldSettings.Depth; depth += 3)
                for (int z = 0; z < WorldSettings.SizeZ; z += 7)
                for (int x = 0; x < WorldSettings.SizeX; x += 7)
                {
                    int y = WorldSettings.YOfDepth(depth);
                    Assert.AreEqual(world.GetBlock(x, y, z), other.GetBlock(x, y, z),
                        $"같은 시드인데 ({x},{y},{z}) 가 다르다");
                    compared++;
                }
                Debug.Log($"[검증] 같은 시드({world.seed}) 로 두 번 생성해 {compared:N0}칸 비교 — 전부 일치");
            }
            finally
            {
                Object.DestroyImmediate(otherHost);
            }
        }

        [Test]
        public void 광석_한_블록은_아이템_정확히_1개를_떨어뜨린다()
        {
            // SPEC 3장: 구리/철/금 모두 블록 하나당 아이템 1개.
            Debug.Log($"[검증] 광석 블록당 드랍 개수 = {OreDistribution.DropPerOreBlock}개 (구리/철/금 동일)");
            Assert.AreEqual(1, OreDistribution.DropPerOreBlock);
        }

    }
}
