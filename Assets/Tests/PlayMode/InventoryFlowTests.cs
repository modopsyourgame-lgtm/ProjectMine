using System.Collections;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 단일 인벤이 게임 경로와 맞물리는 곳 — 새 게임의 빈 인벤, 상점 구매의 핫바 라우팅과 환불,
    /// 곡괭이 장착이 채굴에 흔들리지 않는 것, 인벤이 가득 찼을 때의 철거 거부, 크로스헤어.
    /// </summary>
    public class InventoryFlowTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        Inventory Inv => bootstrap.Inventory;
        Hotbar Bar => bootstrap.Hotbar;
        MachineYard Yard => bootstrap.Yard;
        VoxelWorld World => bootstrap.World;
        ProjectMine.Player.SurfaceInteractor Interactor => bootstrap.Interactor;

        const int TestDepth = 6;

        /// <summary>철거 모드에 들어가 지금 조준을 철거한다(한 번 들어가면 그대로 둔다 — 여러 번 불러도 된다).</summary>
        void RemoveAimed()
        {
            if (!Interactor.DemolitionMode) Interactor.ToggleDemolitionMode();
            Interactor.HandleDemolitionClick();
        }

        /// <summary>철거 좌클릭 뒤 demolitionDelaySeconds 만큼 프레임을 흘려보내고 TickPendingRemovals 를 불러 실제로 걷는다(또는 거부한다).</summary>
        IEnumerator AdvancePastDemolitionDelay()
        {
            int frames = Mathf.CeilToInt(Interactor.demolitionDelaySeconds / (1f / 60f)) + 1;
            for (int i = 0; i < frames; i++) yield return null;
            Interactor.TickPendingRemovals();
        }

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            yield return null;
        }

        Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);

        static ShopGood Good(ShopGoodKind kind, int variant = 0) => new ShopGood(kind, variant);

        // ── 1. 새 게임 ───────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 새_게임은_핫바와_인벤이_전부_비어_있다()
        {
            var view = bootstrap.HotbarView;
            yield return null;

            var sb = new StringBuilder("[검증] 새 게임 — 인벤 " + Inv.SlotCount + "칸 (핫바 " + Inv.HotbarCount + ")" + System.Environment.NewLine);
            sb.AppendLine($"        {Inv}");
            sb.AppendLine($"        핫바 표시: " + string.Join(" / ", System.Linq.Enumerable.Range(0, Hotbar.SlotCount)
                              .Select(i => $"[{view.NameText(i)}|{view.CountText(i)}]")));
            sb.AppendLine($"        곡괭이 {bootstrap.Pickaxes}, 고른 칸 {Bar.SelectedIndex + 1}");
            Debug.Log(sb.ToString());

            for (int i = 0; i < Inv.SlotCount; i++)
                Assert.IsTrue(Inv.GetSlot(i).IsEmpty, $"{i + 1}번 칸이 비어 있지 않다");
            for (int i = 0; i < Hotbar.SlotCount; i++)
            {
                Assert.AreEqual("", view.NameText(i));
                Assert.AreEqual("", view.CountText(i));
            }
            Assert.IsFalse(bootstrap.Pickaxes.HasAny, "맨손으로 시작해야 한다 (SPEC 1장)");
        }

        // ── 2. 상점 ──────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 상점_구매는_핫바의_회색_0_칸으로_들어가고_인벤이_가득_차면_환불된다()
        {
            var shop = bootstrap.Shop;
            bootstrap.Finances.Earn(100_000);
            int moneyStart = bootstrap.Finances.Money;

            // 핫바 4번에 직진 벨트 2개 → 다 씀 → 회색 0
            Inv.SetSlot(3, ItemType.ConveyorStraight, 2);
            Inv.TakeFromSlot(3, 2);
            Inv.SetSlot(9, ItemType.CopperOre, 1);   // 본 격자 앞 칸을 차지해 둔다 (라우팅이 빈 칸을 고르면 여기가 아니라 10번으로 간다)

            var straight = Good(ShopGoodKind.Conveyor, (int)ConveyorKind.Straight);
            int bought = shop.Buy(straight, 10);
            var slot = Inv.GetSlot(3);
            int afterBuy = bootstrap.Finances.Money;

            // 인벤을 꽉 채우고 새 종류를 사면 → 자리 없음 → 안 사고 돈도 안 줄어든다
            for (int i = 0; i < Inv.SlotCount; i++)
                if (Inv.GetSlot(i).IsEmpty) Inv.SetSlot(i, ItemType.IronOre, 100);
            var box = Good(ShopGoodKind.StorageBox);
            bool canBuyBox = shop.CanBuy(box);
            string reason = shop.BuyBlockReason(box);
            int boughtBox = shop.Buy(box, 1);
            int afterRefusal = bootstrap.Finances.Money;

            // 같은 종류는 있던 칸에 더 들어간다 (직진 10 → 20)
            int more = shop.Buy(straight, 10);

            Debug.Log($"[검증] 상점 구매 라우팅\n" +
                      $"        직진 회색 0 (4번 칸) 상태에서 10개 구매 → {bought}개, 4번 칸 {slot.Type} {slot.Count}개, 지출 {moneyStart - afterBuy}\n" +
                      $"        인벤 가득 채운 뒤 상자 구매: CanBuy={canBuyBox} 사유=\"{reason}\" → {boughtBox}개, 돈 변화 {afterBuy - afterRefusal}\n" +
                      $"        같은 종류(직진) 10개 더 → {more}개, 4번 칸 {Inv.GetSlot(3).Count}개\n" +
                      $"        {Inv}");

            Assert.AreEqual(10, bought);
            Assert.AreEqual(ItemType.ConveyorStraight, slot.Type);
            Assert.AreEqual(10, slot.Count, "다시 산 것이 회색 0 핫바 칸으로 안 들어갔다");
            Assert.AreEqual(straight.Price * 10, moneyStart - afterBuy);
            Assert.IsFalse(canBuyBox, "자리가 없는데 살 수 있다고 한다");
            Assert.AreEqual("인벤 가득", reason);
            Assert.AreEqual(0, boughtBox, "자리가 없는데 샀다");
            Assert.AreEqual(afterBuy, afterRefusal, "안 샀는데 돈이 줄었다");
            Assert.AreEqual(10, more);
            Assert.AreEqual(20, Inv.GetSlot(3).Count);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 상위_곡괭이를_산_뒤_광석을_캐도_장착이_되돌아가지_않는다()
        {
            var shop = bootstrap.Shop;
            var rack = bootstrap.Pickaxes;
            bootstrap.Finances.Earn(100_000);

            Assert.IsTrue(shop.Buy(Good(ShopGoodKind.Pickaxe, (int)PickaxeTier.Wood)));   // 1번 칸, 장착 나무
            Bar.Select(0);
            var afterWood = rack.Equipped;

            Assert.IsTrue(shop.Buy(Good(ShopGoodKind.Pickaxe, (int)PickaxeTier.Iron)));   // 2번 칸, 즉시 장착 철
            var afterIron = rack.Equipped;

            // 광석을 캔다 (인벤이 바뀐다) — 고른 칸은 아직 나무 곡괭이다
            Inv.Add(ItemType.CopperOre, 3);
            Inv.Remove(ItemType.CopperOre, 1);
            var afterMining = rack.Equipped;
            var minerTier = bootstrap.Miner.pickaxe;

            // 고른 칸에 철 곡괭이를 끌어다 놓으면(맞바꾸기) 그때는 철
            Bar.Select(2);
            Inv.MoveSlot(1, 2);   // 철을 3번 칸(고른 칸)으로
            var afterDrag = rack.Equipped;

            // 장착 중인 철을 팔면 남은 것 중 최선(나무)으로
            shop.Sell(Good(ShopGoodKind.Pickaxe, (int)PickaxeTier.Iron));
            var afterSell = rack.Equipped;

            Debug.Log($"[검증] 곡괭이 장착이 인벤 변화에 흔들리지 않는다\n" +
                      $"        나무 구매(1번 칸 선택) → {afterWood} / 철 구매 → {afterIron}\n" +
                      $"        광석 캐고 팔고(인벤 변경) → {afterMining}, 미너 {minerTier} (철 유지)\n" +
                      $"        고른 칸(3번)에 철을 끌어다 놓음 → {afterDrag}\n" +
                      $"        철 판매 → {afterSell} (남은 것 중 최선)\n" +
                      $"        {Inv}");

            Assert.AreEqual(PickaxeTier.Wood, afterWood);
            Assert.AreEqual(PickaxeTier.Iron, afterIron, "산 곡괭이는 즉시 장착돼야 한다");
            Assert.AreEqual(PickaxeTier.Iron, afterMining, "광석을 캤더니 하위 곡괭이로 되돌아갔다");
            Assert.AreEqual(PickaxeTier.Iron, minerTier);
            Assert.AreEqual(PickaxeTier.Iron, afterDrag);
            Assert.AreEqual(PickaxeTier.Wood, afterSell, "장착 곡괭이를 팔았는데 남은 것으로 안 넘어갔다");
            Assert.IsFalse(rack.Owns(PickaxeTier.Iron));
            yield return null;
        }

        // ── 3. 철거 ──────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 인벤이_가득_차면_철거를_거부한다()
        {
            // 벨트 두 개를 깔고, 인벤을 벨트가 못 들어갈 상태로 만든다
            var a = Cell(20, TestDepth, 20);
            var b = a + Facing.North.Delta();
            Inv.SetSlot(0, ItemType.ConveyorStraight, 5);
            Bar.Select(0);
            AimRig.AimAtFloor(bootstrap, a, Facing.North);
            Interactor.HandlePlace();
            AimRig.AimAtFloor(bootstrap, b, Facing.North);
            Interactor.HandlePlace();
            Assert.AreEqual(2, Yard.Conveyors.Count);

            // 직진 칸을 비우고(끌어냄) 나머지를 전부 철로 채운다 — 직진이 들어갈 자리가 없다
            Inv.MoveSlot(0, 17);
            Inv.TakeFromSlot(17, 3);
            Inv.SetSlot(17, ItemType.IronOre, 100);
            for (int i = 0; i < Inv.SlotCount; i++)
                if (Inv.GetSlot(i).IsEmpty) Inv.SetSlot(i, ItemType.IronOre, 100);
            int roomBefore = Inv.RoomFor(ItemType.ConveyorStraight);

            AimRig.LookAtFloor(bootstrap, b);
            RemoveAimed();
            yield return AdvancePastDemolitionDelay();   // 좌클릭은 예약 — 1초 흔든 뒤에야 자리 없음 판정이 실행된다
            int beltsAfterRefusal = Yard.Conveyors.Count;
            string notice = bootstrap.Hud.BlockerText;

            // 자리를 하나 비우면 회수된다
            Inv.SetSlot(17, ItemType.None, 0);
            RemoveAimed();
            yield return AdvancePastDemolitionDelay();
            int beltsAfter = Yard.Conveyors.Count;

            Debug.Log($"[검증] 인벤 가득 + 철거\n" +
                      $"        직진 자리 {roomBefore} → X → 1초 뒤 벨트 {beltsAfterRefusal}개 (그대로), 안내 \"{notice}\"\n" +
                      $"        칸 하나 비운 뒤 X → 1초 뒤 벨트 {beltsAfter}개, 인벤 직진 {Inv.TotalCount(ItemType.ConveyorStraight)}개");

            Assert.AreEqual(0, roomBefore);
            Assert.AreEqual(2, beltsAfterRefusal, "자리가 없는데 철거됐다 — 벨트가 증발한다");
            Assert.AreEqual(ProjectMine.Player.SurfaceInteractor.FullInventoryReason, notice);
            Assert.AreEqual(1, beltsAfter);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.ConveyorStraight));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 벨트_회수가_거부되면_옆의_상자로_넘어가지_않는다()
        {
            // 벨트 하나와 3m 안의 상자(구리 30). 인벤에 벨트 자리는 없고 상자 자리는 있는 상태를 만든다.
            var a = Cell(20, TestDepth, 20);
            Inv.SetSlot(0, ItemType.ConveyorStraight, 1);
            Bar.Select(0);
            AimRig.AimAtFloor(bootstrap, a, Facing.North);
            Interactor.HandlePlace();
            Assert.IsTrue(Yard.Conveyors.Has(a), "무대: 벨트가 안 깔렸다");

            var boxCell = a + Facing.East.Delta();
            Inv.SetSlot(1, ItemType.StorageBox, 1);
            Bar.Select(1);
            AimRig.AimAtFloor(bootstrap, boxCell, Facing.North);
            Interactor.HandlePlace();
            Assert.AreEqual(1, Yard.BoxCount, "무대: 상자가 안 놓였다");
            var box = Yard.Boxes[0];
            box.Inventory.Add(ItemType.CopperOre, 30);

            // 핫바 1번은 회색 0 직진 → 철로 덮어 직진 자리를 없앤다. 2번(회색 0 상자)은 그대로 — 상자 자리 100.
            // 상자 내용물(구리 30)이 들어갈 구리 칸(자리 50)도 둔다 — 폴스루가 있으면 상자가 **실제로 철거되는** 무대여야 가드를 증명한다
            Inv.SetSlot(0, ItemType.IronOre, 100);
            for (int i = 0; i < Inv.SlotCount; i++)
                if (Inv.GetSlot(i).IsEmpty) Inv.SetSlot(i, ItemType.IronOre, 100);
            Inv.SetSlot(2, ItemType.CopperOre, 50);
            Assert.AreEqual(0, Inv.RoomFor(ItemType.ConveyorStraight), "무대: 직진 자리가 남아 있다");
            Assert.IsTrue(Yard.CanTakeBackWithContents(ItemType.StorageBox, box.Inventory), "무대: 상자가 내용물째 들어갈 자리가 없다 — 폴스루가 있어도 안 걸린다");

            // 벨트를 조준한 채 X — 벨트 회수는 거부돼야 하고, 거부됐다고 옆 상자를 철거하면 안 된다
            AimRig.AimAtFloor(bootstrap, a, Facing.North);
            Assert.IsTrue(Interactor.TryGetAimCell(out var aim) && aim == a, "무대: 벨트 칸을 조준하지 못했다");
            Assert.AreSame(box, Yard.NearestPlaceable(bootstrap.PlayerController.transform.position, Interactor.placeableRange),
                           "무대: 상자가 사거리 밖이라 폴스루가 있어도 안 걸린다");
            RemoveAimed();
            yield return AdvancePastDemolitionDelay();

            Debug.Log($"[검증] 벨트 회수 거부 뒤 폴스루\n" +
                      $"        벨트 남음={Yard.Conveyors.Has(a)}, 상자 {Yard.BoxCount}개, 상자 내용물 {(box != null ? box.Inventory.TotalCount() : -1)}개, 안내 \"{bootstrap.Hud.BlockerText}\"\n" +
                      $"        (수정 전: 벨트 거부가 '벨트 없음' 과 구분되지 않아 3m 안 상자가 내용물째 철거됐다)");

            Assert.IsTrue(Yard.Conveyors.Has(a), "자리가 없는데 벨트가 회수됐다");
            Assert.AreEqual(1, Yard.BoxCount, "벨트 회수가 거부됐는데 옆 상자가 철거됐다");
            Assert.AreEqual(30, box.Inventory.TotalCount(), "상자 내용물이 사라졌다");
            Assert.AreEqual(ProjectMine.Player.SurfaceInteractor.FullInventoryReason, bootstrap.Hud.BlockerText);
        }

        [UnityTest]
        public IEnumerator 설치는_고른_핫바_칸에서_빠진다()
        {
            Inv.SetSlot(0, ItemType.ConveyorStraight, 3);
            Inv.SetSlot(9, ItemType.ConveyorStraight, 50);   // 본 격자에도 같은 것
            Bar.Select(0);

            for (int i = 0; i < 3; i++)
            {
                AimRig.AimAtFloor(bootstrap, Cell(30 + i, TestDepth, 30), Facing.North);
                Interactor.HandlePlace();
            }
            var held = Inv.GetSlot(0);
            string hint = Interactor.PlacementHint();

            Debug.Log($"[검증] 설치 소비 — 고른 칸에서만\n" +
                      $"        1번 칸 3개 → 세 번 설치 → {held.Type} {held.Count}개 (회색 0), 본 격자 10번 {Inv.GetSlot(9).Count}개 그대로\n" +
                      $"        안내: \"{hint}\"");

            Assert.AreEqual(3, Yard.Conveyors.Count);
            Assert.AreEqual(ItemType.ConveyorStraight, held.Type);
            Assert.AreEqual(0, held.Count, "고른 칸이 0 이 돼야 한다");
            Assert.AreEqual(50, Inv.GetSlot(9).Count, "본 격자의 같은 물건이 대신 줄었다");
            StringAssert.Contains("핫바 칸이 0개", hint, "본 격자에 남아 있으면 그 사유를 보여줘야 한다(방법 설명은 없다)");
            yield return null;
        }

        // ── 4. 크로스헤어 ────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 크로스헤어는_화면_정중앙에_있고_조준_대상에_따라_농도가_바뀐다()
        {
            var hud = bootstrap.Hud;
            var rect = hud.CrosshairRect;
            yield return null;

            // 바닥을 본다 → 진하게
            AimRig.AimAtFloor(bootstrap, Cell(25, TestDepth, 25), Facing.North);
            Interactor.UpdateCrosshair();
            bool aimed = hud.CrosshairAimed;
            var aimedColor = hud.CrosshairColor;

            // 하늘(빈 공간)을 본다 → 옅게. 굴착 대상도 설치 칸도 없다
            AimRig.Corridor(World, Cell(25, TestDepth, 25), Facing.North, 8);
            AimRig.Stand(bootstrap, Cell(25, TestDepth, 25), Facing.North);
            AimRig.LookAtFloor(bootstrap, Cell(25, TestDepth, 25 + 8));   // 5m 밖
            Interactor.UpdateCrosshair();
            bool idle = hud.CrosshairAimed;
            var idleColor = hud.CrosshairColor;

            Debug.Log($"[검증] 크로스헤어\n" +
                      $"        앵커 {rect.anchorMin}~{rect.anchorMax}, 위치 {rect.anchoredPosition}, 크기 {rect.sizeDelta}\n" +
                      $"        바닥 조준: aimed={aimed} 알파 {aimedColor.a:0.00} / 사거리 밖: aimed={idle} 알파 {idleColor.a:0.00}\n" +
                      $"        보임={hud.CrosshairVisible} (모달이 없을 때)");

            Assert.AreEqual(new Vector2(0.5f, 0.5f), rect.anchorMin);
            Assert.AreEqual(new Vector2(0.5f, 0.5f), rect.anchorMax);
            Assert.AreEqual(Vector2.zero, rect.anchoredPosition, "크로스헤어가 화면 중앙에 없다");
            Assert.IsTrue(aimed, "바닥을 보는데 조준 대상이 없다고 한다");
            Assert.IsFalse(idle, "사거리 밖인데 조준 대상이 있다고 한다");
            Assert.Greater(aimedColor.a, idleColor.a, "조준 대상 유무로 농도가 갈리지 않는다");
            Assert.IsTrue(hud.CrosshairVisible);
        }
    }
}
