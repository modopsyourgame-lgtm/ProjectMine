using System.Text;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// SPEC 3장 맵/청크/암반층 배치 검증 (B-1 밀도 지형 판).
    /// 상수표를 다시 읽는 게 아니라 실제로 생성된 **표본**(밀도·재질)을 읽어 확인한다 — 청크 분할/좌표 변환에 버그가 있으면 여기서 잡힌다.
    /// </summary>
    public class WorldGenerationTests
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
        public void 표본_격자와_청크_개수가_예상값과_일치한다()
        {
            // 맵 64x64x깊이64 m, 표본 간격 0.5m(미터당 2개), 청크 16^3 표본(= 8m).
            Assert.AreEqual(2, WorldSettings.SamplesPerMeter);
            Assert.AreEqual(128, DensityField.SX);
            Assert.AreEqual(128, DensityField.SY);
            Assert.AreEqual(128, DensityField.SZ);
            Assert.AreEqual(8, WorldSettings.ChunksX);
            Assert.AreEqual(8, WorldSettings.ChunksY);
            Assert.AreEqual(8, WorldSettings.ChunksZ);
            Assert.AreEqual(512, WorldSettings.TotalChunks);
            Assert.AreEqual(512, world.ChunkCount, "생성된 청크 수가 예상과 다르다");

            Debug.Log($"[검증] 표본 {DensityField.SX}x{DensityField.SY}x{DensityField.SZ} = {WorldSettings.TotalSamples:N0}개, " +
                      $"청크 그리드 {WorldSettings.ChunksX}x{WorldSettings.ChunksY}x{WorldSettings.ChunksZ} = {world.ChunkCount}개, " +
                      $"표면(메쉬)이 있는 청크 {world.SurfaceChunkCount}개");
        }

        [Test]
        public void 처음_지형은_입구_트렌치만_빼고_전부_고체다()
        {
            var f = world.Field;

            // 트렌치 상자(여유 포함) 밖에는 공기 표본이 하나도 없어야 한다.
            int airOutside = 0, airInside = 0;
            for (int j = 0; j < DensityField.SY; j++)
            for (int k = 0; k < DensityField.SZ; k++)
            for (int i = 0; i < DensityField.SX; i++)
            {
                if (f.Density[DensityField.Index(i, j, k)] >= DensityScale.Iso) continue;
                float x = WorldSettings.SampleCenter(i), y = WorldSettings.SampleCenterY(j), z = WorldSettings.SampleCenter(k);
                bool inTrench = x > 1.5f && x < 15.5f && z > 29.5f && z < 33.5f && y > -6.0f;   // 경사로 밑 바닥은 박스 윗면 0.9m 아래 (TerrainGenerator.RampClearance) — 끝(x=11)에서 y≈-5.9
                if (inTrench) airInside++; else airOutside++;
            }

            Debug.Log($"[검증] 공기 표본: 트렌치 안 {airInside:N0}개(약 {airInside * WorldSettings.SampleVolume:0}m³), 그 밖 {airOutside}개");
            Assert.AreEqual(0, airOutside, "트렌치 밖에 공기 표본이 있다 — 처음 지형은 구멍 없는 꽉 찬 상자여야 한다");

            // 트렌치 부피: 폭 3m x (경사로 단면 5m x 9m / 2 + 착지 4m x 5m) ≈ 127m³ = 표본 약 1,020개
            Assert.Greater(airInside, 800, "트렌치가 너무 작다");
            Assert.Less(airInside, 1400, "트렌치가 너무 크다");
        }

        [Test]
        public void 맵_밖은_위쪽만_공기다()
        {
            var f = world.Field;
            Assert.Less(f.DensityAt(0, DensityField.SY, 0), DensityScale.Iso, "맵 위(y=+0.25)는 공기");
            Assert.Less(f.DensityAt(0, DensityField.SY + 5, 0), DensityScale.Iso);
            Assert.GreaterOrEqual(f.DensityAt(-1, 50, 0), DensityScale.Iso, "x<0 옆은 고체");
            Assert.GreaterOrEqual(f.DensityAt(DensityField.SX, 50, 0), DensityScale.Iso, "x>=64 옆은 고체");
            Assert.GreaterOrEqual(f.DensityAt(0, 50, -1), DensityScale.Iso, "z<0 옆은 고체");
            Assert.GreaterOrEqual(f.DensityAt(0, 50, DensityField.SZ), DensityScale.Iso, "z>=64 옆은 고체");
            Assert.GreaterOrEqual(f.DensityAt(5, -1, 5), DensityScale.Iso, "맨 아래 밖은 고체");
            Assert.AreEqual(BlockType.BedrockBottom, f.MaterialAt(5, -1, 5), "맨 아래 밖 재질은 바닥 암반");
            // 지표 높이의 바깥(지상 박스 쪽)과 안쪽의 맨 윗 표본 밀도가 같아 x=0 이음매에 턱이 없다
            Assert.AreEqual(f.DensityAt(-1, DensityField.SY - 1, 31), f.DensityAt(0, DensityField.SY - 1, 31));
        }

        [Test]
        public void 깊이0_지점이_지표면이다()
        {
            // 플레이어가 서는 곳. 맨 위 표면이 정확히 y = 0 이다.
            foreach (var (x, z) in new[] { (32.3f, 32.3f), (5.2f, 10.7f), (60.1f, 3.9f), (0.7f, 31.2f), (1.2f, 31.2f) })
            {
                float y = TerrainTestHelpers.SurfaceY(world, x, z);
                Assert.AreEqual(0f, y, 0.01f, $"({x},{z}) 의 표면 높이");
            }
            Assert.AreEqual(0, WorldSettings.DepthOf(-1));
            Assert.AreEqual(-1, WorldSettings.YOfDepth(0));
        }

        [Test]
        public void 지층_구성을_좌표와_함께_출력한다()
        {
            // 광석이 많아(깊은 곳은 부피의 40%) 광석 하나 없는 표본 열은 없다 — 광석·광맥은 모암으로 접어서 지층만 본다.
            int i = 40, k = 40;
            var layers = TerrainDiagnostics.ScanColumn(world, i, k, foldOre: true);

            var sb = new StringBuilder($"[검증] 실제 생성된 지층 (표본 열 {i},{k} = x {WorldSettings.SampleCenter(i):0.00}, z {WorldSettings.SampleCenter(k):0.00} 스캔)\n");
            foreach (var l in layers)
                sb.AppendLine($"[지층] {l.Type,-12} y {l.TopY,7:0.00} ~ {l.BottomY,7:0.00} (두께 {l.Samples * WorldSettings.SampleSize:0.0}m)");
            Debug.Log(sb.ToString());

            // 위에서 아래로 Air 없이 10개 지층이 이어진다 (Air 구간은 맨 위 한 겹 위쪽 공기 때문에 없다 — 표본이 y>0 에는 없다).
            Assert.AreEqual(10, layers.Count, "지층 수");
            Assert.AreEqual(BlockType.Dirt, layers[0].Type);
            Assert.AreEqual(BlockType.BedrockBottom, layers[layers.Count - 1].Type);
            Assert.AreEqual(0f, layers[0].TopY, 0.001f, "맨 윗면은 y=0 (표본 층 경계)");
            Assert.AreEqual(-WorldSettings.Depth, layers[layers.Count - 1].BottomY, 0.001f);
        }

        [TestCase(BlockType.BedrockA, 10, "암반층 A")]
        [TestCase(BlockType.BedrockB, 25, "암반층 B")]
        [TestCase(BlockType.BedrockC, 38, "옛 바닥 암반(드릴 관문)")]
        public void 암반층이_정확한_깊이에_2m_두께로_맵_전체에_생성된다(BlockType type, int expectedDepth, string label)
        {
            // 암반층은 두께 2m. 그 두 깊이 층의 모든 표본(128 x 128 x 표본 2층)이 그 재질이어야 하고, 위·아래 층에는 없어야 한다.
            const int thickness = 2;
            int perDepth = DensityField.SX * DensityField.SZ * WorldSettings.SamplesPerMeter;

            for (int d = expectedDepth; d < expectedDepth + thickness; d++)
                Assert.AreEqual(perDepth, TerrainDiagnostics.CountMaterialInDepth(world, d, type),
                                $"{label} 깊이 {d} 가 맵 전체에서 이 재질이 아니다");
            Assert.AreEqual(0, TerrainDiagnostics.CountMaterialInDepth(world, expectedDepth - 1, type), $"{label} 바로 위에 있으면 안 된다");
            Assert.AreEqual(0, TerrainDiagnostics.CountMaterialInDepth(world, expectedDepth + thickness, type), $"{label} 바로 아래에 있으면 안 된다");

            float top = -expectedDepth, bottom = -(expectedDepth + thickness);
            Debug.Log($"[검증] {label}: 깊이 {expectedDepth}~{expectedDepth + thickness - 1} (두께 {thickness}m, y {top} ~ {bottom}), " +
                      $"깊이 층마다 표본 {perDepth:N0}개 전부 이 재질 — 맵 전체에서 끊김 없음");
        }

        [Test]
        public void 진짜_바닥_암반이_맵_최하단에서_끝난다()
        {
            // 2e-1: "파괴 불가" 바닥은 BedrockBottom 이다(옛 BedrockC 는 드릴로 뚫린다).
            int perDepth = DensityField.SX * DensityField.SZ * WorldSettings.SamplesPerMeter;
            Assert.AreEqual(WorldSettings.Depth - 2, WorldSettings.BedrockBottomDepth);
            Assert.AreEqual(perDepth, TerrainDiagnostics.CountMaterialInDepth(world, WorldSettings.Depth - 1, BlockType.BedrockBottom));
            Assert.AreEqual(perDepth, TerrainDiagnostics.CountMaterialInDepth(world, WorldSettings.Depth - 2, BlockType.BedrockBottom));
            Assert.AreEqual(0, TerrainDiagnostics.CountMaterialInDepth(world, WorldSettings.Depth - 3, BlockType.BedrockBottom));
            Assert.AreEqual(BlockDatabase.Unbreakable, BlockDatabase.RequiredTier(BlockType.BedrockBottom));

            // 맨 아래 밖은 고체라 바닥 아래 표면이 생기지 않고 충돌은 BoxCollider(Boundary/Bottom)가 맡는다.
            Assert.IsNotNull(host.transform.Find("Boundary/Bottom"));
        }

        [Test]
        public void 옛_바닥_암반_드릴_관문은_깊이가_Depth_확장과_무관하게_38_39에_고정이다()
        {
            // WorldSettings.BedrockCDepth 는 Depth 에서 역산되지 않는 절대값이라, 맵이 아무리 깊어져도(2e-1: 40→64) 위치가 안 움직인다.
            Assert.AreEqual(38, WorldSettings.BedrockCDepth);
            Assert.AreEqual(BlockType.BedrockC, WorldSettings.BlockAtDepth(38));
            Assert.AreEqual(BlockType.BedrockC, WorldSettings.BlockAtDepth(39));
            Assert.AreEqual(BlockType.Quartzite, WorldSettings.BlockAtDepth(40));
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
            // 깊이 층의 두 표본 층 모두, 다른 재질이 있다면 그건 광석(호스트 지층일 때만)이거나 광맥이어야 한다.
            for (int s = 0; s < WorldSettings.SamplesPerMeter; s++)
            {
                int j = (WorldSettings.Depth - 1 - depth) * WorldSettings.SamplesPerMeter + s;
                var actual = (BlockType)world.Field.Material[DensityField.Index(40, j, 40)];
                if (actual == expected) continue;
                Assert.IsTrue(OreDistribution.IsOre(actual) || VeinDistribution.IsVein(actual),
                              $"깊이 {depth} 는 {expected} 여야 하는데 {actual} 이다");
                Assert.IsTrue(OreDistribution.CanHostOre(expected),
                              $"깊이 {depth}({expected}) 는 광석·광맥을 품으면 안 되는 층인데 {actual} 이 있다");
            }
        }

        [Test]
        public void 표본_좌표_변환이_정확하다()
        {
            // y 가 음수라 정수 나눗셈 내림 처리에 버그가 나기 쉬운 지점이다.
            Assert.AreEqual(new Vector3Int(0, 7, 0), VoxelWorld.ChunkCoordOfPoint(new Vector3(0.1f, -0.1f, 0.1f)));
            Assert.AreEqual(new Vector3Int(0, 7, 0), VoxelWorld.ChunkCoordOfPoint(new Vector3(7.9f, -7.9f, 7.9f)));
            Assert.AreEqual(new Vector3Int(0, 6, 0), VoxelWorld.ChunkCoordOfPoint(new Vector3(0f, -8.1f, 0f)));
            Assert.AreEqual(new Vector3Int(7, 0, 7), VoxelWorld.ChunkCoordOfPoint(new Vector3(63.9f, -63.9f, 63.9f)));

            Assert.AreEqual(0, WorldSettings.SampleIndexOf(0.1f));
            Assert.AreEqual(1, WorldSettings.SampleIndexOf(0.6f));
            Assert.AreEqual(127, WorldSettings.SampleIndexOfY(-0.1f));
            Assert.AreEqual(0, WorldSettings.SampleIndexOfY(-63.9f));
            Assert.AreEqual(0.25f, WorldSettings.SampleCenter(0), 1e-6f);
            Assert.AreEqual(-0.25f, WorldSettings.SampleCenterY(127), 1e-6f);
            Assert.AreEqual(0, TerrainGenerator.DepthOfLayer(127));
            Assert.AreEqual(0, TerrainGenerator.DepthOfLayer(126));
            Assert.AreEqual(1, TerrainGenerator.DepthOfLayer(125));
            Assert.AreEqual(63, TerrainGenerator.DepthOfLayer(0));
            Assert.AreEqual(15, WorldSettings.Mod(-1, 16));
            Assert.AreEqual(0, WorldSettings.Mod(-16, 16));
        }
    }
}
