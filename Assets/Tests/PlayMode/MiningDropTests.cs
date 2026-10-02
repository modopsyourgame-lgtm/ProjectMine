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
    /// 광석을 캐면 인벤에 들어가고, 인벤이 차면 굴착이 막히는지 검증.
    /// 배치모드엔 마우스가 없으므로 PlayerMiner.Tick 을 직접 부른다.
    /// </summary>
    public class MiningDropTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        VoxelWorld world;
        PlayerMiner miner;
        CarveIndicator highlight;
        Inventory inventory;
        Transform camT;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            world = bootstrap.World;
            miner = bootstrap.Miner;
            highlight = bootstrap.Highlight;
            inventory = bootstrap.Inventory;
            camT = bootstrap.PlayerCamera.transform;

            bootstrap.PlayerController.enabled = false;
            miner.enabled = false;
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

        /// <summary>지정한 좌표에 광석을 심고, 바로 위에서 내려다보게 카메라를 놓는다.</summary>
        void PlaceOreAndAim(Vector3Int block, BlockType ore)
        {
            // 조준선이 지나갈 길을 뚫는다
            for (int i = 1; i <= 3; i++)
                world.SetBlock(block.x, block.y + i, block.z, BlockType.Air);
            world.SetBlock(block, ore);
            world.FlushDirtyChunks();

            camT.position = new Vector3(block.x + 0.5f, block.y + 2.5f, block.z + 0.5f);
            camT.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
        }

        /// <summary>부술 때까지 Tick 을 돌린다. 부쉈으면 true.</summary>
        IEnumerator MineUntilBroken(Vector3Int block, int maxFrames, System.Action<bool> onDone)
        {
            for (int i = 0; i < maxFrames; i++)
            {
                miner.Tick(true, 1f / 60f);
                yield return null;
                if (!BlockDatabase.IsSolid(world.GetBlock(block))) { onDone(true); yield break; }
            }
            onDone(false);
        }

        [UnityTest]
        public IEnumerator 광석을_캐면_인벤에_즉시_들어간다()
        {
            var sb = new StringBuilder("[검증] 광석 굴착 -> 인벤 즉시 적재" + System.Environment.NewLine);
            var cases = new (BlockType ore, ItemType item, int depth)[]
            {
                (BlockType.CopperOre, ItemType.CopperOre, 5),
                (BlockType.IronOre, ItemType.IronOre, 15),
                (BlockType.GoldOre, ItemType.GoldOre, 30),
            };

            int x = 20;
            foreach (var (ore, item, depth) in cases)
            {
                var block = new Vector3Int(x, WorldSettings.YOfDepth(depth), 20);
                PlaceOreAndAim(block, ore);
                yield return null;

                miner.Tick(false, 0f);
                yield return null;
                int expectedDrop = OreDistribution.DropPerOreBlock;
                Assert.AreEqual(item, miner.TargetDrop, $"{ore} 의 드랍 종류가 다르다");

                int before = inventory.TotalCount(item);
                bool broken = false;
                yield return MineUntilBroken(block, 300, b => broken = b);

                int gained = inventory.TotalCount(item) - before;
                sb.AppendLine($"        {ore,-11} 깊이 {depth,2}: 예고 드랍 {expectedDrop}개 → 실제 획득 {gained}개, 파괴={broken}");

                Assert.IsTrue(broken, $"{ore} 를 캐지 못했다");
                Assert.AreEqual(expectedDrop, gained, $"{ore} 드랍 개수가 예고와 다르다");
                Assert.GreaterOrEqual(gained, 1);
                Assert.LessOrEqual(gained, 3);
                x += 4;
            }

            sb.AppendLine($"        인벤: {inventory}");
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 광석_100개를_캐면_아이템이_정확히_100개다()
        {
            // SPEC 3장: 광석 한 블록당 아이템 1개. 구리/철/금 전부 같다.
            var sb = new StringBuilder("[검증] 광석 100블록 채굴 → 아이템 개수" + System.Environment.NewLine);
            var failures = new List<string>();

            var cases = new (BlockType ore, ItemType item)[]
            {
                (BlockType.CopperOre, ItemType.CopperOre),
                (BlockType.IronOre, ItemType.IronOre),
                (BlockType.GoldOre, ItemType.GoldOre),
            };

            const int Count = 100;
            const int ZBase = 44;   // 광산 입구 트렌치(x 2~14, z 30~32)와 겹치지 않는 구역
            int xBase = 8;

            foreach (var (ore, item) in cases)
            {
                inventory.Clear();

                // 깊이 1 에 광석 100개를 10x10 으로 심고, 그 위(깊이 0)를 비워 조준선을 낸다.
                int oreY = WorldSettings.YOfDepth(1);
                int airY = WorldSettings.YOfDepth(0);
                var targets = new List<Vector3Int>(Count);
                for (int i = 0; i < Count; i++)
                {
                    int x = xBase + i % 10;
                    int z = ZBase + i / 10;
                    world.SetBlock(x, airY, z, BlockType.Air);
                    world.SetBlock(x, oreY, z, ore);
                    targets.Add(new Vector3Int(x, oreY, z));
                }
                world.FlushDirtyChunks();
                yield return null;

                int mined = 0;
                foreach (var block in targets)
                {
                    camT.position = new Vector3(block.x + 0.5f, block.y + 2.5f, block.z + 0.5f);
                    camT.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);

                    bool broken = false;
                    for (int frame = 0; frame < 120 && !broken; frame++)
                    {
                        miner.Tick(true, 1f / 60f);
                        yield return null;
                        broken = !BlockDatabase.IsSolid(world.GetBlock(block));
                    }
                    if (broken) mined++;
                    else failures.Add($"{ore} {block} 를 캐지 못했다");
                }

                int gained = inventory.TotalCount(item);
                sb.AppendLine($"        {ore,-11} {mined,3}블록 채굴 → {ItemDatabase.DisplayName(item)} {gained,3}개 " +
                              $"(블록당 {(mined > 0 ? gained / (float)mined : 0f):0.00}개)");

                if (mined != Count) failures.Add($"{ore}: {mined}/{Count} 블록만 캐졌다");
                if (gained != Count) failures.Add($"{ore}: 아이템 {gained}개 (기대 {Count}개)");

                xBase += 16;
            }

            Debug.Log(sb.ToString());
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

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

        [UnityTest]
        public IEnumerator 돌_계열_블록은_아무것도_드랍하지_않는다()
        {
            var cases = new (BlockType stone, int depth)[]
            {
                (BlockType.Dirt, 1),
                (BlockType.WeakStone, 6),
                (BlockType.HardStone, 15),
                (BlockType.DeepStone, 30),
            };

            var sb = new StringBuilder("[검증] 돌 계열은 드랍 없음" + System.Environment.NewLine);
            int x = 40;
            foreach (var (stone, depth) in cases)
            {
                var block = new Vector3Int(x, WorldSettings.YOfDepth(depth), 40);
                PlaceOreAndAim(block, stone);
                yield return null;

                miner.Tick(false, 0f);
                yield return null;

                int before = inventory.TotalCount();
                Assert.AreEqual(ItemType.None, miner.TargetDrop, $"{stone} 이 드랍을 갖고 있다");
                // (B-1: 돌 재질은 드랍이 없다 — TargetDrop == None 으로 이미 확인했다)

                bool broken = false;
                yield return MineUntilBroken(block, 300, b => broken = b);

                sb.AppendLine($"        {stone,-11} 깊이 {depth,2}: 파괴={broken}, 인벤 증가 {inventory.TotalCount() - before}개");
                Assert.IsTrue(broken);
                Assert.AreEqual(before, inventory.TotalCount(), $"{stone} 이 아이템을 떨어뜨렸다");
                x += 4;
            }
            Debug.Log(sb.ToString());
        }

        [UnityTest]
        public IEnumerator 인벤이_가득_차면_광석이_파이지_않는다()
        {
            var block = new Vector3Int(20, WorldSettings.YOfDepth(5), 30);
            PlaceOreAndAim(block, BlockType.CopperOre);
            yield return null;

            // 자리를 완전히 없앤다
            inventory.Add(ItemType.CopperOre, inventory.Capacity);
            Assert.AreEqual(0, inventory.RoomFor(ItemType.CopperOre));

            miner.Tick(true, 0f);
            yield return null;

            Debug.Log($"[검증] 인벤 가득 참 상태에서 구리 조준\n" +
                      $"        인벤 {inventory.TotalCount()}/{inventory.Capacity}개, 남은 자리 {inventory.RoomFor(ItemType.CopperOre)}\n" +
                      $"        파괴가능={miner.TargetBreakable}, 차단사유={miner.Blocker}, 하이라이트색={highlight.CurrentColor}");

            Assert.IsFalse(miner.TargetBreakable, "인벤이 찼는데 캘 수 있다고 나온다");
            Assert.AreEqual(MiningBlocker.InventoryFull, miner.Blocker);

            // 실제로 오래 눌러도 안 파여야 한다
            bool broken = false;
            yield return MineUntilBroken(block, 300, b => broken = b);
            Assert.IsFalse(broken, "인벤이 찼는데 블록이 파였다");
            Assert.AreEqual(0f, miner.Progress01, "인벤이 찼는데 진행률이 찼다");
        }

        [UnityTest]
        public IEnumerator 인벤이_차도_돌은_계속_팔_수_있다()
        {
            var block = new Vector3Int(24, WorldSettings.YOfDepth(5), 30);
            PlaceOreAndAim(block, BlockType.WeakStone);
            inventory.Add(ItemType.CopperOre, inventory.Capacity);
            yield return null;

            miner.Tick(false, 0f);
            yield return null;

            Assert.IsTrue(miner.TargetBreakable, "드랍이 없는 돌은 인벤과 무관하게 캘 수 있어야 한다");
            Assert.AreEqual(MiningBlocker.None, miner.Blocker);

            bool broken = false;
            yield return MineUntilBroken(block, 300, b => broken = b);
            Debug.Log($"[검증] 인벤 가득 참 + 돌 굴착: 파괴={broken}, 차단사유={miner.Blocker}");
            Assert.IsTrue(broken, "인벤이 찼다고 돌까지 못 캐면 안 된다");
        }

        [UnityTest]
        public IEnumerator 드랍_개수만큼_자리가_있어야_파인다()
        {
            var block = new Vector3Int(28, WorldSettings.YOfDepth(5), 30);
            PlaceOreAndAim(block, BlockType.CopperOre);
            yield return null;

            miner.Tick(false, 0f);
            yield return null;
            int drop = OreDistribution.DropPerOreBlock;

            // 드랍보다 한 자리 모자라게 채운다
            inventory.Add(ItemType.CopperOre, inventory.Capacity - (drop - 1));
            Assert.AreEqual(drop - 1, inventory.RoomFor(ItemType.CopperOre));

            miner.Tick(true, 0f);
            yield return null;
            Assert.IsFalse(miner.TargetBreakable, $"드랍 {drop}개인데 자리가 {drop - 1}개뿐인데도 캘 수 있다고 나온다");
            Assert.AreEqual(MiningBlocker.InventoryFull, miner.Blocker);

            // 딱 한 자리를 더 만들면 캐진다
            inventory.Clear();
            inventory.Add(ItemType.CopperOre, inventory.Capacity - drop);
            Assert.AreEqual(drop, inventory.RoomFor(ItemType.CopperOre));

            miner.Tick(true, 0f);
            yield return null;
            Assert.IsTrue(miner.TargetBreakable, "드랍 개수만큼 자리가 있는데도 못 캔다");

            bool broken = false;
            yield return MineUntilBroken(block, 300, b => broken = b);

            Debug.Log($"[검증] 드랍 개수 기반 자리 판정: 드랍 {drop}개\n" +
                      $"        자리 {drop - 1}개 → 차단 / 자리 {drop}개 → 파괴={broken}, 최종 {inventory.TotalCount()}/{inventory.Capacity}");

            Assert.IsTrue(broken);
            Assert.AreEqual(inventory.Capacity, inventory.TotalCount(), "딱 맞게 채워져야 한다");
        }

        [UnityTest]
        public IEnumerator 인벤_가득_참_하이라이트가_파괴불가와_다른_색이다()
        {
            // 인벤 가득 참 (파랑)
            var ore = new Vector3Int(32, WorldSettings.YOfDepth(5), 34);
            PlaceOreAndAim(ore, BlockType.CopperOre);
            inventory.Add(ItemType.CopperOre, inventory.Capacity);
            yield return null;
            miner.Tick(true, 0.1f);
            yield return null;
            Color fullColor = highlight.CurrentColor;
            var fullBlocker = miner.Blocker;

            // 곡괭이 부족 (빨강) — 나무 곡괭이로 암반층 A
            inventory.Clear();
            miner.pickaxe = PickaxeTier.Wood;
            var bedrock = new Vector3Int(36, WorldSettings.YOfDepth(10), 34);
            for (int d = 0; d < 10; d++)
                world.SetBlock(36, WorldSettings.YOfDepth(d), 34, BlockType.Air);
            world.FlushDirtyChunks();
            camT.position = new Vector3(36.5f, WorldSettings.YOfDepth(10) + 2.5f, 34.5f);
            camT.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            yield return null;
            miner.Tick(true, 0.1f);
            yield return null;
            Color blockedColor = highlight.CurrentColor;

            Debug.Log($"[검증] 차단 사유별 하이라이트 색\n" +
                      $"        인벤 가득 참({fullBlocker}): ({fullColor.r:0.00}, {fullColor.g:0.00}, {fullColor.b:0.00})\n" +
                      $"        곡괭이 부족({miner.Blocker}): ({blockedColor.r:0.00}, {blockedColor.g:0.00}, {blockedColor.b:0.00})");

            Assert.AreEqual(MiningBlocker.InventoryFull, fullBlocker);
            Assert.AreEqual(MiningBlocker.TierTooLow, miner.Blocker);

            float distance = Mathf.Abs(fullColor.r - blockedColor.r)
                           + Mathf.Abs(fullColor.g - blockedColor.g)
                           + Mathf.Abs(fullColor.b - blockedColor.b);
            Assert.Greater(distance, 0.5f, "두 차단 사유의 하이라이트 색이 너무 비슷하다");
        }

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
    }
}
