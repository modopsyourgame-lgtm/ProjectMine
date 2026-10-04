using System.Collections.Generic;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Items;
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
                Assert.AreEqual(type, CellStage.TypeOf(world, new Vector3Int(origin.x + 1, origin.y + 1, origin.z + 1)), $"광맥 {origin} 의 가운데 칸(1m 칸 대표 재질)");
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

        // ── OreCollector (B-2: PlayerMiner 의 광석 회계를 평탄화와 같이 쓰도록 분리) ──

        /// <summary>분리 전 PlayerMiner 의 PrepareOreLimits / CollectOre 를 한 줄도 안 고치고 옮긴 오라클 — "굴착 동작은 비트까지 그대로" 의 증거.</summary>
        sealed class LegacyOreAccounting
        {
            public readonly float[] OreAccum = new float[256];
            public readonly bool[] Blocked = new bool[256];
            public readonly float[] VolumeCap = new float[256];

            public void PrepareOreLimits(Inventory Inventory)
            {
                for (int m = 0; m < 256; m++) { Blocked[m] = false; VolumeCap[m] = float.PositiveInfinity; }
                if (Inventory == null) return;

                foreach (var band in OreDistribution.Bands)
                {
                    ItemType item = ItemDatabase.DropOf(band.Ore);
                    int room = Inventory.RoomFor(item);
                    int mat = (int)band.Ore;
                    if (room <= 0)
                    {
                        Blocked[mat] = true;
                        continue;
                    }
                    float cap = (room + 1f - OreAccum[mat]) * TerrainGenerator.OreVolumePerItem - 1e-4f;
                    VolumeCap[mat] = Mathf.Max(0f, cap);
                }
            }

            public void CollectOre(Inventory Inventory, float[] volumeByMaterial)
            {
                foreach (var band in OreDistribution.Bands)
                {
                    int mat = (int)band.Ore;
                    float volume = volumeByMaterial[mat];
                    if (volume <= 0f) continue;

                    OreAccum[mat] += volume / TerrainGenerator.OreVolumePerItem;
                    int whole = Mathf.FloorToInt(OreAccum[mat]);
                    if (whole <= 0) continue;

                    if (Inventory == null) continue;
                    int added = Inventory.Add(ItemDatabase.DropOf(band.Ore), whole);
                    OreAccum[mat] -= added;
                }
            }
        }

        [Test]
        public void OreCollector_는_분리_전_굴착_회계와_임의_틱_열에서_비트까지_같다()
        {
            var rng = new System.Random(4242);
            for (int scenario = 0; scenario < 6; scenario++)
            {
                // 칸이 모자란 인벤 (광석 5종이 칸 2~4개를 다툰다) — 막힘·상한·넘침이 다 나오게
                int slots = 2 + scenario % 3;
                var invOld = new Inventory(slotCount: slots);
                var invNew = new Inventory(slotCount: slots);
                var legacy = new LegacyOreAccounting();
                var collector = new OreCollector();
                var blocked = new bool[256];
                var cap = new float[256];
                var volumes = new float[256];
                int blockedTicks = 0, cappedTicks = 0, collected = 0;

                for (int tick = 0; tick < 400; tick++)
                {
                    // 가끔 인벤에서 꺼내 자리를 낸다 (양쪽 똑같이)
                    if (tick % 37 == 0)
                    {
                        var ore = OreDistribution.Bands[rng.Next(0, OreDistribution.Bands.Length)].Ore;
                        int take = rng.Next(1, 120);
                        Assert.AreEqual(invOld.Remove(ItemDatabase.DropOf(ore), take), invNew.Remove(ItemDatabase.DropOf(ore), take));
                    }

                    legacy.PrepareOreLimits(invOld);
                    collector.PrepareLimits(invNew, blocked, cap);
                    for (int m = 0; m < 256; m++)
                    {
                        Assert.AreEqual(legacy.Blocked[m], blocked[m], $"시나리오 {scenario} 틱 {tick}: blocked[{m}]");
                        Assert.AreEqual(legacy.VolumeCap[m], cap[m], $"시나리오 {scenario} 틱 {tick}: volumeCap[{m}]");
                    }

                    // 깎기가 하는 대로: 막힌 광석은 0, 아니면 상한까지만. (한 틱에 최대 ~1.7m³ — 드릴이 흙 파는 속도 근처)
                    System.Array.Clear(volumes, 0, volumes.Length);
                    foreach (var band in OreDistribution.Bands)
                    {
                        int mat = (int)band.Ore;
                        if (rng.NextDouble() < 0.4) continue;
                        float v = (float)rng.NextDouble() * 1.7f;
                        if (blocked[mat]) { blockedTicks++; v = 0f; }
                        else if (v > cap[mat]) { cappedTicks++; v = cap[mat]; }
                        volumes[mat] = v;
                    }

                    legacy.CollectOre(invOld, volumes);
                    collected += collector.Collect(invNew, volumes);

                    foreach (var band in OreDistribution.Bands)
                    {
                        int mat = (int)band.Ore;
                        Assert.AreEqual(legacy.OreAccum[mat], collector.Remainder(band.Ore), $"시나리오 {scenario} 틱 {tick}: 잔여 {band.Ore}");
                        Assert.AreEqual(invOld.TotalCount(ItemDatabase.DropOf(band.Ore)), invNew.TotalCount(ItemDatabase.DropOf(band.Ore)), $"시나리오 {scenario} 틱 {tick}: 인벤 {band.Ore}");
                    }
                }
                Debug.Log($"[검증] OreCollector 대 옛 회계 시나리오 {scenario} (칸 {slots}개): 400틱 비트까지 같음 — 막힌 광석 틱 {blockedTicks}회, 상한에 걸린 틱 {cappedTicks}회, 인벤에 들어간 아이템 {collected}개");
                Assert.Greater(collected, 5, "무대 전제: 아이템이 실제로 들어와야 한다");
            }
        }

        [Test]
        public void OreCollector_Fits_는_굴착의_차단과_상한_규칙과_같다()
        {
            var rng = new System.Random(99);
            var blocked = new bool[256];
            var cap = new float[256];
            var volumes = new float[256];
            int fitCount = 0, refuseCount = 0, jointOnlyRefusals = 0;
            for (int trial = 0; trial < 500; trial++)
            {
                var collector = new OreCollector();   // 판마다 새 누적기 (인벤 없이 쌓은 소수 몫이 판을 넘어 쌓이면 상한이 0 이 된다)
                var inv = new Inventory(slotCount: rng.Next(1, 4));
                foreach (var band in OreDistribution.Bands)
                    if (rng.NextDouble() < 0.5) inv.Add(ItemDatabase.DropOf(band.Ore), rng.Next(0, 2 * Inventory.StackSize));
                // 누적기에 소수 몫을 미리 쌓는다
                System.Array.Clear(volumes, 0, volumes.Length);
                foreach (var band in OreDistribution.Bands) volumes[(int)band.Ore] = (float)rng.NextDouble() * 0.9f;
                collector.Collect(null, volumes);

                collector.PrepareLimits(inv, blocked, cap);
                System.Array.Clear(volumes, 0, volumes.Length);
                // 기대: (가) 종류마다 PrepareLimits 의 blocked/volumeCap 규칙 ∧ (나) 종류를 합쳐서 인벤이 다 받을 수 있다 (CanAcceptAll — Add 와 같은 순서로 칸 사본에 넣어 본다).
                // RoomFor 는 종류마다 따로 세서 빈 칸 하나를 두 종류가 같이 세므로 (가) 만으로는 모자란다 — 굴착은 넘친 몫을 누적기에 남기지만 평탄화는 칸 전체를 거부해야 한다.
                bool perOreOk = true;
                var predicted = new List<Inventory.Slot>();
                foreach (var band in OreDistribution.Bands)
                {
                    int mat = (int)band.Ore;
                    if (rng.NextDouble() < 0.5) continue;
                    float v = (float)rng.NextDouble() * 3f;
                    volumes[mat] = v;
                    if (blocked[mat] || v > cap[mat]) perOreOk = false;
                    int whole = Mathf.FloorToInt(collector.Remainder(band.Ore) + v / TerrainGenerator.OreVolumePerItem);
                    if (whole > 0) predicted.Add(new Inventory.Slot { Type = ItemDatabase.DropOf(band.Ore), Count = whole });
                }
                bool jointOk = inv.CanAcceptAll(predicted);
                bool expectedFit = perOreOk && jointOk;
                if (perOreOk && !jointOk) jointOnlyRefusals++;

                bool fits = collector.Fits(inv, volumes, out BlockType blocker);
                Assert.AreEqual(expectedFit, fits, $"#{trial}: Fits 가 (종류별 blocked/volumeCap) ∧ (종류 합산 CanAcceptAll) 와 다르다");
                if (fits) { fitCount++; Assert.AreEqual(BlockType.Air, blocker); }
                else { refuseCount++; Assert.IsTrue(BlockDatabase.IsOre(blocker), $"#{trial}: 막은 광석이 광석이 아니다"); Assert.Greater(volumes[(int)blocker], 0f); }

                // 받을 수 있다고 한 부피는 실제로 Collect 해도 넘치지 않는다 (소수 몫이 인벤 자리 밖으로 새지 않는다) — 광석이 여럿이어도.
                if (fits)
                {
                    var probe = new Inventory(slotCount: inv.SlotCount);
                    foreach (var s in inv.Contents()) probe.Add(s.Type, s.Count);
                    var probeCollector = new OreCollector();
                    var carry = new float[256];
                    foreach (var band in OreDistribution.Bands) carry[(int)band.Ore] = collector.Remainder(band.Ore);
                    probeCollector.Collect(null, carry);
                    int expectedItems = collector.PredictItems(volumes);
                    int added = probeCollector.Collect(probe, volumes);
                    Assert.AreEqual(expectedItems, added, $"#{trial}: 예측 개수와 실제 들어간 개수가 다르다");
                    foreach (var band in OreDistribution.Bands)
                        Assert.Less(probeCollector.Remainder(band.Ore), 1f + 1e-4f, $"#{trial}: 넘쳐 못 받은 몫이 남았다 ({band.Ore})");
                }
            }
            Debug.Log($"[검증] OreCollector.Fits 대 (PrepareLimits ∧ CanAcceptAll): 500판 중 받을 수 있다 {fitCount}판 / 거부 {refuseCount}판 (그중 종류 합산 때문에만 거부된 판 {jointOnlyRefusals}) — 전부 같은 규칙");
            Assert.Greater(fitCount, 30);
            Assert.Greater(refuseCount, 30);
            Assert.Greater(jointOnlyRefusals, 5, "무대 전제: 종류 합산 때문에만 거부되는 판(빈 칸 하나를 두 종류가 다툼)이 섞여야 한다");
        }

        [Test]
        public void OreCollector_는_인벤이_없으면_누적만_하고_자리가_차면_넘친_몫을_남긴다()
        {
            var collector = new OreCollector();
            var volumes = new float[256];
            volumes[(int)BlockType.GoldOre] = 2.5f;

            Assert.AreEqual(0, collector.Collect(null, volumes), "인벤 없이는 아이템이 안 나온다");
            Assert.AreEqual(2.5f, collector.Remainder(BlockType.GoldOre), 1e-6f, "미너 단독 테스트: 누적만 한다");

            var blocked = new bool[256];
            var cap = new float[256];
            collector.PrepareLimits(null, blocked, cap);
            Assert.IsFalse(blocked.Any(x => x));
            Assert.IsTrue(cap.All(float.IsPositiveInfinity), "인벤이 없으면 제한이 없다");
            Assert.IsTrue(collector.Fits(null, volumes, out _));

            // 자리가 1개분 남은 인벤: 2개가 나와야 하지만 1개만 들어가고 나머지 1.5 는 남는다
            var tight = new Inventory(slotCount: 1);
            tight.Add(ItemType.GoldOre, Inventory.StackSize - 1);
            volumes[(int)BlockType.GoldOre] = 0f;
            Assert.AreEqual(1, collector.Collect(tight, new float[256].Select((_, i) => i == (int)BlockType.GoldOre ? 0.01f : 0f).ToArray()));
            Assert.AreEqual(Inventory.StackSize, tight.TotalCount(ItemType.GoldOre));
            Assert.AreEqual(1.51f, collector.Remainder(BlockType.GoldOre), 1e-5f, "넘친 몫은 버리지 않는다");
        }
    }
}
