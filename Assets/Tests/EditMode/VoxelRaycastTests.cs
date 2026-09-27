using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>조준 -> 블록 선택이 정확한지. 굴착 조작의 정확도가 여기에 달려 있다.</summary>
    public class VoxelRaycastTests
    {
        GameObject host;
        VoxelWorld world;

        [SetUp]
        public void CreateWorld()
        {
            host = new GameObject("RaycastWorld");
            world = host.AddComponent<VoxelWorld>();
            world.logStatsOnGenerate = false;
            world.Generate();
        }

        [TearDown]
        public void DestroyWorld()
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        [Test]
        public void 위에서_아래로_쏘면_지표면_블록을_맞춘다()
        {
            bool hit = VoxelRaycast.Raycast(world, new Vector3(32.5f, 1.7f, 32.5f), Vector3.down, 5f, out var h);

            Assert.IsTrue(hit);
            Assert.AreEqual(new Vector3Int(32, -1, 32), h.Block, "깊이 0 블록을 맞춰야 한다");
            Assert.AreEqual(new Vector3Int(0, 1, 0), h.Normal, "윗면을 맞췄으므로 법선은 +Y");
            Assert.AreEqual(BlockType.Dirt, h.Type);
        }

        [Test]
        public void 사거리_밖은_맞지_않는다()
        {
            Assert.IsFalse(VoxelRaycast.Raycast(world, new Vector3(32.5f, 20f, 32.5f), Vector3.down, 5f, out _));
        }

        [Test]
        public void 파낸_블록은_통과하고_그_아래를_맞춘다()
        {
            world.SetBlock(32, -1, 32, BlockType.Air);
            world.SetBlock(32, -2, 32, BlockType.Air);

            bool hit = VoxelRaycast.Raycast(world, new Vector3(32.5f, 0.5f, 32.5f), Vector3.down, 5f, out var h);

            Assert.IsTrue(hit);
            Assert.AreEqual(new Vector3Int(32, -3, 32), h.Block);
        }

        [Test]
        public void 옆면을_맞추면_법선이_수평이다()
        {
            // 세로 갱도를 파고 그 안에서 옆을 본다.
            for (int d = 0; d < 4; d++) world.SetBlock(32, WorldSettings.YOfDepth(d), 32, BlockType.Air);

            bool hit = VoxelRaycast.Raycast(world, new Vector3(32.5f, -2.5f, 32.5f), Vector3.right, 5f, out var h);

            Assert.IsTrue(hit);
            Assert.AreEqual(new Vector3Int(33, -3, 32), h.Block);
            Assert.AreEqual(new Vector3Int(-1, 0, 0), h.Normal);
        }

        [Test]
        public void 대각선_조준도_격자와_어긋나지_않는다()
        {
            var dir = new Vector3(0.3f, -1f, 0.7f);
            bool hit = VoxelRaycast.Raycast(world, new Vector3(32.5f, 2f, 32.5f), dir, 8f, out var h);

            Assert.IsTrue(hit);
            Assert.AreNotEqual(BlockType.Air, world.GetBlock(h.Block),
                "레이캐스트가 반환한 좌표가 실제로 고체가 아니다");
        }
    }
}
