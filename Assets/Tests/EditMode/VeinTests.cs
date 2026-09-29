using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2a 광맥. 실제로 생성된 지형을 전부 훑어서 개수·분포·조우율을 센다.
    /// 확률표를 다시 읽는 게 아니다.
    /// </summary>
    public class VeinTests
    {
        GameObject host;
        VoxelWorld world;

        [OneTimeSetUp]
        public void CreateWorld()
        {
            host = new GameObject("VeinWorld");
            world = host.AddComponent<VoxelWorld>();
            world.logStatsOnGenerate = false;

            var sw = Stopwatch.StartNew();
            world.Generate();
            sw.Stop();
            Debug.Log($"[성능] 광맥 포함 월드 생성 = {sw.Elapsed.TotalMilliseconds:0.0} ms");
        }

        [OneTimeTearDown]
        public void DestroyWorld()
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        /// <summary>월드에 실제로 놓인 광맥들의 원점 → 종류.</summary>
        Dictionary<Vector3Int, BlockType> CollectVeins()
        {
            var found = new Dictionary<Vector3Int, BlockType>();
            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
            {
                if (!VeinDistribution.IsVein(world.GetBlock(x, y, z))) continue;
                if (VeinDistribution.TryGetVeinOrigin(x, y, z, world.seed, out var origin, out var type))
                    found[origin] = type;
            }
            return found;
        }

        [Test]
        public void 광맥_개수와_깊이별_분포를_센다()
        {
            var veins = CollectVeins();

            int blocks = 0;
            var byDepthBand = new int[4];    // 0~9 / 10~19 / 20~29 / 30~39
            var byType = new Dictionary<BlockType, int>();

            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
                if (VeinDistribution.IsVein(world.GetBlock(x, y, z))) blocks++;

            foreach (var kv in veins)
            {
                int depth = WorldSettings.DepthOf(kv.Key.y);
                byDepthBand[Mathf.Clamp(depth / 10, 0, 3)]++;
                byType.TryGetValue(kv.Value, out int n);
                byType[kv.Value] = n + 1;
            }

            int total = WorldSettings.SizeX * WorldSettings.SizeZ * WorldSettings.Depth;
            var sb = new StringBuilder("[검증] 광맥 실측" + System.Environment.NewLine);
            sb.AppendLine($"        덩어리 {veins.Count}개 / 블록 {blocks:N0}개 " +
                          $"(맵 전체 {total:N0}칸의 {blocks * 100f / total:0.00}%)");
            sb.AppendLine($"        덩어리당 평균 {blocks / (float)veins.Count:0.0}블록 " +
                          $"(설계 {VeinDistribution.VeinSize}x{VeinDistribution.VeinSize}x{VeinDistribution.VeinSize} = " +
                          $"{VeinDistribution.VeinSize * VeinDistribution.VeinSize * VeinDistribution.VeinSize}블록)");
            sb.AppendLine("        깊이별: 0~9 " + byDepthBand[0] + " / 10~19 " + byDepthBand[1] +
                          " / 20~29 " + byDepthBand[2] + " / 30~39 " + byDepthBand[3]);
            foreach (var kv in byType) sb.AppendLine($"        {kv.Key,-12} {kv.Value}개");
            Debug.Log(sb.ToString());

            Assert.Greater(veins.Count, 0, "광맥이 하나도 없다");
            // 덩어리가 온전히 2x2x2 여야 한다 (잘려 있으면 셀 경계 처리가 틀린 것)
            int expectedBlocks = veins.Count * VeinDistribution.VeinSize
                                 * VeinDistribution.VeinSize * VeinDistribution.VeinSize;
            Assert.AreEqual(expectedBlocks, blocks, "광맥 덩어리가 온전한 3x3x3 이 아니다");
        }

        [Test]
        public void 수직으로_파고_내려가면_광맥을_만난다()
        {
            // 판단 기준: "한 번 파고 내려가는 동안 최소 1~2개는 만나야 한다".
            // 수직 갱도를 파면 갱도 칸과 그 옆면이 보인다 → 3x3 기둥으로 친다.
            var rng = new System.Random(12345);
            int samples = 1000;   // 200 으로는 막힘 비율이 ±2%p 흔들린다
            int metAtLeastOne = 0, metTwoOrMore = 0;
            int totalMet = 0;
            int plugged = 0;   // 어느 한 층에서 3x3 단면 9칸이 전부 광맥 — 갱도가 완전히 막힌다

            for (int s = 0; s < samples; s++)
            {
                int cx = rng.Next(1, WorldSettings.SizeX - 1);
                int cz = rng.Next(1, WorldSettings.SizeZ - 1);

                var seen = new HashSet<Vector3Int>();
                bool plug = false;
                for (int y = -1; y >= WorldSettings.MinY; y--)
                {
                    int covered = 0;
                    for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var b = world.GetBlock(cx + dx, y, cz + dz);
                        if (!VeinDistribution.IsVein(b)) continue;
                        covered++;
                        if (VeinDistribution.TryGetVeinOrigin(cx + dx, y, cz + dz, world.seed, out var o, out _))
                            seen.Add(o);
                    }
                    if (covered == 9) plug = true;
                }

                totalMet += seen.Count;
                if (seen.Count >= 1) metAtLeastOne++;
                if (seen.Count >= 2) metTwoOrMore++;
                if (plug) plugged++;
            }

            float average = totalMet / (float)samples;
            Debug.Log($"[검증] 수직 갱도(3x3 기둥, 지표→바닥) {samples}회 표본 조우율 — 광맥 {VeinDistribution.VeinSize}x{VeinDistribution.VeinSize}x{VeinDistribution.VeinSize}, 셀 확률 {VeinDistribution.CellChance:0.00}" + System.Environment.NewLine +
                      $"        1개 이상 만남 {metAtLeastOne}/{samples} ({metAtLeastOne * 100f / samples:0.0}%)" + System.Environment.NewLine +
                      $"        2개 이상 만남 {metTwoOrMore}/{samples} ({metTwoOrMore * 100f / samples:0.0}%)" + System.Environment.NewLine +
                      $"        평균 {average:0.00}개 (2e-1: 깊이 64 전체 갱도 — 2x2x2/0.55 시절 1.57개는 깊이 40 갱도 기준이다)" + System.Environment.NewLine +
                      $"        갱도가 한 층에서 완전히 막힘 {plugged}/{samples} ({plugged * 100f / samples:0.0}%) — 2x2x2 는 3x3 단면을 못 막았다" + System.Environment.NewLine +
                      "        (갱도 하나만 판 하한값이다. 옆으로 파면 더 만난다)");

            Assert.Greater(metAtLeastOne * 100f / samples, 50f,
                "수직 갱도 절반에서도 광맥을 못 만난다. 빈도가 너무 낮다");
            // 2e-1: 갱도 깊이가 40 -> 64 로 60% 늘었다(CellChance·셀 크기는 그대로다 — 깊이당 밀도는 안 바뀌었다).
            // 옛 범위(1.2~2.0, 기준 1.57 대비 0.76x~1.27x)를 새 기대값(1.57 x 64/40 = 2.51)에 같은 비율로
            // 적용하면 1.9~3.2 다. 실측(2.61)은 이 범위 안이다 — 광석 확률·CellChance 를 하나도 안 건드렸으니
            // 당연한 결과이지, 새로 조정한 값이 아니다.
            Assert.That(average, Is.InRange(1.9f, 3.2f),
                "갱도당 평균 조우가 깊이 64 기준 기대값(2.51 부근)에서 크게 벗어났다 — CellChance 를 다시 잡아라");
            // 2e-1: "적어도 한 층은 막힘" 확률도 갱도가 길어진 만큼 오른다(층마다 독립이면 1-(1-p)^N 이라
            // N=40->64 로는 선형보다 조금 더 오른다). 실측 10.9% 가 그 결과다 — 옛 10% 문턱을 층 수 비율로
            // 넉넉히 올린다(15%). 옛 문턱(10%)을 그대로 두면 "막힘"의 정의가 바뀐 게 아니라 갱도가 길어진
            // 것뿐인데도 실패하는 거짓 경보가 된다.
            Assert.Less(plugged * 100f / samples, 15f, "갱도가 완전히 막히는 비율이 15% 를 넘는다");
        }

        [Test]
        public void 광맥은_암반층에_생기지_않는다()
        {
            int violations = 0;
            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            {
                int depth = WorldSettings.DepthOf(y);
                var stratum = WorldSettings.BlockAtDepth(depth);
                if (OreDistribution.CanHostOre(stratum)) continue;

                for (int z = 0; z < WorldSettings.SizeZ; z++)
                for (int x = 0; x < WorldSettings.SizeX; x++)
                    if (VeinDistribution.IsVein(world.GetBlock(x, y, z))) violations++;
            }

            Debug.Log($"[검증] 암반층 A/B/바닥의 광맥 블록 = {violations}개 " +
                      "(관문이 광맥으로 뚫리면 안 된다)");
            Assert.AreEqual(0, violations);
        }

        [Test]
        public void 광종은_기존_광석_등장_깊이를_따른다()
        {
            var veins = CollectVeins();
            var sb = new StringBuilder("[검증] 광맥 종류별 최초 등장 깊이" + System.Environment.NewLine);

            int firstCopper = int.MaxValue, firstIron = int.MaxValue, firstGold = int.MaxValue;
            foreach (var kv in veins)
            {
                int depth = WorldSettings.DepthOf(kv.Key.y);
                if (kv.Value == BlockType.CopperVein) firstCopper = Mathf.Min(firstCopper, depth);
                if (kv.Value == BlockType.IronVein) firstIron = Mathf.Min(firstIron, depth);
                if (kv.Value == BlockType.GoldVein) firstGold = Mathf.Min(firstGold, depth);
            }

            sb.AppendLine($"        구리 광맥 최초 깊이 {firstCopper} (SPEC 3 이상)");
            sb.AppendLine($"        철   광맥 최초 깊이 {firstIron} (SPEC 12 이상)");
            sb.AppendLine($"        금   광맥 최초 깊이 {firstGold} (SPEC 27 이상)");
            Debug.Log(sb.ToString());

            Assert.GreaterOrEqual(firstCopper, 3, "구리 광맥이 깊이 3 위에 있다");
            Assert.GreaterOrEqual(firstIron, 12, "철 광맥이 깊이 12 위에 있다");
            Assert.GreaterOrEqual(firstGold, 27, "금 광맥이 깊이 27 위에 있다");
        }

        [Test]
        public void 광맥은_어떤_곡괭이로도_파괴되지_않는다()
        {
            var sb = new StringBuilder("[검증] 광맥 파괴 가능 여부" + System.Environment.NewLine);
            foreach (var vein in new[] { BlockType.CopperVein, BlockType.IronVein, BlockType.GoldVein })
            {
                foreach (var tier in new[] { PickaxeTier.Wood, PickaxeTier.Iron, PickaxeTier.Steel })
                {
                    bool can = BlockDatabase.CanBreak(vein, tier);
                    sb.AppendLine($"        {vein,-12} + {tier,-6} → {(can ? "가능" : "불가")}");
                    Assert.IsFalse(can, $"{vein} 이 {tier} 로 파괴된다");
                }
                Assert.AreEqual(BlockDatabase.Unbreakable, BlockDatabase.RequiredTier(vein));
                Assert.AreEqual(float.PositiveInfinity, BlockDatabase.Hardness(vein));
            }
            Debug.Log(sb.ToString());
        }

        [Test]
        public void 덩어리_어느_블록을_짚어도_같은_광맥으로_식별된다()
        {
            // 추출기가 "어느 광맥에 붙었나" 를 원점으로 식별하므로, 덩어리 안 8칸이
            // 전부 같은 원점을 돌려줘야 한다. 안 그러면 한 광맥에 여러 대가 붙는다.
            var veins = CollectVeins();
            int checkedVeins = 0;

            foreach (var kv in veins)
            {
                var origin = kv.Key;
                for (int dy = 0; dy < VeinDistribution.VeinSize; dy++)
                for (int dz = 0; dz < VeinDistribution.VeinSize; dz++)
                for (int dx = 0; dx < VeinDistribution.VeinSize; dx++)
                {
                    bool ok = VeinDistribution.TryGetVeinOrigin(
                        origin.x + dx, origin.y + dy, origin.z + dz, world.seed, out var o, out var t);
                    Assert.IsTrue(ok, $"{origin} 덩어리의 ({dx},{dy},{dz}) 칸이 광맥으로 안 잡힌다");
                    Assert.AreEqual(origin, o, "같은 덩어리인데 원점이 다르다");
                    Assert.AreEqual(kv.Value, t, "같은 덩어리인데 광종이 다르다");
                }
                checkedVeins++;
            }

            int per = VeinDistribution.VeinSize * VeinDistribution.VeinSize * VeinDistribution.VeinSize;
            Debug.Log($"[검증] 광맥 {checkedVeins}개 x {per}칸 = {checkedVeins * per}칸 전부 같은 원점으로 식별");
            Assert.Greater(checkedVeins, 0);
        }

        [Test]
        public void 추출기는_광맥_윗면_정중앙에_선다()
        {
            // 3x3x3 의 윗면은 아홉 칸이고 가운데 칸이 있다. 2x2x2 는 없었다(네 칸이 만나는 꼭짓점뿐).
            var veins = CollectVeins();
            Assert.Greater(veins.Count, 0);

            int checkedVeins = 0;
            Vector3Int sampleOrigin = default;
            foreach (var kv in veins)
            {
                var o = kv.Key;
                if (checkedVeins == 0) sampleOrigin = o;
                var cell = ProjectMine.World.Extractor.CellOf(o);
                var foot = ProjectMine.World.Extractor.FootOf(o);

                // 윗면(y = o.y + VeinSize) 의 정중앙 = 원점에서 x, z 로 각각 VeinSize/2 칸
                var expectedCell = new Vector3Int(o.x + VeinDistribution.VeinSize / 2,
                                                  o.y + VeinDistribution.VeinSize,
                                                  o.z + VeinDistribution.VeinSize / 2);
                Assert.AreEqual(expectedCell, cell, $"{o} 의 추출기 칸이 윗면 가운데가 아니다");

                // 발바닥은 윗면의 기하학적 중심 (원점 + 1.5, +3, +1.5)
                var topCenter = new Vector3(o.x + VeinDistribution.VeinSize * 0.5f,
                                            o.y + VeinDistribution.VeinSize,
                                            o.z + VeinDistribution.VeinSize * 0.5f);
                Assert.AreEqual(topCenter.x, foot.x, 1e-4f);
                Assert.AreEqual(topCenter.y, foot.y, 1e-4f);
                Assert.AreEqual(topCenter.z, foot.z, 1e-4f);

                // 그 칸 바로 아래는 광맥 블록이다 (붕 뜨지 않는다)
                Assert.IsTrue(VeinDistribution.IsVein(world.GetBlock(cell.x, cell.y - 1, cell.z)),
                              $"{o} 추출기 칸 아래가 광맥이 아니다");
                checkedVeins++;
                if (checkedVeins >= 50) break;
            }

            Debug.Log($"[검증] 추출기 자리 — {checkedVeins}개 광맥 확인" + System.Environment.NewLine +
                      $"        예: 원점 {sampleOrigin} → 칸 {ProjectMine.World.Extractor.CellOf(sampleOrigin)} / " +
                      $"발 {ProjectMine.World.Extractor.FootOf(sampleOrigin)} " +
                      $"(윗면 중심 ({sampleOrigin.x + 1.5f}, {sampleOrigin.y + 3}, {sampleOrigin.z + 1.5f}))");
        }

        [Test]
        public void 같은_시드는_같은_광맥을_만든다()
        {
            var a = CollectVeins();
            var otherHost = new GameObject("VeinSeedWorld");
            try
            {
                var other = otherHost.AddComponent<VoxelWorld>();
                other.logStatsOnGenerate = false;
                other.seed = world.seed;
                other.Generate();

                var b = new Dictionary<Vector3Int, BlockType>();
                for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
                for (int z = 0; z < WorldSettings.SizeZ; z++)
                for (int x = 0; x < WorldSettings.SizeX; x++)
                    if (VeinDistribution.IsVein(other.GetBlock(x, y, z))
                        && VeinDistribution.TryGetVeinOrigin(x, y, z, other.seed, out var o, out var t))
                        b[o] = t;

                Debug.Log($"[검증] 같은 시드({world.seed})로 두 번 생성 — 광맥 {a.Count}개 vs {b.Count}개");
                Assert.AreEqual(a.Count, b.Count, "같은 시드인데 광맥 개수가 다르다");
                foreach (var kv in a)
                {
                    Assert.IsTrue(b.ContainsKey(kv.Key), $"{kv.Key} 광맥이 두 번째 생성에 없다");
                    Assert.AreEqual(kv.Value, b[kv.Key], $"{kv.Key} 광맥 종류가 다르다");
                }
            }
            finally
            {
                Object.DestroyImmediate(otherHost);
            }
        }
    }
}
