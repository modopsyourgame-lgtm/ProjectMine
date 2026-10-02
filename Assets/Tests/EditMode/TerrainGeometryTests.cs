using System.Collections.Generic;
using NUnit.Framework;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-1 밀도 지형의 **기하 계약**. 이 테스트들이 깨지면 깎기·조준·세이브·이동 어느 것도 믿을 수 없다.
    ///   1. 표면 높이 — 지표 y=0, 착지 y=-5, x=0 이음매 턱 없음, 경사로 박스와의 간격.
    ///   2. 메쉬가 새지 않는다 — 청크 경계(8m 모서리)에서 깎아도 열린 모서리가 없다 (Dirty 전파 검증).
    ///   3. 감김·법선 — 모든 삼각형이 공기 쪽을 향한다 (Physics.queriesHitBackfaces 가 꺼져 있어 뒤집히면 레이·충돌이 구멍이 난다).
    ///   4. 증분 재메쉬 = 전체 재메쉬 — 깎은 뒤 Dirty 청크만 다시 만든 결과가 전부 다시 만든 결과와 같다.
    /// </summary>
    public class TerrainGeometryTests
    {
        GameObject host;
        VoxelWorld world;

        [SetUp]
        public void Setup() => world = TerrainTestHelpers.NewWorld(out host);

        [TearDown]
        public void TearDown()
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        // ── 1. 표면 높이 ──

        [Test]
        public void 지표_높이는_어디서나_y0이다()
        {
            var rng = new System.Random(7);
            for (int n = 0; n < 200; n++)
            {
                float x = 0.3f + (float)rng.NextDouble() * 63.4f;
                float z = 0.3f + (float)rng.NextDouble() * 63.4f;
                if (x > 1.5f && x < 16f && z > 29.5f && z < 34f) continue;   // 트렌치
                Assert.AreEqual(0f, TerrainTestHelpers.SurfaceY(world, x, z), 0.01f, $"({x:0.00},{z:0.00})");
            }
        }

        [Test]
        public void 입구_착지면은_y마이너스5이고_벽은_정수_좌표다()
        {
            // 착지 구간 x 11~15, z 30~33
            foreach (var (x, z) in new[] { (11.5f, 31.5f), (12.5f, 31.5f), (13.5f, 30.6f), (14.4f, 32.4f), (13f, 31f) })
                Assert.AreEqual(-5f, TerrainTestHelpers.SurfaceY(world, x, z), 0.01f, $"착지면 ({x},{z})");

            // 벽: 착지 구간 y=-4 높이에서 옆·끝 벽까지 쏴서 위치를 잰다
            Vector3 mid = new Vector3(13f, -4f, 31.5f);
            Assert.IsTrue(VoxelRaycast.Raycast(world, mid, Vector3.back, 5f, out var wallMinZ));
            Assert.AreEqual(30f, wallMinZ.Point.z, 0.02f, "z=30 벽");
            Assert.IsTrue(VoxelRaycast.Raycast(world, mid, Vector3.forward, 5f, out var wallMaxZ));
            Assert.AreEqual(33f, wallMaxZ.Point.z, 0.02f, "z=33 벽");
            Assert.IsTrue(VoxelRaycast.Raycast(world, mid, Vector3.right, 5f, out var wallEnd));
            Assert.AreEqual(15f, wallEnd.Point.x, 0.02f, "x=15 끝 벽");
        }

        [Test]
        public void 지상과_광산_윗면의_이음매에_턱이_없다()
        {
            // x=0 경계 양쪽(-0.5, +0.5)의 표면 높이 차. 지상 박스 윗면은 y=0 이고 맵 밖(지상 쪽) 밀도는 같은 평면 규칙이다.
            foreach (float z in new[] { 5f, 31f, 60f })
            {
                float inside = TerrainTestHelpers.SurfaceY(world, 0.5f, z);
                float lip = TerrainTestHelpers.SurfaceY(world, 0.12f, z);
                Assert.AreEqual(0f, inside, 0.01f);
                Assert.AreEqual(0f, lip, 0.01f, "x=0 경계 바로 안쪽도 y=0 이어야 한다 (모서리가 둥글어지면 안 된다)");
            }

            // 밀도 장 자체도 경계 안팎이 이어진다: 지상 쪽(맵 밖) 표본과 안쪽 첫 표본의 맨 윗 밀도가 같다.
            for (int k = 0; k < DensityField.SZ; k += 9)
                Assert.AreEqual(world.Field.DensityAt(-1, DensityField.SY - 1, k), world.Field.DensityAt(0, DensityField.SY - 1, k));
        }

        [Test]
        public void 경사로_박스_윗면_아래로_지형이_5cm_이상_비켜있다()
        {
            // 경사로 박스(두께 0.6, 윗면 y = -5(x-2)/9)와 같은 평면이면 Z-파이팅이 나고, 위로 솟으면 걸린다.
            for (float x = 2.2f; x <= 10.8f; x += 0.4f)
            {
                float rampTop = -5f * (x - SurfaceWorld.TrenchStartX) / (SurfaceWorld.TrenchEndX - SurfaceWorld.TrenchStartX);
                float terrain = TerrainTestHelpers.SurfaceY(world, x, 31.5f);
                Assert.LessOrEqual(terrain, rampTop - 0.04f, $"x={x:0.0}: 지형 {terrain:0.000} 이 경사로 윗면 {rampTop:0.000} 에 닿았다");
                Assert.GreaterOrEqual(terrain, rampTop - 1.05f, $"x={x:0.0}: 지형이 경사로 아래로 너무 깊다 ({terrain:0.000})");   // 박스 두께 1.2(수직 1.37) 안에 묻혀야 한다
            }
        }

        // ── 2~4. 메쉬 ──

        [Test]
        public void 처음_지형_메쉬는_새지_않고_감김이_바깥을_향한다()
        {
            AssertWatertightAndOutward(world, "처음 지형");
        }

        [Test]
        public void 청크_모서리에서_깎아도_메쉬가_새지_않는다()
        {
            // 8개 청크가 만나는 점 (8,-8,8) 둘레와 청크 경계면 위를 곡괭이·드릴 구로 깎는다.
            var carver = new TerrainCarver();
            var r = new CarveResult();
            foreach (var p in new[]
            {
                new Vector3(8f, -8f, 8f), new Vector3(16f, -16f, 24f), new Vector3(8.2f, -7.9f, 8.1f),
                new Vector3(24f, -0.4f, 24f),    // 지표면 바로 아래, 청크 y 경계 아님·x,z 경계
                new Vector3(32f, -8f, 40f),      // 청크 y 경계 위
            })
            {
                for (int i = 0; i < 40; i++) carver.Carve(world, p, 1.6f, 4f, PickaxeTier.Drill, null, null, r);
            }
            world.FlushDirtyChunks();

            AssertWatertightAndOutward(world, "청크 모서리 깎은 뒤");
        }

        [Test]
        public void 증분_재메쉬_결과가_전체_재메쉬와_같다()
        {
            var carver = new TerrainCarver();
            var r = new CarveResult();
            foreach (var p in new[] { new Vector3(8f, -8f, 8f), new Vector3(15.9f, -3f, 31.5f), new Vector3(40f, -16f, 48f), new Vector3(0.6f, -2f, 0.6f) })
                for (int i = 0; i < 30; i++) carver.Carve(world, p, 0.8f, 3f, PickaxeTier.Wood, null, null, r);
            world.FlushDirtyChunks();   // 증분: Dirty 청크만

            var incremental = new List<(int tris, int verts)>();
            foreach (var c in world.Chunks) incremental.Add((c.TriangleCount, c.VertexCount));

            world.MarkAllDirty();
            world.FlushDirtyChunks();   // 전부 다시

            int mismatches = 0;
            string first = "";
            for (int i = 0; i < world.Chunks.Count; i++)
            {
                var c = world.Chunks[i];
                if (c.TriangleCount == incremental[i].tris && c.VertexCount == incremental[i].verts) continue;
                if (mismatches++ == 0) first = $"청크 {c.Coord}: 증분 {incremental[i]} / 전체 {(c.TriangleCount, c.VertexCount)}";
            }
            Assert.AreEqual(0, mismatches, $"증분 재메쉬가 전체와 다르다 — Dirty 전파 누락. {first}");
        }

        [Test]
        public void 깎은_굴_안에서_여섯_방향_레이가_모두_충돌에_맞는다()
        {
            // Physics.queriesHitBackfaces=0 이라 감김이 뒤집히면 이 레이들이 구멍으로 빠진다.
            var carver = new TerrainCarver();
            var r = new CarveResult();
            Vector3 c = new Vector3(20.3f, -7f, 20.3f);
            // 지형 생성의 광맥(깎을 수 없다)이 이 자리에 걸려 있을 수 있어 균질한 약한 돌 상자로 바꿔 놓고 깎는다.
            TerrainTestHelpers.SolidBox(world, c - Vector3.one * 4f, c + Vector3.one * 4f, BlockType.WeakStone);
            for (int i = 0; i < 60; i++) carver.Carve(world, c, 1.6f, 4f, PickaxeTier.Drill, null, null, r);
            world.FlushDirtyChunks();
            Physics.SyncTransforms();

            Assert.Less(world.Field.Sample(c), 0.5f, "구 중심이 비어 있지 않다 — 깎기가 안 됐다");

            foreach (var dir in new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
            {
                Assert.IsTrue(Physics.Raycast(c, dir, out var hit, 4f), $"굴 안에서 {dir} 방향 레이가 충돌에 안 맞는다");
                Assert.Less(hit.distance, 2.1f, $"{dir}: 굴 벽까지 거리가 구 반지름(1.6) 근처여야 한다");
            }
        }

        // ── 검증 본체 ──

        static void AssertWatertightAndOutward(VoxelWorld world, string label)
        {
            var surface = TerrainDiagnostics.CollectSurface(world);
            int open = TerrainDiagnostics.CountOpenEdges(surface, 0.7f, out string firstOpen);
            Debug.Log($"[검증] {label}: 용접 정점 {surface.Positions.Count:N0}개 / 삼각형 {surface.Indices.Count / 3:N0}개, 열린 모서리 {open}개 {firstOpen}");
            Assert.AreEqual(0, open, $"{label}: 메쉬에 열린 모서리가 있다 (청크 이음매 틈 또는 Dirty 전파 누락). 첫 위치 {firstOpen}");

            // 감김: cross(b-a, c-a) 가 법선 방향(고체 바깥)을 향해야 한다.
            int wrong = 0, total = 0;
            for (int t = 0; t < surface.Indices.Count; t += 3)
            {
                Vector3 a = surface.Positions[surface.Indices[t]], b = surface.Positions[surface.Indices[t + 1]], c = surface.Positions[surface.Indices[t + 2]];
                Vector3 n = Vector3.Cross(b - a, c - a);
                Vector3 avg = surface.Normals[surface.Indices[t]] + surface.Normals[surface.Indices[t + 1]] + surface.Normals[surface.Indices[t + 2]];
                total++;
                if (Vector3.Dot(n, avg) <= 0f) wrong++;
            }
            Debug.Log($"[검증] {label}: 삼각형 {total:N0}개 중 감김이 법선과 반대인 것 {wrong}개");
            Assert.AreEqual(0, wrong, $"{label}: 감김이 안쪽을 향한 삼각형이 있다");
        }
    }
}
