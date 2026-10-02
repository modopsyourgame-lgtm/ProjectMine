using System;
using System.Collections;
using System.IO;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using SurfaceInteractor = ProjectMine.Player.SurfaceInteractor;

namespace ProjectMine.Tests
{
    /// <summary>
    /// B-1 "광산 안 설치 차단" — 설치물(컨베이어·레일·추출기·저장고·판매기·용광로·주조기·조합기)의 칸 판정은 아직 1m 블록 지형 전제라,
    /// 밀도 지형으로 바뀐 광산 발자국(x 0~63, z 0~63, y -64~0) 안에서는 놓지 못하게 막아 두었다(B-2 에서 새 지형에 맞춘다).
    ///
    /// PlayMode 테스트 전체는 B1TestSetup 이 이 스위치(<see cref="SurfaceInteractor.BlockMineInstalls"/>)를 끄고 도는데,
    /// 이 클래스는 매 테스트에서 **켜고** 차단 자체를 증명한다 (끝에 반드시 원래 값으로 되돌린다).
    ///
    /// 증명 방식: 같은 무대에서 스위치를 끄면 놓을 수 있다는 **대조군**을 먼저 보이고(무대가 틀려서 안 놓이는 게 아님을 증명),
    /// 켜면 TryGetPlan 이 Allowed=false + <see cref="SurfaceInteractor.MineBlockedReason"/> 가 되고 Q·Q 홀드 보간이 아무것도 안 까는지 본다.
    /// 막지 않는 것(철거·세이브 복원·지상 평지 설치)도 같은 스위치를 켠 채로 확인한다.
    /// </summary>
    public class MineInstallGateTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;
        bool previousGate;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        RailNetwork Rails => bootstrap.Yard.Rails;
        Inventory Inv => bootstrap.Inventory;
        SurfaceInteractor Interactor => bootstrap.Interactor;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            previousGate = SurfaceInteractor.BlockMineInstalls;
            SurfaceInteractor.BlockMineInstalls = true;   // 이 클래스의 전제 — 게임과 같은 상태

