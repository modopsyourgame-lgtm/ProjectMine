using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 조준 -> 맞은 점·법선이 정확한지. 굴착 조작의 정확도가 여기에 달려 있다.
    /// 칸 단위 말은 <see cref="AimCell"/> 로 한다: 맞은 점 바로 안쪽 칸 = 조준 칸 - 법선 지배 축 (B-1 임시 호환 층이 히트에 따로 담던 값과 같다).
    /// </summary>
    public class VoxelRaycastTests
    {
        GameObject host;
        VoxelWorld world;

        /// <summary>맞은 점 바로 안쪽(고체 쪽) 1m 칸.</summary>
        static Vector3Int InnerCell(in VoxelHit h) => AimCell.FromHit(h.Point, h.Normal) - AimCell.AxisOf(h.Normal);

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
            Assert.AreEqual(new Vector3Int(32, -1, 32), InnerCell(h), "깊이 0 블록을 맞춰야 한다");
            Assert.AreEqual(new Vector3Int(32, 0, 32), AimCell.FromHit(h.Point, h.Normal), "조준 칸은 맞은 윗면 바로 위 칸이다");
            Assert.AreEqual(new Vector3Int(0, 1, 0), AimCell.AxisOf(h.Normal), "윗면을 맞췄으므로 법선은 +Y");
            Assert.AreEqual(0f, h.Point.y, 0.01f, "맞은 점은 표면(y=0) 위");
            Assert.AreEqual(1f, h.Normal.y, 0.01f, "매끈한 법선도 +Y");
            Assert.AreEqual(1.7f, h.Distance, 0.02f);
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
            CellStage.ClearCell(world, new Vector3Int(32, -1, 32));
            CellStage.ClearCell(world, new Vector3Int(32, -2, 32));

            bool hit = VoxelRaycast.Raycast(world, new Vector3(32.5f, 0.5f, 32.5f), Vector3.down, 5f, out var h);

            Assert.IsTrue(hit);
            Assert.AreEqual(new Vector3Int(32, -3, 32), InnerCell(h));
        }

        [Test]
        public void 옆면을_맞추면_법선이_수평이다()
        {
            // 세로 갱도를 파고 그 안에서 옆을 본다.
            for (int d = 0; d < 4; d++) CellStage.ClearCell(world, new Vector3Int(32, WorldSettings.YOfDepth(d), 32));

            bool hit = VoxelRaycast.Raycast(world, new Vector3(32.5f, -2.5f, 32.5f), Vector3.right, 5f, out var h);

            Assert.IsTrue(hit);
            Assert.AreEqual(new Vector3Int(33, -3, 32), InnerCell(h));
            Assert.AreEqual(new Vector3Int(-1, 0, 0), AimCell.AxisOf(h.Normal));
            Assert.AreEqual(33f, h.Point.x, 0.05f, "벽은 정수 평면(x=33)");
            Assert.AreEqual(-1f, h.Normal.x, 0.1f, "평평한 벽의 매끈한 법선은 -X 에 가깝다");
        }

        [Test]
        public void 지상_바닥은_조준되지_않는다()
        {
            // 맵 밖(x<0)의 지상 박스 높이는 "맵 밖은 고체" 규칙으로 밀도 장에서는 고체지만, 조준은 맵 부피 안만 본다 — 지상 굴착 차단이 유지된다.
            Assert.IsFalse(VoxelRaycast.Raycast(world, new Vector3(-5f, 2f, 31f), Vector3.down, 6f, out _), "지상 바닥을 맞췄다");
            Assert.IsFalse(VoxelRaycast.Raycast(world, new Vector3(-0.5f, 1f, 31f), Vector3.right + Vector3.down * 0.2f, 0.3f, out _));
            // 광산 윗면 위에서 쏘면 맞는다
            Assert.IsTrue(VoxelRaycast.Raycast(world, new Vector3(5f, 2f, 10f), Vector3.down, 6f, out var h));
            Assert.AreEqual(0f, h.Point.y, 0.01f);
        }

        [Test]
        public void 고체_안에서_쏘면_거리_0에_법선이_없다()
        {
            bool hit = VoxelRaycast.Raycast(world, new Vector3(32.5f, -3f, 32.5f), Vector3.up, 5f, out var h);
            Assert.IsTrue(hit);
            Assert.AreEqual(0f, h.Distance);
            Assert.AreEqual(Vector3.zero, h.Normal);
            Assert.AreEqual(Vector3Int.zero, AimCell.AxisOf(h.Normal), "법선이 없으면 지배 축도 없다");
            Assert.AreEqual(new Vector3Int(32, -3, 32), AimCell.FromHit(h.Point, h.Normal), "시작점이 속한 칸이 조준 칸이다");
        }

        [Test]
        public void 대각선_조준도_격자와_어긋나지_않는다()
        {
            var dir = new Vector3(0.3f, -1f, 0.7f);
            bool hit = VoxelRaycast.Raycast(world, new Vector3(32.5f, 2f, 32.5f), dir, 8f, out var h);

            Assert.IsTrue(hit);
            Assert.AreNotEqual(BlockType.Air, CellStage.TypeOf(world, InnerCell(h)),
                "레이캐스트가 반환한 좌표가 실제로 고체가 아니다");
        }
    }
}
