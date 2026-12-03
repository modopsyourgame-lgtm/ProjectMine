using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-2 평탄화 코어(<see cref="TerrainFlattener"/>)의 계약.
    ///  - 평탄화한 칸은 늘 <see cref="PlacementGround.Evaluate"/> == Ok 이고 위 한 칸까지 비어 있다 (거친 바닥 · 구덩이 · 공중 · 광석 덩어리 · 임의 시작 모양)
    ///  - 멱등 / 원자성 / 질량 회계 / 광석이 채움으로 되살아나지 않음 / 재질 변화분의 대상
    ///  - 거부 사유 우선순위: 보호 → 경사로 → 서 있는 자리 → 맵 경계 → 못 다듬는 재질 → 곡괭이 없음 → 인벤 가득
    ///  - 광석은 굴착과 같은 회계(<see cref="OreCollector"/>), 인벤이 가득 차면 광석이 있는 칸은 통째로 거부
    ///  - 연속 평탄화로 45° 경사를 계단으로 / 비용 / 할당 / 시간 스위치
    /// 무대는 "약한 돌로 꽉 채운 상자" 안의 칸이다 — 지형 생성의 광석 덩어리·광맥이 측정에 안 섞인다. 밀도 표본을 직접 써서 모양을 만든다.
    /// </summary>
    public class FlattenerTests
    {
        GameObject host;
        VoxelWorld world;
        DensityField F => world.Field;

        const int Full = DensityScale.Full;
        const int Iso = DensityScale.Iso;
        const int Spm = WorldSettings.SamplesPerMeter;

        /// <summary>약한 돌 상자 안의 평탄화 대상 칸 (깊이 7 — c-1 은 깊이 8, c+1 은 깊이 6, 전부 약한 돌 층).</summary>
        static readonly Vector3Int Site = new Vector3Int(20, -8, 20);

        // 약한 돌 상자 (칸 단위, 끝 제외): x,z 12~28, y -14~-2
        static readonly Vector3Int BoxMin = new Vector3Int(12, -14, 12);
        static readonly Vector3Int BoxMaxExclusive = new Vector3Int(29, -2, 29);

        float savedSecondsPerWork;

        [SetUp]
        public void Setup()
        {
            savedSecondsPerWork = TerrainFlattener.SecondsPerWork;
            TerrainFlattener.SecondsPerWork = 0f;
            world = TerrainTestHelpers.NewWorld(out host);
            FillCells(BoxMin, BoxMaxExclusive, Full, BlockType.WeakStone);
        }

        [TearDown]
        public void TearDown()
        {
            TerrainFlattener.SecondsPerWork = savedSecondsPerWork;
            if (host != null) Object.DestroyImmediate(host);
        }

        // ── 도우미: 칸 단위로 표본을 직접 쓴다 ──

        static void SampleRange(Vector3Int min, Vector3Int maxExclusive, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1)
        {
            i0 = min.x * Spm; i1 = maxExclusive.x * Spm - 1;
            j0 = (min.y - WorldSettings.MinY) * Spm; j1 = (maxExclusive.y - WorldSettings.MinY) * Spm - 1;
            k0 = min.z * Spm; k1 = maxExclusive.z * Spm - 1;
        }

        /// <summary>칸 하나의 발자국(x,z 한 칸) 위로 cells 칸 높이까지의 "끝 제외" 모서리 — FillCells(min, Above(cell, n)) 이 그 칸 열의 아래 y 부터 위로 n 칸이다.</summary>
        static Vector3Int Above(Vector3Int cell, int cells) => new Vector3Int(cell.x + 1, cell.y + cells, cell.z + 1);

        /// <summary>칸 상자 [min, maxExclusive) 의 표본 밀도를 density 로. mat 을 주면 재질도 쓴다 (공기여도 재질을 남겨 "묵은 재질" 을 만들 수 있다).</summary>
        void FillCells(Vector3Int min, Vector3Int maxExclusive, int density, BlockType? mat = null)
        {
            SampleRange(min, maxExclusive, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1);
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                int n = DensityField.Index(i, j, k);
                F.Density[n] = (ushort)density;
                if (mat.HasValue) F.Material[n] = (byte)mat.Value;
            }
            world.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
        }

        void SetMaterialCells(Vector3Int min, Vector3Int maxExclusive, BlockType mat)
        {
            SampleRange(min, maxExclusive, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1);
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
                F.Material[DensityField.Index(i, j, k)] = (byte)mat;
        }

        /// <summary>칸 (cx,cy,cz) 의 표본 열 (dx,dz) 에서 층 layer(-2..3: B1,B0,L0,L1,위 칸 L0,L1)의 표본 인덱스.</summary>
        int At(Vector3Int cell, int dx, int dz, int layer)
        {
            PlacementGround.Base(cell, out int i0, out int j0, out int k0);
            return DensityField.Index(i0 + dx, j0 + layer, k0 + dz);
        }

        void SetSample(Vector3Int cell, int dx, int dz, int layer, int density, BlockType? mat = null)
        {
            int n = At(cell, dx, dz, layer);
            F.Density[n] = (ushort)density;
            if (mat.HasValue) F.Material[n] = (byte)mat.Value;
        }

        /// <summary>Site 의 아래 두 칸과 칸·위 칸을 비워 구덩이로 만든다 — 바닥은 그 아래 칸(y=-11)의 윗면.</summary>
        void StagePit(Vector3Int cell, int depthCells = 3)
        {
            FillCells(new Vector3Int(cell.x, cell.y - depthCells + 1, cell.z), new Vector3Int(cell.x + 1, cell.y + FlattenClear, cell.z + 1), 0);
        }

        const int FlattenClear = TerrainFlattener.FlattenClearHeight;

        FlattenContext Ctx(PickaxeTier tier = PickaxeTier.Wood, bool hasPickaxe = true, Inventory inv = null, OreCollector ore = null,
                           IProtectionSource protection = null, PlayerCapsule player = default, float speed = 0f,
                           List<PlayerCapsule> vehicles = null) => new FlattenContext
        {
            Tier = tier, HasPickaxe = hasPickaxe, Inventory = inv, Ore = ore, Protection = protection, Player = player, WorkSpeed = speed, Vehicles = vehicles,
        };

        bool IsClear(Vector3Int cell) => PlacementGround.IsClear(F, cell);

        static bool SameArrays(ushort[] a, ushort[] b) => a.SequenceEqual(b);

        /// <summary>칸 발자국의 6층 x 열 4개 = 계획이 건드릴 수 있는 표본 인덱스 집합.</summary>
        HashSet<int> Footprint(Vector3Int cell)
        {
            var set = new HashSet<int>();
            for (int dz = 0; dz < Spm; dz++)
            for (int dx = 0; dx < Spm; dx++)
            for (int layer = -2; layer < FlattenClear * Spm; layer++)
                set.Add(At(cell, dx, dz, layer));
            return set;
        }

        double MaterialMass(params BlockType[] mats)
        {
            var set = new HashSet<byte>(mats.Select(m => (byte)m));
            long sum = 0;
            for (int n = 0; n < F.Density.Length; n++)
                if (set.Contains(F.Material[n])) sum += F.Density[n];
            return sum * (double)DensityScale.Inverse * WorldSettings.SampleVolume;
        }

        /// <summary>표본 집합 안의 광석 재질 질량 (m³).</summary>
        double OreMassIn(HashSet<int> samples)
        {
            long sum = 0;
            foreach (int n in samples)
                if (BlockDatabase.IsOre((BlockType)F.Material[n])) sum += F.Density[n];
            return sum * (double)DensityScale.Inverse * WorldSettings.SampleVolume;
        }

        static readonly BlockType[] AllOres = { BlockType.CopperOre, BlockType.IronOre, BlockType.GoldOre, BlockType.DiamondOre, BlockType.EmeraldOre };

        // ── 설치할 수 있는 상태가 된다 ──

        [Test]
        public void 단단한_바위_속_칸을_평탄화하면_칸과_위_한_칸이_비고_설치_판정이_통과한다()
        {
            Assert.AreNotEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site), "무대 전제: 묻힌 칸이어야 한다");
            var before = (ushort[])F.Density.Clone();
            var materialBefore = (byte[])F.Material.Clone();
            int revision = world.Revision;

            var ctx = Ctx();
            var plan = TerrainFlattener.Plan(world, Site, ctx);

            Assert.IsTrue(plan.Ok, plan.Reason);
            Assert.IsFalse(plan.AlreadyFlat);
            Assert.AreEqual(16, plan.CarvedSamples, "칸 + 위 한 칸 = 열 4개 x 층 4");
            Assert.AreEqual(0, plan.FilledSamples);
            Assert.AreEqual(2.0f, plan.RemovedVolume, 1e-3f, "한 칸 최대 16표본 = 2m³");
            Assert.AreEqual(2.0f, plan.RemovedByMaterial[(int)BlockType.WeakStone], 1e-3f);
            Assert.AreEqual(revision, world.Revision, "계획만으로 지형이 바뀌었다");
            Assert.IsTrue(SameArrays(before, F.Density), "계획만으로 밀도가 바뀌었다");

            Assert.IsTrue(TerrainFlattener.Apply(world, plan, ctx));
            Assert.IsTrue(plan.Applied);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site, out float dev));
            Assert.AreEqual(0f, dev, 1e-4f);
            Assert.IsTrue(IsClear(Site), "칸이 안 비었다");
            Assert.IsTrue(IsClear(Site + Vector3Int.up), "위 한 칸이 안 비었다");

            // 바뀐 표본은 계획이 말한 것과 정확히 같고, 발자국 6층 안에만 있다
            var footprint = Footprint(Site);
            var changed = new HashSet<int>();
            for (int n = 0; n < F.Density.Length; n++) if (F.Density[n] != before[n]) changed.Add(n);
            CollectionAssert.AreEquivalent(plan.Changes.Take(plan.ChangeCount).Select(c => c.Index).ToList(), changed.ToList());
            Assert.IsTrue(changed.IsSubsetOf(footprint), "발자국 밖 표본이 바뀌었다");
            Assert.IsTrue(materialBefore.SequenceEqual(F.Material), "비우기만 했는데 재질이 바뀌었다");

            // 바닥은 정확히 y=-8 평면 (밀도 장에서 직접 마칭)
            Assert.IsTrue(VoxelRaycast.Raycast(world, new Vector3(Site.x + 0.5f, -6.5f, Site.z + 0.5f), Vector3.down, 5f, out var hit));
            Assert.AreEqual(-8f, hit.Point.y, 0.01f, "평탄화한 칸의 바닥 높이");
            Debug.Log($"[검증] 바위 속 칸 평탄화: 깎인 표본 {plan.CarvedSamples}개 / 깎인 부피 {plan.RemovedVolume:0.000}m³ (약한 돌), 평가 {PlacementGround.Evaluate(F, Site)} 편차 {dev:0.0000}m, 바닥 마칭 y={hit.Point.y:0.000}, 작업량 {plan.Work:0.00} (경도 x m³)");
        }

        [Test]
        public void 구덩이는_채우고_채운_재질은_그_깊이의_모암이다()
        {
            StagePit(Site);   // 칸 (20,-8..-10) 이 공기, 바닥은 y=-10 평면
            Assert.AreEqual(PlacementGround.Verdict.NoFloor, PlacementGround.Evaluate(F, Site), "무대 전제: 바닥이 없는 칸");

            var ctx = Ctx();
            var plan = TerrainFlattener.TryFlatten(world, Site, ctx);

            Assert.IsTrue(plan.Ok);
            Assert.IsTrue(plan.Applied);
            Assert.AreEqual(0, plan.CarvedSamples, "비울 게 없다");
            Assert.AreEqual(12, plan.FilledSamples, "열 4개 x (B1, B0, L0)");
            Assert.AreEqual(1.0f, plan.FilledVolume, 1e-3f, "열마다 (1 + 0.75 + 0.25) x 0.125 x 4");
            Assert.AreEqual(8, plan.SolidGainSamples, "B1, B0 가 고체가 된다");
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site));
            for (int dz = 0; dz < Spm; dz++)
            for (int dx = 0; dx < Spm; dx++)
            {
                Assert.AreEqual(Full, F.Density[At(Site, dx, dz, -2)], "B1 은 Full");
                Assert.AreEqual(Full * 3 / 4, F.Density[At(Site, dx, dz, -1)], "B0 는 0.75");
                Assert.AreEqual(Full / 4, F.Density[At(Site, dx, dz, 0)], "L0 는 0.25 (등치면이 칸 바닥에 놓이는 값)");
                Assert.AreEqual((byte)BlockType.WeakStone, F.Material[At(Site, dx, dz, -2)]);
                Assert.AreEqual((byte)BlockType.WeakStone, F.Material[At(Site, dx, dz, -1)]);
            }
        }

        [Test]
        public void 공중_칸도_아래를_채워_설치할_수_있게_한다()
        {
            // 위로 3칸 뜬 칸: 아래 4칸이 공기. 칸 (20,-8) 바닥 아래 y=-9 ~ -12 가 비어 있다.
            FillCells(new Vector3Int(20, -12, 20), new Vector3Int(21, -6, 21), 0);
            Assert.AreEqual(PlacementGround.Verdict.NoFloor, PlacementGround.Evaluate(F, Site));

            var plan = TerrainFlattener.TryFlatten(world, Site, Ctx());
            Assert.IsTrue(plan.Applied, plan.Reason);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site));
            Assert.IsTrue(IsClear(Site + Vector3Int.up));
        }

        // ── 거친 바닥: 다양한 시작 모양 ──

        public sealed class ShapeCase
        {
            public string Label;
            public System.Action<FlattenerTests> Build;
            public override string ToString() => Label;
        }

        static readonly ShapeCase[] ShapeCases =
        {
            new ShapeCase { Label = "경사 바닥(열마다 다른 높이)", Build = t => t.StageSlopeFloor(Site) },
            new ShapeCase { Label = "한 열만 파인 홈", Build = t => { t.FillCells(Site, Above(Site, 2), 0); t.SetSample(Site, 0, 0, -1, 0); t.SetSample(Site, 0, 0, -2, 0); } },
            new ShapeCase { Label = "한 열만 솟은 혹", Build = t => { t.FillCells(Site, Above(Site, 2), 0); t.SetSample(Site, 1, 1, 0, Full); t.SetSample(Site, 1, 1, 1, Full * 3 / 4); } },
            new ShapeCase { Label = "얇은 판 위(B0 만 고체, B1 은 공기)", Build = t => { t.FillCells(Site + Vector3Int.down * 2, Above(Site, 2), 0); t.FillCells(Site + Vector3Int.down, Above(Site, 0), Full); t.SetSample(Site, 0, 0, -2, 0); t.SetSample(Site, 1, 0, -2, 0); t.SetSample(Site, 0, 1, -2, 0); t.SetSample(Site, 1, 1, -2, 0); } },
            new ShapeCase { Label = "반쯤 깎인 바닥(0.4 / 0.6)", Build = t => { t.FillCells(Site, Above(Site, 2), 0); for (int dz = 0; dz < Spm; dz++) for (int dx = 0; dx < Spm; dx++) { t.SetSample(Site, dx, dz, -1, Full * 6 / 10); t.SetSample(Site, dx, dz, 0, Full * 4 / 10); } } },
            new ShapeCase { Label = "B0 가 정확히 Iso", Build = t => { t.FillCells(Site, Above(Site, 2), 0); for (int dz = 0; dz < Spm; dz++) for (int dx = 0; dx < Spm; dx++) t.SetSample(Site, dx, dz, -1, Iso); } },
            new ShapeCase { Label = "B0 가 Iso + 1", Build = t => { t.FillCells(Site, Above(Site, 2), 0); for (int dz = 0; dz < Spm; dz++) for (int dx = 0; dx < Spm; dx++) t.SetSample(Site, dx, dz, -1, Iso + 1); } },
            new ShapeCase { Label = "광석 덩어리가 칸 안에 박힘", Build = t => t.SetMaterialCells(Site, Above(Site, 2), BlockType.IronOre) },
            new ShapeCase { Label = "묵은 광석 재질이 남은 공기 구덩이", Build = t => { t.StagePit(Site); t.SetMaterialCells(Site + Vector3Int.down * 2, Above(Site, 2), BlockType.GoldOre); } },
        };

        /// <summary>열마다 높이가 다른 거친 바닥: 열 (0,0) 은 B0 까지 비어 있고 (1,0) 은 L0 가 반쯤 차 있고 (0,1) 은 한 칸 솟았고 (1,1) 은 평평하다.</summary>
        void StageSlopeFloor(Vector3Int cell)
        {
            FillCells(cell + Vector3Int.down * 2, Above(cell, 2), Full);
            SetSample(cell, 0, 0, -1, 0); SetSample(cell, 0, 0, -2, Full / 3);
            for (int layer = 0; layer < 4; layer++) SetSample(cell, 0, 0, layer, 0);
            SetSample(cell, 1, 0, 0, Full * 6 / 10); SetSample(cell, 1, 0, 1, 0); SetSample(cell, 1, 0, 2, 0); SetSample(cell, 1, 0, 3, 0);
            for (int layer = 2; layer < 4; layer++) SetSample(cell, 0, 1, layer, 0);
            for (int layer = 0; layer < 4; layer++) SetSample(cell, 1, 1, layer, 0);
        }

        [Test]
        public void 다양한_시작_모양에서_평탄화하면_설치_판정이_통과하고_위_한_칸이_비고_두_번째는_변경이_없다([ValueSource(nameof(ShapeCases))] ShapeCase shape)
        {
            shape.Build(this);
            var ctx = Ctx(PickaxeTier.Drill);   // 암반 재질이 끼어도 되는 티어 (이 무대는 약한 돌·광석뿐이지만 판정 대상이 아니다)
            var plan = TerrainFlattener.Plan(world, Site, ctx);
            Assert.IsTrue(plan.Ok, $"{shape.Label}: {plan.Reason}");
            bool changed = TerrainFlattener.Apply(world, plan, ctx);

            var verdict = PlacementGround.Evaluate(F, Site, out float dev);
            Assert.AreEqual(PlacementGround.Verdict.Ok, verdict, $"{shape.Label}: 평탄화한 칸이 설치 판정을 못 넘는다 (편차 {dev:0.0000})");
            Assert.AreEqual(0f, dev, 1e-3f);
            Assert.IsTrue(IsClear(Site + Vector3Int.up), $"{shape.Label}: 위 한 칸이 안 비었다");

            int revision = world.Revision;
            var second = TerrainFlattener.Plan(world, Site, ctx);
            Assert.IsTrue(second.AlreadyFlat, $"{shape.Label}: 두 번째 계획에 변경이 남았다 ({second.ChangeCount})");
            Assert.AreEqual(0, second.ChangeCount);
            Assert.IsFalse(TerrainFlattener.Apply(world, second, ctx), "이미 평평한데 적용이 지형을 바꿨다");
            Assert.AreEqual(revision, world.Revision, "이미 평평한데 재메쉬(더티)가 났다");
            Debug.Log($"[검증] {shape.Label}: 변경 {plan.ChangeCount}표본 (깎임 {plan.CarvedSamples}/채움 {plan.FilledSamples}), 편차 {dev:0.0000}m, 두 번째 변경 {second.ChangeCount}");
            Assert.IsTrue(changed || plan.AlreadyFlat);
        }

        // ── 광석이 채움으로 되살아나지 않는다 ──

        [Test]
        public void 공기였던_광석_표본을_채우면_재질이_모암으로_바뀌고_광석_질량이_늘지_않는다()
        {
            StagePit(Site);
            SetMaterialCells(Site + Vector3Int.down * 2, Above(Site, 1), BlockType.CopperOre);   // 공기 표본에 묵은 구리 재질 (B1, B0, L0 가 있는 칸들)
            double oreBefore = MaterialMass(AllOres);

            var plan = TerrainFlattener.TryFlatten(world, Site, Ctx());

            Assert.IsTrue(plan.Applied, plan.Reason);
            double oreAfter = MaterialMass(AllOres);
            int oreSamples = 0;
            foreach (var change in plan.Changes.Take(plan.ChangeCount))
            {
                if (change.NewDensity > change.OldDensity)
                {
                    Assert.AreEqual((byte)BlockType.WeakStone, F.Material[change.Index], $"채워진 표본 ({change.I},{change.J},{change.K}) 의 재질이 모암이 아니다");
                    Assert.AreEqual((byte)BlockType.WeakStone, change.NewMaterial);
                }
                if (BlockDatabase.IsOre((BlockType)F.Material[change.Index])) oreSamples++;
            }
            Debug.Log($"[검증] 묵은 구리 재질 구덩이 채움: 변경 {plan.ChangeCount}표본 중 재질이 덮인 표본 {plan.MaterialChangeCount}개, 채움 뒤 광석 재질로 남은 변경 표본 {oreSamples}개, 광석 질량 {oreBefore:0.0000} → {oreAfter:0.0000}m³");
            Assert.AreEqual(12, plan.MaterialChangeCount, "B1, B0, L0 열 4개 모두 재질이 덮여야 한다");
            Assert.AreEqual(0, oreSamples);
            Assert.LessOrEqual(oreAfter, oreBefore + 1e-9, "광석 질량이 늘었다 (광석 복제)");
        }

        [Test]
        public void 광석_질량_회계_깎인_광석은_아이템이_되고_덮인_광석은_사라질_뿐_새로_생기지_않는다()
        {
            // 한 칸 안에 (가) 깎이는 구리 (칸 L1 한 표본 — 목표가 0 이라 통째로 0.125m³), (나) 밀도 0.3 이 남은 공기 같은 철 표본 (B0 — 채움으로 덮인다).
            StagePit(Site);
            SetSample(Site, 0, 0, 1, Full, BlockType.CopperOre);                   // L1: 고체 구리 하나 → 깎임 (0.125m³)
            SetSample(Site, 1, 1, -1, Full * 3 / 10, BlockType.IronOre);           // B0: 밀도 0.3 (공기) 철 → 0.75 로 오르며 모암으로 덮임
            double copperBefore = MaterialMass(BlockType.CopperOre), ironBefore = MaterialMass(BlockType.IronOre);
            var inv = new Inventory();
            var ore = new OreCollector();
            var ctx = Ctx(inv: inv, ore: ore);

            var plan = TerrainFlattener.TryFlatten(world, Site, ctx);

            Assert.IsTrue(plan.Applied, plan.Reason);
            double copperAfter = MaterialMass(BlockType.CopperOre), ironAfter = MaterialMass(BlockType.IronOre);
            float expectedIronOverwritten = (Full * 3 / 10) * DensityScale.Inverse * WorldSettings.SampleVolume;
            Debug.Log($"[검증] 광석 질량 회계: 구리 {copperBefore:0.0000} → {copperAfter:0.0000} (깎인 {plan.RemovedByMaterial[(int)BlockType.CopperOre]:0.0000}), 철 {ironBefore:0.0000} → {ironAfter:0.0000} (덮인 {plan.OreOverwrittenVolume:0.0000}, 기대 {expectedIronOverwritten:0.0000})");
            Assert.AreEqual(0.125f, plan.RemovedByMaterial[(int)BlockType.CopperOre], 1e-4f);
            Assert.AreEqual(copperBefore - 0.125, copperAfter, 1e-5, "구리 질량 감소 = 깎인 부피");
            Assert.AreEqual(expectedIronOverwritten, plan.OreOverwrittenVolume, 1e-5f);
            Assert.AreEqual(ironBefore - expectedIronOverwritten, ironAfter, 1e-5, "철 질량 감소 = 덮인 부피 (아이템으로 안 쳐 준다)");
            Assert.AreEqual(0, inv.TotalCount(ItemType.IronOre), "덮인 철은 아이템이 되면 안 된다");
            Assert.AreEqual(0, inv.TotalCount(ItemType.CopperOre), "0.125m³ 는 아직 아이템 1개가 아니다");
            Assert.AreEqual(0.125f, ore.Remainder(BlockType.CopperOre), 1e-4f, "소수 몫은 누적기에 남는다");
        }

        // ── 광석 회계 (굴착과 같은 OreCollector) ──

        [Test]
        public void 광석_부피_1m3_마다_아이템_1개를_인벤에_넣고_소수_몫은_같은_누적기로_이어진다()
        {
            // 칸 + 위 칸 전체가 구리 (고체 16표본 = 2m³) → 아이템 2개
            SetMaterialCells(Site, Above(Site, 2), BlockType.CopperOre);
            var inv = new Inventory();
            var ore = new OreCollector();
            var ctx = Ctx(inv: inv, ore: ore);

            var plan = TerrainFlattener.Plan(world, Site, ctx);
            Assert.AreEqual(2, plan.PredictedOreItems, "계획이 예측한 광석 개수");
            Assert.IsTrue(TerrainFlattener.Apply(world, plan, ctx));
            Assert.AreEqual(2, inv.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(2, plan.OreItemsGained);
            Assert.AreEqual(2, plan.OreItemsByMaterial[(int)BlockType.CopperOre]);
            Assert.AreEqual(0f, ore.Remainder(BlockType.CopperOre), 1e-5f);
            Assert.AreEqual(2.0f, plan.RemovedByMaterial[(int)BlockType.CopperOre], 1e-3f);

            // 소수 몫: 표본 3개(0.375m³) 짜리 칸 + 표본 5개(0.625m³) 짜리 칸 = 정확히 1.0 → 두 번째에서 아이템 1개
            var siteB = new Vector3Int(24, -8, 24);
            for (int dz = 0; dz < Spm; dz++) for (int dx = 0; dx < Spm; dx++) for (int layer = 0; layer < 4; layer++) SetSample(siteB, dx, dz, layer, 0);
            for (int n = 0; n < 3; n++) SetSample(siteB, n % Spm, n / Spm, 0, Full, BlockType.CopperOre);
            var siteC = new Vector3Int(26, -8, 24);
            for (int dz = 0; dz < Spm; dz++) for (int dx = 0; dx < Spm; dx++) for (int layer = 0; layer < 4; layer++) SetSample(siteC, dx, dz, layer, 0);
            for (int n = 0; n < 4; n++) SetSample(siteC, n % Spm, n / Spm, 0, Full, BlockType.CopperOre);
            SetSample(siteC, 0, 0, 1, Full, BlockType.CopperOre);
            ore = new OreCollector();
            inv = new Inventory();
            ctx = Ctx(inv: inv, ore: ore);

            var planB = TerrainFlattener.TryFlatten(world, siteB, ctx);
            Assert.AreEqual(0.375f, planB.RemovedByMaterial[(int)BlockType.CopperOre], 1e-4f);
            Assert.AreEqual(0, inv.TotalCount(ItemType.CopperOre), "0.375m³ 로는 아이템이 안 나온다");
            Assert.AreEqual(0.375f, ore.Remainder(BlockType.CopperOre), 1e-4f);
            var planC = TerrainFlattener.TryFlatten(world, siteC, ctx);
            Assert.AreEqual(0.625f, planC.RemovedByMaterial[(int)BlockType.CopperOre], 1e-4f);
            Assert.AreEqual(1, inv.TotalCount(ItemType.CopperOre), "누적 1.0m³ 에서 아이템 1개");
            Assert.AreEqual(0f, ore.Remainder(BlockType.CopperOre), 1e-4f);
        }

        [Test]
        public void 인벤이_가득이면_광석이_있는_칸은_통째로_거부하고_광석이_없는_칸은_된다()
        {
            SetMaterialCells(Site, Above(Site, 2), BlockType.CopperOre);
            var inv = new Inventory();
            inv.Add(ItemType.CopperOre, inv.Capacity);   // 구리가 한 칸도 더 안 들어간다
            var ore = new OreCollector();
            var ctx = Ctx(inv: inv, ore: ore);
            var before = (ushort[])F.Density.Clone();
            var materialBefore = (byte[])F.Material.Clone();

            var plan = TerrainFlattener.TryFlatten(world, Site, ctx);

            Debug.Log($"[검증] 인벤 가득 + 구리 칸: 사유 {plan.Refusal} / 재질 {plan.RefusalMaterial} / \"{plan.Reason}\", 적용 {plan.Applied}, 변경 {plan.ChangeCount}");
            Assert.AreEqual(FlattenRefusal.InventoryFull, plan.Refusal);
            Assert.AreEqual(BlockType.CopperOre, plan.RefusalMaterial);
            Assert.AreEqual(TerrainFlattener.InventoryFullReason, plan.Reason);
            Assert.IsFalse(plan.Applied);
            Assert.AreEqual(0, plan.ChangeCount, "거부된 계획은 변경이 0 이다");
            Assert.IsTrue(SameArrays(before, F.Density), "거부인데 밀도가 바뀌었다 (부분 평탄화)");
            Assert.IsTrue(materialBefore.SequenceEqual(F.Material));
            Assert.AreEqual(0f, ore.Remainder(BlockType.CopperOre), "거부인데 광석이 누적됐다");

            // 광석이 없는 칸은 인벤이 가득이어도 된다
            var plain = new Vector3Int(24, -8, 24);
            var plainPlan = TerrainFlattener.TryFlatten(world, plain, ctx);
            Assert.IsTrue(plainPlan.Applied, plainPlan.Reason);
        }

        [Test]
        public void 인벤_자리가_깎을_광석_개수에_모자라면_거부하고_충분하면_된다()
        {
            // 구리 2m³ 를 깎아야 한다. 자리가 1개분만 남은 인벤은 거부, 2개분이 남은 인벤은 허용.
            SetMaterialCells(Site, Above(Site, 2), BlockType.CopperOre);
            var ore = new OreCollector();

            var tight = new Inventory(slotCount: 1);
            tight.Add(ItemType.CopperOre, Inventory.StackSize - 1);   // 칸 하나에 99/100 → 1개분
            Assert.AreEqual(1, tight.RoomFor(ItemType.CopperOre));
            var refused = TerrainFlattener.Plan(world, Site, Ctx(inv: tight, ore: ore));
            Assert.AreEqual(FlattenRefusal.InventoryFull, refused.Refusal);

            var enough = new Inventory(slotCount: 1);
            enough.Add(ItemType.CopperOre, Inventory.StackSize - 2);
            Assert.AreEqual(2, enough.RoomFor(ItemType.CopperOre));
            var accepted = TerrainFlattener.Plan(world, Site, Ctx(inv: enough, ore: ore));
            Assert.IsTrue(accepted.Ok, accepted.Reason);
            Assert.IsTrue(TerrainFlattener.Apply(world, accepted, Ctx(inv: enough, ore: ore)));
            Assert.AreEqual(Inventory.StackSize, enough.TotalCount(ItemType.CopperOre));
        }

        [Test]
        public void 빈_칸_하나를_두_광석이_다투면_칸_전체를_거부하고_칸이_둘이면_둘_다_받는다()
        {
            // 칸 안은 구리 1m³ (아이템 1개), 위 칸은 철 1m³ (아이템 1개). RoomFor 는 종류마다 따로 세서 빈 칸 하나를 구리도 철도 자기 자리라고 답한다 —
            // 평탄화는 "받을 수 없으면 칸 전체 거부" 라서 종류를 합쳐 봐야 한다 (안 그러면 철이 누적기에 1 이 넘게 남은 채 칸이 다듬어진다).
            SetMaterialCells(Site, Above(Site, 1), BlockType.CopperOre);
            SetMaterialCells(Site + Vector3Int.up, Above(Site, 2), BlockType.IronOre);
            var before = (ushort[])F.Density.Clone();
            var materialBefore = (byte[])F.Material.Clone();

            var oneSlot = new Inventory(slotCount: 1);
            var ore = new OreCollector();
            Assert.AreEqual(Inventory.StackSize, oneSlot.RoomFor(ItemType.CopperOre));
            Assert.AreEqual(Inventory.StackSize, oneSlot.RoomFor(ItemType.IronOre), "무대 전제: 두 종류가 같은 빈 칸을 자기 자리로 센다");

            var plan = TerrainFlattener.TryFlatten(world, Site, Ctx(inv: oneSlot, ore: ore));
            Debug.Log($"[검증] 빈 칸 하나 + 구리 1m³ + 철 1m³: 사유 {plan.Refusal} / 막은 광석 {plan.RefusalMaterial}, 적용 {plan.Applied}, 변경 {plan.ChangeCount}");
            Assert.AreEqual(FlattenRefusal.InventoryFull, plan.Refusal);
            Assert.IsTrue(plan.RefusalMaterial == BlockType.CopperOre || plan.RefusalMaterial == BlockType.IronOre);
            Assert.IsFalse(plan.Applied);
            Assert.AreEqual(0, plan.ChangeCount);
            Assert.IsTrue(SameArrays(before, F.Density), "거부인데 밀도가 바뀌었다");
            Assert.IsTrue(materialBefore.SequenceEqual(F.Material));
            Assert.AreEqual(0f, ore.Remainder(BlockType.CopperOre));
            Assert.AreEqual(0f, ore.Remainder(BlockType.IronOre), "거부인데 광석이 누적기에 남았다");
            Assert.AreEqual(0, oneSlot.TotalCount());

            // 칸이 둘이면 둘 다 받는다
            var twoSlots = new Inventory(slotCount: 2);
            var accepted = TerrainFlattener.TryFlatten(world, Site, Ctx(inv: twoSlots, ore: ore));
            Assert.IsTrue(accepted.Applied, accepted.Reason);
            Assert.AreEqual(1, twoSlots.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(1, twoSlots.TotalCount(ItemType.IronOre));
            Assert.AreEqual(0f, ore.Remainder(BlockType.CopperOre), 1e-4f);
            Assert.AreEqual(0f, ore.Remainder(BlockType.IronOre), 1e-4f);
        }

        [Test]
        public void 광석_자리가_0이면_소수_몫만_나오는_작은_광석도_굴착처럼_거부한다()
        {
            // 굴착(PrepareLimits)은 자리 0 인 광석을 차단한다 — 부피가 1m³ 미만이어도. 평탄화(Fits)가 같은 규칙인지 본다.
            SetSample(Site, 0, 0, 0, Full, BlockType.IronOre);   // 0.125m³ 철 하나
            var inv = new Inventory(slotCount: 1);
            inv.Add(ItemType.CopperOre, Inventory.StackSize);    // 유일한 칸이 구리로 가득 → 철 자리 0
            Assert.AreEqual(0, inv.RoomFor(ItemType.IronOre));

            var plan = TerrainFlattener.Plan(world, Site, Ctx(inv: inv, ore: new OreCollector()));
            Assert.AreEqual(FlattenRefusal.InventoryFull, plan.Refusal);
            Assert.AreEqual(BlockType.IronOre, plan.RefusalMaterial);

            var blocked = new bool[256];
            var cap = new float[256];
            new OreCollector().PrepareLimits(inv, blocked, cap);
            Assert.IsTrue(blocked[(int)BlockType.IronOre], "굴착 쪽 규칙(blocked)과 어긋난다");
        }

        // ── 못 다듬는 재질 ──

        [TestCase(BlockType.CopperVein, PickaxeTier.Drill, FlattenRefusal.Vein, "광맥은 다듬을 수 없다")]
        [TestCase(BlockType.DiamondVein, PickaxeTier.Drill, FlattenRefusal.Vein, "광맥은 다듬을 수 없다")]
        [TestCase(BlockType.BedrockBottom, PickaxeTier.Drill, FlattenRefusal.Bottom, "더 깊이 팔 수 없다")]
        [TestCase(BlockType.BedrockA, PickaxeTier.Wood, FlattenRefusal.TierTooLow, "철 곡괭이 필요")]
        [TestCase(BlockType.BedrockB, PickaxeTier.Iron, FlattenRefusal.TierTooLow, "강철 곡괭이 필요")]
        [TestCase(BlockType.BedrockC, PickaxeTier.Steel, FlattenRefusal.TierTooLow, "드릴 필요")]
        public void 비우는_곳에_못_다듬는_재질이_있으면_칸_전체를_거부하고_아무것도_안_바뀐다(BlockType wall, PickaxeTier tier, FlattenRefusal expected, string text)
        {
            SetMaterialCells(Site, Above(Site, 2), wall);
            var before = (ushort[])F.Density.Clone();
            var materialBefore = (byte[])F.Material.Clone();

            var plan = TerrainFlattener.TryFlatten(world, Site, Ctx(tier));

            Debug.Log($"[검증] {wall} + {tier}: {plan.Refusal} / \"{plan.Reason}\"");
            Assert.AreEqual(expected, plan.Refusal);
            Assert.AreEqual(text, plan.Reason);
            Assert.AreEqual(wall, plan.RefusalMaterial);
            Assert.IsFalse(plan.Applied);
            Assert.IsTrue(SameArrays(before, F.Density));
            Assert.IsTrue(materialBefore.SequenceEqual(F.Material));
        }

        [Test]
        public void 티어가_충분하면_암반층도_다듬는다()
        {
            SetMaterialCells(Site, Above(Site, 2), BlockType.BedrockA);
            Assert.AreEqual(FlattenRefusal.TierTooLow, TerrainFlattener.Plan(world, Site, Ctx(PickaxeTier.Wood)).Refusal);
            var plan = TerrainFlattener.TryFlatten(world, Site, Ctx(PickaxeTier.Iron));
            Assert.IsTrue(plan.Applied, plan.Reason);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site));
        }

        [Test]
        public void 거부_우선순위_광맥이_티어_부족보다_앞이고_티어_부족은_가장_높은_요구를_알려_준다()
        {
            SetMaterialCells(Site, Above(Site, 2), BlockType.BedrockA);
            SetSample(Site, 0, 0, 1, Full, BlockType.CopperVein);   // 칸 안 위층(L1) 구석에 광맥 하나 — 칸(c) 자체는 엄격하다
            var plan = TerrainFlattener.Plan(world, Site, Ctx(PickaxeTier.Wood));
            Assert.AreEqual(FlattenRefusal.Vein, plan.Refusal, "광맥(영영 못 깎음)이 티어 부족보다 앞이다");

            SetSample(Site, 0, 0, 1, Full, BlockType.BedrockC);   // 광맥 대신 드릴 전용 암반
            plan = TerrainFlattener.Plan(world, Site, Ctx(PickaxeTier.Wood));
            Assert.AreEqual(FlattenRefusal.TierTooLow, plan.Refusal);
            Assert.AreEqual(BlockType.BedrockC, plan.RefusalMaterial, "가장 높은 요구 티어를 알려야 한다");
            Assert.AreEqual("드릴 필요", plan.Reason);
        }

        [Test]
        public void 머리_위_칸의_못_다듬는_재질은_거부하지_않고_넘어가며_칸은_다듬어진다()
        {
            // 위 칸(c+1) 구석에 다른 광맥 / 드릴 전용 암반 / 맵 바닥 암반이 있어도: 칸(c)은 설치 가능하게 다듬어지고 그 표본은 그대로 남는다.
            // (실측: 자연 광맥 436개 중 8개가 "추출기 칸은 막히지 않았는데 바로 위 칸이 다른 광맥" — 위 칸까지 엄격하면 영영 평탄화가 안 된다.)
            foreach (var blocker in new[] { BlockType.CopperVein, BlockType.BedrockC, BlockType.BedrockBottom })
            {
                FillCells(BoxMin, BoxMaxExclusive, Full, BlockType.WeakStone);
                SetSample(Site, 0, 1, 3, Full, blocker);   // 위 칸 윗층 구석
                SetSample(Site, 1, 1, 2, Full, blocker);   // 위 칸 아래층 구석
                int veinA = At(Site, 0, 1, 3), veinB = At(Site, 1, 1, 2);

                var plan = TerrainFlattener.TryFlatten(world, Site, Ctx(PickaxeTier.Wood));

                Assert.IsTrue(plan.Applied, $"{blocker}: {plan.Reason}");
                Assert.IsTrue(plan.HeadroomLimited, $"{blocker}: 머리 위를 다 못 비웠다고 알려야 한다");
                Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site), $"{blocker}: 칸 자체는 설치 가능");
                Assert.AreEqual(Full, F.Density[veinA], $"{blocker}: 못 다듬는 표본은 그대로");
                Assert.AreEqual((byte)blocker, F.Material[veinA]);
                Assert.AreEqual(Full, F.Density[veinB]);
                Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(PickaxeTier.Wood)).AlreadyFlat, "다시 하면 바뀌는 것이 없다(멱등)");
            }

            // 칸 안(c) 의 같은 재질은 여전히 거부 — 위 칸만 느슨하다
            FillCells(BoxMin, BoxMaxExclusive, Full, BlockType.WeakStone);
            SetSample(Site, 0, 1, 1, Full, BlockType.CopperVein);
            Assert.AreEqual(FlattenRefusal.Vein, TerrainFlattener.Plan(world, Site, Ctx(PickaxeTier.Wood)).Refusal);

            // 위 칸이 깎을 수 있는 재질이면 평소처럼 비운다 (HeadroomLimited 아님)
            FillCells(BoxMin, BoxMaxExclusive, Full, BlockType.WeakStone);
            var normal = TerrainFlattener.TryFlatten(world, Site, Ctx(PickaxeTier.Wood));
            Assert.IsTrue(normal.Applied, normal.Reason);
            Assert.IsFalse(normal.HeadroomLimited);
        }

        [Test]
        public void 못_바꾸는_단단한_바닥_위에서도_평면이_선다()
        {
            // 바닥(B0, B1)이 광맥 / 티어 모자란 암반 / 맵 최하단 바닥이어도 그대로 두고 그 위 칸만 다듬는다 — 바닥 표본은 안 바뀐다.
            foreach (var floor in new[] { BlockType.GoldVein, BlockType.BedrockB, BlockType.BedrockC })
            {
                FillCells(BoxMin, BoxMaxExclusive, Full, BlockType.WeakStone);
                SetMaterialCells(Site + Vector3Int.down, Above(Site, 0), floor);
                var floorSamples = new List<(int n, ushort d, byte m)>();
                for (int dz = 0; dz < Spm; dz++) for (int dx = 0; dx < Spm; dx++) for (int layer = -2; layer < 0; layer++)
                { int n = At(Site, dx, dz, layer); floorSamples.Add((n, F.Density[n], F.Material[n])); }

                var plan = TerrainFlattener.TryFlatten(world, Site, Ctx(PickaxeTier.Wood));

                Assert.IsTrue(plan.Applied, $"{floor} 바닥 위: {plan.Reason}");
                Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site), $"{floor} 바닥 위");
                foreach (var (n, d, m) in floorSamples)
                {
                    Assert.AreEqual(d, F.Density[n], $"{floor} 바닥 표본이 바뀌었다");
                    Assert.AreEqual(m, F.Material[n]);
                }
            }
        }

        [Test]
        public void 맵_최하단_바닥_암반은_다듬을_수_없고_그_바로_위_칸은_된다()
        {
            // 깊이 62~63 (y -64 ~ -62) = BedrockBottom. y=-62 칸은 지지 칸(y=-63, 맨 아래 바닥)이 그대로 바닥이 되어 평면이 선다.
            // 자연 지형의 광석 덩어리·광맥이 판정에 안 섞이게 이 자리의 재질을 지층 그대로 고르게 덮는다 (밀도는 건드리지 않는다).
            SetMaterialCells(new Vector3Int(28, -64, 28), new Vector3Int(33, -62, 33), BlockType.BedrockBottom);
            SetMaterialCells(new Vector3Int(28, -62, 28), new Vector3Int(33, -60, 33), BlockType.AbyssalStone);
            var inBottom = TerrainFlattener.Plan(world, new Vector3Int(30, -63, 30), Ctx(PickaxeTier.Drill));
            Assert.AreEqual(FlattenRefusal.Bottom, inBottom.Refusal);
            Assert.AreEqual("더 깊이 팔 수 없다", inBottom.Reason);
            var lowest = TerrainFlattener.Plan(world, new Vector3Int(30, -64, 30), Ctx(PickaxeTier.Drill));
            Assert.AreEqual(FlattenRefusal.Bottom, lowest.Refusal, "맵 맨 아래 칸: 칸 안이 바닥 암반이다");

            var above = TerrainFlattener.TryFlatten(world, new Vector3Int(30, -62, 30), Ctx(PickaxeTier.Wood));
            Assert.IsTrue(above.Applied, above.Reason);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, new Vector3Int(30, -62, 30)));
        }

        // ── 곡괭이 없음 ──

        [Test]
        public void 맨손은_깎을_게_있을_때만_거부하고_채우기만_하는_칸은_된다()
        {
            var bare = Ctx(hasPickaxe: false);

            var solid = TerrainFlattener.Plan(world, Site, bare);
            Assert.AreEqual(FlattenRefusal.NoPickaxe, solid.Refusal);
            Assert.AreEqual("곡괭이 필요", solid.Reason);
            Assert.AreEqual(0, solid.ChangeCount);

            var pitSite = new Vector3Int(24, -8, 24);
            StagePit(pitSite);
            var pit = TerrainFlattener.TryFlatten(world, pitSite, bare);
            Assert.IsTrue(pit.Applied, pit.Reason);
            Assert.AreEqual(0, pit.CarvedSamples);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, pitSite));
        }

        [Test]
        public void 맨손일_때_암반은_티어_부족으로_알려_준다()
        {
            // 우선순위: 못 다듬는 재질 (티어 부족은 맨손을 나무로 본다) → 곡괭이 없음
            SetMaterialCells(Site, Above(Site, 2), BlockType.BedrockA);
            Assert.AreEqual(FlattenRefusal.TierTooLow, TerrainFlattener.Plan(world, Site, Ctx(hasPickaxe: false)).Refusal);
        }

        // ── 보호 · 경사로 · 서 있는 자리 · 맵 경계 ──

        [Test]
        public void 설치물_칸과_지지_칸이_다듬을_범위에_걸리면_거부한다()
        {
            foreach (int dy in new[] { -1, 0, 1 })
            {
                var prot = new FakeProtectionSource(new Vector3Int(Site.x, Site.y + dy, Site.z));
                var plan = TerrainFlattener.Plan(world, Site, Ctx(protection: prot));
                Assert.AreEqual(FlattenRefusal.Protected, plan.Refusal, $"c{dy:+0;-0;+0} 칸이 보호인데 거부 안 했다");
                Assert.AreEqual("설치물이 있는 칸은 다듬을 수 없다", plan.Reason);
            }
            foreach (int dy in new[] { -2, 2 })
            {
                var prot = new FakeProtectionSource(new Vector3Int(Site.x, Site.y + dy, Site.z));
                Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(protection: prot)).Ok, $"c{dy:+0;-0} 칸은 건드리지 않는 칸이다");
            }
            var otherColumn = new FakeProtectionSource(new Vector3Int(Site.x + 1, Site.y, Site.z), new Vector3Int(Site.x, Site.y, Site.z + 1));
            Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(protection: otherColumn)).Ok, "옆 칸의 설치물은 이 칸을 막지 않는다");
        }

        [Test]
        public void 거부된_평탄화는_지형을_하나도_안_바꾼다()
        {
            var prot = new FakeProtectionSource(Site);
            var before = (ushort[])F.Density.Clone();
            int revision = world.Revision;
            var plan = TerrainFlattener.TryFlatten(world, Site, Ctx(protection: prot));
            Assert.IsFalse(plan.Ok);
            Assert.IsFalse(plan.Applied);
            Assert.IsFalse(TerrainFlattener.Apply(world, plan, Ctx(protection: prot)), "거부된 계획을 Apply 했더니 바뀌었다");
            Assert.IsTrue(SameArrays(before, F.Density));
            Assert.AreEqual(revision, world.Revision);
        }

        [Test]
        public void 입구_경사로_컬럼은_거부한다()
        {
            Vector3Int key = RailNetwork.SurfaceRampCell(5, 31);
            foreach (var cell in new[] { key, key + Vector3Int.up, key + Vector3Int.down })   // 표면 칸 · 그 위 · 바로 아래(위 칸이 경사로 칸)
            {
                var plan = TerrainFlattener.Plan(world, cell, Ctx(PickaxeTier.Drill));
                Assert.AreEqual(FlattenRefusal.RampColumn, plan.Refusal, $"{cell}");
                Assert.AreEqual("입구 경사로는 다듬을 수 없다", plan.Reason);
            }
            Assert.AreNotEqual(FlattenRefusal.RampColumn, TerrainFlattener.Plan(world, key + Vector3Int.down * 2, Ctx(PickaxeTier.Drill)).Refusal, "경사로 밑 갱도는 보통 칸이다");
            Assert.AreNotEqual(FlattenRefusal.RampColumn, TerrainFlattener.Plan(world, new Vector3Int(1, 0, 31), Ctx(PickaxeTier.Drill)).Refusal, "경사로 위 이음 칸");
            Assert.AreNotEqual(FlattenRefusal.RampColumn, TerrainFlattener.Plan(world, new Vector3Int(12, -5, 31), Ctx(PickaxeTier.Drill)).Refusal, "착지면");
        }

        [Test]
        public void 서_있는_자리는_채울_표본과_캡슐이_겹칠_때만_거부한다()
        {
            StagePit(Site);   // 바닥은 y=-10
            const float r = 0.35f, h = 1.7f;

            // 구덩이 바닥에 서 있다 — 채울 자리 한가운데
            var inPit = PlayerCapsule.At(new Vector3(20.5f, -10f, 20.5f), r, h);
            var plan = TerrainFlattener.Plan(world, Site, Ctx(player: inPit));
            Assert.AreEqual(FlattenRefusal.StandingSpot, plan.Refusal);
            Assert.AreEqual("서 있는 자리는 다듬을 수 없다", plan.Reason);

            // 칸에서 옆으로 충분히 떨어져 있다
            Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(player: PlayerCapsule.At(new Vector3(22.5f, -10f, 20.5f), r, h))).Ok, "옆에 서 있는 것까지 막으면 안 된다");

            // 새 바닥 평면(y=-8)에 발이 정확히 닿아 있다 (허용), 0.3m 파묻혀 있다 (거부)
            Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(player: PlayerCapsule.At(new Vector3(20.5f, -8f, 20.5f), r, h))).Ok, "새 바닥 평면에 정확히 선 건 겹침이 아니다");
            Assert.AreEqual(FlattenRefusal.StandingSpot, TerrainFlattener.Plan(world, Site, Ctx(player: PlayerCapsule.At(new Vector3(20.5f, -8.3f, 20.5f), r, h))).Refusal);

            // 캡슐 정보가 없으면(Present=false) 검사하지 않는다
            Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(player: default)).Ok);
        }

        /// <summary>차량 충돌 캡슐 (VehicleYard.CapsuleOf 와 같은 모양: 반지름 r+skin = E/2, 발 skin 아래부터 유효 높이). foot 은 차량 발(CC 원점)이 아니라 이 캡슐의 발바닥이다.</summary>
        static PlayerCapsule VehicleCapsule(VehicleKind kind, Vector3 capsuleFoot) =>
            PlayerCapsule.At(capsuleFoot, VehicleSpec.EffectiveWidth(kind) * 0.5f, VehicleSpec.EffectiveHeight(kind));

        [Test]
        public void 차량_캡슐이_채울_자리와_겹치면_거부하고_옆이나_새_바닥_평면_위면_허용한다()
        {
            StagePit(Site);   // 바닥은 y=-10, 채우면 y=-8
            var density = (ushort[])F.Density.Clone();
            var material = (byte[])F.Material.Clone();

            // 구덩이 바닥에 ATV 가 서 있다 — 채울 자리 한가운데
            var inPit = new List<PlayerCapsule> { VehicleCapsule(VehicleKind.Atv, new Vector3(20.5f, -10f, 20.5f)) };
            var plan = TerrainFlattener.Plan(world, Site, Ctx(vehicles: inPit));
            Assert.AreEqual(FlattenRefusal.VehicleInTheWay, plan.Refusal);
            Assert.AreEqual("차가 있어서 다듬을 수 없다", plan.Reason);
            Assert.AreEqual(TerrainFlattener.VehicleInTheWayReason, TerrainFlattener.ReasonOf(FlattenRefusal.VehicleInTheWay));
            Assert.AreEqual(0, plan.ChangeCount, "거부된 계획은 변경이 0 이다 (원자성)");

            // 거부는 지형을 하나도 안 바꾼다 (TryFlatten 이 곧바로 적용하는 길도)
            var tried = TerrainFlattener.TryFlatten(world, Site, Ctx(vehicles: inPit));
            Assert.IsFalse(tried.Applied);
            Assert.IsTrue(SameArrays(density, F.Density) && material.SequenceEqual(F.Material), "거부했는데 지형이 바뀌었다");

            // 옆에 충분히 떨어져 서 있다 (캡슐 반지름 0.85 가 칸 [20,21] 에 안 닿는다)
            var beside = new List<PlayerCapsule> { VehicleCapsule(VehicleKind.Atv, new Vector3(22.5f, -10f, 20.5f)) };
            Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(vehicles: beside)).Ok, "옆에 서 있는 차까지 막으면 안 된다");

            // 새 바닥 평면(y=-8)에 정확히 닿아 서 있다 (허용), 0.3m 파묻혀 있다 (거부)
            var onFloor = new List<PlayerCapsule> { VehicleCapsule(VehicleKind.Atv, new Vector3(20.5f, -8f, 20.5f)) };
            Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(vehicles: onFloor)).Ok, "새 바닥 평면에 정확히 선 건 겹침이 아니다");
            var sunk = new List<PlayerCapsule> { VehicleCapsule(VehicleKind.Atv, new Vector3(20.5f, -8.3f, 20.5f)) };
            Assert.AreEqual(FlattenRefusal.VehicleInTheWay, TerrainFlattener.Plan(world, Site, Ctx(vehicles: sunk)).Refusal);

            // 트럭은 더 크다 — 같은 자리에서 ATV 는 안 닿고 트럭은 닿는다 (반지름 0.85 vs 1.275, 칸 끝 21 에서 1.2 떨어진 중심)
            var atvNear = new List<PlayerCapsule> { VehicleCapsule(VehicleKind.Atv, new Vector3(22.2f, -10f, 20.5f)) };
            var truckNear = new List<PlayerCapsule> { VehicleCapsule(VehicleKind.SmallTruck, new Vector3(22.2f, -10f, 20.5f)) };
            Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(vehicles: atvNear)).Ok, "ATV 반지름 0.85: 칸 끝에서 1.2 떨어진 차는 안 닿는다");
            Assert.AreEqual(FlattenRefusal.VehicleInTheWay, TerrainFlattener.Plan(world, Site, Ctx(vehicles: truckNear)).Refusal, "트럭 반지름 1.275 는 닿는다");

            // 차량이 여럿이면 하나만 겹쳐도 거부, 비었거나 null 이거나 Present=false 면 검사하지 않는다
            var two = new List<PlayerCapsule> { VehicleCapsule(VehicleKind.Atv, new Vector3(26.5f, -10f, 20.5f)), VehicleCapsule(VehicleKind.SmallTruck, new Vector3(20.5f, -10f, 20.5f)) };
            Assert.AreEqual(FlattenRefusal.VehicleInTheWay, TerrainFlattener.Plan(world, Site, Ctx(vehicles: two)).Refusal);
            Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(vehicles: new List<PlayerCapsule>())).Ok, "빈 목록");
            Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(vehicles: null)).Ok, "null 목록");
            var absent = new List<PlayerCapsule> { default };
            Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(vehicles: absent)).Ok, "Present=false 는 건너뛴다");

            // 우선순위: 서 있는 플레이어가 먼저다 (둘 다 겹쳐도 사유는 서 있는 자리)
            var both = Ctx(player: PlayerCapsule.At(new Vector3(20.5f, -10f, 20.5f), 0.35f, 1.7f), vehicles: inPit);
            Assert.AreEqual(FlattenRefusal.StandingSpot, TerrainFlattener.Plan(world, Site, both).Refusal);
        }

        [Test]
        public void 차량이_이미_평평한_칸_위에_서_있으면_평탄화는_허용이고_차량_목록이_있어도_계획은_할당이_없다()
        {
            // 평평한 칸 위의 차: 고체가 새로 안 생기니 겹침을 볼 일이 없다
            FillCells(Site, Above(Site, 2), 0);
            var onFlat = new List<PlayerCapsule> { VehicleCapsule(VehicleKind.Atv, new Vector3(20.5f, -8f, 20.5f)) };
            var flat = TerrainFlattener.Plan(world, Site, Ctx(vehicles: onFlat));
            Assert.IsTrue(flat.AlreadyFlat, flat.Reason);

            // 구덩이 + 차량 목록으로 거부되는 계획을 반복해도 할당이 없다
            StagePit(Site);
            var inPit = new List<PlayerCapsule> { VehicleCapsule(VehicleKind.Atv, new Vector3(20.5f, -10f, 20.5f)) };
            var plan = new FlattenPlan();
            var ctx = Ctx(PickaxeTier.Iron, inv: new Inventory(), ore: new OreCollector(), protection: new NoAllocProtection(), vehicles: inPit);
            for (int i = 0; i < 200; i++) TerrainFlattener.Plan(world, Site, ctx, plan);
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 2000; i++) TerrainFlattener.Plan(world, Site, ctx, plan);
            long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(FlattenRefusal.VehicleInTheWay, plan.Refusal);
            Assert.Less(allocated, 1024, "차량 캡슐 검사가 프레임마다 할당한다");
        }

        [Test]
        public void 이미_평평한_칸_위에_서_있는_건_괜찮고_한_열만_홈이_있어도_바닥_높이에_서_있으면_된다()
        {
            // 평평한 칸: 바닥 위에 선 채로 평탄화 (고체가 새로 안 생긴다)
            FillCells(Site, Above(Site, 2), 0);
            var onFlat = Ctx(player: PlayerCapsule.At(new Vector3(20.5f, -8f, 20.5f), 0.35f, 1.7f));
            var flat = TerrainFlattener.Plan(world, Site, onFlat);
            Assert.IsTrue(flat.AlreadyFlat, flat.Reason);

            // 한 열만 0.5m 홈 (B0 가 비었다): 발이 바닥 평면에 있어도 홈 위 — 새 고체가 발바닥에 닿을 뿐 겹치지 않는다
            SetSample(Site, 0, 0, -1, 0);
            var notch = TerrainFlattener.Plan(world, Site, Ctx(player: PlayerCapsule.At(new Vector3(20.25f, -8f, 20.25f), 0.35f, 1.7f)));
            Assert.IsTrue(notch.Ok, notch.Reason);
            Assert.AreEqual(1, notch.SolidGainSamples);
        }

        [Test]
        public void 맵_밖과_맵_경계는_거부하고_지표_칸은_다듬을_수_있다()
        {
            var drill = Ctx(PickaxeTier.Drill);
            SetMaterialCells(new Vector3Int(28, -3, 28), new Vector3Int(33, 0, 33), BlockType.Dirt);   // 지표 흙 (자연 지형의 우연한 광석·광맥이 안 섞이게)

            foreach (var cell in new[] { new Vector3Int(30, 1, 30), new Vector3Int(30, 5, 30), new Vector3Int(-1, -5, 31), new Vector3Int(WorldSettings.SizeX, -5, 31), new Vector3Int(30, -5, -1), new Vector3Int(30, WorldSettings.MinY - 1, 30) })
            {
                var plan = TerrainFlattener.Plan(world, cell, drill);
                Assert.AreEqual(FlattenRefusal.OutOfMap, plan.Refusal, cell.ToString());
                Assert.AreEqual("맵 밖은 다듬을 수 없다", plan.Reason);
            }

            // 자연 광산 윗면 칸(y=0): 이미 평평하다 — 맵 위 표본은 이미 공기라 쓸 게 없다
            var top = TerrainFlattener.Plan(world, new Vector3Int(30, 0, 30), drill);
            Assert.IsTrue(top.AlreadyFlat, top.Reason);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, new Vector3Int(30, 0, 30)));

            // 지표 바로 아래 칸(y=-1): 위 칸이 맵 위쪽 하늘이어도 칸 안만 비우면 된다
            var surface = TerrainFlattener.TryFlatten(world, new Vector3Int(30, -1, 30), drill);
            Assert.IsTrue(surface.Applied, surface.Reason);
            Assert.AreEqual(8, surface.CarvedSamples, "지표 칸은 열 4개 x (칸 안 두 층) 만 깎인다");
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, new Vector3Int(30, -1, 30)));
        }

        [Test]
        public void 광산_윗면_칸은_긁힌_바닥도_다듬을_수_있다()
        {
            // 광산 윗면 칸(y=0) 의 칸 안 아래층(L0)은 맵 위쪽 하늘이라 값이 고정(0.25)이다. 곡괭이가 윗면을 긁으면 바닥(B0)이 파이거나 솟는데,
            // PlacementGround 는 "평탄화 도구로 다듬을 수 있다" 고 안내하므로 도구도 실제로 다듬어야 한다 (B-2 conveyor-machine 슬라이스가 거짓 안내를 실측).
            var drill = Ctx(PickaxeTier.Drill);
            var top = new Vector3Int(30, 0, 30);
            SetMaterialCells(new Vector3Int(28, -3, 28), new Vector3Int(33, 0, 33), BlockType.Dirt);
            PlacementGround.Base(top, out int i0, out int j0, out int k0);
            const int Natural = DensityScale.Full * 3 / 4;   // 자연 윗면 표본 0.75

            // 움푹: 한 열의 B0 가 0.4 (공기) → NoFloor
            SetSample(top, 1, 1, -1, DensityScale.FromFloat(0.4f));
            Assert.AreEqual(PlacementGround.Verdict.NoFloor, PlacementGround.Evaluate(F, top));
            var dent = TerrainFlattener.TryFlatten(world, top, drill);
            Assert.IsTrue(dent.Applied, dent.Reason);
            Assert.AreEqual(Natural, F.DensityAt(i0 + 1, j0 - 1, k0 + 1), "움푹한 열의 바닥이 자연 윗면 값(0.75)으로 채워져야 한다");
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, top));

            // 솟음: 한 열의 B0 가 Full (등치면이 +0.083m) → Uneven → 0.75 로 되돌린다 (깎임으로 센다)
            SetSample(top, 0, 0, -1, Full);
            Assert.AreEqual(PlacementGround.Verdict.Uneven, PlacementGround.Evaluate(F, top));
            var bump = TerrainFlattener.TryFlatten(world, top, drill);
            Assert.IsTrue(bump.Applied, bump.Reason);
            Assert.AreEqual(1, bump.CarvedSamples);
            Assert.AreEqual(Natural, F.DensityAt(i0, j0 - 1, k0));
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, top));

            // 멱등: 이미 평평하면 아무것도 안 바뀐다
            int revision = world.Revision;
            var again = TerrainFlattener.TryFlatten(world, top, drill);
            Assert.IsTrue(again.AlreadyFlat, again.Reason);
            Assert.AreEqual(revision, world.Revision);
        }

        [Test]
        public void 거부_우선순위는_보호_경사로_서_있는_자리_맵_경계_재질_곡괭이_인벤_순이다()
        {
            // 모든 사유를 한꺼번에 건 칸에서 하나씩 풀어 나간다.
            Vector3Int ramp = RailNetwork.SurfaceRampCell(5, 31);
            var prot = new FakeProtectionSource(ramp);
            var capsule = PlayerCapsule.At(new Vector3(5.5f, ramp.y - 0.4f, 31.5f), 0.35f, 1.7f);
            var full = new Inventory(slotCount: 1);
            full.Add(ItemType.CopperOre, Inventory.StackSize);

            Assert.AreEqual(FlattenRefusal.Protected, TerrainFlattener.Plan(world, ramp, Ctx(hasPickaxe: false, inv: full, ore: new OreCollector(), protection: prot, player: capsule)).Refusal);
            Assert.AreEqual(FlattenRefusal.RampColumn, TerrainFlattener.Plan(world, ramp, Ctx(hasPickaxe: false, inv: full, ore: new OreCollector(), player: capsule)).Refusal);

            // 아래부터는 약한 돌 상자 안 Site 에서: 서 있는 자리 → 재질 → 곡괭이 → 인벤
            StagePit(Site);
            var inPit = PlayerCapsule.At(new Vector3(20.5f, -10f, 20.5f), 0.35f, 1.7f);
            SetSample(Site, 0, 0, 1, Full, BlockType.CopperVein);   // 광맥 하나 (칸 안 위층 — 비울 곳)
            SetSample(Site, 1, 0, 3, Full, BlockType.CopperOre);    // 구리 하나 (위 칸 — 비울 곳)
            Assert.AreEqual(FlattenRefusal.StandingSpot, TerrainFlattener.Plan(world, Site, Ctx(PickaxeTier.Wood, hasPickaxe: false, inv: full, ore: new OreCollector(), player: inPit)).Refusal);
            Assert.AreEqual(FlattenRefusal.Vein, TerrainFlattener.Plan(world, Site, Ctx(PickaxeTier.Wood, hasPickaxe: false, inv: full, ore: new OreCollector())).Refusal);
            SetSample(Site, 0, 0, 1, 0);   // 광맥 치움
            Assert.AreEqual(FlattenRefusal.NoPickaxe, TerrainFlattener.Plan(world, Site, Ctx(PickaxeTier.Wood, hasPickaxe: false, inv: full, ore: new OreCollector())).Refusal);
            Assert.AreEqual(FlattenRefusal.InventoryFull, TerrainFlattener.Plan(world, Site, Ctx(PickaxeTier.Wood, inv: full, ore: new OreCollector())).Refusal);
            Assert.IsTrue(TerrainFlattener.Plan(world, Site, Ctx(PickaxeTier.Wood, inv: new Inventory(), ore: new OreCollector())).Ok);
        }

        // ── 임의 시작 모양 (속성 검사) ──

        [Test]
        public void 임의의_시작_모양_400개에서_평탄화하면_항상_설치_판정이_통과하고_회계와_멱등이_맞다()
        {
            var rng = new System.Random(20261004);
            var mats = new[] { BlockType.WeakStone, BlockType.Dirt, BlockType.CopperOre, BlockType.IronOre, BlockType.GoldOre, BlockType.HardStone, BlockType.BedrockA, BlockType.Air };
            var ctx = Ctx(PickaxeTier.Drill);

            int ok = 0, alreadyFlat = 0, noChange = 0, exactIso = 0, oreSamplesAltered = 0;
            for (int trial = 0; trial < 400; trial++)
            {
                var cell = new Vector3Int(14 + rng.Next(0, 12), -12 + rng.Next(0, 8), 14 + rng.Next(0, 12));
                PlacementGround.Base(cell, out int bi, out int bj, out int bk);
                var footprint = Footprint(cell);

                // 발자국 6층 x 열 4개 = 24표본을 임의의 밀도·재질로
                foreach (int n in footprint)
                {
                    int roll = rng.Next(0, 12);
                    int d;
                    switch (roll)
                    {
                        case 0: case 1: case 2: d = 0; break;
                        case 3: d = rng.Next(1, Iso); break;
                        case 4: d = Iso - 1; break;
                        case 5: d = Iso; break;
                        case 6: d = Iso + 1; break;
                        case 7: d = rng.Next(Iso, Full + 1); break;
                        case 8: case 9: d = Full; break;
                        case 10: d = Full * 3 / 4; break;
                        default: d = Full / 4; break;
                    }
                    F.Density[n] = (ushort)d;
                    F.Material[n] = (byte)mats[rng.Next(0, mats.Length)];
                    if (d == Iso) exactIso++;
                }

                // 이웃 둘레(발자국 밖) 스냅샷 — 안 바뀌어야 한다
                var ring = new List<(int n, ushort d, byte m)>();
                for (int k = bk - 2; k < bk + 4; k++) for (int j = bj - 4; j < bj + 6; j++) for (int i = bi - 2; i < bi + 4; i++)
                {
                    int n = DensityField.Index(i, j, k);
                    if (!footprint.Contains(n)) ring.Add((n, F.Density[n], F.Material[n]));
                }
                var densityBefore = footprint.ToDictionary(n => n, n => F.Density[n]);
                var materialBefore = footprint.ToDictionary(n => n, n => F.Material[n]);
                long sumBefore = footprint.Sum(n => (long)F.Density[n]);
                double oreBefore = OreMassIn(footprint);

                var plan = TerrainFlattener.Plan(world, cell, ctx);
                Assert.IsTrue(plan.Ok, $"#{trial} {cell}: {plan.Reason}");
                TerrainFlattener.Apply(world, plan, ctx);

                // 설치 판정 · 위 한 칸 비움
                Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, cell, out float dev), $"#{trial} {cell}: 평탄화 뒤 설치 판정 (편차 {dev:0.0000})");
                Assert.IsTrue(IsClear(cell + Vector3Int.up), $"#{trial} {cell}: 위 한 칸이 안 비었다");

                // 질량 회계: 정수 합으로 정확히, 부피는 float 합 오차 안에서
                long sumAfter = footprint.Sum(n => (long)F.Density[n]);
                long deltaFromPlan = plan.Changes.Take(plan.ChangeCount).Sum(c => (long)c.NewDensity - c.OldDensity);
                Assert.AreEqual(sumAfter - sumBefore, deltaFromPlan, $"#{trial}: 밀도 합 변화가 계획과 다르다");
                double massDelta = (sumAfter - sumBefore) * (double)DensityScale.Inverse * WorldSettings.SampleVolume;
                Assert.AreEqual(massDelta, plan.FilledVolume - plan.RemovedVolume, 1e-4, $"#{trial}: 채운 부피 - 깎인 부피가 질량 변화와 다르다");
                Assert.AreEqual(plan.RemovedVolume, plan.RemovedByMaterial.Sum(), 1e-4, $"#{trial}: 재질별 합이 전체와 다르다");

                // 변경 목록 == 실제로 바뀐 표본, 재질은 공기였던 표본이 오를 때만 바뀐다, 광석 밀도는 고체였던 표본이 아니면 늘지 않는다
                foreach (int n in footprint)
                {
                    bool densityChanged = F.Density[n] != densityBefore[n];
                    var change = plan.Changes.Take(plan.ChangeCount).FirstOrDefault(c => c.Index == n);
                    Assert.AreEqual(densityChanged, change.NewDensity != change.OldDensity && plan.Changes.Take(plan.ChangeCount).Any(c => c.Index == n), $"#{trial}: 변경 목록과 실제가 다르다");
                    if (F.Material[n] != materialBefore[n])
                    {
                        Assert.IsTrue(densityChanged, $"#{trial}: 밀도가 안 바뀌는 표본의 재질이 바뀌었다");
                        Assert.Greater(F.Density[n], densityBefore[n]);
                        Assert.Less(densityBefore[n], Iso, "고체였던 표본의 재질을 덮어썼다");
                        Assert.AreEqual((byte)WorldSettings.BlockAtDepth(TerrainGenerator.DepthOfLayer(DensityField_J(n))), F.Material[n]);
                    }
                    if (BlockDatabase.IsOre((BlockType)F.Material[n]) && densityChanged)
                    {
                        oreSamplesAltered++;
                        Assert.IsTrue(F.Density[n] < densityBefore[n] || densityBefore[n] >= Iso, $"#{trial}: 광석 표본의 밀도가 공기에서 올랐다 (복제)");
                    }
                }
                // 광석 질량은 (이미 고체인 광석 표본을 올리는 경우 — B0 가 정확히 Iso — 를 빼면) 늘지 않는다
                double solidOreRaise = plan.Changes.Take(plan.ChangeCount)
                    .Where(c => BlockDatabase.IsOre((BlockType)c.NewMaterial) && c.OldDensity >= Iso && c.NewDensity > c.OldDensity)
                    .Sum(c => (c.NewDensity - c.OldDensity) * (double)DensityScale.Inverse * WorldSettings.SampleVolume);
                Assert.LessOrEqual(OreMassIn(footprint), oreBefore + solidOreRaise + 1e-9, $"#{trial}: 광석 질량이 늘었다 (광석 복제)");
                foreach (var (n, d, m) in ring)
                {
                    Assert.AreEqual(d, F.Density[n], $"#{trial}: 발자국 밖 표본이 바뀌었다");
                    Assert.AreEqual(m, F.Material[n]);
                }

                // 멱등
                int revision = world.Revision;
                var second = TerrainFlattener.Plan(world, cell, ctx);
                Assert.IsTrue(second.AlreadyFlat, $"#{trial}: 두 번째 계획에 변경이 남았다 ({second.ChangeCount})");
                Assert.IsFalse(TerrainFlattener.Apply(world, second, ctx));
                Assert.AreEqual(revision, world.Revision);

                ok++;
                if (plan.ChangeCount == 0) noChange++;
                if (second.AlreadyFlat) alreadyFlat++;
            }
            Debug.Log($"[검증] 임의 시작 모양 400개: 평탄화 뒤 설치 판정 통과 {ok}개, 처음부터 변경 0 이었던 것 {noChange}개, 두 번째 계획이 변경 0 이었던 것 {alreadyFlat}개, 정확히 Iso 인 표본 {exactIso}개 포함, 광석 재질 표본이 바뀐 횟수 {oreSamplesAltered}");
            Assert.AreEqual(400, ok);
            Assert.AreEqual(400, alreadyFlat);
            Assert.Greater(exactIso, 0, "무대 전제: B0 가 정확히 Iso 인 경우가 섞여야 한다");
        }

        /// <summary>표본 인덱스에서 j 층 인덱스.</summary>
        static int DensityField_J(int n) => n / (DensityField.SX * DensityField.SZ);

        // ── 재질 변화분(세이브) 대상 ──

        [Test]
        public void 재질_바이트가_바뀐_표본은_계획의_재질_변경_목록과_정확히_같다()
        {
            StagePit(Site);
            SetMaterialCells(Site + Vector3Int.down * 2, Above(Site, 1), BlockType.IronOre);   // 구덩이 표본에 묵은 철
            SetSample(Site, 1, 0, 2, Full, BlockType.Dirt);                                           // 위 칸에 흙 한 표본 (깎임, 재질 그대로)
            var materialBefore = (byte[])F.Material.Clone();
            var densityBefore = (ushort[])F.Density.Clone();

            var plan = TerrainFlattener.TryFlatten(world, Site, Ctx());
            Assert.IsTrue(plan.Applied, plan.Reason);

            var materialChanged = new HashSet<int>();
            for (int n = 0; n < F.Material.Length; n++) if (F.Material[n] != materialBefore[n]) materialChanged.Add(n);
            var planned = plan.Changes.Take(plan.ChangeCount).Where(c => c.NewMaterial != c.OldMaterial).Select(c => c.Index).ToList();
            CollectionAssert.AreEquivalent(planned, materialChanged.ToList());
            Assert.AreEqual(plan.MaterialChangeCount, materialChanged.Count);
            Assert.AreEqual(12, materialChanged.Count, "B1, B0, L0 열 4개");
            foreach (int n in materialChanged) Assert.AreNotEqual(densityBefore[n], F.Density[n], "재질만 바뀌는 표본은 없다");
            Assert.AreEqual((byte)BlockType.Dirt, F.Material[At(Site, 1, 0, 2)], "깎인 표본의 재질은 그대로다 (깎기도 재질을 안 쓴다)");
            Debug.Log($"[검증] 재질 변화분 대상: 재질 바이트가 바뀐 표본 {materialChanged.Count}개 = 계획의 재질 변경 {planned.Count}개 (전부 밀도가 오르는 공기 표본)");
        }

        // ── 연속 평탄화: 경사를 계단으로 ──

        [Test]
        public void 연속_평탄화로_45도_경사를_계단으로_맞춘다()
        {
            // 약한 돌 속 45° 오르막 (x 가 1 늘 때 표면이 1 오른다) 위에 칸 7개를 차례로 평탄화한다.
            BuildSlope45();
            var cells = Enumerable.Range(16, 7).Select(x => new Vector3Int(x, x - 28, 20)).ToList();   // (16,-12) ... (22,-6)
            int notOkBefore = cells.Count(c => PlacementGround.Evaluate(F, c) != PlacementGround.Verdict.Ok);
            Assert.GreaterOrEqual(notOkBefore, 6, "무대 전제: 경사 위 칸은 설치 판정을 못 넘는다");

            var ctx = Ctx(PickaxeTier.Wood, inv: new Inventory(), ore: new OreCollector());
            double carved = 0, filled = 0;
            var sb = new StringBuilder();
            foreach (var c in cells)
            {
                var plan = TerrainFlattener.TryFlatten(world, c, ctx);
                Assert.IsTrue(plan.Applied, $"{c}: {plan.Reason}");
                carved += plan.RemovedVolume; filled += plan.FilledVolume;
                sb.Append($"{c.x}:y{c.y}(깎 {plan.CarvedSamples}/채 {plan.FilledSamples}) ");
            }
            // 칸 7개가 모두 (나중에 평탄화한 이웃 때문에 안 깨지고) 설치 판정을 통과하고, 이웃끼리 한 칸씩 계단
            foreach (var c in cells)
            {
                Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, c), $"{c}: 계단 칸이 설치 판정을 못 넘는다");
                Assert.IsTrue(IsClear(c + Vector3Int.up), $"{c}: 위 한 칸이 안 비었다");
            }
            for (int i = 1; i < cells.Count; i++) Assert.AreEqual(cells[i - 1].y + 1, cells[i].y, "계단은 한 칸씩 오른다");

            // 두 번째 쓸기는 전부 변경 0
            int revision = world.Revision;
            foreach (var c in cells) Assert.IsTrue(TerrainFlattener.Plan(world, c, ctx).AlreadyFlat, $"{c}: 두 번째 쓸기에 변경이 남았다");
            Assert.AreEqual(revision, world.Revision);

            // 걸어 올라갈 수 있는 모양: 이웃 계단 칸의 바닥 높이를 밀도 장에서 직접 마칭해 확인
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                Assert.IsTrue(VoxelRaycast.Raycast(world, new Vector3(c.x + 0.5f, c.y + 1.5f, c.z + 0.5f), Vector3.down, 3f, out var hit));
                Assert.AreEqual(c.y, hit.Point.y, 0.02f, $"{c} 의 바닥 높이");
            }
            Debug.Log($"[검증] 45° 경사 계단 7칸: 평탄화 전 설치 판정 실패 {notOkBefore}칸 → 전부 통과, 깎인 부피 합 {carved:0.00}m³ / 채운 부피 합 {filled:0.00}m³\n        {sb}");
        }

        /// <summary>x 가 1 늘 때 표면이 1 오르는 45° 경사를 약한 돌 속에 만든다 (표면 y = x - 28). 칸 (x, x-28) 의 왼쪽 아래 모서리가 표면에 놓인다.</summary>
        void BuildSlope45()
        {
            var min = new Vector3Int(14, -14, 18);
            var max = new Vector3Int(26, 0, 25);
            SampleRange(min, max, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1);
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                float x = WorldSettings.SampleCenter(i), y = WorldSettings.SampleCenterY(j);
                float sd = (y - (x - 28f)) / Mathf.Sqrt(2f);   // 경사 평면까지 부호 있는 거리 (위쪽 = 공기)
                int n = DensityField.Index(i, j, k);
                F.Density[n] = DensityScale.FromSignedDistance(sd);
                F.Material[n] = (byte)BlockType.WeakStone;
            }
            world.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
        }

        // ── 비용 · 할당 ──

        [Test]
        public void 평탄화_한_칸의_비용을_잰다_청크_경계에_걸친_칸()
        {
            // (8,-8,8) 은 표본 (16,112,16) 부터라 청크 경계가 세 축 모두에서 칸 안을 지난다 — 재메쉬 청크가 8개(최악)다.
            var cell = new Vector3Int(8, -8, 8);
            var min = new Vector3Int(4, -12, 4);
            var max = new Vector3Int(13, -3, 13);
            FillCells(min, max, Full, BlockType.WeakStone);
            world.FlushDirtyChunks();
            var ctx = Ctx(PickaxeTier.Drill, inv: new Inventory(), ore: new OreCollector());

            const int reps = 20;
            var planUs = new List<double>(); var applyUs = new List<double>(); var flushMs = new List<double>(); var meshMs = new List<double>(); var colMs = new List<double>();
            var rebuilt = new List<int>();
            var plan = new FlattenPlan();
            for (int rep = 0; rep < reps; rep++)
            {
                FillCells(min, max, Full, BlockType.WeakStone);   // 되돌린다 (시간 안 잰다)
                world.FlushDirtyChunks();

                long t0 = Stopwatch.GetTimestamp();
                TerrainFlattener.Plan(world, cell, ctx, plan);
                long t1 = Stopwatch.GetTimestamp();
                Assert.IsTrue(TerrainFlattener.Apply(world, plan, ctx));
                long t2 = Stopwatch.GetTimestamp();
                int n = world.FlushDirtyChunks();
                long t3 = Stopwatch.GetTimestamp();

                planUs.Add((t1 - t0) * 1e6 / Stopwatch.Frequency);
                applyUs.Add((t2 - t1) * 1e6 / Stopwatch.Frequency);
                flushMs.Add((t3 - t2) * 1000.0 / Stopwatch.Frequency);
                meshMs.Add(world.LastFlushMeshMs);
                colMs.Add(world.LastFlushColliderMs);
                rebuilt.Add(n);
            }

            // 비교용: 같은 자리 드릴 깎기 틱 하나(깎기 + 같은 재메쉬)
            var carver = new TerrainCarver();
            var carve = new CarveResult();
            var carveTick = new List<double>();
            for (int rep = 0; rep < reps; rep++)
            {
                FillCells(min, max, Full, BlockType.WeakStone);
                world.FlushDirtyChunks();
                long t0 = Stopwatch.GetTimestamp();
                carver.Carve(world, new Vector3(9f, -7f, 9f), 1.6f, 16f * 0.05f, PickaxeTier.Drill, null, null, carve);
                world.FlushDirtyChunks();
                carveTick.Add((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
            }

            Debug.Log($"[검증] 평탄화 한 칸 비용 (cell {cell}, {reps}회 평균, 깎는 표본 {plan.CarvedSamples}개 · 깎인 부피 {plan.RemovedVolume:0.0}m³): " +
                      $"계획 {planUs.Average():0.0}us (p95 {Pct(planUs, 0.95):0.0}) / 적용(쓰기+더티) {applyUs.Average():0.0}us / 재메쉬+업로드+콜라이더 {flushMs.Average():0.00}ms (메쉬 {meshMs.Average():0.00} + 콜라이더 {colMs.Average():0.00}, 재생성 청크 평균 {rebuilt.Average():0.0}개 / 최대 {rebuilt.Max()}개)\n" +
                      $"        합계(적용 + 재메쉬) 평균 {(applyUs.Average() / 1000.0 + flushMs.Average()):0.00}ms / p95 {Pct(applyUs.Zip(flushMs, (a, f) => a / 1000.0 + f).ToList(), 0.95):0.00}ms — 비교: 같은 자리 드릴 깎기 틱(깎기+같은 재메쉬) 평균 {carveTick.Average():0.00}ms / p95 {Pct(carveTick, 0.95):0.00}ms, 프레임 예산 16.67ms");
            Assert.GreaterOrEqual(rebuilt.Max(), 8, "청크 경계에 걸친 칸이라 8개가 다시 만들어져야 한다");
            Assert.Less(planUs.Average(), 500.0, "계획이 프레임마다 2~3번 도는데 500us 를 넘는다");
            // 비용의 거의 전부는 재메쉬(청크 8개)다 — 같은 자리 굴착 틱과 같은 수준이어야 하고, 프레임 예산은 중앙값으로 본다
            // (다른 Unity 가 CPU 를 나눠 쓰면 p95 가 4~5배로 튄다 — p95 는 로그로만 남긴다).
            var totals = applyUs.Zip(flushMs, (a, f) => a / 1000.0 + f).ToList();
            Assert.Less(Pct(totals, 0.5), 16.67, "평탄화 한 칸(적용+재메쉬)의 중앙값이 프레임 예산을 넘는다");
            Assert.Less(totals.Average(), carveTick.Average() * 2.5 + 3.0, "평탄화 한 칸이 같은 자리 드릴 깎기 틱보다 훨씬 비싸다");
        }

        static double Pct(List<double> values, double p)
        {
            var s = values.OrderBy(x => x).ToArray();
            return s[Mathf.Clamp(Mathf.CeilToInt((float)(p * s.Length)) - 1, 0, s.Length - 1)];
        }

        [Test]
        public void 재사용_계획은_프레임마다_돌려도_할당이_없다()
        {
            StagePit(Site);
            var plan = new FlattenPlan();
            var ctx = Ctx(PickaxeTier.Iron, inv: new Inventory(), ore: new OreCollector(), protection: new NoAllocProtection(), player: PlayerCapsule.At(new Vector3(30f, -8f, 30f), 0.35f, 1.7f));
            for (int i = 0; i < 200; i++) TerrainFlattener.Plan(world, Site, ctx, plan);   // 워밍업 (JIT)

            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 2000; i++) TerrainFlattener.Plan(world, Site, ctx, plan);
            long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
            Debug.Log($"[검증] 평탄화 계획 2000번 할당 {allocated}바이트");
            Assert.Less(allocated, 1024, "재사용 계획이 할당한다 — 고스트·안내가 프레임마다 부른다");
        }

        sealed class NoAllocProtection : IProtectionSource
        {
            public bool IsCellProtected(Vector3Int cell) => false;
        }

        // ── 시간 스위치 ──

        [Test]
        public void 시간_스위치를_켜면_작업량_초만큼_머물러야_적용되고_기본은_즉시다()
        {
            // 기본(0): 즉시
            var immediate = TerrainFlattener.Plan(world, Site, Ctx());
            Assert.AreEqual(0f, TerrainFlattener.SecondsPerWork);
            Assert.AreEqual(0f, immediate.RequiredSeconds);
            Assert.AreEqual(2.0f * 1.2f, immediate.Work, 1e-2f, "작업량 = 깎인 부피 2m³ x 약한 돌 경도 1.2");

            TerrainFlattener.SecondsPerWork = 1f;
            var ctx = Ctx(PickaxeTier.Iron, speed: 2f);
            var plan = TerrainFlattener.TryFlatten(world, Site, ctx);
            Assert.IsTrue(plan.Ok);
            Assert.AreEqual(2.0f * 1.2f / 2f, plan.RequiredSeconds, 1e-2f, "필요 시간 = 작업량 / 도구 배율");
            Assert.IsFalse(plan.Applied, "머물러야 하는 설정인데 곧바로 적용됐다");
            Assert.AreEqual(PlacementGround.Verdict.Buried, PlacementGround.Evaluate(F, Site));

            var dwell = new FlattenDwell();
            Assert.IsFalse(dwell.Advance(plan, 0.5f));
            Assert.IsFalse(dwell.Advance(plan, 0.5f));
            Assert.AreEqual(1.0f, dwell.Elapsed, 1e-5f);
            // 다른 칸으로 옮기면 처음부터
            var other = TerrainFlattener.Plan(world, new Vector3Int(24, -8, 24), ctx);
            Assert.IsFalse(dwell.Advance(other, 0.5f));
            Assert.AreEqual(0.5f, dwell.Elapsed, 1e-5f, "칸이 바뀌면 시간을 처음부터 센다");
            Assert.IsFalse(dwell.Advance(plan, 0.5f));
            Assert.IsFalse(dwell.Advance(plan, 0.5f));
            Assert.IsTrue(dwell.Advance(plan, 0.3f), "1.3초 ≥ 필요 1.2초");
            Assert.IsTrue(TerrainFlattener.Apply(world, plan, ctx));
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Site));
            Assert.AreEqual(0f, dwell.Elapsed, "적용 뒤에는 처음부터");

            // 시간이 0 인 계획(이미 평평·거부)은 Advance 가 true 를 주지 않는다
            Assert.IsFalse(dwell.Advance(TerrainFlattener.Plan(world, Site, ctx), 1f));
            // 스위치가 꺼져 있으면(기본) 곧바로 true
            TerrainFlattener.SecondsPerWork = 0f;
            var instant = TerrainFlattener.Plan(world, new Vector3Int(24, -8, 24), ctx);
            Assert.IsTrue(new FlattenDwell().Advance(instant, 0f));
        }

        // ── 컨텍스트 ──

        [Test]
        public void 미너에서_만든_컨텍스트는_곡괭이_인벤_광석_회계_보호를_그대로_가져온다()
        {
            var go = new GameObject("MinerForContext");
            try
            {
                var miner = go.AddComponent<PlayerMiner>();
                miner.pickaxe = PickaxeTier.Steel;
                miner.Inventory = new Inventory();
                var prot = new FakeProtectionSource();
                miner.Protection = prot;

                var ctx = FlattenContext.Of(miner);
                Assert.AreEqual(PickaxeTier.Steel, ctx.Tier);
                Assert.IsTrue(ctx.HasPickaxe);
                Assert.AreEqual(miner.CarveSpeed, ctx.WorkSpeed);
                Assert.AreSame(miner.Inventory, ctx.Inventory);
                Assert.AreSame(miner.Ore, ctx.Ore, "굴착과 평탄화가 같은 광석 누적기를 써야 한다");
                Assert.AreSame(prot, ctx.Protection);
                Assert.IsFalse(ctx.Player.Present);

                miner.Unequip();
                Assert.IsFalse(FlattenContext.Of(miner).HasPickaxe);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void 한국어_사유_문구는_사유마다_다르고_티어_문구는_굴착과_같다()
        {
            var texts = new[]
            {
                TerrainFlattener.ReasonOf(FlattenRefusal.Protected), TerrainFlattener.ReasonOf(FlattenRefusal.RampColumn), TerrainFlattener.ReasonOf(FlattenRefusal.StandingSpot),
                TerrainFlattener.ReasonOf(FlattenRefusal.VehicleInTheWay),
                TerrainFlattener.ReasonOf(FlattenRefusal.OutOfMap), TerrainFlattener.ReasonOf(FlattenRefusal.Vein), TerrainFlattener.ReasonOf(FlattenRefusal.Bottom),
                TerrainFlattener.ReasonOf(FlattenRefusal.TierTooLow, BlockType.BedrockA), TerrainFlattener.ReasonOf(FlattenRefusal.NoPickaxe), TerrainFlattener.ReasonOf(FlattenRefusal.InventoryFull),
            };
            Assert.AreEqual(texts.Length, texts.Distinct().Count(), "사유 문구가 겹친다");
            Assert.IsTrue(texts.All(t => !string.IsNullOrEmpty(t)));
            Assert.IsNull(TerrainFlattener.ReasonOf(FlattenRefusal.None));
            Assert.AreEqual(MiningBlockerText.Of(MiningBlocker.TierTooLow, BlockType.BedrockB), TerrainFlattener.ReasonOf(FlattenRefusal.TierTooLow, BlockType.BedrockB));
            Assert.AreEqual(MiningBlockerText.Of(MiningBlocker.NoPickaxe, BlockType.Air), TerrainFlattener.ReasonOf(FlattenRefusal.NoPickaxe));
        }
    }
}
