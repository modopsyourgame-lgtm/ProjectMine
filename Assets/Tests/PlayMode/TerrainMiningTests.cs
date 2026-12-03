using System;
using System.Collections;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-1 구 깎기를 실제 부트스트랩 위에서 검증한다 (EditMode TerrainCarveTests 의 통합판):
    /// 조준 → 깎기 → 인벤. 배치모드엔 마우스가 없으므로 PlayerMiner.Tick 을 직접 부른다.
    ///
    /// 광석 회계의 정답지는 **밀도 장에서 직접 읽은 광석 재질 질량의 감소량** 이다 — 깎기 계산이 낸 CarveResult 와 인벤 개수가 이 값과
    /// 맞아야 한다(밀도는 정수라 틱마다 줄임을 반올림해도 합이 정확히 맞는다). 옛 1m 칸 호환 층(GetBlock)은 쓰지 않는다 —
    /// 칸 평균이 구 모양 깎기에서 깔끔하게 뒤집히지 않아 "칸이 파였나" 는 이 모델에서 의미가 없다.
    /// </summary>
    public class TerrainMiningTests
    {
        GameObject bootstrapGo;
        GameBootstrap b;
        VoxelWorld world;
        PlayerMiner miner;
        Inventory inv;

        /// <summary>약한 돌(깊이 4~9, 경도 1.2) 층 한가운데 / 단단한 돌(깊이 12~24, 경도 2.5) 층 한가운데. 호스트 재질이 그 깊이의 지층과 같다.</summary>
        const float WeakYc = -7f;
        const float HardYc = -19f;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            b = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            MiningRig.QuietBootstrap(b);
            world = b.World;
            miner = b.Miner;
            inv = b.Inventory;
            miner.pickaxe = PickaxeTier.Wood;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) UnityEngine.Object.Destroy(bootstrapGo);
            yield return null;
        }

        // ── 도우미 ──

        static Vector3 SamplePos(int n)
        {
            int j = n / (DensityField.SX * DensityField.SZ);
            int k = (n / DensityField.SX) % DensityField.SZ;
            int i = n % DensityField.SX;
            return new Vector3(WorldSettings.SampleCenter(i), WorldSettings.SampleCenterY(j), WorldSettings.SampleCenter(k));
        }

        /// <summary>before 와 달라진 표본 수. within 에 드는 것과 안 드는 것을 나눠 센다.</summary>
        int CountChanged(ushort[] before, Func<Vector3, bool> within, out int outside)
        {
            int inside = 0;
            outside = 0;
            var now = world.Field.Density;
            for (int n = 0; n < now.Length; n++)
            {
                if (now[n] == before[n]) continue;
                if (within(SamplePos(n))) inside++; else outside++;
            }
            return inside + outside;
        }

        ushort[] Snapshot() => (ushort[])world.Field.Density.Clone();

        // ── a. 조준 → 깎기 ──

        [UnityTest]
        public IEnumerator 지표를_겨누면_조준점과_법선과_반지름이_맞고_깎으면_밀도가_줄어든다()
        {
            var point = new Vector3(40f, 0f, 40f);
            MiningRig.AimAtSurface(b, point);

            Assert.IsTrue(miner.HasTarget, "지표를 겨눴는데 조준이 없다");
            Assert.AreEqual(0f, miner.TargetPoint.y, 0.06f, "조준점 높이가 지표(y=0)가 아니다");
            Assert.AreEqual(point.x, miner.TargetPoint.x, 0.1f);
            Assert.AreEqual(point.z, miner.TargetPoint.z, 0.1f);
            Assert.Greater(miner.TargetNormalF.y, 0.9f, "평평한 지표의 법선이 위쪽이 아니다");
            Assert.AreEqual(BlockType.Dirt, miner.TargetType);
            Assert.IsTrue(miner.TargetBreakable);
            Assert.AreEqual(MiningBlocker.None, miner.Blocker);
            Assert.AreEqual(0.8f, miner.CarveRadius, 1e-6f, "곡괭이 반지름");
            Assert.AreEqual(ItemType.None, miner.TargetDrop);

            var before = Snapshot();
            double mass0 = MiningRig.TotalMass(world);
            int started = 0;
            miner.MiningStarted += () => started++;

            // 나무 곡괭이 + 흙(경도 0.5): 틱 5번 = 작업량 5 x 0.05 x 1.0 → 깎인 질량 0.5m³
            var ledger = new MiningRig.Ledger(miner);
            for (int t = 0; t < 5; t++) Assert.IsTrue(ledger.Step(), $"{t + 1}번째 틱이 안 돌았다");
            double removed = mass0 - MiningRig.TotalMass(world);
            float progress = miner.Progress01;

            int changed = CountChanged(before, p => Mathf.Abs(p.x - 40f) < 2.2f && Mathf.Abs(p.z - 40f) < 2.4f, out int outside);
            Debug.Log($"[검증] 지표 한 점(40,0,40) 조준 → 곡괭이 5틱: 조준점 {miner.TargetPoint}, 법선 {miner.TargetNormalF}, 재질 {miner.TargetType}, 반지름 {miner.CarveRadius}\n" +
                      $"        밀도 장 질량 감소 {removed:0.0000}m³ (기대 0.5 = 5틱 x 0.05초 x 배율 1 / 경도 0.5), 장부 {ledger.Removed:0.0000}m³, 바뀐 표본 {changed}개(범위 밖 {outside}개), 진행률 {progress:0.00}, MiningStarted {started}회");

            Assert.AreEqual(0.5, removed, 0.5 * 0.03, "깎인 질량이 배율/경도 x 시간과 다르다");
            Assert.AreEqual(removed, ledger.Removed, 2e-3, "CarveResult 장부와 밀도 장의 질량 감소가 다르다");
            Assert.Greater(changed, 10);
            Assert.AreEqual(0, outside, "구 지지 반지름 밖의 표본이 바뀌었다");
            Assert.Greater(progress, 0f, "깎았는데 진행률이 0 이다");
            Assert.LessOrEqual(progress, 1f);
            Assert.AreEqual(1, started, "깎이기 시작할 때 한 번만 나야 한다 (틱마다 나면 안 된다)");

            // 손을 뗐다 다시 쥐면 새로 시작이다
            miner.Tick(false, 0f);
            Assert.AreEqual(0f, miner.Progress01, "손을 뗐는데 진행률이 남았다");
            ledger.Step();
            ledger.Step();
            Assert.AreEqual(2, started, "손을 뗀 뒤 다시 쥐면 한 번 더 나야 한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 허공이나_사거리_밖을_겨누면_조준이_없고_깎이지_않는다()
        {
            var before = Snapshot();
            int started = 0;
            miner.MiningStarted += () => started++;

            // 하늘
            MiningRig.LookDir(b, new Vector3(40f, 1.6f, 40f), new Vector3(0.2f, 1f, 0.2f));
            miner.Tick(true, MiningRig.TickDt);
            Assert.IsFalse(miner.HasTarget, "하늘을 봤는데 조준이 있다");
            Assert.AreEqual(float.PositiveInfinity, miner.TargetDistance);

            // 사거리(5m) 밖의 지표: 눈 높이 1.6, 앞 5.5m
            MiningRig.LookFrom(b, new Vector3(40f, 1.6f, 34f), new Vector3(40f, 0f, 39.6f));
            miner.Tick(true, MiningRig.TickDt);
            bool farHas = miner.HasTarget;
            float farDistance = miner.TargetDistance;
            Assert.IsFalse(farHas, $"사거리(5m) 밖인데 조준이 잡혔다 (거리 {farDistance})");

            // 사거리 안
            MiningRig.LookFrom(b, new Vector3(40f, 1.6f, 36f), new Vector3(40f, 0f, 39.6f));
            miner.Tick(false, 0f);
            Assert.IsTrue(miner.HasTarget);
            Assert.Less(miner.TargetDistance, miner.reach);

            Assert.AreEqual(0, CountChanged(before, p => true, out _), "조준이 없는데 지형이 바뀌었다");
            Assert.AreEqual(0, miner.CarveTickCount, "조준이 없는데 깎기 틱이 돌았다");
            Assert.AreEqual(0, started);
            yield return null;
        }

        // ── b. 사유 ──

        // [UnityTest] 는 [TestCase] 와 같이 못 쓴다("Method has non-void return value") — 사례 표는 [ValueSource] 로 준다.
        public sealed class BlockerCase
        {
            public int Tier;   // 맨손은 -1
            public BlockType Wall;
            public MiningBlocker Expected;
            public string Text;
            public bool FullInventory;
            public string Label;
            public override string ToString() => Label;
        }

        static readonly BlockerCase[] BlockerCases =
        {
            new BlockerCase { Tier = -1, Wall = BlockType.WeakStone, Expected = MiningBlocker.NoPickaxe, Text = "곡괭이 필요", Label = "맨손 + 돌" },
            new BlockerCase { Tier = 0, Wall = BlockType.BedrockA, Expected = MiningBlocker.TierTooLow, Text = "철 곡괭이 필요", Label = "나무 + 암반 A" },
            new BlockerCase { Tier = 1, Wall = BlockType.BedrockB, Expected = MiningBlocker.TierTooLow, Text = "강철 곡괭이 필요", Label = "철 + 암반 B" },
            new BlockerCase { Tier = 2, Wall = BlockType.BedrockC, Expected = MiningBlocker.TierTooLow, Text = "드릴 필요", Label = "강철 + 옛 바닥 암반(드릴 전용)" },
            new BlockerCase { Tier = 3, Wall = BlockType.BedrockBottom, Expected = MiningBlocker.Unbreakable, Text = "더 깊이 팔 수 없다", Label = "드릴 + 맵 최하단 바닥" },
            new BlockerCase { Tier = 3, Wall = BlockType.CopperVein, Expected = MiningBlocker.Unbreakable, Text = "[Q] 추출기", Label = "드릴 + 광맥(구리)" },
            new BlockerCase { Tier = 3, Wall = BlockType.DiamondVein, Expected = MiningBlocker.Unbreakable, Text = "[Q] 추출기", Label = "드릴 + 광맥(다이아몬드)" },
            new BlockerCase { Tier = 0, Wall = BlockType.CopperOre, Expected = MiningBlocker.InventoryFull, Text = "인벤토리가 가득 찼다", FullInventory = true, Label = "나무 + 구리 광석, 인벤 가득" },
        };

        [UnityTest]
        public IEnumerator 못_깎는_사유가_맞고_그동안_밀도는_하나도_안_변한다([ValueSource(nameof(BlockerCases))] BlockerCase c)
        {
            int tier = c.Tier;
            BlockType wall = c.Wall;
            MiningBlocker expected = c.Expected;
            string text = c.Text;
            bool fullInventory = c.FullInventory;
            string label = c.Label;
            var stage = new MiningRig.Stage(b, BlockType.WeakStone, WeakYc);
            MiningRig.FillMaterial(world, stage.TunnelMin(), stage.TunnelMax, wall);
            if (tier < 0) miner.Unequip(); else miner.pickaxe = (PickaxeTier)tier;
            inv.Clear();
            if (fullInventory) inv.Add(ItemDatabase.DropOf(wall), inv.Capacity);

            int started = 0;
            miner.MiningStarted += () => started++;
            stage.Aim(stage.EyeAt(3f));
            var before = Snapshot();

            var ledger = new MiningRig.Ledger(miner);
            for (int t = 0; t < 40; t++) Assert.IsFalse(ledger.Step(), "못 깎는 곳인데 깎기 틱이 돌았다");

            string shown = MiningBlockerText.Of(miner.Blocker, miner.TargetType);
            int changed = CountChanged(before, p => true, out _);
            Debug.Log($"[검증] {label}: 조준 {miner.TargetType}, 사유 {miner.Blocker}, 문구 \"{shown}\", 깎임 가능 {miner.TargetBreakable}, 틱 {miner.CarveTickCount}, 바뀐 표본 {changed}개, MiningStarted {started}회");

            Assert.IsTrue(miner.HasTarget, "벽을 겨눴는데 조준이 없다");
            Assert.AreEqual(wall, miner.TargetType, "조준한 재질이 다르다");
            Assert.IsFalse(miner.TargetBreakable);
            Assert.AreEqual(expected, miner.Blocker);
            Assert.AreEqual(text, shown);
            Assert.AreEqual(0, miner.CarveTickCount);
            Assert.AreEqual(0, changed, "못 깎는 사유인데 밀도가 바뀌었다");
            Assert.AreEqual(0, started, "못 깎는 클릭에서 MiningStarted 가 났다");
            Assert.AreEqual(0f, miner.Progress01);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 자연_지층의_바닥_암반과_맵_최하단을_조준해도_사유가_맞다()
        {
            // 위쪽 지층을 방 모양으로 비워 자연 상태의 암반 바닥이 드러나게 한다. 재질은 지형 생성 그대로다.
            MiningRig.ClearBox(world, new Vector3(20f, -9.9f, 40f), new Vector3(36f, -5f, 54f));      // 바닥 = 깊이 10 암반 A 윗면(y=-10)
            MiningRig.ClearBox(world, new Vector3(20f, -61.9f, 40f), new Vector3(36f, -58f, 54f));    // 바닥 = 깊이 62 맵 최하단(y=-62)

            // 나무 곡괭이로 암반 A
            MiningRig.LookFrom(b, new Vector3(25.5f, -7f, 47f), new Vector3(28f, -10f, 47f));
            miner.Tick(false, 0f);
            var typeA = miner.TargetType;
            var blockerA = miner.Blocker;
            string textA = MiningBlockerText.Of(miner.Blocker, miner.TargetType);

            // 드릴로 맵 최하단
            miner.pickaxe = PickaxeTier.Drill;
            MiningRig.LookFrom(b, new Vector3(25.5f, -59f, 47f), new Vector3(28f, -62f, 47f));
            miner.Tick(false, 0f);
            var typeBottom = miner.TargetType;
            var blockerBottom = miner.Blocker;
            string textBottom = MiningBlockerText.Of(miner.Blocker, miner.TargetType);

            var before = Snapshot();
            var ledger = new MiningRig.Ledger(miner);
            for (int t = 0; t < 60; t++) ledger.Step();
            int changed = CountChanged(before, p => true, out _);

            Debug.Log($"[검증] 자연 지층 조준\n        깊이 10 바닥(나무): {typeA} / {blockerA} / \"{textA}\"\n        맵 최하단(드릴): {typeBottom} / {blockerBottom} / \"{textBottom}\", 60틱 뒤 바뀐 표본 {changed}개");
            Assert.AreEqual(BlockType.BedrockA, typeA);
            Assert.AreEqual(MiningBlocker.TierTooLow, blockerA);
            Assert.AreEqual("철 곡괭이 필요", textA);
            Assert.AreEqual(BlockType.BedrockBottom, typeBottom);
            Assert.AreEqual(MiningBlocker.Unbreakable, blockerBottom);
            Assert.AreEqual("더 깊이 팔 수 없다", textBottom);
            Assert.AreEqual(0, changed, "맵 최하단을 드릴로 깎았다");
            yield return null;
        }

        // ── c. 구 걸침 ──

        [UnityTest]
        public IEnumerator 구가_암반에_걸쳐도_조준점이_깎을_수_있는_재질이면_암반은_남고_철_곡괭이는_암반도_깎는다()
        {
            var stage = new MiningRig.Stage(b, BlockType.WeakStone, WeakYc);
            // 벽 뒤의 아래쪽 절반(y < yc)은 암반 A. 조준은 그 0.7m 위의 약한 돌 — 구(0.8m)가 암반에 닿는다.
            MiningRig.FillMaterial(world, new Vector3(stage.WallX, stage.Yc - 5.5f, stage.Zc - 8f), new Vector3(64f, stage.Yc, stage.Zc + 8f), BlockType.BedrockA);
            var before = Snapshot();

            miner.pickaxe = PickaxeTier.Wood;
            var ledger = new MiningRig.Ledger(miner);
            string reason = MiningRig.DigLine(b, ledger, stage.EyeAt(4f, 0.7f), Vector3.right, null, 150);

            int bedrockChanged = 0, stoneChanged = 0;
            var now = world.Field.Density;
            for (int n = 0; n < now.Length; n++)
            {
                if (now[n] == before[n]) continue;
                if ((BlockType)world.Field.Material[n] == BlockType.BedrockA) bedrockChanged++; else stoneChanged++;
            }
            Debug.Log($"[검증] 약한 돌 위 0.7m 를 조준한 나무 곡괭이 150틱({reason}): 약한 돌 {stoneChanged}개 깎임, 암반 A {bedrockChanged}개 깎임, 구 안에 못 깎은 고체가 있었다={ledger.SawSkippedSolid}, 깎인 부피 {ledger.Removed:0.00}m³");
            Assert.AreEqual("틱 상한", reason, "조준점은 약한 돌이라 끝까지 깎여야 한다");
            Assert.Greater(stoneChanged, 100, "깎을 수 있는 쪽이 안 깎였다");
            Assert.AreEqual(0, bedrockChanged, "나무 곡괭이로 암반 A 가 깎였다");
            Assert.IsTrue(ledger.SawSkippedSolid, "구가 암반에 걸쳤는데 못 깎은 고체가 있었다고 안 알렸다");

            // 같은 자리를 철 곡괭이로 — 암반 A 도 깎인다
            miner.pickaxe = PickaxeTier.Iron;
            var ironLedger = new MiningRig.Ledger(miner);
            string ironReason = MiningRig.DigLine(b, ironLedger, stage.EyeAt(4f, 0.7f), Vector3.right, null, 150);
            int ironBedrock = 0;
            for (int n = 0; n < now.Length; n++)
                if (now[n] != before[n] && (BlockType)world.Field.Material[n] == BlockType.BedrockA) ironBedrock++;
            Debug.Log($"[검증] 같은 자리를 철 곡괭이로 150틱({ironReason}): 암반 A {ironBedrock}개 깎임");
            Assert.Greater(ironBedrock, 20, "철 곡괭이는 암반 A 도 깎아야 한다");
            yield return null;
        }

        // ── d. 광석 회계 ──

        public sealed class OreDigCase
        {
            public PickaxeTier Tier;
            public BlockType Ore;
            public int Lines;
            public override string ToString() => $"{Tier} {Ore} {Lines}줄";
        }

        static readonly OreDigCase[] OreDigCases =
        {
            new OreDigCase { Tier = PickaxeTier.Wood, Ore = BlockType.CopperOre, Lines = 9 },
            new OreDigCase { Tier = PickaxeTier.Iron, Ore = BlockType.IronOre, Lines = 9 },
            new OreDigCase { Tier = PickaxeTier.Steel, Ore = BlockType.GoldOre, Lines = 9 },
            new OreDigCase { Tier = PickaxeTier.Drill, Ore = BlockType.IronOre, Lines = 4 },
        };

        [UnityTest]
        public IEnumerator 광석_덩어리를_파면_아이템_개수가_깎인_광석_부피와_같다([ValueSource(nameof(OreDigCases))] OreDigCase digCase)
        {
            PickaxeTier tier = digCase.Tier;
            BlockType ore = digCase.Ore;
            int lines = digCase.Lines;
            // 단단한 돌 층 한가운데 방의 벽에 광석 3m 정육면체(표본 6x6x6 = 216개 = 27m³) 를 박는다. 줄을 지어 파며 지나간다.
            var stage = new MiningRig.Stage(b, BlockType.HardStone, HardYc);
            var lo = stage.WallPoint(-1.5f, -1.5f);
            var hi = new Vector3(stage.WallX + 3f, stage.Yc + 1.5f, stage.Zc + 1.5f);
            int cells = MiningRig.ForEachSample(lo, hi, (n, i, j, k) => world.Field.Material[n] = (byte)ore);
            Assert.AreEqual(216, cells, "무대 전제: 광석 덩어리 표본 수");

            ItemType item = ItemDatabase.DropOf(ore);
            MiningRig.Equip(b, tier);
            double mass0 = MiningRig.MaterialMass(world, ore);
            var ledger = new MiningRig.Ledger(miner);

            float spacing = tier == PickaxeTier.Drill ? 1.6f : 1f;
            int perSide = Mathf.RoundToInt(Mathf.Sqrt(lines));
            var reasons = new StringBuilder();
            for (int a = 0; a < perSide; a++)
            for (int c = 0; c < perSide; c++)
            {
                float dy = (a - (perSide - 1) * 0.5f) * spacing;
                float dz = (c - (perSide - 1) * 0.5f) * spacing;
                string reason = MiningRig.DigLine(b, ledger, stage.EyeAt(4f, dy, dz), Vector3.right, m => m.TargetPoint.x > stage.WallX + 3.3f, 4000);
                reasons.Append(reason).Append(' ');
            }

            double carved = mass0 - MiningRig.MaterialMass(world, ore);
            int items = inv.TotalCount(item);
            float remainder = miner.OreRemainder(ore);
            Debug.Log($"[검증] {tier}(반지름 {miner.CarveRadius}m) 로 {ore} 3m 덩어리(27m³)를 {lines}줄 파기 ({ledger.Ticks}틱 = {ledger.Ticks * MiningRig.TickDt:0.0}초, 줄 종료: {reasons})\n" +
                      $"        밀도 장에서 읽은 광석 질량 감소 {carved:0.0000}m³ / 장부(CarveResult 합) {ledger.ByMaterial[(int)ore]:0.0000}m³ / 인벤 {ItemDatabase.DisplayName(item)} {items}개 + 미만 잔여 {remainder:0.0000}개 = {items + remainder:0.0000}\n" +
                      $"        광석 아이템 = 광석 부피(m³) / {TerrainGenerator.OreVolumePerItem}");

            Assert.AreEqual(carved, ledger.ByMaterial[(int)ore], 2e-3, "CarveResult 장부가 밀도 장의 광석 질량 감소와 다르다");
            Assert.AreEqual(carved / TerrainGenerator.OreVolumePerItem, items + remainder, 2e-3, "인벤 개수 + 잔여가 깎인 광석 부피와 다르다");
            Assert.GreaterOrEqual(remainder, 0f);
            Assert.Less(remainder, 1f, "잔여가 1개 이상 남았다 — 받아 갈 수 있는 아이템이 안 건네졌다");
            Assert.LessOrEqual(Mathf.Abs((float)(items - carved)), 1f, "개수가 부피와 1개 넘게 다르다");
            Assert.Greater(carved, 12.0, "덩어리를 충분히 파지 못했다 — 테스트가 의미 있으려면 절반 가까이는 파야 한다");
            Assert.Greater(items, 10);
            Assert.AreEqual(0, inv.TotalCount() - items, "광석 말고 다른 아이템이 들어왔다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 실제_지형의_광석_덩어리를_파도_아이템_개수가_깎인_광석_부피와_같다()
        {
            // 지형 생성이 심은 덩어리를 그대로 쓴다. 가장 얕은 구리 덩어리 하나를 골라 그 위(지표)에서 드릴로 수직으로 파고 내려간다.
            var lump = FindLump(BlockType.CopperOre, out Vector3 center, out float minY);
            Assert.IsNotNull(lump, "지형에서 구리 덩어리를 못 찾았다");

            MiningRig.Equip(b, PickaxeTier.Drill);
            double mass0 = MiningRig.MaterialMass(world, BlockType.CopperOre);
            var ledger = new MiningRig.Ledger(miner);

            // 카메라는 덩어리 중심 바로 위 지표에서 아래를 보고, 조준점까지 1.5m 를 유지하며 내려간다.
            var pilot = new MiningRig.Pilot(b, new Vector3(center.x, 1.5f, center.z), Vector3.down);
            string reason = "틱 상한";
            for (int t = 0; t < 2400; t++)
            {
                pilot.Follow();
                ledger.Step();
                if (!miner.HasTarget) { reason = "조준 없음"; break; }
                if (!miner.TargetBreakable) { reason = $"못 깎음({miner.Blocker})"; break; }
                if (miner.TargetPoint.y < minY - 0.6f) { reason = "덩어리 아래까지 팜"; break; }
            }

            double carved = mass0 - MiningRig.MaterialMass(world, BlockType.CopperOre);
            int items = inv.TotalCount(ItemType.CopperOre);
            float remainder = miner.OreRemainder(BlockType.CopperOre);
            Debug.Log($"[검증] 실제 구리 덩어리(표본 {lump.Value}개, 중심 {center}, 바닥 y={minY:0.0}) 위에서 드릴로 수직 굴착 — {ledger.Ticks}틱({reason})\n" +
                      $"        광석 질량 감소 {carved:0.0000}m³ / 장부 {ledger.ByMaterial[(int)BlockType.CopperOre]:0.0000}m³ / 인벤 구리 {items}개 + 잔여 {remainder:0.0000} = {items + remainder:0.0000}");
            Assert.AreNotEqual("조준 없음", reason);
            Assert.AreEqual(carved, ledger.ByMaterial[(int)BlockType.CopperOre], 2e-3);
            Assert.AreEqual(carved, items + remainder, 2e-3, "인벤 개수 + 잔여가 깎인 광석 부피와 다르다");
            Assert.Less(remainder, 1f);
            Assert.Greater(carved, 0.5, "덩어리를 건드리지도 못했다");
            yield return null;
        }

        /// <summary>
        /// ore 재질의 연결 덩어리 중 얕은 곳(깊이 24 이내)에서 가장 큰 것(표본 60~500개)을 하나 고른다. 그 위(지표까지) 기둥에 못 깎는 재질(광맥 등)이 없어야 한다.
        /// 반환은 표본 수. 못 찾으면 null. 드릴이 수직으로 파고 내려가도 중간에 못 깎는 재질을 안 만나게 하려는 선택이다.
        /// </summary>
        int? FindLump(BlockType ore, out Vector3 center, out float minY)
        {
            var f = world.Field;
            var visited = new bool[f.Density.Length];
            var stack = new System.Collections.Generic.Stack<int>();
            int? best = null;
            center = default;
            minY = 0f;

            for (int n0 = 0; n0 < f.Density.Length; n0++)
            {
                if (visited[n0] || f.Material[n0] != (byte)ore || f.Density[n0] < DensityScale.Iso) continue;

                int size = 0;
                Vector3 sum = Vector3.zero;
                float top = float.NegativeInfinity, bottom = float.PositiveInfinity;
                stack.Push(n0);
                visited[n0] = true;
                while (stack.Count > 0)
                {
                    int n = stack.Pop();
                    size++;
                    Vector3 p = SamplePos(n);
                    sum += p;
                    if (p.y > top) top = p.y;
                    if (p.y < bottom) bottom = p.y;
                    int j = n / (DensityField.SX * DensityField.SZ), k = n / DensityField.SX % DensityField.SZ, i = n % DensityField.SX;
                    for (int d = 0; d < 6; d++)
                    {
                        int ni = i + (d == 0 ? -1 : d == 1 ? 1 : 0), nj = j + (d == 2 ? -1 : d == 3 ? 1 : 0), nk = k + (d == 4 ? -1 : d == 5 ? 1 : 0);
                        if (!DensityField.InRange(ni, nj, nk)) continue;
                        int nn = DensityField.Index(ni, nj, nk);
                        if (visited[nn] || f.Material[nn] != (byte)ore || f.Density[nn] < DensityScale.Iso) continue;
                        visited[nn] = true;
                        stack.Push(nn);
                    }
                }

                if (size < 60 || size > 500) continue;   // 너무 작아 의미 없거나 한 번에 다 못 파는 것은 제외
                if (best.HasValue && size <= best.Value) continue;   // 가장 큰 것
                Vector3 c = sum / size;
                if (c.x < 20f || c.x > 60f || c.z < 36f || c.z > 60f) continue;   // 입구 트렌치·가장자리를 피한다
                if (top < -24f) continue;   // 너무 깊으면 수직 갱도가 길어진다

                // c 바로 위 기둥(반지름 2.2m)에 못 깎는 재질이 없어야 한다
                bool clean = true;
                for (float y = -0.5f; y > top && clean; y -= 0.5f)
                for (float dx = -2f; dx <= 2f && clean; dx += 0.5f)
                for (float dz = -2f; dz <= 2f && clean; dz += 0.5f)
                {
                    var m = f.MaterialNear(new Vector3(c.x + dx, y, c.z + dz));
                    if (m != BlockType.Air && !BlockDatabase.CanBreak(m, PickaxeTier.Drill)) clean = false;
                }
                if (!clean) continue;

                best = size;
                center = c;
                minY = bottom;
            }
            return best;
        }

        // ── e. 인벤 가득 ──

        [UnityTest]
        public IEnumerator 인벤에_그_광석_자리가_없으면_광석_표본은_안_깎이고_돌은_계속_깎인다()
        {
            // 돌 껍질 0.5m 뒤에 철 광석 덩어리. 구(0.8m)가 껍질을 깎으면서 그 뒤 광석에 걸친다.
            var stage = new MiningRig.Stage(b, BlockType.WeakStone, WeakYc);
            MiningRig.FillMaterial(world, new Vector3(stage.WallX + 0.5f, stage.Yc - 1.5f, stage.Zc - 1.5f),
                                          new Vector3(stage.WallX + 3.5f, stage.Yc + 1.5f, stage.Zc + 1.5f), BlockType.IronOre);
            MiningRig.Equip(b, PickaxeTier.Steel);
            inv.Add(ItemType.IronOre, inv.Capacity);
            Assert.AreEqual(0, inv.RoomFor(ItemType.IronOre));

            double ore0 = MiningRig.MaterialMass(world, BlockType.IronOre);
            double stone0 = MiningRig.MaterialMass(world, BlockType.WeakStone);
            var ledger = new MiningRig.Ledger(miner);
            string reason = MiningRig.DigLine(b, ledger, stage.EyeAt(3f), Vector3.right, null, 400);

            double oreRemoved = ore0 - MiningRig.MaterialMass(world, BlockType.IronOre);
            double stoneRemoved = stone0 - MiningRig.MaterialMass(world, BlockType.WeakStone);
            Debug.Log($"[검증] 철 가득(차단) + 돌 껍질 뒤의 철 광석 덩어리: {ledger.Ticks}틱({reason}) — 약한 돌 {stoneRemoved:0.000}m³ 깎임, 철 광석 {oreRemoved:0.0000}m³ 깎임, 사유 {miner.Blocker}, 인벤 {inv.TotalCount(ItemType.IronOre)}/{inv.Capacity}");

            Assert.AreEqual(0.0, oreRemoved, 1e-9, "자리가 없는 광석이 깎였다");
            Assert.Greater(stoneRemoved, 0.3, "돌은 계속 깎여야 한다 (옛 규칙: 가득 차도 돌은 판다)");
            Assert.AreEqual($"못 깎음({MiningBlocker.InventoryFull})", reason, "껍질을 깎고 나면 광석 면이 조준되어 인벤 가득 사유로 멎어야 한다");
            Assert.AreEqual(inv.Capacity, inv.TotalCount(ItemType.IronOre), "인벤 개수가 바뀌었다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 자리가_둘뿐일_때_한_틱에_1m3_넘게_깎여도_인벤_총량이_보존되고_넘쳐_사라지지_않는다()
        {
            // 흙 층(경도 0.5) + 드릴: 한 틱에 16 x 0.05 / 0.5 = 1.6m³ — 광석이면 한 틱에 아이템이 1.6개분이다.
            var stage = new MiningRig.Stage(b, BlockType.Dirt, -2f, halfHeight: 1.5f, hostHalfHeight: 1.9f);
            MiningRig.FillMaterial(world, stage.WallPoint(-1.5f, -2.5f), new Vector3(stage.WallX + 4f, stage.Yc + 1.5f, stage.Zc + 2.5f), BlockType.IronOre);
            MiningRig.Equip(b, PickaxeTier.Drill);
            inv.Add(ItemType.IronOre, inv.Capacity - 2);
            Assert.AreEqual(2, inv.RoomFor(ItemType.IronOre), "무대 전제: 자리 2개");
            int totalBefore = inv.TotalCount();

            double ore0 = MiningRig.MaterialMass(world, BlockType.IronOre);
            var ledger = new MiningRig.Ledger(miner);
            string reason = MiningRig.DigLine(b, ledger, stage.EyeAt(3f), Vector3.right, null, 40);

            double oreRemoved = ore0 - MiningRig.MaterialMass(world, BlockType.IronOre);
            int gained = inv.TotalCount() - totalBefore;
            float remainder = miner.OreRemainder(BlockType.IronOre);
            Debug.Log($"[검증] 철 자리 2개 + 드릴(흙 층): {ledger.Ticks}틱({reason}), 가장 큰 틱 {ledger.MaxTickRemoved:0.000}m³\n" +
                      $"        광석 질량 감소 {oreRemoved:0.0000}m³ / 인벤 +{gained}개 (총 {inv.TotalCount()}/{inv.Capacity}) + 잔여 {remainder:0.0000} = {gained + remainder:0.0000}");

            Assert.Greater(ledger.MaxTickRemoved, 1.2, "무대 전제: 한 틱에 1m³ 를 넘게 깎는 상황이어야 한다");
            Assert.AreEqual(2, gained, "자리 2개가 정확히 차야 한다");
            Assert.AreEqual(inv.Capacity, inv.TotalCount(), "인벤 총량이 용량과 다르다");
            Assert.AreEqual(oreRemoved, gained + remainder, 2e-3, "깎인 광석 부피가 인벤 + 잔여와 다르다 — 넘쳐서 사라졌다");
            Assert.Less(remainder, 1f, "받을 수 없는 몫까지 깎았다 (부피 상한이 안 걸렸다)");
            Assert.AreEqual($"못 깎음({MiningBlocker.InventoryFull})", reason, "자리가 다 차면 광석 조준은 인벤 가득으로 멎어야 한다");
            yield return null;
        }

        // ── f. 경제 불변식 ──

        public sealed class EconomyCase
        {
            public PickaxeTier Tier;
            public float Seconds;
            public override string ToString() => $"{Tier} {Seconds}초";
        }

        static readonly EconomyCase[] EconomyCases =
        {
            new EconomyCase { Tier = PickaxeTier.Wood, Seconds = 50f },
            new EconomyCase { Tier = PickaxeTier.Iron, Seconds = 25f },
            new EconomyCase { Tier = PickaxeTier.Steel, Seconds = 12.5f },
            new EconomyCase { Tier = PickaxeTier.Drill, Seconds = 8f },
        };

        [UnityTest]
        public IEnumerator 균질한_호스트에서_N초_파면_광석_개수는_비율_x_배율_나누기_경도_x_N이다([ValueSource(nameof(EconomyCases))] EconomyCase c)
        {
            PickaxeTier tier = c.Tier;
            float seconds = c.Seconds;
            // 호스트 단단한 돌(경도 2.5, 깊이 12~24 의 지층과 같다) 에 광석 표본을 가는 격자로 섞어 부피 비율 f = 1/4 를 만든다.
            // 질량 기준 깎기라 구덩이 모양(곡률)과 상관없이 (광석 부피) = f x 배율/경도 x 시간 이어야 한다 — 긴 터널로 본다.
            const float f = 0.25f;
            var stage = new MiningRig.Stage(b, BlockType.HardStone, HardYc);
            MiningRig.FillMaterialWhere(world, stage.TunnelMin(), stage.TunnelMax, BlockType.IronOre, (i, j, k) => ((i + 2 * j + 3 * k) & 3) == 0);

            MiningRig.Equip(b, tier);
            double ore0 = MiningRig.MaterialMass(world, BlockType.IronOre);
            int ticks = Mathf.RoundToInt(seconds / MiningRig.TickDt);
            var ledger = new MiningRig.Ledger(miner);
            var pilot = new MiningRig.Pilot(b, stage.EyeAt(4f), Vector3.right);
            int noTick = 0;
            for (int t = 0; t < ticks; t++)
            {
                pilot.Follow();
                if (!ledger.Step()) noTick++;
            }

            double carved = ore0 - MiningRig.MaterialMass(world, BlockType.IronOre);
            int items = inv.TotalCount(ItemType.IronOre);
            float remainder = miner.OreRemainder(BlockType.IronOre);
            float hardness = BlockDatabase.Hardness(BlockType.HardStone);
            double volumeExpected = miner.CarveSpeed / hardness * seconds;
            double oreExpected = f * volumeExpected / TerrainGenerator.OreVolumePerItem;
            Debug.Log($"[검증] {tier}(배율 {miner.CarveSpeed}x, 반지름 {miner.CarveRadius}m) {seconds}초({ticks}틱) 터널 — 호스트 경도 {hardness}, 광석 비율 f={f}\n" +
                      $"        총 깎인 부피 {ledger.Removed:0.00}m³ (기대 {volumeExpected:0.00} = 배율/경도 x 시간), 광석 부피 {carved:0.00}m³ (기대 {oreExpected:0.00} = f x 총량 / {TerrainGenerator.OreVolumePerItem}), " +
                      $"광석 비중 {carved / ledger.Removed:0.000}\n" +
                      $"        인벤 철 {items}개 + 잔여 {remainder:0.000} = {items + remainder:0.000} (오차 {(items + remainder) / oreExpected * 100 - 100:+0.0;-0.0}%), 터널 끝 x={pilot.Eye.x + 1.5f:0.0}, 틱 안 돈 횟수 {noTick}");

            Assert.AreEqual(0, noTick, "깎는 중에 조준이 끊겼다");
            Assert.AreEqual(volumeExpected, ledger.Removed, volumeExpected * 0.03, "깎인 총 부피가 배율/경도 x 시간과 다르다 — 작업이 버려졌다");
            Assert.AreEqual(carved, ledger.ByMaterial[(int)BlockType.IronOre], 2e-3, "장부와 밀도 장이 다르다");
            Assert.AreEqual(carved, items + remainder, 2e-3, "인벤이 깎인 광석 부피와 다르다");
            Assert.AreEqual(oreExpected, items + remainder, oreExpected * 0.10, "광석 개수가 f x 배율/경도 x 시간 의 ±10% 밖이다");
            Assert.Less(Mathf.Abs(items - (float)oreExpected), 1f + (float)oreExpected * 0.10f, "정수 개수가 기대에서 멀다");
            yield return null;
        }

        // ── g. 드릴 vs 곡괭이 ──

        [Test]
        public void 곡괭이_반지름은_0_8_드릴은_1_6이고_세로_두_칸_규칙은_없다()
        {
            foreach (var tier in new[] { PickaxeTier.Wood, PickaxeTier.Iron, PickaxeTier.Steel })
            {
                miner.pickaxe = tier;
                Assert.AreEqual(0.8f, miner.CarveRadius, 1e-6f, $"{tier} 반지름");
            }
            miner.pickaxe = PickaxeTier.Drill;
            Assert.AreEqual(1.6f, miner.CarveRadius, 1e-6f, "드릴 반지름");
            Assert.AreEqual(16f, miner.CarveSpeed, 1e-6f, "드릴 속도 = 배율 8 x 보너스 2");
            Assert.IsNull(typeof(PlayerMiner).GetProperty("HasSecondaryTarget"), "드릴 세로 두 칸 규칙(HasSecondaryTarget)이 남아 있다");
            Assert.IsNull(typeof(PlayerMiner).GetProperty("SecondaryBlock"), "드릴 세로 두 칸 규칙(SecondaryBlock)이 남아 있다");
        }

        public sealed class RadiusCase
        {
            public PickaxeTier Tier;
            public float Radius;
            public override string ToString() => $"{Tier} 반지름 {Radius}";
        }

        static readonly RadiusCase[] RadiusCases =
        {
            new RadiusCase { Tier = PickaxeTier.Wood, Radius = 0.8f },
            new RadiusCase { Tier = PickaxeTier.Drill, Radius = 1.6f },
        };

        [UnityTest]
        public IEnumerator 판_터널의_반지름은_도구의_고리_이내이고_구_지지_반지름_밖은_안_건드린다([ValueSource(nameof(RadiusCases))] RadiusCase c)
        {
            PickaxeTier tier = c.Tier;
            float radius = c.Radius;
            var stage = new MiningRig.Stage(b, BlockType.HardStone, HardYc);
            MiningRig.Equip(b, tier);
            var before = Snapshot();
            var ledger = new MiningRig.Ledger(miner);
            string reason = MiningRig.DigLine(b, ledger, stage.EyeAt(4f), Vector3.right, m => m.TargetPoint.x > stage.WallX + 4.2f, 800);

            // x = 벽 + 2 단면에서 사방으로 잰다
            float x = stage.WallX + 2f;
            var sb = new StringBuilder();
            float sum = 0f, min = float.MaxValue, max = 0f;
            foreach (var dir in new[] { Vector3.up, Vector3.down, Vector3.forward, Vector3.back })
            {
                Assert.IsTrue(VoxelRaycast.Raycast(world, new Vector3(x, stage.Yc, stage.Zc), dir, radius + 1.5f, out var hit), $"{dir} 방향 벽이 없다");
                sb.Append($"{dir}={hit.Distance:0.00} ");
                sum += hit.Distance;
                min = Mathf.Min(min, hit.Distance);
                max = Mathf.Max(max, hit.Distance);
            }
            float mean = sum / 4f;
            float eyeHeight = b.PlayerController.EyeHeight;

            // 터널 축에서 r + 0.5(지지 반지름) 보다 먼 표본은 하나도 안 바뀐다 — 위아래로 한 칸 더 파는 규칙 같은 것이 없다
            int changed = CountChanged(before, p => Mathf.Sqrt((p.y - stage.Yc) * (p.y - stage.Yc) + (p.z - stage.Zc) * (p.z - stage.Zc)) <= radius + TerrainCarver.EdgeWidth + 1e-3f, out int outside);
            Debug.Log($"[검증] {tier} 터널({reason}, {ledger.Ticks}틱) 단면 반지름(x={x}): {sb}평균 {mean:0.00}m = 고리 반지름 {radius}m 의 {mean / radius * 100:0}%, 바뀐 표본 {changed}개, 축에서 r+0.5 밖 {outside}개\n" +
                      $"        (조준점이 깎이는 면을 따라 앞으로 가는 연속 굴착이라 구덩이 한 군데를 끝까지 파는 EditMode 측정(고리와 같음)보다 얇다 — 중심이 구가 다 파이기 전에 앞으로 옮겨 간다)\n" +
                      $"        눈높이 {eyeHeight:0.00}m 에서 수평으로 겨눠 판 굴의 바닥 = 발보다 {eyeHeight - min:0.00}m 위 (고리 반지름 기준이면 {eyeHeight - radius:0.00}m; 걸어 오를 수 있는 단차 stepOffset 은 최대 0.3m)");
            Assert.AreEqual(0, outside, "구 지지 반지름(r+0.5) 밖(터널 위·아래·옆)의 표본이 바뀌었다");
            Assert.LessOrEqual(max, radius + 0.1f, $"{tier} 터널이 고리 반지름보다 넓다");
            Assert.GreaterOrEqual(min, radius * 0.6f, $"{tier} 터널이 고리 반지름의 60% 보다 얇다 — 범위 표시가 실제 굴과 너무 다르다");
            Assert.Less(max - min, 0.12f, $"{tier} 터널 단면이 방향마다 다르다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 드릴은_조준점_위아래를_대칭으로_깎는다()
        {
            var stage = new MiningRig.Stage(b, BlockType.HardStone, HardYc);
            MiningRig.Equip(b, PickaxeTier.Drill);
            var before = Snapshot();
            var pilot = new MiningRig.Pilot(b, stage.EyeAt(4f), Vector3.right);
            var ledger = new MiningRig.Ledger(miner);
            for (int t = 0; t < 8; t++) { pilot.Follow(); ledger.Step(); }

            double above = 0, below = 0;
            var now = world.Field.Density;
            for (int n = 0; n < now.Length; n++)
            {
                if (now[n] == before[n]) continue;
                double d = (before[n] - now[n]) * (double)DensityScale.Inverse;
                if (SamplePos(n).y > stage.Yc) above += d; else below += d;
            }
            Debug.Log($"[검증] 드릴 8틱 — 조준 높이(y={stage.Yc}) 위로 깎인 질량 {above * WorldSettings.SampleVolume:0.0000}m³ / 아래로 {below * WorldSettings.SampleVolume:0.0000}m³ (비 {above / below:0.000})");
            Assert.Greater(above, 0);
            Assert.AreEqual(1.0, above / below, 0.03, "위아래가 대칭이 아니다 — 세로 한쪽으로 더 파는 규칙이 있다");
            yield return null;
        }

        // ── h. 지상은 깎이지 않는다 ──

        [UnityTest]
        public IEnumerator 지상_평지와_상점과_웅덩이를_겨눠도_조준이_없고_깎이지_않는다()
        {
            miner.pickaxe = PickaxeTier.Drill;
            var before = Snapshot();
            var sb = new StringBuilder("[검증] 지상은 깎이지 않는다 (드릴, 좌클릭 쥠)\n");

            void Probe(string label, Vector3 eye, Vector3 target)
            {
                MiningRig.LookFrom(b, eye, target);
                miner.Tick(true, MiningRig.TickDt);
                sb.AppendLine($"        {label}: 조준 있음={miner.HasTarget}, 깎기 틱 {miner.CarveTickCount}");
                Assert.IsFalse(miner.HasTarget, $"{label}: 지상인데 조준이 잡혔다");
            }

            Probe("지상 평지(비스듬히)", new Vector3(-5f, 1.6f, 40f), new Vector3(-8f, 0f, 40f));
            Probe("지상 평지(발밑)", new Vector3(-20f, 1.6f, 40f), new Vector3(-20f, 0f, 40f));
            Probe("계곡 웅덩이 가장자리", new Vector3(-24f, 1.6f, 31f), new Vector3(-28f, 0f, 31f));
            Probe("상점 건물 벽", b.Surface.ShopDoor + new Vector3(2f, 1.6f, 0f), b.Surface.ShopDoor + new Vector3(0f, 1.6f, 0f));

            // 맵 가장자리 밖에서 지표(x<0)를 향해: 맵 위로 걸치는 광선이라도 맵 부피 안의 지표만 조준된다
            MiningRig.LookFrom(b, new Vector3(-2f, 1.6f, 40f), new Vector3(2f, 0f, 40f));
            miner.Tick(false, 0f);
            sb.AppendLine($"        지상에서 광산 위 지표(x=2) 방향: 조준 있음={miner.HasTarget}, 조준점 {miner.TargetPoint} (맵 부피 안의 지표는 깎을 수 있다)");
            Debug.Log(sb.ToString());

            Assert.AreEqual(0, CountChanged(before, p => true, out _), "지상을 겨눴는데 지형이 바뀌었다");
            Assert.AreEqual(0, miner.CarveTickCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 입구_경사로_박스를_겨눠도_조준이_없고_깎이지_않는다()
        {
            // 경사로는 지상 구조물(박스)이다 — 복셀(밀도) 지형이 아니라서 깎이면 안 된다. 다만 트렌치 바닥(밀도 지형)이 경사로 윗면 90cm 아래(TerrainGenerator.RampClearance)에 깔려 있어서
            // 밀도만 보는 조준이 그 바닥을 맞힐 수 있다 — 그 자리를 실측한다.
            miner.pickaxe = PickaxeTier.Drill;
            var ramp = b.Surface.EntranceRamp;
            Assert.IsNotNull(ramp, "입구 경사로 콜라이더가 없다");
            Assert.IsTrue(ramp.Raycast(new Ray(new Vector3(6f, 5f, 31.5f), Vector3.down), out RaycastHit onRamp, 20f), "경사로 윗면 한 점을 못 찾았다");

            var before = Snapshot();
            Vector3 eye = onRamp.point + new Vector3(-1.4f, 1.4f, 0f);
            MiningRig.LookFrom(b, eye, onRamp.point);
            miner.Tick(true, MiningRig.TickDt);
            bool has = miner.HasTarget;
            Debug.Log($"[검증] 입구 경사로 윗면 {onRamp.point} 를 겨눔(눈 {eye}): 조준 있음={has}, 조준점 {miner.TargetPoint}, 재질 {miner.TargetType}, 깎기 틱 {miner.CarveTickCount}");

            Assert.IsFalse(has, $"경사로 박스를 겨눴는데 그 밑의 밀도 지형(조준점 {miner.TargetPoint})이 조준된다");
            Assert.AreEqual(0, miner.CarveTickCount);
            Assert.AreEqual(0, CountChanged(before, p => true, out _), "경사로를 겨눴는데 지형이 바뀌었다");

            // 대조군: 같은 트렌치의 옆벽(z=33)은 박스가 아니라 밀도 지형이다 — 경사로 규칙이 트렌치 전체를 막으면 안 된다
            MiningRig.LookFrom(b, new Vector3(6f, -0.6f, 31.5f), new Vector3(6f, -1.4f, 33f));
            miner.Tick(false, 0f);
            Debug.Log($"[검증] 대조군: 경사로 위에서 트렌치 옆벽(z=33)을 겨눔 — 조준 있음={miner.HasTarget}, 조준점 {miner.TargetPoint}, 재질 {miner.TargetType}");
            Assert.IsTrue(miner.HasTarget, "경사로 위에서 옆벽을 겨눴는데 조준이 없다 — 경사로 규칙이 너무 넓다");
            Assert.AreEqual(33f, miner.TargetPoint.z, 0.1f);
            yield return null;
        }

        // ── e. 굴착 보호 (B-2) ──

        /// <summary>테스트용 가짜 보호 쪽 — MachineYard 가 실제 구현체를 붙이는 건 다음 슬라이스다.</summary>
        sealed class ProtectionFake : IProtectionSource
        {
            public readonly System.Collections.Generic.HashSet<Vector3Int> Cells = new System.Collections.Generic.HashSet<Vector3Int>();
            public bool IsCellProtected(Vector3Int cell) => Cells.Contains(cell);
        }

        /// <summary>벽(x=30) 위 조준: 눈을 (27,-6.9,46.1) 에 두면 조준점이 (30,-6.9,46.1) 이고 가장 가까운 고체 표본이 칸 (30,-7,46) 에 있다 (칸 경계·동률을 피한 값).</summary>
        static readonly Vector3Int AimCell = new Vector3Int(30, -7, 46);

        static Vector3 ProtectedEye(MiningRig.Stage stage) => stage.EyeAt(3f, 0.1f, 0.1f);

        [UnityTest]
        public IEnumerator 보호_칸을_조준하면_아무것도_안_깎고_사유가_나오고_곡괭이_유무와_상관없다()
        {
            var stage = new MiningRig.Stage(b, BlockType.WeakStone, WeakYc);
            var protection = new ProtectionFake();
            protection.Cells.Add(AimCell);
            miner.Protection = protection;
            int started = 0;
            miner.MiningStarted += () => started++;

            stage.Aim(ProtectedEye(stage));
            Assert.IsTrue(miner.HasTarget);
            Assert.IsTrue(TerrainCarver.TryNearestSolidSample(world.Field, miner.TargetPoint - miner.TargetNormalF * (WorldSettings.SampleSize * 0.3f), out int si, out int sj, out int sk));
            Assert.AreEqual(AimCell, TerrainCarver.CellOfSample(si, sj, sk), "무대 전제: 조준점 안쪽 표본이 보호 칸에 있다");

            var before = Snapshot();
            var ledger = new MiningRig.Ledger(miner);
            for (int t = 0; t < 40; t++) Assert.IsFalse(ledger.Step(), "보호 칸인데 깎기 틱이 돌았다");

            string shown = MiningBlockerText.Of(miner.Blocker, miner.TargetType);
            int changed = CountChanged(before, p => true, out _);
            Debug.Log($"[검증] 보호 칸 조준: 조준 표본 칸 {AimCell}, 보호={miner.TargetProtected}, 사유 {miner.Blocker}, 문구 \"{shown}\", 깎임 가능 {miner.TargetBreakable}, 틱 {miner.CarveTickCount}, 바뀐 표본 {changed}개, MiningStarted {started}회");
            Assert.IsTrue(miner.TargetProtected);
            Assert.IsFalse(miner.TargetBreakable);
            Assert.AreEqual(MiningBlocker.Protected, miner.Blocker);
            Assert.AreEqual("설치물이 있어 깎을 수 없다 — 철거 모드로 먼저 걷는다", shown);
            Assert.AreEqual(MiningBlockerText.ProtectedReason, shown);
            Assert.AreEqual(0, miner.CarveTickCount);
            Assert.AreEqual(0, changed, "보호 칸을 눌렀는데 밀도가 바뀌었다");
            Assert.AreEqual(0, started, "깎지 못하는 클릭에서 MiningStarted 가 났다");
            Assert.AreEqual(0f, miner.Progress01);

            // 도구와 상관없다: 맨손이어도 드릴이어도 사유는 "보호" 다 (곡괭이를 사 와도 소용없는 자리이므로 곡괭이 필요 를 띄우면 거짓이다)
            miner.Unequip();
            stage.Aim(ProtectedEye(stage));
            Assert.AreEqual(MiningBlocker.Protected, miner.Blocker, "맨손이어도 보호 사유가 먼저다");
            miner.pickaxe = PickaxeTier.Drill;
            stage.Aim(ProtectedEye(stage));
            Assert.AreEqual(MiningBlocker.Protected, miner.Blocker);
            for (int t = 0; t < 20; t++) Assert.IsFalse(ledger.Step());
            Assert.AreEqual(0, CountChanged(before, p => true, out _), "드릴로도 보호 칸이 깎였다");

            // 사유 우선순위(설계가 안 정한 판단): 보호가 재질 관문(티어 부족·인벤 가득)보다 앞이다 — 어떤 도구·인벤이어도 소용없는 자리이기 때문이다.
            MiningRig.FillMaterial(world, stage.TunnelMin(), stage.TunnelMax, BlockType.BedrockA);
            miner.pickaxe = PickaxeTier.Wood;
            stage.Aim(ProtectedEye(stage));
            Assert.AreEqual(BlockType.BedrockA, miner.TargetType, "무대 전제: 조준 재질이 나무 곡괭이로 못 깎는 암반");
            Assert.AreEqual(MiningBlocker.Protected, miner.Blocker, "티어 부족(암반 A)보다 보호가 먼저다");
            MiningRig.FillMaterial(world, stage.TunnelMin(), stage.TunnelMax, BlockType.CopperOre);
            inv.Add(ItemType.CopperOre, inv.Capacity);
            stage.Aim(ProtectedEye(stage));
            Assert.AreEqual(BlockType.CopperOre, miner.TargetType);
            Assert.AreEqual(MiningBlocker.Protected, miner.Blocker, "인벤 가득(구리)보다 보호가 먼저다");
            MiningRig.FillMaterial(world, stage.TunnelMin(), stage.TunnelMax, BlockType.WeakStone);
            inv.Clear();

            // 보호를 풀면(철거한 뒤) 같은 조준이 깎인다
            miner.pickaxe = PickaxeTier.Wood;
            miner.Protection = null;
            stage.Aim(ProtectedEye(stage));
            Assert.IsFalse(miner.TargetProtected);
            Assert.IsTrue(miner.TargetBreakable);
            Assert.AreEqual(MiningBlocker.None, miner.Blocker);
            Assert.IsTrue(ledger.Step(), "보호를 풀었는데 안 깎인다");
            Assert.Greater(CountChanged(before, p => true, out _), 0);
            Assert.AreEqual(1, started);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 조준점이_보호_밖이고_구만_보호_칸에_걸치면_보호_표본은_그대로_나머지만_깎인다()
        {
            var stage = new MiningRig.Stage(b, BlockType.WeakStone, WeakYc);
            var protection = new ProtectionFake();
            for (int x = 30; x <= 33; x++)
            for (int z = 44; z <= 48; z++)
                protection.Cells.Add(new Vector3Int(x, -6, z));   // 조준 칸 (30,-7,46) 바로 위 한 층 전체
            miner.Protection = protection;
            MiningRig.Equip(b, PickaxeTier.Wood);

            stage.Aim(ProtectedEye(stage));
            Assert.IsFalse(miner.TargetProtected, "조준점은 보호 밖이다");
            Assert.IsTrue(miner.TargetBreakable);
            Assert.AreEqual(MiningBlocker.None, miner.Blocker);

            int started = 0;
            miner.MiningStarted += () => started++;
            var before = Snapshot();
            double mass0 = MiningRig.TotalMass(world);
            var ledger = new MiningRig.Ledger(miner);
            int maxProtected = 0, ticks = 0;
            for (int t = 0; t < 80; t++)
            {
                if (!ledger.Step()) break;
                ticks++;
                maxProtected = Mathf.Max(maxProtected, miner.LastCarve.ProtectedSamples);
            }

            int protectedChanged = 0, unprotectedChanged = 0;
            var now = world.Field.Density;
            for (int n = 0; n < now.Length; n++)
            {
                if (now[n] == before[n]) continue;
                Vector3 p = SamplePos(n);
                var cell = TerrainCarver.CellOfSample(Mathf.FloorToInt(p.x / WorldSettings.SampleSize), Mathf.FloorToInt((p.y - WorldSettings.MinY) / WorldSettings.SampleSize), Mathf.FloorToInt(p.z / WorldSettings.SampleSize));
                if (protection.Cells.Contains(cell)) protectedChanged++; else unprotectedChanged++;
            }
            double removed = mass0 - MiningRig.TotalMass(world);
            Debug.Log($"[검증] 보호 칸에 걸친 곡괭이 구: {ticks}틱, 보호 칸 표본 바뀜 {protectedChanged}개 / 보호 밖 표본 바뀜 {unprotectedChanged}개, 한 틱 최대 ProtectedSamples {maxProtected}, " +
                      $"밀도 장 질량 감소 {removed:0.0000}m³ / 장부 {ledger.Removed:0.0000}m³, MiningStarted {started}회");
            Assert.Greater(ticks, 5, "조준점이 보호 밖인데 깎이지 않았다");
            Assert.AreEqual(0, protectedChanged, "구가 걸친 보호 칸의 표본이 깎였다");
            Assert.Greater(unprotectedChanged, 30, "보호 밖 표본이 깎여야 한다");
            Assert.Greater(maxProtected, 0, "구가 보호 칸에 걸쳤는데 보호로 남긴 표본이 없다고 한다");
            Assert.AreEqual(removed, ledger.Removed, 2e-3, "장부가 보호분을 빼지 않았다");
            Assert.AreEqual(1, started);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 평탄화는_미너와_같은_광석_누적기를_써서_굴착이_남긴_소수_몫을_이어받는다()
        {
            var stage = new MiningRig.Stage(b, BlockType.WeakStone, WeakYc);
            MiningRig.Equip(b, PickaxeTier.Wood);

            // 굴착이 구리 0.375m³ 를 캐고 아이템 1개에 못 미친 상태 (같은 OreCollector 에 직접 넣는다)
            var volume = new float[256];
            volume[(int)BlockType.CopperOre] = 0.375f;
            miner.Ore.Collect(inv, volume);
            Assert.AreEqual(0.375f, miner.OreRemainder(BlockType.CopperOre), 1e-5f);
            Assert.AreEqual(0, inv.TotalCount(ItemType.CopperOre));

            // 벽 뒤 약한 돌 속 칸의 구리 5표본 (0.625m³) 을 평탄화로 깎는다 → 누적 1.0m³ = 아이템 1개
            var cell = new Vector3Int(34, -8, 46);
            PlacementGround.Base(cell, out int i0, out int j0, out int k0);
            for (int dz = 0; dz < WorldSettings.SamplesPerMeter; dz++)
            for (int dx = 0; dx < WorldSettings.SamplesPerMeter; dx++)
                world.Field.Material[DensityField.Index(i0 + dx, j0, k0 + dz)] = (byte)BlockType.CopperOre;
            world.Field.Material[DensityField.Index(i0, j0 + 1, k0)] = (byte)BlockType.CopperOre;

            var plan = TerrainFlattener.TryFlatten(world, cell, FlattenContext.Of(miner));
            Debug.Log($"[검증] 평탄화 + 굴착 공용 광석 누적기: 평탄화 {(plan.Applied ? "적용" : plan.Reason)}, 구리 깎임 {plan.RemovedByMaterial[(int)BlockType.CopperOre]:0.000}m³, 인벤 구리 {inv.TotalCount(ItemType.CopperOre)}개, 잔여 {miner.OreRemainder(BlockType.CopperOre):0.0000}");
            Assert.IsTrue(plan.Applied, plan.Reason);
            Assert.AreEqual(0.625f, plan.RemovedByMaterial[(int)BlockType.CopperOre], 1e-4f);
            Assert.AreEqual(1, inv.TotalCount(ItemType.CopperOre), "굴착이 남긴 0.375 + 평탄화 0.625 = 1.0 → 아이템 1개");
            Assert.AreEqual(0f, miner.OreRemainder(BlockType.CopperOre), 1e-4f);
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(world.Field, cell));
            yield return null;
        }
    }
}
