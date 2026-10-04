using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Save;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.TestTools;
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

        /// <summary>
        /// 칸 (x,y,z) 의 표본 8개가 전부 광맥 재질인가. 광맥은 칸에 정렬된 6x6x6 표본이라 광맥 안의 칸은 표본이 전부 광맥 재질이다.
        /// (옛 GetBlock 은 8표본 다수결이었다 — 이 테스트들은 호환 층 없이 필드 재질만 읽는다.)
        /// </summary>
        static bool IsVeinCell(VoxelWorld w, int x, int y, int z)
        {
            int i0 = x * WorldSettings.SamplesPerMeter, j0 = (y - WorldSettings.MinY) * WorldSettings.SamplesPerMeter, k0 = z * WorldSettings.SamplesPerMeter;
            for (int dk = 0; dk < WorldSettings.SamplesPerMeter; dk++)
            for (int dj = 0; dj < WorldSettings.SamplesPerMeter; dj++)
            for (int di = 0; di < WorldSettings.SamplesPerMeter; di++)
                if (!VeinDistribution.IsVein((BlockType)w.Field.Material[DensityField.Index(i0 + di, j0 + dj, k0 + dk)])) return false;
            return true;
        }

        /// <summary>광맥 재질인 표본 수 (밀도와 무관).</summary>
        static int CountVeinSamples(VoxelWorld w)
        {
            int n = 0;
            var material = w.Field.Material;
            for (int i = 0; i < material.Length; i++)
                if (VeinDistribution.IsVein((BlockType)material[i])) n++;
            return n;
        }

        /// <summary>월드에 실제로 놓인 광맥들의 원점 → 종류.</summary>
        Dictionary<Vector3Int, BlockType> CollectVeins()
        {
            var found = new Dictionary<Vector3Int, BlockType>();
            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
            {
                if (!IsVeinCell(world, x, y, z)) continue;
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
                if (IsVeinCell(world, x, y, z)) blocks++;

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
                        if (!IsVeinCell(world, cx + dx, y, cz + dz)) continue;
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
            for (int j = 0; j < DensityField.SY; j++)
            {
                int depth = TerrainGenerator.DepthOfLayer(j);
                var stratum = WorldSettings.BlockAtDepth(depth);
                if (OreDistribution.CanHostOre(stratum)) continue;

                for (int k = 0; k < DensityField.SZ; k++)
                for (int i = 0; i < DensityField.SX; i++)
                    if (VeinDistribution.IsVein((BlockType)world.Field.Material[DensityField.Index(i, j, k)])) violations++;
            }

            Debug.Log($"[검증] 암반층 A/B/바닥의 광맥 표본 = {violations}개 " +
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

                // 그 칸 바로 아래(지지 칸 윗층 표본 4개)는 광맥 재질이다 (붕 뜨지 않는다)
                Assert.AreEqual(4, PlacementGround.CountSupportMaterial(world.Field, cell, kv.Value),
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
                    if (IsVeinCell(other, x, y, z)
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

        // ── B-2: 광맥 표본 · 치트 광맥(PlaceVein) · 원점 표 ─────────────────────────────
        // 아래 테스트는 월드를 바꾸므로 공유 월드(world) 대신 자기 월드를 만들어 쓴다 — 공유 월드에 치트 광맥이 한 개라도 남으면
        // 위의 "광맥 수 x 27 = 광맥 블록" 단언이 깨진다.

        /// <summary>광맥 하나가 차지하는 표본 수: 3x3x3 칸 x 칸당 표본 8 = 6x6x6 = 216.</summary>
        const int VeinSamples = 216;

        [Test]
        public void 자연_광맥은_6x6x6_표본_전부가_광맥_재질이다()
        {
            var veins = CollectVeins();
            int samples = CountVeinSamples(world);
            Debug.Log($"[검증] 자연 광맥 {veins.Count}개 → 광맥 재질 표본 {samples:N0}개 (= {veins.Count} x {VeinSamples}). " +
                      "StampVein 의 모서리 둥글림(0.45m)은 표본 간격 0.5m 에서 아무 표본도 빼지 못한다");
            Assert.AreEqual(veins.Count * VeinSamples, samples, "광맥 재질 표본이 광맥 수 x 216 이 아니다 — 모서리 표본이 빠졌거나 광맥 밖에 칠해졌다");
        }

        /// <summary>origin 의 6x6x6 표본 상자에 광맥 재질 표본이 하나라도 있는가.</summary>
        static bool HasVeinMaterial(VoxelWorld w, Vector3Int origin)
        {
            int i0 = origin.x * 2, j0 = (origin.y - WorldSettings.MinY) * 2, k0 = origin.z * 2;
            for (int k = k0; k < k0 + 6; k++)
            for (int j = j0; j < j0 + 6; j++)
            for (int i = i0; i < i0 + 6; i++)
                if (VeinDistribution.IsVein((BlockType)w.Field.Material[DensityField.Index(i, j, k)])) return true;
            return false;
        }

        /// <summary>
        /// 윗줄이 지표(깊이 0)에 닿는 광맥 원점(y=-3)을 자연 광맥을 피해 count 개 찾는다 (F9 치트와 같은 높이).
        /// x ≥ 20 — 입구 트렌치(x 2~16)와 겹치지 않게. 서로 3칸 이상 떨어져 있다.
        /// </summary>
        static List<Vector3Int> FreeSurfaceOrigins(VoxelWorld w, int count)
        {
            var found = new List<Vector3Int>();
            for (int z = 4; z <= 58 && found.Count < count; z += 6)
            for (int x = 20; x <= 58 && found.Count < count; x += 6)
            {
                var o = new Vector3Int(x, -3, z);
                if (!HasVeinMaterial(w, o)) found.Add(o);
            }
            Assert.AreEqual(count, found.Count, "자연 광맥을 피한 지표 원점을 못 찾았다");
            return found;
        }

        [Test]
        public void PlaceVein_은_재질만_칠한다_지표에_놓아도_밀도_델타가_0이고_추출기_자리가_평평하다()
        {
            var w = TerrainTestHelpers.NewWorld(out var h);
            try
            {
                var origin = FreeSurfaceOrigins(w, 1)[0];
                Assert.IsTrue(w.PlaceVein(origin, BlockType.CopperVein));

                // 밀도는 한 표본도 안 바뀐다 — 재질만 바뀐다.
                Assert.IsTrue(w.PristineDensity.SequenceEqual(w.Field.Density), "PlaceVein 이 밀도를 바꿨다 (재질 전용이어야 한다)");
                var delta = VoxelDelta.Encode(w);
                Assert.AreEqual(0, delta.ChangedSamples, "밀도 델타가 0 이 아니다");
                Assert.AreEqual(VeinSamples, delta.ChangedMaterialSamples, "재질 델타가 216 표본이 아니다");

                int stamped = 0;
                int i0 = origin.x * 2, j0 = (origin.y - WorldSettings.MinY) * 2, k0 = origin.z * 2;
                for (int k = k0; k < k0 + 6; k++)
                for (int j = j0; j < j0 + 6; j++)
                for (int i = i0; i < i0 + 6; i++)
                    if ((BlockType)w.Field.Material[DensityField.Index(i, j, k)] == BlockType.CopperVein) stamped++;
                Assert.AreEqual(VeinSamples, stamped, "6x6x6 표본이 전부 광맥 재질이어야 한다");

                // 덩어리 27칸 어느 곳을 짚어도 같은 원점·광종 (원점 표 경유)
                Assert.AreEqual(1, w.VeinOverrideCount);
                for (int dy = 0; dy < 3; dy++)
                for (int dz = 0; dz < 3; dz++)
                for (int dx = 0; dx < 3; dx++)
                {
                    Assert.IsTrue(w.TryGetVeinOriginAt(origin.x + dx, origin.y + dy, origin.z + dz, out var o, out var t));
                    Assert.AreEqual(origin, o);
                    Assert.AreEqual(BlockType.CopperVein, t);
                }

                // 윗면 정중앙 칸(추출기 자리 = 원점+(1,3,1) = 지표 위 칸)의 바닥이 평평하다 — 밀도를 Full 로 덮지 않았으니까.
                var cell = new Vector3Int(origin.x + 1, origin.y + 3, origin.z + 1);
                var verdict = PlacementGround.Evaluate(w.Field, cell, out float dev);
                Debug.Log($"[검증] 재질 전용 PlaceVein {origin}: 밀도 델타 {delta.ChangedSamples}표본, 재질 델타 {delta.ChangedMaterialSamples}표본, " +
                          $"추출기 칸 {cell} 판정 {verdict} (바닥 어긋남 {dev:0.0000}m)");
                Assert.AreEqual(PlacementGround.Verdict.Ok, verdict, $"치트 광맥 위 추출기 자리가 놓을 수 없다 (어긋남 {dev:0.0000}m)");
                Assert.Less(dev, 1e-3f);

                // 재질만 바뀌어도 정점 색이 구워진 청크는 다시 만들어야 한다 — Dirty 표시가 있었는지.
                Assert.Greater(w.FlushDirtyChunks(), 0, "PlaceVein 이 청크를 Dirty 로 안 만들었다 (광맥 색이 화면에 안 나온다)");
            }
            finally { Object.DestroyImmediate(h); }
        }

        [Test]
        public void 광맥_표본을_Full_로_덮으면_지표_칸이_8cm_솟아_평평_판정에_걸린다_PlaceVein_이_Full_을_안_쓰는_이유()
        {
            // 옛 PlaceVein(칸 단위 SetBlock = 표본 8개를 Full 로 쓰기)을 표본 쓰기로 그대로 재현해 비교한다 — 전환 전 실행에서
            // 옛 PlaceVein 이 이 재현과 밀도·재질 배열이 전수 일치함을 확인했다 (원점 (16,-3,31): 밀도 36표본 변경, 추출기 칸 Uneven 0.0833m).
            var w = TerrainTestHelpers.NewWorld(out var h);
            try
            {
                var origin = FreeSurfaceOrigins(w, 1)[0];
                int i0 = origin.x * 2, j0 = (origin.y - WorldSettings.MinY) * 2, k0 = origin.z * 2;
                for (int k = k0; k < k0 + 6; k++)
                for (int j = j0; j < j0 + 6; j++)
                for (int i = i0; i < i0 + 6; i++)
                {
                    int n = DensityField.Index(i, j, k);
                    w.Field.Density[n] = DensityScale.Full;
                    w.Field.Material[n] = (byte)BlockType.CopperVein;
                }

                var delta = VoxelDelta.Encode(w);
                var cell = new Vector3Int(origin.x + 1, origin.y + 3, origin.z + 1);
                var verdict = PlacementGround.Evaluate(w.Field, cell, out float dev);
                Debug.Log($"[검증] 광맥을 Full 로 덮은 옛 방식 {origin}: 밀도 델타 {delta.ChangedSamples}표본 (지표 윗줄 6x6), " +
                          $"추출기 칸 {cell} 판정 {verdict} (바닥이 평면보다 {dev:0.0000}m 높다) ↔ 재질 전용 PlaceVein: 밀도 델타 0, 판정 Ok");

                Assert.AreEqual(36, delta.ChangedSamples, "지표 윗줄(맨 윗층 0.75)이 Full 로 바뀐 표본이 36(6x6)개여야 한다");
                Assert.AreEqual(PlacementGround.Verdict.Uneven, verdict);
                Assert.AreEqual(0.0833f, dev, 0.005f, "윗면이 +8cm 솟는다 (0.75 ↔ 맵 밖 0.25 대신 1.0 ↔ 0.25 의 보간)");
            }
            finally { Object.DestroyImmediate(h); }
        }

        [Test]
        public void PlaceVein_은_비어_있던_표본만_지층_규약값으로_채우고_고체는_그대로_둔다()
        {
            var w = TerrainTestHelpers.NewWorld(out var h);
            try
            {
                var origin = FreeSurfaceOrigins(w, 1)[0];
                int i0 = origin.x * 2, j0 = (origin.y - WorldSettings.MinY) * 2, k0 = origin.z * 2;
                int jTop = j0 + 5;   // 맨 윗층 (y=-0.25, 밀도 규약 0.75)

                int topAir = DensityField.Index(i0 + 1, jTop, k0 + 1);
                int deepAir = DensityField.Index(i0 + 2, j0 + 1, k0 + 2);
                int partialSolid = DensityField.Index(i0 + 3, j0 + 2, k0 + 3);
                int partialAir = DensityField.Index(i0 + 4, j0 + 3, k0 + 4);
                w.Field.Density[topAir] = 0;
                w.Field.Density[deepAir] = 0;
                w.Field.Density[partialSolid] = 19661;   // 0.6 — 고체, 그대로 남아야 한다
                w.Field.Density[partialAir] = 13107;     // 0.4 — Iso 미만, 규약값으로 올라간다

                Assert.IsTrue(w.PlaceVein(origin, BlockType.IronVein));

                ushort topExpected = DensityScale.FromSignedDistance(WorldSettings.SampleCenterY(jTop));
                Assert.AreEqual(24576, topExpected, "맨 윗층 규약값이 0.75 가 아니다");
                Assert.AreEqual(topExpected, w.Field.Density[topAir], "맨 윗층의 빈 표본은 0.75 로 올라가야 한다 (Full 이면 지표가 솟는다)");
                Assert.AreEqual(DensityScale.Full, w.Field.Density[deepAir], "깊은 층의 빈 표본은 Full 이어야 한다");
                Assert.AreEqual(19661, w.Field.Density[partialSolid], "이미 고체인 표본(0.6)의 밀도를 건드리면 안 된다");
                Assert.AreEqual(DensityScale.Full, w.Field.Density[partialAir], "Iso 미만(0.4)이던 표본은 지층 규약값으로 올라가야 한다");
                foreach (int n in new[] { topAir, deepAir, partialSolid, partialAir })
                    Assert.AreEqual((byte)BlockType.IronVein, w.Field.Material[n], "재질은 전부 광맥이어야 한다");
                Debug.Log($"[검증] PlaceVein 밀도 규칙 — 윗줄 빈 표본 {w.Field.Density[topAir]}(0.75), 깊은 빈 표본 {w.Field.Density[deepAir]}(Full), " +
                          $"고체 0.6 유지 {w.Field.Density[partialSolid]}, 0.4 → {w.Field.Density[partialAir]}");
            }
            finally { Object.DestroyImmediate(h); }
        }

        [Test]
        public void PlaceVein_은_광맥이_있거나_범위를_벗어나거나_광맥이_아니면_거부하고_월드를_안_건드린다()
        {
            var w = TerrainTestHelpers.NewWorld(out var h);
            try
            {
                var origin = FreeSurfaceOrigins(w, 1)[0];
                Assert.IsTrue(w.PlaceVein(origin, BlockType.IronVein));
                var density = (ushort[])w.Field.Density.Clone();
                var material = (byte[])w.Field.Material.Clone();

                Assert.IsFalse(w.PlaceVein(origin, BlockType.IronVein), "같은 원점에 또 놓았다");
                Assert.IsFalse(w.PlaceVein(origin + new Vector3Int(2, 0, 0), BlockType.GoldVein), "치트 광맥과 겹쳐 놓았다");
                Assert.IsFalse(w.PlaceVein(origin + new Vector3Int(0, -2, 1), BlockType.CopperVein), "치트 광맥 아래쪽에 겹쳐 놓았다");

                var natural = CollectVeins().Keys.GetEnumerator();
                Assert.IsTrue(natural.MoveNext());
                Assert.IsFalse(w.PlaceVein(natural.Current, BlockType.CopperVein), "자연 광맥 자리에 그대로 놓았다");
                Assert.IsFalse(w.PlaceVein(natural.Current + new Vector3Int(0, 1, 0), BlockType.CopperVein), "자연 광맥과 겹쳐 놓았다");

                Assert.IsFalse(w.PlaceVein(new Vector3Int(62, -3, 10), BlockType.CopperVein), "x 범위 밖 (62+2=64)");
                Assert.IsFalse(w.PlaceVein(new Vector3Int(10, -3, 62), BlockType.CopperVein), "z 범위 밖");
                Assert.IsFalse(w.PlaceVein(new Vector3Int(10, -1, 10), BlockType.CopperVein), "y 범위 밖 (윗줄이 지표 위)");
                Assert.IsFalse(w.PlaceVein(new Vector3Int(10, -65, 10), BlockType.CopperVein), "y 범위 밖 (맵 아래)");
                Assert.IsFalse(w.PlaceVein(new Vector3Int(-1, -10, 10), BlockType.CopperVein), "x 음수");
                Assert.IsFalse(w.PlaceVein(new Vector3Int(40, -10, 40), BlockType.Dirt), "광맥 종류가 아니다");
                Assert.IsFalse(w.PlaceVein(new Vector3Int(40, -10, 40), BlockType.CopperOre), "광석은 광맥이 아니다");

                Assert.IsTrue(density.SequenceEqual(w.Field.Density), "거부했는데 밀도가 바뀌었다");
                Assert.IsTrue(material.SequenceEqual(w.Field.Material), "거부했는데 재질이 바뀌었다");
                Assert.AreEqual(1, w.VeinOverrideCount, "거부했는데 원점 표가 바뀌었다");
            }
            finally { Object.DestroyImmediate(h); }
        }

        [Test]
        public void Generate_를_다시_부르면_치트_광맥_원점_표가_비워진다()
        {
            var w = TerrainTestHelpers.NewWorld(out var h);
            try
            {
                var origin = FreeSurfaceOrigins(w, 1)[0];
                Assert.IsTrue(w.PlaceVein(origin, BlockType.GoldVein));
                Assert.AreEqual(1, w.VeinOverrideCount);
                Assert.IsTrue(w.TryGetVeinOriginAt(origin.x + 1, origin.y + 1, origin.z + 1, out _, out _));

                w.Generate();

                Debug.Log($"[검증] 두 번째 Generate 뒤 원점 표 {w.VeinOverrideCount}개 (옛 구현은 1개가 남았다)");
                Assert.AreEqual(0, w.VeinOverrideCount, "두 번째 Generate 뒤에 옛 치트 광맥 원점이 남았다");
                Assert.IsFalse(w.TryGetVeinOriginAt(origin.x + 1, origin.y + 1, origin.z + 1, out _, out _), "지워진 광맥이 조회된다");
                Assert.IsFalse(HasVeinMaterial(w, origin), "새 처음 상태에 치트 광맥 재질이 남았다");
            }
            finally { Object.DestroyImmediate(h); }
        }

        [Test]
        public void 치트_광맥_원점_목록은_y_z_x_순으로_정렬돼_나온다()
        {
            var w = TerrainTestHelpers.NewWorld(out var h);
            try
            {
                var origins = FreeSurfaceOrigins(w, 4);
                // 거꾸로 놓아도 열거 순서는 같아야 한다 (사전 삽입 순서에 기대면 같은 상태가 다른 세이브 파일이 된다).
                for (int i = origins.Count - 1; i >= 0; i--) Assert.IsTrue(w.PlaceVein(origins[i], BlockType.CopperVein));

                var list = w.VeinOverrides;
                Assert.AreEqual(4, list.Count);
                for (int i = 1; i < list.Count; i++)
                {
                    var a = list[i - 1].origin; var b = list[i].origin;
                    bool ordered = a.y < b.y || (a.y == b.y && (a.z < b.z || (a.z == b.z && a.x < b.x)));
                    Assert.IsTrue(ordered, $"{a} 다음에 {b} 가 와서 (y,z,x) 순이 아니다");
                }
            }
            finally { Object.DestroyImmediate(h); }
        }

        [Test]
        public void RebuildVeinOverrides_는_재질이_맞는_항목만_되살리고_나머지는_경고하고_건너뛴다()
        {
            var w = TerrainTestHelpers.NewWorld(out var h);
            var fresh = TerrainTestHelpers.NewWorld(out var freshHost);
            try
            {
                var origins = FreeSurfaceOrigins(w, 2);
                Assert.IsTrue(w.PlaceVein(origins[0], BlockType.IronVein));
                Assert.IsTrue(w.PlaceVein(origins[1], BlockType.GoldVein));

                // 재질 델타만 얹은 새 월드 — 원점 표는 Generate 가 비웠으니 비어 있다.
                var delta = VoxelDelta.Encode(w);
                fresh.Generate(f => VoxelDelta.Apply(VoxelDelta.Decode(delta.Bytes, delta.MaterialBytes), f));
                Assert.AreEqual(0, fresh.VeinOverrideCount);

                var natural = CollectVeins().First();
                // 겹침 규칙만 시험하려고 한 칸 비킨 자리에도 재질을 칠해 둔다 (PlaceVein 은 겹침을 거부하므로 직접 칠한다).
                var shifted = origins[0] + new Vector3Int(1, 0, 0);
                TerrainGenerator.StampVein(fresh.Field, shifted, BlockType.IronVein);
                var list = new List<(Vector3Int origin, BlockType type)>
                {
                    (origins[0], BlockType.GoldVein),               // 종류가 재질과 다르다
                    (origins[0], BlockType.Dirt),                   // 광맥 종류가 아니다
                    (new Vector3Int(62, -3, 10), BlockType.CopperVein), // 범위 밖
                    (natural.Key, natural.Value),                   // 자연 광맥 (재질은 맞지만 해시가 아는 광맥이다)
                    (origins[0], BlockType.IronVein),               // 정상
                    (origins[1], BlockType.GoldVein),               // 정상
                    (origins[1], BlockType.GoldVein),               // 중복
                    (shifted, BlockType.IronVein),                  // 재질은 맞지만 이미 복원한 광맥과 겹친다
                };
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("치트 광맥 원점"));
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("치트 광맥 원점"));
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("치트 광맥 원점"));
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("치트 광맥 원점"));
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("치트 광맥 원점"));
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("치트 광맥 원점"));

                int restored = fresh.RebuildVeinOverrides(list);
                Debug.Log($"[검증] 원점 표 복원 — 목록 {list.Count}개 중 {restored}개 복원 (나머지 {list.Count - restored}개는 사유와 함께 경고)");

                Assert.AreEqual(2, restored);
                Assert.AreEqual(2, fresh.VeinOverrideCount);
                var got = fresh.VeinOverrides;
                Assert.IsTrue(got.Contains((origins[0], BlockType.IronVein)));
                Assert.IsTrue(got.Contains((origins[1], BlockType.GoldVein)));
                Assert.IsTrue(fresh.TryGetVeinOriginAt(origins[1].x + 2, origins[1].y + 2, origins[1].z + 2, out var o, out var t));
                Assert.AreEqual(origins[1], o);
                Assert.AreEqual(BlockType.GoldVein, t);

                // 다시 부르면 표를 먼저 비운다 — null 이면 비워지기만 한다.
                Assert.AreEqual(0, fresh.RebuildVeinOverrides(null));
                Assert.AreEqual(0, fresh.VeinOverrideCount);
            }
            finally { Object.DestroyImmediate(h); Object.DestroyImmediate(freshHost); }
        }
    }
}
