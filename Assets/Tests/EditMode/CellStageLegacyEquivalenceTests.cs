using System.Diagnostics;
using NUnit.Framework;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// **일회용 증명 — 호환 층(VoxelWorld.GetBlock/SetBlock)이 살아 있는 동안에만 가능한 검증.**
    /// 새 테스트 도우미(<see cref="CellStage"/>/<see cref="VeinStage"/>)가 옛 호환 층과 **표본 단위로 같은 결과**를 내는지, 같은 시드 월드 두 개에
    /// 옛 <c>SetBlock</c> 과 새 도우미를 각각 적용해 밀도·재질 전 표본을 정수로 비교한다. 이게 통과해야 AimRig·MiningRig 와 수백 개 소비 테스트의
    /// 무대 치환(호환 층 호출 → CellStage)이 "같은 무대" 라고 말할 수 있다.
    ///
    /// **B-2 정리 슬라이스는 호환 층(GetBlock/SetBlock/CountSolid)을 지울 때 이 파일을 통째로 지운다** — 증명할 상대(옛 층)가 사라지기 때문이다.
    /// 이 파일 밖의 CellStageTests·VeinStageTests 는 호환 층 없이 성립하는 성질이라 남는다.
    ///
    /// 알려진 의도적 차이(아래 두 테스트가 못 박는다): 옛 SetBlock 은 칸이 이미 그 종류 다수결이면 아무것도 안 했다. 새 ClearCell/FillCell 은 항상 쓴다.
    /// 그래서 동등성은 "옛 SetBlock 이 실제로 썼을 때 같은 결과" 로 증명한다.
    /// </summary>
    public class CellStageLegacyEquivalenceTests
    {
        GameObject hostOld, hostNew;
        VoxelWorld worldOld, worldNew;   // 같은 시드. Old 에는 호환 층을, New 에는 새 도우미를 적용한다.
        DensityField pristine;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            worldOld = TerrainTestHelpers.NewWorld(out hostOld);
            worldNew = TerrainTestHelpers.NewWorld(out hostNew);
            pristine = new DensityField();
            pristine.CopyFrom(worldOld.Field);
            Assert.IsTrue(TerrainTestHelpers.SameDensity(worldOld, worldNew, out string why), "무대: 같은 시드인데 두 월드가 다르다: " + why);
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            if (hostOld != null) Object.DestroyImmediate(hostOld);
            if (hostNew != null) Object.DestroyImmediate(hostNew);
        }

        [SetUp]
        public void Reset()
        {
            worldOld.Field.CopyFrom(pristine);
            worldNew.Field.CopyFrom(pristine);
            worldOld.RebuildVeinOverrides(null);
            worldNew.RebuildVeinOverrides(null);
        }

        static readonly BlockType[] FillMaterials =
        {
            BlockType.Dirt, BlockType.WeakStone, BlockType.HardStone, BlockType.BedrockA, BlockType.CopperOre,
            BlockType.IronVein, BlockType.DiamondVein, BlockType.Quartzite, BlockType.BedrockBottom,
        };

        void AssertSameSamples(string what)
        {
            Assert.IsTrue(TerrainTestHelpers.SameDensity(worldOld, worldNew, out string d), $"{what}: 밀도가 다르다 — {d}");
            Assert.IsTrue(TerrainTestHelpers.SameMaterial(worldOld, worldNew, out string m), $"{what}: 재질이 다르다 — {m}");
        }

        static Vector3Int RandomCell(System.Random rng) =>
            new Vector3Int(rng.Next(0, WorldSettings.SizeX), rng.Next(WorldSettings.MinY, 0), rng.Next(0, WorldSettings.SizeZ));

        // ── 쓰기 동등성 ──

        [Test]
        public void ClearCell_은_옛_SetBlock_Air_와_전_표본이_같다()
        {
            var rng = new System.Random(101);
            int wrote = 0;
            const int ops = 500;
            for (int op = 0; op < ops; op++)
            {
                var c = RandomCell(rng);
                if (!worldOld.SetBlock(c, BlockType.Air)) continue;   // 옛 층이 안 쓴 칸은 비교 대상이 아니다(아래 차이 테스트)
                wrote++;
                Assert.IsTrue(CellStage.ClearCell(worldNew, c), $"{c}: 옛 층은 썼는데 ClearCell 은 바뀐 게 없다고 한다");
            }
            Debug.Log($"[검증] ClearCell vs 옛 SetBlock(Air): {ops}번 중 옛 층이 쓴 {wrote}번의 결과가 전 표본(밀도 {pristine.Density.Length:N0} + 재질) 정수 비교로 같다");
            Assert.Greater(wrote, ops * 8 / 10, "무대: 옛 층이 거의 안 썼다 — 비교가 공허하다");
            AssertSameSamples("ClearCell");
        }

        [Test]
        public void FillCell_은_옛_SetBlock_고체_와_전_표본이_같다_표면_칸의_솟음까지()
        {
            var rng = new System.Random(202);
            int wrote = 0, surfaceWrote = 0;
            const int ops = 500;
            for (int op = 0; op < ops; op++)
            {
                // 표면 칸(y=-1)을 일부러 많이 섞는다 — 옛 층도 Full 로 채워 +8cm 솟았고, 새 FillCell 도 똑같이 그래야 1:1 대체다.
                var c = op % 5 == 0 ? new Vector3Int(rng.Next(0, WorldSettings.SizeX), -1, rng.Next(0, WorldSettings.SizeZ)) : RandomCell(rng);
                var mat = FillMaterials[rng.Next(FillMaterials.Length)];
                if (!worldOld.SetBlock(c, mat)) continue;
                wrote++;
                if (c.y == -1) surfaceWrote++;
                Assert.IsTrue(CellStage.FillCell(worldNew, c, mat), $"{c} {mat}");
            }
            Debug.Log($"[검증] FillCell vs 옛 SetBlock(고체): {ops}번 중 옛 층이 쓴 {wrote}번(표면 칸 {surfaceWrote}번 포함) 전 표본 같다");
            Assert.Greater(wrote, ops * 8 / 10);
            Assert.Greater(surfaceWrote, 20, "무대: 표면 칸 비교가 부족하다");
            AssertSameSamples("FillCell");
        }

        [Test]
        public void 섞은_연산열도_전_표본이_같고_읽기는_맵_전체에서_옛_GetBlock_과_같다()
        {
            var rng = new System.Random(303);
            int wrote = 0;
            for (int op = 0; op < 1500; op++)
            {
                var c = RandomCell(rng);
                var mat = rng.Next(3) == 0 ? BlockType.Air : FillMaterials[rng.Next(FillMaterials.Length)];
                if (!worldOld.SetBlock(c, mat)) continue;
                wrote++;
                if (mat == BlockType.Air) CellStage.ClearCell(worldNew, c); else CellStage.FillCell(worldNew, c, mat);
            }
            AssertSameSamples("섞은 연산열");

            AssertTypeOfMatchesGetBlock("연산열 뒤");   // 흩뜨리기 전: 쓰기 연산만 반영된 상태

            // 표본 단위로 흩뜨린다(부분 밀도·재질 동률·Iso 경계값) — 같은 값을 두 월드에 직접 쓴다.
            var scramble = new System.Random(404);
            ushort[] densities = { 0, DensityScale.Full, (ushort)DensityScale.Iso, (ushort)(DensityScale.Iso - 1), (ushort)(DensityScale.Iso + 1), 3000, 9000, 24576 };
            for (int s = 0; s < 8000; s++)
            {
                var c = RandomCell(scramble);
                int n = WorldSettings.SamplesPerMeter;
                int i = c.x * n + scramble.Next(n), j = (c.y - WorldSettings.MinY) * n + scramble.Next(n), k = c.z * n + scramble.Next(n);
                int idx = DensityField.Index(i, j, k);
                ushort d = scramble.Next(3) == 0 ? (ushort)scramble.Next(0, DensityScale.Full + 1) : densities[scramble.Next(densities.Length)];
                byte m = (byte)FillMaterials[scramble.Next(FillMaterials.Length)];
                worldOld.Field.Density[idx] = worldNew.Field.Density[idx] = d;
                worldOld.Field.Material[idx] = worldNew.Field.Material[idx] = m;
            }
            AssertTypeOfMatchesGetBlock("흩뜨린 상태");
            Debug.Log($"[검증] 섞은 연산 {wrote}번 + 표본 8000개 흩뜨리기 뒤 CellStage.TypeOf == 옛 GetBlock (맵 전체 {WorldSettings.TotalBlocks:N0} 칸)");
        }

        [Test]
        public void 처음_상태에서도_TypeOf_는_맵_전체에서_옛_GetBlock_과_같다()
        {
            AssertTypeOfMatchesGetBlock("처음 상태(트렌치·광석 덩어리·광맥·지표 포함)");
        }

        void AssertTypeOfMatchesGetBlock(string state)
        {
            long solid = 0;
            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
            {
                var c = new Vector3Int(x, y, z);
                BlockType expected = worldOld.GetBlock(x, y, z);
                BlockType got = CellStage.TypeOf(worldNew, c);
                if (expected != got) Assert.Fail($"{state}: TypeOf({c}) = {got}, 옛 GetBlock = {expected}");
                Assert.AreEqual(BlockDatabase.IsSolid(expected), CellStage.IsSolid(worldNew, c), $"{state}: IsSolid({c})");
                if (BlockDatabase.IsSolid(expected)) solid++;
            }
            Assert.Greater(solid, 0);
        }

        // ── 알려진 의도적 차이 ──

        [Test]
        public void 옛_SetBlock_Air_가_안_건드리는_공기_다수결_칸에서_ClearCell_은_남은_표본까지_비운다()
        {
            var c = new Vector3Int(20, -8, 20);
            worldOld.SetBlock(c, BlockType.Air);
            CellStage.ClearCell(worldNew, c);
            int n = WorldSettings.SamplesPerMeter;
            int idx = DensityField.Index(c.x * n, (c.y - WorldSettings.MinY) * n, c.z * n);
            worldOld.Field.Density[idx] = worldNew.Field.Density[idx] = 3000;   // 공기 다수결이지만 표본 하나가 남았다
            Assert.AreEqual(BlockType.Air, worldOld.GetBlock(c));

            Assert.IsFalse(worldOld.SetBlock(c, BlockType.Air), "옛 층은 공기 다수결 칸을 안 건드린다");
            Assert.AreEqual(3000, worldOld.Field.Density[idx]);
            Assert.IsTrue(CellStage.ClearCell(worldNew, c), "새 ClearCell 은 남은 표본까지 비운다");
            Assert.AreEqual(0, worldNew.Field.Density[idx]);
        }

        [Test]
        public void 옛_SetBlock_이_안_건드리는_같은_종류_표면_칸에서_FillCell_은_Full_로_채워_솟는다()
        {
            var surface = new Vector3Int(30, -1, 30);
            Assert.AreEqual(BlockType.Dirt, worldOld.GetBlock(surface), "무대: 표면 칸은 흙");
            Assert.IsFalse(worldOld.SetBlock(surface, BlockType.Dirt), "옛 층은 같은 종류면 안 건드린다 → 표면이 안 솟는다");
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(worldOld.Field, surface + Vector3Int.up));

            Assert.IsTrue(CellStage.FillCell(worldNew, surface, BlockType.Dirt), "새 FillCell 은 항상 Full 로 쓴다 — 표면 칸엔 SurfaceFill 을 써라");
            Assert.AreEqual(PlacementGround.Verdict.Uneven, PlacementGround.Evaluate(worldNew.Field, surface + Vector3Int.up));
        }

        // ── VeinStage vs 옛 전수 스캔 ──
        // 아래 Old* 는 7개 테스트 파일에 복사돼 있던 FindVein/DigExtractorCell 을 그대로 옮긴 것이다(GetBlock 전수 스캔).

        static bool OldDig(VoxelWorld world, Vector3Int origin)
        {
            var c = Extractor.CellOf(origin);
            if (c.y >= 0 || !WorldSettings.InBounds(c.x, c.y, c.z)) return true;
            if (VeinDistribution.IsVein(world.GetBlock(c.x, c.y, c.z))) return false;
            world.SetBlock(c.x, c.y, c.z, BlockType.Air);
            return true;
        }

        /// <summary>ConveyorTests/AimPlacement/Hotbar/ConveyorPlacement/Demolition 의 FindVein (+ ConveyorTests.FindVeinWithMargin).</summary>
        static bool OldFindDeep(VoxelWorld world, int margin, out Vector3Int origin, out BlockType type)
        {
            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
            {
                if (!VeinDistribution.IsVein(world.GetBlock(x, y, z))) continue;
                if (!world.TryGetVeinOriginAt(x, y, z, out origin, out type)) continue;
                if (margin > 0)
                {
                    var c = Extractor.CellOf(origin);
                    if (c.x - margin < 0 || c.z - margin < 0) continue;
                    if (c.x + margin >= WorldSettings.SizeX || c.z + margin >= WorldSettings.SizeZ) continue;
                    if (c.y >= 0) continue;
                }
                if (!OldDig(world, origin)) continue;
                return true;
            }
            origin = default; type = BlockType.Air;
            return false;
        }

        /// <summary>MachineTests.FindVein(minDepth) / MineInstallGateTests.FindVein — 얕은 쪽부터, 해시 전용.</summary>
        static bool OldFindShallow(VoxelWorld world, int minDepth, out Vector3Int origin, out BlockType type)
        {
            for (int y = -1; y >= WorldSettings.MinY; y--)
            {
                if (WorldSettings.DepthOf(y) < minDepth) continue;
                for (int z = 0; z < WorldSettings.SizeZ; z++)
                for (int x = 0; x < WorldSettings.SizeX; x++)
                {
                    if (!VeinDistribution.IsVein(world.GetBlock(x, y, z))) continue;
                    if (!VeinDistribution.TryGetVeinOrigin(x, y, z, world.seed, out origin, out type)) continue;
                    var c = Extractor.CellOf(origin);
                    if (c.y < 0 && WorldSettings.InBounds(c.x, c.y, c.z))
                    {
                        if (VeinDistribution.IsVein(world.GetBlock(c.x, c.y, c.z))) continue;
                        world.SetBlock(c.x, c.y, c.z, BlockType.Air);
                    }
                    return true;
                }
            }
            origin = default; type = BlockType.Air;
            return false;
        }

        void AssertSameVein(bool oldFound, Vector3Int oldOrigin, BlockType oldType, bool newFound, Vector3Int newOrigin, BlockType newType, string what)
        {
            Assert.AreEqual(oldFound, newFound, what);
            Assert.AreEqual(oldOrigin, newOrigin, $"{what}: 고른 광맥 원점이 다르다");
            Assert.AreEqual(oldType, newType, $"{what}: 광종이 다르다");
            AssertSameSamples(what + " — 추출기 칸 준비 뒤");
            Debug.Log($"[검증] {what}: 옛 스캔과 같은 광맥 {newType} @ {newOrigin}, 준비 뒤 전 표본 같다");
        }

        [Test]
        public void VeinStage_DeepFirst_는_옛_스캔과_같은_광맥을_고르고_같은_칸을_판다()
        {
            bool of = OldFindDeep(worldOld, 0, out var oo, out var ot);
            bool nf = VeinStage.Find(worldNew, out var no, out var nt);
            AssertSameVein(of, oo, ot, nf, no, nt, "DeepFirst");
        }

        [Test]
        public void VeinStage_margin_5_는_옛_FindVeinWithMargin_과_같다()
        {
            bool of = OldFindDeep(worldOld, 5, out var oo, out var ot);
            bool nf = VeinStage.Find(worldNew, out var no, out var nt, margin: 5);
            AssertSameVein(of, oo, ot, nf, no, nt, "DeepFirst margin 5");
        }

        [TestCase(0)]
        [TestCase(10)]
        [TestCase(25)]
        [TestCase(45)]
        public void VeinStage_ShallowFirst_naturalOnly_는_옛_MachineTests_FindVein_과_같다(int minDepth)
        {
            bool of = OldFindShallow(worldOld, minDepth, out var oo, out var ot);
            bool nf = VeinStage.Find(worldNew, out var no, out var nt, VeinStage.Order.ShallowFirst, naturalOnly: true, minDepth: minDepth);
            AssertSameVein(of, oo, ot, nf, no, nt, $"ShallowFirst minDepth {minDepth}");
        }

        [Test]
        public void 심은_광맥이_있어도_옛_스캔과_같은_선택이다()
        {
            // 가장 깊은 곳(y=-63)에 두 월드 모두 production PlaceVein 으로 심는다. DeepFirst 는 이걸 먼저 잡고 ShallowFirst/naturalOnly 는 무시한다.
            var planted = VeinStageTests.FreeOrigin(worldOld.seed, new Vector3Int(10, -63, 10));
            Assert.IsTrue(worldOld.PlaceVein(planted, BlockType.GoldVein));
            Assert.IsTrue(VeinStage.Plant(worldNew, planted, BlockType.GoldVein));

            bool of = OldFindDeep(worldOld, 0, out var oo, out var ot);
            bool nf = VeinStage.Find(worldNew, out var no, out var nt);
            AssertSameVein(of, oo, ot, nf, no, nt, "심은 광맥 + DeepFirst");
            Assert.AreEqual(planted, no, "심은 광맥이 가장 깊으니 DeepFirst 가 먼저 잡아야 한다");

            bool sf = OldFindShallow(worldOld, 0, out var so, out var st);
            bool nsf = VeinStage.Find(worldNew, out var nso, out var nst, VeinStage.Order.ShallowFirst, naturalOnly: true);
            AssertSameVein(sf, so, st, nsf, nso, nst, "심은 광맥 + ShallowFirst naturalOnly");
            Assert.AreNotEqual(planted, nso, "naturalOnly 가 심은 광맥을 골랐다");
        }

        [Test]
        public void 광맥이_없는_월드에서_새_스캔은_옛_전수_스캔보다_훨씬_빠르다()
        {
            // 광맥을 다 지우면 옛 스캔은 262k 칸 x 표본 8개를 전부 읽고 false 를 돌려준다 — 최악의 경우.
            var min = new Vector3Int(0, WorldSettings.MinY, 0);
            var size = new Vector3Int(WorldSettings.SizeX, WorldSettings.Depth, WorldSettings.SizeZ);
            CellStage.FillMaterial(worldOld, min, size, BlockType.WeakStone);
            CellStage.FillMaterial(worldNew, min, size, BlockType.WeakStone);

            var sw = Stopwatch.StartNew();
            bool of = OldFindDeep(worldOld, 0, out _, out _);
            double oldMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            bool nf = VeinStage.Find(worldNew, out _, out _);
            double newMs = sw.Elapsed.TotalMilliseconds;

            Debug.Log($"[검증] 광맥 없는 월드의 전체 스캔: 옛 GetBlock 전수 {oldMs:0.0}ms → VeinStage.Find {newMs:0.0}ms");
            Assert.IsFalse(of);
            Assert.IsFalse(nf);
            Assert.Less(newMs, oldMs, "새 스캔이 옛 전수 스캔보다 느리다");
        }
    }
}
