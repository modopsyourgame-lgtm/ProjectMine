using System.Collections;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 깎을 범위 표시(<see cref="CarveIndicator"/>, 옛 BlockHighlight 대체): 조준하면 보이고 허공이면 숨는다 / 색 규칙(흰→노랑 진행, 빨강 못 깎음,
    /// 파랑 인벤 가득) / 고리 반지름이 도구를 따른다 / 프레임 비용.
    /// 표시는 LateUpdate 에서 미너의 조준 상태를 읽어 갱신하므로 Tick 을 부른 뒤 한 프레임 넘겨서 읽는다.
    /// </summary>
    public class CarveIndicatorTests
    {
        GameObject bootstrapGo;
        GameBootstrap b;
        PlayerMiner miner;
        CarveIndicator indicator;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            b = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            MiningRig.QuietBootstrap(b);
            miner = b.Miner;
            indicator = b.Highlight;
            miner.pickaxe = PickaxeTier.Wood;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        static float ColorDistance(Color a, Color c) => Mathf.Abs(a.r - c.r) + Mathf.Abs(a.g - c.g) + Mathf.Abs(a.b - c.b);

        [UnityTest]
        public IEnumerator 조준하면_보이고_허공이면_숨는다()
        {
            // 처음엔 아무것도 안 겨눴다 (지상에서 시작)
            Assert.IsNotNull(indicator, "GameBootstrap 이 범위 표시를 만들지 않았다");
            Assert.AreSame(miner, indicator.miner, "표시가 미너를 못 본다");

            var point = new Vector3(40f, 0f, 40f);
            MiningRig.AimAtSurface(b, point);   // 눌러서 깎는 중이 아니다 — 조준만
            yield return null;
            bool visibleAimed = indicator.Visible;
            Vector3 shownPoint = indicator.CurrentPoint;
            float shownRadius = indicator.CurrentRadius;
            Vector3 up = indicator.transform.up;
            Vector3 pos = indicator.transform.position;

            MiningRig.LookDir(b, new Vector3(40f, 1.6f, 40f), new Vector3(0.2f, 1f, 0.2f));
            miner.Tick(false, 0f);
            yield return null;
            bool visibleSky = indicator.Visible;

            MiningRig.AimAtSurface(b, point);
            yield return null;
            bool visibleAgain = indicator.Visible;

            Debug.Log($"[검증] 범위 표시 보임/숨김: 조준만 하면 보임={visibleAimed} (점 {shownPoint}, 반지름 {shownRadius}, 고리 위쪽 축 {up}, 위치 {pos}), 하늘을 보면 보임={visibleSky}, 다시 조준하면 보임={visibleAgain}");
            Assert.IsTrue(visibleAimed, "조준했는데 안 보인다");
            Assert.AreEqual(miner.TargetPoint.x, shownPoint.x, 1e-4f);
            Assert.AreEqual(miner.TargetPoint.y, shownPoint.y, 1e-4f);
            Assert.AreEqual(miner.TargetPoint.z, shownPoint.z, 1e-4f);
            Assert.AreEqual(miner.CarveRadius, shownRadius, 1e-6f);
            Assert.Greater(Vector3.Dot(up, miner.TargetNormalF), 0.999f, "고리 묶음의 위쪽이 표면 법선과 다르다");
            Assert.AreEqual(0.03f, Vector3.Distance(pos, miner.TargetPoint), 0.005f, "표면에서 띄운 거리(surfaceOffset)");
            Assert.IsFalse(visibleSky, "허공을 봤는데 표시가 남아 있다");
            Assert.IsTrue(visibleAgain);
        }

        [UnityTest]
        public IEnumerator 색_규칙_조준만은_흰색_못_깎음은_빨강_인벤_가득은_파랑이고_서로_뚜렷이_다르다()
        {
            var stage = new MiningRig.Stage(b, BlockType.HardStone, -19f);

            // 조준만: 흰색(idle)
            stage.Aim(stage.EyeAt(3f));
            yield return null;
            Color idle = indicator.CurrentColor;

            // 맨손: 빨강
            miner.Unequip();
            stage.Aim(stage.EyeAt(3f));
            yield return null;
            Color bare = indicator.CurrentColor;
            var bareBlocker = miner.Blocker;

            // 나무 곡괭이 + 암반 A: 빨강
            miner.pickaxe = PickaxeTier.Wood;
            MiningRig.FillMaterial(b.World, stage.TunnelMin(), stage.TunnelMax, BlockType.BedrockA);
            stage.Aim(stage.EyeAt(3f));
            yield return null;
            Color tier = indicator.CurrentColor;
            var tierBlocker = miner.Blocker;

            // 광맥: 빨강
            MiningRig.FillMaterial(b.World, stage.TunnelMin(), stage.TunnelMax, BlockType.GoldVein);
            miner.pickaxe = PickaxeTier.Drill;
            stage.Aim(stage.EyeAt(3f));
            yield return null;
            Color vein = indicator.CurrentColor;
            var veinBlocker = miner.Blocker;

            // 인벤이 가득 찬 광석: 파랑
            MiningRig.FillMaterial(b.World, stage.TunnelMin(), stage.TunnelMax, BlockType.CopperOre);
            miner.pickaxe = PickaxeTier.Wood;
            b.Inventory.Add(ItemType.CopperOre, b.Inventory.Capacity);
            stage.Aim(stage.EyeAt(3f));
            yield return null;
            Color full = indicator.CurrentColor;
            var fullBlocker = miner.Blocker;

            Debug.Log($"[검증] 색 규칙\n" +
                      $"        조준만 ({idle.r:0.00}, {idle.g:0.00}, {idle.b:0.00}) / 맨손[{bareBlocker}] ({bare.r:0.00}, {bare.g:0.00}, {bare.b:0.00}) / 티어 부족[{tierBlocker}] ({tier.r:0.00}, {tier.g:0.00}, {tier.b:0.00}) / " +
                      $"광맥[{veinBlocker}] ({vein.r:0.00}, {vein.g:0.00}, {vein.b:0.00}) / 인벤 가득[{fullBlocker}] ({full.r:0.00}, {full.g:0.00}, {full.b:0.00})\n" +
                      $"        색 거리: 빨강-파랑 {ColorDistance(tier, full):0.00}, 흰-빨강 {ColorDistance(idle, tier):0.00}, 흰-파랑 {ColorDistance(idle, full):0.00}");

            Assert.AreEqual(MiningBlocker.NoPickaxe, bareBlocker);
            Assert.AreEqual(MiningBlocker.TierTooLow, tierBlocker);
            Assert.AreEqual(MiningBlocker.Unbreakable, veinBlocker);
            Assert.AreEqual(MiningBlocker.InventoryFull, fullBlocker);
            Assert.AreEqual(0f, ColorDistance(idle, indicator.idleColor), 0.01f, "조준만 할 때가 idleColor 가 아니다");
            Assert.AreEqual(0f, ColorDistance(bare, indicator.blockedColor), 0.01f);
            Assert.AreEqual(0f, ColorDistance(tier, indicator.blockedColor), 0.01f);
            Assert.AreEqual(0f, ColorDistance(vein, indicator.blockedColor), 0.01f);
            Assert.AreEqual(0f, ColorDistance(full, indicator.inventoryFullColor), 0.01f);
            Assert.Greater(ColorDistance(tier, full), 0.5f, "못 깎음(빨강)과 인벤 가득(파랑)이 너무 비슷하다");
            Assert.Greater(ColorDistance(idle, tier), 0.5f, "조준만(흰색)과 못 깎음(빨강)이 너무 비슷하다");
            Assert.Greater(ColorDistance(idle, full), 0.5f, "조준만(흰색)과 인벤 가득(파랑)이 너무 비슷하다");
        }

        /// <summary>테스트용 가짜 보호 쪽 — 모든 칸이 보호다. 지금 겨눈 곳이 어디든 보호 칸이 된다.</summary>
        sealed class ProtectEverything : IProtectionSource
        {
            public bool IsCellProtected(Vector3Int cell) => true;
        }

        [UnityTest]
        public IEnumerator 보호_칸을_조준하면_빨강이고_눌러도_흰색에서_노랑으로_안_차오른다()
        {
            // ColorFor 의 default 가 진행률 색(흰→노랑)이라 새 사유(Protected)를 case 로 안 넣으면 "깎이는 중" 처럼 보이는 거짓 안내가 된다.
            var stage = new MiningRig.Stage(b, BlockType.HardStone, -19f);
            miner.Protection = new ProtectEverything();
            stage.Aim(stage.EyeAt(3f));
            yield return null;
            Color shown = indicator.CurrentColor;
            var blocker = miner.Blocker;

            var seen = new System.Collections.Generic.List<Color> { shown };
            for (int t = 0; t < 10; t++)
            {
                miner.Tick(true, MiningRig.TickDt);
                yield return null;
                seen.Add(indicator.CurrentColor);
            }
            float progress = miner.Progress01;

            // 보호를 풀면 조준만 하는 흰색으로 돌아온다
            miner.Protection = null;
            stage.Aim(stage.EyeAt(3f));
            yield return null;
            Color released = indicator.CurrentColor;

            Debug.Log($"[검증] 보호 칸 표시색: 사유 {blocker}, 색 ({shown.r:0.00}, {shown.g:0.00}, {shown.b:0.00}), 눌러도 진행률 {progress:0.00}, 11프레임 색 거리(빨강) 최대 {seen.Max(c => ColorDistance(c, indicator.blockedColor)):0.000}, 풀면 ({released.r:0.00}, {released.g:0.00}, {released.b:0.00})");
            Assert.AreEqual(MiningBlocker.Protected, blocker);
            Assert.AreEqual(0f, ColorDistance(shown, indicator.blockedColor), 0.01f, "보호 칸이 빨강(blockedColor)이 아니다");
            Assert.Greater(ColorDistance(shown, indicator.idleColor), 0.5f, "흰색(조준만)과 안 구분된다");
            Assert.Greater(ColorDistance(shown, indicator.inventoryFullColor), 0.5f, "인벤 가득(파랑)과 안 구분된다");
            Assert.AreEqual(0f, progress, "보호 칸을 눌렀는데 진행률이 올랐다");
            foreach (var c in seen) Assert.AreEqual(0f, ColorDistance(c, indicator.blockedColor), 0.01f, "눌러도 색이 노랑 쪽으로 가면 안 된다");
            Assert.AreEqual(0f, ColorDistance(released, indicator.idleColor), 0.01f, "보호를 풀었는데 조준만 하는 색이 아니다");
        }

        [UnityTest]
        public IEnumerator 깎는_동안_색이_흰색에서_노랑으로_단조롭게_다가간다()
        {
            // 단단한 돌(경도 2.5) 벽 앞에 가만히 서서 나무 곡괭이로 판다 — 한 자리 파기 진행률이 오르는 동안 색이 노랑에 가까워져야 한다.
            var stage = new MiningRig.Stage(b, BlockType.HardStone, -19f);
            stage.Aim(stage.EyeAt(2f));
            yield return null;
            Color start = indicator.CurrentColor;

            var distances = new System.Collections.Generic.List<float> { ColorDistance(start, indicator.breakingColor) };
            var progress = new System.Collections.Generic.List<float> { miner.Progress01 };
            var sb = new StringBuilder();
            for (int t = 0; t < 16; t++)
            {
                miner.Tick(true, MiningRig.TickDt);
                yield return null;   // LateUpdate 가 색을 갱신한다
                distances.Add(ColorDistance(indicator.CurrentColor, indicator.breakingColor));
                progress.Add(miner.Progress01);
                sb.Append($"{miner.Progress01:0.00}/{distances[distances.Count - 1]:0.00} ");
            }

            Debug.Log($"[검증] 깎는 동안 (진행률/노랑까지 색 거리) 16틱: {sb}\n        시작 색 거리 {distances[0]:0.00} → 끝 {distances[distances.Count - 1]:0.00}");
            for (int i = 1; i < distances.Count; i++)
                Assert.LessOrEqual(distances[i], distances[i - 1] + 1e-4f, $"{i}번째 틱에서 색이 노랑에서 멀어졌다 (진행률 {progress[i - 1]:0.000} → {progress[i]:0.000})");
            Assert.Less(distances[distances.Count - 1], distances[0] - 0.05f, "깎았는데 색이 안 변했다");
            Assert.Greater(progress[progress.Count - 1], 0f);
        }

        public sealed class ProgressCase
        {
            public PickaxeTier Tier;
            public BlockType Host;
            public float Yc, HalfHeight, HostHalfHeight;
            public override string ToString() => $"{Tier} {Host}";
        }

        static readonly ProgressCase[] ProgressCases =
        {
            new ProgressCase { Tier = PickaxeTier.Wood, Host = BlockType.Dirt, Yc = -2f, HalfHeight = 1.5f, HostHalfHeight = 1.9f },
            new ProgressCase { Tier = PickaxeTier.Wood, Host = BlockType.WeakStone, Yc = -7f, HalfHeight = 2.4f, HostHalfHeight = 5.5f },
            new ProgressCase { Tier = PickaxeTier.Wood, Host = BlockType.HardStone, Yc = -19f, HalfHeight = 2.4f, HostHalfHeight = 5.5f },
            new ProgressCase { Tier = PickaxeTier.Drill, Host = BlockType.WeakStone, Yc = -7f, HalfHeight = 2.4f, HostHalfHeight = 5.5f },
            new ProgressCase { Tier = PickaxeTier.Drill, Host = BlockType.HardStone, Yc = -19f, HalfHeight = 2.4f, HostHalfHeight = 5.5f },
        };

        [UnityTest]
        public IEnumerator 걸으며_연속_굴착할_때_진행률_표시가_얼마나_오르는지_측정한다([ValueSource(nameof(ProgressCases))] ProgressCase pc)
        {
            // 측정만 한다(단언은 최소한). 조준점이 한 자리 파기 기준점에서 반지름의 0.35배 넘게 옮겨 가면 새 자리 파기라 진행률이 0 부터 다시 오른다 —
            // 연한 재질에서 앞으로 나아가며 파면 표시가 노랑까지 가기 전에 계속 리셋되는지 본다. 값(0.35)은 손맛이라 바꾸지 않는다.
            var stage = new MiningRig.Stage(b, pc.Host, pc.Yc, halfHeight: pc.HalfHeight, hostHalfHeight: pc.HostHalfHeight);
            MiningRig.Equip(b, pc.Tier);
            var pilot = new MiningRig.Pilot(b, stage.EyeAt(4f), Vector3.right);
            var ledger = new MiningRig.Ledger(miner);

            const int ticks = 200;
            float max = 0f, sum = 0f, previous = 0f;
            int resets = 0;
            for (int t = 0; t < ticks; t++)
            {
                pilot.Follow();
                ledger.Step();
                float p = miner.Progress01;
                sum += p;
                if (p > max) max = p;
                if (p < previous - 0.05f) resets++;   // 눈에 띄게 줄어들면 새 자리 파기(리셋)로 센다
                previous = p;
            }

            Color atMax = Color.Lerp(indicator.idleColor, indicator.breakingColor, max);
            Debug.Log($"[검증] 걸으며 연속 굴착 {pc.Tier} / {pc.Host} {ledger.Ticks}틱({ledger.Ticks * MiningRig.TickDt:0.#}초, 반지름 {miner.CarveRadius}m, 리셋 거리 {miner.CarveRadius * 0.35f:0.00}m): " +
                      $"진행률 최대 {max:0.00} / 평균 {sum / ticks:0.00}, 리셋 {resets}번(평균 {(resets > 0 ? (float)ticks / (resets + 1) : ticks):0.#}틱마다), 최대일 때 색 ({atMax.r:0.00}, {atMax.g:0.00}, {atMax.b:0.00}) — 흰 ({indicator.idleColor.r:0.00}, {indicator.idleColor.g:0.00}, {indicator.idleColor.b:0.00}) → 노랑 ({indicator.breakingColor.r:0.00}, {indicator.breakingColor.g:0.00}, {indicator.breakingColor.b:0.00})");
            Assert.AreEqual(ticks, ledger.Ticks, "측정 중 깎기 틱이 끊겼다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 고리_반지름이_도구에_맞게_바뀐다()
        {
            var point = new Vector3(40f, 0f, 40f);
            var sb = new StringBuilder("[검증] 범위 표시 반지름: ");
            foreach (var (tier, radius) in new[] { (PickaxeTier.Wood, 0.8f), (PickaxeTier.Iron, 0.8f), (PickaxeTier.Steel, 0.8f), (PickaxeTier.Drill, 1.6f) })
            {
                miner.pickaxe = tier;
                MiningRig.AimAtSurface(b, point);
                yield return null;

                var mesh = indicator.GetComponent<MeshFilter>().sharedMesh;
                float extent = mesh.bounds.extents.x;
                sb.Append($"{tier}={indicator.CurrentRadius:0.0}m(고리 메쉬 반폭 {extent:0.000}) ");
                Assert.AreEqual(radius, indicator.CurrentRadius, 1e-6f, $"{tier} 의 표시 반지름");
                Assert.AreEqual(miner.CarveRadius, indicator.CurrentRadius, 1e-6f, $"{tier}: 표시 반지름과 실제 깎는 반지름이 다르다");
                Assert.AreEqual(radius, extent, 0.05f, $"{tier}: 고리 메쉬가 반지름 {radius}m 로 만들어지지 않았다");
            }
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 프레임_비용이_0_5ms_미만이다()
        {
            MiningRig.AimAtSurface(b, new Vector3(40f, 0f, 40f));
            yield return null;

            // LateUpdate 그대로: 미너 상태를 읽고 색을 정하고 SetTarget. 도구가 안 바뀌는 평소 프레임이다.
            var lateUpdate = typeof(CarveIndicator).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(lateUpdate);
            for (int i = 0; i < 200; i++) lateUpdate.Invoke(indicator, null);   // 워밍업

            const int frames = 3000;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < frames; i++) lateUpdate.Invoke(indicator, null);
            sw.Stop();
            double steadyMs = sw.Elapsed.TotalMilliseconds / frames;

            // 도구를 바꿔 고리 메쉬를 다시 만드는 프레임 (드물다)
            sw.Restart();
            const int rebuilds = 200;
            for (int i = 0; i < rebuilds; i++)
                indicator.SetTarget(new Vector3(40f, 0f, 40f), Vector3.up, i % 2 == 0 ? 0.8f : 1.6f, Color.white);
            sw.Stop();
            double rebuildMs = sw.Elapsed.TotalMilliseconds / rebuilds;

            Debug.Log($"[검증] 범위 표시 프레임 비용 (-nographics 라 그리기 비용은 빠져 있다): 평소 LateUpdate {steadyMs * 1000.0:0.0} us/프레임 ({frames}회 평균), " +
                      $"반지름이 바뀌어 고리 메쉬를 다시 만드는 프레임 {rebuildMs * 1000.0:0.0} us ({rebuilds}회 평균) — 예산 500 us");
            Assert.Less(steadyMs, 0.5, "평소 프레임 비용이 0.5ms 를 넘는다");
            Assert.Less(rebuildMs, 0.5, "고리 메쉬 재생성 비용이 0.5ms 를 넘는다");
        }
    }
}
