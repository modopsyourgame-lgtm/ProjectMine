using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// SPEC 8장 검증 기준 1번: "대형 굴착(한 번에 100블록 이상 파괴) 시 프레임 유지되는가".
    ///
    /// 여기서 재는 건 한 프레임이 실제로 해야 하는 CPU 작업량이다:
    ///   블록 100개 제거 + 그 결과로 더러워진 청크들의 메쉬/콜라이더 재생성.
    /// 실제 렌더링 포함 프레임타임은 PlayMode 쪽 테스트에서 측정한다.
    /// </summary>
    public class MiningPerformanceTests
    {
        GameObject host;
        VoxelWorld world;

        [SetUp]
        public void CreateWorld()
        {
            host = new GameObject("PerfWorld");
            world = host.AddComponent<VoxelWorld>();
            world.logStatsOnGenerate = false;

            var sw = Stopwatch.StartNew();
            world.Generate();
            sw.Stop();
            Debug.Log($"[성능] 최초 월드 생성 + 청크 {world.ChunkCount}개 메쉬 생성 = {sw.Elapsed.TotalMilliseconds:0.0} ms");
        }

        [TearDown]
        public void DestroyWorld()
        {
            if (host != null) Object.DestroyImmediate(host);
        }

        /// <summary>
        /// 직육면체 칸 범위의 고체 칸을 전부 비운다(칸 하나씩 <see cref="CellStage.ClearCell"/>). 고체였던 칸만 센다 — 한 프레임에 칸 100개를 지우는 일을 흉내 낸다.
        /// 메쉬 재생성은 하지 않는다(호출한 쪽이 FlushDirtyChunks 타이밍을 통제한다).
        /// </summary>
        static int CarveCells(VoxelWorld w, Vector3Int min, Vector3Int size, List<Vector3Int> removed = null)
        {
            int count = 0;
            for (int y = 0; y < size.y; y++)
            for (int z = 0; z < size.z; z++)
            for (int x = 0; x < size.x; x++)
            {
                var p = new Vector3Int(min.x + x, min.y + y, min.z + z);
                if (!CellStage.IsSolid(w, p)) continue;
                if (!CellStage.ClearCell(w, p)) continue;
                removed?.Add(p);
                count++;
            }
            return count;
        }

        /// <summary>고체로 읽히는 1m 칸 수 (맵 전체).</summary>
        static int CountSolidCells(VoxelWorld w)
        {
            int n = 0;
            for (int y = WorldSettings.MinY; y < WorldSettings.MaxYExclusive; y++)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
                if (CellStage.IsSolid(w, new Vector3Int(x, y, z))) n++;
            return n;
        }

        [Test]
        public void 한_프레임에_100블록_파괴_비용을_측정한다()
        {
            // 한 청크 안쪽에서 5 x 4 x 5 = 100블록을 지운다 (일반적인 굴착 상황)
            var min = new Vector3Int(20, -12, 20);
            var removed = new List<Vector3Int>();

            var sw = Stopwatch.StartNew();
            int count = CarveCells(world, min, new Vector3Int(5, 4, 5), removed);
            int rebuilt = world.FlushDirtyChunks();
            sw.Stop();

            double ms = sw.Elapsed.TotalMilliseconds;
            Debug.Log($"[성능] 100블록 파괴(밀집형) | 제거 {count}블록, 재생성 청크 {rebuilt}개, " +
                      $"소요 {ms:0.00} ms → 60fps 예산(16.67ms) 대비 {ms / 16.67 * 100:0.0}%");

            Assert.AreEqual(100, count, "정확히 100블록이 제거되어야 한다");
            Assert.Less(ms, 16.67, "100블록 파괴가 60fps 프레임 예산(16.67ms)을 넘었다");
        }

        [Test]
        public void 청크_경계에_걸친_100블록_파괴_비용을_측정한다()
        {
            // 최악에 가까운 경우: 8개 청크가 만나는 꼭짓점을 중심으로 파낸다.
            var min = new Vector3Int(30, -18, 30);   // x,z 32 경계 / y -16 경계를 가로지름
            var removed = new List<Vector3Int>();

            var sw = Stopwatch.StartNew();
            int count = CarveCells(world, min, new Vector3Int(5, 4, 5), removed);
            int rebuilt = world.FlushDirtyChunks();
            sw.Stop();

            double ms = sw.Elapsed.TotalMilliseconds;
            Debug.Log($"[성능] 100블록 파괴(청크경계 걸침) | 제거 {count}블록, 재생성 청크 {rebuilt}개, " +
                      $"소요 {ms:0.00} ms → 60fps 예산 대비 {ms / 16.67 * 100:0.0}%");

            Assert.AreEqual(100, count);
            Assert.GreaterOrEqual(rebuilt, 4, "청크 경계를 걸쳤으면 여러 청크가 재생성되어야 한다");
            Assert.Less(ms, 16.67, "청크 경계 100블록 파괴가 60fps 프레임 예산을 넘었다");
        }

        [Test]
        public void 블록_하나_파괴_비용을_측정한다()
        {
            // 홀드 굴착의 정상 사용 패턴. 여기가 무거우면 게임이 계속 끊긴다.
            const int samples = 30;   // y = -6 .. -35 (맵 깊이 안쪽)
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < samples; i++)
            {
                CellStage.ClearCell(world, new Vector3Int(40, -6 - i, 40));
                world.FlushDirtyChunks();
            }
            sw.Stop();

            double avg = sw.Elapsed.TotalMilliseconds / samples;
            Debug.Log($"[성능] 블록 1개 파괴 평균 = {avg:0.00} ms ({samples}회 평균)");
            Assert.Less(avg, 16.67, "블록 하나 파괴가 60fps 프레임 예산을 넘었다");
        }

        [Test]
        public void 굴착_후에도_지형_상태가_일관된다()
        {
            // B-1: 처음 지형은 입구 트렌치만큼 고체가 모자란다(64³ 이 아니다) — 깎은 수는 그 기준선과의 차이로 본다.
            int baseline = CountSolidCells(world);
            double massBefore = world.Field.TotalMass();
            var min = new Vector3Int(20, -12, 20);
            CarveCells(world, min, new Vector3Int(5, 4, 5));
            world.FlushDirtyChunks();

            Assert.AreEqual(baseline - 100, CountSolidCells(world));
            Assert.AreEqual(massBefore - 100.0, world.Field.TotalMass(), 1e-6, "꽉 찬 칸 100개를 지웠으니 질량이 정확히 100m³ 줄어야 한다");
            Assert.AreEqual(BlockType.Air, CellStage.TypeOf(world, new Vector3Int(22, -10, 22)));
            Assert.AreNotEqual(BlockType.Air, CellStage.TypeOf(world, new Vector3Int(19, -10, 22)), "범위 밖 블록까지 지워졌다");
        }
    }
}
