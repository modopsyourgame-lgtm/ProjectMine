using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.Voxel;
using ProjectMine.UI;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// SPEC 4-1 광산수레 — **레일 전용 설치물**. 인벤 아이템(상점 → 인벤), 레일 칸에만 Q 설치(즉시 정렬), X 철거(내용물 포함,
    /// 자리 없으면 거부), 고스트, 한 대 규칙, 수레 인벤 E UI, 상점 앞 판매, 세이브(설치/인벤/미보유 세 상태). 밀기는 없다 —
    /// 지형 통과·경사·벽은 레일 주행 테스트(RailCartTests)가 본다.
    /// </summary>
    public class MinecartTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        RailNetwork Rails => bootstrap.Yard.Rails;
        Inventory Inv => bootstrap.Inventory;
        ProjectMine.Player.SurfaceInteractor Interactor => bootstrap.Interactor;

        const int TestDepth = 6;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            savePath = Path.Combine(Path.GetTempPath(),
                                    $"projectmine-cart-{Random.Range(100000, 999999)}.json");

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
            if (savePath != null && File.Exists(savePath)) File.Delete(savePath);
            yield return null;
        }

        // --- 무대 ---

        Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);
        void Carve2(Vector3Int c) { World.SetBlock(c.x, c.y, c.z, BlockType.Air); World.SetBlock(c.x, c.y + 1, c.z, BlockType.Air); }

        List<Vector3Int> Line(Vector3Int from, Facing dir, int n)
        {
            var cells = new List<Vector3Int>();
            for (int i = 0; i < n; i++)
            {
                var c = from + dir.Delta() * i;
                Carve2(c);
                Rails.CanPlace(c, RailKind.Flat, dir, out var why);
                Assert.IsTrue(Rails.Place(c, RailKind.Flat, dir), $"{c}: {why}");
                cells.Add(c);
            }
            World.FlushDirtyChunks();
            return cells;
        }

        /// <summary>인벤에 수레를 넣고 레일 칸에 설치한다 (게임과 같은 경로).</summary>
        void PlaceCartOn(Vector3Int railCell)
        {
            if (Yard.CartPlaced) Assert.IsTrue(Yard.RemoveCart(), "무대: 먼저 놓인 수레를 못 걷었다");
            if (Inv.TotalCount(ItemType.Minecart) == 0) Inv.Add(ItemType.Minecart, 1);
            Yard.CanInstallCart(railCell, out var why);
            Assert.IsTrue(Yard.InstallCart(railCell), $"무대: {railCell} 에 수레를 못 놓았다: {why}");
        }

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

        // --- 설치 / 철거 ---

        [UnityTest]
        public IEnumerator 수레는_레일_칸에만_설치되고_덱_중심에_정렬되며_한_대뿐이다()
        {
            var line = Line(Cell(20, TestDepth, 20), Facing.East, 3);
            var ground = Cell(20, TestDepth, 24); Carve2(ground);
            var lever = line[0] + Facing.North.Delta(); Carve2(lever);
            Inv.Add(ItemType.Lever, 1); Assert.IsNotNull(Yard.InstallLever(lever, Facing.South));
            var sb = new StringBuilder("[검증] 수레 설치 판정" + System.Environment.NewLine);
            string R(Vector3Int c) { Yard.CanInstallCart(c, out var r); return r ?? "ok"; }

            sb.AppendLine($"        인벤에 수레 없음, 레일 칸: 판정 {R(line[1])} / InstallCart={Yard.InstallCart(line[1])} (재고 없음)");
            bool noStock = !Yard.CartPlaced;
            Inv.Add(ItemType.Minecart, 1);
            sb.AppendLine($"        맨땅 {ground}: {R(ground)} / 레버 칸 {lever}: {R(lever)} / 레일 칸 {line[1]}: {R(line[1])}");
            string groundWhy = R(ground), leverWhy = R(lever), railWhy = R(line[1]);
            bool groundInstall = Yard.InstallCart(ground);
            bool railInstall = Yard.InstallCart(line[1]);
            var pos = bootstrap.Cart.transform.position;
            Rails.TryGet(line[1], out var piece);
            var expect = RailNetwork.CenterPoint(piece);
            bool onCell = Yard.CartRailCell(out var under);
            sb.AppendLine($"        맨땅 설치={groundInstall} / 레일 설치={railInstall} → 켜짐={bootstrap.Cart.gameObject.activeSelf}, 위치 {pos} (덱 중심 {expect}), 칸 {under}, 인벤 수레 {Inv.TotalCount(ItemType.Minecart)}");
            // 두 대째
            Inv.Add(ItemType.Minecart, 1);
            string second = R(line[2]);
            bool secondInstall = Yard.InstallCart(line[2]);
            sb.AppendLine($"        설치된 채 두 대째: {second} / InstallCart={secondInstall}, 인벤 수레 {Inv.TotalCount(ItemType.Minecart)}");
            Debug.Log(sb.ToString());

            Assert.IsTrue(noStock);
            Assert.AreEqual(MachineYard.CartRailOnlyReason, groundWhy); Assert.AreEqual(MachineYard.CartRailOnlyReason, leverWhy); Assert.AreEqual("ok", railWhy);
            Assert.IsFalse(groundInstall); Assert.IsTrue(railInstall);
            Assert.IsTrue(bootstrap.Cart.gameObject.activeSelf);
            Assert.Less(Vector3.Distance(pos, expect), 0.01f, "덱 중심에 정렬되지 않았다");
            Assert.IsTrue(onCell && under == line[1]);
            Assert.AreEqual(MachineYard.CartOnlyOneReason, second); Assert.IsFalse(secondInstall);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Minecart), "두 대째가 소비됐다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 철거하면_수레와_내용물이_인벤으로_오고_자리가_없으면_거부된다()
        {
            var line = Line(Cell(20, TestDepth, 30), Facing.East, 3);
            PlaceCartOn(line[1]);
            bootstrap.Cart.Inventory.Add(ItemType.CopperOre, 350);
            bootstrap.Cart.Inventory.Add(ItemType.GoldOre, 7);

            // 인벤 가득 → 거부, 아무것도 안 바뀐다
            for (int i = 0; i < Inv.SlotCount; i++) Inv.SetSlot(i, ItemType.IronOre, 100);
            bool fullOk = Yard.CanRemoveCart(out string fullWhy);
            bool fullRemove = Yard.RemoveCart();
            int cartAfterFull = bootstrap.Cart.Inventory.TotalCount();
            bool stillPlaced = Yard.CartPlaced;

            // 자리를 비우면 수레 1 + 구리 350 + 금 7 이 전부 온다
            Inv.Clear();
            bool removed = Yard.RemoveCart();
            Debug.Log($"[검증] 수레 철거\n" +
                      $"        인벤 가득: 판정 {fullOk} \"{fullWhy}\" / RemoveCart={fullRemove}, 수레 내용 {cartAfterFull}개 그대로, 설치 유지={stillPlaced}\n" +
                      $"        인벤 비움 뒤: RemoveCart={removed} → 인벤 수레 {Inv.TotalCount(ItemType.Minecart)} 구리 {Inv.TotalCount(ItemType.CopperOre)} 금 {Inv.TotalCount(ItemType.GoldOre)}, 수레 켜짐={bootstrap.Cart.gameObject.activeSelf}, 수레 내용 {bootstrap.Cart.Inventory.TotalCount()}");
            Assert.IsFalse(fullOk); Assert.IsFalse(fullRemove); Assert.AreEqual(357, cartAfterFull); Assert.IsTrue(stillPlaced);
            Assert.IsTrue(removed);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Minecart)); Assert.AreEqual(350, Inv.TotalCount(ItemType.CopperOre)); Assert.AreEqual(7, Inv.TotalCount(ItemType.GoldOre));
            Assert.IsFalse(bootstrap.Cart.gameObject.activeSelf); Assert.IsFalse(Yard.CartPlaced); Assert.AreEqual(0, bootstrap.Cart.Inventory.TotalCount());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 핫바에서_수레를_들고_레일_칸을_조준해_Q_하면_설치되고_철거_모드_좌클릭은_레일이_아니라_수레부터_걷는다()
        {
            var line = Line(Cell(20, TestDepth, 40), Facing.East, 4);
            Inv.SetSlot(0, ItemType.Minecart, 1); bootstrap.Hotbar.Select(0);
            var stand = line[1] + Facing.South.Delta() * 2; Carve2(stand); Carve2(line[1] + Facing.South.Delta());
            var ground = line[1] + Facing.South.Delta();
            Interactor.noticeHoldSeconds = 0.3f;   // 아래서 맨땅 Q 사유가 남는 시간을 실제로 기다려야 한다 — 짧게

            // 맨땅 조준: 고스트 빨강 + 사유
            AimRig.Stand(bootstrap, stand, Facing.North);
            AimRig.LookAtFloor(bootstrap, ground);
            Interactor.TryGetPlan(out var planGround);
            Interactor.UpdateGhost();
            bool ghostRed = Yard.Ghost.Visible && !Yard.Ghost.Allowed;
            string hintGround = Interactor.PlacementHint();
            Interactor.HandlePlace();
            bool placedOnGround = Yard.CartPlaced;

            // 레일 칸 조준: 고스트 초록, Q → 설치, 핫바 칸 0
            AimRig.LookAtFloor(bootstrap, line[1]);
            Interactor.TryGetPlan(out var planRail);
            Interactor.UpdateGhost();
            bool ghostGreen = Yard.Ghost.Visible && Yard.Ghost.Allowed;
            Rails.TryGet(line[1], out var ghostPiece);
            float ghostFootOff = Vector3.Distance(Yard.Ghost.Foot, RailNetwork.CenterPoint(ghostPiece));
            bool ghostCell = Yard.Ghost.Cell == line[1];
            string hintRail = Interactor.PlacementHint();
            Interactor.HandlePlace();
            bool placed = Yard.CartPlaced && Yard.CartRailCell(out var under) && under == line[1];
            int slotAfter = Inv.GetSlot(0).Count;
            // 설치된 채 같은 핫바 칸(회색 0)을 든 안내 — "상점에서 사라" 가 아니라 한 대 규칙 (상점은 "보유 중" 으로 거부한다)
            string hintPlaced = Interactor.PlacementHint();

            // 철거 모드에 들어가면 조준 안내가 "수레" 로 바뀐다(레일이 아니라) — 좌클릭이 실제로 건드릴 것과 같은 이름이어야 한다.
            // 맨땅 Q 실패("레일 위에만 놓을 수 있다")의 사유는 noticeHoldSeconds 동안 그대로 남는다 — 철거 모드에
            // 들어가도 예외가 아니다(다른 안내와 같은 규칙, UpdateBlockerNotice 의 explicitNoticeUntil). 위에서
            // 짧게 줄여 둔 시간만큼 실제로 기다려야 방금 만든 DemolitionStatus 를 UpdateBlockerNotice 가 보여준다.
            yield return new WaitForSecondsRealtime(0.4f);
            Interactor.ToggleDemolitionMode();
            Interactor.UpdateBlockerNotice();
            string demoStatusOnCart = bootstrap.Hud.BlockerText;
            bool foundCart = Interactor.TryGetRemovalTarget(out var demoTarget)
                             && demoTarget.Kind == ProjectMine.Player.SurfaceInteractor.RemovalKind.Cart;

            // 인벤 가득 + 좌클릭 → 거부, 수레·레일 둘 다 그대로 (예전 "홀드 프레임이 사유를 덮어쓴다" 버그는 이제 자리가 없다 —
            // 클릭은 한 번에 한 번뿐이라 "이어지는 홀드 프레임" 자체가 없다)
            for (int i = 0; i < Inv.SlotCount; i++) Inv.SetSlot(i, ItemType.IronOre, 100);
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();   // 좌클릭은 예약 — 1초 흔든 뒤에야 자리 없음 판정이 실행된다
            string fullNotice = bootstrap.Hud.BlockerText;
            bool refusedKept = Yard.CartPlaced && Rails.Has(line[1]);
            Inv.Clear(); Inv.SetSlot(0, ItemType.Minecart, 0);

            // 자리를 비우고 좌클릭 → 레일은 그대로, 수레(+내용물)만 인벤으로
            bootstrap.Cart.Inventory.Add(ItemType.IronOre, 3);
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();
            bool cartBack = !Yard.CartPlaced && Inv.TotalCount(ItemType.Minecart) == 1 && Inv.TotalCount(ItemType.IronOre) == 3;
            bool railKept = Rails.Has(line[1]);

            // 수레가 사라진 같은 자리를 다시 좌클릭(철거 모드는 그대로 켜 둔 채) → 이제는 레일이 걷힌다 — 조준이 그때그때 정한다
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();
            bool railGoneOnSecondClick = !Rails.Has(line[1]);

            Debug.Log($"[검증] 핫바 수레 Q / 철거 모드 좌클릭\n" +
                      $"        맨땅 조준: 고스트 빨강={ghostRed} 안내 \"{hintGround}\" 계획 사유 \"{planGround.Reason}\" → Q 설치={placedOnGround}\n" +
                      $"        레일 칸 조준: 고스트 초록={ghostGreen} (발 = 덱 중심 오차 {ghostFootOff:0.000}m, 칸 일치={ghostCell}) 안내 \"{hintRail}\" → Q 설치={placed}, 핫바 칸 1 → {slotAfter}\n" +
                      $"        설치된 채 회색 0 칸 안내: \"{hintPlaced}\"\n" +
                      $"        철거 모드 진입 시 상태: \"{demoStatusOnCart}\" (조준 대상 수레={foundCart})\n" +
                      $"        인벤 가득 + 좌클릭: 안내 \"{fullNotice}\", 수레·레일 유지={refusedKept}\n" +
                      $"        자리 비우고 좌클릭: 수레+철 3 인벤으로={cartBack}, 레일 유지={railKept} (레일이 먼저면 \"수레가 위에 있다\" 로 끝났다)\n" +
                      $"        같은 자리 다시 좌클릭: 레일 회수={railGoneOnSecondClick}");
            Assert.IsTrue(ghostRed); Assert.AreEqual(MachineYard.CartRailOnlyReason, planGround.Reason); Assert.IsFalse(placedOnGround);
            Assert.IsTrue(ghostGreen); StringAssert.Contains("광산수레", hintRail); StringAssert.Contains("[Q]", hintRail);
            Assert.Less(ghostFootOff, 0.01f, "수레 고스트가 덱 중심에 안 그려졌다"); Assert.IsTrue(ghostCell);
            Assert.IsTrue(placed); Assert.AreEqual(0, slotAfter);
            StringAssert.Contains(MachineYard.CartOnlyOneReason, hintPlaced); StringAssert.DoesNotContain("상점", hintPlaced);
            Assert.IsTrue(foundCart, "철거 모드 조준이 수레를 못 찾았다"); StringAssert.Contains("수레", demoStatusOnCart);
            Assert.AreEqual(ProjectMine.Player.SurfaceInteractor.FullInventoryReason, fullNotice);
            Assert.IsTrue(refusedKept);
            Assert.IsTrue(cartBack); Assert.IsTrue(railKept, "철거 모드 좌클릭이 수레 대신 레일을 뽑았다");
            Assert.IsTrue(railGoneOnSecondClick);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 레일_줄을_따라_서서_수레_몸통을_보고_X_하면_뒤_칸_레일이_아니라_수레가_걷힌다()
        {
            // 몸통엔 콜라이더가 없어 굴착 레이는 통과한다 — 2m 에서 몸통 한가운데를 보면 조준 칸은 수레 칸이 아니라 그 뒤 칸이다.
            // 칸만 비교하면 수레는 남고 뒤 레일이 뽑혀 사슬이 끊긴다. 레일 줄(x 축)을 따라 서서 본다 — 뒤에 벽이 없어 레이를 받아 줄 것이 없다.
            var line = Line(Cell(20, TestDepth, 46), Facing.East, 6);
            PlaceCartOn(line[3]);
            var stand = line[1];   // 수레에서 서쪽으로 2칸 (2m)
            AimRig.Stand(bootstrap, stand, Facing.East);
            AimRig.LookAt(bootstrap, bootstrap.Cart.transform.position + Vector3.up * Minecart.BodyOffsetY);
            bool aimOk = Interactor.TryGetAimCell(out var aim);
            bool hitsBody = Interactor.AimHitsCart();
            Inv.Clear();

            RemoveAimed();
            yield return AdvancePastDemolitionDelay();
            bool cartBack = !Yard.CartPlaced && Inv.TotalCount(ItemType.Minecart) == 1;
            int railsLeft = Rails.Count;

            // 3m 에서 봐도 같다 (조준 칸은 두 칸 뒤)
            PlaceCartOn(line[3]);
            AimRig.Stand(bootstrap, line[0], Facing.East);
            AimRig.LookAt(bootstrap, bootstrap.Cart.transform.position + Vector3.up * Minecart.BodyOffsetY);
            bool aimOk3 = Interactor.TryGetAimCell(out var aim3);
            bool railAtAim3 = Rails.Has(aim3);
            bool hitsBody3 = Interactor.AimHitsCart();
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();
            bool cartBack3 = !Yard.CartPlaced && Inv.TotalCount(ItemType.Minecart) == 1;
            int railsLeft3 = Rails.Count;

            // 수레가 없는 채 같은 시선 → 이제는 조준 칸(뒤 칸)의 레일이 걷힌다 — 몸통 판정이 수레가 있을 때만 끼어든다
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();
            bool railBehindGone = !Rails.Has(aim3);

            Debug.Log($"[검증] 수레 몸통 조준 X (레일 6칸, 수레 line[3]={line[3]})\n" +
                      $"        2m 에서 몸통 중심: 조준 칸 {aim} (수레 칸 아님={aim != line[3]}, 조준 됨={aimOk}), 몸통 통과={hitsBody} → 수레 인벤으로={cartBack}, 레일 {railsLeft}/6 그대로\n" +
                      $"        3m 에서 몸통 중심: 조준 칸 {aim3} (조준 됨={aimOk3}, 그 칸에 레일={railAtAim3}), 몸통 통과={hitsBody3} → 수레 인벤으로={cartBack3}, 레일 {railsLeft3}/6 그대로\n" +
                      $"        수레 없이 같은 시선 X: 조준 칸 레일 회수={railBehindGone} (레일 {Rails.Count}/6)");
            Assert.IsTrue(aimOk); Assert.AreNotEqual(line[3], aim, "무대: 2m 에서 몸통 중심을 보면 조준 칸이 뒤 칸이어야 재현이다");
            Assert.IsTrue(hitsBody); Assert.IsTrue(cartBack, "몸통을 보고 X 했는데 수레가 안 걷혔다"); Assert.AreEqual(6, railsLeft, "뒤 칸 레일이 뽑혔다");
            Assert.IsTrue(aimOk3 && railAtAim3 && aim3 != line[3], "무대: 3m 에서도 조준 칸은 수레 뒤 레일 칸이어야 한다");
            Assert.IsTrue(hitsBody3); Assert.IsTrue(cartBack3); Assert.AreEqual(6, railsLeft3, "뒤 칸 레일이 뽑혔다 (3m)");
            Assert.IsTrue(railBehindGone); Assert.AreEqual(5, Rails.Count);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 수레_몸통_뒤_칸에_벨트가_있어도_X는_벨트가_아니라_수레를_걷는다()
        {
            // 레일 끝 칸에 수레, 그 뒤(조준 칸)부터 벨트 — SPEC 14 의 벨트 → 적재장 → 수레 배치에서 흔한 모양.
            // 벨트 분기가 수레 분기보다 먼저면 보지도 않은 벨트(실린 광석 포함)가 걷히고 수레는 남는다.
            var line = Line(Cell(20, TestDepth, 50), Facing.East, 4);
            PlaceCartOn(line[3]);
            var beltA = line[3] + Facing.East.Delta(); var beltB = beltA + Facing.East.Delta();
            Carve2(beltA); Carve2(beltB); World.FlushDirtyChunks();
            Assert.GreaterOrEqual(Yard.Conveyors.Place(beltA, ConveyorKind.Straight, Facing.East, true), 0, "무대: 벨트 A");
            Assert.GreaterOrEqual(Yard.Conveyors.Place(beltB, ConveyorKind.Straight, Facing.East, true), 0, "무대: 벨트 B");
            AimRig.Stand(bootstrap, line[1], Facing.East);
            AimRig.LookAt(bootstrap, bootstrap.Cart.transform.position + Vector3.up * Minecart.BodyOffsetY);
            Interactor.TryGetAimCell(out var aim);
            bool aimIsBelt = Yard.Conveyors.Has(aim);
            Inv.Clear();

            RemoveAimed();
            yield return AdvancePastDemolitionDelay();
            bool cartBack = !Yard.CartPlaced && Inv.TotalCount(ItemType.Minecart) == 1;
            bool beltsKept = Yard.Conveyors.Has(beltA) && Yard.Conveyors.Has(beltB);

            Debug.Log($"[검증] 수레 몸통 뒤 벨트 — 조준 칸 {aim} 에 벨트={aimIsBelt} → X: 수레 인벤으로={cartBack}, 벨트 둘 유지={beltsKept} (인벤 벨트 {Inv.TotalCount(ItemType.ConveyorStraight)})");
            Assert.IsTrue(aimIsBelt, "무대: 몸통 뒤 조준 칸에 벨트가 있어야 재현이다");
            Assert.IsTrue(cartBack, "벨트가 먼저 잡혀 수레가 안 걷혔다"); Assert.IsTrue(beltsKept, "보지도 않은 벨트가 걷혔다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 설치된_수레_옆에서_E는_수레_인벤을_열고_걷어낸_자리나_3m_밖에서는_안_연다()
        {
            var line = Line(Cell(20, TestDepth, 56), Facing.East, 3);
            PlaceCartOn(line[1]);
            var near = line[1] + Facing.South.Delta(); Carve2(near);
            var far = line[1] + Facing.South.Delta() * 4; Carve2(far);
            World.FlushDirtyChunks();
            var view = bootstrap.CartView;

            AimRig.Stand(bootstrap, near, Facing.North);
            bool inRange = bootstrap.Cart.InRange(bootstrap.PlayerController.transform.position);
            Interactor.HandleInteract(); yield return null;
            bool opened = view.IsOpen;
            Interactor.HandleInteract(); yield return null;   // 다시 E → 닫힌다
            bool closed = !view.IsOpen;
            bootstrap.PlayerController.enabled = false;        // 게이트가 모달을 닫으며 켠다 — 켜진 채 위치를 대입하면 CC 가 되돌린다

            AimRig.Stand(bootstrap, far, Facing.North);
            bool farInRange = bootstrap.Cart.InRange(bootstrap.PlayerController.transform.position);
            Interactor.HandleInteract(); yield return null;
            bool openedFar = view.IsOpen;

            AimRig.Stand(bootstrap, near, Facing.North);
            Assert.IsTrue(Yard.RemoveCart());                  // 걷어내면 인벤에 든 수레 — 마지막 자리에서 E 해도 빈 창이 열리면 안 된다
            Interactor.HandleInteract(); yield return null;
            bool openedAfterRemove = view.IsOpen;

            Debug.Log($"[검증] 수레 인벤 E\n" +
                      $"        옆(1m, 3m 안={inRange}): E → 열림={opened} / 다시 E → 닫힘={closed}\n" +
                      $"        4m 밖(3m 안={farInRange}): E → 열림={openedFar}\n" +
                      $"        걷어낸 뒤 같은 자리: E → 열림={openedAfterRemove}");
            Assert.IsTrue(inRange && opened, "설치된 수레 옆에서 E 가 수레 인벤을 안 열었다"); Assert.IsTrue(closed);
            Assert.IsFalse(farInRange); Assert.IsFalse(openedFar, "3m 밖에서 수레 인벤이 열렸다");
            Assert.IsFalse(openedAfterRemove, "걷어낸 수레의 빈 인벤이 열렸다");
        }

        [UnityTest]
        public IEnumerator 수레가_선_레일_칸은_지지를_잃어도_스윕이_걷어내지_않고_걷어낸_뒤에야_회수된다()
        {
            var line = Line(Cell(20, TestDepth, 62), Facing.East, 3);
            PlaceCartOn(line[1]);
            bootstrap.Cart.Inventory.Add(ItemType.IronOre, 50);
            Inv.Clear();                                     // 회수 자리 있음 — keep 이 없으면 실제로 걷힌다
            var under = line[1] + Vector3Int.down;
            World.SetBlock(under.x, under.y, under.z, BlockType.Air); World.FlushDirtyChunks();
            int swept = Yard.SweepRailSupports();
            bool railKept = Rails.Has(line[1]);
            bool onRail = Yard.CartRailCell(out var cell) && cell == line[1];
            var save = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, Yard, bootstrap.Hotbar);
            bool placedInFile = File.ReadAllText(savePath).Contains("\"placed\": true");
            // 수레를 걷으면 다음 스윕이 그 레일을 회수한다
            Assert.IsTrue(Yard.RemoveCart());
            int sweptAfter = Yard.SweepRailSupports();
            Debug.Log($"[검증] 수레 칸 지지 소실 — 아래 블록을 팜: 스윕 회수 {swept}개, 레일 유지={railKept}, 수레 레일 위={onRail}, 세이브 placed={placedInFile} (수레 내용 50개가 파일에 남는다)\n" +
                      $"        수레를 걷은 뒤 스윕: 회수 {sweptAfter}개, 레일 {Rails.Has(line[1])}, 인벤 레일 {Inv.TotalCount(ItemType.Rail)} 철 {Inv.TotalCount(ItemType.IronOre)}");
            Assert.AreEqual(0, swept); Assert.IsTrue(railKept, "수레가 선 레일이 스윕에 걷혔다 — 수레가 레일 없이 뜬다"); Assert.IsTrue(onRail);
            Assert.IsTrue(save.Ok && placedInFile, "지지를 잃은 수레 칸이 세이브에서 빠졌다 (내용물이 사라진다)");
            Assert.AreEqual(1, sweptAfter); Assert.IsFalse(Rails.Has(line[1])); Assert.AreEqual(50, Inv.TotalCount(ItemType.IronOre));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 입구_경사로_표면_칸에는_위_공기_칸을_조준해도_표면_키로_설치되고_세이브를_왕복한다()
        {
            int z = (int)SurfaceWorld.LaneZ;
            LegacyStaging.CarveEntranceRampCells(bootstrap.World);   // B-1: 새 지형 트렌치의 칸 판정을 옛 블록 세계처럼 (LegacyStaging 주석)
            for (int x = 2; x < 5; x++) Assert.IsTrue(Rails.Place(RailNetwork.SurfaceRampCell(x, z), RailKind.Flat, Facing.East));
            var key = RailNetwork.SurfaceRampCell(3, z);
            var air = new Vector3Int(3, 0, z);               // 표면 위 공기 칸 — 조준 레이가 주는 칸은 표면 키지만, 어느 쪽으로 물어도 같아야 한다
            Assert.IsTrue(RailNetwork.IsSurfaceRampZone(air) && air != key);
            bool okAir = Yard.CanInstallCart(air, out var whyAir);
            Inv.Add(ItemType.Minecart, 1);
            Assert.IsTrue(Yard.InstallCart(air), whyAir);
            Rails.TryGet(key, out var piece);
            float off = Vector3.Distance(bootstrap.Cart.transform.position, RailNetwork.CenterPoint(piece));
            bool onKey = Yard.CartRailCell(out var cell) && cell == key;
            bootstrap.Cart.Inventory.Add(ItemType.GoldOre, 9);

            var save = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, Yard, bootstrap.Hotbar);
            string json = File.ReadAllText(savePath);
            Assert.IsTrue(Yard.RemoveCart());
            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, Yard, bootstrap.Hotbar);
            yield return null;
            bool restored = Yard.CartPlaced && Yard.CartRailCell(out var after) && after == key;
            float offAfter = Vector3.Distance(bootstrap.Cart.transform.position, RailNetwork.CenterPoint(piece));

            Debug.Log($"[검증] 입구 경사로 수레 — 공기 칸 {air} 판정 {(okAir ? "ok" : whyAir)} → 설치 칸 {cell} (키 {key}), 덱 중심 오차 {off:0.000}m\n" +
                      $"        세이브 셀 (x {json.Contains($"\"cellX\": {key.x}")}, y {json.Contains($"\"cellY\": {key.y}")}) → 로드 {load.Ok}: 설치={restored}, 오차 {offAfter:0.000}m, 금 {bootstrap.Cart.Inventory.TotalCount(ItemType.GoldOre)}");
            Assert.IsTrue(okAir); Assert.IsTrue(onKey); Assert.Less(off, 0.01f);
            Assert.IsTrue(save.Ok && load.Ok); Assert.IsTrue(restored, "경사로 표면 키로 복원되지 않았다"); Assert.Less(offAfter, 0.01f);
            Assert.AreEqual(9, bootstrap.Cart.Inventory.TotalCount(ItemType.GoldOre));
        }

        // --- 인벤 이동 (유지) ---

        [UnityTest]
        public IEnumerator 인벤과_수레_사이_아이템_이동이_정확하다()
        {
            var line = Line(Cell(20, TestDepth, 20), Facing.East, 2);
            PlaceCartOn(line[0]);
            var inv = bootstrap.Inventory;
            var cart = bootstrap.Cart.Inventory;

            inv.Add(ItemType.CopperOre, 250);
            inv.Add(ItemType.GoldOre, 7);

            int movedOne = InventoryTransfer.Move(inv, cart, ItemType.CopperOre, 1);
            int movedAll = InventoryTransfer.MoveAll(inv, cart, ItemType.GoldOre);
            yield return null;

            Debug.Log($"[검증] 아이템 이동 (개당 / 전부)\n" +
                      $"        구리 1개 넣기 → 이동 {movedOne}, 내 {inv.TotalCount(ItemType.CopperOre)} / 수레 {cart.TotalCount(ItemType.CopperOre)}\n" +
                      $"        금 전부 넣기 → 이동 {movedAll}, 내 {inv.TotalCount(ItemType.GoldOre)} / 수레 {cart.TotalCount(ItemType.GoldOre)}");

            Assert.AreEqual(1, movedOne);
            Assert.AreEqual(249, inv.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(1, cart.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(7, movedAll);
            Assert.AreEqual(0, inv.TotalCount(ItemType.GoldOre));
            Assert.AreEqual(7, cart.TotalCount(ItemType.GoldOre));

            int back = InventoryTransfer.MoveAll(cart, inv, ItemType.CopperOre);
            Assert.AreEqual(1, back);
            Assert.AreEqual(250, inv.TotalCount(ItemType.CopperOre));
        }

        [UnityTest]
        public IEnumerator 수레가_가득_차면_넣은_만큼만_빠진다()
        {
            var inv = bootstrap.Inventory;
            var cart = bootstrap.Cart.Inventory;

            cart.Add(ItemType.IronOre, cart.Capacity);
            inv.Add(ItemType.CopperOre, 500);

            int moved = InventoryTransfer.MoveAll(inv, cart, ItemType.CopperOre);
            yield return null;

            Debug.Log($"[검증] 가득 찬 수레에 넣기 — 수레 {cart.TotalCount()}/{cart.Capacity}개\n" +
                      $"        옮긴 개수 {moved}, 내 인벤에 남은 구리 {inv.TotalCount(ItemType.CopperOre)}\n" +
                      $"        (먼저 빼고 나중에 넣으면 여기서 500개가 증발한다)");

            Assert.AreEqual(0, moved, "자리가 없는데 옮겨졌다");
            Assert.AreEqual(500, inv.TotalCount(ItemType.CopperOre), "아이템이 증발했다");
            Assert.AreEqual(cart.Capacity, cart.TotalCount());
        }

        // --- 상점 ---

        [UnityTest]
        public IEnumerator 상점_앞_레일에_설치한_수레의_아이템도_판매된다()
        {
            var inv = bootstrap.Inventory;
            var cart = bootstrap.Cart;
            var shop = bootstrap.Shop;
            int z = (int)SurfaceWorld.LaneZ;
            // 문(x -66) 앞 2m 레일 두 칸 / 멀리(입구 쪽) 레일 두 칸
            var near = new List<Vector3Int> { new Vector3Int(-64, 0, z), new Vector3Int(-63, 0, z) };
            var far = new List<Vector3Int> { new Vector3Int(-20, 0, z), new Vector3Int(-19, 0, z) };
            foreach (var c in near) Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East));
            foreach (var c in far) Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East));

            inv.Add(ItemType.CopperOre, 10);
            PlaceCartOn(far[0]);
            cart.Inventory.Add(ItemType.CopperOre, 30);
            cart.Inventory.Add(ItemType.IronOre, 4);
            yield return null;
            int farCount = shop.CountAvailable(ItemType.CopperOre);

            // 상점 앞으로 옮긴다 — 철거하면 내용물이 인벤으로 오므로, 옮긴 뒤 다시 싣는다
            Assert.IsTrue(Yard.RemoveCart());
            Assert.IsTrue(Yard.InstallCart(near[0]));
            InventoryTransfer.MoveAll(inv, cart.Inventory, ItemType.IronOre);
            InventoryTransfer.Move(inv, cart.Inventory, ItemType.CopperOre, 30);
            yield return null;
            int nearCount = shop.CountAvailable(ItemType.CopperOre);

            int expected = (10 + 30) * PriceTable.SellPrice(ItemType.CopperOre)
                         + 4 * PriceTable.SellPrice(ItemType.IronOre);
            int before = bootstrap.Finances.Money;
            int payout = shop.SellEverything();

            Debug.Log($"[검증] 상점 앞 수레 포함 판매\n" +
                      $"        수레가 멀리(x -20)일 때 구리 {farCount}개 / 문 앞 레일(x -64)일 때 {nearCount}개\n" +
                      $"        내 10 + 수레 30 구리, 수레 4 철 → 판매액 {payout:N0} (기대 {expected:N0}), 소지금 {before:N0} → {bootstrap.Finances.Money:N0}\n" +
                      $"        판매 후 내 인벤 광석 {inv.TotalCount(ItemType.CopperOre) + inv.TotalCount(ItemType.IronOre)}개 / 수레 {cart.Inventory.TotalCount()}개 (인벤엔 수레 아이템 {inv.TotalCount(ItemType.Minecart)})");

            Assert.AreEqual(10, farCount, "수레가 먼데 판매 대상에 들어갔다");
            Assert.AreEqual(40, nearCount, "상점 앞 수레가 판매 대상에 안 들어갔다");
            Assert.AreEqual(expected, payout, "판매 금액이 맞지 않다");
            Assert.AreEqual(before + expected, bootstrap.Finances.Money);
            Assert.AreEqual(0, cart.Inventory.TotalCount(), "수레가 안 비었다");
        }

        [UnityTest]
        public IEnumerator 수레를_상점에서_사면_인벤에_들어오고_인벤에_있거나_설치돼_있으면_더_못_산다()
        {
            var shop = bootstrap.Shop;
            var good = new ShopGood(ShopGoodKind.Minecart);
            bool noMoney = shop.CanBuy(good);
            bootstrap.Finances.Earn(PriceTable.MinecartPrice * 2);
            bool bought = shop.Buy(good);
            int inInv = Inv.TotalCount(ItemType.Minecart);
            bool shown = bootstrap.Cart.gameObject.activeSelf;
            bool secondWhileInInv = shop.CanBuy(good); string whyInv = shop.BuyBlockReason(good);
            bool sellWhileInInv = shop.CanSell(good);

            var line = Line(Cell(20, TestDepth, 20), Facing.East, 2);
            Assert.IsTrue(Yard.InstallCart(line[0]));
            bool secondWhilePlaced = shop.CanBuy(good); string whyPlaced = shop.BuyBlockReason(good);
            bool sellWhilePlaced = shop.CanSell(good);
            int soldWhilePlaced = shop.Sell(good);

            Assert.IsTrue(Yard.RemoveCart());
            bool sellAfterRemove = shop.CanSell(good);
            int resale = shop.Sell(good);

            Debug.Log($"[검증] 광산수레 구매 — 가격 {PriceTable.MinecartPrice:N0}\n" +
                      $"        돈 없음: 살 수 있음={noMoney} → 800 벌고 구매={bought}, 인벤 수레 {inInv}, 씬에 표시={shown} (설치 전엔 안 보여야), 소지금 {PriceTable.MinecartPrice * 2 - PriceTable.MinecartPrice}\n" +
                      $"        인벤에 있을 때 두 대째: {secondWhileInInv} \"{whyInv}\" / 판매 가능={sellWhileInInv}\n" +
                      $"        설치한 뒤 두 대째: {secondWhilePlaced} \"{whyPlaced}\" / 판매 가능={sellWhilePlaced}, 팔기 시도={soldWhilePlaced}원 (설치된 수레는 못 판다)\n" +
                      $"        철거 뒤 판매 가능={sellAfterRemove} → 판매 {resale}원 (70% = {good.Resale}), 인벤 수레 {Inv.TotalCount(ItemType.Minecart)}");
            Assert.IsFalse(noMoney); Assert.IsTrue(bought); Assert.AreEqual(1, inInv); Assert.IsFalse(shown);
            Assert.IsFalse(secondWhileInInv); Assert.AreEqual("보유 중", whyInv); Assert.IsTrue(sellWhileInInv);
            Assert.IsFalse(secondWhilePlaced); Assert.AreEqual("보유 중", whyPlaced); Assert.IsFalse(sellWhilePlaced); Assert.AreEqual(0, soldWhilePlaced);
            Assert.IsTrue(sellAfterRemove); Assert.AreEqual(good.Resale, resale); Assert.AreEqual(0, Inv.TotalCount(ItemType.Minecart));
            yield return null;
        }

        // --- 세이브 ---

        [UnityTest]
        public IEnumerator 세이브가_설치_상태와_인벤_상태를_왕복하고_설치_수레는_그_칸에_정렬돼_돌아온다()
        {
            var line = Line(Cell(20, TestDepth, 20), Facing.East, 3);
            PlaceCartOn(line[2]);
            var cart = bootstrap.Cart;
            cart.Inventory.Add(ItemType.CopperOre, 640);
            cart.Inventory.Add(ItemType.GoldOre, 13);
            string cartBefore = cart.Inventory.ToString();
            var save = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, cart, Yard, bootstrap.Hotbar);
            Assert.IsTrue(save.Ok, save.Message);
            string json = File.ReadAllText(savePath);

            // 전부 다르게: 철거해 인벤으로, 내용물 바꿈
            Assert.IsTrue(Yard.RemoveCart());
            Inv.Clear(); Inv.Add(ItemType.IronOre, 99);
            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, cart, Yard, bootstrap.Hotbar);
            yield return null;
            bool placed = Yard.CartPlaced && Yard.CartRailCell(out var under) && under == line[2];
            Rails.TryGet(line[2], out var piece);
            float off = Vector3.Distance(cart.transform.position, RailNetwork.CenterPoint(piece));
            string restoredInv = cart.Inventory.ToString();
            int invCarts = Inv.TotalCount(ItemType.Minecart);

            // 인벤 상태: 철거해 인벤에 든 채 저장 → 설치한 뒤 로드 → 다시 인벤
            Assert.IsTrue(Yard.RemoveCart());
            var save2 = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform,
                                        bootstrap.PlayerController, bootstrap.Inventory,
                                        bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                        savePath, cart, Yard, bootstrap.Hotbar);
            string json2 = File.ReadAllText(savePath);
            Assert.IsTrue(Yard.InstallCart(line[0]));
            var load2 = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform,
                                        bootstrap.PlayerController, bootstrap.Inventory,
                                        bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                        savePath, cart, Yard, bootstrap.Hotbar);
            yield return null;

            Debug.Log($"[검증] 수레 세이브 왕복 (파일 버전 {SaveFormat.CurrentVersion})\n" +
                      $"        설치 상태: 파일 placed={json.Contains("\"placed\": true")} 칸 {line[2]} → 복원 설치={placed}, 덱 중심 오차 {off:0.000}m, 인벤 수레 {invCarts}\n" +
                      $"           내용 저장 {cartBefore}\n           내용 복원 {restoredInv}\n" +
                      $"        인벤 상태: 파일 placed={json2.Contains("\"placed\": true")} → 설치해 두고 로드 → 설치={Yard.CartPlaced}, 씬 표시={cart.gameObject.activeSelf}, 인벤 수레 {Inv.TotalCount(ItemType.Minecart)}, 수레 내용 {cart.Inventory.TotalCount()}");
            Assert.IsTrue(load.Ok, load.Message); Assert.IsTrue(placed); Assert.Less(off, 0.01f);
            Assert.AreEqual(cartBefore, restoredInv); Assert.AreEqual(0, invCarts);
            Assert.IsTrue(save2.Ok); Assert.IsTrue(load2.Ok, load2.Message);
            Assert.IsFalse(Yard.CartPlaced); Assert.IsFalse(cart.gameObject.activeSelf); Assert.AreEqual(1, Inv.TotalCount(ItemType.Minecart)); Assert.AreEqual(0, cart.Inventory.TotalCount());
        }

        [UnityTest]
        public IEnumerator 설치_칸에_레일이_없는_손상_파일은_수레와_내용물을_인벤으로_돌린다()
        {
            var line = Line(Cell(20, TestDepth, 20), Facing.East, 2);
            PlaceCartOn(line[1]);
            bootstrap.Cart.Inventory.Add(ItemType.GoldOre, 5);
            var save = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard, bootstrap.Hotbar);
            Assert.IsTrue(save.Ok);
            // 파일에서 레일을 전부 지운다
            string json = File.ReadAllText(savePath);
            int a = json.IndexOf("\"rails\": [");
            int b = json.IndexOf("]", a);
            json = json.Substring(0, a) + "\"rails\": [" + json.Substring(b);
            File.WriteAllText(savePath, json);
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("레일이 없다"));
            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard, bootstrap.Hotbar);
            yield return null;
            Debug.Log($"[검증] 손상 파일(설치 칸에 레일 없음) — 로드 {load.Ok}: 설치={Yard.CartPlaced}, 인벤 수레 {Inv.TotalCount(ItemType.Minecart)} 금 {Inv.TotalCount(ItemType.GoldOre)}, 레일 {Rails.Count}개");
            Assert.IsTrue(load.Ok); Assert.IsFalse(Yard.CartPlaced);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Minecart)); Assert.AreEqual(5, Inv.TotalCount(ItemType.GoldOre));
        }

        [UnityTest]
        public IEnumerator 손상_파일_복구에서_인벤에_자리가_모자라면_사라진_개수를_경고에_남긴다()
        {
            var line = Line(Cell(20, TestDepth, 20), Facing.East, 2);
            PlaceCartOn(line[1]);
            Inv.Clear();
            bootstrap.Cart.Inventory.Add(ItemType.CopperOre, bootstrap.Cart.Inventory.Capacity);   // 2,000 > 인벤 1,800 - 수레 한 칸
            var save = SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, Yard, bootstrap.Hotbar);
            Assert.IsTrue(save.Ok);
            string json = File.ReadAllText(savePath);
            int a = json.IndexOf("\"rails\": [");
            int b = json.IndexOf("]", a);
            File.WriteAllText(savePath, json.Substring(0, a) + "\"rails\": [" + json.Substring(b));
            int expectLost = Inventory.MinecartSlotCount * Inventory.StackSize - (Inventory.PlayerSlotCount - 1) * Inventory.StackSize;   // 2000 - 1700
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex($"{expectLost}개는 사라졌다"));
            var load = SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, Yard, bootstrap.Hotbar);
            yield return null;
            Debug.Log($"[검증] 손상 파일 + 자리 모자람 — 로드 {load.Ok}: 인벤 수레 {Inv.TotalCount(ItemType.Minecart)} 구리 {Inv.TotalCount(ItemType.CopperOre)} (2,000 중, 사라짐 {expectLost} 을 경고로 남김)");
            Assert.IsTrue(load.Ok); Assert.AreEqual(1, Inv.TotalCount(ItemType.Minecart));
            Assert.AreEqual((Inventory.PlayerSlotCount - 1) * Inventory.StackSize, Inv.TotalCount(ItemType.CopperOre));
        }

        // --- UI (유지) ---

        [UnityTest]
        public IEnumerator 수레_UI_버튼을_실제로_클릭하면_아이템이_옮겨진다()
        {
            Assert.IsTrue(EventSystem.current != null, "씬에 EventSystem 이 없다");

            var inv = bootstrap.Inventory;
            var cart = bootstrap.Cart.Inventory;
            var view = bootstrap.CartView;

            inv.Add(ItemType.CopperOre, 120);
            cart.Add(ItemType.GoldOre, 5);
            view.Open();
            yield return null;

            Click(view.PutOneButton(ItemType.CopperOre));
            yield return null;
            int afterPutOne = cart.TotalCount(ItemType.CopperOre);

            Click(view.PutAllButton(ItemType.CopperOre));
            yield return null;
            int afterPutAll = cart.TotalCount(ItemType.CopperOre);

            Click(view.TakeOneButton(ItemType.GoldOre));
            yield return null;
            int afterTakeOne = inv.TotalCount(ItemType.GoldOre);

            Click(view.TakeAllButton(ItemType.GoldOre));
            yield return null;

            Debug.Log($"[검증] 수레 UI 버튼 실제 클릭\n" +
                      $"        {StorageView.PutOneLabel} 구리: 수레 0 → {afterPutOne}\n" +
                      $"        {StorageView.PutAllLabel} 구리: 수레 {afterPutOne} → {afterPutAll} (내 인벤 {inv.TotalCount(ItemType.CopperOre)})\n" +
                      $"        {StorageView.TakeOneLabel} 금: 내 0 → {afterTakeOne}\n" +
                      $"        {StorageView.TakeAllLabel} 금: 내 {inv.TotalCount(ItemType.GoldOre)} (수레 {cart.TotalCount(ItemType.GoldOre)})\n" +
                      $"        표시: \"{view.RowText(ItemType.CopperOre)}\"");

            Assert.AreEqual(1, afterPutOne, ">1 버튼이 1개를 안 옮겼다");
            Assert.AreEqual(120, afterPutAll, ">> 버튼이 전부 안 옮겼다");
            Assert.AreEqual(0, inv.TotalCount(ItemType.CopperOre));
            Assert.AreEqual(1, afterTakeOne, "1< 버튼이 1개를 안 꺼냈다");
            Assert.AreEqual(5, inv.TotalCount(ItemType.GoldOre), "<< 버튼이 전부 안 꺼냈다");
            Assert.AreEqual(0, cart.TotalCount(ItemType.GoldOre));
        }

        [UnityTest]
        public IEnumerator 수레_UI_가_화면_레이캐스트로_눌린다()
        {
            var view = bootstrap.CartView;
            bootstrap.Inventory.Add(ItemType.CopperOre, 10);
            view.Open();
            yield return null;
            yield return null;

            var button = view.PutAllButton(ItemType.CopperOre);
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, button.transform.position);
            var data = new PointerEventData(EventSystem.current) { position = screen };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);

            Debug.Log($"[검증] 수레 UI 레이캐스트 — 좌표 {screen}, 결과 {hits.Count}건 " +
                      $"(화면 {Screen.width}x{Screen.height})\n" +
                      string.Join("\n", hits.ConvertAll(h => $"        {h.gameObject.name} (정렬 {h.sortingOrder})")));

            Assert.Greater(hits.Count, 0, "수레 UI 버튼에 레이캐스트가 안 닿는다");
            Assert.IsTrue(hits[0].gameObject == button.gameObject
                          || hits[0].gameObject.transform.IsChildOf(button.transform),
                          $"맨 위에 잡힌 것이 그 버튼이 아니다: {hits[0].gameObject.name}");
        }

        // --- 도우미 ---

        static void Click(UnityEngine.UI.Button button)
        {
            ExecuteEvents.Execute(button.gameObject,
                                  new PointerEventData(EventSystem.current),
                                  ExecuteEvents.pointerClickHandler);
        }
    }
}
