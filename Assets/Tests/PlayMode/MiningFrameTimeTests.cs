using System.Collections;
using ProjectMine.Game;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.TestTools;
using NUnit.Framework;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 실제 게임 루프를 돌리면서 프레임타임을 잰다.
    /// EditMode 쪽은 "굴착 작업 자체의 CPU 시간"만 재지만, 여기서는
    /// Update/LateUpdate/물리까지 포함된 진짜 프레임 간격을 본다.
    /// </summary>
    public class MiningFrameTimeTests
    {
        GameObject host;
        VoxelWorld world;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            host = new GameObject("PlayModeWorld");
            world = host.AddComponent<VoxelWorld>();
            world.logStatsOnGenerate = false;
            world.Generate();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (host != null) Object.Destroy(host);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 한_프레임에_100블록을_파괴해도_프레임이_유지된다()
        {
            // 기준선: 굴착 없이 30프레임
            const int warmup = 30;
            float baselineSum = 0f;
            for (int i = 0; i < warmup; i++)
            {
                yield return null;
                baselineSum += Time.unscaledDeltaTime;
            }
            float baselineMs = baselineSum / warmup * 1000f;

            // 굴착 프레임: 100블록을 한 프레임에 지운다. 메쉬 재생성은 VoxelWorld.LateUpdate 가 처리한다.
            // 8개 청크가 만나는 꼭짓점에서 파서 재생성 대상을 최대로 만든다.
            var sites = new[]
            {
                new Vector3Int(30, -18, 30),
                new Vector3Int(14, -18, 46),
                new Vector3Int(46, -34, 14),
            };

            float worstMs = 0f;
            foreach (var site in sites)
            {
                int rebuiltBefore = world.TotalRebuiltChunks;
                int removed = VoxelEdit.CarveBox(world, site, new Vector3Int(5, 4, 5));
                Assert.AreEqual(100, removed, $"{site} 에서 100블록이 제거되지 않았다");

                // 이 yield 뒤에 재개되는 프레임의 unscaledDeltaTime 이 곧 굴착 프레임의 소요 시간이다.
                yield return null;

                float spikeMs = Time.unscaledDeltaTime * 1000f;
                int rebuilt = world.TotalRebuiltChunks - rebuiltBefore;
                worstMs = Mathf.Max(worstMs, spikeMs);

                Debug.Log($"[PlayMode 성능] 100블록 파괴 @{site} | 프레임타임 {spikeMs:0.00} ms, " +
                          $"재생성 청크 {rebuilt}개 (기준선 {baselineMs:0.00} ms)");
                Assert.GreaterOrEqual(rebuilt, 4, "청크 경계를 걸쳤으면 여러 청크가 재생성되어야 한다");
            }

            Debug.Log($"[PlayMode 성능] 최악 프레임타임 {worstMs:0.00} ms → 60fps 예산 16.67ms 대비 {worstMs / 16.67f * 100f:0.0}%");
            Debug.Log("[PlayMode 성능] 주의: -nographics 배치모드 측정이라 GPU/렌더 비용은 빠져 있다. CPU 스파이크만 본 값이다.");

            Assert.Less(worstMs, 16.67f, "100블록 파괴 프레임이 60fps 예산을 넘었다");
        }

        [UnityTest]
        public IEnumerator 연속_굴착_20프레임_동안_프레임이_유지된다()
        {
            // 좌클릭 홀드로 계속 캐는 상황에 가깝게, 매 프레임 한 블록씩 20프레임.
            float worstMs = 0f;
            for (int i = 0; i < 20; i++)
            {
                world.SetBlock(new Vector3Int(10, -2 - i, 10), BlockType.Air);
                yield return null;
                worstMs = Mathf.Max(worstMs, Time.unscaledDeltaTime * 1000f);
            }

            Debug.Log($"[PlayMode 성능] 연속 굴착 20프레임 중 최악 프레임타임 = {worstMs:0.00} ms");
            Assert.Less(worstMs, 16.67f);
        }

        [UnityTest]
        public IEnumerator 부트스트랩이_월드와_플레이어를_만든다()
        {
            var go = new GameObject("Bootstrap");
            var bootstrap = go.AddComponent<GameBootstrap>();
            yield return null;

            Assert.IsNotNull(bootstrap.World, "월드가 생성되지 않았다");
            Assert.AreEqual(WorldSettings.TotalChunks, bootstrap.World.ChunkCount);
            Assert.IsNotNull(bootstrap.PlayerController, "플레이어 컨트롤러가 없다");
            Assert.IsNotNull(bootstrap.Miner, "굴착 컴포넌트가 없다");
            Assert.IsNotNull(bootstrap.PlayerCamera, "1인칭 카메라가 없다");

            Debug.Log($"[검증] 부트스트랩 완료. 청크 {bootstrap.World.ChunkCount}개, " +
                      $"플레이어 위치 {bootstrap.PlayerController.transform.position}");

            Object.Destroy(go);
            yield return null;
        }
    }
}
