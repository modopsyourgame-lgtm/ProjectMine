using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2b 설치 조작 — Q 를 누른 채 걸으면 깔리고, X 를 누른 채 걸으면 걷힌다.
    /// 그리고 그 연속 동작이 **추출기·상자로 새지 않는지**.
    ///
    /// 되돌릴 수 없는 것(추출기 안의 내용물, 상자 안의 광석)을 홀드로 열어 두면
    /// Q 를 1초만 눌러도 상자 60개가 쏟아지고 X 는 옆 추출기를 내용물째 지운다.
    /// 그래서 홀드는 컨베이어에만 먹어야 한다.
    /// </summary>
    public class ConveyorPlacementTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        ProjectMine.Player.SurfaceInteractor Interactor => bootstrap.Interactor;

        const int TestDepth = 6;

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
            bootstrap.Interactor.enabled = false;   // 입력 대신 메서드를 직접 부른다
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

        /// <summary>
        /// cell 을 조준하는 자리에 선다 (두 칸 뒤에서 내려다본다). 설치는 발밑이 아니라 조준 칸에 되므로
        /// "걷는다" 는 곧 "조준 칸을 한 칸씩 옮긴다" 다.
        /// </summary>
        void StandAt(Vector3Int cell, Facing looking)
        {
            AimRig.AimAtFloor(bootstrap, cell, looking);
            Assert.IsTrue(Interactor.TryGetAimCell(out var aim) && aim == cell, $"조준 칸이 {cell} 이 아니다");
            Assert.AreEqual(looking, Interactor.FacingNow(), "바라보는 방향 스냅이 어긋났다");
        }

        Inventory Inv => bootstrap.Inventory;
        int StraightCount => Inv.TotalCount(ItemType.ConveyorStraight);

        /// <summary>철거 좌클릭 뒤 demolitionDelaySeconds 만큼 프레임을 흘려보내고 TickPendingRemovals 를 불러 실제로 걷는다.</summary>
        IEnumerator AdvancePastDemolitionDelay()
        {
            int frames = Mathf.CeilToInt(Interactor.demolitionDelaySeconds / (1f / 60f)) + 1;
            for (int i = 0; i < frames; i++) yield return null;
            Interactor.TickPendingRemovals();
        }

        /// <summary>핫바 칸에 벨트를 넣고 고른다. 핫바 칸이 곧 재고다.</summary>
        void SelectConveyor(ConveyorKind kind, int stock, int slot = 0)
        {
            Inv.SetSlot(slot, ItemDatabase.ItemOf(kind), Mathf.Min(stock, Inventory.StackSize));
            if (stock > Inventory.StackSize) Inv.Add(ItemDatabase.ItemOf(kind), stock - Inventory.StackSize);
            bootstrap.Hotbar.Select(slot);
        }

        [UnityTest]
        public IEnumerator Q를_누른_채_걸으면_지나간_자리에_깔린다()
        {
            SelectConveyor(ConveyorKind.Straight, 20);

            var from = Cell(20, TestDepth, 30);
            var laid = new List<Vector3Int>();

            // 북쪽으로 8칸 걸으며 매 프레임 Q 홀드를 흉내낸다.
            // 한 칸을 여러 프레임에 걸쳐 지나므로 같은 칸에서 여러 번 불린다 — 그래도 하나만 깔려야 한다.
            for (int step = 0; step < 8; step++)
            {
                var cell = from + Facing.North.Delta() * step;
                StandAt(cell, Facing.North);
                for (int frame = 0; frame < 5; frame++) Interactor.HandleContinuousPlace();
                laid.Add(cell);
            }

            var sb = new StringBuilder("[검증] Q 홀드 연속 설치" + System.Environment.NewLine);
            sb.AppendLine($"        8칸을 걸으며 칸마다 5프레임씩 호출 (총 40회)");
            sb.AppendLine($"        깔린 벨트 {Net.Count}개, 누적 설치 {Interactor.placedConveyors}회, " +
                          $"재고 {StraightCount}개 남음");
            foreach (var c in laid)
                sb.AppendLine($"        {c}  {(Net.Has(c) ? ConveyorSpec.DisplayName(Net.KindOf(Net.IndexAt(c))) : "없음")}" +
                              $"  {(Net.Has(c) ? Net.FacingOf(Net.IndexAt(c)).DisplayName() : "-")}");
            Debug.Log(sb.ToString());

            Assert.AreEqual(8, Net.Count, "지나간 자리에 한 줄이 안 깔렸다");
            Assert.AreEqual(8, Interactor.placedConveyors, "같은 칸에 여러 번 깔렸다");
            Assert.AreEqual(12, StraightCount, "재고가 8개만 줄지 않았다");

            foreach (var c in laid)
            {
                Assert.IsTrue(Net.Has(c), $"{c} 가 비었다");
                Assert.AreEqual(Facing.North, Net.FacingOf(Net.IndexAt(c)), "방향이 걷던 쪽이 아니다");
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator 걷다가_몸을_돌리면_그_칸부터_방향이_바뀐다()
        {
            SelectConveyor(ConveyorKind.Straight, 20, slot: 0);
            SelectConveyor(ConveyorKind.TurnLeft, 5, slot: 1);

            // 동쪽으로 3칸 깔고, 모퉁이에서 **동쪽을 본 채** 좌측 벨트를 놓는다 — 걸어온 방향에서 왼쪽(북)으로 꺾인다.
            bootstrap.Hotbar.Select(0);
            var start = Cell(30, TestDepth, 20);
            for (int i = 0; i < 3; i++)
            {
                StandAt(start + Facing.East.Delta() * i, Facing.East);
                Interactor.HandleContinuousPlace();
            }

            var corner = start + Facing.East.Delta() * 3;
            bootstrap.Hotbar.Select(1);
            StandAt(corner, Facing.East);
            Interactor.HandleContinuousPlace();

            bootstrap.Hotbar.Select(0);
            for (int i = 1; i <= 3; i++)
            {
                StandAt(corner + Facing.North.Delta() * i, Facing.North);
                Interactor.HandleContinuousPlace();
            }

            // 실제로 이어지는지 — 아이템을 넣어 끝까지 가는지로 확인한다
            Net.TryInject(start - Facing.East.Delta(), ItemType.CopperOre);
            for (int i = 0; i < 60 * 5; i++) Yard.Step(1f / 60f);

            var last = corner + Facing.North.Delta() * 3;
            Debug.Log($"[검증] 걸으며 모퉁이 만들기\n" +
                      $"        동 3칸 → 모퉁이에서 동쪽을 본 채 좌측 벨트(출구 북) → 북 3칸 (총 {Net.Count}개)\n" +
                      $"        모퉁이 {corner} facing={Net.FacingOf(Net.IndexAt(corner)).DisplayName()} " +
                      $"(좌측 벨트의 입력은 facing 의 왼쪽 칸 = 서쪽 = 방금 지나온 칸)\n" +
                      $"        아이템이 마지막 칸 {last} 에 도착={Net.ItemAt(last) != ItemType.None}");

            Assert.AreEqual(7, Net.Count);
            Assert.AreEqual(ItemType.CopperOre, Net.ItemAt(last),
                            "모퉁이에서 라인이 끊겼다 — 좌측 벨트의 입력 방향이 어긋났다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 철거_모드에서_Shift를_누른_채_걸으면_지나간_칸이_선택되고_좌클릭_한_번에_철거된다()
        {
            SelectConveyor(ConveyorKind.Straight, 10);
            var from = Cell(40, TestDepth, 50);
            for (int i = 0; i < 6; i++)
            {
                StandAt(from + Facing.North.Delta() * i, Facing.North);
                Interactor.HandleContinuousPlace();
            }
            Assert.AreEqual(6, Net.Count);

            Interactor.ToggleDemolitionMode();
            for (int i = 0; i < 6; i++)
            {
                StandAt(from + Facing.North.Delta() * i, Facing.North);
                Interactor.HandleDemolitionSweep();
            }
            int selected = Interactor.DemolitionSelection.Count;
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();

            Debug.Log($"[검증] 철거 모드 — Shift 쓸며 걷기\n" +
                      $"        6칸을 되짚어 걸으며 칸마다 Shift 로 선택({selected}개) → 좌클릭 → 1초 뒤\n" +
                      $"        남은 벨트 {Net.Count}개, 누적 철거 {Interactor.removedConveyors}회\n" +
                      $"        재고 {StraightCount}개 (전부 돌아왔다)");

            Assert.AreEqual(6, selected, "6칸을 걸으며 쓸었는데 선택이 6개가 아니다");
            Assert.AreEqual(0, Net.Count, "묶음 철거가 안 됐다");
            Assert.AreEqual(6, Interactor.removedConveyors);
            Assert.AreEqual(10, StraightCount, "재고로 안 돌아왔다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 홀드는_상자와_추출기로_새지_않는다()
        {
            // 상자를 고른 채 홀드를 100프레임 흉내낸다 — 하나도 안 놓여야 한다.
            Inv.SetSlot(0, ItemType.StorageBox, 50);
            bootstrap.Hotbar.Select(0);

            var here = Cell(25, TestDepth, 25);
            StandAt(here, Facing.North);   // 상자도 조준 칸에 놓인다

            for (int i = 0; i < 100; i++) Interactor.HandleContinuousPlace();
            int boxesAfterHold = Yard.BoxCount;

            // 단발은 정상 동작해야 한다
            Interactor.HandlePlace();
            int boxesAfterPress = Yard.BoxCount;

            // 추출기를 설치해 두고 철거 모드에서 Shift 를 100프레임 — 좌클릭하지 않으면 모드·선택만으로는
            // 아무것도 안 지워져야 한다(예전엔 "홀드는 컨베이어에만 먹는다" 였는데, 새 방식은 그보다 더 안전하다 —
            // 좌클릭 자체가 없으면 선택된 것도 그대로다).
            Assert.IsTrue(FindVein(out var origin, out var type));
            Inv.Add(ItemType.ExtractorLarge, 1);
            var e = Yard.InstallExtractor(origin, type, ExtractorTier.Large);
            e.Inventory.Add(e.Produced, 42);

            bootstrap.PlayerController.transform.position = e.transform.position + Vector3.up * 0.02f;
            Interactor.ToggleDemolitionMode();
            for (int i = 0; i < 100; i++) Interactor.HandleDemolitionSweep();
            int selectedExtractor = Interactor.DemolitionSelection.Count;

            Debug.Log($"[검증] 홀드가 되돌릴 수 없는 것으로 새지 않는가\n" +
                      $"        상자 선택 + Q 홀드 100프레임 → 설치 {boxesAfterHold}개 (0이어야 한다)\n" +
                      $"        Q 단발 1회 → 설치 {boxesAfterPress}개\n" +
                      $"        추출기 위에서 철거 모드 Shift 100프레임(좌클릭 없음) → 선택 {selectedExtractor}개, 설치된 추출기 {Yard.ExtractorCount}대, " +
                      $"안의 광석 {e.Inventory.TotalCount()}개");

            Assert.AreEqual(0, boxesAfterHold, "Q 홀드로 상자가 쏟아졌다");
            Assert.AreEqual(1, boxesAfterPress, "Q 단발로 상자가 안 놓였다");
            Assert.AreEqual(1, selectedExtractor, "Shift 로 추출기가 선택은 됐어야 한다");
            Assert.AreEqual(1, Yard.ExtractorCount, "좌클릭도 없었는데 철거 모드에 있는 것만으로 추출기가 지워졌다");
            Assert.AreEqual(42, e.Inventory.TotalCount(), "추출기 내용물이 사라졌다");
            yield return null;
        }

        // ── 지지 판정(PlacementGround)의 거부 사유가 안내·고스트·Q 에 같은 계획으로 나온다 ──────────

        [UnityTest]
        public IEnumerator 울퉁불퉁하거나_바닥이_빈_칸은_안내_한_줄과_고스트와_Q가_같은_사유로_거부하고_평탄화하면_초록이다()
        {
            SelectConveyor(ConveyorKind.Straight, 10);
            var ghost = Yard.Ghost;

            // (1) 울퉁불퉁 — 칸은 비었고 바닥은 단단한데 평면에서 10cm 어긋난다
            var bumpy = Cell(26, TestDepth, 30);
            StandAt(bumpy, Facing.North);
            CellStage.HalfFill(World, bumpy, 0.3f);
            bootstrap.Miner.Tick(false, 0f);
            Assert.IsTrue(Interactor.TryGetPlan(out var plan));
            Assert.AreEqual(bumpy, plan.Cell, "울퉁불퉁한 바닥에서 조준 칸이 바뀌었다");
            Assert.IsFalse(plan.Allowed, "울퉁불퉁한 바닥에 설치 가능이다");
            Assert.AreEqual(PlacementGround.UnevenReason, plan.Reason);
            StringAssert.Contains(PlacementGround.UnevenReason, Interactor.PlacementHint() ?? "", "안내 한 줄에 사유가 없다");
            Interactor.UpdateGhost();
            Assert.IsTrue(ghost.Visible);
            Assert.IsFalse(ghost.Allowed, "울퉁불퉁한 바닥인데 고스트가 초록이다");
            Assert.AreEqual(PlacementGround.UnevenReason, ghost.Reason, "고스트 사유");
            int before = Net.Count;
            Interactor.HandlePlace();
            Assert.AreEqual(before, Net.Count, "울퉁불퉁한 바닥에 Q 로 놓였다");
            StringAssert.Contains(PlacementGround.UnevenReason, bootstrap.Hud.BlockerText, "Q 를 눌렀는데 화면에 사유가 없다");

            // (2) 바닥이 빈 칸 — 아래 칸을 비워 놓고 앞 벽 옆면을 본다 (바닥이 없으면 바닥을 볼 수 없다)
            var hollow = Cell(27, TestDepth, 33);
            CellStage.ClearCell(World, hollow + Vector3Int.down);
            AimRig.AimAtWall(bootstrap, hollow, Facing.North);
            Assert.IsTrue(Interactor.TryGetPlan(out plan));
            Assert.AreEqual(hollow, plan.Cell, "벽 앞 칸이 조준되지 않았다");
            Assert.IsFalse(plan.Allowed);
            Assert.AreEqual(PlacementGround.NoFloorReason, plan.Reason);
            StringAssert.Contains(PlacementGround.NoFloorReason, Interactor.PlacementHint() ?? "");
            Interactor.UpdateGhost();
            Assert.IsTrue(ghost.Visible && !ghost.Allowed, "바닥이 빈 칸인데 고스트가 초록이다");
            Assert.AreEqual(PlacementGround.NoFloorReason, ghost.Reason);
            before = Net.Count;
            Interactor.HandlePlace();
            Assert.AreEqual(before, Net.Count, "바닥이 빈 칸에 Q 로 놓였다");

            // (3) 평탄화 — (1) 의 칸을 다듬으면 같은 조준이 초록이고 Q 가 놓는다
            StandAt(bumpy, Facing.North);
            CellStage.HalfFill(World, bumpy, 0.3f);   // StandAt 이 칸을 비웠으니 요철을 다시 만든다
            bootstrap.Miner.pickaxe = PickaxeTier.Steel;
            var flat = TerrainFlattener.TryFlatten(World, bumpy, FlattenContext.Of(bootstrap.Miner, null));
            Assert.IsTrue(flat.Ok, $"평탄화 거부: {flat.Reason}");
            World.FlushDirtyChunks();
            bootstrap.Miner.Tick(false, 0f);
            Assert.IsTrue(Interactor.TryGetPlan(out plan));
            Assert.AreEqual(bumpy, plan.Cell);
            Assert.IsTrue(plan.Allowed, $"평탄화한 바닥인데 거부됐다: {plan.Reason}");
            Interactor.UpdateGhost();
            Assert.IsTrue(ghost.Visible && ghost.Allowed, "평탄화한 바닥인데 고스트가 초록이 아니다");
            before = Net.Count;
            Interactor.HandlePlace();
            Assert.AreEqual(before + 1, Net.Count, "평탄화한 바닥에 Q 로 안 놓였다");

            Debug.Log($"[검증] 지지 판정 사유가 안내·고스트·Q 에 같은 계획으로 나온다\n" +
                      $"        울퉁불퉁 {bumpy} → \"{PlacementGround.UnevenReason}\" / 바닥이 빈 칸 {hollow} → \"{PlacementGround.NoFloorReason}\" / 평탄화 뒤 초록 + 설치");
            yield return null;
        }

        // ── UI 가 늘어난 구획을 담는가 ────────────────────────────────────────

        [UnityTest]
        public IEnumerator 상점과_TAB_패널이_늘어난_구획을_담는다()
        {
            var shop = bootstrap.ShopView;
            shop.Open();
            shop.Refresh();
            var panel = bootstrap.InventoryPanel;
            panel.Open();
            panel.Refresh();
            yield return null;

            Debug.Log($"[검증] 패널이 내용을 담는가 (컨베이어 6종이 늘었다)\n" +
                      $"        상점 오른쪽 열 {shop.ContentHeight:0}px / 패널 {shop.PanelHeightValue:0}px " +
                      $"(여유 {shop.PanelHeightValue - shop.ContentHeight:0}px)\n" +
                      $"        TAB 인벤 {panel.ContentHeight:0}px / {InventoryPanelView.PanelHeight:0}px " +
                      $"(여유 {InventoryPanelView.PanelHeight - panel.ContentHeight:0}px)");

            Assert.LessOrEqual(shop.ContentHeight, shop.PanelHeightValue,
                               "상점 오른쪽 열이 패널 아래로 넘친다 — 마지막 상품이 화면 밖이다");
            Assert.LessOrEqual(panel.ContentHeight, InventoryPanelView.PanelHeight,
                               "TAB 인벤이 넘친다");
        }

        [UnityTest]
        public IEnumerator 상점에서_컨베이어를_열개씩_산다()
        {
            bootstrap.Finances.Earn(10000);
            var shop = bootstrap.ShopView;
            shop.Open();
            shop.Refresh();
            yield return null;

            var good = new ShopGood(ShopGoodKind.Conveyor, (int)ConveyorKind.Straight);
            var bulk = shop.BulkBuyButtonOf(good);
            Assert.IsNotNull(bulk, "컨베이어에 대량 구매 버튼이 없다 — 100개를 한 번씩 눌러야 한다");
            Assert.IsNull(shop.BulkBuyButtonOf(new ShopGood(ShopGoodKind.Pickaxe, (int)PickaxeTier.Wood)),
                          "곡괭이에 대량 구매 버튼이 붙었다");

            int before = bootstrap.Finances.Money;
            int bought = bootstrap.Shop.Buy(good, ShopGood.BulkAmount);
            int spent = before - bootstrap.Finances.Money;

            Debug.Log($"[검증] 컨베이어 대량 구매\n" +
                      $"        구매 x{ShopGood.BulkAmount} → {bought}개, 지출 {spent} " +
                      $"(개당 {good.Price} x {bought} = {good.Price * bought})\n" +
                      $"        재고 {StraightCount}개");

            Assert.AreEqual(ShopGood.BulkAmount, bought);
            Assert.AreEqual(good.Price * bought, spent, "값이 개수만큼 안 나갔다");
            Assert.AreEqual(bought, StraightCount);
        }

        /// <summary>광맥 하나를 고르고 추출기 칸을 파낸다 — 플레이어가 파낸 뒤 놓는 것과 같은 무대 (VeinStage).</summary>
        bool FindVein(out Vector3Int origin, out BlockType type) => VeinStage.Find(World, out origin, out type);
    }
}
