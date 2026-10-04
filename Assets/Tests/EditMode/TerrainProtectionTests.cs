using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProjectMine.Tests
{
    /// <summary>테스트용 가짜 보호 쪽 — 칸 집합을 들고 있고, 칸마다 몇 번 물었는지 센다.</summary>
    public sealed class FakeProtectionSource : IProtectionSource
    {
        public readonly HashSet<Vector3Int> Cells = new HashSet<Vector3Int>();
        public readonly Dictionary<Vector3Int, int> Calls = new Dictionary<Vector3Int, int>();
        public bool ProtectEverything;

        public FakeProtectionSource(params Vector3Int[] cells)
        {
            foreach (var c in cells) Cells.Add(c);
        }

        public bool IsCellProtected(Vector3Int cell)
        {
            Calls[cell] = Calls.TryGetValue(cell, out int n) ? n + 1 : 1;
            return ProtectEverything || Cells.Contains(cell);
        }

        public int TotalCalls => Calls.Values.Sum();
    }

    /// <summary>
    /// B-2 굴착 보호 훅(<see cref="TerrainCarver.Carve"/> 의 <c>protection</c> 인자)의 수치 검증.
    ///  - 보호 표본은 비트까지 그대로 / 나머지만 깎임 / 장부는 보호분 제외 / 보호 없음과 "아무것도 안 보호" 는 비트까지 같음
    ///  - 칸마다 한 번만 묻는다 / 티어·광석 차단·부피 상한과 조합 / 조준 표본 선택이 재질 판정과 같은 표본
    ///  - 비용: 보호 평가가 깎기 틱 비용을 눈에 띄게 늘리지 않는다
    /// 균질한 고체 상자(약한 돌)를 깎아 지형 생성의 무작위 요소가 측정에 안 섞이게 한다 (TerrainCarveTests 와 같은 무대).
    /// </summary>
    public class TerrainProtectionTests
    {
        GameObject host;
        VoxelWorld world;
        TerrainCarver carver;
        CarveResult result;

        // 구가 맵 가장자리·지표에 닿지 않는 안쪽 상자 (x,z 12~28, y -14~-2). 안은 전부 약한 돌로 채워 둔다.
        static readonly Vector3 BoxMin = new Vector3(12f, -14f, 12f);
        static readonly Vector3 BoxMax = new Vector3(28f, -2f, 28f);

        /// <summary>구 중심 — 칸 모서리(20,-8,20)에서 살짝 비껴 있어 구가 칸 4x2x4 개 쯤에 걸친다.</summary>
        static readonly Vector3 Center = new Vector3(20.1f, -7.9f, 20.15f);
        const float PickaxeRadius = 0.8f;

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

        // ── 도우미 ──

        /// <summary>표본 (i,j,k) 중심이 center 에서 지지 반지름(r+0.5) 안인가.</summary>
        static bool InSupport(int i, int j, int k, Vector3 center, float radius)
        {
            float dx = WorldSettings.SampleCenter(i) - center.x, dy = WorldSettings.SampleCenterY(j) - center.y, dz = WorldSettings.SampleCenter(k) - center.z;
            float s = radius + TerrainCarver.EdgeWidth;
            return dx * dx + dy * dy + dz * dz < s * s;
        }

        static float Distance(int i, int j, int k, Vector3 center)
        {
            float dx = WorldSettings.SampleCenter(i) - center.x, dy = WorldSettings.SampleCenterY(j) - center.y, dz = WorldSettings.SampleCenter(k) - center.z;
            return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>구가 끝까지 깎을 때 다 파는 데까지 틱을 돈다 (보호 표본이 남아도 끝난다 — 남은 건 보호 표본뿐이라 더 줄 게 없다).</summary>
        void CarveToTheEnd(Vector3 center, float radius, PickaxeTier tier, IProtectionSource protection, bool[] blocked = null, float[] cap = null)
        {
            int guard = 0;
            do { carver.Carve(world, center, radius, 5f, tier, blocked, cap, result, protection); }
            while (result.ChangedSamples > 0 && guard++ < 1000);
            world.FlushDirtyChunks();
        }

        // ── 보호 표본은 그대로, 나머지만 깎인다 ──

        [Test]
        public void 보호된_칸의_표본은_비트까지_그대로고_나머지는_구_바닥까지_깎인다()
        {
            // 구 중심(x=20.1) 오른쪽 x∈[20,21] 한 겹(세로 5칸 x 앞뒤 5칸)을 보호한다 — 구 오른쪽 반이 보호 칸에 걸친다.
            var protection = new FakeProtectionSource();
            for (int y = -10; y <= -6; y++)
            for (int z = 18; z <= 22; z++)
                protection.Cells.Add(new Vector3Int(20, y, z));
            int protectedCellCount = protection.Cells.Count;
            var before = (ushort[])world.Field.Density.Clone();
            var materialBefore = (byte[])world.Field.Material.Clone();

            CarveToTheEnd(Center, PickaxeRadius, PickaxeTier.Wood, protection);

            int protectedTouched = 0, protectedCount = 0, floorViolations = 0, outsideChanged = 0, carvedOthers = 0;
            TerrainTestHelpers.ForEachSample(Center - Vector3.one * 3f, Center + Vector3.one * 3f, (n, i, j, k) =>
            {
                bool isProtected = protection.Cells.Contains(TerrainCarver.CellOfSample(i, j, k));
                bool inSupport = InSupport(i, j, k, Center, PickaxeRadius);
                if (!inSupport)
                {
                    if (world.Field.Density[n] != before[n]) outsideChanged++;
                    return;
                }
                int floor = DensityScale.FromSignedDistance(PickaxeRadius - Distance(i, j, k, Center));
                if (isProtected)
                {
                    if (before[n] > floor && before[n] >= DensityScale.Iso) protectedCount++;
                    if (world.Field.Density[n] != before[n]) protectedTouched++;
                }
                else
                {
                    if (before[n] > floor && world.Field.Density[n] != floor) floorViolations++;   // 보호 밖은 구 바닥까지 다 내려가야 한다
                    if (world.Field.Density[n] != before[n]) carvedOthers++;
                }
            });

            Debug.Log($"[검증] 보호 훅: 보호 칸 {protectedCellCount}개(x=20 한 겹)를 낀 곡괭이 구 끝까지 깎기 — 보호 칸 안 구 안 고체 표본 {protectedCount}개 중 바뀐 것 {protectedTouched}개, " +
                      $"보호 밖에서 깎인 표본 {carvedOthers}개 (구 바닥에 못 닿은 것 {floorViolations}개), 지지 반지름 밖에서 바뀐 표본 {outsideChanged}개, 마지막 틱 ProtectedSamples {result.ProtectedSamples}");
            Assert.Greater(protectedCount, 20, "무대 전제: 구가 보호 칸에 충분히 걸쳐야 한다");
            Assert.AreEqual(0, protectedTouched, "보호 칸의 밀도가 바뀌었다");
            Assert.AreEqual(0, floorViolations, "보호 밖 표본이 구 바닥까지 안 내려갔다");
            Assert.AreEqual(0, outsideChanged);
            Assert.Greater(carvedOthers, 20);
            // 재질 바이트도 안 건드린다 (깎기는 원래 재질을 안 쓴다)
            Assert.IsTrue(materialBefore.SequenceEqual(world.Field.Material), "깎기가 재질을 바꿨다");
            Assert.AreEqual(protectedCount, result.ProtectedSamples, "마지막 틱의 ProtectedSamples 는 구 안에서 남겨 둔 보호 고체 표본 수여야 한다 (더 깎을 게 없는 틱이라 처음 수와 같다)");
        }

        [Test]
        public void 장부는_보호분을_빼고_밀도_장의_질량_감소와_같다()
        {
            var protection = new FakeProtectionSource(new Vector3Int(20, -8, 20));
            double massBefore = TerrainTestHelpers.Mass(world);
            double removedSum = 0;
            var byMat = new double[256];
            int guard = 0;
            do
            {
                carver.Carve(world, Center, PickaxeRadius, 0.4f, PickaxeTier.Wood, null, null, result, protection);
                removedSum += result.RemovedVolume;
                for (int m = 0; m < 256; m++) byMat[m] += result.VolumeByMaterial[m];
            } while (result.ChangedSamples > 0 && guard++ < 1000);

            double massDrop = massBefore - TerrainTestHelpers.Mass(world);
            Debug.Log($"[검증] 보호 훅 장부: 밀도 장 질량 감소 {massDrop:0.00000}m³ / 틱 장부 합 {removedSum:0.00000}m³ / 약한 돌 재질 합 {byMat[(int)BlockType.WeakStone]:0.00000}m³");
            Assert.AreEqual(massDrop, removedSum, 1e-3, "장부(RemovedVolume 합)가 밀도 장 질량 감소와 다르다 — 보호 표본이 장부에 섞였다");
            Assert.AreEqual(removedSum, byMat.Sum(), 1e-4, "재질별 합이 전체와 다르다");
            Assert.AreEqual(removedSum, byMat[(int)BlockType.WeakStone], 1e-4);
        }

        // ── 보호 없음 = 아무것도 안 보호 = 기존 호출 ──

        [Test]
        public void 보호가_없거나_아무것도_보호하지_않으면_결과가_비트까지_같다()
        {
            // 같은 월드를 셋 만들어 같은 틱 열을 돌린다 (인자 생략 / 명시적 null / 아무것도 안 보호하는 가짜).
            var nothing = new FakeProtectionSource();
            var worlds = new List<VoxelWorld>();
            var hosts = new List<GameObject>();
            var results = new List<List<(float removed, int changed, int carvable, int skipped, int prot, float massBefore, float massAfter)>>();
            try
            {
                for (int w = 0; w < 3; w++)
                {
                    var wd = TerrainTestHelpers.NewWorld(out var h);
                    worlds.Add(wd); hosts.Add(h);
                    TerrainTestHelpers.SolidBox(wd, BoxMin, BoxMax, BlockType.WeakStone);
                    TerrainTestHelpers.FillMaterial(wd, new Vector3(20f, -10f, 12f), new Vector3(28f, -2f, 28f), BlockType.BedrockA);   // 못 깎는 재질도 섞는다 (Skipped 경로)
                    var c = new TerrainCarver();
                    var r = new CarveResult();
                    var log = new List<(float, int, int, int, int, float, float)>();
                    for (int t = 0; t < 120; t++)
                    {
                        var p = new Vector3(18f + t * 0.06f, -7.9f, 20.15f);
                        if (w == 0) c.Carve(wd, p, PickaxeRadius, 0.35f, PickaxeTier.Wood, null, null, r);
                        else if (w == 1) c.Carve(wd, p, PickaxeRadius, 0.35f, PickaxeTier.Wood, null, null, r, null);
                        else c.Carve(wd, p, PickaxeRadius, 0.35f, PickaxeTier.Wood, null, null, r, nothing);
                        log.Add((r.RemovedVolume, r.ChangedSamples, r.CarvableSamples, r.SkippedSolidSamples, r.ProtectedSamples, r.MassBefore, r.MassAfter));
                    }
                    results.Add(log);
                }

                for (int w = 1; w < 3; w++)
                {
                    Assert.IsTrue(worlds[0].Field.Density.SequenceEqual(worlds[w].Field.Density), $"월드 {w} 의 밀도가 인자 생략 호출과 다르다");
                    for (int t = 0; t < 120; t++)
                        Assert.AreEqual(results[0][t], results[w][t], $"월드 {w} 의 {t}번째 틱 장부가 인자 생략 호출과 다르다");
                }
                Assert.IsTrue(results[0].Any(x => x.skipped > 0), "무대 전제: 못 깎는 재질이 구에 걸리는 틱이 있어야 한다");
                Assert.IsTrue(results[0].All(x => x.prot == 0), "보호가 없는데 ProtectedSamples 가 났다");
                Assert.Greater(nothing.TotalCalls, 0, "무대 전제: 가짜가 한 번은 물려야 한다");
            }
            finally { foreach (var h in hosts) Object.DestroyImmediate(h); }
        }

        [Test]
        public void 모든_칸이_보호면_아무것도_안_깎고_고체_표본_수만_센다()
        {
            var protection = new FakeProtectionSource { ProtectEverything = true };
            var before = (ushort[])world.Field.Density.Clone();

            carver.Carve(world, Center, PickaxeRadius, 5f, PickaxeTier.Wood, null, null, result, protection);

            int expected = 0;
            TerrainTestHelpers.ForEachSample(Center - Vector3.one * 3f, Center + Vector3.one * 3f, (n, i, j, k) =>
            {
                if (!InSupport(i, j, k, Center, PickaxeRadius)) return;
                int floor = DensityScale.FromSignedDistance(PickaxeRadius - Distance(i, j, k, Center));
                if (before[n] > floor && before[n] >= DensityScale.Iso) expected++;
            });
            Debug.Log($"[검증] 전부 보호: 깎인 표본 {result.ChangedSamples}, 깎을 수 있는 표본 {result.CarvableSamples}, 보호로 남긴 고체 {result.ProtectedSamples} (기대 {expected}), 못 깎는 재질로 남긴 고체 {result.SkippedSolidSamples}");
            Assert.IsTrue(before.SequenceEqual(world.Field.Density), "전부 보호인데 밀도가 바뀌었다");
            Assert.AreEqual(0, result.ChangedSamples);
            Assert.AreEqual(0, result.CarvableSamples);
            Assert.AreEqual(0f, result.RemovedVolume);
            Assert.AreEqual(0f, result.MassBefore, "보호된 표본이 진행률 질량에 섞였다");
            Assert.AreEqual(expected, result.ProtectedSamples);
            Assert.AreEqual(0, result.SkippedSolidSamples, "보호를 못 깎는 재질로 셌다");
            Assert.Greater(expected, 30);
        }

        // ── 칸마다 한 번만 묻는다 ──

        [TestCase(PickaxeTier.Wood, 0.8f)]
        [TestCase(PickaxeTier.Drill, 1.6f)]
        public void 구가_걸치는_칸을_칸마다_많아야_한_번만_묻고_상자_크기를_안_넘는다(PickaxeTier tier, float radius)
        {
            var protection = new FakeProtectionSource(new Vector3Int(20, -8, 20));
            carver.Carve(world, Center, radius, 5f, tier, null, null, result, protection);

            float support = radius + TerrainCarver.EdgeWidth;
            int boxX = Mathf.FloorToInt(Center.x + support) - Mathf.FloorToInt(Center.x - support) + 1;
            int boxY = Mathf.FloorToInt(Center.y + support) - Mathf.FloorToInt(Center.y - support) + 1;
            int boxZ = Mathf.FloorToInt(Center.z + support) - Mathf.FloorToInt(Center.z - support) + 1;
            Debug.Log($"[검증] {tier} 구(r={radius}) 한 틱의 보호 질의: 서로 다른 칸 {protection.Calls.Count}개, 총 호출 {protection.TotalCalls}회, 칸 상자 {boxX}x{boxY}x{boxZ} = {boxX * boxY * boxZ}");
            Assert.Greater(protection.Calls.Count, 0);
            Assert.IsTrue(protection.Calls.Values.All(n => n == 1), $"같은 칸을 두 번 이상 물었다: {string.Join(", ", protection.Calls.Where(kv => kv.Value > 1).Select(kv => $"{kv.Key}x{kv.Value}"))}");
            Assert.LessOrEqual(protection.Calls.Count, boxX * boxY * boxZ);
            Assert.LessOrEqual(boxX, 6, "드릴 지지 반지름(2.1m) 상자는 축마다 6칸을 안 넘는다");
            // 질의 칸은 전부 구가 걸치는 칸 상자 안이다
            foreach (var cell in protection.Calls.Keys)
            {
                Assert.GreaterOrEqual(cell.x, Mathf.FloorToInt(Center.x - support)); Assert.LessOrEqual(cell.x, Mathf.FloorToInt(Center.x + support));
                Assert.GreaterOrEqual(cell.y, Mathf.FloorToInt(Center.y - support)); Assert.LessOrEqual(cell.y, Mathf.FloorToInt(Center.y + support));
                Assert.GreaterOrEqual(cell.z, Mathf.FloorToInt(Center.z - support)); Assert.LessOrEqual(cell.z, Mathf.FloorToInt(Center.z + support));
            }
        }

        // ── 티어 · 광석 차단 · 부피 상한과 조합 ──

        [Test]
        public void 보호와_못_깎는_재질은_따로_세고_겹치는_표본은_보호로_센다()
        {
            // 구 안 위쪽 절반(y > -7.9)은 암반 A (나무 곡괭이로 못 깎음). 칸 (20,-8,20) 은 보호.
            TerrainTestHelpers.FillMaterial(world, new Vector3(12f, -7.9f, 12f), new Vector3(28f, -2f, 28f), BlockType.BedrockA);
            var protection = new FakeProtectionSource(new Vector3Int(20, -8, 20));
            var before = (ushort[])world.Field.Density.Clone();

            CarveToTheEnd(Center, PickaxeRadius, PickaxeTier.Wood, protection);

            int bedrockTouched = 0, protectedTouched = 0, skippedExpected = 0, protectedExpected = 0;
            TerrainTestHelpers.ForEachSample(Center - Vector3.one * 3f, Center + Vector3.one * 3f, (n, i, j, k) =>
            {
                if (!InSupport(i, j, k, Center, PickaxeRadius)) return;
                int floor = DensityScale.FromSignedDistance(PickaxeRadius - Distance(i, j, k, Center));
                bool above = before[n] > floor && before[n] >= DensityScale.Iso;
                bool isProtected = protection.Cells.Contains(TerrainCarver.CellOfSample(i, j, k));
                bool isBedrock = (BlockType)world.Field.Material[n] == BlockType.BedrockA;
                if (isProtected) { if (above) protectedExpected++; if (world.Field.Density[n] != before[n]) protectedTouched++; }
                else if (isBedrock) { if (above) skippedExpected++; if (world.Field.Density[n] != before[n]) bedrockTouched++; }
            });
            Debug.Log($"[검증] 보호 + 티어: 보호 {result.ProtectedSamples} (기대 {protectedExpected}) / 못 깎는 재질 {result.SkippedSolidSamples} (기대 {skippedExpected}), 바뀐 보호 {protectedTouched}, 바뀐 암반 {bedrockTouched}");
            Assert.AreEqual(0, protectedTouched);
            Assert.AreEqual(0, bedrockTouched);
            Assert.AreEqual(protectedExpected, result.ProtectedSamples, "보호 표본 수 (암반이든 아니든 보호 칸이면 보호로 센다)");
            Assert.AreEqual(skippedExpected, result.SkippedSolidSamples, "보호 밖 암반 표본 수");
            Assert.Greater(protectedExpected, 0);
            Assert.Greater(skippedExpected, 0);
        }

        [Test]
        public void 보호와_광석_차단과_부피_상한이_함께_걸려도_각자_맞는다()
        {
            // 구 안을 세 구역으로 나눈다: 구리 (보호 칸 안) / 철 (보호 밖, 차단) / 금 (보호 밖, 부피 상한).
            var protectedCell = new Vector3Int(20, -8, 20);
            var protection = new FakeProtectionSource(protectedCell);
            FillMaterialExact(new Vector3(20f, -8f, 20f), new Vector3(21f, -7f, 21f), BlockType.CopperOre);   // 보호 칸 전체가 구리
            FillMaterialExact(new Vector3(19f, -8f, 19f), new Vector3(20f, -7f, 21f), BlockType.IronOre);    // 이웃 칸이 철
            FillMaterialExact(new Vector3(19f, -9f, 19f), new Vector3(21f, -8f, 21f), BlockType.GoldOre);    // 아래 칸들이 금
            var blocked = new bool[256];
            var cap = new float[256];
            for (int m = 0; m < 256; m++) cap[m] = float.PositiveInfinity;
            blocked[(int)BlockType.IronOre] = true;
            cap[(int)BlockType.GoldOre] = 0.1f;

            var before = (ushort[])world.Field.Density.Clone();
            double copperBefore = Mass(BlockType.CopperOre), ironBefore = Mass(BlockType.IronOre), goldBefore = Mass(BlockType.GoldOre);
            double removedGold = 0, removedCopper = 0, removedIron = 0;
            int guard = 0;
            do
            {
                carver.Carve(world, Center, PickaxeRadius, 5f, PickaxeTier.Wood, blocked, cap, result, protection);
                removedGold += result.VolumeByMaterial[(int)BlockType.GoldOre];
                removedCopper += result.VolumeByMaterial[(int)BlockType.CopperOre];
                removedIron += result.VolumeByMaterial[(int)BlockType.IronOre];
                cap[(int)BlockType.GoldOre] = Mathf.Max(0f, 0.1f - (float)removedGold);   // 상한은 틱마다 남은 몫
            } while (result.ChangedSamples > 0 && guard++ < 1000);

            Debug.Log($"[검증] 보호 + 광석 차단 + 부피 상한: 구리(보호) 깎임 {removedCopper:0.0000} / 철(차단) 깎임 {removedIron:0.0000} / 금(상한 0.1) 깎임 {removedGold:0.0000}m³, 밀도 장 질량 감소 구리 {copperBefore - Mass(BlockType.CopperOre):0.0000} / 철 {ironBefore - Mass(BlockType.IronOre):0.0000} / 금 {goldBefore - Mass(BlockType.GoldOre):0.0000}");
            Assert.AreEqual(0.0, removedCopper, 1e-9, "보호 칸의 구리가 깎였다");
            Assert.AreEqual(0.0, removedIron, 1e-9, "차단된 철이 깎였다");
            Assert.LessOrEqual(removedGold, 0.1 + 1e-3, "금이 부피 상한을 넘게 깎였다");
            Assert.Greater(removedGold, 0.05, "상한 안에서는 깎여야 한다");
            Assert.AreEqual(copperBefore, Mass(BlockType.CopperOre), 1e-9);
            Assert.AreEqual(ironBefore, Mass(BlockType.IronOre), 1e-9);
            Assert.AreEqual(removedGold, goldBefore - Mass(BlockType.GoldOre), 1e-3);
            Assert.Greater(result.ProtectedSamples, 0);
        }

        /// <summary>표본 중심이 [min, max) 안인 표본의 재질만 바꾼다 (밀도는 그대로). TerrainTestHelpers.FillMaterial 은 max 쪽 경계 표본까지 포함해서 칸 경계에서 한 겹 번진다.</summary>
        void FillMaterialExact(Vector3 min, Vector3 max, BlockType mat)
        {
            const float h = WorldSettings.SampleSize;
            int i0 = Mathf.CeilToInt(min.x / h - 0.5f), i1 = Mathf.CeilToInt(max.x / h - 0.5f) - 1;
            int j0 = Mathf.CeilToInt((min.y - WorldSettings.MinY) / h - 0.5f), j1 = Mathf.CeilToInt((max.y - WorldSettings.MinY) / h - 0.5f) - 1;
            int k0 = Mathf.CeilToInt(min.z / h - 0.5f), k1 = Mathf.CeilToInt(max.z / h - 0.5f) - 1;
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
                world.Field.Material[DensityField.Index(i, j, k)] = (byte)mat;
        }

        double Mass(BlockType mat)
        {
            long sum = 0;
            byte m = (byte)mat;
            for (int n = 0; n < world.Field.Density.Length; n++)
                if (world.Field.Material[n] == m) sum += world.Field.Density[n];
            return sum * (double)DensityScale.Inverse * WorldSettings.SampleVolume;
        }

        // ── 조준 표본 선택 · 표본 ↔ 칸 ──

        [Test]
        public void 조준_표본_선택은_재질_판정과_같은_표본을_고른다()
        {
            // 지형 곳곳(지표 · 트렌치 · 광석 덩어리 주변 · 맵 가장자리)의 임의 점에서 TryNearestSolidSample 이 고른 표본의 재질이 MaterialNear 와 같아야 한다.
            var rng = new System.Random(7);
            int checkedPoints = 0, found = 0;
            for (int t = 0; t < 4000; t++)
            {
                var p = new Vector3((float)rng.NextDouble() * 66f - 1f, -(float)rng.NextDouble() * 64f + 0.4f, (float)rng.NextDouble() * 66f - 1f);
                BlockType near = world.Field.MaterialNear(p);
                bool ok = TerrainCarver.TryNearestSolidSample(world.Field, p, out int i, out int j, out int k);
                checkedPoints++;
                if (!ok) { Assert.AreEqual(BlockType.Air, near, $"고체가 없다고 했는데 MaterialNear 가 {near}: {p}"); continue; }
                found++;
                Assert.AreEqual(near, world.Field.MaterialAt(i, j, k), $"점 {p} 에서 고른 표본 ({i},{j},{k}) 의 재질이 MaterialNear 와 다르다");
                Assert.IsTrue(world.Field.IsSolidSample(i, j, k));
            }
            Debug.Log($"[검증] 조준 표본 선택: {checkedPoints}점 중 고체 표본을 고른 것 {found}점, 재질이 MaterialNear 와 전부 같다");
            Assert.Greater(found, 1000);
        }

        [Test]
        public void 표본이_속한_칸은_지지_판정이_읽는_표본_범위와_짝이_맞다()
        {
            var rng = new System.Random(11);
            for (int t = 0; t < 200; t++)
            {
                var cell = new Vector3Int(rng.Next(0, WorldSettings.SizeX), rng.Next(WorldSettings.MinY + 1, 0), rng.Next(0, WorldSettings.SizeZ));
                PlacementGround.Base(cell, out int i0, out int j0, out int k0);
                for (int dk = 0; dk < WorldSettings.SamplesPerMeter; dk++)
                for (int dj = 0; dj < WorldSettings.SamplesPerMeter; dj++)
                for (int di = 0; di < WorldSettings.SamplesPerMeter; di++)
                {
                    Assert.AreEqual(cell, TerrainCarver.CellOfSample(i0 + di, j0 + dj, k0 + dk), "칸 안 표본이 다른 칸으로 읽힌다");
                    Assert.AreEqual(cell + Vector3Int.down, TerrainCarver.CellOfSample(i0 + di, j0 - 1 - dj, k0 + dk), "아래 지지 칸 표본이 다른 칸으로 읽힌다");
                }
            }
            // 맵 밖(음수) 표본도 내림으로
            Assert.AreEqual(new Vector3Int(-1, WorldSettings.MinY - 1, -1), TerrainCarver.CellOfSample(-1, -1, -1));
            Assert.AreEqual(new Vector3Int(0, WorldSettings.MinY, 0), TerrainCarver.CellOfSample(0, 0, 0));
        }

        // ── 비용 ──

        [TestCase(PickaxeTier.Wood, 0.8f, 0.15f, "곡괭이")]
        [TestCase(PickaxeTier.Drill, 1.6f, 0.30f, "드릴")]
        public void 보호_평가가_깎기_틱_비용을_눈에_띄게_늘리지_않는다(PickaxeTier tier, float radius, float stepPerTick, string label)
        {
            // 연속_깎기_틱_비용 과 같은 경로를 "보호 없음" 과 "설치물 몇 칸을 보호하는 가짜" 로 번갈아 3라운드씩 돈다 (새 월드, 틱 200개).
            // 가짜는 해시 집합 조회라 실제 MachineYard 구현보다 싸지 않을 것이다 — 칸 질의 횟수(틱당 ≤ 125)가 비용의 전부다.
            const int ticks = 200, rounds = 3;
            var carveOnly = new[] { new List<double>(), new List<double>() };
            var total = new[] { new List<double>(), new List<double>() };
            var roundTotal = new[] { new List<double>(), new List<double>() };   // 라운드별 평균 — 다른 Unity 가 CPU 를 나눠 쓰는 라운드는 버리려고 최솟값으로 비교한다
            var calls = new List<int>();
            double speed = tier.SpeedMultiplier() * (tier == PickaxeTier.Drill ? 2f : 1f);

            for (int round = 0; round < rounds; round++)
            for (int m = 0; m < 2; m++)
            {
                var w = TerrainTestHelpers.NewWorld(out var h);
                try
                {
                    var c = new TerrainCarver();
                    var r = new CarveResult();
                    var protection = new FakeProtectionSource(new Vector3Int(8, -6, 40), new Vector3Int(12, -6, 40), new Vector3Int(30, -6, 40));
                    Vector3 p = new Vector3(4f, -5.5f, 40.3f);
                    var thisRound = new List<double>();
                    for (int t = 0; t < ticks; t++)
                    {
                        var t0 = Stopwatch.GetTimestamp();
                        c.Carve(w, p, radius, (float)(speed * 0.05), tier, null, null, r, m == 1 ? protection : null);
                        var t1 = Stopwatch.GetTimestamp();
                        w.FlushDirtyChunks();
                        var t2 = Stopwatch.GetTimestamp();
                        carveOnly[m].Add((t1 - t0) * 1000.0 / Stopwatch.Frequency);
                        total[m].Add((t2 - t0) * 1000.0 / Stopwatch.Frequency);
                        thisRound.Add((t2 - t0) * 1000.0 / Stopwatch.Frequency);
                        p.x += stepPerTick;
                        if (p.x > 60f) p.x = 4f;
                    }
                    roundTotal[m].Add(thisRound.Average());
                    if (m == 1) calls.Add(protection.TotalCalls);
                }
                finally { Object.DestroyImmediate(h); }
            }

            double carveNull = carveOnly[0].Average(), carveProt = carveOnly[1].Average();
            double totalNull = total[0].Average(), totalProt = total[1].Average();
            var sb = new StringBuilder($"[검증] {label} 깎기 틱 비용 — 보호 없음 vs 보호 평가 (각 {rounds}라운드 x {ticks}틱, 번갈아, 새 월드)\n");
            sb.AppendLine($"        깎기 계산만: 없음 평균 {carveNull:0.000}ms / 보호 평균 {carveProt:0.000}ms (차이 {carveProt - carveNull:+0.000;-0.000}ms, {(carveProt / carveNull - 1) * 100:+0.0;-0.0}%)");
            sb.AppendLine($"        깎기 + 재메쉬 + 콜라이더: 없음 평균 {totalNull:0.00} p95 {Percentile(total[0], 0.95):0.00} / 보호 평균 {totalProt:0.00} p95 {Percentile(total[1], 0.95):0.00} (차이 {(totalProt / totalNull - 1) * 100:+0.0;-0.0}%)");
            sb.AppendLine($"        라운드별 평균(깎기+재메쉬): 없음 {string.Join(" / ", roundTotal[0].Select(x => x.ToString("0.00")))}  보호 {string.Join(" / ", roundTotal[1].Select(x => x.ToString("0.00")))}  → 최솟값 비 {(roundTotal[1].Min() / roundTotal[0].Min() - 1) * 100:+0.0;-0.0}%");
            sb.AppendLine($"        틱당 보호 질의 평균 {calls.Average() / ticks:0.0}회 (한 라운드 {ticks}틱 합 {calls[0]})");
            Debug.Log(sb.ToString());

            // 라운드 평균의 최솟값끼리 비교한다 (병렬 Unity 의 잡음이 한쪽에 몰려도 안 흔들리게). 여유 0.25ms 는 측정 해상도다.
            Assert.Less(roundTotal[1].Min(), roundTotal[0].Min() * 1.10 + 0.25, $"{label}: 보호 평가가 깎기 틱 비용(깎기+재메쉬)을 10% 넘게 늘렸다");
            Assert.Less(Percentile(total[1], 0.95), 16.67, $"{label}: 보호 평가를 켠 95% 틱이 프레임 예산을 넘는다");
        }

        static double Percentile(List<double> values, double p)
        {
            var s = values.OrderBy(x => x).ToArray();
            return s[Mathf.Clamp(Mathf.CeilToInt((float)(p * s.Length)) - 1, 0, s.Length - 1)];
        }
    }
}
