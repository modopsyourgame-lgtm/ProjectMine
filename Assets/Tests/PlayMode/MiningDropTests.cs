using System.Collections;
using System.Collections.Generic;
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
    /// 광석을 깎으면 인벤에 들어가고, 인벤이 차면 그 광석이 안 깎이는지 검증 (B-1: 광석 1개 = 깎인 광석 재질 부피 1m³).
    /// 배치모드엔 마우스가 없으므로 PlayerMiner.Tick 을 직접 부른다.
    ///
    /// 옛 테스트는 "블록 하나가 파였나" 로 개수를 셌다. 구 깎기에서는 1m 칸의 평균 밀도가 깔끔하게 뒤집히지 않아 그 질문이 의미가 없다 —
    /// 정답지는 밀도 장에서 직접 읽은 광석 재질 질량의 감소량이다(정수 합이라 정확하다).
    /// </summary>
    public class MiningDropTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        VoxelWorld world;
        PlayerMiner miner;
        CarveIndicator highlight;
        Inventory inventory;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            MiningRig.QuietBootstrap(bootstrap);
            world = bootstrap.World;
            miner = bootstrap.Miner;
            highlight = bootstrap.Highlight;
            inventory = bootstrap.Inventory;
            miner.pickaxe = PickaxeTier.Steel;   // 테스트를 빨리 끝내려고
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        /// <summary>호스트 위에 방을 만들고 벽 뒤 전부를 ore 재질로 칠한다 (밀도는 꽉 찬 채). 광석 경도는 그 깊이 지층의 경도다.</summary>
        MiningRig.Stage OreWall(BlockType host, float yc, BlockType ore)
        {
            var stage = new MiningRig.Stage(bootstrap, host, yc);
            MiningRig.FillMaterial(world, stage.TunnelMin(), stage.TunnelMax, ore);
            return stage;
        }

        // ── 1. 즉시 적재 ──

        // [UnityTest] 는 [TestCase] 와 같이 못 쓴다("Method has non-void return value") — 사례 표는 [ValueSource] 로 준다.
        public sealed class OreDepthCase
        {
            public BlockType Host;
            public float Yc;
            public BlockType Ore;
            public ItemType Item;
            public int Depth;
            public override string ToString() => $"{Ore} 깊이 {Depth}";
        }

        static readonly OreDepthCase[] OreDepthCases =
        {
            new OreDepthCase { Host = BlockType.WeakStone, Yc = -7f, Ore = BlockType.CopperOre, Item = ItemType.CopperOre, Depth = 6 },
            new OreDepthCase { Host = BlockType.HardStone, Yc = -19f, Ore = BlockType.IronOre, Item = ItemType.IronOre, Depth = 18 },
            new OreDepthCase { Host = BlockType.DeepStone, Yc = -32f, Ore = BlockType.GoldOre, Item = ItemType.GoldOre, Depth = 31 },
        };

        [UnityTest]
        public IEnumerator 광석을_깎으면_부피_1m3_마다_인벤에_즉시_1개씩_들어간다([ValueSource(nameof(OreDepthCases))] OreDepthCase c)
        {
            BlockType host = c.Host;
            float yc = c.Yc;
            BlockType ore = c.Ore;
            ItemType item = c.Item;
            int depth = c.Depth;
            var stage = OreWall(host, yc, ore);
            stage.Aim(stage.EyeAt(3f));
            Assert.AreEqual(item, miner.TargetDrop, $"{ore} 의 드랍 종류가 다르다");
            Assert.AreEqual(OreDistribution.DropPerOreBlock, 1);

            double mass0 = MiningRig.MaterialMass(world, ore);
            var ledger = new MiningRig.Ledger(miner);
            var pilot = new MiningRig.Pilot(bootstrap, stage.EyeAt(3f), Vector3.right);
            int firstItemTick = -1;
            var sb = new StringBuilder();
            for (int t = 0; t < 600 && inventory.TotalCount(item) < 3; t++)
            {
                pilot.Follow();
                ledger.Step();

                // 장부(깎인 광석 부피)와 인벤 개수가 매 틱 같이 간다 — 개수는 부피의 내림이고 나머지는 잔여다
                double volume = ledger.ByMaterial[(int)ore];
                int items = inventory.TotalCount(item);
                Assert.AreEqual(volume, items + miner.OreRemainder(ore), 2e-3, $"{t + 1}번째 틱: 인벤+잔여가 깎인 부피와 다르다");
                Assert.IsTrue(items == Mathf.FloorToInt((float)volume + 1e-3f) || items == Mathf.FloorToInt((float)volume - 1e-3f),
                              $"{t + 1}번째 틱: 부피 {volume:0.0000}m³ 인데 아이템 {items}개");
                if (firstItemTick < 0 && items >= 1)
                {
                    firstItemTick = t + 1;
                    sb.Append($"첫 아이템이 {firstItemTick}번째 틱(깎인 광석 {volume:0.000}m³)에 즉시 들어옴. ");
                }
            }

            double carved = mass0 - MiningRig.MaterialMass(world, ore);
            Debug.Log($"[검증] {ore} 깊이 {depth} (호스트 {host}, 경도 {BlockDatabase.Hardness(ore, depth)}): {ledger.Ticks}틱, {sb}" +
                      $"광석 질량 감소 {carved:0.0000}m³ → 인벤 {ItemDatabase.DisplayName(item)} {inventory.TotalCount(item)}개 + 잔여 {miner.OreRemainder(ore):0.000}");
            Assert.GreaterOrEqual(inventory.TotalCount(item), 3, "3m³ 를 깎았는데 아이템이 3개가 안 된다");
            Assert.Greater(firstItemTick, 1, "한 틱(0.02m³ 쯤)에 1개가 나올 수는 없다");
            Assert.AreEqual(carved, ledger.ByMaterial[(int)ore], 2e-3);
            yield return null;
        }

        // ── 2. N m³ → N개 ──

        public sealed class OreCase
        {
            public BlockType Ore;
            public ItemType Item;
            public override string ToString() => Ore.ToString();
        }

        static readonly OreCase[] OreCases =
        {
            new OreCase { Ore = BlockType.CopperOre, Item = ItemType.CopperOre },
            new OreCase { Ore = BlockType.IronOre, Item = ItemType.IronOre },
            new OreCase { Ore = BlockType.GoldOre, Item = ItemType.GoldOre },
        };

        [UnityTest]
        public IEnumerator 광석_100m3를_깎으면_아이템이_정확히_100개다([ValueSource(nameof(OreCases))] OreCase c)
        {
            BlockType ore = c.Ore;
            ItemType item = c.Item;
            // SPEC 3장: 광석 1개 = 광석 재질 1m³ (구리/철/금 전부 같다). 100m³ 짜리 광석 덩어리를 드릴로 뚫고 지나간다 —
            // 옛 테스트가 블록 100개를 하나씩 세다가 63개로 틀어진 자리다.
            var stage = OreWall(BlockType.WeakStone, -7f, ore);
            MiningRig.Equip(bootstrap, PickaxeTier.Drill);
            double mass0 = MiningRig.MaterialMass(world, ore);
            var ledger = new MiningRig.Ledger(miner);
            var pilot = new MiningRig.Pilot(bootstrap, stage.EyeAt(3f), Vector3.right);
            int guard = 0;
            while (ledger.ByMaterial[(int)ore] < 100.0 && guard++ < 2000)
            {
                pilot.Follow();
                ledger.Step();
            }

            double carved = mass0 - MiningRig.MaterialMass(world, ore);
            int items = inventory.TotalCount(item);
            float remainder = miner.OreRemainder(ore);
            Debug.Log($"[검증] {ore} 100m³ 굴착(드릴, {ledger.Ticks}틱, 터널 끝 x={pilot.Eye.x + 1.5f:0.0}): 밀도 장 광석 질량 감소 {carved:0.000}m³ → {ItemDatabase.DisplayName(item)} {items}개 + 잔여 {remainder:0.000}");

            Assert.GreaterOrEqual(carved, 100.0);
            Assert.AreEqual(100, items, $"{ore}: 광석 100m³ 를 깎았는데 아이템이 {items}개다");
            Assert.AreEqual(carved, items + remainder, 2e-3);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 두_종류_광석이_섞여_있으면_종류별로_따로_센다()
        {
            // 구리·철이 표본 단위로 번갈아 박힌 벽. 한 구 안에서 두 종류가 같이 깎인다 — 잔여(1개 미만 부피)는 종류마다 따로 쌓여야 한다.
            var stage = new MiningRig.Stage(bootstrap, BlockType.WeakStone, -7f);
            MiningRig.FillMaterialWhere(world, stage.TunnelMin(), stage.TunnelMax, BlockType.CopperOre, (i, j, k) => ((i + j + k) & 1) == 0);
            MiningRig.FillMaterialWhere(world, stage.TunnelMin(), stage.TunnelMax, BlockType.IronOre, (i, j, k) => ((i + j + k) & 1) == 1);
            MiningRig.Equip(bootstrap, PickaxeTier.Drill);

            double cu0 = MiningRig.MaterialMass(world, BlockType.CopperOre), fe0 = MiningRig.MaterialMass(world, BlockType.IronOre);
            var ledger = new MiningRig.Ledger(miner);
            string reason = MiningRig.DigLine(bootstrap, ledger, stage.EyeAt(3f), Vector3.right, null, 60);
            double cu = cu0 - MiningRig.MaterialMass(world, BlockType.CopperOre), fe = fe0 - MiningRig.MaterialMass(world, BlockType.IronOre);

            int cuItems = inventory.TotalCount(ItemType.CopperOre), feItems = inventory.TotalCount(ItemType.IronOre);
            float cuRem = miner.OreRemainder(BlockType.CopperOre), feRem = miner.OreRemainder(BlockType.IronOre);
            Debug.Log($"[검증] 구리·철이 반반 섞인 벽 {ledger.Ticks}틱({reason}): 구리 {cu:0.000}m³ → {cuItems}개 + {cuRem:0.000} / 철 {fe:0.000}m³ → {feItems}개 + {feRem:0.000}");
            Assert.AreEqual(cu, cuItems + cuRem, 2e-3, "구리 개수+잔여가 깎인 구리 부피와 다르다");
            Assert.AreEqual(fe, feItems + feRem, 2e-3, "철 개수+잔여가 깎인 철 부피와 다르다");
            Assert.Greater(cuItems, 2);
            Assert.Greater(feItems, 2);
            Assert.AreEqual(1.0, cu / fe, 0.15, "반반 섞었는데 한쪽이 더 많이 깎였다");
            yield return null;
        }

        // ── 3. 사금 (광석 규칙에 휩쓸리지 않는다) ──

        [UnityTest]
        public IEnumerator 사금은_여전히_1에서_3개_나온다()
        {
            // SPEC 6장은 사금만 1~3개로 규정한다. 광석 변경에 휩쓸리면 안 된다.
            var panning = bootstrap.Panning;
            // 컴포넌트의 Update 는 키보드가 없는 배치모드에서 holdPressed=false 로 매 프레임 진행률을 0으로 돌린다.
            // 여기서는 Tick 을 직접 부르므로 꺼 둔다.
            panning.enabled = false;

            var cc = bootstrap.PlayerController.GetComponent<CharacterController>();
            cc.enabled = false;
            bootstrap.PlayerController.transform.position =
                new Vector3(bootstrap.Surface.PondCenter.x, 0.2f, bootstrap.Surface.PondCenter.z);
            cc.enabled = true;
            Physics.SyncTransforms();
            yield return null;

            Assert.AreEqual(1, panning.minYield, "사금 최소 산출량이 1이 아니다");
            Assert.AreEqual(3, panning.maxYield, "사금 최대 산출량이 3이 아니다");

            int framesPerRound = Mathf.CeilToInt(panning.holdSeconds * 60f) + 1;
            var perRound = new List<int>();
            int previous = 0;

            for (int round = 0; round < 8; round++)
            {
                for (int i = 0; i < framesPerRound; i++) { panning.Tick(true, 1f / 60f); yield return null; }
                int total = inventory.TotalCount(ItemType.GoldDust);
                perRound.Add(total - previous);
                previous = total;
            }

            Debug.Log($"[검증] 사금 8회 채취 회당 산출량: [{string.Join(", ", perRound)}] " +
                      $"총 {previous}개 (홀드 {panning.holdSeconds}초)");

            foreach (int n in perRound)
            {
                Assert.GreaterOrEqual(n, 1, "사금이 1개 미만 나왔다");
                Assert.LessOrEqual(n, 3, "사금이 3개를 넘게 나왔다");
            }
        }

        // ── 4. 돌은 드랍이 없다 ──

        public sealed class StoneCase
        {
            public BlockType Stone;
            public float Yc, HalfHeight, HostHalfHeight;
            public override string ToString() => Stone.ToString();
        }

        static readonly StoneCase[] StoneCases =
        {
            new StoneCase { Stone = BlockType.Dirt, Yc = -2f, HalfHeight = 1.5f, HostHalfHeight = 1.9f },   // 흙 층은 4m 뿐이라 방도 낮다
            new StoneCase { Stone = BlockType.WeakStone, Yc = -7f, HalfHeight = 2.4f, HostHalfHeight = 5.5f },
            new StoneCase { Stone = BlockType.HardStone, Yc = -19f, HalfHeight = 2.4f, HostHalfHeight = 5.5f },
            new StoneCase { Stone = BlockType.DeepStone, Yc = -32f, HalfHeight = 2.4f, HostHalfHeight = 5.5f },
        };

        [UnityTest]
        public IEnumerator 돌_계열은_아무것도_드랍하지_않는다([ValueSource(nameof(StoneCases))] StoneCase c)
        {
            BlockType stone = c.Stone;
            float yc = c.Yc;
            float halfHeight = c.HalfHeight;
            float hostHalfHeight = c.HostHalfHeight;
            var stage = new MiningRig.Stage(bootstrap, stone, yc, halfHeight: halfHeight, hostHalfHeight: hostHalfHeight);
            stage.Aim(stage.EyeAt(3f));
            Assert.AreEqual(stone, miner.TargetType, "무대 전제");
            Assert.AreEqual(ItemType.None, miner.TargetDrop, $"{stone} 이 드랍을 갖고 있다");

            int before = inventory.TotalCount();
            var ledger = new MiningRig.Ledger(miner);
            string reason = MiningRig.DigLine(bootstrap, ledger, stage.EyeAt(3f), Vector3.right, null, 60);
            Debug.Log($"[검증] {stone} 60틱({reason}): 깎인 부피 {ledger.Removed:0.00}m³, 인벤 증가 {inventory.TotalCount() - before}개");
            Assert.Greater(ledger.Removed, 0.5, $"{stone} 이 안 깎였다");
            Assert.AreEqual(before, inventory.TotalCount(), $"{stone} 이 아이템을 떨어뜨렸다");
            yield return null;
        }

        // ── 5. 인벤이 가득 찼을 때 ──

        [UnityTest]
        public IEnumerator 인벤이_가득_차면_광석이_깎이지_않는다()
        {
            var stage = OreWall(BlockType.WeakStone, -7f, BlockType.CopperOre);
            stage.Aim(stage.EyeAt(3f));
            Assert.IsTrue(miner.TargetBreakable, "무대 전제: 자리가 있을 땐 깎인다");

            // 자리를 완전히 없앤다
            inventory.Add(ItemType.CopperOre, inventory.Capacity);
            Assert.AreEqual(0, inventory.RoomFor(ItemType.CopperOre));
            double mass0 = MiningRig.MaterialMass(world, BlockType.CopperOre);

            miner.Tick(true, 0f);
            yield return null;
            Debug.Log($"[검증] 인벤 가득 참 상태에서 구리 조준\n" +
                      $"        인벤 {inventory.TotalCount()}/{inventory.Capacity}개, 남은 자리 {inventory.RoomFor(ItemType.CopperOre)}\n" +
                      $"        파괴가능={miner.TargetBreakable}, 차단사유={miner.Blocker}, 표시색={highlight.CurrentColor}");
            Assert.IsFalse(miner.TargetBreakable, "인벤이 찼는데 캘 수 있다고 나온다");
            Assert.AreEqual(MiningBlocker.InventoryFull, miner.Blocker);

            // 실제로 오래 눌러도 안 깎여야 한다
            var ledger = new MiningRig.Ledger(miner);
            for (int t = 0; t < 200; t++) Assert.IsFalse(ledger.Step(), "인벤이 찼는데 깎기 틱이 돌았다");
            Assert.AreEqual(mass0, MiningRig.MaterialMass(world, BlockType.CopperOre), 1e-9, "인벤이 찼는데 광석이 깎였다");
            Assert.AreEqual(0f, miner.Progress01, "인벤이 찼는데 진행률이 찼다");
        }

        [UnityTest]
        public IEnumerator 인벤이_차도_돌은_계속_깎을_수_있다()
        {
            var stage = new MiningRig.Stage(bootstrap, BlockType.WeakStone, -7f);
            inventory.Add(ItemType.CopperOre, inventory.Capacity);
            stage.Aim(stage.EyeAt(3f));
            Assert.IsTrue(miner.TargetBreakable, "드랍이 없는 돌은 인벤과 무관하게 깎을 수 있어야 한다");
            Assert.AreEqual(MiningBlocker.None, miner.Blocker);

            var ledger = new MiningRig.Ledger(miner);
            string reason = MiningRig.DigLine(bootstrap, ledger, stage.EyeAt(3f), Vector3.right, null, 100);
            Debug.Log($"[검증] 인벤 가득 참 + 돌 굴착: {ledger.Ticks}틱({reason}), 깎인 부피 {ledger.Removed:0.00}m³, 차단사유={miner.Blocker}");
            Assert.AreEqual("틱 상한", reason);
            Assert.Greater(ledger.Removed, 1.0, "인벤이 찼다고 돌까지 못 깎으면 안 된다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 자리가_정확히_1개면_1개만_받고_그_광석은_멎는다()
        {
            // 옛 "드랍 개수만큼 자리가 있어야 파인다" 의 새 형태: 자리 0 → 안 깎임 / 자리 1 → 딱 1개만 받고 멎는다 (넘쳐 사라지지 않는다).
            var stage = OreWall(BlockType.WeakStone, -7f, BlockType.CopperOre);
            inventory.Add(ItemType.CopperOre, inventory.Capacity - 1);
            Assert.AreEqual(1, inventory.RoomFor(ItemType.CopperOre));
            int total0 = inventory.TotalCount();
            double mass0 = MiningRig.MaterialMass(world, BlockType.CopperOre);

            var ledger = new MiningRig.Ledger(miner);
            string reason = MiningRig.DigLine(bootstrap, ledger, stage.EyeAt(3f), Vector3.right, null, 400);
            double carved = mass0 - MiningRig.MaterialMass(world, BlockType.CopperOre);
            float remainder = miner.OreRemainder(BlockType.CopperOre);
            Debug.Log($"[검증] 구리 자리 1개: {ledger.Ticks}틱({reason}), 깎인 광석 {carved:0.000}m³, 인벤 +{inventory.TotalCount() - total0}개 (총 {inventory.TotalCount()}/{inventory.Capacity}), 잔여 {remainder:0.000}");
            Assert.AreEqual($"못 깎음({MiningBlocker.InventoryFull})", reason, "자리가 다 차면 인벤 가득으로 멎어야 한다");
            Assert.AreEqual(inventory.Capacity, inventory.TotalCount(), "딱 맞게 채워져야 한다");
            Assert.AreEqual(carved, inventory.TotalCount() - total0 + remainder, 2e-3);
            Assert.Less(remainder, 1f);
            Assert.LessOrEqual(carved, 2.0, "받을 수 있는 것보다 더 깎았다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 인벤_가득_참_표시가_못_깎음과_다른_색이다()
        {
            // 인벤 가득 참 (파랑)
            var stage = OreWall(BlockType.WeakStone, -7f, BlockType.CopperOre);
            inventory.Add(ItemType.CopperOre, inventory.Capacity);
            stage.Aim(stage.EyeAt(3f));
            yield return null;
            miner.Tick(true, 0.1f);
            yield return null;
            Color fullColor = highlight.CurrentColor;
            var fullBlocker = miner.Blocker;

            // 곡괭이 부족 (빨강) — 나무 곡괭이로 암반층 A
            inventory.Clear();
            miner.pickaxe = PickaxeTier.Wood;
            MiningRig.FillMaterial(world, stage.TunnelMin(), stage.TunnelMax, BlockType.BedrockA);
            stage.Aim(stage.EyeAt(3f));
            yield return null;
            miner.Tick(true, 0.1f);
            yield return null;
            Color blockedColor = highlight.CurrentColor;

            Debug.Log($"[검증] 차단 사유별 표시 색\n" +
                      $"        인벤 가득 참({fullBlocker}): ({fullColor.r:0.00}, {fullColor.g:0.00}, {fullColor.b:0.00})\n" +
                      $"        곡괭이 부족({miner.Blocker}): ({blockedColor.r:0.00}, {blockedColor.g:0.00}, {blockedColor.b:0.00})");

            Assert.AreEqual(MiningBlocker.InventoryFull, fullBlocker);
            Assert.AreEqual(MiningBlocker.TierTooLow, miner.Blocker);

            float distance = Mathf.Abs(fullColor.r - blockedColor.r)
                           + Mathf.Abs(fullColor.g - blockedColor.g)
                           + Mathf.Abs(fullColor.b - blockedColor.b);
            Assert.Greater(distance, 0.5f, "두 차단 사유의 표시 색이 너무 비슷하다");
        }

        // ── 6. 핫바 ──

        [UnityTest]
        public IEnumerator 핫바가_광석_개수를_따라_갱신된다()
        {
            // 핫바는 인벤 칸 0~8 이다. 새 게임은 전부 빈 칸이고, 캔 광석이 빈 칸에 순서대로 들어간다.
            // 개수는 **그 칸의 개수**다 — 두 칸에 걸치면 두 칸에 나눠 보인다.
            var view = bootstrap.HotbarView;
            Assert.IsNotNull(view, "GameBootstrap 이 핫바를 만들지 않았다");
            yield return null;

            Assert.AreEqual("", view.NameText(0), "새 게임인데 1번 칸에 뭔가 있다");
            Assert.AreEqual("", view.CountText(0));

            inventory.Add(ItemType.CopperOre, 37);
            yield return null;
            Assert.AreEqual("Cu", view.NameText(0), "첫 광석이 1번 칸으로 안 들어갔다");
            Assert.AreEqual("37", view.CountText(0));

            inventory.Add(ItemType.CopperOre, 70);   // 100 을 넘어 2번 칸으로 흘러간다
            inventory.Add(ItemType.GoldOre, 4);      // 다음 빈 칸 = 3번
            yield return null;

            Debug.Log($"[검증] 핫바 개수 표시 (칸의 개수다)\n" +
                      $"        1번={view.NameText(0)}/{view.CountText(0)}  " +
                      $"2번={view.NameText(1)}/{view.CountText(1)}  " +
                      $"3번={view.NameText(2)}/{view.CountText(2)}\n" +
                      $"        인벤: {inventory}");

            Assert.AreEqual("100", view.CountText(0), "1번 칸이 한 스택으로 안 찼다");
            Assert.AreEqual("Cu", view.NameText(1));
            Assert.AreEqual("7", view.CountText(1), "넘친 구리가 2번 칸으로 안 갔다");
            Assert.AreEqual("Au", view.NameText(2));
            Assert.AreEqual("4", view.CountText(2));
        }

        [UnityTest]
        public IEnumerator 광석을_깎으면_핫바_표시가_개수를_따라_오른다()
        {
            // 실제로 깎아서 캔 광석이 핫바 1번 칸에 쌓이고 표시가 따라오는지 (인벤 Changed → HotbarView 갱신 경로 전체).
            var view = bootstrap.HotbarView;
            var stage = OreWall(BlockType.WeakStone, -7f, BlockType.CopperOre);
            var ledger = new MiningRig.Ledger(miner);
            var pilot = new MiningRig.Pilot(bootstrap, stage.EyeAt(3f), Vector3.right);
            int guard = 0;
            while (inventory.TotalCount(ItemType.CopperOre) < 5 && guard++ < 1000)
            {
                pilot.Follow();
                ledger.Step();
            }
            yield return null;

            Debug.Log($"[검증] 구리를 깎아 5개 → 핫바 1번 칸 \"{view.NameText(0)}\" / \"{view.CountText(0)}\" ({ledger.Ticks}틱)");
            Assert.AreEqual("Cu", view.NameText(0));
            Assert.AreEqual(inventory.TotalCount(ItemType.CopperOre).ToString(), view.CountText(0));
        }
    }
}