            Time.captureDeltaTime = 1f / 60f;
            savePath = Path.Combine(Path.GetTempPath(), $"projectmine-minegate-{UnityEngine.Random.Range(100000, 999999)}.json");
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
            SurfaceInteractor.BlockMineInstalls = previousGate;   // 다음 클래스(B1TestSetup 이 끈 상태)에 새지 않게
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) UnityEngine.Object.Destroy(bootstrapGo);
            if (savePath != null && File.Exists(savePath)) File.Delete(savePath);
            yield return null;
        }

        // ── 무대 ─────────────────────────────────────────────────────────────

        const int TestDepth = 6;

        Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);

        /// <summary>광산 윗면(지표면 y=0 칸) — 플레이어가 광산 위를 걸으며 바닥에 설치하는 가장 흔한 자리.</summary>
        static Vector3Int MineTop(int x, int z) => new Vector3Int(x, 0, z);

        /// <summary>지상 평지(x &lt; 0) 칸. 프리미티브 바닥이라 복셀과 무관하다.</summary>
        static Vector3Int Ground(int x, int z) => new Vector3Int(x, 0, z);

        /// <summary>종류별로 "몇 개 놓였나" 를 세는 방법을 묶은 표 — 컨베이어·레일·저장고·판매기·용광로·주조기·조합기.</summary>
        struct Piece
        {
            public string Name;
            public ItemType Item;
            public Func<int> Count;
        }

        Piece[] Pieces => new[]
        {
            new Piece { Name = "컨베이어", Item = ItemType.ConveyorStraight, Count = () => Net.Count },
            new Piece { Name = "레일",     Item = ItemType.Rail,              Count = () => Rails.Count },
            new Piece { Name = "저장고",   Item = ItemType.StorageBox,        Count = () => Yard.BoxCount },
            new Piece { Name = "판매기",   Item = ItemType.Vendor,            Count = () => Yard.VendorCount },
            new Piece { Name = "용광로",   Item = ItemType.Furnace,           Count = () => Yard.FurnaceCount },
            new Piece { Name = "주조기",   Item = ItemType.Caster,            Count = () => Yard.CasterCount },
            new Piece { Name = "조합기",   Item = ItemType.Combiner,          Count = () => Yard.CombinerCount },
        };

        /// <summary>핫바 0번 칸에 물건 stock 개를 넣고 고른다.</summary>
        void Hold(ItemType item, int stock)
        {
            Inv.Clear();
            Inv.SetSlot(0, item, stock);
            bootstrap.Hotbar.Select(0);
        }

        /// <summary>같은 무대에서 스위치만 바꿔 계획을 읽는다.</summary>
        SurfaceInteractor.PlacePlan PlanWith(bool gateOn)
        {
            SurfaceInteractor.BlockMineInstalls = gateOn;
            Assert.IsTrue(Interactor.TryGetPlan(out var plan), "핫바에 든 설치물이 있는데 계획이 안 나온다");
            SurfaceInteractor.BlockMineInstalls = true;
            return plan;
        }

        // ── 1. 판정 자체 ─────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 광산_발자국_판정은_x_0_63_z_0_63_y_음64_0_이고_스위치를_끄면_아무데도_안_막힌다()
        {
            int z = (int)SurfaceWorld.LaneZ;
            var inside = new[]
            {
                MineTop(0, 0), MineTop(5, 10), MineTop(60, 40), MineTop(63, 63),
                Cell(20, TestDepth, 20), new Vector3Int(30, WorldSettings.MinY, 30),
                RailNetwork.SurfaceRampCell(5, z),                       // 입구 경사로 표면 칸도 광산 발자국 안
            };
            var outside = new[]
            {
                Ground(-1, 10), Ground(-40, 31), Ground(-70, 10),        // 지상 평지
                new Vector3Int(64, 0, 10), new Vector3Int(10, 0, 64),    // 발자국 바로 밖
                new Vector3Int(10, 1, 10),                               // 지표 위 (공중)
            };

            var sb = new StringBuilder("[검증] 광산 발자국 판정 (스위치 켬 → 막힘 / 끔 → 안 막힘)" + Environment.NewLine);
            foreach (var c in inside)
            {
                SurfaceInteractor.BlockMineInstalls = true;
                bool on = SurfaceInteractor.IsMineFootprintBlocked(c);
                SurfaceInteractor.BlockMineInstalls = false;
                bool off = SurfaceInteractor.IsMineFootprintBlocked(c);
                SurfaceInteractor.BlockMineInstalls = true;
                sb.AppendLine($"        안   {c,-14} 켬={on} 끔={off}");
                Assert.IsTrue(on, $"{c} 는 광산 발자국 안인데 안 막힌다");
                Assert.IsFalse(off, $"{c}: 스위치를 껐는데 막힌다");
            }
            foreach (var c in outside)
            {
                bool on = SurfaceInteractor.IsMineFootprintBlocked(c);
                sb.AppendLine($"        밖   {c,-14} 켬={on}");
                Assert.IsFalse(on, $"{c} 는 광산 발자국 밖인데 막힌다");
            }
            sb.AppendLine($"        사유 문구: \"{SurfaceInteractor.MineBlockedReason}\"");
            Debug.Log(sb.ToString());

            Assert.IsTrue(SurfaceInteractor.BlockMineInstalls, "이 클래스는 스위치를 켠 채로 돈다");
            Assert.IsFalse(string.IsNullOrWhiteSpace(SurfaceInteractor.MineBlockedReason));
            yield return null;
        }

        // ── 2. (a) 광산 안은 막힌다 ──────────────────────────────────────────

        [UnityTest]
        public IEnumerator 광산_윗면과_깊은_칸에서_설치물_계획은_Allowed_false_이고_사유는_차단_문구이며_Q가_아무것도_안_놓는다()
        {
            var sb = new StringBuilder("[검증] 광산 안 설치 차단 — 같은 무대에서 스위치 끔(대조군) vs 켬" + Environment.NewLine);
            sb.AppendLine("        자리            종류       끔: 놓임?  켬: Allowed / 사유 / 고스트 허용 / Q 전후 개수");

            // 광산 윗면 x 5~60 (플레이어가 윗면을 걸으며 바닥에 놓는 곳) 과 깊이 6 에 파 놓은 칸(옛 테스트가 쓰는 무대)
            var spots = new[]
            {
                (label: "윗면 (30,0,22)", cell: MineTop(30, 22), facing: Facing.East),
                (label: "윗면 (7,0,50)",  cell: MineTop(7, 50),  facing: Facing.North),
                (label: "윗면 (58,0,12)", cell: MineTop(58, 12), facing: Facing.West),
                (label: "깊이6 (20,-7,20)", cell: Cell(20, TestDepth, 20), facing: Facing.East),
            };

            int checks = 0;
            foreach (var spot in spots)
            {
                foreach (var piece in Pieces)
                {
                    // 판매기는 원래 지상(y ≥ 0)에만 놓인다(MachineYard.VendorGroundOnlyReason) — 깊은 칸은 차단 이전에 다른 사유로 거부돼 대조군이 성립하지 않는다.
                    if (spot.cell.y < 0 && piece.Item == ItemType.Vendor) continue;

                    Hold(piece.Item, 3);
                    AimRig.AimAtFloor(bootstrap, spot.cell, spot.facing);

                    // 대조군 — 스위치를 끄면 이 무대는 설치 가능이다 (무대가 틀려서 안 놓이는 게 아니다)
                    var control = PlanWith(false);
                    Assert.IsTrue(control.HasCell, $"{spot.label} {piece.Name}: 조준 칸이 안 잡혔다");
                    Assert.AreEqual(spot.cell, control.Cell, $"{spot.label} {piece.Name}: 조준 칸이 무대와 다르다");
                    Assert.IsTrue(control.Allowed, $"{spot.label} {piece.Name}: 대조군(스위치 끔)이 이미 설치 불가다 — 무대 문제: {control.Reason}");

                    // 켬 — 같은 계획이 사유와 함께 거부된다
                    SurfaceInteractor.BlockMineInstalls = true;
                    Assert.IsTrue(Interactor.TryGetPlan(out var plan));
                    Assert.IsTrue(plan.HasCell);
                    Assert.AreEqual(spot.cell, plan.Cell);
                    Assert.IsFalse(plan.Allowed, $"{spot.label} {piece.Name}: 광산 안인데 설치 가능이다");
                    Assert.AreEqual(SurfaceInteractor.MineBlockedReason, plan.Reason, $"{spot.label} {piece.Name}: 사유가 차단 문구가 아니다");
                    Assert.AreEqual(3, plan.Stock, "재고는 계획에서 안 줄어든다");

                    // 안내 한 줄·고스트도 같은 계획을 본다 (고스트가 초록인데 Q 가 거부하는 일이 없다)
                    string hint = Interactor.PlacementHint();
                    StringAssert.Contains(SurfaceInteractor.MineBlockedReason, hint ?? "", $"{spot.label} {piece.Name}: 안내 한 줄에 사유가 없다");
                    Interactor.UpdateGhost();
                    Assert.IsTrue(bootstrap.Yard.Ghost.Visible, $"{spot.label} {piece.Name}: 고스트가 안 뜬다");
                    Assert.IsFalse(bootstrap.Yard.Ghost.Allowed, $"{spot.label} {piece.Name}: 고스트가 허용(초록)으로 뜬다");
                    Assert.AreEqual(SurfaceInteractor.MineBlockedReason, bootstrap.Yard.Ghost.Reason);

                    // Q — 아무것도 안 놓이고 재고도 그대로, 화면엔 사유
                    int before = piece.Count();
                    Interactor.HandlePlace();
                    int after = piece.Count();
                    StringAssert.Contains(SurfaceInteractor.MineBlockedReason, bootstrap.Hud.BlockerText, $"{spot.label} {piece.Name}: Q 를 눌렀는데 화면에 사유가 없다");
                    Assert.AreEqual(before, after, $"{spot.label} {piece.Name}: 광산 안인데 Q 로 놓였다");
                    Assert.AreEqual(3, Inv.TotalCount(piece.Item), $"{spot.label} {piece.Name}: 막혔는데 재고가 줄었다");

                    sb.AppendLine($"        {spot.label,-17} {piece.Name,-6}  끔={control.Allowed,-5}  켬={plan.Allowed,-5} / \"{plan.Reason}\" / 고스트 허용={bootstrap.Yard.Ghost.Allowed} / {before}→{after}");
                    checks++;
                }
            }
            Debug.Log(sb.ToString() + $"        총 {checks}개 조합 확인");
            Assert.AreEqual(spots.Length * Pieces.Length - 1, checks, "깊은 칸의 판매기 하나만 빠진 모든 조합을 확인해야 한다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 광맥을_조준한_추출기_계획도_광산_안이라_거부되고_Q가_안_놓는다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type), "월드에 광맥이 없다");
            Hold(ItemType.ExtractorPortable, 2);

            yield return AimAtVein(origin);

            // 대조군 — 스위치를 끄면 이 광맥에는 설치 가능하다
            var control = PlanWith(false);
            Debug.Log($"[검증] 추출기 차단 — 광맥 {origin} ({type}), 조준 {bootstrap.Miner.TargetType} @ {bootstrap.Miner.TargetBlock}\n" +
                      $"        대조군(끔): HasCell={control.HasCell} Allowed={control.Allowed} 칸 {control.Cell} 사유 \"{control.Reason}\"");
            Assert.IsTrue(VeinDistribution.IsVein(bootstrap.Miner.TargetType), "광맥을 조준하지 못했다");
            Assert.IsTrue(control.HasCell);
            Assert.IsTrue(control.Allowed, $"대조군이 이미 설치 불가다 — 무대 문제: {control.Reason}");

            SurfaceInteractor.BlockMineInstalls = true;
            Assert.IsTrue(Interactor.TryGetPlan(out var plan));
            Assert.IsTrue(plan.HasCell);
            Assert.AreEqual(control.Cell, plan.Cell);
            Assert.IsFalse(plan.Allowed, "광산 안 광맥인데 추출기 설치가 가능하다");
            Assert.AreEqual(SurfaceInteractor.MineBlockedReason, plan.Reason);
            StringAssert.Contains(SurfaceInteractor.MineBlockedReason, Interactor.PlacementHint() ?? "");

            int before = Yard.ExtractorCount;
            Interactor.HandlePlace();
            Assert.AreEqual(before, Yard.ExtractorCount, "광산 안인데 Q 로 추출기가 놓였다");
            Assert.AreEqual(2, Inv.TotalCount(ItemType.ExtractorPortable), "막혔는데 재고가 줄었다");
            StringAssert.Contains(SurfaceInteractor.MineBlockedReason, bootstrap.Hud.BlockerText);
            yield return null;
        }

        // ── 3. (a) Q 홀드 보간도 막힌다 ──────────────────────────────────────

        /// <summary>
        /// a 를 보고 Q 홀드 한 번, b(같은 줄, 두 칸 앞)를 보고 한 번 — 사이 칸은 보간(TryPlaceConveyorAt / TryPlaceRailAt)이 채운다.
        /// 놓였으면 3개(a, 사이, b), 아무것도 안 놓였으면 0.
        /// </summary>
        int HoldSweep(Vector3Int a, Vector3Int b, Facing facing, Func<int> count)
        {
            int start = count();
            Interactor.ReleasePlaceHold();
            AimRig.AimAtFloor(bootstrap, a, facing);   // a 의 두 칸 뒤에서 a 를 본다
            Interactor.HandleContinuousPlace();
            AimRig.LookAtFloor(bootstrap, b);
            Interactor.HandleContinuousPlace();
            Interactor.ReleasePlaceHold();
            return count() - start;
        }

        [UnityTest]
        public IEnumerator Q_홀드와_사이_칸_보간도_광산_안에서는_컨베이어와_레일을_안_깐다_지상에서는_깐다()
        {
            var sb = new StringBuilder("[검증] Q 홀드 보간 (a → b 두 칸, 사이 한 칸을 보간이 채운다)" + Environment.NewLine);

            // 컨베이어
            Hold(ItemType.ConveyorStraight, 20);
            SurfaceInteractor.BlockMineInstalls = false;
            int mineControl = HoldSweep(MineTop(30, 44), MineTop(32, 44), Facing.East, () => Net.Count);   // 대조군 (스위치 끔, 광산 윗면)
            SurfaceInteractor.BlockMineInstalls = true;
            int beltBefore = Interactor.placedConveyors;
            int mineBlocked = HoldSweep(MineTop(30, 40), MineTop(32, 40), Facing.East, () => Net.Count);
            Assert.AreEqual(beltBefore, Interactor.placedConveyors, "광산 안 보간으로 placedConveyors 가 올랐다");
            int groundBelts = HoldSweep(Ground(-30, 10), Ground(-28, 10), Facing.East, () => Net.Count);
            sb.AppendLine($"        컨베이어: 광산 윗면 대조군(끔) {mineControl}개 / 켬 {mineBlocked}개 / 지상 평지(켬) {groundBelts}개");
            Assert.AreEqual(3, mineControl, "대조군: 스위치를 끄면 a·사이·b 세 칸이 깔려야 한다 — 무대 문제");
            Assert.AreEqual(0, mineBlocked, "광산 안인데 Q 홀드(보간 포함)로 컨베이어가 깔렸다");
            Assert.AreEqual(3, groundBelts, "지상 평지는 막히지 않아야 한다");
            Assert.IsFalse(Net.Has(MineTop(31, 40)), "보간으로 채우는 사이 칸이 광산 안에 깔렸다");

            // 레일
            Hold(ItemType.Rail, 20);
            SurfaceInteractor.BlockMineInstalls = false;
            int railControl = HoldSweep(MineTop(30, 54), MineTop(32, 54), Facing.East, () => Rails.Count);
            SurfaceInteractor.BlockMineInstalls = true;
            int railsBefore = Interactor.placedRails;
            int railBlocked = HoldSweep(MineTop(30, 50), MineTop(32, 50), Facing.East, () => Rails.Count);
            Assert.AreEqual(railsBefore, Interactor.placedRails, "광산 안 보간으로 placedRails 가 올랐다");
            int groundRails = HoldSweep(Ground(-30, 14), Ground(-28, 14), Facing.East, () => Rails.Count);
            sb.AppendLine($"        레일:     광산 윗면 대조군(끔) {railControl}개 / 켬 {railBlocked}개 / 지상 평지(켬) {groundRails}개");
            Debug.Log(sb.ToString());
            Assert.AreEqual(3, railControl, "대조군: 스위치를 끄면 a·사이·b 세 칸이 깔려야 한다 — 무대 문제");
            Assert.AreEqual(0, railBlocked, "광산 안인데 Q 홀드(보간 포함)로 레일이 깔렸다");
            Assert.AreEqual(3, groundRails, "지상 평지는 막히지 않아야 한다");
            Assert.IsFalse(Rails.Has(MineTop(31, 50)), "보간으로 채우는 사이 칸이 광산 안에 깔렸다");
            yield return null;
        }

        // ── 4. (b) 지상 평지는 그대로 ────────────────────────────────────────

        [UnityTest]
        public IEnumerator 지상_평지_칸에는_같은_설치물이_그대로_놓이고_재고가_줄며_광산_경계_바로_밖_x_음1은_놓이고_x_0은_막힌다()
        {
            var sb = new StringBuilder("[검증] 지상 평지(x<0, y=0) 설치 — 스위치 켠 채로" + Environment.NewLine);
            int k = 0;
            foreach (var piece in Pieces)
            {
                var cell = Ground(-20 - k * 4, 10);
                k++;
                Hold(piece.Item, 3);
                AimRig.AimAtFloor(bootstrap, cell, Facing.East);

                Assert.IsTrue(Interactor.TryGetPlan(out var plan));
                Assert.IsTrue(plan.HasCell, $"{piece.Name}: 조준 칸이 안 잡혔다");
                Assert.AreEqual(cell, plan.Cell);
                Assert.IsTrue(plan.Allowed, $"{piece.Name}: 지상 평지가 막혔다: {plan.Reason}");
                Assert.IsNull(plan.Reason);
                StringAssert.DoesNotContain(SurfaceInteractor.MineBlockedReason, Interactor.PlacementHint() ?? "");
                Interactor.UpdateGhost();
                Assert.IsTrue(bootstrap.Yard.Ghost.Allowed, $"{piece.Name}: 지상 평지 고스트가 허용이 아니다");

                int before = piece.Count();
                Interactor.HandlePlace();
                int after = piece.Count();
                sb.AppendLine($"        {piece.Name,-6} {cell} → {before}→{after}개, 재고 {Inv.TotalCount(piece.Item)}");
                Assert.AreEqual(before + 1, after, $"{piece.Name}: 지상 평지에 안 놓였다");
                Assert.AreEqual(2, Inv.TotalCount(piece.Item), $"{piece.Name}: 재고가 하나 줄어야 한다");
            }

            // 경계: 바로 밖(x=-1)은 놓이고 안(x=0)은 막힌다 — 같은 스위치, 한 칸 차이
            Hold(ItemType.StorageBox, 3);
            var outer = Ground(-1, 20);
            AimRig.AimAtFloor(bootstrap, outer, Facing.East);
            Assert.IsTrue(Interactor.TryGetPlan(out var outerPlan));
            Assert.AreEqual(outer, outerPlan.Cell);
            Assert.IsTrue(outerPlan.Allowed, $"x=-1 지상 칸이 막혔다: {outerPlan.Reason}");

            var inner = MineTop(0, 20);
            AimRig.AimAtFloor(bootstrap, inner, Facing.East);
            Assert.IsTrue(Interactor.TryGetPlan(out var innerPlan));
            Assert.AreEqual(inner, innerPlan.Cell);
            Assert.IsFalse(innerPlan.Allowed, "x=0 광산 칸이 안 막혔다");
            Assert.AreEqual(SurfaceInteractor.MineBlockedReason, innerPlan.Reason);
            sb.AppendLine($"        경계: x=-1 {outer} Allowed={outerPlan.Allowed} / x=0 {inner} Allowed={innerPlan.Allowed} (\"{innerPlan.Reason}\")");
            Debug.Log(sb.ToString());
            yield return null;
        }

        // ── 5. (c) 철거는 안 막힌다 ──────────────────────────────────────────

        IEnumerator DemolishAimed(Vector3Int cell, Facing facing)
        {
            AimRig.AimAtFloor(bootstrap, cell, facing);
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.DemolitionMode);
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var target), $"{cell}: 철거 대상이 안 잡힌다");
            Interactor.HandleDemolitionClick();
            Assert.AreEqual(1, Interactor.PendingRemovals.Count, "철거가 예약되지 않았다");
            int frames = Mathf.CeilToInt(Interactor.demolitionDelaySeconds / (1f / 60f)) + 1;
            for (int i = 0; i < frames; i++) yield return null;
            Interactor.TickPendingRemovals();
            Debug.Log($"        철거 {target.Kind} @ {target.Cell} (\"{target.DisplayName}\")");
            Interactor.ToggleDemolitionMode();
        }

        [UnityTest]
        public IEnumerator 광산_안에_놓인_컨베이어_레일_저장고는_스위치를_켠_채로도_철거된다()
        {
            Debug.Log("[검증] 광산 안 철거 (스위치 켬)");
            Inv.Clear();
            Inv.Add(ItemType.StorageBox, 1);   // 상자는 설치 때 재고가 빠진다 — 철거하면 이 한 개가 돌아와야 한다

            var beltCell = MineTop(30, 22);
            var railCell = MineTop(30, 28);
            var boxCell = MineTop(30, 34);
            Assert.GreaterOrEqual(Net.Place(beltCell, ConveyorKind.Straight, Facing.East, true), 0, "무대: 광산 윗면에 컨베이어를 못 깔았다");
            Assert.IsTrue(Rails.Place(railCell, RailKind.Flat, Facing.East), "무대: 광산 윗면에 레일을 못 깔았다");
            Assert.IsNotNull(Yard.InstallBox(boxCell), "무대: 광산 윗면에 저장고를 못 놓았다 (모델 API 는 안 막는다)");
            Assert.AreEqual(0, Inv.TotalCount(ItemType.StorageBox));

            // 컨베이어
            yield return DemolishAimed(beltCell, Facing.East);
            Assert.IsFalse(Net.Has(beltCell), "광산 안 컨베이어가 철거되지 않았다 — 철거는 막으면 안 된다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.ConveyorStraight), "철거한 컨베이어가 인벤으로 안 돌아왔다");

            // 레일
            yield return DemolishAimed(railCell, Facing.East);
            Assert.IsFalse(Rails.Has(railCell), "광산 안 레일이 철거되지 않았다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Rail));

            // 저장고
            yield return DemolishAimed(boxCell, Facing.East);
            Assert.AreEqual(0, Yard.BoxCount, "광산 안 저장고가 철거되지 않았다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.StorageBox));

            Assert.IsTrue(SurfaceInteractor.BlockMineInstalls, "철거 중에 스위치가 바뀌면 안 된다");
        }

        // ── 6. (c) 복원은 게이트를 안 탄다 ───────────────────────────────────

        /// <summary>월드에서 광맥 하나를 찾아 추출기 자리(광맥 위 칸)를 비운다. MachineTests 와 같은 방식.</summary>
        bool FindVein(out Vector3Int origin, out BlockType type)
        {
            var world = bootstrap.World;
            for (int y = -1; y >= WorldSettings.MinY; y--)
            for (int z = 0; z < WorldSettings.SizeZ; z++)
            for (int x = 0; x < WorldSettings.SizeX; x++)
            {
                if (!VeinDistribution.IsVein(world.GetBlock(x, y, z))) continue;
                if (!VeinDistribution.TryGetVeinOrigin(x, y, z, world.seed, out origin, out type)) continue;
                var c = Extractor.CellOf(origin);
                if (c.y < 0 && WorldSettings.InBounds(c.x, c.y, c.z))
                {
                    if (VeinDistribution.IsVein(world.GetBlock(c.x, c.y, c.z))) continue;
                    world.SetBlock(c.x, c.y, c.z, BlockType.Air);
                }
                return true;
            }
            origin = default; type = BlockType.Air;
            return false;
        }

        /// <summary>광맥 정면 2.2m 앞에서 광맥 한가운데를 본다 (MachineTests 의 광맥 조준과 같은 방식).</summary>
        IEnumerator AimAtVein(Vector3Int origin)
        {
            var world = bootstrap.World;
            for (int dz = 1; dz <= 3; dz++) world.SetBlock(origin.x, origin.y, origin.z - dz, BlockType.Air);
            world.FlushDirtyChunks();

            var player = bootstrap.PlayerController.transform;
            var cc = player.GetComponent<CharacterController>();
            Vector3 center = origin + new Vector3(0.5f, 0.5f, 0.5f);
            Vector3 stand = center + new Vector3(0f, 0f, -2.2f);
            bool was = cc.enabled;
            if (was) cc.enabled = false;
            player.position = stand - new Vector3(0f, bootstrap.PlayerController.EyeHeight, 0f);
            if (was) cc.enabled = true;
            player.rotation = Quaternion.identity;
            bootstrap.PlayerCamera.transform.rotation = Quaternion.LookRotation(center - stand, Vector3.up);
            yield return null;
            bootstrap.Miner.Tick(false, 0f);
        }

        [UnityTest]
        public IEnumerator 광산_안에_놓인_설치물은_세이브를_불러오면_복원된다_복원은_게이트를_안_탄다()
        {
            // 옛 세이브가 광산 안 설치물을 담고 있을 수 있다 — 게이트는 "새로 놓는 것" 만 막고 복원은 막지 않는다
            // (복원 API: Net.Restore / Yard.RestoreRail / RestoreBox / RestoreVendor / RestoreFurnace / RestoreExtractor).
            Assert.IsTrue(FindVein(out var veinOrigin, out var veinType), "월드에 광맥이 없다");

            var belt = new[] { MineTop(30, 10), MineTop(31, 10), Cell(20, TestDepth, 20) };
            var rail = new[] { MineTop(30, 12), MineTop(31, 12) };
            var boxCell = MineTop(30, 14);
            var vendorCell = MineTop(30, 16);
            var furnaceCell = MineTop(30, 18);

            AimRig.Clear(World, belt[2]);   // 깊이 6 칸은 파 놓는다 (윗면 칸은 원래 공기)
            Inv.Clear();
            Inv.Add(ItemType.StorageBox, 1); Inv.Add(ItemType.Vendor, 1); Inv.Add(ItemType.Furnace, 1);
            Inv.Add(ItemType.ExtractorFixed, 1);
            foreach (var c in belt) Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Straight, Facing.East, true), 0, $"무대: {c} 컨베이어");
            foreach (var c in rail) Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East), $"무대: {c} 레일");
            Assert.IsNotNull(Yard.InstallBox(boxCell), "무대: 저장고");
            Assert.IsNotNull(Yard.InstallVendor(vendorCell), "무대: 판매기");
            Assert.IsNotNull(Yard.InstallFurnace(furnaceCell), "무대: 용광로");
            var extractor = Yard.InstallExtractor(veinOrigin, veinType, ExtractorTier.Fixed);
            Assert.IsNotNull(extractor, "무대: 추출기");
            yield return null;

            Assert.IsTrue(SurfaceInteractor.BlockMineInstalls, "복원 검증은 스위치를 켠 채로 한다");
            var save = SaveSystem.Save(World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, Yard, bootstrap.Hotbar);
            Assert.IsTrue(save.Ok, save.Message);

            Yard.Clear();
            Assert.AreEqual(0, Net.Count); Assert.AreEqual(0, Rails.Count); Assert.AreEqual(0, Yard.BoxCount);
            Assert.AreEqual(0, Yard.VendorCount); Assert.AreEqual(0, Yard.FurnaceCount); Assert.AreEqual(0, Yard.ExtractorCount);

            var load = SaveSystem.Load(World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, Yard, bootstrap.Hotbar);
            yield return null;

            Debug.Log($"[검증] 광산 안 설치물 세이브 왕복 (스위치 켬, 파일 버전 {SaveFormat.CurrentVersion})\n" +
                      $"        컨베이어 {Net.Count}/{belt.Length}, 레일 {Rails.Count}/{rail.Length}, 저장고 {Yard.BoxCount}/1, " +
                      $"판매기 {Yard.VendorCount}/1, 용광로 {Yard.FurnaceCount}/1, 추출기 {Yard.ExtractorCount}/1\n" +
                      $"        불러오기 보고: Ok={load.Ok} {load.Message}");

            Assert.IsTrue(load.Ok, load.Message);
            foreach (var c in belt) Assert.IsTrue(Net.Has(c), $"{c} 컨베이어가 복원되지 않았다");
            foreach (var c in rail) Assert.IsTrue(Rails.Has(c), $"{c} 레일이 복원되지 않았다");
            Assert.IsNotNull(Yard.BoxAtCell(boxCell), "광산 안 저장고가 복원되지 않았다");
            Assert.AreEqual(1, Yard.VendorCount); Assert.AreEqual(vendorCell, Yard.Vendors[0].Cell, "판매기가 복원되지 않았다");
            Assert.AreEqual(1, Yard.FurnaceCount); Assert.AreEqual(furnaceCell, Yard.Furnaces[0].Cell, "용광로가 복원되지 않았다");
            Assert.IsNotNull(Yard.ExtractorOn(veinOrigin), "추출기가 복원되지 않았다");
            Assert.IsTrue(SurfaceInteractor.BlockMineInstalls, "복원이 스위치를 건드리면 안 된다");

            // 복원 API 를 직접 불러도 막히지 않는다 — 판정(CanPlace) 없이 놓는 길이라 게이트와 무관하다.
            Assert.GreaterOrEqual(Net.Restore(MineTop(40, 10), ConveyorKind.Straight, Facing.East, true, ItemType.None, 0f), 0, "Net.Restore 가 광산 안에서 거부됐다");
            Assert.IsTrue(Yard.RestoreRail(MineTop(40, 12), RailKind.Flat, Facing.East), "RestoreRail 이 광산 안에서 거부됐다");
            Assert.IsNotNull(Yard.RestoreBox(MineTop(40, 14), 0f), "RestoreBox 가 광산 안에서 거부됐다");
            Assert.IsNotNull(Yard.RestoreVendor(MineTop(40, 16), 0, 0), "RestoreVendor 가 광산 안에서 거부됐다");
            Assert.IsNotNull(Yard.RestoreFurnace(MineTop(40, 18), ItemType.None, 0, 0, 0), "RestoreFurnace 가 광산 안에서 거부됐다");
            Assert.IsTrue(SurfaceInteractor.BlockMineInstalls, "복원이 스위치를 건드리면 안 된다");

            // 그래도 새로 놓는 건 여전히 막힌다 (복원과 설치는 다른 길)
            Hold(ItemType.StorageBox, 1);
            AimRig.AimAtFloor(bootstrap, MineTop(40, 40), Facing.East);
            Assert.IsTrue(Interactor.TryGetPlan(out var plan));
            Assert.IsFalse(plan.Allowed);
            Assert.AreEqual(SurfaceInteractor.MineBlockedReason, plan.Reason);
        }
    }
}
