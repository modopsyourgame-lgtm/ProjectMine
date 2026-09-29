using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Player;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 조준 블록 하이라이트 + 파괴 진행 표시 검증.
    ///
    /// 배치모드에는 마우스 디바이스가 없다. 그래서 PlayerMiner 컴포넌트를 끄고
    /// 입력에서 분리해 둔 Tick(mineHeld, deltaTime) 을 직접 호출한다.
    /// BlockHighlight 는 켜 둔 채로 두면 LateUpdate 에서 miner 상태를 그대로 따라온다.
    /// </summary>
    public class BlockHighlightTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        PlayerMiner miner;
        BlockHighlight highlight;
        Transform camT;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            miner = bootstrap.Miner;
            highlight = bootstrap.Highlight;
            camT = bootstrap.PlayerCamera.transform;

            // 플레이어가 중력으로 움직이면 조준 위치가 흔들린다. 컨트롤러와 미너 Update 를 끄고
            // 카메라를 직접 놓는다.
            bootstrap.PlayerController.enabled = false;
            miner.enabled = false;
            // 이 클래스는 하이라이트 색을 보는 테스트다. 장비 유무는 관심사가 아니므로 곡괭이를 들려 둔다.
            // (게임 시작 시에는 맨손이고, 그 경우는 SurfaceZoneTests 에서 따로 검증한다)
            miner.pickaxe = PickaxeTier.Wood;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        void Aim(Vector3 from, Vector3 direction)
        {
            camT.position = from;
            camT.rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
        }

        /// <summary>맵 중앙에 깊이 0~9 세로 갱도를 뚫는다. 암반층 A 를 정면으로 조준하려고.</summary>
        void DigShaftToBedrockA()
        {
            for (int d = 0; d < WorldSettings.BedrockADepth; d++)
                bootstrap.World.SetBlock(32, WorldSettings.YOfDepth(d), 32, BlockType.Air);
            bootstrap.World.FlushDirtyChunks();
        }

        [UnityTest]
        public IEnumerator 굴착_중이_아니어도_조준만_하면_하이라이트가_보인다()
        {
            Aim(new Vector3(32.5f, 3f, 32.5f), Vector3.down);
            miner.Tick(false, 0f);
            yield return null;   // BlockHighlight.LateUpdate 가 돌아야 반영된다

            Debug.Log($"[검증] 조준 블록 {miner.TargetBlock}, 하이라이트 표시={highlight.Visible}, " +
                      $"위치={highlight.CurrentBlock}, 색={highlight.CurrentColor}");

            Assert.IsTrue(miner.HasTarget, "조준선에 블록이 안 잡혔다");
            Assert.IsTrue(highlight.Visible, "좌클릭 없이 조준만 했는데 하이라이트가 안 보인다");
            Assert.AreEqual(new Vector3Int(32, -1, 32), highlight.CurrentBlock, "하이라이트가 조준 블록과 다른 곳에 있다");
            Assert.AreEqual(0f, miner.Progress01, "굴착 중이 아닌데 진행률이 0이 아니다");
            AssertColorEquals(highlight.idleColor, highlight.CurrentColor, "조준만 한 상태는 idleColor 여야 한다");
        }

        [UnityTest]
        public IEnumerator 조준이_없으면_하이라이트가_사라진다()
        {
            Aim(new Vector3(32.5f, 3f, 32.5f), Vector3.down);
            miner.Tick(false, 0f);
            yield return null;
            Assert.IsTrue(highlight.Visible);

            Aim(new Vector3(32.5f, 3f, 32.5f), Vector3.up);   // 하늘 쪽 = 아무것도 없음
            miner.Tick(false, 0f);
            yield return null;

            Debug.Log($"[검증] 허공 조준 시 하이라이트 표시={highlight.Visible}");
            Assert.IsFalse(miner.HasTarget);
            Assert.IsFalse(highlight.Visible, "조준한 블록이 없는데 하이라이트가 남아 있다");
        }

        [UnityTest]
        public IEnumerator 진행률에_따라_테두리_색이_변한다()
        {
            Aim(new Vector3(32.5f, 3f, 32.5f), Vector3.down);

            // 깊이 0 = 흙, 나무 곡괭이 파괴 시간 0.50초
            miner.pickaxe = PickaxeTier.Wood;
            float breakTime = BlockDatabase.BreakTime(BlockType.Dirt, PickaxeTier.Wood);

            miner.Tick(false, 0f);
            yield return null;
            Color atZero = highlight.CurrentColor;

            miner.Tick(true, breakTime * 0.5f);
            yield return null;
            Color atHalf = highlight.CurrentColor;
            float progressHalf = miner.Progress01;

            miner.Tick(true, breakTime * 0.4f);
            yield return null;
            Color atNinety = highlight.CurrentColor;
            float progressNinety = miner.Progress01;

            Debug.Log($"[검증] 파괴 시간 {breakTime:0.00}초 (흙 + 나무 곡괭이)\n" +
                      $"        진행 0%  색={Fmt(atZero)}\n" +
                      $"        진행 {progressHalf * 100:0}% 색={Fmt(atHalf)}\n" +
                      $"        진행 {progressNinety * 100:0}% 색={Fmt(atNinety)}\n" +
                      $"        (목표색 breakingColor={Fmt(highlight.breakingColor)})");

            Assert.AreEqual(0.5f, progressHalf, 0.01f);
            Assert.AreEqual(0.9f, progressNinety, 0.01f);

            // 진행할수록 breakingColor 에 가까워져야 한다.
            float d0 = ColorDistance(atZero, highlight.breakingColor);
            float d1 = ColorDistance(atHalf, highlight.breakingColor);
            float d2 = ColorDistance(atNinety, highlight.breakingColor);
            Assert.Greater(d0, d1, "진행 50% 색이 0% 보다 목표색에 가깝지 않다");
            Assert.Greater(d1, d2, "진행 90% 색이 50% 보다 목표색에 가깝지 않다");
        }

        [UnityTest]
        public IEnumerator 파괴_불가_블록은_다른_색으로_표시된다()
        {
            DigShaftToBedrockA();
            Aim(new Vector3(32.5f, -8.5f, 32.5f), Vector3.down);

            // 나무 곡괭이로는 암반층 A 를 못 뚫는다 (SPEC 3장)
            miner.pickaxe = PickaxeTier.Wood;
            miner.Tick(true, 0.5f);
            yield return null;

            Debug.Log($"[검증] 나무 곡괭이 + {miner.TargetType} 조준 | 파괴가능={miner.TargetBreakable}, " +
                      $"진행률={miner.Progress01}, 색={Fmt(highlight.CurrentColor)}");

            Assert.AreEqual(BlockType.BedrockA, miner.TargetType);
            Assert.IsFalse(miner.TargetBreakable);
            Assert.AreEqual(0f, miner.Progress01, "파괴 불가인데 진행률이 쌓였다");
            Assert.IsTrue(highlight.Visible, "파괴 불가 블록도 하이라이트는 보여야 한다");
            AssertColorEquals(highlight.blockedColor, highlight.CurrentColor, "파괴 불가 블록이 blockedColor 가 아니다");

            // 철 곡괭이로 바꾸면 같은 블록이 파괴 가능해지고 색도 돌아와야 한다.
            miner.pickaxe = PickaxeTier.Iron;
            miner.Tick(false, 0f);
            yield return null;

            Debug.Log($"[검증] 철 곡괭이로 교체 후 | 파괴가능={miner.TargetBreakable}, 색={Fmt(highlight.CurrentColor)}");
            Assert.IsTrue(miner.TargetBreakable);
            AssertColorEquals(highlight.idleColor, highlight.CurrentColor, "철 곡괭이로 바꿨는데 여전히 blockedColor 다");
        }

        [UnityTest]
        public IEnumerator 옛_바닥_암반은_강철_곡괭이로도_파괴_불가로_표시된다()
        {
            for (int d = 0; d < WorldSettings.BedrockCDepth; d++)
                bootstrap.World.SetBlock(20, WorldSettings.YOfDepth(d), 20, BlockType.Air);
            bootstrap.World.FlushDirtyChunks();

            Aim(new Vector3(20.5f, WorldSettings.YOfDepth(WorldSettings.BedrockCDepth) + 2.5f, 20.5f), Vector3.down);
            miner.pickaxe = PickaxeTier.Steel;
            miner.Tick(true, 5f);
            yield return null;

            Debug.Log($"[검증] 강철 곡괭이 + {miner.TargetType} | 파괴가능={miner.TargetBreakable}, " +
                      $"색={Fmt(highlight.CurrentColor)}");

            Assert.AreEqual(BlockType.BedrockC, miner.TargetType);
            Assert.IsFalse(miner.TargetBreakable, "옛 바닥 암반은 2e-1부터 드릴 전용이라 강철 곡괭이로 뚫리면 안 된다");
            AssertColorEquals(highlight.blockedColor, highlight.CurrentColor);
        }

        [UnityTest]
        public IEnumerator 하이라이트_추가_비용을_측정한다()
        {
            Aim(new Vector3(32.5f, 3f, 32.5f), Vector3.down);
            miner.Tick(false, 0f);
            yield return null;

            const int iterations = 5000;

            // 1) 매 프레임 도는 조준 레이캐스트 비용 (기존에는 좌클릭 중에만 돌던 것)
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < iterations; i++) miner.Tick(false, 0.0166f);
            sw.Stop();
            double aimUs = sw.Elapsed.TotalMilliseconds * 1000.0 / iterations;

            // 2) 하이라이트 갱신 비용 (위치 대입 + 머티리얼 색 대입)
            var block = miner.TargetBlock;
            sw.Restart();
            for (int i = 0; i < iterations; i++) highlight.SetTarget(block, Color.white);
            sw.Stop();
            double highlightUs = sw.Elapsed.TotalMilliseconds * 1000.0 / iterations;

            Debug.Log($"[성능] 조준 레이캐스트 1회 = {aimUs:0.000} µs\n" +
                      $"[성능] 하이라이트 갱신 1회 = {highlightUs:0.000} µs\n" +
                      $"[성능] 프레임당 추가 비용 합계 = {(aimUs + highlightUs) / 1000.0:0.0000} ms " +
                      $"(60fps 예산 16.67ms 대비 {(aimUs + highlightUs) / 1000.0 / 16.67 * 100:0.00}%)");

            Assert.Less((aimUs + highlightUs) / 1000.0, 0.5,
                "하이라이트가 프레임당 0.5ms 이상 잡아먹는다");
        }

        [UnityTest]
        public IEnumerator 하이라이트_켠_상태에서_100블록_파괴_프레임타임을_측정한다()
        {
            // 미너와 하이라이트를 실제로 돌리는 상태에서 대형 굴착을 한다.
            miner.enabled = true;
            bootstrap.PlayerController.enabled = false;
            Aim(new Vector3(32.5f, 3f, 32.5f), Vector3.down);

            for (int i = 0; i < 30; i++) yield return null;

            var sites = new[]
            {
                new Vector3Int(30, -18, 30),
                new Vector3Int(14, -18, 46),
                new Vector3Int(46, -34, 14),
            };

            float worstMs = 0f;
            foreach (var site in sites)
            {
                int rebuiltBefore = bootstrap.World.TotalRebuiltChunks;
                int removed = VoxelEdit.CarveBox(bootstrap.World, site, new Vector3Int(5, 4, 5));
                Assert.AreEqual(100, removed);

                yield return null;

                float spikeMs = Time.unscaledDeltaTime * 1000f;
                worstMs = Mathf.Max(worstMs, spikeMs);
                Debug.Log($"[성능] (하이라이트 켬) 100블록 파괴 @{site} | 프레임타임 {spikeMs:0.00} ms, " +
                          $"재생성 청크 {bootstrap.World.TotalRebuiltChunks - rebuiltBefore}개");
            }

            Debug.Log($"[성능] (하이라이트 켬) 최악 프레임타임 {worstMs:0.00} ms → 60fps 예산 대비 {worstMs / 16.67f * 100f:0.0}%");
            Assert.Less(worstMs, 16.67f);
        }

        static string Fmt(Color c) => $"({c.r:0.00}, {c.g:0.00}, {c.b:0.00})";

        static float ColorDistance(Color a, Color b) =>
            Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);

        static void AssertColorEquals(Color expected, Color actual, string message = null)
        {
            Assert.AreEqual(expected.r, actual.r, 0.01f, message);
            Assert.AreEqual(expected.g, actual.g, 0.01f, message);
            Assert.AreEqual(expected.b, actual.b, 0.01f, message);
        }
    }
}
