using System.Text;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// SPEC 3장 맵/청크/암반층 배치 검증.
    /// 상수표를 다시 읽는 게 아니라 실제로 생성된 청크에서 GetBlock 으로 읽어 확인한다.
    /// </summary>
    public class WorldGenerationTests
    {
        GameObject host;
        VoxelWorld world;

        [OneTimeSetUp]
        public void CreateWorld()
        {
            host = new GameObject("TestWorld");
            world = host.AddComponent<VoxelWorld>();
            world.logStatsOnGenerate = false;
            world.Generate();
        }

        [OneTimeTearDown]
        public void DestroyWorld()
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        [Test]
        public void 청크_개수가_예상값과_일치한다()
        {
            int expectedX = 64 / 16;   // 4
            int expectedZ = 64 / 16;   // 4
            int expectedY = 4;         // 깊이 64 / 16 = 4 (2e-1부터 나머지 없이 정확히 나뉜다)
            int expected = expectedX * expectedY * expectedZ;

            Debug.Log($"[검증] 청크 그리드 = {WorldSettings.ChunksX} x {WorldSettings.ChunksY} x {WorldSettings.ChunksZ}");
            Debug.Log($"[검증] 예상 청크 수 = {expected}, 실제 생성 = {world.ChunkCount}");

            Assert.AreEqual(expectedX, WorldSettings.ChunksX);
            Assert.AreEqual(expectedY, WorldSettings.ChunksY);
            Assert.AreEqual(expectedZ, WorldSettings.ChunksZ);
            Assert.AreEqual(expected, world.ChunkCount, "생성된 청크 수가 예상과 다르다");
        }

        [Test]
        public void 고체_블록_총량이_64x64x64_이다()
        {
            int expected = 64 * 64 * 64;
            Debug.Log($"[검증] 예상 고체 블록 = {expected:N0}, 실제 = {world.CountSolid():N0}");
            Assert.AreEqual(expected, world.CountSolid());
        }

        [Test]
        public void 맵_경계_밖은_공기다()
        {
            Assert.AreEqual(BlockType.Air, world.GetBlock(-1, -1, 0), "x = -1");
            Assert.AreEqual(BlockType.Air, world.GetBlock(64, -1, 0), "x = 64");
            Assert.AreEqual(BlockType.Air, world.GetBlock(0, -1, -1), "z = -1");
            Assert.AreEqual(BlockType.Air, world.GetBlock(0, -1, 64), "z = 64");
            Assert.AreEqual(BlockType.Air, world.GetBlock(0, 0, 0), "y = 0 (깊이 0 블록의 윗면 위)");
            Assert.AreEqual(BlockType.Air, world.GetBlock(0, -65, 0), "깊이 64 아래");
        }

        [Test]
        public void 깊이0_지점이_지표면이다()
        {
            // 플레이어가 서는 곳. 깊이 0 블록은 y = -1 에 있고 그 윗면이 y = 0 이다.
            Assert.AreEqual(BlockType.Dirt, world.GetBlock(32, -1, 32));
            Assert.AreEqual(BlockType.Air, world.GetBlock(32, 0, 32));
            Assert.AreEqual(0, WorldSettings.DepthOf(-1));
            Assert.AreEqual(-1, WorldSettings.YOfDepth(0));
        }

        [Test]
        public void 지층_구성을_좌표와_함께_출력한다()
        {
            var sb = new StringBuilder("[검증] 실제 생성된 지층 (x=0, z=0 컬럼 스캔)\n");
            foreach (var line in WorldDiagnostics.DescribeStrata(world)) sb.AppendLine(line);
            Debug.Log(sb.ToString());

            var strata = WorldDiagnostics.ScanStrata(world);
            Assert.AreEqual(WorldSettings.Depth, strata[strata.Count - 1].MaxDepth + 1,
                "지층 스캔이 깊이 40까지 이어지지 않았다");
        }

        [TestCase(BlockType.BedrockA, 10, "암반층 A")]
        [TestCase(BlockType.BedrockB, 25, "암반층 B")]
        [TestCase(BlockType.BedrockC, 38, "옛 바닥 암반(드릴 관문)")]
        public void 암반층이_정확한_깊이에_1에서2블록_두께로_생성된다(BlockType type, int expectedDepth, string label)
        {
            var strata = WorldDiagnostics.ScanStrata(world);
            var layer = strata.Find(s => s.Type == type);

            Assert.AreNotEqual(default(WorldDiagnostics.Stratum).Type, layer.Type, $"{label} 이 존재하지 않는다");

            Debug.Log($"[검증] {label}: 깊이 {layer.MinDepth}~{layer.MaxDepth} " +
                      $"(두께 {layer.Thickness}블록, 블록 y좌표 {layer.TopY} ~ {layer.BottomY})");

            Assert.AreEqual(expectedDepth, layer.MinDepth, $"{label} 시작 깊이가 SPEC 과 다르다");
            Assert.GreaterOrEqual(layer.Thickness, 1, $"{label} 두께가 1블록 미만");
            Assert.LessOrEqual(layer.Thickness, 2, $"{label} 두께가 2블록 초과 (SPEC: 두께 1~2블록)");

            // 맵 전체 64x64 컬럼에서 같은 깊이에 있는지 확인
            for (int d = layer.MinDepth; d <= layer.MaxDepth; d++)
            {
                bool uniform = WorldDiagnostics.VerifyLayerUniform(world, d, type, out var mismatch);
                Assert.IsTrue(uniform, $"{label} 깊이 {d} 레이어가 {mismatch} 에서 끊겨 있다");
            }
            Debug.Log($"[검증] {label} 4,096개 컬럼 전부에서 깊이 {layer.MinDepth}~{layer.MaxDepth} 에 존재 확인");
        }

        [Test]
        public void 진짜_바닥_암반이_맵_최하단에서_끝난다()
        {
            // 2e-1: "파괴 불가" 바닥은 이제 BedrockBottom 이다(옛 BedrockC 는 드릴로 뚫린다).
            var strata = WorldDiagnostics.ScanStrata(world);
            var floor = strata.Find(s => s.Type == BlockType.BedrockBottom);

            Debug.Log($"[검증] 맵 최하단 바닥 암반: 깊이 {floor.MinDepth}~{floor.MaxDepth} " +
                      $"(두께 {floor.Thickness}블록, 블록 y좌표 {floor.TopY} ~ {floor.BottomY}, " +
                      $"아랫면 = 깊이 {floor.MaxDepth + 1}m 평면)");

            Assert.AreEqual(WorldSettings.Depth - 1, floor.MaxDepth, "바닥 암반이 맵 최하단이 아니다");
            Assert.AreEqual(WorldSettings.Depth, floor.MaxDepth + 1, "바닥 암반 아랫면이 맵 깊이와 다르다");
            Assert.GreaterOrEqual(floor.Thickness, 1);
            Assert.LessOrEqual(floor.Thickness, 2);

            bool uniform = WorldDiagnostics.VerifyLayerUniform(world, floor.MinDepth, BlockType.BedrockBottom, out var mismatch);
            Assert.IsTrue(uniform, $"바닥 암반이 {mismatch} 에서 끊겨 있다");
        }

        [Test]
        public void 옛_바닥_암반_드릴_관문은_깊이가_Depth_확장과_무관하게_38_39에_고정이다()
        {
            // 이게 이 테스트의 핵심이다 — WorldSettings.BedrockCDepth 는 Depth 에서 역산되지 않는 절대값이라,
            // 맵이 아무리 깊어져도(2e-1: 40→64) 이 관문 위치는 안 움직인다.
            Assert.AreEqual(38, WorldSettings.BedrockCDepth);
            var strata = WorldDiagnostics.ScanStrata(world);
            var gate = strata.Find(s => s.Type == BlockType.BedrockC);
            Assert.AreEqual(38, gate.MinDepth);
            Assert.AreEqual(39, gate.MaxDepth);
        }

        [Test]
        public void 암반층_사이_지층이_SPEC_표와_같다()
        {
            // SPEC 3장 표: 0~10 흙/약한 돌, 10~25 단단한 돌, 25~40 심층암 (옛 0~39, 그대로다)
            // SPEC 17장(2e-1) 표: 40~51 심연 규암, 51~62 심연암, 62~64 맵 최하단
            // 광석이 모암을 대체할 수 있으므로 "모암이거나 광석" 을 확인한다.
            AssertStratum(BlockType.Dirt, 0);
            AssertStratum(BlockType.WeakStone, 9);
            AssertStratum(BlockType.BedrockA, 10);
            AssertStratum(BlockType.HardStone, 12);
            AssertStratum(BlockType.HardStone, 24);
            AssertStratum(BlockType.BedrockB, 25);
            AssertStratum(BlockType.DeepStone, 27);
            AssertStratum(BlockType.DeepStone, 37);
            AssertStratum(BlockType.BedrockC, 38);
            AssertStratum(BlockType.BedrockC, 39);
            AssertStratum(BlockType.Quartzite, 40);
            AssertStratum(BlockType.Quartzite, 50);
            AssertStratum(BlockType.AbyssalStone, 51);
            AssertStratum(BlockType.AbyssalStone, 61);
            AssertStratum(BlockType.BedrockBottom, 62);
            AssertStratum(BlockType.BedrockBottom, 63);
        }

        void AssertStratum(BlockType expected, int depth)
        {
            var actual = world.GetBlock(10, WorldSettings.YOfDepth(depth), 10);
            if (actual == expected) return;

            Assert.IsTrue(BlockDatabase.IsOre(actual),
                $"깊이 {depth} 는 {expected} 여야 하는데 {actual} 이다");
            Assert.IsTrue(OreDistribution.CanHostOre(expected),
                $"깊이 {depth}({expected}) 는 광석을 품으면 안 되는 층인데 {actual} 이 있다");
        }

        [Test]
        public void 청크_경계를_넘는_좌표변환이_정확하다()
        {
            // y 가 음수라 정수 나눗셈 내림 처리에 버그가 나기 쉬운 지점이다.
            Assert.AreEqual(new Vector3Int(0, -1, 0), VoxelWorld.ToChunkCoord(0, -1, 0));
            Assert.AreEqual(new Vector3Int(0, -1, 0), VoxelWorld.ToChunkCoord(15, -16, 15));
            Assert.AreEqual(new Vector3Int(0, -2, 0), VoxelWorld.ToChunkCoord(0, -17, 0));
            Assert.AreEqual(new Vector3Int(3, -4, 3), VoxelWorld.ToChunkCoord(63, -64, 63));
            Assert.AreEqual(15, WorldSettings.Mod(-1, 16));
            Assert.AreEqual(0, WorldSettings.Mod(-16, 16));
        }
    }
}
