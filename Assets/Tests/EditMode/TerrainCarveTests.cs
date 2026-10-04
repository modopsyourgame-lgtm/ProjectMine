using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-1 구 깎기(<see cref="TerrainCarver"/>)의 수치 검증.
    ///  - 구 모양과 반지름 / 깎인 부피 (= 배율 / 경도 m³/s) / 티어 부족 재질 불변 / 구가 걸친 재질 처리 /
    ///    광석 부피 회계 / 인벤 가득 · 부피 상한 / 바닥 암반 불변.
    /// 지형 생성의 무작위 요소(광석 덩어리)가 측정에 섞이지 않게, 깎을 자리를 "균질한 고체 상자" 로 바꿔 놓고 잰다.
    /// </summary>
    public class TerrainCarveTests
    {
        GameObject host;
        VoxelWorld world;
        TerrainCarver carver;
        CarveResult result;

        // 구가 맵 가장자리·지표에 닿지 않는 안쪽 상자 (x,z 12~28, y -14~-2). 안은 전부 약한 돌로 채워 둔다.
        static readonly Vector3 BoxMin = new Vector3(12f, -14f, 12f);
        static readonly Vector3 BoxMax = new Vector3(28f, -2f, 28f);
        static readonly Vector3 Center = new Vector3(20f, -8f, 20f);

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

        // ── 모양 ──

        [TestCase(0.8f, PickaxeTier.Wood, "곡괭이")]
        [TestCase(1.6f, PickaxeTier.Drill, "드릴")]
        public void 구_안만_깎이고_충분히_깎으면_구가_통째로_빈다(float radius, PickaxeTier tier, string label)
        {
            var before = (ushort[])world.Field.Density.Clone();

            int guard = 0;
            do { carver.Carve(world, Center, radius, 5f, tier, null, null, result); }
            while (result.ChangedSamples > 0 && guard++ < 1000);
            world.FlushDirtyChunks();

            // 구는 "표면 ±0.5m 의 밀도 기울기" 를 가진다: 중심에서 r-0.5 안쪽 표본은 0 까지, r+0.5 밖은 안 건드린다.
            // 그 사이 표본은 바닥(0.5+(d-r))까지만 내려가 밀도 0.5 를 지나는 면이 정확히 반지름 r 인 구면이 된다.
            int outsideChanged = 0, coreRemaining = 0, coreTotal = 0, floorViolations = 0;
            TerrainTestHelpers.ForEachSample(Center - Vector3.one * (radius + 1.5f), Center + Vector3.one * (radius + 1.5f), (n, i, j, k) =>
            {
                float dx = WorldSettings.SampleCenter(i) - Center.x, dy = WorldSettings.SampleCenterY(j) - Center.y, dz = WorldSettings.SampleCenter(k) - Center.z;
                float d = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                if (d >= radius + TerrainCarver.EdgeWidth) { if (world.Field.Density[n] != before[n]) outsideChanged++; return; }
                int floor = DensityScale.FromSignedDistance(radius - d);
                if (before[n] > floor && world.Field.Density[n] != floor) floorViolations++;   // 다 깎았으면 바닥에 정확히 닿아 있어야 한다
                if (d < radius - TerrainCarver.EdgeWidth) { coreTotal++; if (world.Field.Density[n] != 0) coreRemaining++; }
            });

            Debug.Log($"[검증] {label} 구(반지름 {radius}m) 끝까지 깎기: 구 중심부(r-0.5 안쪽) 표본 {coreTotal}개 중 남은 것 {coreRemaining}개, " +
                      $"지지 반지름(r+0.5) 밖에서 바뀐 표본 {outsideChanged}개, 바닥에 못 닿은 표본 {floorViolations}개, {guard}틱");
            Assert.AreEqual(0, outsideChanged, "지지 반지름 밖의 표본이 바뀌었다");
            Assert.AreEqual(0, coreRemaining, "다 깎았는데 구 중심부에 밀도가 남은 표본이 있다");
            Assert.AreEqual(0, floorViolations, "다 깎았는데 구 바닥(0.5+(d-r))에 닿지 않은 표본이 있다");

            // 굴 벽까지의 거리가 반지름과 **같다** — 표본 격자에 대한 구 중심의 위치와 무관하게 (표본 간격 0.5 에 반지름 0.8 이어도).
            foreach (var dir in new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back,
                                        new Vector3(1, 1, 0).normalized, new Vector3(1, -1, 1).normalized })
            {
                Assert.IsTrue(VoxelRaycast.Raycast(world, Center, dir, radius + 2f, out var hit));
                Assert.AreEqual(radius, hit.Distance, 0.1f, $"{label} {dir} 방향 벽 거리");
            }
        }

        [Test]
        public void 구의_크기는_표본_격자와_구_중심의_어긋남에_흔들리지_않는다()
        {
            // 중심을 표본 모서리(8개 표본 공유점)·표본 중심·그 사이에 놓고 곡괭이 구(0.8m)를 끝까지 깎아 파인 부피를 비교한다.
            // 구의 부피 4/3·π·0.8³ = 2.14m³ 에서 벗어나지 않아야 한다 (옛 표본 집합 방식은 1.0m³ ~ 2.4m³ 로 흔들렸다).
            // "파인 부피" = 보간 밀도가 0.5 미만인 부피(눈에 보이는 구멍) — 0.1m 격자로 적분한다.
            // 깎인 **질량**(밀도 합)은 이보다 크다: 벽 가장자리의 밀도 경사(±0.5m)가 구면 바깥쪽에서 면적이 더 넓어 곡률 몫이 남는다
            // (이론: 구 부피 + 1.05·r m³. 구덩이 하나 r=0.8 이면 +39%, 터널은 +13%). 광석·시간 계산은 질량 기준이다.
            double sphere = 4.0 / 3.0 * System.Math.PI * 0.8 * 0.8 * 0.8;
            var radii = new System.Collections.Generic.List<double>();
            var sb = new StringBuilder($"[검증] 곡괭이 구(r=0.8, 이론 부피 {sphere:0.00}m³) — 구 중심의 표본 격자 위치별 파인 부피(보간 밀도<0.5) / 깎인 질량\n");
            foreach (var center in new[]
            {
                new Vector3(20f, -8f, 20f),        // 표본 모서리 (8개 표본이 공유)
                new Vector3(20.25f, -7.75f, 20.25f), // 표본 중심
                new Vector3(20.25f, -8f, 20f),     // 변의 중간
                new Vector3(20.13f, -8.21f, 20.37f),
            })
            {
                double before = TerrainTestHelpers.Mass(world);
                int guard = 0;
                do { carver.Carve(world, center, 0.8f, 5f, PickaxeTier.Wood, null, null, result); } while (result.ChangedSamples > 0 && guard++ < 100);
                double mass = before - TerrainTestHelpers.Mass(world);
                double cavity = CavityVolume(center, 1.6f);
                // 눈에 보이는 구멍을 같은 부피의 구로 환산한 반지름. 0.5m 격자의 삼선형 보간은 반지름 0.8m 구를 약간 작게 그린다(실측 -5~-7%).
                double effective = System.Math.Pow(cavity * 3.0 / (4.0 * System.Math.PI), 1.0 / 3.0);
                radii.Add(effective);
                sb.AppendLine($"        중심 {center}: 파인 부피 {cavity:0.000}m³ (이론 대비 {cavity / sphere * 100:0.0}%, 환산 반지름 {effective:0.000}m), 깎인 질량 {mass:0.000}m³ (이론 구 부피 + 1.05r = {sphere + 1.047 * 0.8:0.000})");
                Assert.AreEqual(0.8, effective, 0.07, $"중심 {center}: 파인 구멍의 환산 반지름이 0.8m 와 다르다");
                Assert.AreEqual(sphere + 1.047 * 0.8, mass, 0.35, $"중심 {center}: 깎인 질량");
                TerrainTestHelpers.SolidBox(world, BoxMin, BoxMax, BlockType.WeakStone);   // 다음 측정을 위해 되돌린다
            }
            Debug.Log(sb.ToString());
            // 격자와의 어긋남에 따른 흔들림 자체(옛 표본 집합 방식은 환산 반지름이 0.62~0.83 으로 흔들렸다)는 훨씬 작아야 한다.
            Assert.Less(radii.Max() - radii.Min(), 0.06, "구 중심의 격자 위치에 따라 구멍 크기가 흔들린다");
        }

        /// <summary>center 둘레 한 변 2*half 인 상자를 0.1m 격자로 훑어 보간 밀도가 0.5 미만인 부피(m³).</summary>
        double CavityVolume(Vector3 center, float half)
        {
            const float step = 0.1f;
            int count = 0;
            for (float z = -half + step * 0.5f; z < half; z += step)
            for (float y = -half + step * 0.5f; y < half; y += step)
            for (float x = -half + step * 0.5f; x < half; x += step)
                if (world.Field.Sample(center + new Vector3(x, y, z)) < 0.5f) count++;
            return count * (double)step * step * step;
        }

        // ── 부피 (배율 / 경도) ──

        [TestCase(BlockType.Dirt, 0.5f)]
        [TestCase(BlockType.WeakStone, 1.2f)]
        [TestCase(BlockType.HardStone, 2.5f)]
        [TestCase(BlockType.DeepStone, 4f)]
        [TestCase(BlockType.Quartzite, 8f)]
        [TestCase(BlockType.AbyssalStone, 12f)]
        public void 깎인_부피는_작업량_나누기_경도다(BlockType material, float hardness)
        {
            TerrainTestHelpers.SolidBox(world, BoxMin, BoxMax, material);
            Assert.AreEqual(hardness, BlockDatabase.Hardness(material), 1e-6f, "경도 표가 바뀌었다");

            // 나무 곡괭이로 1초에 0.3m³ 를 깎을 작업량을 20틱에 나눠 준다 → 깎인 부피가 0.3m³ 여야 한다.
            const float expected = 0.3f;
            const int ticks = 20;
            double removed = 0;
            for (int t = 0; t < ticks; t++)
            {
                carver.Carve(world, Center, 0.8f, expected * hardness / ticks, PickaxeTier.Wood, null, null, result);
                removed += result.RemovedVolume;
            }
            Debug.Log($"[검증] {material}(경도 {hardness}): 작업량으로 {expected}m³ 어치 → 실제 깎인 부피 {removed:0.0000}m³ (오차 {(removed / expected - 1) * 100:+0.00;-0.00}%)");
            Assert.AreEqual(expected, removed, expected * 0.03, "깎인 부피가 작업량/경도와 다르다");
        }

        [TestCase(PickaxeTier.Wood, 0.8f, 1f)]
        [TestCase(PickaxeTier.Iron, 0.8f, 2f)]
        [TestCase(PickaxeTier.Steel, 0.8f, 4f)]
        [TestCase(PickaxeTier.Drill, 1.6f, 16f)]   // 드릴 속도 8x 에 옛 세로 두 칸 규칙의 실효 2배를 이월(PlayerMiner.drillRateBonus)
        public void 도구별_깎는_속도는_배율_나누기_경도_m3_매초다(PickaxeTier tier, float radius, float speed)
        {
            // 약한 돌(경도 1.2): 초당 speed/1.2 m³ — 반 초 동안 깎아 본다 (구가 바닥나지 않는 길이).
            const float dt = 0.05f;
            const int ticks = 10;
            double removed = 0;
            for (int t = 0; t < ticks; t++)
            {
                carver.Carve(world, Center, radius, speed * dt, tier, null, null, result);
                removed += result.RemovedVolume;
            }
            double rate = removed / (ticks * dt);
            double expected = speed / BlockDatabase.Hardness(BlockType.WeakStone);
            Debug.Log($"[검증] {tier}(반지름 {radius}m, 속도 {speed}x): 약한 돌 {rate:0.000} m³/s (기대 {expected:0.000}, 오차 {(rate / expected - 1) * 100:+0.0;-0.0}%)");
            Assert.AreEqual(expected, rate, expected * 0.03);
        }

        [Test]
        public void 단단한_재질이_섞이면_그만큼_느려진다()
        {
            // 위쪽 절반은 흙(0.5), 아래쪽 절반은 단단한 돌(2.5). 같은 틱에서 흙 표본이 단단한 돌 표본보다 경도 비(5배)만큼 더 줄어야 한다.
            TerrainTestHelpers.SolidBox(world, new Vector3(12, -8f, 12), BoxMax, BlockType.Dirt);
            TerrainTestHelpers.SolidBox(world, BoxMin, new Vector3(28, -8.01f, 28), BlockType.HardStone);

            carver.Carve(world, Center, 1.6f, 0.2f, PickaxeTier.Wood, null, null, result);
            double dirt = result.VolumeByMaterial[(int)BlockType.Dirt];
            double hard = result.VolumeByMaterial[(int)BlockType.HardStone];
            Debug.Log($"[검증] 한 틱: 흙 {dirt:0.0000}m³ / 단단한 돌 {hard:0.0000}m³ (경도 비 5 → 부피 비 {dirt / hard:0.00})");
            Assert.Greater(dirt, hard * 4f, "흙이 단단한 돌보다 경도 비만큼 더 깎여야 한다");
            Assert.Less(dirt, hard * 6f);
        }

        // ── 티어 / 걸침 / 바닥 ──

        [TestCase(BlockType.BedrockA, PickaxeTier.Wood, false)]
        [TestCase(BlockType.BedrockA, PickaxeTier.Iron, true)]
        [TestCase(BlockType.BedrockB, PickaxeTier.Iron, false)]
        [TestCase(BlockType.BedrockB, PickaxeTier.Steel, true)]
        [TestCase(BlockType.BedrockC, PickaxeTier.Steel, false)]
        [TestCase(BlockType.BedrockC, PickaxeTier.Drill, true)]
        [TestCase(BlockType.BedrockBottom, PickaxeTier.Drill, false)]
        [TestCase(BlockType.CopperVein, PickaxeTier.Drill, false)]
        [TestCase(BlockType.DiamondVein, PickaxeTier.Drill, false)]
        public void 티어가_모자란_재질은_깎이지_않는다(BlockType material, PickaxeTier tier, bool carvable)
        {
            TerrainTestHelpers.SolidBox(world, BoxMin, BoxMax, material);
            var before = (ushort[])world.Field.Density.Clone();

            float radius = tier == PickaxeTier.Drill ? 1.6f : 0.8f;
            int changed = 0;
            for (int t = 0; t < 30; t++)
            {
                carver.Carve(world, Center, radius, 3f, tier, null, null, result);
                changed += result.ChangedSamples;
            }

            Debug.Log($"[검증] {material} 를 {tier} 로 30틱: 바뀐 표본 {changed}개 → {(carvable ? "깎임" : "안 깎임")}");
            if (carvable) Assert.Greater(changed, 0, $"{tier} 로 {material} 가 깎여야 한다");
            else
            {
                Assert.AreEqual(0, changed, $"{tier} 로는 {material} 를 깎을 수 없다");
                for (int n = 0; n < before.Length; n++)
                    if (world.Field.Density[n] != before[n]) Assert.Fail("밀도가 바뀌었다");
                Assert.Greater(result.SkippedSolidSamples, 0, "구 안에 못 깎은 고체 표본이 있었다고 알려야 한다");
            }
        }

        [Test]
        public void 구가_암반층에_걸치면_깎을_수_있는_쪽만_깎고_암반은_평평하게_남는다()
        {
            // 위쪽(y>-8)은 약한 돌, 아래쪽은 암반층 A. 나무 곡괭이는 암반 A 를 못 깎는다.
            TerrainTestHelpers.SolidBox(world, new Vector3(12, -8f, 12), BoxMax, BlockType.WeakStone);
            TerrainTestHelpers.SolidBox(world, BoxMin, new Vector3(28, -8.01f, 28), BlockType.BedrockA);
            var before = (ushort[])world.Field.Density.Clone();

            for (int t = 0; t < 80; t++) carver.Carve(world, Center, 1.6f, 3f, PickaxeTier.Wood, null, null, result);

            int bedrockChanged = 0, stoneChanged = 0;
            TerrainTestHelpers.ForEachSample(BoxMin, BoxMax, (n, i, j, k) =>
            {
                if (world.Field.Density[n] == before[n]) return;
                if ((BlockType)world.Field.Material[n] == BlockType.BedrockA) bedrockChanged++; else stoneChanged++;
            });
            Debug.Log($"[검증] 약한 돌/암반 A 경계에서 나무 곡괭이 구 깎기: 약한 돌 {stoneChanged}개 깎임, 암반 A {bedrockChanged}개 깎임");
            Assert.Greater(stoneChanged, 20, "깎을 수 있는 쪽이 안 깎였다");
            Assert.AreEqual(0, bedrockChanged, "암반층이 깎였다");

            // 철 곡괭이는 둘 다 깎는다
            int ironBedrock = 0;
            for (int t = 0; t < 80; t++) { carver.Carve(world, Center, 1.6f, 3f, PickaxeTier.Iron, null, null, result); }
            TerrainTestHelpers.ForEachSample(BoxMin, BoxMax, (n, i, j, k) =>
            {
                if ((BlockType)world.Field.Material[n] == BlockType.BedrockA && world.Field.Density[n] != before[n]) ironBedrock++;
            });
            Assert.Greater(ironBedrock, 20, "철 곡괭이는 암반 A 도 깎아야 한다");
        }

        [Test]
        public void 맵_바닥_암반은_드릴로도_깎이지_않는다()
        {
            // 맨 아래 2m(깊이 62~63) 가 지형 생성 그대로(파괴 불가). 그 위 깊이 61 에서 드릴로 아래를 향해 깎는다.
            var before = (ushort[])world.Field.Density.Clone();
            var p = new Vector3(40f, -62f, 40f);
            for (int t = 0; t < 120; t++) carver.Carve(world, p, 1.6f, 6f, PickaxeTier.Drill, null, null, result);
            world.FlushDirtyChunks();

            int bottomChanged = 0, aboveChanged = 0;
            for (int j = 0; j < DensityField.SY; j++)
            {
                int depth = TerrainGenerator.DepthOfLayer(j);
                for (int k = 70; k < 90; k++)
                for (int i = 70; i < 90; i++)
                {
                    int n = DensityField.Index(i, j, k);
                    if (world.Field.Density[n] == before[n]) continue;
                    if (depth >= WorldSettings.BedrockBottomDepth) bottomChanged++; else aboveChanged++;
                }
            }
            Debug.Log($"[검증] 깊이 62 경계에서 드릴 구 120틱: 바닥 암반 바뀐 표본 {bottomChanged}개, 그 위 {aboveChanged}개");
            Assert.AreEqual(0, bottomChanged, "맵 바닥 암반이 깎였다");
            Assert.Greater(aboveChanged, 0, "그 위(심연암)는 깎여야 한다 — 테스트가 의미 있으려면");
            Assert.AreEqual(BlockType.BedrockBottom, world.Field.MaterialAt(80, 0, 80));
        }

        // ── 광석 회계 ──

        /// <summary>약한 돌 상자 한가운데에 광석 3x3x3 표본(1.5m 정육면체 = 3.375m³)을 박는다.</summary>
        void PlantOre(BlockType ore, Vector3 lumpMin, Vector3 lumpMax) => TerrainTestHelpers.FillMaterial(world, lumpMin, lumpMax, ore);

        [Test]
        public void 광석_재질을_깎은_부피가_덩어리_부피와_같다()
        {
            // 중심 표본 인덱스 근처에 정확히 27개 표본짜리 광석을 박는다.
            int ci = WorldSettings.SampleIndexOf(Center.x), cj = WorldSettings.SampleIndexOfY(Center.y), ck = WorldSettings.SampleIndexOf(Center.z);
            int count = 0;
            for (int j = cj - 1; j <= cj + 1; j++)
            for (int k = ck - 1; k <= ck + 1; k++)
            for (int i = ci - 1; i <= ci + 1; i++) { world.Field.Material[DensityField.Index(i, j, k)] = (byte)BlockType.IronOre; count++; }
            Assert.AreEqual(27, count);

            // 구가 덩어리를 통째로 덮게(덩어리 모서리 표본까지 1.30m — 구 바닥이 0 이 되는 r-0.5 보다 안쪽이어야 한다) 반지름 3m 로 끝까지 깎는다.
            double iron = 0, other = 0;
            int guard = 0;
            do
            {
                carver.Carve(world, Center, 3f, 6f, PickaxeTier.Drill, null, null, result);
                iron += result.VolumeByMaterial[(int)BlockType.IronOre];
                other += result.RemovedVolume - result.VolumeByMaterial[(int)BlockType.IronOre];
            } while (result.ChangedSamples > 0 && guard++ < 1000);

            double expected = 27 * WorldSettings.SampleVolume;
            Debug.Log($"[검증] 철 광석 표본 27개(= {expected:0.000}m³) 를 끝까지 깎음: 광석 재질 부피 {iron:0.0000}m³, 나머지 모암 {other:0.00}m³");
            Assert.AreEqual(expected, iron, 1e-3, "광석 재질로 깎인 부피가 덩어리 부피와 다르다 — 이 값이 곧 얻는 광석 개수(1m³당 1개)다");
        }

        [Test]
        public void 인벤이_가득_찬_광석_종류는_구_안에_있어도_깎이지_않고_돌은_깎인다()
        {
            int ci = WorldSettings.SampleIndexOf(Center.x), cj = WorldSettings.SampleIndexOfY(Center.y), ck = WorldSettings.SampleIndexOf(Center.z);
            for (int j = cj - 1; j <= cj + 1; j++)
            for (int k = ck - 1; k <= ck + 1; k++)
            for (int i = ci - 1; i <= ci + 1; i++) world.Field.Material[DensityField.Index(i, j, k)] = (byte)BlockType.IronOre;

            var blocked = new bool[256];
            blocked[(int)BlockType.IronOre] = true;

            for (int t = 0; t < 100; t++) carver.Carve(world, Center, 1.6f, 6f, PickaxeTier.Drill, blocked, null, result);

            int ironChanged = 0, stoneRemoved = 0;
            TerrainTestHelpers.ForEachSample(BoxMin, BoxMax, (n, i, j, k) =>
            {
                var m = (BlockType)world.Field.Material[n];
                if (m == BlockType.IronOre && world.Field.Density[n] != DensityScale.Full) ironChanged++;
                if (m == BlockType.WeakStone && world.Field.Density[n] < DensityScale.Iso) stoneRemoved++;   // 구멍(밀도 0.5 미만)이 된 돌 표본
            });
            Debug.Log($"[검증] 철 가득(차단) 상태: 철 광석 표본 바뀐 것 {ironChanged}개, 약한 돌 다 깎인 것 {stoneRemoved}개");
            Assert.AreEqual(0, ironChanged, "차단된 광석이 깎였다");
            Assert.Greater(stoneRemoved, 50, "돌은 계속 깎여야 한다 (옛 규칙: 가득 차도 돌은 판다)");
        }

        [Test]
        public void 광석_부피_상한이_한_틱의_광석_양을_막는다()
        {
            int ci = WorldSettings.SampleIndexOf(Center.x), cj = WorldSettings.SampleIndexOfY(Center.y), ck = WorldSettings.SampleIndexOf(Center.z);
            for (int j = cj - 2; j <= cj + 2; j++)
            for (int k = ck - 2; k <= ck + 2; k++)
            for (int i = ci - 2; i <= ci + 2; i++) world.Field.Material[DensityField.Index(i, j, k)] = (byte)BlockType.GoldOre;

            var cap = new float[256];
            for (int m = 0; m < cap.Length; m++) cap[m] = float.PositiveInfinity;
            cap[(int)BlockType.GoldOre] = 0.25f;

            carver.Carve(world, Center, 1.6f, 50f, PickaxeTier.Drill, null, cap, result);   // 일부러 아주 큰 작업량
            Debug.Log($"[검증] 금 부피 상한 0.25m³, 작업량 50: 금으로 깎인 부피 {result.VolumeByMaterial[(int)BlockType.GoldOre]:0.0000}m³");
            Assert.LessOrEqual(result.VolumeByMaterial[(int)BlockType.GoldOre], 0.25f + 1e-3f);
            Assert.Greater(result.VolumeByMaterial[(int)BlockType.GoldOre], 0.05f, "상한까지는 깎여야 한다");
        }

        // ── 기타 ──

        [Test]
        public void 깎기는_결정론적이다()
        {
            for (int t = 0; t < 25; t++) carver.Carve(world, Center, 1.0f, 1.3f, PickaxeTier.Wood, null, null, result);
            var a = (ushort[])world.Field.Density.Clone();

            var other = TerrainTestHelpers.NewWorld(out var otherHost);
            try
            {
                TerrainTestHelpers.SolidBox(other, BoxMin, BoxMax, BlockType.WeakStone);
                var c2 = new TerrainCarver();
                var r2 = new CarveResult();
                for (int t = 0; t < 25; t++) c2.Carve(other, Center, 1.0f, 1.3f, PickaxeTier.Wood, null, null, r2);
                CollectionAssert.AreEqual(a, other.Field.Density, "같은 입력인데 결과가 다르다");
            }
            finally { Object.DestroyImmediate(otherHost); }
        }

        [Test]
        public void 지표면을_깎으면_표면이_둥글게_파인다_측정치를_출력한다()
        {
            // 평평한 지표(흙) 위 한 점에 곡괭이 구. 파인 모양을 눈금으로 읽는다 (스크린샷이 없어도 형태를 숫자로 본다).
            var carver2 = new TerrainCarver();
            Vector3 p = new Vector3(40.3f, 0f, 40.3f);
            for (int t = 0; t < 200; t++) carver2.Carve(world, p, 0.8f, 0.3f, PickaxeTier.Wood, null, null, result);
            world.FlushDirtyChunks();

            var sb = new StringBuilder("[검증] 곡괭이(r=0.8) 지표 파기 단면 — 중심에서 x 방향 거리별 표면 높이\n");
            float depthAtCenter = TerrainTestHelpers.SurfaceY(world, p.x, p.z);
            for (float dx = 0f; dx <= 1.2f; dx += 0.2f)
                sb.AppendLine($"        dx={dx:0.0}  표면 y = {TerrainTestHelpers.SurfaceY(world, p.x + dx, p.z):0.00}");
            Debug.Log(sb.ToString());

            Assert.Less(depthAtCenter, -0.55f, "중심이 충분히 파여야 한다");
            Assert.Greater(depthAtCenter, -1.15f, "구 반지름(0.8)에 표본 반 칸(0.25)을 더한 것 이상으로 파이면 안 된다");
            Assert.AreEqual(0f, TerrainTestHelpers.SurfaceY(world, p.x + 1.5f, p.z), 0.01f, "구 밖 지표는 그대로");
        }

        // ── 굴착 보호 훅의 기본값 (본격적인 검증은 TerrainProtectionTests) ──

        [Test]
        public void 보호_인자를_안_주면_ProtectedSamples_는_0이고_Clear_가_지운다()
        {
            carver.Carve(world, Center, 0.8f, 5f, PickaxeTier.Wood, null, null, result);
            Assert.Greater(result.ChangedSamples, 0);
            Assert.AreEqual(0, result.ProtectedSamples, "보호가 없는데 보호로 센 표본이 있다");

            result.ProtectedSamples = 7;
            result.Clear();
            Assert.AreEqual(0, result.ProtectedSamples, "CarveResult.Clear 가 ProtectedSamples 를 안 지운다");
        }
    }
}
