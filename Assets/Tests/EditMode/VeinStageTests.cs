using System.Diagnostics;
using NUnit.Framework;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// <see cref="VeinStage"/> (광맥·추출기 무대 도우미, TestSupport 어셈블리)의 계약 — 7개 테스트 파일에 복사돼 있던 FindVein/DigExtractorCell 의
    /// 단일 출처. 호환 층(GetBlock)을 쓰지 않는 성질만 여기서 본다. 옛 전수 스캔과 같은 광맥·같은 밀도를 고르는지는
    /// CellStageLegacyEquivalenceTests 가 호환 층이 살아 있는 동안 증명한다. (AimAtVein 은 GameBootstrap 이 필요해 EditMode 에서 못 본다 — PlayMode 소비 테스트가 증명한다.)
    /// </summary>
    public class VeinStageTests
    {
        GameObject host;
        VoxelWorld world;
        DensityField pristine;
        DensityField F => world.Field;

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
        public void Reset()
        {
            world.Field.CopyFrom(pristine);
            world.RebuildVeinOverrides(null);   // 치트/가짜 광맥 원점 표도 처음으로
        }

        /// <summary>지도 전체의 광맥 재질을 지층 재질로 덮어 광맥이 하나도 없는 월드를 만든다 (밀도는 그대로).</summary>
        void WipeVeins() => CellStage.FillMaterial(world, new Vector3Int(0, WorldSettings.MinY, 0),
                                                   new Vector3Int(WorldSettings.SizeX, WorldSettings.Depth, WorldSettings.SizeZ), BlockType.WeakStone);

        /// <summary>
        /// start 에서 옆(x)으로 밀며 3x(3*stack)x3 상자가 자연 광맥의 좌표 해시 영역과 안 겹치는 원점을 찾는다.
        /// 광맥 재질을 지워도 TryGetVeinOriginAt 은 해시를 먼저 보므로, 겹치면 심은 광맥의 원점이 자연 광맥으로 읽힌다.
        /// </summary>
        public static Vector3Int FreeOrigin(int seed, Vector3Int start, int stack = 1)
        {
            for (int shift = 0; shift < WorldSettings.SizeX - 4; shift++)
            {
                var o = new Vector3Int(2 + (start.x + shift) % (WorldSettings.SizeX - 6), start.y, start.z);
                bool free = true;
                for (int dy = 0; dy < VeinDistribution.VeinSize * stack && free; dy++)
                for (int dz = 0; dz < VeinDistribution.VeinSize && free; dz++)
                for (int dx = 0; dx < VeinDistribution.VeinSize && free; dx++)
                    if (VeinDistribution.TryGetVeinOrigin(o.x + dx, o.y + dy, o.z + dz, seed, out _, out _)) free = false;
                if (free) return o;
            }
            Assert.Fail("자연 광맥과 안 겹치는 자리를 못 찾았다");
            return default;
        }

        [Test]
        public void Find_는_광맥을_찾고_추출기_칸을_설치_가능_상태로_준비한다()
        {
            var sw = Stopwatch.StartNew();
            Assert.IsTrue(VeinStage.Find(world, out var origin, out var type));
            double ms = sw.Elapsed.TotalMilliseconds;

            Assert.IsTrue(VeinDistribution.IsVein(type));
            Assert.IsTrue(world.TryGetVeinOriginAt(origin.x, origin.y, origin.z, out var again, out var againType));
            Assert.AreEqual(origin, again);
            Assert.AreEqual(type, againType);

            var c = Extractor.CellOf(origin);
            Assert.Less(c.y, 0, "자연 광맥의 추출기 칸은 지하다");
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, c, out float dev),
                            $"준비된 추출기 칸 {c} 이 설치 가능이 아니다");
            Assert.AreEqual(0f, dev, 1e-4f, "광맥 윗면은 평평하다");
            Assert.Greater(PlacementGround.CountSupportMaterial(F, c, type), 0, "추출기 칸 바로 아래는 그 광맥이어야 한다");
            Debug.Log($"[검증] VeinStage.Find(DeepFirst) → {type} 원점 {origin}, 추출기 칸 {c} = Ok, 찾는 데 {ms:0.0}ms");
        }

        [Test]
        public void Find_prepare_false_는_지형을_바꾸지_않는다()
        {
            Assert.IsTrue(VeinStage.Find(world, out var origin, out _, prepare: false));
            Assert.IsTrue(SameDensity(F, pristine), "prepare:false 인데 지형이 바뀌었다");

            Assert.AreEqual(PlacementGround.Verdict.Buried, PlacementGround.Evaluate(F, Extractor.CellOf(origin)),
                            "준비 전 추출기 칸은 흙·돌에 묻혀 있어야 한다");
            Assert.IsTrue(VeinStage.PrepareExtractorCell(world, origin));
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Extractor.CellOf(origin)));
        }

        [Test]
        public void DeepFirst_는_가장_깊은_광맥을_ShallowFirst_는_가장_얕은_광맥을_고른다()
        {
            Assert.IsTrue(VeinStage.Find(world, out var deep, out _, VeinStage.Order.DeepFirst, prepare: false));
            Assert.IsTrue(VeinStage.Find(world, out var shallow, out _, VeinStage.Order.ShallowFirst, prepare: false));
            Debug.Log($"[검증] DeepFirst 원점 {deep} / ShallowFirst 원점 {shallow}");
            Assert.Less(deep.y, shallow.y, "깊은 쪽부터가 얕은 쪽부터보다 더 깊어야 한다");
        }

        [Test]
        public void minDepth_는_ShallowFirst_에서_얕은_칸을_건너뛴다()
        {
            Assert.IsTrue(VeinStage.Find(world, out var any, out _, VeinStage.Order.ShallowFirst, prepare: false));
            Assert.IsTrue(VeinStage.Find(world, out var deepEnough, out _, VeinStage.Order.ShallowFirst, minDepth: 20, prepare: false));
            Assert.GreaterOrEqual(WorldSettings.DepthOf(deepEnough.y), 20, "minDepth 보다 얕게만 걸친 광맥이다");
            Assert.Less(any.y, 0);
            Assert.LessOrEqual(deepEnough.y, any.y, "minDepth 를 걸면 더 깊은 광맥이 뽑혀야 한다");
        }

        [Test]
        public void margin_은_추출기_칸_사방이_맵_안이고_지하인_광맥만_고른다()
        {
            Assert.IsTrue(VeinStage.Find(world, out var origin, out _, margin: 5));
            var c = Extractor.CellOf(origin);
            Assert.GreaterOrEqual(c.x - 5, 0);
            Assert.GreaterOrEqual(c.z - 5, 0);
            Assert.Less(c.x + 5, WorldSettings.SizeX);
            Assert.Less(c.z + 5, WorldSettings.SizeZ);
            Assert.Less(c.y, 0);
        }

        [Test]
        public void 광맥이_없으면_false_이다()
        {
            WipeVeins();
            Assert.IsFalse(VeinStage.Find(world, out _, out _));
            Assert.IsFalse(VeinStage.Find(world, out _, out _, VeinStage.Order.ShallowFirst, naturalOnly: true));
        }

        [Test]
        public void Plant_는_가짜_광맥을_심고_원점_조회와_추출기_칸_준비까지_한다()
        {
            WipeVeins();
            var origin = FreeOrigin(world.seed, new Vector3Int(30, -40, 30));
            Assert.IsTrue(VeinStage.Plant(world, origin, BlockType.IronVein));

            for (int dy = 0; dy < VeinDistribution.VeinSize; dy++)
            for (int dz = 0; dz < VeinDistribution.VeinSize; dz++)
            for (int dx = 0; dx < VeinDistribution.VeinSize; dx++)
            {
                var cell = origin + new Vector3Int(dx, dy, dz);
                Assert.AreEqual(BlockType.IronVein, CellStage.TypeOf(world, cell), $"{cell}");
                Assert.IsTrue(world.TryGetVeinOriginAt(cell.x, cell.y, cell.z, out var o, out var t), $"{cell}");
                Assert.AreEqual(origin, o);
                Assert.AreEqual(BlockType.IronVein, t);
            }
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(F, Extractor.CellOf(origin)), "추출기 칸 준비");
            Assert.IsFalse(VeinStage.Plant(world, origin, BlockType.IronVein), "같은 자리에 또 심으면 실패");
        }

        [Test]
        public void Find_는_심은_광맥을_DeepFirst_로는_찾고_naturalOnly_로는_못_찾는다()
        {
            // 자연 광맥을 치우고 하나만 심으면 그것만 남는다.
            WipeVeins();
            var planted = FreeOrigin(world.seed, new Vector3Int(10, -60, 10));
            Assert.IsTrue(VeinStage.Plant(world, planted, BlockType.GoldVein));

            Assert.IsTrue(VeinStage.Find(world, out var found, out var type, prepare: false));
            Assert.AreEqual(planted, found);
            Assert.AreEqual(BlockType.GoldVein, type);

            Assert.IsFalse(VeinStage.Find(world, out _, out _, VeinStage.Order.ShallowFirst, naturalOnly: true),
                           "naturalOnly 는 좌표 해시가 아는 광맥만 본다(치트로 심은 것은 모른다)");
        }

        [Test]
        public void 위에_다른_광맥이_쌓여_막힌_광맥은_준비도_Find_도_건너뛴다()
        {
            WipeVeins();
            var lower = FreeOrigin(world.seed, new Vector3Int(30, -30, 30), stack: 2);
            var upper = lower + new Vector3Int(0, VeinDistribution.VeinSize, 0);   // 아래 광맥의 추출기 칸(lower + (1,3,1)) 이 이 안에 든다
            Assert.IsTrue(VeinStage.Plant(world, lower, BlockType.CopperVein));
            Assert.IsTrue(VeinStage.Plant(world, upper, BlockType.IronVein));

            Assert.IsFalse(VeinStage.PrepareExtractorCell(world, lower), "위 광맥이 막은 광맥인데 준비됐다고 한다");
            Assert.IsTrue(VeinStage.PrepareExtractorCell(world, upper));

            Assert.IsTrue(VeinStage.Find(world, out var found, out var type));
            Assert.AreEqual(upper, found, "막힌 아래 광맥을 건너뛰고 위 광맥을 골라야 한다");
            Assert.AreEqual(BlockType.IronVein, type);
        }

        static bool SameDensity(DensityField a, DensityField b)
        {
            for (int n = 0; n < a.Density.Length; n++)
                if (a.Density[n] != b.Density[n]) return false;
            return true;
        }
    }
}
