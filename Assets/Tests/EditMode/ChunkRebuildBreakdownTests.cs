using System.Diagnostics;
using NUnit.Framework;
using ProjectMine.Voxel;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 청크 1개 재생성 비용을 "메쉬 생성" 과 "콜라이더 베이크" 로 쪼개서 측정한다.
    /// 100블록 굴착이 프레임 예산을 넘을 때 어디를 고쳐야 하는지 판단하려고 만든 진단용 테스트다.
    /// </summary>
    public class ChunkRebuildBreakdownTests
    {
        GameObject host;
        VoxelWorld world;

        [SetUp]
        public void CreateWorld()
        {
            host = new GameObject("BreakdownWorld");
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
        public void 청크_재생성_비용_내역을_출력한다()
        {
            const int iterations = 20;

            // 굴착이 일어난 뒤의 청크(= 실제로 재생성되는 상황)를 측정 대상으로 삼는다.
            // 사방이 꽉 막혀 완전히 묻힌 청크는 스캔을 건너뛰므로 비용 측정에 의미가 없다.
            var digSite = new Vector3Int(20, -20, 20);
            VoxelEdit.CarveBox(world, digSite, new Vector3Int(3, 3, 3));
            world.FlushDirtyChunks();

            // 1) 메쉬 생성만 (콜라이더 제외)
            var mesher = new ChunkMesher();
            var scratch = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            Chunk sample = world.GetChunk(VoxelWorld.ToChunkCoord(digSite.x, digSite.y, digSite.z));
            Assert.IsNotNull(sample);

            mesher.Build(sample, world, scratch);   // 워밍업

            var sw = Stopwatch.StartNew();
            for (int i = 0; i < iterations; i++) mesher.Build(sample, world, scratch);
            sw.Stop();
            double meshMs = sw.Elapsed.TotalMilliseconds / iterations;

            // 2) 메쉬 + 콜라이더 (실제 재생성 경로)
            sw.Restart();
            for (int i = 0; i < iterations; i++)
            {
                world.SetBlock(new Vector3Int(1, -1 - (i % 10), 1), BlockType.Air);
                world.FlushDirtyChunks();
            }
            sw.Stop();
            double fullMs = sw.Elapsed.TotalMilliseconds / iterations;

            Debug.Log($"[내역] 대상 청크 {sample.Coord}, 고체 {sample.SolidCount}/4096\n" +
                      $"[내역] 청크 1개 메쉬 생성만        = {meshMs:0.00} ms (정점 {scratch.vertexCount:N0}개)\n" +
                      $"[내역] 청크 1개 메쉬+콜라이더 전체 = {fullMs:0.00} ms\n" +
                      $"[내역] 콜라이더 베이크 추정        = {fullMs - meshMs:0.00} ms");

            Object.DestroyImmediate(scratch);
            Assert.Pass();
        }
    }
}
