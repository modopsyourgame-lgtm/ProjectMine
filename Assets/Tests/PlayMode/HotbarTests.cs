using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 핫바 / TAB 인벤 / 설치 고스트.
    ///
    /// 핵심 불변식 하나: **핫바에 든 것이 곧 설치되는 것이다.**
    /// 예전에는 조준 문맥이 정했다(광맥을 보면 추출기). 그러면 화면 하단에 컨베이어가
    /// 하이라이트돼 있는데 광맥 앞에서 Q 를 누르면 추출기가 나가서, 핫바가 거짓말을 한다.
    ///
    /// 핫바는 인벤 칸 0~8 이다. 칸에 실제 아이템이 들어 있고 개수는 그 칸의 개수다.
    /// </summary>
    public class HotbarTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        Hotbar Bar => bootstrap.Hotbar;
        Inventory Inv => bootstrap.Inventory;
        MachineYard Yard => bootstrap.Yard;
        VoxelWorld World => bootstrap.World;
        ProjectMine.Player.SurfaceInteractor Interactor => bootstrap.Interactor;

        const int TestDepth = 6;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            savePath = Path.Combine(Path.GetTempPath(),
                                    $"projectmine-hotbar-{Random.Range(100000, 999999)}.json");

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
            if (savePath != null && File.Exists(savePath)) File.Delete(savePath);
            yield return null;
        }

        Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);

        /// <summary>설치는 조준 칸에 된다. cell 을 내려다보는 자리에 선다 (AimRig).</summary>
        void StandAt(Vector3Int cell, Facing looking) => AimRig.AimAtFloor(bootstrap, cell, looking);

        /// <summary>핫바 칸에 아이템을 넣고 고른다. 100 을 넘는 개수는 다음 칸으로 흘러간다.</summary>
        void Hold(int slot, ItemType type, int count)
        {
            Inv.SetSlot(slot, type, Mathf.Min(count, Inventory.StackSize));
            if (count > Inventory.StackSize) Inv.Add(type, count - Inventory.StackSize);
            Bar.Select(slot);
        }

        static string NameOf(Inventory.Slot slot) => slot.IsEmpty ? "빈 칸" : ItemDatabase.DisplayName(slot.Type);

        // ── 1. 선택 ──────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 숫자키로_핫바_칸이_바뀐다()
        {
            var view = bootstrap.HotbarView;
            var sb = new StringBuilder("[검증] 숫자키 선택" + System.Environment.NewLine);
            sb.AppendLine($"        새 게임: {Bar} (전부 빈 칸)");
            sb.AppendLine("        키   고른 칸   내용             하이라이트");

            foreach (int key in new[] { 3, 6, 9, 1 })
            {
                Assert.IsTrue(Interactor.SelectHotbar(key - 1) || Bar.SelectedIndex == key - 1,
                              $"{key} 번을 못 골랐다");
                yield return null;

                sb.AppendLine($"        {key}    {Bar.SelectedIndex + 1}번      " +
                              $"{NameOf(Bar.Current),-14}   {view.IsHighlighted(key - 1)}");

                Assert.AreEqual(key - 1, Bar.SelectedIndex);
                Assert.IsTrue(view.IsHighlighted(key - 1), $"{key} 번 칸이 하이라이트되지 않았다");
                for (int i = 0; i < Hotbar.SlotCount; i++)
                    if (i != key - 1)
                        Assert.IsFalse(view.IsHighlighted(i), $"{i + 1} 번이 같이 하이라이트됐다");
            }

            // 휠은 끝에서 반대편으로 돈다
            Bar.Select(0);
            Bar.Step(-1);
            int wrapped = Bar.SelectedIndex;
            Bar.Step(1);
            sb.AppendLine($"        휠  1번에서 왼쪽 → {wrapped + 1}번 (끝에서 돈다), 다시 오른쪽 → {Bar.SelectedIndex + 1}번");
            Debug.Log(sb.ToString());

            Assert.AreEqual(Hotbar.SlotCount - 1, wrapped, "휠이 끝에서 안 돌았다");
            Assert.AreEqual(0, Bar.SelectedIndex);
        }

        // ── 2. 핫바에 든 것이 설치된다 ───────────────────────────────────────

        [UnityTest]
        public IEnumerator 핫바에_든_것이_실제로_설치된다()
        {
            Hold(0, ItemType.ConveyorStraight, 5);
            Inv.SetSlot(1, ItemType.StorageBox, 5);
            Inv.SetSlot(2, ItemType.CopperOre, 5);

            var here = Cell(30, TestDepth, 30);
            var front = here + Facing.North.Delta();
            StandAt(here, Facing.North);
            CellStage.ClearCell(World, front);   // 상자를 놓을 다음 칸

            var sb = new StringBuilder("[검증] 핫바에 든 것 == 설치되는 것" + System.Environment.NewLine);
            sb.AppendLine("        고른 것          Q 를 누른 결과");

            // (1) 컨베이어
            Bar.Select(0);
            Interactor.HandlePlace();
            bool beltPlaced = Yard.Conveyors.Has(here);
            sb.AppendLine($"        {NameOf(Bar.Current),-14}   조준 칸에 벨트={beltPlaced}, 상자={Yard.BoxCount}대, 1번 칸 {Inv.GetSlot(0).Count}개");
            Assert.IsTrue(beltPlaced, "컨베이어를 골랐는데 벨트가 안 깔렸다");
            Assert.AreEqual(0, Yard.BoxCount);
            Assert.AreEqual(4, Inv.GetSlot(0).Count, "고른 칸에서 하나가 안 빠졌다");

            // (2) 상자 — 벨트가 깔린 칸 다음 칸을 조준한다
            AimRig.LookAtFloor(bootstrap, front);
            Bar.Select(1);
            Interactor.HandlePlace();
            sb.AppendLine($"        {NameOf(Bar.Current),-14}   상자={Yard.BoxCount}개, 벨트={Yard.Conveyors.Count}개, 2번 칸 {Inv.GetSlot(1).Count}개");
            Assert.AreEqual(1, Yard.BoxCount, "상자를 골랐는데 안 놓였다");
            Assert.AreEqual(4, Inv.GetSlot(1).Count);

            // (3) 광석 칸 — 설치할 수 없는 것을 고르면 아무 일도 없어야 한다
            Bar.Select(2);
            int beltsBefore = Yard.Conveyors.Count;
            int boxesBefore = Yard.BoxCount;
            Interactor.HandlePlace();
            sb.AppendLine($"        {NameOf(Bar.Current),-14}   벨트 {beltsBefore}→{Yard.Conveyors.Count}, " +
                          $"상자 {boxesBefore}→{Yard.BoxCount} (아무 일도 없어야 한다)");
            Debug.Log(sb.ToString());

            Assert.AreEqual(beltsBefore, Yard.Conveyors.Count, "광석을 골랐는데 뭔가 설치됐다");
            Assert.AreEqual(boxesBefore, Yard.BoxCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 광맥_앞에서도_핫바가_이긴다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type));
            Inv.SetSlot(0, ItemType.ConveyorStraight, 1);
            Inv.SetSlot(1, ItemType.ExtractorLarge, 1);

            // 광맥을 조준한 상태를 흉내낸다 — 광맥 앞 세 칸을 비우고 2.2m 뒤에서 남쪽 면을 본다 (VeinStage)
            VeinStage.AimAtVein(bootstrap, origin);
            bootstrap.Miner.enabled = true;
            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Steel }, PickaxeTier.Steel);
            yield return null;
            yield return null;

            bool aiming = Interactor.AimingAtVein();

            // 컨베이어를 든 채 Q — 추출기가 나가면 안 된다
            Bar.Select(0);
            Interactor.HandlePlace();
            int extractorsAfterBelt = Yard.ExtractorCount;

            // 추출기를 골라야 나간다
            Bar.Select(1);
            Interactor.HandlePlace();

            Debug.Log($"[검증] 광맥을 조준한 채 무엇이 놓이는가\n" +
                      $"        광맥 조준 중={aiming}\n" +
                      $"        컨베이어를 든 채 Q → 추출기 {extractorsAfterBelt}대 (0이어야 한다)\n" +
                      $"        추출기를 든 채 Q → 추출기 {Yard.ExtractorCount}대, 2번 칸 {Inv.GetSlot(1).Count}개 (회색 0)\n" +
                      $"        예전에는 조준 문맥이 이겨서 핫바가 거짓말을 했다");

            Assert.IsTrue(aiming, "광맥을 조준하지 못했다 — 무대 설정 문제");
            Assert.AreEqual(0, extractorsAfterBelt, "컨베이어를 들었는데 추출기가 설치됐다");
            Assert.AreEqual(1, Yard.ExtractorCount, "추출기를 들었는데 설치되지 않았다");
            Assert.AreEqual(ItemType.ExtractorLarge, Inv.GetSlot(1).Type, "다 쓴 핫바 칸이 비워졌다");
            Assert.AreEqual(0, Inv.GetSlot(1).Count);
        }

        // ── 3. 회색 0 ───────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 다_쓴_핫바_칸은_회색_0으로_남고_다시_사면_그_칸으로_들어간다()
        {
            var view = bootstrap.HotbarView;
            Inv.SetSlot(2, ItemType.ConveyorMerge, 3);
            Inv.Add(ItemType.CopperOre, 30);      // 본 격자가 아니라 첫 빈 칸(1번)으로 — 순서대로
            yield return null;

            // 다 쓴다 (설치 경로와 같은 TakeFromSlot)
            for (int i = 0; i < 3; i++) Inv.TakeFromSlot(2, 1);
            yield return null;
            var zero = Inv.GetSlot(2);
            string zeroText = view.CountText(2);
            bool zeroDim = view.CountColor(2) == UiFactory.TextDim;

            // 상점에서 다시 산 것처럼 넣는다 — 본 격자의 빈 칸이 아니라 그 핫바 칸으로 가야 한다
            Inv.Add(ItemType.ConveyorMerge, 7);
            yield return null;
            var refilled = Inv.GetSlot(2);
            string sevenText = view.CountText(2);
            bool sevenBright = view.CountColor(2) == UiFactory.TextNormal;

            // 곡괭이 칸은 개수 대신 보유/장착
            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Steel }, PickaxeTier.Steel);
            int steelSlot = -1;
            for (int i = 0; i < Inv.SlotCount; i++)
                if (Inv.GetSlot(i).Type == ItemType.SteelPickaxe) steelSlot = i;
            yield return null;
            string steelText = steelSlot >= 0 && steelSlot < Hotbar.SlotCount ? view.CountText(steelSlot) : "(핫바 밖)";

            Debug.Log($"[검증] 회색 0\n" +
                      $"        병합 3개를 다 씀 → 3번 칸 {zero.Type} {zero.Count}개, 표시 \"{zeroText}\" 흐림={zeroDim}\n" +
                      $"        7개 다시 삼 → 3번 칸 {refilled.Type} {refilled.Count}개, 표시 \"{sevenText}\" 밝음={sevenBright}\n" +
                      $"        (구리 30개는 1번 칸에 있다: {Inv})\n" +
                      $"        강철 곡괭이 칸({steelSlot + 1}번) 표시: \"{steelText}\"");

            Assert.AreEqual(ItemType.ConveyorMerge, zero.Type, "다 썼다고 칸이 비워졌다");
            Assert.AreEqual(0, zero.Count);
            Assert.AreEqual("0", zeroText, "회색 0 이 0 으로 안 보인다");
            Assert.IsTrue(zeroDim, "개수 0 인데 밝게 그려진다");
            Assert.AreEqual(7, refilled.Count, "다시 산 것이 그 핫바 칸으로 안 들어갔다");
            Assert.AreEqual("7", sevenText);
            Assert.IsTrue(sevenBright);
            Assert.AreEqual("장착", steelText);
        }

        // ── 4. 인벤 UI 드래그 / 더블클릭 (실제 이벤트 경로) ──────────────────
        //    패널은 본 격자(9~17)만 그린다. 핫바 칸 0~8 의 GameObject 는 화면 하단 HotbarView 의 것이다.

        /// <summary>핫바 칸 i (0~8) 의 GameObject — 하단 핫바다. 패널에는 없다.</summary>
        GameObject HotbarCell(int i) => bootstrap.HotbarView.CellObject(i);

        static PointerEventData Pointer(GameObject at, int clickCount = 1)
        {
            var screen = RectTransformUtility.WorldToScreenPoint(null, at.transform.position);
            return new PointerEventData(EventSystem.current) { position = screen, clickCount = clickCount };
        }

        /// <summary>uGUI 드래그 순서 그대로: BeginDrag(출발) → Drag → Drop(대상) → EndDrag(출발).</summary>
        static void DragTo(GameObject from, GameObject to)
        {
            var data = Pointer(from);
            data.pointerDrag = from;
            ExecuteEvents.Execute(from, data, ExecuteEvents.beginDragHandler);
            data.position = RectTransformUtility.WorldToScreenPoint(null, to.transform.position);
            ExecuteEvents.Execute(from, data, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(to, data, ExecuteEvents.dropHandler);
            ExecuteEvents.Execute(from, data, ExecuteEvents.endDragHandler);
        }

        [UnityTest]
        public IEnumerator 인벤_UI_에서_끌어서_핫바에_담는다()
        {
            Assert.IsTrue(EventSystem.current != null, "씬에 EventSystem 이 없다");

            var panel = bootstrap.InventoryPanel;
            Inv.SetSlot(9, ItemType.ConveyorSplit, 12);    // 본 격자 첫 칸
            Interactor.SetInventoryOpen(true);
            yield return null;

            var view = bootstrap.HotbarView;
            var src = panel.CellObject(9);
            var dst = HotbarCell(6);                              // 하단 핫바 7번 칸
            Assert.IsNotNull(src); Assert.IsNotNull(dst);
            Assert.IsNull(panel.CellObject(6), "패널에 핫바 칸이 그려져 있다");
            bool raisedWhileOpen = view.Interactive && view.Canvas.sortingOrder == HotbarView.RaisedSortingOrder;

            // 드래그 라벨이 끄는 동안 보이고 놓으면 사라지는지도 본다
            var data = Pointer(src);
            data.pointerDrag = src;
            ExecuteEvents.Execute(src, data, ExecuteEvents.beginDragHandler);
            bool ghostWhileDragging = panel.DragGhostVisible;
            string ghostText = panel.GhostText;
            ExecuteEvents.Execute(src, data, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(dst, data, ExecuteEvents.dropHandler);
            ExecuteEvents.Execute(src, data, ExecuteEvents.endDragHandler);
            yield return null;

            var moved = Inv.GetSlot(6);
            bool sourceEmpty = Inv.GetSlot(9).IsEmpty;
            bool ghostAfter = panel.DragGhostVisible;

            Interactor.SetInventoryOpen(false);
            yield return null;
            bool loweredAfterClose = !view.Interactive && view.Canvas.sortingOrder == HotbarView.SortingOrder;

            Debug.Log($"[검증] 드래그 배치 (ExecuteEvents 로 BeginDrag → Drag → Drop → EndDrag)\n" +
                      $"        패널 본 격자 10번 칸(분산 12) → **하단 핫바** 7번 칸 ({dst.name}, 패널 안 핫바 줄 없음)\n" +
                      $"        열린 동안 핫바 클릭 받음·정렬 {HotbarView.RaisedSortingOrder}={raisedWhileOpen}, " +
                      $"닫은 뒤 원래대로(정렬 {HotbarView.SortingOrder}, 안 받음)={loweredAfterClose}\n" +
                      $"        끄는 동안 라벨 보임={ghostWhileDragging} \"{ghostText?.Replace("\\n", " ")}\", 놓은 뒤 보임={ghostAfter}\n" +
                      $"        7번 칸: {ItemDatabase.DisplayName(moved.Type)} {moved.Count}개, 출발 칸 비움={sourceEmpty}\n" +
                      $"        하단 핫바 7번 표시: \"{view.NameText(6)} | {view.CountText(6)}\"");

            Assert.IsTrue(raisedWhileOpen, "열린 동안 하단 핫바가 차단판 위로 안 올라왔거나 클릭을 안 받는다");
            Assert.IsTrue(loweredAfterClose, "닫았는데 하단 핫바가 그대로 클릭을 받거나 정렬이 안 돌아왔다");
            Assert.IsTrue(ghostWhileDragging, "끄는 동안 라벨이 안 보인다");
            Assert.IsFalse(ghostAfter, "놓았는데 라벨이 남아 있다");
            Assert.AreEqual(ItemType.ConveyorSplit, moved.Type, "핫바 7번에 안 들어갔다");
            Assert.AreEqual(12, moved.Count);
            Assert.IsTrue(sourceEmpty, "출발 칸이 안 비워졌다");
            Assert.AreEqual(-1, panel.DragSource, "끌기 상태가 남아 있다");
            Assert.AreEqual("12", view.CountText(6), "하단 핫바 표시가 안 따라왔다");
        }

        [UnityTest]
        public IEnumerator 드래그는_합치고_맞바꾸고_덮어쓰고_빈_칸은_무시한다()
        {
            var panel = bootstrap.InventoryPanel;
            Inv.SetSlot(0, ItemType.CopperOre, 90);
            Inv.SetSlot(9, ItemType.CopperOre, 30);
            Inv.SetSlot(1, ItemType.IronOre, 5);
            Inv.SetSlot(10, ItemType.GoldOre, 2);
            Inv.SetSlot(2, ItemType.ConveyorMerge, 0);   // 회색 0
            Inv.SetSlot(11, ItemType.StorageBox, 4);
            Interactor.SetInventoryOpen(true);
            yield return null;

            // 같은 종류 → 합치고 남는 건 출발 칸에 (패널 → 하단 핫바)
            DragTo(panel.CellObject(9), HotbarCell(0));
            var merged = (Inv.GetSlot(0).Count, Inv.GetSlot(9).Count);

            // 다른 종류(개수 > 0) → 맞바꾸기 (패널 → 하단 핫바)
            DragTo(panel.CellObject(10), HotbarCell(1));
            var swapped = (Inv.GetSlot(1).Type, Inv.GetSlot(10).Type);

            // 회색 0 위에 다른 것 → 덮어쓰기 (패널 → 하단 핫바)
            DragTo(panel.CellObject(11), HotbarCell(2));
            var overwritten = (Inv.GetSlot(2).Type, Inv.GetSlot(2).Count, Inv.GetSlot(11).IsEmpty);

            // 빈 칸에서 끌기 → 아무 일 없음
            int usedBefore = Inv.UsedSlots();
            DragTo(panel.CellObject(15), HotbarCell(3));
            bool nothing = Inv.UsedSlots() == usedBefore && Inv.GetSlot(3).IsEmpty;

            // 하단 핫바에서 시작하는 끌기 — 핫바 → 핫바 (자리 바꾸기), 핫바 → 패널 (꺼내기)
            DragTo(HotbarCell(2), HotbarCell(5));
            var reordered = (Inv.GetSlot(5).Type, Inv.GetSlot(5).Count, Inv.GetSlot(2).IsEmpty);
            DragTo(HotbarCell(0), panel.CellObject(16));
            var pulledOut = (Inv.GetSlot(16).Type, Inv.GetSlot(16).Count, Inv.GetSlot(0).IsEmpty);
            yield return null;

            Debug.Log($"[검증] 드래그 규칙 (대상·출발이 핫바면 하단 HotbarView 의 칸이다)\n" +
                      $"        구리 30 → 핫바 구리 90 : 대상 {merged.Item1} / 출발 {merged.Item2} (합치고 남는 건 출발 칸)\n" +
                      $"        금 2 → 핫바 철 5      : 대상 {swapped.Item1} / 출발 {swapped.Item2} (맞바꾸기)\n" +
                      $"        상자 4 → 핫바 병합 0  : 대상 {overwritten.Item1} {overwritten.Item2}개, 출발 비움={overwritten.Item3} (덮어쓰기)\n" +
                      $"        빈 칸에서 끌기       : 아무 일 없음={nothing}\n" +
                      $"        핫바 3번 → 핫바 6번   : {reordered.Item1} {reordered.Item2}개, 출발 비움={reordered.Item3} (자리 바꾸기)\n" +
                      $"        핫바 1번 → 패널 17번  : {pulledOut.Item1} {pulledOut.Item2}개, 출발 비움={pulledOut.Item3} (꺼내기)\n" +
                      $"        {Inv}");

            Assert.AreEqual((100, 20), merged);
            Assert.AreEqual((ItemType.GoldOre, ItemType.IronOre), swapped);
            Assert.AreEqual((ItemType.StorageBox, 4, true), overwritten);
            Assert.IsTrue(nothing);
            Assert.AreEqual((ItemType.StorageBox, 4, true), reordered, "하단 핫바 칸에서 시작한 끌기가 안 된다");
            Assert.AreEqual((ItemType.CopperOre, 100, true), pulledOut, "하단 핫바에서 패널로 못 꺼낸다");

            Interactor.SetInventoryOpen(false);
        }

        [UnityTest]
        public IEnumerator 더블클릭하면_핫바와_인벤_사이를_오간다()
        {
            var panel = bootstrap.InventoryPanel;
            Inv.SetSlot(12, ItemType.ExtractorPortable, 2);
            Inv.SetSlot(4, ItemType.GoldDust, 9);
            Interactor.SetInventoryOpen(true);
            yield return null;

            // 본 격자 → 핫바 (첫 빈 핫바 칸 = 1번)
            ExecuteEvents.Execute(panel.CellObject(12), Pointer(panel.CellObject(12), 2), ExecuteEvents.pointerClickHandler);
            var toHotbar = (Inv.GetSlot(0).Type, Inv.GetSlot(0).Count, Inv.GetSlot(12).IsEmpty);

            // 핫바 → 본 격자 (첫 빈 본 격자 칸 = 10번). 핫바 칸은 하단 핫바의 것이다
            ExecuteEvents.Execute(HotbarCell(4), Pointer(HotbarCell(4), 2), ExecuteEvents.pointerClickHandler);
            var toMain = (Inv.GetSlot(9).Type, Inv.GetSlot(9).Count, Inv.GetSlot(4).IsEmpty);

            // 물건이 든 칸의 한 번 클릭은 아무 일도 안 한다 (회색 0 만 비운다)
            ExecuteEvents.Execute(HotbarCell(0), Pointer(HotbarCell(0), 1), ExecuteEvents.pointerClickHandler);
            bool singleNoop = Inv.GetSlot(0).Type == ItemType.ExtractorPortable && Inv.GetSlot(0).Count == 2;
            yield return null;

            Debug.Log($"[검증] 더블클릭 (clickCount=2 로 PointerClick, 핫바 칸은 하단 HotbarView)\n" +
                      $"        패널 13번(휴대용 추출기 2) → 핫바 1번: {toHotbar.Item1} {toHotbar.Item2}개, 출발 비움={toHotbar.Item3}\n" +
                      $"        하단 핫바 5번(사금 9) → 패널 10번: {toMain.Item1} {toMain.Item2}개, 출발 비움={toMain.Item3}\n" +
                      $"        물건 든 핫바 1번 한 번 클릭은 무시={singleNoop}");

            Assert.AreEqual((ItemType.ExtractorPortable, 2, true), toHotbar);
            Assert.AreEqual((ItemType.GoldDust, 9, true), toMain);
            Assert.IsTrue(singleNoop);

            Interactor.SetInventoryOpen(false);
        }

        [UnityTest]
        public IEnumerator 인벤_UI_칸에_화면_레이캐스트가_닿는다()
        {
            Interactor.SetInventoryOpen(true);
            var panel = bootstrap.InventoryPanel;
            yield return null;

            var sb = new StringBuilder("[검증] 인벤 칸 화면 레이캐스트 (인벤 열림)" + System.Environment.NewLine);
            sb.AppendLine($"        화면 {Screen.width}x{Screen.height}");

            // (1) 패널의 본 격자 첫 칸 (인벤 10번)
            var cell = panel.CellObject(9);
            var hits = RaycastAt(cell, sb, "패널 Cell9");

            Assert.Greater(hits.Count, 0, "인벤 칸에 레이캐스트가 안 닿는다 — 마우스로 못 누른다");
            Assert.AreEqual(cell, hits[0].gameObject,
                            "맨 위에 잡히는 게 인벤 칸이 아니다 (드래그 라벨이 레이캐스트를 먹으면 안 된다)");

            // (2) 하단 핫바 1번 칸 — 차단판(15) 위(16)에서 잡혀야 드롭이 된다
            var slot = HotbarCell(0);
            var barHits = RaycastAt(slot, sb, "하단 핫바 Slot1");
            Debug.Log(sb.ToString());

            Assert.Greater(barHits.Count, 0, "하단 핫바 칸에 레이캐스트가 안 닿는다");
            Assert.AreEqual(slot, barHits[0].gameObject,
                            "하단 핫바 칸 위에서 맨 위에 잡히는 게 핫바 칸이 아니다 — 차단판이 드롭을 먹는다");

            Interactor.SetInventoryOpen(false);
        }

        static List<RaycastResult> RaycastAt(GameObject target, StringBuilder sb, string label)
        {
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, target.transform.position);
            var data = new PointerEventData(EventSystem.current) { position = screen };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            sb.AppendLine($"        {label}: 좌표 {screen}, 히트 {hits.Count}건");
            foreach (var h in hits) sb.AppendLine($"            {h.gameObject.name} (정렬 {h.sortingOrder})");
            return hits;
        }

        [UnityTest]
        public IEnumerator 패널에는_본_격자_9칸만_그려진다()
        {
            var panel = bootstrap.InventoryPanel;
            Interactor.SetInventoryOpen(true);
            yield return null;

            var names = new List<string>();
            for (int i = 0; i < Inv.SlotCount; i++)
            {
                var go = panel.CellObject(i);
                names.Add(go != null ? go.name : "-");
            }

            Debug.Log($"[검증] 패널 칸 구성\n" +
                      $"        패널 칸 수 {panel.CellCount} (인벤 {Inv.SlotCount}칸 중 핫바 {Inv.HotbarCount}칸은 하단 핫바가 그린다)\n" +
                      $"        인벤 칸 1~18 → 패널 GameObject: {string.Join(" ", names)}\n" +
                      $"        패널 높이 {InventoryPanelView.PanelHeight}px, 실제 내용 {panel.ContentHeight}px");

            Assert.AreEqual(Inv.SlotCount - Inv.HotbarCount, panel.CellCount, "패널 칸 수가 본 격자 수와 다르다");
            for (int i = 0; i < Inv.HotbarCount; i++)
                Assert.IsNull(panel.CellObject(i), $"패널에 핫바 {i + 1}번 칸이 그려져 있다 — 하단 핫바와 두 번 보인다");
            for (int i = Inv.HotbarCount; i < Inv.SlotCount; i++)
                Assert.IsNotNull(panel.CellObject(i), $"패널에 본 격자 {i + 1}번 칸이 없다");

            Interactor.SetInventoryOpen(false);
        }

        [UnityTest]
        public IEnumerator 인벤이_닫혀_있으면_하단_핫바는_클릭을_받지_않는다()
        {
            var view = bootstrap.HotbarView;
            var panel = bootstrap.InventoryPanel;
            Inv.SetSlot(2, ItemType.ConveyorMerge, 0);    // 회색 0
            Inv.SetSlot(9, ItemType.CopperOre, 40);
            Interactor.SetInventoryOpen(false);
            yield return null;

            // 닫힌 상태: 레이캐스트가 핫바 칸에 안 닿고, 이벤트를 억지로 보내도 아무 일이 없다
            var sb = new StringBuilder("[검증] 인벤이 닫힌 상태의 하단 핫바" + System.Environment.NewLine);
            var closedHits = RaycastAt(HotbarCell(0), sb, "닫힘 · Slot1 좌표");
            bool closedHitsHotbar = closedHits.Exists(h => h.gameObject.transform.IsChildOf(view.transform));
            bool closedRaycast = view.AcceptsRaycast(0);
            bool closedInteractive = view.Interactive;
            int closedOrder = view.Canvas.sortingOrder;

            ExecuteEvents.Execute(HotbarCell(2), Pointer(HotbarCell(2), 1), ExecuteEvents.pointerClickHandler);
            bool stillReservedAfterClick = Inv.GetSlot(2).IsReserved;
            DragTo(panel.CellObject(9), HotbarCell(4));
            bool dragIgnored = Inv.GetSlot(9).Count == 40 && Inv.GetSlot(4).IsEmpty;

            // 게임 중 숫자키로 회색 0 칸을 골라도 그대로다
            Interactor.SelectHotbar(2);
            bool selectKeepsReserved = Inv.GetSlot(2).IsReserved && Bar.SelectedIndex == 2;

            // 연 상태: 받는다
            Interactor.SetInventoryOpen(true);
            yield return null;
            var openHits = RaycastAt(HotbarCell(0), sb, "열림 · Slot1 좌표");
            bool openTopIsHotbar = openHits.Count > 0 && openHits[0].gameObject == HotbarCell(0);
            bool openRaycast = view.AcceptsRaycast(0);
            int openOrder = view.Canvas.sortingOrder;

            // 다시 닫으면 원래대로
            Interactor.SetInventoryOpen(false);
            yield return null;
            bool restored = !view.AcceptsRaycast(0) && !view.Interactive && view.Canvas.sortingOrder == HotbarView.SortingOrder;

            sb.AppendLine($"        닫힘: 칸 raycastTarget={closedRaycast} 클릭 받음={closedInteractive} 정렬 {closedOrder}, 레이캐스트가 핫바에 닿음={closedHitsHotbar}");
            sb.AppendLine($"        닫힘: 회색 0 칸에 클릭 이벤트 → 여전히 회색 0={stillReservedAfterClick}, 패널→핫바 드래그 이벤트 → 무시={dragIgnored}");
            sb.AppendLine($"        닫힘: 숫자키 3 으로 회색 0 칸 선택 → 그대로 회색 0 이고 고른 칸 3={selectKeepsReserved}");
            sb.AppendLine($"        열림: 칸 raycastTarget={openRaycast} 정렬 {openOrder}, 맨 위 히트가 핫바 칸={openTopIsHotbar}");
            sb.AppendLine($"        다시 닫음: 원래대로={restored}");
            Debug.Log(sb.ToString());

            Assert.IsFalse(closedRaycast, "닫혀 있는데 핫바 칸이 레이캐스트를 받는다");
            Assert.IsFalse(closedInteractive);
            Assert.AreEqual(HotbarView.SortingOrder, closedOrder);
            Assert.IsFalse(closedHitsHotbar, "닫혀 있는데 레이캐스트가 핫바에 닿는다 — 커서를 풀면 게임 중에도 눌린다");
            Assert.IsTrue(stillReservedAfterClick, "닫혀 있는데 클릭 이벤트가 회색 0 을 비웠다");
            Assert.IsTrue(dragIgnored, "닫혀 있는데 드래그 이벤트가 먹혔다");
            Assert.IsTrue(selectKeepsReserved, "숫자키 선택이 회색 0 칸을 건드렸다");
            Assert.IsTrue(openRaycast, "열렸는데 핫바 칸이 레이캐스트를 안 받는다");
            Assert.AreEqual(HotbarView.RaisedSortingOrder, openOrder);
            Assert.IsTrue(openTopIsHotbar, "열렸는데 핫바 칸 위 맨 위 히트가 핫바가 아니다");
            Assert.IsTrue(restored, "닫은 뒤 핫바가 원래대로 돌아오지 않았다");
        }

        [UnityTest]
        public IEnumerator 회색_0_칸은_한_번_클릭하면_비고_물건이_남은_칸은_그대로다()
        {
            var view = bootstrap.HotbarView;
            Inv.SetSlot(2, ItemType.ConveyorMerge, 0);    // 회색 0
            Inv.SetSlot(3, ItemType.IronOre, 5);
            Inv.SetSlot(4, ItemType.GoldOre, 1);          // 1개 — 경계
            Inv.SetSlot(5, ItemType.SteelPickaxe, 0);     // 회색 0 곡괭이
            Interactor.SetInventoryOpen(true);
            yield return null;
            string beforeText = view.CountText(2);

            ExecuteEvents.Execute(HotbarCell(2), Pointer(HotbarCell(2), 1), ExecuteEvents.pointerClickHandler);
            var afterZero = Inv.GetSlot(2);
            yield return null;
            string afterText = view.CountText(2) + "|" + view.NameText(2);

            ExecuteEvents.Execute(HotbarCell(3), Pointer(HotbarCell(3), 1), ExecuteEvents.pointerClickHandler);
            var afterFive = Inv.GetSlot(3);
            ExecuteEvents.Execute(HotbarCell(4), Pointer(HotbarCell(4), 1), ExecuteEvents.pointerClickHandler);
            var afterOne = Inv.GetSlot(4);
            ExecuteEvents.Execute(HotbarCell(5), Pointer(HotbarCell(5), 1), ExecuteEvents.pointerClickHandler);
            var afterPickaxe = Inv.GetSlot(5);

            // 이미 빈 칸을 또 클릭해도 아무 일 없다 (예외·이벤트 없음)
            int changes = 0;
            Inv.Changed += () => changes++;
            ExecuteEvents.Execute(HotbarCell(2), Pointer(HotbarCell(2), 1), ExecuteEvents.pointerClickHandler);
            yield return null;

            Debug.Log($"[검증] 회색 0 칸 클릭 비우기 (인벤 열림, clickCount=1 로 PointerClick)\n" +
                      $"        3번 병합 회색 0 (표시 \"{beforeText}\") 클릭 → {afterZero.Type} {afterZero.Count}개, 빈 칸={afterZero.IsEmpty}, 표시 \"{afterText}\"\n" +
                      $"        4번 철 5개 클릭 → {afterFive.Type} {afterFive.Count}개 (그대로)\n" +
                      $"        5번 금 1개 클릭 → {afterOne.Type} {afterOne.Count}개 (그대로)\n" +
                      $"        6번 강철 곡괭이 회색 0 클릭 → 빈 칸={afterPickaxe.IsEmpty}\n" +
                      $"        빈 칸을 또 클릭 → Changed {changes}회 (0 이어야 한다)\n" +
                      $"        {Inv}");

            Assert.AreEqual("0", beforeText, "회색 0 이 0 으로 안 보인다");
            Assert.IsTrue(afterZero.IsEmpty, "회색 0 칸을 클릭했는데 안 비워졌다");
            Assert.AreEqual("|", afterText, "비운 칸의 표시가 안 지워졌다");
            Assert.AreEqual((ItemType.IronOre, 5), (afterFive.Type, afterFive.Count), "물건이 남은 칸이 클릭으로 비워졌다");
            Assert.AreEqual((ItemType.GoldOre, 1), (afterOne.Type, afterOne.Count), "1개 남은 칸이 클릭으로 비워졌다");
            Assert.IsTrue(afterPickaxe.IsEmpty, "회색 0 곡괭이 칸이 안 비워졌다");
            Assert.AreEqual(0, changes, "빈 칸 클릭이 Changed 를 쐈다");

            Interactor.SetInventoryOpen(false);
        }

        [UnityTest]
        public IEnumerator 회색_0_칸을_끌었다가_같은_칸에_놓으면_비워지지_않는다()
        {
            Inv.SetSlot(2, ItemType.ConveyorMerge, 0);    // 회색 0
            Inv.SetSlot(3, ItemType.IronOre, 5);
            Interactor.SetInventoryOpen(true);
            yield return null;

            // InputSystemUIInputModule 의 실제 순서: BeginDrag(dragging=true) → Drag → 같은 칸에 놓으면 Drop 대신 Click → EndDrag
            var cell = HotbarCell(2);
            var data = Pointer(cell);
            data.pointerDrag = cell;
            ExecuteEvents.Execute(cell, data, ExecuteEvents.beginDragHandler);
            data.dragging = true;
            ExecuteEvents.Execute(cell, data, ExecuteEvents.dragHandler);
            data.clickCount = 1;
            ExecuteEvents.Execute(cell, data, ExecuteEvents.pointerClickHandler);
            ExecuteEvents.Execute(cell, data, ExecuteEvents.endDragHandler);
            data.dragging = false;
            var afterSameCell = Inv.GetSlot(2);

            // 물건 칸도 같은 순서로 — 더블클릭 판정(clickCount 2)도 끌기 중이면 무시
            var cell3 = HotbarCell(3);
            var d3 = Pointer(cell3);
            d3.pointerDrag = cell3;
            ExecuteEvents.Execute(cell3, d3, ExecuteEvents.beginDragHandler);
            d3.dragging = true;
            d3.clickCount = 2;
            ExecuteEvents.Execute(cell3, d3, ExecuteEvents.pointerClickHandler);
            ExecuteEvents.Execute(cell3, d3, ExecuteEvents.endDragHandler);
            var afterItemCell = Inv.GetSlot(3);

            // 끌기 없는 보통 클릭은 여전히 비운다
            ExecuteEvents.Execute(cell, Pointer(cell, 1), ExecuteEvents.pointerClickHandler);
            var afterPlainClick = Inv.GetSlot(2);
            yield return null;

            Debug.Log($"[검증] 회색 0 을 끌었다가 제자리에 놓기 (BeginDrag → Click(dragging) → EndDrag)\n" +
                      $"        3번 병합 회색 0: 놓은 뒤 {afterSameCell.Type} {afterSameCell.Count}개, 회색 0 유지={afterSameCell.IsReserved}\n" +
                      $"        4번 철 5개를 끌었다가 제자리 (clickCount 2): {afterItemCell.Type} {afterItemCell.Count}개 (빠른 이동 안 됨)\n" +
                      $"        끌기 없는 클릭: 빈 칸={afterPlainClick.IsEmpty}, 끌기 출발 칸={bootstrap.InventoryPanel.DragSource}\n" +
                      $"        (수정 전: 제자리에 놓는 순간 클릭으로 보아 비워졌다)");

            Assert.IsTrue(afterSameCell.IsReserved, "끌었다가 제자리에 놓았는데 회색 0 이 비워졌다");
            Assert.AreEqual((ItemType.IronOre, 5), (afterItemCell.Type, afterItemCell.Count), "끌기 중 클릭이 빠른 이동을 일으켰다");
            Assert.IsTrue(afterPlainClick.IsEmpty, "보통 클릭이 회색 0 을 안 비운다");
            Assert.AreEqual(-1, bootstrap.InventoryPanel.DragSource, "끌기 상태가 남아 있다");

            Interactor.SetInventoryOpen(false);
        }

        [UnityTest]
        public IEnumerator 패널과_하단_핫바가_겹치지_않는다()
        {
            var panel = bootstrap.InventoryPanel;
            var view = bootstrap.HotbarView;
            Interactor.SetInventoryOpen(true);
            yield return null;

            // 두 캔버스가 같은 CanvasScaler(1920x1080 기준) 라 월드(=화면 픽셀) 좌표로 비교한다
            var p = new Vector3[4]; panel.PanelRect.GetWorldCorners(p);
            var h = new Vector3[4]; view.RowRect.GetWorldCorners(h);
            float panelBottom = Mathf.Min(p[0].y, p[1].y, p[2].y, p[3].y);
            float panelTop = Mathf.Max(p[0].y, p[1].y, p[2].y, p[3].y);
            float hotbarTop = Mathf.Max(h[0].y, h[1].y, h[2].y, h[3].y);
            float hotbarBottom = Mathf.Min(h[0].y, h[1].y, h[2].y, h[3].y);
            float panelCenterX = (Mathf.Min(p[0].x, p[3].x) + Mathf.Max(p[0].x, p[3].x)) * 0.5f;
            float hotbarCenterX = (Mathf.Min(h[0].x, h[3].x) + Mathf.Max(h[0].x, h[3].x)) * 0.5f;
            float scale = panel.Canvas.scaleFactor;

            // 패널 본 격자 첫 열과 핫바 첫 열이 세로로 나란한가
            var c = new Vector3[4]; ((RectTransform)panel.CellObject(9).transform).GetWorldCorners(c);
            var s = new Vector3[4]; ((RectTransform)HotbarCell(0).transform).GetWorldCorners(s);
            float columnOffset = Mathf.Abs(c[0].x - s[0].x);

            Debug.Log($"[검증] 패널과 하단 핫바의 배치 (화면 {Screen.width}x{Screen.height}, 스케일 {scale:0.000})\n" +
                      $"        패널 y {panelBottom:0}~{panelTop:0}px, 핫바 y {hotbarBottom:0}~{hotbarTop:0}px → 사이 {panelBottom - hotbarTop:0}px " +
                      $"(기준 해상도 {(panelBottom - hotbarTop) / scale:0} = GapAboveHotbar {InventoryPanelView.GapAboveHotbar})\n" +
                      $"        가운데 x: 패널 {panelCenterX:0} / 핫바 {hotbarCenterX:0}, 첫 열 x 어긋남 {columnOffset:0.0}px\n" +
                      $"        본 격자 칸 가운데에서 핫바 칸 가운데까지 세로 {((c[0].y + c[1].y) * 0.5f - (s[0].y + s[1].y) * 0.5f) / scale:0}px (기준 해상도)");

            Assert.Greater(panelBottom, hotbarTop, "패널이 하단 핫바를 가린다");
            Assert.Greater(panelBottom - hotbarTop, 10f * scale, "패널과 핫바가 너무 붙어 있다");
            Assert.Less((panelBottom - hotbarTop) / scale, 120f, "패널이 핫바에서 너무 멀다 — 끌기가 길어진다");
            Assert.Less(Mathf.Abs(panelCenterX - hotbarCenterX), 1f, "패널과 핫바의 가운데가 다르다");
            Assert.Less(columnOffset, 1f, "패널 열과 핫바 열이 나란하지 않다");

            Interactor.SetInventoryOpen(false);
        }

        [UnityTest]
        public IEnumerator 인벤이_열려_있으면_아래_UI_로_클릭이_새지_않는다()
        {
            // 게이트는 모달을 겹쳐 열지 않으므로(인벤 위 상점 불가) 차단판 검사는 뷰를 직접 열어서 한다.
            bootstrap.ShopView.Open();
            bootstrap.InventoryPanel.Open();
            yield return null;

            var shopButton = bootstrap.ShopView.BuyButtonOf(
                new ShopGood(ShopGoodKind.Pickaxe, (int)PickaxeTier.Steel));
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, shopButton.transform.position);
            var data = new PointerEventData(EventSystem.current) { position = screen };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);

            Debug.Log($"[검증] 인벤이 상점 위에 열렸을 때 상점 버튼 좌표의 레이캐스트\n" +
                      $"        히트 {hits.Count}건, 맨 위 = {(hits.Count > 0 ? hits[0].gameObject.name : "없음")}\n" +
                      $"        (차단판이 없으면 강철 곡괭이 4,000원이 결제된다)");

            Assert.Greater(hits.Count, 0);
            Assert.AreNotEqual(shopButton.gameObject, hits[0].gameObject,
                               "인벤 아래 상점 버튼으로 클릭이 샌다");

            bootstrap.InventoryPanel.Close();
            bootstrap.ShopView.Close();
        }

        [UnityTest]
        public IEnumerator 인벤이_열리면_멈추고_닫으면_풀린다()
        {
            bootstrap.PlayerController.enabled = true;
            bootstrap.Miner.enabled = true;
            // 열기 직전에 떠 있던 조준 안내·홀드 안내 — 패널이 화면 아래쪽에 붙으므로 남아 있으면 패널 뒤로 비친다
            bootstrap.Hud.ShowBlocker("철 곡괭이 필요");
            bootstrap.Hud.ShowHold("E 를 눌러 상점 열기", 0f);

            Interactor.SetInventoryOpen(true);
            yield return null;
            bool movedWhileOpen = bootstrap.PlayerController.enabled;
            bool minedWhileOpen = bootstrap.Miner.enabled;
            bool crosshairWhileOpen = bootstrap.Hud.CrosshairVisible;
            bool noticeWhileOpen = bootstrap.Hud.BlockerVisible;
            bool holdWhileOpen = bootstrap.Hud.HoldVisible;

            Interactor.SetInventoryOpen(false);
            yield return null;

            Debug.Log($"[검증] TAB 인벤은 모달이다\n" +
                      $"        열린 동안 이동={movedWhileOpen} 굴착={minedWhileOpen} 크로스헤어={crosshairWhileOpen} (셋 다 false 여야 한다)\n" +
                      $"        열기 직전에 띄운 조준 안내 보임={noticeWhileOpen}, 홀드 안내 보임={holdWhileOpen} (둘 다 false — 패널 뒤로 비치면 안 된다)\n" +
                      $"        닫은 뒤   이동={bootstrap.PlayerController.enabled} 굴착={bootstrap.Miner.enabled} 크로스헤어={bootstrap.Hud.CrosshairVisible}\n" +
                      $"        드래그하려면 커서를 풀어야 하고, 커서가 풀리면 조작은 반드시 막아야 한다");

            Assert.IsFalse(movedWhileOpen, "인벤이 열렸는데 이동이 살아 있다");
            Assert.IsFalse(minedWhileOpen, "인벤이 열렸는데 굴착이 살아 있다");
            Assert.IsFalse(crosshairWhileOpen, "커서가 풀렸는데 크로스헤어가 남아 있다");
            Assert.IsFalse(noticeWhileOpen, "인벤이 열렸는데 조준 안내가 패널 뒤에 남아 있다");
            Assert.IsFalse(holdWhileOpen, "인벤이 열렸는데 홀드 안내가 패널 뒤에 남아 있다");
            Assert.IsTrue(bootstrap.PlayerController.enabled, "닫았는데 이동이 안 돌아왔다");
            Assert.IsTrue(bootstrap.Miner.enabled, "닫았는데 굴착이 안 돌아왔다");
            Assert.IsTrue(bootstrap.Hud.CrosshairVisible, "닫았는데 크로스헤어가 안 돌아왔다");
        }

        [UnityTest]
        public IEnumerator ESC_메뉴_위에서_인벤을_닫아도_얼어붙지_않는다()
        {
            bootstrap.PlayerController.enabled = true;
            bootstrap.Pause.Open();
            Interactor.SetInventoryOpen(true);   // 모달은 한 번에 하나 — 메뉴 위에서는 열리지 않는다
            yield return null;
            bool inventoryRefused = !bootstrap.InventoryPanel.IsOpen;

            // 인벤(안 열렸더라도)을 닫는다. 메뉴는 아직 열려 있다 — 닫힌 것을 또 닫아도 메뉴 몫이 깎이면 안 된다.
            Interactor.SetInventoryOpen(false);
            yield return null;

            Debug.Log($"[검증] 메뉴 위에서 인벤을 열고 닫았을 때\n" +
                      $"        메뉴 위 인벤 열기 거부={inventoryRefused}, ESC 메뉴 열림={bootstrap.Pause.IsOpen}, 인벤 열림={bootstrap.InventoryPanel.IsOpen}\n" +
                      $"        커서 잠금={Cursor.lockState}, 이동={bootstrap.PlayerController.enabled}\n" +
                      $"        예전에는 '닫는다 = 무조건 잠근다' 라 메뉴가 뜬 채 커서가 잠겨 버튼을 못 눌렀다");

            Assert.IsTrue(inventoryRefused, "메뉴 위에 인벤이 열렸다");
            Assert.IsTrue(bootstrap.Pause.IsOpen, "메뉴가 같이 닫혔다");
            Assert.IsFalse(bootstrap.PlayerController.enabled,
                           "메뉴가 아직 열려 있는데 이동이 살아났다 — 커서도 잠겼을 것이다");

            bootstrap.Pause.Close();
        }

        // ── 5. 고스트 ────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 고스트가_설치_가능과_불가능을_가른다()
        {
            var ghost = Yard.Ghost;
            Hold(0, ItemType.ConveyorStraight, 3);

            var sb = new StringBuilder("[검증] 설치 고스트" + System.Environment.NewLine);
            sb.AppendLine("        상황                     보임   가능   사유");

            // (1) 정상 — 판 칸, 아래는 돌
            var good = Cell(40, TestDepth, 40);
            StandAt(good, Facing.North);
            Interactor.UpdateGhost();
            sb.AppendLine($"        판 칸 {good}      {ghost.Visible}  {ghost.Allowed}   {ghost.Reason ?? "-"}");
            Assert.IsTrue(ghost.Visible && ghost.Allowed, "정상 자리인데 고스트가 빨갛다");
            Assert.AreEqual(good, ghost.Cell);

            // (2) 아래가 공기 — 바닥이 없으니 바닥을 볼 수 없다. 앞 벽의 옆면을 봐서 그 칸을 조준한다
            var floating = Cell(41, TestDepth, 41);
            CellStage.ClearCell(World, floating + Vector3Int.down);
            AimRig.AimAtWall(bootstrap, floating, Facing.North);
            Interactor.UpdateGhost();
            Assert.AreEqual(floating, ghost.Cell, "벽 앞 칸이 조준되지 않았다");
            bool floatingBlocked = !ghost.Allowed;
            sb.AppendLine($"        아래가 공기 {floating}  {ghost.Visible}  {ghost.Allowed}   {ghost.Reason}");

            // (3) 재고 0 — 회색 0 인 병합 칸
            var noStock = Cell(42, TestDepth, 42);
            StandAt(noStock, Facing.North);
            Inv.SetSlot(0, ItemType.ConveyorMerge, 0);
            Interactor.UpdateGhost();
            bool stockBlocked = !ghost.Allowed;
            sb.AppendLine($"        재고 0 (병합)           {ghost.Visible}  {ghost.Allowed}   {ghost.Reason}");

            // (4) 이미 벨트가 있는 칸
            Inv.SetSlot(0, ItemType.ConveyorStraight, 3);
            StandAt(good, Facing.North);
            Interactor.HandlePlace();
            Interactor.UpdateGhost();
            bool occupiedBlocked = !ghost.Allowed;
            sb.AppendLine($"        이미 벨트가 있음         {ghost.Visible}  {ghost.Allowed}   {ghost.Reason}");

            // (5) 설치할 수 없는 것을 골랐을 때는 아예 안 보인다
            Inv.SetSlot(0, ItemType.GoldOre, 5);
            Interactor.UpdateGhost();
            sb.AppendLine($"        광석을 고름              {ghost.Visible}  -      -");
            Debug.Log(sb.ToString());

            Assert.IsTrue(floatingBlocked, "아래가 공기인데 고스트가 초록이다");
            Assert.IsTrue(stockBlocked, "재고가 0 인데 고스트가 초록이다");
            Assert.IsTrue(occupiedBlocked, "이미 벨트가 있는데 고스트가 초록이다");
            Assert.IsFalse(ghost.Visible, "설치물이 아닌데 고스트가 떠 있다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 고스트_판정이_실제_설치와_어긋나지_않는다()
        {
            // 고스트가 초록이면 Q 가 반드시 성공하고, 빨강이면 반드시 실패해야 한다.
            Hold(0, ItemType.ConveyorStraight, 50);

            int agree = 0, checkedCount = 0;
            for (int x = 20; x < 36; x++)
            {
                var cell = Cell(x, TestDepth, 45);
                // 절반은 아래를 파서 못 놓게 만든다. 바닥이 없는 칸은 벽 옆면을 봐서 조준한다
                if (x % 2 == 0)
                {
                    CellStage.ClearCell(World, cell + Vector3Int.down);
                    AimRig.AimAtWall(bootstrap, cell, Facing.North);
                }
                else StandAt(cell, Facing.North);

                Interactor.UpdateGhost();
                bool ghostSaysOk = Yard.Ghost.Visible && Yard.Ghost.Allowed;

                int before = Yard.Conveyors.Count;
                Interactor.HandlePlace();
                bool actuallyPlaced = Yard.Conveyors.Count > before;

                checkedCount++;
                if (ghostSaysOk == actuallyPlaced) agree++;
                else Debug.LogError($"{cell}: 고스트={ghostSaysOk} 실제={actuallyPlaced}");
            }

            Debug.Log($"[검증] 고스트와 실제 설치의 일치\n" +
                      $"        {checkedCount}칸 중 {agree}칸 일치 (절반은 아래를 파서 못 놓게 만든 자리다)\n" +
                      $"        판정이 TryGetPlan 하나뿐이라 갈라질 수가 없다. 1번 칸 남은 벨트 {Inv.GetSlot(0).Count}개");

            Assert.AreEqual(checkedCount, agree, "고스트가 초록인데 Q 가 거부하거나 그 반대다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 평탄화_도구_칸은_약자_평탄과_보유로_그려지고_고르면_평탄화_고스트와_안내가_뜬다()
        {
            var view = bootstrap.HotbarView;
            bootstrap.Miner.pickaxe = PickaxeTier.Steel;
            Hold(0, ItemType.Flattener, 1);
            Inv.SetSlot(1, ItemType.ConveyorStraight, 5);
            yield return null;

            Assert.AreEqual("평탄", view.NameText(0));
            Assert.AreEqual("보유", view.CountText(0), "소모하지 않는 도구는 개수 대신 '보유'");
            Assert.AreEqual("5", view.CountText(1), "설치물은 개수");
            Assert.IsTrue(view.IsHighlighted(0));

            // 깊이 6 평평한 칸을 내려다본다 → 평탄화 고스트(초록)와 안내
            var here = Cell(30, TestDepth, 30);
            StandAt(here, Facing.North);
            Interactor.UpdateGhost(); Interactor.UpdateBlockerNotice();
            var ghost = Yard.Ghost;
            Assert.IsTrue(ghost.Visible && ghost.Allowed, $"평탄화 고스트: {ghost}");
            Assert.AreEqual(here, ghost.Cell);
            Assert.AreEqual(TerrainFlattener.FlattenClearHeight, ghost.FlattenClearCells);
            string hint = bootstrap.Hud.BlockerText;
            StringAssert.Contains("평탄화 도구", hint);

            // 컨베이어로 바꿔 들면 고스트는 컨베이어 고스트다 (평탄화 표시가 남지 않는다)
            Bar.Select(1);
            Interactor.UpdateGhost();
            Assert.IsTrue(ghost.Visible && ghost.Allowed);
            Assert.AreEqual(ConveyorKind.Straight, ghost.Kind);

            // 도구를 팔아 0개가 되면 회색 0 이 남고 안내는 "재고 없음", 고스트는 빨강
            Bar.Select(0);
            Inv.SetSlot(0, ItemType.Flattener, 0);
            Interactor.UpdateGhost();
            Assert.IsTrue(ghost.Visible && !ghost.Allowed, "재고 0 인데 평탄화 고스트가 초록이다");
            StringAssert.Contains("재고 없음", Interactor.PlacementHint());
            Debug.Log($"[검증] 평탄화 도구 핫바: 약자 `평탄` / 개수 대신 `보유` / 고르면 고스트(칸 {ghost.Cell}, 비움 {ghost.FlattenClearCells}칸) + 안내 \"{hint}\" / 컨베이어로 바꾸면 컨베이어 고스트 / 0개면 재고 없음");
        }

        [UnityTest]
        public IEnumerator 고스트가_프레임타임에_영향을_주지_않는다()
        {
            Hold(0, ItemType.ConveyorStraight, 100);
            StandAt(Cell(50, TestDepth, 20), Facing.North);

            for (int i = 0; i < 60; i++) Interactor.UpdateGhost();   // 워밍업

            var sw = Stopwatch.StartNew();
            const int frames = 3000;
            for (int i = 0; i < frames; i++) Interactor.UpdateGhost();
            sw.Stop();

            double avgMs = sw.Elapsed.TotalMilliseconds / frames;
            Debug.Log($"[검증] 고스트 갱신 비용\n" +
                      $"        {frames}회 평균 {avgMs * 1000.0:0.0} us/프레임 (60fps 예산 16,670 us)\n" +
                      $"        드로우 {Yard.Ghost.DrawCalls}회, 렌더 건너뜀={Yard.Ghost.RenderSkipped}\n" +
                      $"        GameObject 를 안 만들고 Graphics.RenderMesh 로 그린다 —\n" +
                      $"        인스턴스가 한두 개라 RenderMeshInstanced 는 맞지 않는다(배치모드에서 예외를 던진다)\n" +
                      $"        -nographics 라 실제 그리기 비용은 여기 안 잡힌다. 화면 확인은 스크린샷으로 한다");

            Assert.Less(avgMs, 0.5, $"고스트 갱신이 프레임당 {avgMs:0.000}ms 나 든다");
            Assert.IsTrue(Yard.Ghost.RenderSkipped, "배치모드인데 그리기를 시도했다");
            yield return null;
        }

        // ── 6. 세이브 ────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 저장하고_불러오면_핫바와_인벤_배치가_그대로다()
        {
            Inv.SetSlot(0, ItemType.ConveyorVertical, 5);
            Inv.SetSlot(2, ItemType.GoldDust, 12);
            Inv.SetSlot(4, ItemType.ConveyorMerge, 0);      // 회색 0 도 살아남아야 한다
            Inv.SetSlot(8, ItemType.ExtractorLarge, 2);
            Inv.SetSlot(9, ItemType.CopperOre, 100);
            Inv.SetSlot(13, ItemType.StorageBox, 3);
            // 곡괭이 두 자루 — 빈 칸(2번, 4번)에 들어간다. 장착은 파일의 pickaxes.equipped 가 원천이어야 한다.
            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Wood, PickaxeTier.Steel }, PickaxeTier.Wood);
            Bar.Select(0);   // 곡괭이가 아닌 칸(수직 벨트)을 고른 채 저장 — 복원이 선택으로 장착을 정하면 안 된다

            var before = new Inventory.Slot[Inv.SlotCount];
            for (int i = 0; i < Inv.SlotCount; i++) before[i] = Inv.GetSlot(i);
            string beforeText = Inv.ToString();
            int beforeSelected = Bar.SelectedIndex;

            var save = SaveSystem.Save(World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard, Bar);
            Assert.IsTrue(save.Ok, save.Message);

            // 망가뜨린다: 인벤을 비우고(장착도 맨손이 된다) 선택을 옮긴다
            Inv.Clear();
            Bar.Select(7);
            var load = SaveSystem.Load(World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard, Bar);
            yield return null;

            var sb = new StringBuilder($"[검증] 인벤·핫바 세이브 왕복 (버전 {SaveFormat.CurrentVersion})"
                                       + System.Environment.NewLine);
            sb.AppendLine($"        저장 전 {beforeText}");
            sb.AppendLine($"        복원 후 {Inv}");
            sb.AppendLine($"        고른 칸 {beforeSelected + 1} → {Bar.SelectedIndex + 1}");
            sb.AppendLine($"        장착 곡괭이 {bootstrap.Pickaxes.Equipped} " +
                          $"(고른 1번 칸은 수직 벨트라, 복원이 선택 칸으로 장착을 정하면 강철(최선)로 틀어진다)");
            sb.AppendLine($"        5번 칸 회색 0: {Inv.GetSlot(4).Type} {Inv.GetSlot(4).Count}개");
            Debug.Log(sb.ToString());

            Assert.IsTrue(load.Ok, load.Message);
            for (int i = 0; i < Inv.SlotCount; i++)
            {
                Assert.AreEqual(before[i].Type, Inv.GetSlot(i).Type, $"{i + 1}번 칸 종류가 달라졌다");
                Assert.AreEqual(before[i].Count, Inv.GetSlot(i).Count, $"{i + 1}번 칸 개수가 달라졌다");
            }
            Assert.AreEqual(beforeText, Inv.ToString());
            Assert.AreEqual(beforeSelected, Bar.SelectedIndex, "고른 칸이 달라졌다");
            Assert.AreEqual(PickaxeTier.Wood, bootstrap.Pickaxes.Equipped, "핫바 복원이 곡괭이 장착을 덮어썼다");
            Assert.IsTrue(Inv.GetSlot(4).IsReserved, "회색 0 칸이 빈 칸으로 돌아왔다");
        }

        // ── 11. 맨손 — 같은 숫자키 두 번 / 굴착 시작이 설치물 선택을 푼다 ────────────────

        [UnityTest]
        public IEnumerator 같은_숫자키를_다시_누르면_맨손이_되고_고스트와_안내가_사라진다()
        {
            var view = bootstrap.HotbarView;
            var ghost = Yard.Ghost;
            Hold(0, ItemType.ConveyorStraight, 10);
            var cell = Cell(20, TestDepth, 20);
            StandAt(cell, Facing.North);
            Interactor.UpdateGhost(); Interactor.UpdateBlockerNotice();
            bool ghostBefore = ghost.Visible; string hintBefore = bootstrap.Hud.BlockerText;

            // 1 번을 한 번 더 → 맨손
            bool toggled = Interactor.SelectHotbar(0);
            yield return null;
            Interactor.UpdateGhost(); Interactor.UpdateBlockerNotice();
            int idx = Bar.SelectedIndex; bool has = Bar.HasSelection;
            bool anyHighlight = false;
            for (int i = 0; i < Hotbar.SlotCount; i++) anyHighlight |= view.IsHighlighted(i);
            bool ghostAfter = ghost.Visible;
            string hintAfter = Interactor.PlacementHint();
            string noticeAfter = bootstrap.Hud.BlockerText;

            // 맨손에서 Q → 아무것도 안 놓이고 재고도 그대로. 안내만 뜬다
            int beltsBefore = Yard.Conveyors.Count; int stockBefore = Inv.GetSlot(0).Count;
            Interactor.HandlePlace();
            int placed = Yard.Conveyors.Count - beltsBefore; int stockAfter = Inv.GetSlot(0).Count;
            string qNotice = bootstrap.Hud.BlockerText;

            // 해제 상태에서 숫자키 → 그 칸이 골라진다. 다른 키는 그냥 고른다
            Interactor.SelectHotbar(0); int reselected = Bar.SelectedIndex;
            Interactor.SelectHotbar(3); int other = Bar.SelectedIndex;

            // 휠은 해제하지 않는다 — 4번에서 아래로 5번, 위로 4번. 맨손에서 아래로 굴리면 1번, 위로 굴리면 9번
            Bar.Step(1); int wheelDown = Bar.SelectedIndex;
            Bar.Step(-1); int wheelUp = Bar.SelectedIndex;
            Bar.Deselect(); Bar.Step(1); int fromNoneDown = Bar.SelectedIndex;
            Bar.Deselect(); Bar.Step(-1); int fromNoneUp = Bar.SelectedIndex;

            Debug.Log($"[검증] 같은 숫자키 두 번 = 맨손\n" +
                      $"        1번(직진 10) 고르고 바닥 조준: 고스트={ghostBefore} 안내 \"{hintBefore}\"\n" +
                      $"        1 을 다시 누름: 반환={toggled} SelectedIndex={idx} HasSelection={has} 하이라이트 있음={anyHighlight}\n" +
                      $"            고스트={ghostAfter} 설치 안내={(hintAfter ?? "없음")} 화면 안내 \"{noticeAfter}\"\n" +
                      $"        맨손에서 Q: 놓인 벨트 {placed}개, 재고 {stockBefore}→{stockAfter}, 안내 \"{qNotice}\"\n" +
                      $"        맨손에서 1 → {reselected + 1}번, 4 → {other + 1}번\n" +
                      $"        휠 아래 → {wheelDown + 1}번, 위 → {wheelUp + 1}번 (해제 안 됨) / 맨손에서 아래 → {fromNoneDown + 1}번, 위 → {fromNoneUp + 1}번\n" +
                      $"        {Bar}");

            Assert.IsTrue(ghostBefore, "무대: 설치물을 들고 바닥을 보는데 고스트가 없다");
            StringAssert.Contains("[Q]", hintBefore);
            Assert.IsTrue(toggled);
            Assert.AreEqual(Hotbar.None, idx, "같은 키를 다시 눌렀는데 해제되지 않았다");
            Assert.IsFalse(has);
            Assert.IsFalse(anyHighlight, "맨손인데 하이라이트된 칸이 있다");
            Assert.IsFalse(ghostAfter, "맨손인데 고스트가 남아 있다");
            Assert.IsNull(hintAfter, "맨손인데 설치 안내가 남아 있다");
            StringAssert.DoesNotContain("[Q]", noticeAfter);
            Assert.AreEqual(0, placed, "맨손인데 Q 로 벨트가 놓였다");
            Assert.AreEqual(stockBefore, stockAfter, "맨손인데 재고가 줄었다");
            StringAssert.Contains("든 것이 없다", qNotice);
            Assert.AreEqual(0, reselected, "해제 상태에서 숫자키가 칸을 고르지 않았다");
            Assert.AreEqual(3, other);
            Assert.AreEqual(4, wheelDown); Assert.AreEqual(3, wheelUp);
            Assert.AreEqual(0, fromNoneDown); Assert.AreEqual(Hotbar.SlotCount - 1, fromNoneUp);
        }

        [UnityTest]
        public IEnumerator 굴착을_시작하면_설치물_선택이_풀리고_곡괭이는_그대로다()
        {
            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Steel }, PickaxeTier.Steel);   // 1번 칸에 강철
            Hold(1, ItemType.ConveyorStraight, 5);
            var cell = Cell(30, TestDepth, 30);
            StandAt(cell, Facing.North);   // 바닥 블록(돌)을 조준 — 강철로 캘 수 있다
            Assert.IsTrue(bootstrap.Miner.HasTarget && bootstrap.Miner.TargetBreakable, "무대: 캘 수 있는 블록을 조준하지 못했다");
            Interactor.UpdateGhost();
            bool ghostBefore = Yard.Ghost.Visible;

            // 못 캐는 상태(맨손)로 클릭 → 굴착이 시작되지 않으니 선택도 그대로
            bootstrap.Miner.Unequip();
            bootstrap.Miner.Tick(true, 0.05f);
            int afterBareClick = Bar.SelectedIndex;
            bootstrap.Miner.pickaxe = PickaxeTier.Steel;
            bootstrap.Miner.Tick(false, 0f);

            // 좌클릭으로 굴착 시작 → 설치물 선택 해제, 곡괭이 장착은 유지, 진행도는 계속 오른다
            bootstrap.Miner.Tick(true, 0.05f);
            int afterDig = Bar.SelectedIndex; var equipped = bootstrap.Pickaxes.Equipped; bool minerHas = bootstrap.Miner.HasPickaxe;
            float p1 = bootstrap.Miner.Progress01;
            bootstrap.Miner.Tick(true, 0.05f);
            float p2 = bootstrap.Miner.Progress01;
            Interactor.UpdateGhost();
            bool ghostAfter = Yard.Ghost.Visible;

            // 곡괭이 칸을 고른 채 굴착 → 설치물이 아니므로 선택이 남는다
            bootstrap.Miner.Tick(false, 0f);
            Bar.Select(0);
            bootstrap.Miner.Tick(true, 0.05f);
            int pickaxeSlotAfterDig = Bar.SelectedIndex;

            // 광석 칸을 고른 채 굴착 → 그대로
            bootstrap.Miner.Tick(false, 0f);
            Inv.SetSlot(2, ItemType.CopperOre, 3); Bar.Select(2);
            bootstrap.Miner.Tick(true, 0.05f);
            int oreSlotAfterDig = Bar.SelectedIndex;

            Debug.Log($"[검증] 굴착 시작 = 설치물 선택 해제\n" +
                      $"        2번(직진) 고르고 바닥 조준: 고스트={ghostBefore}\n" +
                      $"        맨손으로 클릭(굴착 안 됨): 고른 칸 {afterBareClick + 1}번 (그대로)\n" +
                      $"        강철로 클릭(굴착 시작): SelectedIndex={afterDig}, 장착 {equipped}, 미너 곡괭이={minerHas}, 진행 {p1:0.00}→{p2:0.00}, 고스트={ghostAfter}\n" +
                      $"        곡괭이 칸(1번) 고르고 굴착: {pickaxeSlotAfterDig + 1}번 유지 / 광석 칸(3번) 고르고 굴착: {oreSlotAfterDig + 1}번 유지");

            Assert.IsTrue(ghostBefore);
            Assert.AreEqual(1, afterBareClick, "굴착이 시작되지 않았는데 선택이 풀렸다");
            Assert.AreEqual(Hotbar.None, afterDig, "굴착을 시작했는데 설치물 선택이 안 풀렸다");
            Assert.AreEqual(PickaxeTier.Steel, equipped, "굴착 시작에 곡괭이 장착이 풀렸다");
            Assert.IsTrue(minerHas);
            Assert.Greater(p2, p1, "선택이 풀리면서 굴착이 멈췄다");
            Assert.IsFalse(ghostAfter, "굴착 중인데 고스트가 남아 있다");
            Assert.AreEqual(0, pickaxeSlotAfterDig, "곡괭이 칸은 굴착해도 선택이 남아야 한다");
            Assert.AreEqual(2, oreSlotAfterDig, "광석 칸은 설치 상태가 아니므로 그대로여야 한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 못_깎는_클릭은_굴착_시작이_아니라서_설치물_선택이_안_풀리고_깎을_수_있는_곳에서만_풀린다()
        {
            // B-1: MiningStarted 는 "깎이기 시작할 때" 만 난다 — 맨손·티어 부족·광맥·인벤 가득 광석을 눌러도 안 난다. 핫바가 이걸 듣고 설치물 선택을 푼다.
            var miner = bootstrap.Miner;
            var stage = new MiningRig.Stage(bootstrap, BlockType.WeakStone, -7f);
            Hold(1, ItemType.ConveyorStraight, 5);   // 2번 칸을 고른다 (설치물)
            int started = 0;
            miner.MiningStarted += () => started++;
            var sb = new StringBuilder("[검증] 못 깎는 클릭 = 굴착 시작 아님 (2번 칸 직진 벨트를 고른 채 좌클릭)" + System.Environment.NewLine);

            void Click(string label, int ticks = 4)
            {
                stage.Aim(stage.EyeAt(3f));
                for (int i = 0; i < ticks; i++) miner.Tick(true, 0.05f);
                sb.AppendLine($"        {label}: 사유 {miner.Blocker}, 깎임 가능 {miner.TargetBreakable}, MiningStarted {started}회, 고른 칸 {(Bar.SelectedIndex == Hotbar.None ? "없음" : (Bar.SelectedIndex + 1).ToString())}번, 진행률 {miner.Progress01:0.00}");
            }

            // 맨손 + 돌
            miner.Unequip();
            Click("맨손 + 약한 돌");
            int bare = started, bareSel = Bar.SelectedIndex;

            // 나무 곡괭이 + 암반 A (티어 부족)
            miner.pickaxe = PickaxeTier.Wood;
            MiningRig.FillMaterial(World, stage.TunnelMin(), stage.TunnelMax, BlockType.BedrockA);
            Click("나무 + 암반 A");
            int tier = started, tierSel = Bar.SelectedIndex;

            // 드릴 + 광맥
            miner.pickaxe = PickaxeTier.Drill;
            MiningRig.FillMaterial(World, stage.TunnelMin(), stage.TunnelMax, BlockType.CopperVein);
            Click("드릴 + 구리 광맥");
            int vein = started, veinSel = Bar.SelectedIndex;

            // 나무 곡괭이 + 인벤 가득 광석
            miner.pickaxe = PickaxeTier.Wood;
            MiningRig.FillMaterial(World, stage.TunnelMin(), stage.TunnelMax, BlockType.CopperOre);
            Inv.Add(ItemType.CopperOre, Inv.Capacity);
            Assert.AreEqual(0, Inv.RoomFor(ItemType.CopperOre), "무대: 구리 자리가 없어야 한다");
            Click("나무 + 구리 광석, 인벤 가득");
            int full = started, fullSel = Bar.SelectedIndex;
            Inv.Remove(ItemType.CopperOre, Inv.Capacity);   // 설치물 칸(2번)은 그대로 둔다

            // 깎을 수 있는 곳 — 강철 + 약한 돌
            miner.pickaxe = PickaxeTier.Steel;
            MiningRig.FillMaterial(World, stage.TunnelMin(), stage.TunnelMax, BlockType.WeakStone);
            Click("강철 + 약한 돌");
            float progress1 = miner.Progress01;
            miner.Tick(true, 0.05f);
            float progress2 = miner.Progress01;
            Debug.Log(sb.ToString() + $"        진행률 {progress1:0.00} → {progress2:0.00}");

            Assert.AreEqual(0, bare, "맨손 클릭에 MiningStarted 가 났다");
            Assert.AreEqual(1, bareSel, "맨손 클릭에 설치물 선택이 풀렸다");
            Assert.AreEqual(0, tier, "티어 부족 클릭에 MiningStarted 가 났다");
            Assert.AreEqual(1, tierSel);
            Assert.AreEqual(0, vein, "광맥 클릭에 MiningStarted 가 났다");
            Assert.AreEqual(1, veinSel);
            Assert.AreEqual(0, full, "인벤 가득 광석 클릭에 MiningStarted 가 났다");
            Assert.AreEqual(1, fullSel);
            Assert.AreEqual(1, started, "깎을 수 있는 곳을 누르면 시작이 한 번 나야 한다");
            Assert.AreEqual(Hotbar.None, Bar.SelectedIndex, "깎이기 시작했는데 설치물 선택이 안 풀렸다");
            Assert.Greater(progress1, 0f);
            Assert.Greater(progress2, progress1, "깎는 동안 진행률이 늘어야 한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 곡괭이_칸을_다시_눌러도_장착은_풀리지_않는다()
        {
            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Iron }, PickaxeTier.Iron);   // 1번 칸에 철
            Interactor.SelectHotbar(0);   // 이미 1번이면 해제, 아니면 선택 — 어느 쪽이든 아래서 다시 맞춘다
            if (!Bar.HasSelection) Interactor.SelectHotbar(0);
            var afterSelect = bootstrap.Pickaxes.Equipped;
            Interactor.SelectHotbar(0);   // 같은 키 → 맨손
            var afterToggle = bootstrap.Pickaxes.Equipped; int idx = Bar.SelectedIndex; bool minerHas = bootstrap.Miner.HasPickaxe;

            Debug.Log($"[검증] 곡괭이 칸 토글\n" +
                      $"        1번(철) 선택 → 장착 {afterSelect} / 1 을 다시 → SelectedIndex={idx}, 장착 {afterToggle}, 미너 곡괭이={minerHas}");

            Assert.AreEqual(PickaxeTier.Iron, afterSelect);
            Assert.AreEqual(Hotbar.None, idx, "곡괭이 칸도 같은 키를 다시 누르면 하이라이트는 풀린다");
            Assert.AreEqual(PickaxeTier.Iron, afterToggle, "곡괭이 칸을 해제했더니 장착이 벗겨졌다");
            Assert.IsTrue(minerHas);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 맨손_상태는_저장되고_복원된다()
        {
            Inv.SetSlot(2, ItemType.ConveyorMerge, 4);
            Bar.Select(2);
            Interactor.SelectHotbar(2);   // 맨손
            Assert.AreEqual(Hotbar.None, Bar.SelectedIndex, "무대");

            var save = SaveSystem.Save(World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard, Bar);
            Assert.IsTrue(save.Ok, save.Message);
            Bar.Select(5);
            var load = SaveSystem.Load(World, bootstrap.PlayerController.transform,
                                       bootstrap.PlayerController, bootstrap.Inventory,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock,
                                       savePath, bootstrap.Cart, Yard, Bar);
            yield return null;
            int restored = Bar.SelectedIndex;

            // 옛 파일·깨진 값: 0~8 은 그대로, 범위 밖은 1번
            Bar.Restore(4); int r4 = Bar.SelectedIndex;
            Bar.Restore(99); int r99 = Bar.SelectedIndex;
            Bar.Restore(-1); int rNone = Bar.SelectedIndex;

            Debug.Log($"[검증] 맨손 세이브 왕복 (버전 {SaveFormat.CurrentVersion}, hotbar.selected=-1)\n" +
                      $"        저장 전 맨손 → 6번으로 옮긴 뒤 불러옴 → SelectedIndex={restored}\n" +
                      $"        Restore(4)={r4 + 1}번, Restore(99)={r99 + 1}번(범위 밖 → 1번), Restore(-1)={rNone}");

            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(Hotbar.None, restored, "맨손이 저장·복원되지 않았다");
            Assert.AreEqual(4, r4); Assert.AreEqual(0, r99); Assert.AreEqual(Hotbar.None, rNone);
        }

        [UnityTest]
        public IEnumerator 곡괭이_칸을_고르면_장착된다()
        {
            bootstrap.Pickaxes.Restore(new[] { PickaxeTier.Wood, PickaxeTier.Iron }, PickaxeTier.Wood);
            // 나무는 1번, 철은 2번 칸에 들어갔다. 3번은 다 써서 회색 0 인 강철 칸.
            Inv.SetSlot(2, ItemType.SteelPickaxe, 0);

            Bar.Select(1);
            var afterIron = bootstrap.Pickaxes.Equipped;

            Bar.Select(2);
            var afterSteel = bootstrap.Pickaxes.Equipped;

            Bar.Select(5);   // 빈 칸을 골라도 장착은 그대로다
            var afterEmpty = bootstrap.Pickaxes.Equipped;

            Debug.Log($"[검증] 곡괭이 칸 선택 = 장착\n" +
                      $"        {Inv}\n" +
                      $"        철 칸 선택 → 장착 {afterIron}\n" +
                      $"        강철(회색 0) 칸 선택 → 장착 {afterSteel} (안 바뀌어야 한다)\n" +
                      $"        빈 칸 선택 → 장착 {afterEmpty} (그대로)");

            Assert.AreEqual(PickaxeTier.Iron, afterIron, "보유한 곡괭이를 골랐는데 장착이 안 됐다");
            Assert.AreEqual(PickaxeTier.Iron, afterSteel, "개수 0 인 곡괭이 칸을 골랐는데 장착이 바뀌었다");
            Assert.AreEqual(PickaxeTier.Iron, afterEmpty);
            yield return null;
        }

        /// <summary>광맥 하나를 고르고 추출기 칸을 파낸다 — 플레이어가 파낸 뒤 놓는 것과 같은 무대 (VeinStage, 깊은 쪽부터).</summary>
        bool FindVein(out Vector3Int origin, out BlockType type) => VeinStage.Find(World, out origin, out type);
    }
}
