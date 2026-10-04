using System.Collections.Generic;
using NUnit.Framework;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// <see cref="CellStage"/> (테스트 무대 도우미, TestSupport 어셈블리)의 계약. 칸 정렬(표본 8개), 맵 밖 규약, 지표층 함정, 방/바닥/계단이 만드는 정수 평면,
    /// 비평탄 변형이 내는 바닥 높이와 PlacementGround 판정, 그리고 독립 오라클 <see cref="CellStage.FloorHeights"/> 가 production 의 평평함 계산과 일치하는지.
    ///
    /// 이 클래스는 **호환 층(VoxelWorld.GetBlock/SetBlock)을 쓰지 않는다** — 호환 층이 사라져도 그대로 남는다.
    /// 옛 SetBlock/GetBlock 과의 표본 단위 동등성은 CellStageLegacyEquivalenceTests 가 따로 증명한다(호환 층이 살아 있는 동안만 가능한 검증).
    /// 월드는 클래스 전체가 하나를 공유하고 테스트마다 처음 상태로 되돌린다(생성+메쉬가 테스트마다 0.4초씩 들지 않게).
    /// </summary>
    public class CellStageTests
    {
        GameObject host;
        VoxelWorld world;
        DensityField pristine;
        DensityField F => world.Field;

        static readonly Vector3Int Site = new Vector3Int(20, -8, 20);   // 자연 지층 한가운데

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            world = TerrainTestHelpers.NewWorld(out host);
            pristine = new DensityField();
            pristine.CopyFrom(world.Field);
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        [SetUp]
        public void Reset() => world.Field.CopyFrom(pristine);

        /// <summary>현재 밀도와 처음 상태가 다른 표본 수.</summary>
        int ChangedDensitySamples()
        {
            int changed = 0;
            for (int n = 0; n < F.Density.Length; n++)
                if (F.Density[n] != pristine.Density[n]) changed++;
            return changed;
        }

        static bool SameArray<T>(T[] a, T[] b) where T : struct, System.IEquatable<T>
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (!a[i].Equals(b[i])) return false;
            return true;
        }

        static int ChangedSamplesOutside(DensityField a, DensityField b, Vector3Int cell)
        {
            int n = WorldSettings.SamplesPerMeter;
            int i0 = cell.x * n, j0 = (cell.y - WorldSettings.MinY) * n, k0 = cell.z * n;
            int outside = 0;
            for (int j = 0; j < DensityField.SY; j++)
            for (int k = 0; k < DensityField.SZ; k++)
            for (int i = 0; i < DensityField.SX; i++)
            {
                bool inside = i >= i0 && i < i0 + n && j >= j0 && j < j0 + n && k >= k0 && k < k0 + n;
                if (inside) continue;
                int idx = DensityField.Index(i, j, k);
                if (a.Density[idx] != b.Density[idx] || a.Material[idx] != b.Material[idx]) outside++;
            }
            return outside;
        }

        // ── 칸 ↔ 표본 정렬 ──

        [Test]
        public void ClearCell_은_그_칸의_표본_SamplesPerMeter_세제곱개만_바꾼다()
        {
            int perCell = WorldSettings.SamplesPerMeter * WorldSettings.SamplesPerMeter * WorldSettings.SamplesPerMeter;

            Assert.IsTrue(CellStage.ClearCell(world, Site));

            Assert.AreEqual(perCell, ChangedDensitySamples(), "칸 하나가 표본 정확히 SamplesPerMeter^3 개여야 한다");
            Assert.AreEqual(0, ChangedSamplesOutside(F, pristine, Site), "칸 밖 표본이 바뀌었다");
            Assert.AreEqual(0.0, CellStage.CellMass(world, Site), 1e-12);
            Assert.AreEqual(1.0, CellStage.CellMass(world, Site + Vector3Int.up), 1e-12, "위 칸은 그대로 꽉 차 있어야 한다");
            Debug.Log($"[검증] ClearCell {Site}: 바뀐 표본 {perCell}개, 칸 밖 변화 0, 칸 질량 {CellStage.CellMass(world, Site)}");
        }

        [Test]
        public void ClearCell_은_바뀐_게_있을_때만_true_이고_재질은_건드리지_않는다()
        {
            Assert.IsTrue(CellStage.ClearCell(world, Site));
            Assert.IsFalse(CellStage.ClearCell(world, Site), "이미 빈 칸을 또 비웠는데 true");
            Assert.IsTrue(SameArray(F.Material, pristine.Material), "ClearCell 이 재질을 건드렸다");
        }

        [Test]
        public void 맵_밖_칸은_쓰지_않고_false()
        {
            foreach (var c in new[]
            {
                new Vector3Int(20, 0, 20), new Vector3Int(20, -65, 20),
                new Vector3Int(-1, -8, 20), new Vector3Int(64, -8, 20), new Vector3Int(20, -8, -1), new Vector3Int(20, -8, 64),
            })
            {
                Assert.IsFalse(CellStage.ClearCell(world, c), $"{c}: 맵 밖인데 ClearCell 이 true");
                Assert.IsFalse(CellStage.FillCell(world, c, BlockType.Quartzite), $"{c}: 맵 밖인데 FillCell 이 true");
                Assert.IsFalse(CellStage.SurfaceFill(world, c, BlockType.Quartzite), $"{c}: 맵 밖인데 SurfaceFill 이 true");
                Assert.AreEqual(BlockType.Air, CellStage.TypeOf(world, c));
                Assert.AreEqual(0.0, CellStage.CellMass(world, c));
            }
            Assert.AreEqual(0, ChangedDensitySamples(), "맵 밖 칸 쓰기가 맵 안 표본을 바꿨다");
        }

        [Test]
        public void FillCell_은_Full_과_재질을_쓴다()
        {
            CellStage.ClearCell(world, Site);
            Assert.IsTrue(CellStage.FillCell(world, Site, BlockType.Quartzite));
            Assert.IsFalse(CellStage.FillCell(world, Site, BlockType.Quartzite), "같은 걸 또 채우면 false");

            int n = WorldSettings.SamplesPerMeter;
            int i0 = Site.x * n, j0 = (Site.y - WorldSettings.MinY) * n, k0 = Site.z * n;
            for (int dk = 0; dk < n; dk++)
            for (int dj = 0; dj < n; dj++)
            for (int di = 0; di < n; di++)
            {
                int idx = DensityField.Index(i0 + di, j0 + dj, k0 + dk);
                Assert.AreEqual(DensityScale.Full, F.Density[idx]);
                Assert.AreEqual((byte)BlockType.Quartzite, F.Material[idx]);
            }
            Assert.AreEqual(BlockType.Quartzite, CellStage.TypeOf(world, Site));
            Assert.IsTrue(CellStage.IsSolid(world, Site));
        }

        [Test]
        public void ClearColumn_은_칸과_위_칸을_비우고_지표_위_칸은_건너뛴다()
        {
            var c = new Vector3Int(20, -9, 20);
            Assert.IsTrue(CellStage.ClearColumn(world, c));
            Assert.AreEqual(0.0, CellStage.CellMass(world, c), 1e-12);
            Assert.AreEqual(0.0, CellStage.CellMass(world, c + Vector3Int.up), 1e-12);
            Assert.AreEqual(1.0, CellStage.CellMass(world, c + Vector3Int.down), 1e-12, "아래 칸은 그대로");
            Assert.AreEqual(1.0, CellStage.CellMass(world, c + Vector3Int.up * 2), 1e-12, "height=2 라서 둘째 위 칸은 그대로");

            // 지표 칸 + 맵 밖 위 칸: 예외 없이 맵 안쪽만 비운다 (AimRig.AimAtFloor 가 광산 윗면에서 이렇게 부른다)
            var surface = new Vector3Int(30, -1, 30);
            Assert.IsTrue(CellStage.ClearColumn(world, surface));
            Assert.AreEqual(0.0, CellStage.CellMass(world, surface), 1e-12);
            Assert.IsFalse(CellStage.ClearColumn(world, new Vector3Int(30, 0, 30)), "전부 맵 밖인 열");
        }

        [Test]
        public void 상자는_맵에_걸친_부분만_쓴다()
        {
            // 동남쪽 모서리: x,z 62..65 중 62,63 만 맵 안, y -3..0 중 -3..-1 만 맵 안 → 칸 2x3x2 = 12
            CellStage.ClearBox(world, new Vector3Int(62, -3, 62), new Vector3Int(4, 4, 4));
            int cleared = 0;
            for (int x = 60; x < 64; x++)
            for (int y = -5; y <= -1; y++)
            for (int z = 60; z < 64; z++)
                if (CellStage.CellMass(world, new Vector3Int(x, y, z)) == 0.0) cleared++;
            Assert.AreEqual(12, cleared);

            CellStage.FillBox(world, new Vector3Int(-2, -10, -2), new Vector3Int(4, 2, 4), BlockType.Quartzite);   // x,z -2..1 중 0,1 만
            Assert.AreEqual(BlockType.Quartzite, CellStage.TypeOf(world, new Vector3Int(0, -10, 0)));
            Assert.AreEqual(BlockType.Quartzite, CellStage.TypeOf(world, new Vector3Int(1, -9, 1)));
            Assert.AreNotEqual(BlockType.Quartzite, CellStage.TypeOf(world, new Vector3Int(2, -10, 0)), "상자 밖 칸이 칠해졌다");

            CellStage.ClearBox(world, new Vector3Int(10, -10, 10), new Vector3Int(0, 3, 3));   // 크기 0 — 아무 일도 안 한다
            Assert.AreEqual(1.0, CellStage.CellMass(world, new Vector3Int(10, -10, 10)), 1e-12);
        }

        [Test]
        public void FillMaterial_은_재질만_바꾸고_밀도는_그대로다()
        {
            var min = new Vector3Int(20, -9, 20);
            CellStage.FillMaterial(world, min, new Vector3Int(2, 2, 2), BlockType.Quartzite);
            Assert.AreEqual(0, ChangedDensitySamples(), "FillMaterial 이 밀도를 바꿨다");
            Assert.AreEqual(BlockType.Quartzite, CellStage.TypeOf(world, min));
            Assert.AreEqual(BlockType.Quartzite, CellStage.TypeOf(world, min + Vector3Int.one));
        }

        // ── 지표층 함정 ──

        [Test]
        public void 지표_칸을_Full_로_채우면_위_칸이_Uneven_이고_SurfaceFill_은_Ok()
        {
            var surface = new Vector3Int(30, -1, 30);
            var above = new Vector3Int(30, 0, 30);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, above), "무대: 자연 지표는 Ok");

            CellStage.FillCell(world, surface, BlockType.Dirt);
            var trapped = PlacementGround.Evaluate(F, above, out float dev);
            Debug.Log($"[검증] 지표 칸 {surface} 을 FillCell(Full) → 위 칸 {above}: {trapped}, 어긋난 높이 {dev:0.0000}m (기대 약 0.0833)");
            Assert.AreEqual(PlacementGround.Verdict.Uneven, trapped);
            Assert.AreEqual(0.0833f, dev, 0.005f);

            Reset();
            Assert.IsTrue(CellStage.SurfaceFill(world, surface, BlockType.WeakStone), "재질이 바뀌므로 true");
            Assert.AreEqual(0, ChangedDensitySamples(), "SurfaceFill 은 자연 지층 밀도를 그대로 둬야 한다");
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, above, out float devFixed));
            Assert.AreEqual(0f, devFixed, 1e-4f);
        }

        [Test]
        public void SurfaceFill_은_깊은_칸에서_FillCell_과_비트까지_같다()
        {
            var deepA = new Vector3Int(40, -20, 40);
            CellStage.ClearCell(world, deepA);
            CellStage.SurfaceFill(world, deepA, BlockType.Quartzite);
            var snapA = (ushort[])F.Density.Clone();
            var matA = (byte[])F.Material.Clone();

            Reset();
            CellStage.ClearCell(world, deepA);
            CellStage.FillCell(world, deepA, BlockType.Quartzite);
            Assert.IsTrue(SameArray(snapA, F.Density), "밀도가 다르다");
            Assert.IsTrue(SameArray(matA, F.Material), "재질이 다르다");
        }

        // ── 방 / 바닥 / 계단 ──

        [Test]
        public void Room_안_칸은_전부_Ok_이고_바닥은_정수_평면이다()
        {
            var min = new Vector3Int(20, -10, 20);
            var size = new Vector3Int(4, 2, 3);
            CellStage.Room(world, min, size);

            int cells = 0;
            for (int x = 0; x < size.x; x++)
            for (int y = 0; y < size.y; y++)
            for (int z = 0; z < size.z; z++)
            {
                var c = min + new Vector3Int(x, y, z);
                if (y == 0)
                {
                    Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, c, out float dev), $"{c}");
                    Assert.AreEqual(0f, dev, 1e-4f, $"{c}");
                    foreach (float h in CellStage.FloorHeights(world, c))
                        Assert.AreEqual(c.y, h, 0.01f, $"{c} 바닥이 정수 평면이 아니다");
                }
                Assert.AreEqual(0.0, CellStage.CellMass(world, c), 1e-12, $"{c} 가 안 비었다");
                cells++;
            }
            Assert.AreEqual(24, cells);
            Assert.AreEqual(1.0, CellStage.CellMass(world, min + new Vector3Int(1, -1, 1)), 1e-12, "바닥 칸은 꽉 차 있어야 한다");
            Assert.AreEqual(BlockType.WeakStone, CellStage.TypeOf(world, min + new Vector3Int(1, -1, 1)));
        }

        [Test]
        public void Room_은_광산_윗면_y0_에서도_Ok_이고_표면을_올리지_않는다()
        {
            // 방이 y=0 이면 비울 칸은 전부 맵 밖이고 바닥 층은 y=-1 (자연 0.75 층). Full 로 채우면 +8cm 솟아 Uneven 이 된다.
            CellStage.Room(world, new Vector3Int(30, 0, 30), new Vector3Int(3, 2, 3));
            Assert.AreEqual(0, ChangedDensitySamples(), "표면 바닥 층의 밀도가 바뀌었다(재질만 바뀌어야 한다)");
            for (int x = 30; x < 33; x++)
            for (int z = 30; z < 33; z++)
                Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, new Vector3Int(x, 0, z)), $"({x},0,{z})");
            Assert.AreEqual(BlockType.WeakStone, CellStage.TypeOf(world, new Vector3Int(31, -1, 31)), "바닥 재질");
        }

        [Test]
        public void FlatFloor_는_Notch_로_파인_바닥을_다시_메운다()
        {
            CellStage.Room(world, Site, new Vector3Int(1, 2, 1));
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site));

            Assert.IsTrue(CellStage.Notch(world, Site, 3));
            Assert.AreEqual(PlacementGround.Verdict.NoFloor, PlacementGround.Evaluate(F, Site));

            Assert.IsTrue(CellStage.FlatFloor(world, Site));
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site));
            Assert.IsFalse(CellStage.FlatFloor(world, Site), "이미 평평하고 같은 재질이면 false");
        }

        [Test]
        public void StairUp_은_한_칸마다_바닥이_정확히_한_칸_오르는_45도_계단이다()
        {
            var from = new Vector3Int(20, -20, 20);
            var cells = CellStage.StairUp(world, from, Facing.East, 4);

            Assert.AreEqual(5, cells.Length);
            for (int i = 0; i < cells.Length; i++)
            {
                var c = cells[i];
                Assert.AreEqual(from + new Vector3Int(i, i, 0), c);
                Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, c), $"{c} 설치 불가");
                foreach (float h in CellStage.FloorHeights(world, c)) Assert.AreEqual(c.y, h, 0.01f, $"{c} 바닥 높이");
                Assert.IsTrue(PlacementGround.IsClear(F, c + Vector3Int.up), $"{c} 머리 위(경사 레일 c+up) 가 안 비었다");
                // 경사 레일 출구 E = c + dir + up = 다음 걷는 칸. 그 지지 칸 = c + dir 은 고체여야 한다(디딤).
                if (i < cells.Length - 1)
                {
                    Assert.AreEqual(cells[i + 1], c + Facing.East.Delta() + Vector3Int.up);
                    Assert.IsTrue(CellStage.IsSolid(world, c + Facing.East.Delta()), $"{c} 의 디딤이 비었다");
                }
            }
        }

        // ── 비평탄 변형 ──

        struct Variant
        {
            public string Name;
            public System.Action<VoxelWorld, Vector3Int> Apply;
            public float[] Offsets;                 // 열 0..3 의 기대 바닥 높이 - 칸 y
            public PlacementGround.Verdict Verdict;
        }

        static readonly Variant[] Variants =
        {
            new Variant { Name = "Notch_열2", Apply = (w, c) => CellStage.Notch(w, c, 2),
                          Offsets = new[] { 0f, 0f, -0.5f, 0f }, Verdict = PlacementGround.Verdict.NoFloor },
            new Variant { Name = "Bump_열1_10cm", Apply = (w, c) => CellStage.Bump(w, c, 1, 0.1f),
                          Offsets = new[] { 0f, 0.1f, 0f, 0f }, Verdict = PlacementGround.Verdict.Uneven },
            new Variant { Name = "Bump_열3_50cm", Apply = (w, c) => CellStage.Bump(w, c, 3, 0.5f),
                          Offsets = new[] { 0f, 0f, 0f, 0.5f }, Verdict = PlacementGround.Verdict.Buried },
            new Variant { Name = "Bump_열0_음수50cm", Apply = (w, c) => CellStage.Bump(w, c, 0, -0.5f),
                          Offsets = new[] { -0.5f, 0f, 0f, 0f }, Verdict = PlacementGround.Verdict.NoFloor },
            new Variant { Name = "Slope_동_기울기40", Apply = (w, c) => CellStage.Slope(w, c, Facing.East, 0.4f),
                          Offsets = new[] { -0.1f, 0.1f, -0.1f, 0.1f }, Verdict = PlacementGround.Verdict.Uneven },
            new Variant { Name = "Slope_북_기울기40", Apply = (w, c) => CellStage.Slope(w, c, Facing.North, 0.4f),
                          Offsets = new[] { -0.1f, -0.1f, 0.1f, 0.1f }, Verdict = PlacementGround.Verdict.Uneven },
            new Variant { Name = "Slope_서_기울기40", Apply = (w, c) => CellStage.Slope(w, c, Facing.West, 0.4f),
                          Offsets = new[] { 0.1f, -0.1f, 0.1f, -0.1f }, Verdict = PlacementGround.Verdict.Uneven },
            new Variant { Name = "Slope_동_기울기10_허용치_안", Apply = (w, c) => CellStage.Slope(w, c, Facing.East, 0.1f),
                          Offsets = new[] { -0.025f, 0.025f, -0.025f, 0.025f }, Verdict = PlacementGround.Verdict.Ok },
            new Variant { Name = "HalfFill_밀도30", Apply = (w, c) => CellStage.HalfFill(w, c, 0.3f),
                          Offsets = new[] { 0.10714f, 0.10714f, 0.10714f, 0.10714f }, Verdict = PlacementGround.Verdict.Uneven },
            new Variant { Name = "HalfFill_밀도60", Apply = (w, c) => CellStage.HalfFill(w, c, 0.6f),
                          Offsets = new[] { 0.33333f, 0.33333f, 0.33333f, 0.33333f }, Verdict = PlacementGround.Verdict.Buried },
        };

        public static IEnumerable<TestCaseData> VariantCases()
        {
            for (int i = 0; i < Variants.Length; i++)
                yield return new TestCaseData(i).SetName("비평탄_변형_" + Variants[i].Name);
        }

        [TestCaseSource(nameof(VariantCases))]
        public void 비평탄_변형은_예상한_바닥_높이와_판정을_낸다(int index)
        {
            var v = Variants[index];
            CellStage.Room(world, Site, new Vector3Int(1, 2, 1));
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site), "무대: 방은 Ok 로 시작");
            foreach (float h in CellStage.FloorHeights(world, Site)) Assert.AreEqual(Site.y, h, 0.01f);

            v.Apply(world, Site);

            float[] heights = CellStage.FloorHeights(world, Site);
            var verdict = PlacementGround.Evaluate(F, Site, out float worst);
            float oracleWorst = 0f;
            var sb = new System.Text.StringBuilder($"[검증] {v.Name}: 바닥 높이(칸 y 기준)");
            for (int c = 0; c < 4; c++)
            {
                sb.Append($" 열{c}={heights[c] - Site.y:+0.000;-0.000;0.000}");
                Assert.AreEqual(Site.y + v.Offsets[c], heights[c], 0.01f, $"{v.Name} 열 {c} 바닥 높이");
                oracleWorst = Mathf.Max(oracleWorst, Mathf.Abs(heights[c] - Site.y));
            }
            sb.Append($" → 판정 {verdict}, PlacementGround 최대 어긋남 {worst:0.000}m, 오라클 최대 어긋남 {oracleWorst:0.000}m");
            Debug.Log(sb.ToString());

            Assert.AreEqual(v.Verdict, verdict, v.Name);
            if (verdict == PlacementGround.Verdict.Uneven || verdict == PlacementGround.Verdict.Ok)
                Assert.AreEqual(oracleWorst, worst, 0.005f, "오라클과 PlacementGround 의 어긋난 높이가 다르다");
        }

        [Test]
        public void 오라클은_PlacementGround_의_열_높이_계산과_일치한다()
        {
            // B0 ∈ [0.5,1], L0 ∈ [0,0.49] 를 무작위로 쓴 열마다, 선형 보간 등치면 높이(production)와 삼선형 Sample 이분법(오라클)이 같아야 한다.
            CellStage.Room(world, Site, new Vector3Int(1, 2, 1));
            int n = WorldSettings.SamplesPerMeter;
            int i0 = Site.x * n, j0 = (Site.y - WorldSettings.MinY) * n, k0 = Site.z * n;
            var rng = new System.Random(20261004);
            float maxGap = 0f;
            int columns = 0;
            for (int trial = 0; trial < 150; trial++)
            {
                for (int dk = 0; dk < n; dk++)
                for (int di = 0; di < n; di++)
                {
                    F.Density[DensityField.Index(i0 + di, j0 - 1, k0 + dk)] = DensityScale.FromFloat(0.5f + 0.5f * (float)rng.NextDouble());
                    F.Density[DensityField.Index(i0 + di, j0, k0 + dk)] = DensityScale.FromFloat(0.49f * (float)rng.NextDouble());
                }
                float[] heights = CellStage.FloorHeights(world, Site);
                for (int column = 0; column < n * n; column++)
                {
                    float expected = PlacementGround.ColumnFloorDeviation(F, i0 + column % n, j0, k0 + column / n);
                    float gap = Mathf.Abs(heights[column] - Site.y - expected);
                    maxGap = Mathf.Max(maxGap, gap);
                    Assert.AreEqual(expected, heights[column] - Site.y, 0.002f, $"시도 {trial} 열 {column}");
                    columns++;
                }
            }
            Debug.Log($"[검증] FloorHeights 오라클 vs PlacementGround.ColumnFloorDeviation: 무작위 열 {columns}개, 최대 차이 {maxGap:0.000000}m");
        }

        [Test]
        public void 바닥이_없는_열의_오라클은_NaN_이고_위가_막힌_열은_칸_위_경계를_준다()
        {
            CellStage.Room(world, Site, new Vector3Int(1, 2, 1));
            // 바닥을 y-1 아래까지 전부 비운다
            CellStage.ClearBox(world, Site + Vector3Int.down * 3, new Vector3Int(1, 3, 1));
            foreach (float h in CellStage.FloorHeights(world, Site)) Assert.IsTrue(float.IsNaN(h), $"공기 기둥인데 {h}");

            Reset();
            // 칸 안이 통째로 고체(자연 지층) — 칸 위 경계(y+1)가 이미 고체
            foreach (float h in CellStage.FloorHeights(world, Site)) Assert.AreEqual(Site.y + 1f, h, 1e-4f);
        }

        // ── 정수 평면 충실도 (표면·벽) ──

        [Test]
        public void ClearCell_뒤_바닥과_벽은_정수_평면에_선다()
        {
            var c = new Vector3Int(25, -10, 25);
            CellStage.ClearBox(world, c, new Vector3Int(1, 2, 1));
            Vector3 center = new Vector3(c.x + 0.5f, c.y + 0.5f, c.z + 0.5f);

            float floorY = TerrainTestHelpers.SurfaceY(world, center.x, center.z, c.y + 1.5f);
            Assert.AreEqual(c.y, floorY, 0.01f, "바닥 높이가 정수 평면이 아니다");

            var dirs = new[] { (Vector3.right, c.x + 1f, 'x'), (Vector3.left, (float)c.x, 'x'), (Vector3.forward, c.z + 1f, 'z'), (Vector3.back, (float)c.z, 'z') };
            foreach (var (dir, expected, axis) in dirs)
            {
                Assert.IsTrue(VoxelRaycast.Raycast(world, center, dir, 3f, out var hit), $"{dir} 벽을 못 맞혔다");
                float got = axis == 'x' ? hit.Point.x : hit.Point.z;
                Assert.AreEqual(expected, got, 0.01f, $"{dir} 벽이 정수 평면이 아니다");
            }
            Debug.Log($"[검증] ClearCell 한 칸 {c}: 바닥 y={floorY:0.0000} (기대 {c.y}), 사방 벽 정수 평면 ±0.01 이내");
        }

        // ── 읽기 (GetBlock 의미) ──

        [Test]
        public void 칸_읽기는_평균밀도_절반_이상이면_고체_재질은_다수결_동률은_광석_우선()
        {
            var c = new Vector3Int(30, -12, 30);
            int n = WorldSettings.SamplesPerMeter;
            int i0 = c.x * n, j0 = (c.y - WorldSettings.MinY) * n, k0 = c.z * n;
            int[] idx = new int[n * n * n];
            int s = 0;
            for (int dk = 0; dk < n; dk++)
            for (int dj = 0; dj < n; dj++)
            for (int di = 0; di < n; di++)
                idx[s++] = DensityField.Index(i0 + di, j0 + dj, k0 + dk);

            void Write(ushort[] densities, BlockType[] mats)
            {
                for (int q = 0; q < idx.Length; q++) { F.Density[idx[q]] = densities[q]; F.Material[idx[q]] = (byte)mats[q]; }
            }
            ushort Z = 0, Full = DensityScale.Full;
            var stone = BlockType.WeakStone; var ore = BlockType.CopperOre;

            // 고체 4 + 공기 4: 합이 Iso*8 과 정확히 같다 → 고체 (경계는 이상)
            Write(new[] { Full, Full, Full, Full, Z, Z, Z, Z }, new[] { stone, stone, stone, stone, stone, stone, stone, stone });
            Assert.AreEqual(stone, CellStage.TypeOf(world, c));
            Assert.AreEqual(0.5, CellStage.CellMass(world, c), 1e-9);

            // 고체 3 + 공기 5: 합이 모자란다 → 공기
            Write(new[] { Full, Full, Full, Z, Z, Z, Z, Z }, new[] { stone, stone, stone, stone, stone, stone, stone, stone });
            Assert.AreEqual(BlockType.Air, CellStage.TypeOf(world, c));
            Assert.IsFalse(CellStage.IsSolid(world, c));

            // 여덟 표본 전부 정확히 Iso → 고체, Iso-1 → 공기
            var iso = (ushort)DensityScale.Iso;
            Write(new[] { iso, iso, iso, iso, iso, iso, iso, iso }, new[] { stone, stone, stone, stone, stone, stone, stone, stone });
            Assert.AreEqual(stone, CellStage.TypeOf(world, c));
            var below = (ushort)(DensityScale.Iso - 1);
            Write(new[] { below, below, below, below, below, below, below, below }, new[] { stone, stone, stone, stone, stone, stone, stone, stone });
            Assert.AreEqual(BlockType.Air, CellStage.TypeOf(world, c));

            // 재질 동률 4:4 → 광석이 이긴다
            var full8 = new[] { Full, Full, Full, Full, Full, Full, Full, Full };
            Write(full8, new[] { stone, stone, stone, stone, ore, ore, ore, ore });
            Assert.AreEqual(ore, CellStage.TypeOf(world, c), "동률인데 광석이 안 이겼다");
            Write(full8, new[] { ore, ore, ore, ore, stone, stone, stone, stone });
            Assert.AreEqual(ore, CellStage.TypeOf(world, c), "순서가 바뀌어도 동률이면 광석");

            // 5:3 → 다수결 (광석이 적으면 진다)
            Write(full8, new[] { stone, stone, stone, stone, stone, ore, ore, ore });
            Assert.AreEqual(stone, CellStage.TypeOf(world, c));
            Write(full8, new[] { stone, stone, stone, ore, ore, ore, ore, ore });
            Assert.AreEqual(ore, CellStage.TypeOf(world, c));

            // 공기 표본의 재질은 다수결에 안 낀다: 고체 5 (돌) + 공기 3 (광석 재질)
            Write(new[] { Full, Full, Full, Full, Full, Z, Z, Z }, new[] { stone, stone, stone, stone, stone, ore, ore, ore });
            Assert.AreEqual(stone, CellStage.TypeOf(world, c));
        }

        [Test]
        public void CellMass_는_정수_합이라_전후_비교가_정확하다()
        {
            Assert.AreEqual(1.0, CellStage.CellMass(world, Site), 1e-12);
            Assert.AreEqual(1.0, CellStage.CellMass(world, new Vector3Int(30, -2, 30)), 1e-12, "깊은 칸은 꽉 찬 1m³");
            Assert.AreEqual(0.875, CellStage.CellMass(world, new Vector3Int(30, -1, 30)), 1e-12, "지표 칸은 윗층 0.75 라 0.875");
            double before = CellStage.CellMass(world, Site);
            Assert.AreEqual(before, CellStage.CellMass(world, Site), 0.0, "읽기는 부작용이 없다");
        }
    }
}
