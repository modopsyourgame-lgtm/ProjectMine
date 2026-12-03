using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 조준 설치 — 설치물은 **조준선이 가리키는 칸**에 놓이고, R 이 방향을 돌리며,
    /// 고스트가 그 자리·그 방향을 그대로 보여준다.
    ///
    /// 그리고 그림 쪽: 벨트끼리 틈 없이 맞닿는지, 추출기가 자기 칸에 앉고 배출구가 벨트 높이인지를
    /// 스크린샷이 아니라 **좌표**로 단언한다.
    /// </summary>
    public class AimPlacementTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        Hotbar Bar => bootstrap.Hotbar;
        PlacementGhost Ghost => bootstrap.Yard.Ghost;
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
            bootstrap.Miner.enabled = false;        // Tick 은 AimRig 가 직접 부른다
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

        Inventory Inv => bootstrap.Inventory;

        /// <summary>핫바 칸에 벨트를 넣고 고른다. 이제 핫바 칸이 곧 재고다.</summary>
        void Select(ConveyorKind kind, int stock, int slot = 0)
        {
            Inv.SetSlot(slot, ItemDatabase.ItemOf(kind), Mathf.Min(stock, Inventory.StackSize));
            if (stock > Inventory.StackSize) Inv.Add(ItemDatabase.ItemOf(kind), stock - Inventory.StackSize);
            Bar.Select(slot);
        }

        int StraightCount => Inv.TotalCount(ItemType.ConveyorStraight);

        /// <summary>철거 좌클릭 뒤 demolitionDelaySeconds 만큼 프레임을 흘려보내고 TickPendingRemovals 를 불러 실제로 걷는다.</summary>
        IEnumerator AdvancePastDemolitionDelay()
        {
            int frames = Mathf.CeilToInt(Interactor.demolitionDelaySeconds / (1f / 60f)) + 1;
            for (int i = 0; i < frames; i++) yield return null;
            Interactor.TickPendingRemovals();
        }

        // ── 1. 조준 칸 ───────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 조준한_칸에_놓인다_네_방향()
        {
            Select(ConveyorKind.Straight, 10);
            var sb = new StringBuilder("[검증] 조준 설치 — 네 방향" + System.Environment.NewLine);
            sb.AppendLine("        바라본 쪽    조준 칸           고스트 칸         놓인 칸           방향");

            int k = 0;
            foreach (Facing f in new[] { Facing.North, Facing.East, Facing.South, Facing.West })
            {
                var cell = Cell(20 + k * 6, TestDepth, 20 + k * 6);
                k++;
                AimRig.AimAtFloor(bootstrap, cell, f);

                Assert.IsTrue(Interactor.TryGetAimCell(out var aim), $"{f} 를 보는데 조준 칸이 없다");
                Interactor.UpdateGhost();
                Vector3Int ghostCell = Ghost.Cell;
                bool ghostVisible = Ghost.Visible;

                Interactor.HandlePlace();
                bool placed = Net.Has(cell);
                Facing facing = placed ? Net.FacingOf(Net.IndexAt(cell)) : Facing.North;

                sb.AppendLine($"        {f.DisplayName(),-8}     {aim}   {ghostCell}   {(placed ? cell.ToString() : "안 놓임"),-16}  {(placed ? facing.DisplayName() : "-")}");

                Assert.AreEqual(cell, aim, "조준 칸이 바닥 위 칸이 아니다");
                Assert.IsTrue(ghostVisible && ghostCell == cell, "고스트가 조준 칸에 안 떴다");
                Assert.IsTrue(placed, $"{cell} 에 안 놓였다");
                Assert.AreEqual(f, facing, "기본 방향이 바라보는 쪽이 아니다");
            }
            sb.AppendLine("        발밑이 아니라 조준선이 가리키는 칸(맞은 블록의 윗면 위)에 놓인다");
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 사거리_5m_밖은_거부된다()
        {
            Select(ConveyorKind.Straight, 10);
            var stand = Cell(30, TestDepth, 20);
            AimRig.Corridor(World, stand, Facing.North, 8);
            AimRig.Stand(bootstrap, stand, Facing.North);

            var sb = new StringBuilder("[검증] 설치 사거리 (굴착과 같은 5m)" + System.Environment.NewLine);
            sb.AppendLine("        앞 칸수   눈→바닥 거리   조준 칸   고스트   놓임");

            var results = new List<(int d, bool aimed, bool placed)>();
            foreach (int d in new[] { 2, 4, 6, 7 })
            {
                var target = stand + Facing.North.Delta() * d;
                AimRig.LookAtFloor(bootstrap, target);
                float dist = Vector3.Distance(bootstrap.PlayerCamera.transform.position,
                                              new Vector3(target.x + 0.5f, target.y, target.z + 0.5f));
                bool aimed = Interactor.TryGetAimCell(out var aim);
                Interactor.UpdateGhost();
                bool ghost = Ghost.Visible;
                int before = Net.Count;
                Interactor.HandlePlace();
                bool placed = Net.Count > before;
                results.Add((d, aimed, placed));
                sb.AppendLine($"        {d,4}      {dist,6:0.00} m     {(aimed ? aim.ToString() : "없음"),-14} {ghost,-6} {placed}");
            }
            sb.AppendLine($"        미너 reach={bootstrap.Miner.reach} m. 조준 레이 하나를 굴착과 나눠 쓴다");
            Debug.Log(sb.ToString());

            Assert.IsTrue(results[0].aimed && results[0].placed, "2칸 앞이 안 놓였다");
            Assert.IsTrue(results[1].aimed && results[1].placed, "4칸 앞이 안 놓였다");
            Assert.IsFalse(results[2].aimed || results[2].placed, "6칸 앞(5m 밖)에 놓였다");
            Assert.IsFalse(results[3].aimed || results[3].placed, "7칸 앞(5m 밖)에 놓였다");
            yield return null;
        }

        // ── 2. 홀드 쓸기 ─────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator Q_홀드는_조준을_쓸며_깔고_철거_모드_Shift_쓸기는_한_번에_걷어낸다()
        {
            Select(ConveyorKind.Straight, 20);
            var stand = Cell(40, TestDepth, 20);
            AimRig.Corridor(World, stand, Facing.North, 5);
            AimRig.Stand(bootstrap, stand, Facing.North);

            // 제자리에서 시선만 1→4칸 앞으로 쓴다. 한 칸에 5프레임씩 머문다.
            var swept = new List<Vector3Int>();
            for (int d = 1; d <= 4; d++)
            {
                var target = stand + Facing.North.Delta() * d;
                AimRig.LookAtFloor(bootstrap, target);
                for (int frame = 0; frame < 5; frame++) Interactor.HandleContinuousPlace();
                swept.Add(target);
            }
            int laid = Net.Count, laidCalls = Interactor.placedConveyors;
            int stockAfterLay = StraightCount;
            bool allNorth = true;
            foreach (var c in swept) allNorth &= Net.Has(c) && Net.FacingOf(Net.IndexAt(c)) == Facing.North;

            var sb = new StringBuilder("[검증] Q/X 홀드 — 제자리에서 조준을 쓸기" + System.Environment.NewLine);
            sb.AppendLine($"        1~4칸 앞을 5프레임씩 훑음 (Q 호출 20회) → 벨트 {laid}개, 설치 {laidCalls}회, 재고 {stockAfterLay}개");
            foreach (var c in swept)
                sb.AppendLine($"          {c}  {(Net.Has(c) ? Net.FacingOf(Net.IndexAt(c)).DisplayName() : "없음")}");

            // 되돌아오며 Shift 쓸기 → 한 번에 묶어 철거 (예전 X 홀드의 칸-사이 보간은 새 방식에 없다 — 9절)
            Interactor.ToggleDemolitionMode();
            for (int d = 4; d >= 1; d--)
            {
                AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * d);
                Interactor.HandleDemolitionSweep();
            }
            int selected = Interactor.DemolitionSelection.Count;
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();   // 좌클릭은 예약일 뿐 — 1초 흔든 뒤에야 실제로 걷힌다
            sb.AppendLine($"        4→1칸 되돌아오며 Shift 쓸기(선택 {selected}개) → 좌클릭 → 1초 뒤 벨트 {Net.Count}개, 철거 {Interactor.removedConveyors}회, " +
                          $"재고 {StraightCount}개");
            Debug.Log(sb.ToString());

            Assert.AreEqual(4, laid, "쓸고 간 4칸에 안 깔렸다");
            Assert.AreEqual(4, laidCalls, "같은 칸에 여러 번 깔렸다");
            Assert.AreEqual(16, stockAfterLay);
            Assert.IsTrue(allNorth, "쓸며 깐 벨트의 방향이 바라본 쪽(북)이 아니다");
            Assert.AreEqual(4, selected, "Shift 쓸기가 4칸을 다 못 주웠다");
            Assert.AreEqual(0, Net.Count, "묶음 철거가 다 걷어내지 못했다");
            Assert.AreEqual(4, Interactor.removedConveyors);
            Assert.AreEqual(20, StraightCount, "재고가 안 돌아왔다");
            yield return null;
        }

        // ── 2b. 홀드 보간 — 한 프레임에 조준이 여러 칸 뛰어도 지나간 칸을 채운다 ──────
        //    기준: 같은 높이(y), 벨트가 흐르는 축 방향 거리 2..4 (사거리 5m 에서 몸을 안 움직이고 앞 줄을 끝에서 끝까지
        //    쓸어도 3 — 그 위에 한 칸 여유), 축에 수직인 어긋남 Q ≤ 1 / X = 0. 사이 칸은 씨앗의 줄을 따른다(행 고정).
        //    하늘·사거리 밖(조준 대상 없음)·다른 높이·줄 이탈을 거치면 사슬이 끊긴다.

        [UnityTest]
        public IEnumerator Q_홀드가_한_프레임에_3칸_뛰면_사이가_채워진다()
        {
            Select(ConveyorKind.Straight, 20);
            var stand = Cell(50, TestDepth, 20);
            AimRig.Corridor(World, stand, Facing.North, 5);
            AimRig.Stand(bootstrap, stand, Facing.North);

            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 1);
            Assert.IsTrue(Interactor.TryGetAimCell(out var a) && a == stand + Facing.North.Delta() * 1);
            Interactor.HandleContinuousPlace();

            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 4);   // 한 프레임에 1 → 4 (체비셰프 3)
            Assert.IsTrue(Interactor.TryGetAimCell(out var b) && b == stand + Facing.North.Delta() * 4);
            Interactor.HandleContinuousPlace();

            var sb = new StringBuilder("[검증] Q 홀드 보간 — 1칸 → 4칸 점프 (호출 2회)" + System.Environment.NewLine);
            bool allNorth = true;
            for (int d = 1; d <= 4; d++)
            {
                var c = stand + Facing.North.Delta() * d;
                bool has = Net.Has(c);
                allNorth &= has && Net.FacingOf(Net.IndexAt(c)) == Facing.North;
                sb.AppendLine($"        {d}칸 앞 {c}: {(has ? Net.FacingOf(Net.IndexAt(c)).DisplayName() : "없음")}");
            }
            sb.AppendLine($"        벨트 {Net.Count}개, 설치 {Interactor.placedConveyors}회, 재고 {StraightCount}개 (수정 전: 2개 / 2회 / 18)");
            Debug.Log(sb.ToString());

            Assert.AreEqual(4, Net.Count, "사이 칸(2, 3)이 안 채워졌다");
            Assert.AreEqual(4, Interactor.placedConveyors);
            Assert.AreEqual(16, StraightCount);
            Assert.IsTrue(allNorth, "사이 칸의 방향이 바라본 쪽이 아니다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Q_홀드가_멀리_뛰면_사이를_채우지_않는다()
        {
            Select(ConveyorKind.Straight, 20);
            var stand = Cell(50, TestDepth, 30);
            AimRig.Corridor(World, stand, Facing.North, 12);
            AimRig.Stand(bootstrap, stand, Facing.North);

            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 1);
            Interactor.HandleContinuousPlace();

            // 사거리 5m 안에서는 같은 자리에서 10칸 떨어진 두 칸을 볼 수 없다 — 몸을 옮겨 점프를 만든다.
            AimRig.Stand(bootstrap, stand + Facing.North.Delta() * 8, Facing.North);
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 11);
            Assert.IsTrue(Interactor.TryGetAimCell(out var far) && far == stand + Facing.North.Delta() * 11);
            Interactor.HandleContinuousPlace();

            int between = 0;
            for (int d = 2; d <= 10; d++) if (Net.Has(stand + Facing.North.Delta() * d)) between++;

            Debug.Log($"[검증] Q 홀드 보간 — 1칸 → 11칸 점프 (체비셰프 10 > 4)\n" +
                      $"        벨트 {Net.Count}개 (1칸·11칸만), 사이 {between}칸 채움 (0 이어야 한다), 설치 {Interactor.placedConveyors}회");

            Assert.AreEqual(0, between, "멀리 점프했는데 사이를 채웠다");
            Assert.AreEqual(2, Net.Count);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Q_홀드가_조준_대상을_잃었다_돌아오면_사이를_채우지_않는다()
        {
            Select(ConveyorKind.Straight, 20);
            var stand = Cell(50, TestDepth, 40);
            AimRig.Corridor(World, stand, Facing.North, 9);
            AimRig.Stand(bootstrap, stand, Facing.North);

            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 1);
            Interactor.HandleContinuousPlace();

            // 8칸 앞 = 사거리 밖 → 조준 대상 없음 (다른 곳을 본 것)
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 8);
            bool lost = !Interactor.TryGetAimCell(out _);
            Interactor.HandleContinuousPlace();

            // 4칸 앞으로 돌아온다 — 1칸과의 거리는 3 이지만 사이에 대상 없음을 거쳤으므로 안 채운다
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 4);
            Interactor.HandleContinuousPlace();

            int between = 0;
            for (int d = 2; d <= 3; d++) if (Net.Has(stand + Facing.North.Delta() * d)) between++;

            Debug.Log($"[검증] Q 홀드 보간 — 1칸 → (사거리 밖, 조준 없음={lost}) → 4칸\n" +
                      $"        벨트 {Net.Count}개 (1칸·4칸만), 사이 {between}칸 채움 (0 이어야 한다)");

            Assert.IsTrue(lost, "8칸 앞은 사거리 밖이어야 한다 — 무대 설정 문제");
            Assert.AreEqual(0, between, "조준을 잃었다 돌아왔는데 사이를 채웠다");
            Assert.AreEqual(2, Net.Count);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Q_홀드가_다른_높이로_뛰면_사이를_채우지_않는다()
        {
            Select(ConveyorKind.Straight, 20);
            var stand = Cell(50, TestDepth, 50);
            AimRig.Corridor(World, stand, Facing.North, 5);
            AimRig.Stand(bootstrap, stand, Facing.North);

            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 1);
            Interactor.HandleContinuousPlace();

            // 4칸 앞에 한 단 높은 턱을 만든다 — 그 윗면을 보면 조준 칸의 y 가 하나 높다
            // (한 단 낮추면 레이가 복도 바닥 윗면에 먼저 맞아 같은 높이 칸이 잡힌다)
            var stepBlock = stand + Facing.North.Delta() * 4;
            CellStage.FillCell(World, stepBlock, BlockType.WeakStone);
            AimRig.LookAtFloor(bootstrap, stepBlock + Vector3Int.up);
            Assert.IsTrue(Interactor.TryGetAimCell(out var aim), "턱 위 칸이 조준되지 않았다");
            Interactor.HandleContinuousPlace();

            int between = 0;
            for (int d = 2; d <= 3; d++) if (Net.Has(stand + Facing.North.Delta() * d)) between++;

            Debug.Log($"[검증] Q 홀드 보간 — 높이가 다른 칸으로 점프 (y {stand.y} → {aim.y})\n" +
                      $"        조준 칸 {aim}, 벨트 {Net.Count}개, 사이 {between}칸 채움 (0 이어야 한다)");

            Assert.AreNotEqual(stand.y, aim.y, "조준 칸의 높이가 달라야 한다 — 무대 설정 문제");
            Assert.AreEqual(0, between, "높이가 다른데 사이를 채웠다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 철거_모드_Shift_쓸기는_한_프레임에_뛴_사이_칸을_채우지_않는다()
        {
            // 예전 X 홀드는 4→1 점프에서 사이(2, 3)까지 채워 걷었다. 새 방식은 프레임마다 지금 조준만 보므로
            // 보간이 없다 — Sweep 을 두 번만 부르면(뛴 사이의 프레임이 없으므로) 딱 본 두 칸만 선택된다(9절).
            Select(ConveyorKind.Straight, 20);
            var stand = Cell(60, TestDepth, 20);   // z 60 에서 북으로 4칸이면 맵(폭 64) 밖이라 x 를 옮긴다
            AimRig.Corridor(World, stand, Facing.North, 5);
            AimRig.Stand(bootstrap, stand, Facing.North);
            for (int d = 1; d <= 4; d++)
            {
                AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * d);
                Interactor.HandleContinuousPlace();
            }
            Assert.AreEqual(4, Net.Count, "무대: 4칸이 안 깔렸다");

            Interactor.ToggleDemolitionMode();
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 4);
            Interactor.HandleDemolitionSweep();
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 1);   // 4 → 1 점프, 사이 프레임 없음
            Interactor.HandleDemolitionSweep();
            int selected = Interactor.DemolitionSelection.Count;
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();

            Debug.Log($"[검증] 철거 모드 Shift 쓸기 — 4칸 → 1칸 점프 (Sweep 호출 2회)\n" +
                      $"        선택 {selected}개(2 여야 — 새 방식은 칸-사이 보간이 없다) → 좌클릭 뒤 1초 뒤 남은 벨트 {Net.Count}개, 재고 {StraightCount}개 (예전 X 홀드였다면 4개가 다 걷혔을 것)");

            Assert.AreEqual(2, selected, "쓸기가 사이 칸(2, 3)까지 주웠다 — 새 방식엔 보간이 없어야 한다");
            Assert.AreEqual(2, Net.Count, "본 적 없는 두 칸(2, 3)이 걷혔다");
            Assert.AreEqual(18, StraightCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Q_홀드_보간은_재고가_떨어지면_거기서_멈춘다()
        {
            Select(ConveyorKind.Straight, 2);   // 딱 2개
            var stand = Cell(60, TestDepth, 30);
            AimRig.Corridor(World, stand, Facing.North, 5);
            AimRig.Stand(bootstrap, stand, Facing.North);

            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 1);
            Interactor.HandleContinuousPlace();
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 4);
            Interactor.HandleContinuousPlace();

            var sb = new StringBuilder("[검증] Q 홀드 보간 — 재고 2 로 1칸 → 4칸 점프" + System.Environment.NewLine);
            for (int d = 1; d <= 4; d++) sb.AppendLine($"        {d}칸 앞: {(Net.Has(stand + Facing.North.Delta() * d) ? "벨트" : "없음")}");
            sb.AppendLine($"        벨트 {Net.Count}개, 설치 {Interactor.placedConveyors}회, 재고 {StraightCount}개 (음수·초과 없이 딱 2개, 사이 칸 순서대로 1·2번 앞)");
            Debug.Log(sb.ToString());

            Assert.AreEqual(2, Net.Count, "재고보다 많이 깔렸거나 적게 깔렸다");
            Assert.AreEqual(2, Interactor.placedConveyors);
            Assert.AreEqual(0, StraightCount);
            Assert.IsTrue(Net.Has(stand + Facing.North.Delta() * 1) && Net.Has(stand + Facing.North.Delta() * 2), "사이 칸 순서대로 채우지 않았다");
            Assert.IsFalse(Net.Has(stand + Facing.North.Delta() * 4), "재고가 없는데 현재 칸에 깔렸다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 라인_끝에서_누른_Q는_거부돼도_홀드의_씨앗이_된다()
        {
            Select(ConveyorKind.Straight, 20);
            var stand = Cell(60, TestDepth, 40);
            AimRig.Corridor(World, stand, Facing.North, 5);
            AimRig.Stand(bootstrap, stand, Facing.North);
            var first = stand + Facing.North.Delta() * 1;
            Assert.GreaterOrEqual(Net.Place(first, ConveyorKind.Straight, Facing.North, true), 0);   // 이미 깔린 라인 끝

            // 라인 끝 벨트 위에서 Q 를 누른다(이미 컨베이어가 있다 → 거부) → 다음 프레임 시선이 4칸으로 뛰었다
            AimRig.LookAtFloor(bootstrap, first);
            Interactor.HandlePlace();
            int afterPress = Net.Count;
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 4);
            Interactor.HandleContinuousPlace();

            Debug.Log($"[검증] 거부된 단발 Q 가 홀드 씨앗이 되는가\n" +
                      $"        라인 끝(벨트 있음)에서 Q: 벨트 {afterPress}개 (거부, 그대로) → 4칸으로 점프한 홀드 1회: 벨트 {Net.Count}개\n" +
                      $"        (씨앗을 허용된 설치에서만 심으면 이 흔한 시작 — 라인을 이어 깔기 — 에서 첫 프레임 사이가 빈다)");

            Assert.AreEqual(1, afterPress, "이미 벨트가 있는 칸에 또 깔렸다");
            Assert.AreEqual(4, Net.Count, "거부된 Q 다음의 점프 사이가 안 채워졌다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Q_홀드_보간의_경계는_4칸이고_가로_쓸기는_벨트_방향_축을_따른다()
        {
            Select(ConveyorKind.Straight, 40);
            var stand = Cell(20, TestDepth, 20);
            AimRig.Corridor(World, stand, Facing.North, 8);
            AimRig.Stand(bootstrap, stand, Facing.North);

            // 경계: 1 → 5 (거리 4) 는 채우고, 다른 복도에서 1 → 6 (거리 5) 는 안 채운다 (사이 칸이 비어 있는 채로)
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 1);
            Interactor.HandleContinuousPlace();
            AimRig.Stand(bootstrap, stand + Facing.North.Delta() * 2, Facing.North);
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 5);
            Interactor.HandleContinuousPlace();
            int laid4 = Net.Count;   // 1,2,3,4,5 → 5개

            var stand5 = Cell(30, TestDepth, 20);
            AimRig.Corridor(World, stand5, Facing.North, 8);
            AimRig.Stand(bootstrap, stand5, Facing.North);
            Interactor.ReleasePlaceHold();
            AimRig.LookAtFloor(bootstrap, stand5 + Facing.North.Delta() * 1);
            Interactor.HandleContinuousPlace();   // 씨앗 1
            AimRig.Stand(bootstrap, stand5 + Facing.North.Delta() * 3, Facing.North);
            AimRig.LookAtFloor(bootstrap, stand5 + Facing.North.Delta() * 6);   // 1 → 6 = 거리 5
            Interactor.HandleContinuousPlace();
            int laid5 = Net.Count - laid4;   // 1 과 6 만 → 2개
            int between5 = 0;
            for (int d = 2; d <= 5; d++) if (Net.Has(stand5 + Facing.North.Delta() * d)) between5++;

            // 가로 쓸기: 북을 보고 R 로 동향 벨트를 들면 축이 x — 3칸 앞 줄을 좌→우로 쓸면 사이가 채워진다
            var row = Cell(40, TestDepth, 20);
            for (int dx = -3; dx <= 3; dx++) AimRig.Corridor(World, row + new Vector3Int(dx, 0, 0), Facing.North, 3);
            AimRig.Stand(bootstrap, row, Facing.North);
            Interactor.ReleasePlaceHold();
            Interactor.HandleRotate();   // 북 → 동
            var left = row + Facing.North.Delta() * 3 + new Vector3Int(-2, 0, 0);
            var right = row + Facing.North.Delta() * 3 + new Vector3Int(2, 0, 0);
            AimRig.LookAtFloor(bootstrap, left);
            Assert.IsTrue(Interactor.TryGetAimCell(out var l) && l == left, "무대: 왼쪽 칸 조준 실패");
            Interactor.HandleContinuousPlace();
            AimRig.LookAtFloor(bootstrap, right);
            Assert.IsTrue(Interactor.TryGetAimCell(out var r) && r == right, "무대: 오른쪽 칸 조준 실패");
            Interactor.HandleContinuousPlace();
            int rowLaid = 0; bool allEast = true;
            for (int dx = -2; dx <= 2; dx++)
            {
                var c = row + Facing.North.Delta() * 3 + new Vector3Int(dx, 0, 0);
                if (!Net.Has(c)) continue;
                rowLaid++; allEast &= Net.FacingOf(Net.IndexAt(c)) == Facing.East;
            }

            // 같은 줄에서 Shift 쓸기 좌→우: 새 방식은 보간이 없으니 축과 무관하게 본 두 칸만 선택된다
            Interactor.ToggleDemolitionMode();
            AimRig.LookAtFloor(bootstrap, left);
            Interactor.HandleDemolitionSweep();
            AimRig.LookAtFloor(bootstrap, right);
            Interactor.HandleDemolitionSweep();
            int rowSelected = Interactor.DemolitionSelection.Count;
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();
            int rowLeft = 0;
            for (int dx = -2; dx <= 2; dx++) if (Net.Has(row + Facing.North.Delta() * 3 + new Vector3Int(dx, 0, 0))) rowLeft++;

            Debug.Log($"[검증] 보간 경계와 가로 쓸기 (K={Interactor.sweepFillMaxCells})\n" +
                      $"        1→5 (거리 4): 벨트 {laid4}개 (5 여야) / 빈 복도에서 1→6 (거리 5): {laid5}개, 사이 {between5}칸 (2 / 0 이어야)\n" +
                      $"        북을 보고 R(동향) 로 3칸 앞 줄 x-2 → x+2: Q 홀드로 그 줄에 {rowLaid}개, 전부 동향={allEast}\n" +
                      $"        같은 줄에서 Shift 쓸기 x-2 → x+2: 선택 {rowSelected}개(2 여야) → 좌클릭 뒤 남은 {rowLeft}개 (3 이어야 — 새 방식은 보간이 없다)");

            Assert.AreEqual(5, laid4, "거리 4 점프의 사이가 안 채워졌다");
            Assert.AreEqual(2, laid5, "거리 5 점프의 사이를 채웠다");
            Assert.AreEqual(0, between5);
            Assert.AreEqual(5, rowLaid, "벨트 방향 축(x) 으로 쓴 가로 줄이 안 채워졌다");
            Assert.IsTrue(allEast);
            Assert.AreEqual(2, rowSelected, "Shift 쓸기가 본 적 없는 사이 칸까지 주웠다");
            Assert.AreEqual(3, rowLeft, "Shift 쓸기가 사이 칸까지 지웠다 — 새 방식엔 보간이 없어야 한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator Q_홀드_보간은_씨앗의_줄을_따르고_어긋남이_2칸이면_채우지_않는다()
        {
            Select(ConveyorKind.Straight, 40);
            var stand = Cell(20, TestDepth, 30);
            for (int dx = -2; dx <= 2; dx++) AimRig.Corridor(World, stand + new Vector3Int(dx, 0, 0), Facing.North, 6);
            AimRig.Stand(bootstrap, stand, Facing.North);
            var N = Facing.North.Delta();

            // 어긋남 1: (x,1) → (x+1,4). 행 고정이면 사이는 씨앗의 열 x 에 (x,2),(x,3). 8-연결 현이면 (x,2),(x+1,3) 이 된다
            AimRig.LookAtFloor(bootstrap, stand + N * 1);
            Interactor.HandleContinuousPlace();
            AimRig.LookAtFloor(bootstrap, stand + N * 4 + new Vector3Int(1, 0, 0));
            Interactor.HandleContinuousPlace();
            bool x2 = Net.Has(stand + N * 2), x3 = Net.Has(stand + N * 3);
            bool x1_2 = Net.Has(stand + N * 2 + new Vector3Int(1, 0, 0)), x1_3 = Net.Has(stand + N * 3 + new Vector3Int(1, 0, 0));
            int laidDrift1 = Net.Count;

            // 어긋남 2: 씨앗 (x,1) 로 다시 시작해 (x+2,4) → 다른 줄을 본 것 — 사이를 안 채운다
            Interactor.ReleasePlaceHold();
            AimRig.LookAtFloor(bootstrap, stand + N * 1);
            Interactor.HandleContinuousPlace();   // 이미 있음, 씨앗만
            AimRig.LookAtFloor(bootstrap, stand + N * 4 + new Vector3Int(2, 0, 0));
            Interactor.HandleContinuousPlace();
            int laidDrift2 = Net.Count - laidDrift1;

            Debug.Log($"[검증] 행 고정 보간\n" +
                      $"        (x,1) → (x+1,4): 씨앗 열 (x,2)={x2} (x,3)={x3} / 옆 열 (x+1,2)={x1_2} (x+1,3)={x1_3}, 벨트 {laidDrift1}개 (4 여야)\n" +
                      $"        (x,1) → (x+2,4): 추가 {laidDrift2}개 (1 이면 사이 안 채움)\n" +
                      $"        (8-연결 현이면 (x+1,3) 이 깔려 같은 방향 벨트가 대각으로 끊긴다)");

            Assert.IsTrue(x2 && x3, "사이 칸이 씨앗의 열에 안 깔렸다");
            Assert.IsFalse(x1_2 || x1_3, "사이 칸이 옆 열로 새어 대각 계단이 됐다");
            Assert.AreEqual(4, laidDrift1);
            Assert.AreEqual(1, laidDrift2, "어긋남 2칸인데 사이를 채웠다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 철거_모드_묶음_철거는_자리가_모자라면_들어가는_만큼만_걷고_나머지는_남긴다()
        {
            Select(ConveyorKind.Straight, 20);
            var stand = Cell(20, TestDepth, 40);
            AimRig.Corridor(World, stand, Facing.North, 5);
            AimRig.Stand(bootstrap, stand, Facing.North);
            for (int d = 1; d <= 4; d++) { AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * d); Interactor.HandleContinuousPlace(); }
            Assert.AreEqual(4, Net.Count, "무대");

            // 직진 자리 딱 1개 — 4칸을 한꺼번에 선택해도 좌클릭 한 번엔 1개만 들어간다
            for (int i = 0; i < Inv.SlotCount; i++) Inv.SetSlot(i, ItemType.IronOre, 100);
            Inv.SetSlot(0, ItemType.ConveyorStraight, 99);
            int Total() => Inv.TotalCount(ItemType.ConveyorStraight) + Net.Count;
            int before = Total();

            Interactor.ToggleDemolitionMode();
            for (int d = 1; d <= 4; d++) { AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * d); Interactor.HandleDemolitionSweep(); }
            int selected = Interactor.DemolitionSelection.Count;
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();   // 좌클릭은 예약 — 1초 흔든 뒤에야 자리 부족 판정이 실행된다
            int afterFirstClick = Net.Count; string notice = bootstrap.Hud.BlockerText;

            Inv.SetSlot(1, ItemType.None, 0);   // 자리가 한 칸(100개분) 더 생김 — 남은 셋이 다 들어가고도 남는다
            for (int d = 1; d <= 4; d++) { AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * d); Interactor.HandleDemolitionSweep(); }
            int selected2 = Interactor.DemolitionSelection.Count;   // d=1 은 이미 없으니 나머지 셋만 다시 잡혀야 한다
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();
            int afterSecondClick = Net.Count;

            Debug.Log($"[검증] 묶음 철거 — 자리 모자람 (직진 자리 1)\n" +
                      $"        4칸 선택({selected}개) → 좌클릭 → 1초 뒤: 남은 벨트 {afterFirstClick}개 (3 이어야 — 1개만 들어갔다), 안내 \"{notice}\"\n" +
                      $"        자리 하나 더 낸 뒤 재선택({selected2}개) → 좌클릭 → 1초 뒤: 남은 벨트 {afterSecondClick}개, 총량 {Total()}/{before}");

            Assert.AreEqual(4, selected, "Shift 쓸기가 4칸을 다 못 주웠다");
            Assert.AreEqual(3, afterFirstClick, "자리 1개인데 여러 개가 철거됐다");
            StringAssert.Contains("1개 철거", notice); StringAssert.Contains("못 걷었다", notice);
            Assert.AreEqual(3, selected2, "무대: 남은 3칸이 다시 선택되지 않았다 — 이미 걷힌 칸이 다시 잡혔을 수 있다");
            Assert.AreEqual(0, afterSecondClick, "자리가 생겼는데 나머지가 안 걷혔다");
            Assert.AreEqual(before, Total());
            yield return null;
        }

        // ── 2c. 조준 대상이 없으면 설치 안내가 사라진다 ─────────────────────────

        [UnityTest]
        public IEnumerator 설치물을_들고_조준_대상이_없으면_안내가_사라진다()
        {
            Select(ConveyorKind.Straight, 10);
            var hud = bootstrap.Hud;
            var stand = Cell(30, TestDepth, 20);
            AimRig.Corridor(World, stand, Facing.North, 8);
            AimRig.Stand(bootstrap, stand, Facing.North);

            // 2칸 앞 바닥 — 조준 칸 있음
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 2);
            Interactor.UpdateBlockerNotice(); Interactor.UpdateCrosshair();
            bool nearAimed = Interactor.TryGetAimCell(out _);
            bool nearVisible = hud.BlockerVisible; string nearText = hud.BlockerText; bool nearCross = hud.CrosshairAimed;

            // 8칸 앞 = 5m 밖 — 복셀 히트 없음, 지하라 지면 평면도 없음 → 조준 대상 없음
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 8);
            Interactor.UpdateBlockerNotice(); Interactor.UpdateCrosshair();
            bool farAimed = Interactor.TryGetAimCell(out _);
            bool farVisible = hud.BlockerVisible; string farText = hud.BlockerText; bool farCross = hud.CrosshairAimed;

            // 상자도 같다
            Inv.SetSlot(1, ItemType.StorageBox, 1); Bar.Select(1);
            Interactor.UpdateBlockerNotice();
            bool boxFarVisible = hud.BlockerVisible;

            // 추출기를 들고 흙(광맥 아님)을 보면 "광맥을 조준해야 한다" 는 남는다 — 조준 대상은 있으니까
            Inv.SetSlot(2, ItemType.ExtractorPortable, 1); Bar.Select(2);
            var dirt = stand + Facing.North.Delta() * 2 + Vector3Int.down;
            CellStage.FillCell(World, dirt, BlockType.Dirt);
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 2);
            Interactor.UpdateBlockerNotice();
            bool extractorOnDirtVisible = hud.BlockerVisible; string extractorText = hud.BlockerText;
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 8);
            Interactor.UpdateBlockerNotice();
            bool extractorFarVisible = hud.BlockerVisible;

            // 돌아오면 다시 뜬다
            Bar.Select(0);
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 2);
            Interactor.UpdateBlockerNotice();
            bool backVisible = hud.BlockerVisible;

            // 하늘을 본 채 Q 를 누르면 이유가 뜨고(상시 안내가 덮지 않는다), noticeHoldSeconds 동안 남았다가 사라진다.
            // 그 사이에 상시 안내가 할 말이 생기면(바닥을 봄) 그것이 대신한다
            Interactor.noticeHoldSeconds = 0.3f;
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 8);
            Interactor.HandlePlace();
            Interactor.UpdateBlockerNotice();   // 같은 프레임 — Update 순서와 같다
            string pressText = hud.BlockerText;
            yield return null;
            Interactor.UpdateBlockerNotice();
            bool pressHeld = hud.BlockerVisible && hud.BlockerText == pressText;
            yield return new WaitForSecondsRealtime(0.4f);
            Interactor.UpdateBlockerNotice();
            bool pressGone = !hud.BlockerVisible;
            Interactor.HandlePlace();   // 다시 하늘 Q → 이유가 뜬 채 바닥을 보면 설치 안내가 대신한다
            AimRig.LookAtFloor(bootstrap, stand + Facing.North.Delta() * 2);
            yield return null;
            Interactor.UpdateBlockerNotice();
            string replacedText = hud.BlockerText;

            Debug.Log($"[검증] 설치 안내와 조준 대상 (고스트·크로스헤어와 같은 판정)\n" +
                      $"        직진 2칸 앞: 조준={nearAimed} 크로스헤어 진함={nearCross} 안내={nearVisible} \"{nearText}\"\n" +
                      $"        직진 8칸 앞(5m 밖): 조준={farAimed} 크로스헤어 진함={farCross} 안내={farVisible} \"{farText}\"\n" +
                      $"        상자 8칸 앞: 안내={boxFarVisible}\n" +
                      $"        추출기로 흙 조준: 안내={extractorOnDirtVisible} \"{extractorText}\" / 8칸 앞: 안내={extractorFarVisible}\n" +
                      $"        다시 2칸 앞: 안내={backVisible}\n" +
                      $"        하늘 보며 Q: \"{pressText}\" — 다음 프레임 유지={pressHeld}, 0.4초 뒤 사라짐={pressGone}, 유지 중 바닥을 보면 \"{replacedText}\"\n" +
                      $"        (수정 전: 8칸 앞에서도 \"바닥을 조준해야 한다 (5m 안)\" 가 계속 떴다)");

            Assert.IsTrue(nearAimed && nearVisible, "바닥을 보는데 설치 안내가 없다");
            StringAssert.Contains("[Q]", nearText);
            Assert.IsFalse(farAimed, "8칸 앞은 조준 대상이 없어야 한다 — 무대 설정 문제");
            Assert.IsFalse(farVisible, "조준 대상이 없는데 설치 안내가 남아 있다");
            Assert.AreEqual(farCross, farVisible, "크로스헤어 농도와 안내가 따로 논다");
            Assert.IsFalse(boxFarVisible, "상자를 들고 조준 대상이 없는데 안내가 남아 있다");
            Assert.IsTrue(extractorOnDirtVisible, "추출기를 들고 흙을 보면 광맥을 조준하라는 안내가 있어야 한다");
            StringAssert.Contains("광맥", extractorText);
            Assert.IsFalse(extractorFarVisible, "추출기를 들고 조준 대상이 없는데 안내가 남아 있다");
            Assert.IsTrue(backVisible, "돌아왔는데 안내가 다시 안 뜬다");
            StringAssert.Contains("조준", pressText);
            Assert.IsTrue(pressHeld, "Q 의 이유가 1프레임 만에 지워졌다 — 읽을 수 없다");
            Assert.IsTrue(pressGone, "Q 의 이유가 유지 시간이 지나도 남아 있다");
            StringAssert.Contains("[Q]", replacedText);
        }

        // ── 2d. 추출기 칸이 묻혀 있으면 거부 ────────────────────────────────

        [UnityTest]
        public IEnumerator 추출기_칸이_묻혀_있으면_거부되고_파내면_놓인다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type), "시험용 광맥을 못 찾았다");
            var cell = Extractor.CellOf(origin);
            CellStage.SurfaceFill(World, cell, BlockType.Dirt);   // 묻힌 상태를 확실히 만든다
            World.FlushDirtyChunks();
            Assert.IsTrue(CellStage.IsSolid(World, cell), "무대: 추출기 칸이 고체가 아니다");

            Inv.SetSlot(0, ItemType.ExtractorPortable, 1);
            Bar.Select(0);

            // 광맥 남쪽 면을 본다 (HotbarTests 와 같은 방식 — VeinStage)
            VeinStage.AimAtVein(bootstrap, origin);
            bootstrap.Miner.Tick(false, 0f);
            Assert.IsTrue(Interactor.AimingAtVein(), "광맥을 조준하지 못했다 — 무대 설정 문제");

            bool canBuried = Yard.CanInstallExtractor(origin, type, out string whyBuried);
            Assert.IsTrue(Interactor.TryGetPlan(out var plan));
            Interactor.UpdateGhost();
            bool ghostAllowedBuried = Ghost.Allowed;
            Interactor.HandlePlace();
            int countBuried = Yard.ExtractorCount;
            int stockBuried = Inv.GetSlot(0).Count;

            CellStage.ClearCell(World, cell);
            World.FlushDirtyChunks();
            bootstrap.Miner.Tick(false, 0f);
            bool canDug = Yard.CanInstallExtractor(origin, type, out _);
            Assert.IsTrue(Interactor.TryGetPlan(out var plan2));
            Interactor.HandlePlace();
            int countDug = Yard.ExtractorCount;
            var e = Yard.ExtractorOn(origin);

            Debug.Log($"[검증] 추출기 칸이 묻힌 광맥 (광맥 {origin} {type}, 추출기 칸 {cell})\n" +
                      $"        묻힌 채: CanInstall={canBuried} 사유=\"{whyBuried}\" 계획 허용={plan.Allowed} 고스트 허용={ghostAllowedBuried} → Q 후 {countBuried}대, 핫바 1번 {stockBuried}개\n" +
                      $"        파낸 뒤: CanInstall={canDug} 계획 허용={plan2.Allowed} → Q 후 {countDug}대, 발 {(e != null ? e.transform.position.ToString() : "-")} (기대 {Extractor.FootOf(origin)})\n" +
                      $"        (수정 전: 묻힌 채로도 설치되어 흙 속에 보이지 않게 섰다)");

            Assert.IsFalse(canBuried, "칸이 묻혀 있는데 설치 가능이라 한다");
            StringAssert.Contains("파", whyBuried);
            Assert.IsFalse(plan.Allowed);
            Assert.IsFalse(ghostAllowedBuried, "묻힌 칸인데 고스트가 초록이다");
            Assert.AreEqual(0, countBuried, "묻힌 칸에 추출기가 설치됐다");
            Assert.AreEqual(1, stockBuried, "거부됐는데 재고가 빠졌다");
            Assert.IsTrue(canDug);
            Assert.IsTrue(plan2.Allowed);
            Assert.AreEqual(1, countDug, "파냈는데 설치가 안 된다");
            Assert.IsNotNull(e);
            Assert.AreEqual(Extractor.FootOf(origin), e.transform.position);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 추출기_칸_거부_사유는_벨트_상자_광맥으로_갈린다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type));   // 헬퍼가 칸을 파 둔다
            var cell = Extractor.CellOf(origin);

            Assert.GreaterOrEqual(Net.Place(cell, ConveyorKind.Straight, Facing.North, true), 0, "무대: 추출기 칸에 벨트를 못 놓았다");
            bool beltOk = Yard.CanInstallExtractor(origin, type, out string whyBelt);
            Net.Remove(cell);

            Inv.Add(ItemType.StorageBox, 1);
            var box = Yard.InstallBox(cell);
            Assert.IsNotNull(box, "무대: 추출기 칸에 상자를 못 놓았다");
            bool boxOk = Yard.CanInstallExtractor(origin, type, out string whyBox);
            Yard.RemoveBox(box);

            CellStage.SurfaceFill(World, cell, BlockType.CopperVein);   // 다른 광맥이 추출기 자리를 막은 모양 (고체 + 광맥 재질)
            bool veinOk = Yard.CanInstallExtractor(origin, type, out string whyVein);
            CellStage.ClearCell(World, cell);
            bool clearOk = Yard.CanInstallExtractor(origin, type, out string whyClear);

            Debug.Log($"[검증] 추출기 칸 거부 사유 (칸 {cell})\n" +
                      $"        벨트: {beltOk} \"{whyBelt}\" / 상자: {boxOk} \"{whyBox}\" / 광맥 블록: {veinOk} \"{whyVein}\" / 비움: {clearOk} \"{whyClear}\"");

            Assert.IsFalse(beltOk); StringAssert.Contains("컨베이어", whyBelt);
            Assert.IsFalse(boxOk); StringAssert.Contains("상자", whyBox);
            Assert.IsFalse(veinOk); StringAssert.Contains("광맥", whyVein);
            StringAssert.DoesNotContain("파내", whyVein);   // 파낼 수 없는 것을 파내라고 하면 안 된다
            Assert.IsTrue(clearOk);
            yield return null;
        }

        // ── 3. R 회전 ────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator R이_90도씩_돌리고_고스트와_실물이_같다()
        {
            Select(ConveyorKind.Straight, 10);
            var cell = Cell(20, TestDepth, 40);
            AimRig.AimAtFloor(bootstrap, cell, Facing.North);

            var sb = new StringBuilder("[검증] R 회전 (북을 본 채 직진)" + System.Environment.NewLine);
            sb.AppendLine("        R 횟수   고스트 방향");
            var seen = new List<Facing>();
            for (int r = 0; r <= 4; r++)
            {
                Interactor.UpdateGhost();
                seen.Add(Ghost.Facing);
                sb.AppendLine($"        {r,4}      {Ghost.Facing.DisplayName()}");
                Interactor.HandleRotate();
            }
            // 위 루프가 5번 눌러 한 바퀴 + 1 = 동. 놓아서 실물과 맞춰 본다.
            Interactor.UpdateGhost();
            var ghostFacing = Ghost.Facing;
            Interactor.HandlePlace();
            var real = Net.FacingOf(Net.IndexAt(cell));
            sb.AppendLine($"        5번 누른 뒤 놓음 → 고스트 {ghostFacing.DisplayName()} / 실물 {real.DisplayName()}");

            // 다른 것을 들면 회전이 풀린다 (회전은 든 것에 붙는다)
            Select(ConveyorKind.Merge, 1, slot: 1);
            var cell2 = cell + new Vector3Int(3, 0, 0);
            AimRig.AimAtFloor(bootstrap, cell2, Facing.North);
            Interactor.UpdateGhost();
            sb.AppendLine($"        병합(칸 1)으로 바꾼 뒤 고스트 방향 {Ghost.Facing.DisplayName()} (기본 북으로 돌아와야 한다)");
            Debug.Log(sb.ToString());

            CollectionAssert.AreEqual(
                new[] { Facing.North, Facing.East, Facing.South, Facing.West, Facing.North }, seen,
                "R 이 90도씩 시계방향으로 돌지 않는다");
            Assert.AreEqual(Facing.East, ghostFacing);
            Assert.AreEqual(ghostFacing, real, "고스트가 보여준 방향과 놓인 방향이 다르다");
            Assert.AreEqual(Facing.North, Ghost.Facing, "다른 것을 들었는데 회전이 남아 있다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 좌측_우측은_바라보는_방향에서_꺾이고_R로_돈다()
        {
            // 동쪽으로 깔던 라인 끝에서 동쪽을 본 채 좌측을 놓으면 북쪽으로 나가야 한다.
            var leftCell = Cell(30, TestDepth, 40);
            Select(ConveyorKind.TurnLeft, 5);
            AimRig.AimAtFloor(bootstrap, leftCell, Facing.East);
            Interactor.UpdateGhost();
            var leftGhost = (Ghost.Kind, Ghost.Facing);
            Interactor.HandlePlace();
            int li = Net.IndexAt(leftCell);
            var leftInputs = new Vector3Int[3];
            ConveyorSpec.Inputs(ConveyorKind.TurnLeft, Net.FacingOf(li), leftCell, leftInputs, out int ln);

            var rightCell = Cell(34, TestDepth, 40);
            Select(ConveyorKind.TurnRight, 5, slot: 1);
            AimRig.AimAtFloor(bootstrap, rightCell, Facing.East);
            Interactor.UpdateGhost();
            var rightGhost = (Ghost.Kind, Ghost.Facing);
            Interactor.HandlePlace();
            int ri = Net.IndexAt(rightCell);

            // R 한 번 — 좌측 전체가 90도 돈다 (출구 북 → 동, 입구 서 → 북)
            var turnedCell = Cell(38, TestDepth, 40);
            Bar.Select(0);
            AimRig.AimAtFloor(bootstrap, turnedCell, Facing.East);
            Interactor.HandleRotate();
            Interactor.UpdateGhost();
            var turnedGhost = Ghost.Facing;
            Interactor.HandlePlace();
            int ti = Net.IndexAt(turnedCell);
            var turnedInputs = new Vector3Int[3];
            ConveyorSpec.Inputs(ConveyorKind.TurnLeft, Net.FacingOf(ti), turnedCell, turnedInputs, out _);

            Debug.Log("[검증] 좌측/우측 기본 방향 (동쪽을 본 채)\n" +
                      $"        좌측: 고스트 {leftGhost.Item1} {leftGhost.Item2.DisplayName()} → 실물 출구 {Net.FacingOf(li).DisplayName()}, " +
                      $"입구 칸 {leftInputs[0]} (= 서쪽 이웃 {leftCell + Facing.West.Delta()})\n" +
                      $"        우측: 고스트 {rightGhost.Item1} {rightGhost.Item2.DisplayName()} → 실물 출구 {Net.FacingOf(ri).DisplayName()}\n" +
                      $"        좌측 + R 1회: 고스트 {turnedGhost.DisplayName()} → 실물 출구 {Net.FacingOf(ti).DisplayName()}, 입구 칸 {turnedInputs[0]}\n" +
                      "        좌측·우측은 별개 종류(핫바 칸)로 두고 R 은 ㄱ자 전체를 돌린다. 한 키로 8가지를 돌리면 못 쓴다");

            Assert.AreEqual(ConveyorKind.TurnLeft, leftGhost.Item1);
            Assert.AreEqual(Facing.North, leftGhost.Item2, "동쪽을 보며 놓은 좌측의 출구가 북이 아니다");
            Assert.AreEqual(Facing.North, Net.FacingOf(li));
            Assert.AreEqual(leftCell + Facing.West.Delta(), leftInputs[0], "좌측 입구가 걸어온 쪽(서)이 아니다");
            Assert.AreEqual(Facing.South, rightGhost.Item2, "동쪽을 보며 놓은 우측의 출구가 남이 아니다");
            Assert.AreEqual(Facing.South, Net.FacingOf(ri));
            Assert.AreEqual(Facing.East, turnedGhost);
            Assert.AreEqual(Facing.East, Net.FacingOf(ti));
            Assert.AreEqual(turnedCell + Facing.North.Delta(), turnedInputs[0]);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 수직은_R로_올림_내림을_뒤집는다()
        {
            Select(ConveyorKind.Vertical, 5);
            var a = Cell(44, TestDepth, 40);
            AimRig.AimAtFloor(bootstrap, a, Facing.North);
            Interactor.UpdateGhost();
            bool ghostUp0 = Ghost.LiftUp;
            Interactor.HandleRotate();
            Interactor.UpdateGhost();
            bool ghostUp1 = Ghost.LiftUp;
            Interactor.HandlePlace();
            bool realUp1 = Net.LiftsUp(Net.IndexAt(a));

            Interactor.HandleRotate();
            var b = Cell(46, TestDepth, 40);
            AimRig.AimAtFloor(bootstrap, b, Facing.North);
            Interactor.UpdateGhost();
            bool ghostUp2 = Ghost.LiftUp;
            Interactor.HandlePlace();
            bool realUp2 = Net.LiftsUp(Net.IndexAt(b));

            Debug.Log("[검증] 수직 컨베이어의 R\n" +
                      $"        기본 올림={ghostUp0} → R → 올림={ghostUp1} (실물 {realUp1}) → R → 올림={ghostUp2} (실물 {realUp2})\n" +
                      "        예전엔 20도 넘게 내려다보면 내림이었는데, 조준 설치는 늘 내려다보므로 그 규칙은 못 쓴다");

            Assert.IsTrue(ghostUp0, "기본이 올림이 아니다");
            Assert.IsFalse(ghostUp1); Assert.IsFalse(realUp1, "고스트는 내림인데 실물은 올림이다");
            Assert.IsTrue(ghostUp2); Assert.IsTrue(realUp2);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 고스트와_실물이_회전을_섞어도_일치한다()
        {
            var kinds = new[] { ConveyorKind.Straight, ConveyorKind.TurnLeft, ConveyorKind.TurnRight,
                                ConveyorKind.Merge, ConveyorKind.Split, ConveyorKind.Vertical };
            for (int i = 0; i < kinds.Length; i++) Select(kinds[i], 10, slot: i);

            int agree = 0, total = 0;
            var sb = new StringBuilder("[검증] 고스트 = 실물 (종류·R 횟수·바라본 쪽을 섞어 12칸)" + System.Environment.NewLine);
            for (int n = 0; n < 12; n++)
            {
                var cell = Cell(12 + n * 4, TestDepth, 50);
                var look = (Facing)(n % 4);
                Bar.Select(n % kinds.Length);
                AimRig.AimAtFloor(bootstrap, cell, look);
                for (int r = 0; r < n % 4; r++) Interactor.HandleRotate();

                Interactor.UpdateGhost();
                var g = (Ghost.Cell, Ghost.Kind, Ghost.Facing, Ghost.LiftUp, Ghost.Allowed);
                Interactor.HandlePlace();
                int i = Net.IndexAt(cell);
                bool placed = i >= 0;
                var real = placed ? (Net.CellOf(i), Net.KindOf(i), Net.FacingOf(i), Net.LiftsUp(i), true) : default;

                bool same = g.Allowed == placed && (!placed || g == real);
                total++; if (same) agree++;
                sb.AppendLine($"        {ConveyorSpec.DisplayName(g.Kind),-6} 본 쪽 {look.DisplayName()} R{n % 4}  " +
                              $"고스트 {g.Facing.DisplayName()}{(g.Kind == ConveyorKind.Vertical ? (g.LiftUp ? "↑" : "↓") : "")}  " +
                              $"실물 {(placed ? real.Item3.DisplayName() + (real.Item2 == ConveyorKind.Vertical ? (real.Item4 ? "↑" : "↓") : "") : "없음")}  {(same ? "일치" : "불일치")}");
            }
            sb.AppendLine($"        {total}칸 중 {agree}칸 일치");
            Debug.Log(sb.ToString());
            Assert.AreEqual(total, agree, "고스트가 보여준 것과 놓인 것이 다르다");
            yield return null;
        }

        // ── 4. 그림 좌표 ─────────────────────────────────────────────────────

        static Bounds BoundsOf(Matrix4x4 m)
        {
            // 큐브 프리미티브(±0.5)를 TRS 로 변환한 AABB
            var b = new Bounds(m.MultiplyPoint3x4(Vector3.zero), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? -0.5f : 0.5f, (i & 2) == 0 ? -0.5f : 0.5f, (i & 4) == 0 ? -0.5f : 0.5f);
                b.Encapsulate(m.MultiplyPoint3x4(corner));
            }
            return b;
        }

        static Bounds Union(List<Matrix4x4> parts)
        {
            var b = BoundsOf(parts[0]);
            for (int i = 1; i < parts.Count; i++) b.Encapsulate(BoundsOf(parts[i]));
            return b;
        }

        [UnityTest]
        public IEnumerator 벨트가_틈_없이_이어진다_좌표()
        {
            // 동쪽 직진 2 → 좌측(출구 북) → 북쪽 직진
            var a = new Vector3Int(10, 0, 10);
            var b = a + Facing.East.Delta();
            var c = b + Facing.East.Delta();          // 좌측
            var d = c + Facing.North.Delta();

            List<Matrix4x4> P(ConveyorKind k, Facing f, Vector3Int cell, out List<Matrix4x4> stripe)
            {
                var plate = new List<Matrix4x4>(); stripe = new List<Matrix4x4>(); var chev = new List<Matrix4x4>();
                ConveyorShape.Emit(k, f, true, cell, plate, stripe, chev);
                return plate;
            }

            var pa = P(ConveyorKind.Straight, Facing.East, a, out var sa);
            var pb = P(ConveyorKind.Straight, Facing.East, b, out var sb_);
            var pc = P(ConveyorKind.TurnLeft, Facing.North, c, out var sc);
            var pd = P(ConveyorKind.Straight, Facing.North, d, out var sd);

            Bounds A = Union(pa), B = Union(pb), C = Union(pc), D = Union(pd);
            Bounds SA = Union(sa), SB = Union(sb_), SC = Union(sc), SD = Union(sd);

            // 좌측의 두 반쪽: 서쪽 가장자리에 닿는 입구 팔, 북쪽 가장자리에 닿는 출구 팔
            Bounds cIn = BoundsOf(sc[0]), cOut = BoundsOf(sc[1]);

            const float eps = 1e-4f;
            var log = new StringBuilder("[검증] 벨트 이음매 좌표 (동 직진 → 동 직진 → 좌측 → 북 직진)" + System.Environment.NewLine);
            log.AppendLine($"        판   A x[{A.min.x:0.##},{A.max.x:0.##}]  B x[{B.min.x:0.##},{B.max.x:0.##}]  C x[{C.min.x:0.##},{C.max.x:0.##}] z[{C.min.z:0.##},{C.max.z:0.##}]  D z[{D.min.z:0.##},{D.max.z:0.##}]");
            log.AppendLine($"        줄무늬  B 동쪽 끝 x={SB.max.x:0.##} / C 입구 팔 x[{cIn.min.x:0.##},{cIn.max.x:0.##}] z[{cIn.min.z:0.##},{cIn.max.z:0.##}]");
            log.AppendLine($"                C 출구 팔 z[{cOut.min.z:0.##},{cOut.max.z:0.##}] / D 남쪽 끝 z={SD.min.z:0.##}");
            log.AppendLine($"        판 두께 {ConveyorShape.PlateHeight}, 줄무늬 폭 {ConveyorShape.StripeWidth}, 덱 높이 {ConveyorShape.DeckHeight}");
            Debug.Log(log.ToString());

            Assert.AreEqual(A.max.x, B.min.x, eps, "A-B 판 사이가 벌어졌다");
            Assert.AreEqual(B.max.x, C.min.x, eps, "B-C 판 사이가 벌어졌다");
            Assert.AreEqual(C.max.z, D.min.z, eps, "C-D 판 사이가 벌어졌다");
            Assert.AreEqual(1f, A.size.x, eps, "판이 칸을 꽉 채우지 않는다");

            Assert.AreEqual(SB.max.x, cIn.min.x, eps, "직진 줄무늬와 좌측 입구 팔이 안 닿는다");
            Assert.AreEqual(SB.center.z, cIn.center.z, eps, "입구 팔이 앞 벨트 줄무늬와 어긋나 있다");
            Assert.AreEqual(cOut.max.z, SD.min.z, eps, "좌측 출구 팔과 다음 직진 줄무늬가 안 닿는다");
            Assert.AreEqual(cIn.max.x, c.x + 0.5f, eps, "입구 팔이 칸 중심까지 오지 않는다");
            Assert.AreEqual(cOut.min.z, c.z + 0.5f, eps, "출구 팔이 칸 중심에서 시작하지 않는다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 추출기가_칸_안에_앉고_배출구가_벨트_높이다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type), "시험용 광맥을 못 찾았다");
            var eCell = Extractor.CellOf(origin);

            Inv.Add(ItemType.ExtractorLarge, 1);
            var e = Yard.InstallExtractor(origin, type, ExtractorTier.Large);
            Assert.IsNotNull(e);

            var body = e.transform.Find("Body");
            Bounds bodyB = new Bounds(body.position, body.lossyScale);

            // 벨트 없음 → 배출구 없음
            Yard.Step(0.01f);
            bool chuteBefore = e.transform.Find("Chute") != null && e.transform.Find("Chute").gameObject.activeSelf;

            // 동쪽에 동향 직진 → 배출구 동
            var beltCell = eCell + Facing.East.Delta();
            CellStage.ClearCell(World, beltCell);   // 바닥은 같은 광맥 윗면(정수 평면)이다
            Assert.IsTrue(Net.CanPlace(beltCell, out string why), why);
            Net.Place(beltCell, ConveyorKind.Straight, Facing.East, true);
            Yard.Step(0.01f);

            var outletEast = e.Outlet;
            var chute = e.transform.Find("Chute");
            Assert.IsNotNull(chute, "배출구가 안 생겼다");
            float chuteBottom = chute.position.y - chute.lossyScale.y * 0.5f;
            float chuteFarX = chute.position.x + chute.lossyScale.z * 0.5f;   // 길이는 z 축, 동쪽으로 돌려 놓았다
            float deckTop = beltCell.y + ConveyorShape.DeckHeight;

            // 서쪽으로 옮기면 배출구도 따라간다
            Net.Remove(beltCell);
            var westCell = eCell + Facing.West.Delta();
            CellStage.ClearCell(World, westCell);
            Net.Place(westCell, ConveyorKind.Straight, Facing.West, true);
            Yard.Step(0.01f);
            var outletWest = e.Outlet;

            // 벨트를 떼면 사라진다
            Net.Remove(westCell);
            Yard.Step(0.01f);
            bool chuteGone = !chute.gameObject.activeSelf;

            Debug.Log("[검증] 추출기(대형) 자리와 배출구 좌표\n" +
                      $"        추출기 칸 {eCell}, 발 {e.transform.position}\n" +
                      $"        몸통 x[{bodyB.min.x:0.##},{bodyB.max.x:0.##}] z[{bodyB.min.z:0.##},{bodyB.max.z:0.##}] y[{bodyB.min.y:0.##},{bodyB.max.y:0.##}]  (칸 x[{eCell.x},{eCell.x + 1}] z[{eCell.z},{eCell.z + 1}], 바닥 y={eCell.y})\n" +
                      $"        벨트 없음 → 배출구 {chuteBefore} / 동쪽 벨트 → 배출구 {outletEast}\n" +
                      $"        배출구 바닥 y={chuteBottom:0.###} vs 벨트 덱 윗면 y={deckTop:0.###}, 홈통 끝 x={chuteFarX:0.###} (칸 경계 {eCell.x + 1}, 걸침 {Extractor.ChuteOverhang})\n" +
                      $"        서쪽으로 옮김 → 배출구 {outletWest}, 뗌 → 사라짐 {chuteGone}");

            Assert.GreaterOrEqual(bodyB.min.x, eCell.x, "몸통이 칸 서쪽으로 삐져나간다");
            Assert.LessOrEqual(bodyB.max.x, eCell.x + 1, "몸통이 칸 동쪽으로 삐져나간다");
            Assert.GreaterOrEqual(bodyB.min.z, eCell.z); Assert.LessOrEqual(bodyB.max.z, eCell.z + 1);
            Assert.AreEqual(eCell.y, bodyB.min.y, 1e-4f, "몸통 바닥이 칸 바닥에 안 붙어 있다");
            Assert.IsFalse(chuteBefore, "벨트가 없는데 배출구가 있다");
            Assert.AreEqual(Facing.East.Delta(), outletEast, "동쪽 벨트를 붙였는데 배출구가 동쪽이 아니다");
            Assert.AreEqual(deckTop, chuteBottom, 1e-4f, "배출구 바닥이 벨트 덱 높이가 아니다");
            Assert.AreEqual(eCell.x + 1 + Extractor.ChuteOverhang, chuteFarX, 1e-4f, "홈통이 벨트 위까지 걸치지 않는다");
            Assert.AreEqual(Facing.West.Delta(), outletWest, "벨트를 서쪽으로 옮겼는데 배출구가 안 따라갔다");
            Assert.IsTrue(chuteGone, "벨트를 뗐는데 배출구가 남아 있다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator TryGetAim은_출처와_맞은_점_법선을_주고_TryGetAimCell은_그_칸의_래퍼다()
        {
            // 지형: 칸은 AimCell.FromHit(맞은 점, 법선) 이고 Terrain 출처다
            var cell = Cell(30, TestDepth, 30);
            AimRig.AimAtFloor(bootstrap, cell, Facing.North);
            Assert.IsTrue(Interactor.TryGetAim(out var terrain));
            Assert.AreEqual(ProjectMine.Player.SurfaceInteractor.AimSource.Terrain, terrain.Source);
            Assert.AreEqual(cell, terrain.Cell);
            Assert.AreEqual(AimCell.FromHit(terrain.Point, terrain.Normal), terrain.Cell, "TryGetAim 의 칸이 점·법선에서 AimCell 이 구한 칸이 아니다");
            Assert.AreEqual(bootstrap.Miner.TargetPoint, terrain.Point);
            Assert.IsTrue(Interactor.TryGetAimCell(out var wrapped));
            Assert.AreEqual(terrain.Cell, wrapped);

            // 지상 평면: 칸은 y=0 평면 교차, 법선은 위
            bootstrap.PlayerCamera.transform.SetPositionAndRotation(new Vector3(-6f, 1.6f, SurfaceWorld.LaneZ + 0.5f),
                                                                    Quaternion.LookRotation(new Vector3(-1f, -0.5f, 0f), Vector3.up));
            bootstrap.Miner.Tick(false, 0f);
            Assert.IsTrue(Interactor.TryGetAim(out var ground));
            Assert.AreEqual(ProjectMine.Player.SurfaceInteractor.AimSource.GroundPlane, ground.Source);
            Assert.AreEqual(0, ground.Cell.y);
            Assert.AreEqual(Vector3.up, ground.Normal);
            Assert.AreEqual(Mathf.FloorToInt(ground.Point.x), ground.Cell.x);
            Assert.IsTrue(Interactor.TryGetAimCell(out var groundWrapped));
            Assert.AreEqual(ground.Cell, groundWrapped);

            // 하늘 — 둘 다 조준이 없다
            bootstrap.PlayerCamera.transform.SetPositionAndRotation(new Vector3(-6f, 1.6f, SurfaceWorld.LaneZ + 0.5f), Quaternion.LookRotation(Vector3.up, Vector3.forward));
            bootstrap.Miner.Tick(false, 0f);
            Assert.IsFalse(Interactor.TryGetAim(out _));
            Assert.IsFalse(Interactor.TryGetAimCell(out _));
            Debug.Log($"[검증] TryGetAim: 지형 {terrain.Cell} ({terrain.Source}, 점 {terrain.Point}) / 지상 {ground.Cell} ({ground.Source}) / 하늘 조준 없음 — TryGetAimCell 은 같은 칸을 돌려주는 래퍼");
            yield return null;
        }

        /// <summary>광맥 하나를 고르고 추출기 칸을 파낸다 — 플레이어가 파낸 뒤 놓는 것과 같은 무대 (VeinStage, 깊은 쪽부터).</summary>
        bool FindVein(out Vector3Int origin, out BlockType type) => VeinStage.Find(World, out origin, out type);
    }
}
