using System.Collections;
using System.Collections.Generic;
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

namespace ProjectMine.Tests
{
    /// <summary>
    /// 2c 레일 — 망(설치 판정·연결·사슬·폴리라인), 입구 경사로 위 레일, 레버·하역장 자리, 세이브.
    /// 수레 주행은 RailCartTests, 하역은 DockTests 에서.
    /// </summary>
    public class RailTests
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
            savePath = Path.Combine(Path.GetTempPath(), $"projectmine-rail-{Random.Range(100000, 999999)}.json");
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

        Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);
        void Carve(Vector3Int c) => CellStage.ClearCell(World, c);
        void Carve2(Vector3Int c) => CellStage.ClearColumn(World, c);

        /// <summary>깊이 TestDepth 에 평 레일 한 줄 (칸은 미리 판다).</summary>
        List<Vector3Int> Line(Vector3Int from, Facing dir, int n, RailKind kind = RailKind.Flat)
        {
            var cells = new List<Vector3Int>();
            for (int i = 0; i < n; i++)
            {
                var c = from + dir.Delta() * i;
                Carve2(c);
                Assert.IsTrue(Rails.Place(c, kind, dir), $"{c} 에 레일을 못 놓았다: {Reason(c, kind, dir)}");
                cells.Add(c);
            }
            return cells;
        }

        string Reason(Vector3Int c, RailKind k, Facing f) { Rails.CanPlace(c, k, f, out var r); return r ?? "ok"; }

        // ── 1. 설치 판정 ──────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 레일_설치_판정표_분기_고리_점유_지지()
        {
            var sb = new StringBuilder("[검증] 레일 설치 판정표" + System.Environment.NewLine);
            sb.AppendLine("        상황                                   결과   사유");

            // 직선 3칸
            var a = Cell(20, TestDepth, 20);
            Line(a, Facing.North, 3);

            // T 분기: 가운데 칸 옆 — 이웃이 셋이 된다
            var t = a + Facing.North.Delta() + Facing.East.Delta();
            Carve2(t);
            bool tOk = Rails.CanPlace(t, RailKind.Flat, Facing.East, out string tWhy);
            sb.AppendLine($"        가운데 칸 옆(T 분기) {t}          {tOk}  {tWhy}");

            // 끝 칸 옆(ㄱ자) 은 된다
            var corner = a + Facing.North.Delta() * 2 + Facing.East.Delta();
            Carve2(corner);
            bool cornerOk = Rails.CanPlace(corner, RailKind.Flat, Facing.East, out string cornerWhy);
            sb.AppendLine($"        끝 칸 옆(ㄱ자) {corner}               {cornerOk}  {cornerWhy ?? "-"}");
            Assert.IsTrue(Rails.Place(corner, RailKind.Flat, Facing.East));

            // 2x2 고리: 남은 한 칸을 채우면 고리 — 거부
            var loop = a + Facing.East.Delta();
            Carve2(loop);
            // 지금 사슬: a(0) - a+N - a+2N - corner. loop 는 a 와 corner 를 잇는다? corner 는 (a+2N+E). loop 는 (a+E) — 이웃은 a 뿐. 3x? 만들자:
            // 정확한 고리 무대: 2x2 — (0,0) (0,1) (1,1) 있고 (1,0) 을 놓으면 고리.
            var q = Cell(30, TestDepth, 30);
            Line(q, Facing.North, 2);                      // (0,0) (0,1)
            Carve2(q + Facing.North.Delta() + Facing.East.Delta());
            Assert.IsTrue(Rails.Place(q + Facing.North.Delta() + Facing.East.Delta(), RailKind.Flat, Facing.East));   // (1,1)
            var last = q + Facing.East.Delta();
            Carve2(last);
            bool loopOk = Yard.CanPlaceRail(last, RailKind.Flat, Facing.East, out string loopWhy);
            sb.AppendLine($"        2x2 마지막 칸(고리) {last}          {loopOk}  {loopWhy}");

            // 벨트 칸엔 레일 불가, 레일 칸엔 벨트 불가
            var beltCell = Cell(40, TestDepth, 40);
            Carve2(beltCell);
            Assert.GreaterOrEqual(Yard.Conveyors.Place(beltCell, ConveyorKind.Straight, Facing.North, true), 0);
            bool railOnBelt = Rails.CanPlace(beltCell, RailKind.Flat, Facing.North, out string railOnBeltWhy);
            bool beltOnRail = Yard.Conveyors.CanPlace(a, out string beltOnRailWhy);
            sb.AppendLine($"        벨트 칸에 레일                          {railOnBelt}  {railOnBeltWhy}");
            sb.AppendLine($"        레일 칸에 벨트                          {beltOnRail}  {beltOnRailWhy}");

            // 지지 없음 (아래 공기)
            var floating = Cell(40, TestDepth, 45);
            Carve2(floating); Carve(floating + Vector3Int.down);
            bool floatOk = Rails.CanPlace(floating, RailKind.Flat, Facing.North, out string floatWhy);
            sb.AppendLine($"        아래가 공기                              {floatOk}  {floatWhy}");

            // 지상: 웅덩이 위도 된다 (수레가 지나가는 곳)
            var pond = new Vector3Int((int)SurfaceWorld.ValleyX, 0, (int)SurfaceWorld.LaneZ);
            bool pondOk = Rails.CanPlace(pond, RailKind.Flat, Facing.East, out string pondWhy);
            bool pondBelt = Yard.Conveyors.CanPlace(pond, out string pondBeltWhy);
            sb.AppendLine($"        웅덩이 위 레일 {pond}                {pondOk}  {pondWhy ?? "-"} (벨트는 {pondBelt}: {pondBeltWhy})");

            // 경사 레일: 디딤 블록·천장·출구
            var r = Cell(50, TestDepth, 20);
            Carve2(r);
            var front = r + Facing.North.Delta();          // 디딤 블록 (고체여야)
            var exit = front + Vector3Int.up;              // 올라가는 칸 (비어야)
            Carve2(exit);
            bool rampOk = Rails.CanPlace(r, RailKind.Ramp, Facing.North, out string rampWhy);
            Carve(front);                                  // 디딤을 파면 거부
            bool rampNoStep = Rails.CanPlace(r, RailKind.Ramp, Facing.North, out string rampNoStepWhy);
            CellStage.FillCell(World, front, BlockType.WeakStone);
            CellStage.FillCell(World, r + Vector3Int.up, BlockType.WeakStone);   // 머리 위를 막으면 거부
            bool rampNoHead = Rails.CanPlace(r, RailKind.Ramp, Facing.North, out string rampNoHeadWhy);
            Carve(r + Vector3Int.up);
            sb.AppendLine($"        경사(디딤 고체·위 비움·출구 비움)        {rampOk}  {rampWhy ?? "-"}");
            sb.AppendLine($"        경사, 디딤 블록 없음                     {rampNoStep}  {rampNoStepWhy}");
            sb.AppendLine($"        경사, 머리 위 막힘                       {rampNoHead}  {rampNoHeadWhy}");
            Debug.Log(sb.ToString());

            Assert.IsFalse(tOk); StringAssert.Contains("갈라지지", tWhy);
            Assert.IsTrue(cornerOk);
            Assert.IsFalse(loopOk); StringAssert.Contains("고리", loopWhy);
            Assert.IsFalse(railOnBelt); StringAssert.Contains("컨베이어", railOnBeltWhy);
            Assert.IsFalse(beltOnRail); StringAssert.Contains("레일", beltOnRailWhy);
            Assert.IsFalse(floatOk);
            Assert.IsTrue(pondOk, "레일은 웅덩이 위를 지나도 된다");
            Assert.IsFalse(pondBelt, "벨트는 웅덩이 위에 못 놓는다 (기존 규칙)");
            Assert.IsTrue(rampOk);
            Assert.IsFalse(rampNoStep); Assert.IsFalse(rampNoHead);
            yield return null;
        }

        // ── 1-b. 새 지형 위 판정 — "그 칸 바닥이 평평하고 단단한가" (PlacementGround 한 곳) ─────────

        /// <summary>평탄화 도구와 같은 컨텍스트 — 드릴을 쥐었고 인벤 제한은 없으며 설치물 보호는 Yard 가 본다.</summary>
        FlattenContext FlattenCtx() => new FlattenContext { Tier = PickaxeTier.Drill, HasPickaxe = true, Protection = Yard };

        FlattenPlan Flatten(Vector3Int cell)
        {
            var plan = TerrainFlattener.TryFlatten(World, cell, FlattenCtx());
            World.FlushDirtyChunks();
            return plan;
        }

        [UnityTest]
        public IEnumerator 평_레일은_평평하고_단단한_바닥에만_놓이고_거부_사유가_칸_바닥_상태를_말하며_평탄화하면_놓인다()
        {
            var sb = new StringBuilder("[검증] 평 레일 — 새 지지 판정 (PlacementGround)" + System.Environment.NewLine);
            var origin = Cell(44, TestDepth, 20);
            CellStage.Room(World, origin, new Vector3Int(8, 2, 1));   // 평평한 방 8칸 (칸 + 위 칸, 바닥은 정수 평면)
            Vector3Int At(int i) => origin + Facing.East.Delta() * i;

            CellStage.Bump(World, At(1), 0, 0.02f);   // 허용치(3cm) 안
            CellStage.Bump(World, At(2), 0, 0.10f);   // 열 하나가 10cm 솟음 — Uneven
            CellStage.Notch(World, At(3), 1);         // 바닥 한 표본이 0.5m 파임 — NoFloor
            CellStage.HalfFill(World, At(4), 0.6f);   // 칸 안 표본이 고체 — Buried
            World.FlushDirtyChunks();

            string Why(Vector3Int c) { Rails.CanPlace(c, RailKind.Flat, Facing.East, out var r); return r; }
            string flat = Why(At(0)), tolerated = Why(At(1)), uneven = Why(At(2)), noFloor = Why(At(3)), buried = Why(At(4));
            sb.AppendLine($"        평평 {flat ?? "OK"} / 허용치 안 2cm {tolerated ?? "OK"} / 10cm 솟음 \"{uneven}\" / 바닥 구멍 \"{noFloor}\" / 칸이 막힘 \"{buried}\"");

            // 평탄화(S1 코어 — 도구가 칸을 설치 가능 상태로 만든다)하면 전부 놓인다
            var plans = new List<string>();
            for (int i = 2; i <= 4; i++)
            {
                var plan = Flatten(At(i));
                plans.Add(plan.Ok ? "ok" : plan.Reason);
                Assert.IsTrue(plan.Ok, $"{At(i)} 평탄화가 거부됐다: {plan.Reason}");
            }
            sb.AppendLine($"        평탄화 {string.Join(" / ", plans)} → 다듬은 뒤 {Why(At(2)) ?? "OK"} / {Why(At(3)) ?? "OK"} / {Why(At(4)) ?? "OK"}");

            // 레일은 레일 위에 안 쌓는다 — 벨트라면 바로 아래가 벨트인 칸에 놓이지만 레일은 허공이라 거부된다 (컨베이어의 "벨트 위 지지" 예외가 레일엔 없다)
            Assert.GreaterOrEqual(Yard.Conveyors.Place(At(5), ConveyorKind.Straight, Facing.East, true), 0);
            bool beltOnBelt = Yard.Conveyors.CanPlace(At(5) + Vector3Int.up, out _);
            Rails.CanPlace(At(5) + Vector3Int.up, RailKind.Flat, Facing.East, out string railOnBeltWhy);
            bool railOnBelt = Rails.CanPlace(At(5) + Vector3Int.up, RailKind.Flat, Facing.East, out _);
            sb.AppendLine($"        벨트 바로 위: 벨트 {beltOnBelt} / 레일 {railOnBelt} \"{railOnBeltWhy}\"");

            // 광산 윗면(y=0) — 맵 밖 표본이 공기라 자연 윗면이 그대로 평평한 바닥이다
            var top = new Vector3Int(40, 0, 50);
            bool onTop = Rails.CanPlace(top, RailKind.Flat, Facing.East, out string topWhy);
            sb.AppendLine($"        광산 윗면 {top}: {onTop} {topWhy ?? "-"}");
            Debug.Log(sb.ToString());

            Assert.IsNull(flat); Assert.IsNull(tolerated, "허용치(3cm) 안의 흔들림은 평평하다");
            Assert.AreEqual(PlacementGround.UnevenReason, uneven);
            Assert.AreEqual(PlacementGround.NoFloorReason, noFloor);
            Assert.AreEqual(PlacementGround.BuriedReason, buried);
            for (int i = 0; i <= 4; i++) Assert.IsTrue(Rails.Place(At(i), RailKind.Flat, Facing.East), $"{At(i)}: {Reason(At(i), RailKind.Flat, Facing.East)}");
            var chain = new List<Vector3Int>();
            Assert.IsTrue(Rails.TryGetChain(At(0), chain)); Assert.AreEqual(5, chain.Count);
            Assert.IsTrue(beltOnBelt, "무대: 컨베이어는 바로 아래가 벨트면 놓인다(수직 스택)");
            Assert.IsFalse(railOnBelt); Assert.AreEqual(PlacementGround.NoFloorReason, railOnBeltWhy);
            Assert.IsTrue(onTop, topWhy);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 경사_레일은_자기_칸_머리_위_출구와_디딤_바닥을_새_판정으로_보고_사유가_그_칸을_가리킨다()
        {
            var sb = new StringBuilder("[검증] 경사 레일 판정 — 칸 c, 머리 위 c+위, 출구 E = c+동+위, 디딤 = E 의 바닥 (c+동)" + System.Environment.NewLine);
            int slot = 0;
            Vector3Int NextSite() => Cell(50, TestDepth, 5 + 3 * slot++);
            Vector3Int ExitOf(Vector3Int c) => c + Facing.East.Delta() + Vector3Int.up;
            string Why(Vector3Int c, Facing f = Facing.East) { Rails.CanPlace(c, RailKind.Ramp, f, out var r); return r; }

            // 칸 c 와 출구 E 가 평평한 계단 한 단 — 옛 "앞 칸이 통째 고체(디딤)" 는 E 의 바닥으로 갈음했다
            Vector3Int Stair() { var c = NextSite(); CellStage.StairUp(World, c, Facing.East, 1); return c; }

            var ok = Stair();
            var cUneven = Stair(); CellStage.Bump(World, cUneven, 0, 0.1f);
            var cNoFloor = Stair(); CellStage.Notch(World, cNoFloor, 0);
            var noStep = Stair(); CellStage.ClearCell(World, noStep + Facing.East.Delta());
            var stepUneven = Stair(); CellStage.Bump(World, ExitOf(stepUneven), 0, 0.1f);
            var headBlocked = Stair(); CellStage.FillCell(World, headBlocked + Vector3Int.up, BlockType.WeakStone);
            var exitBlocked = Stair(); CellStage.FillCell(World, ExitOf(exitBlocked), BlockType.WeakStone);
            var exitBox = Stair();
            var railAbove = Stair();
            var exitRailUneven = Stair();
            var exitRailBlocked = Stair();
            World.FlushDirtyChunks();

            Inv.Add(ItemType.StorageBox, 1);
            Assert.IsNotNull(Yard.InstallBox(ExitOf(exitBox)), "무대: 출구 칸에 상자");
            Assert.IsTrue(Rails.Restore(railAbove + Vector3Int.up, RailKind.Flat, Facing.East));   // 머리 위 칸에 레일 (판정 없이)
            Assert.IsTrue(Rails.Place(ExitOf(exitRailUneven), RailKind.Flat, Facing.East), "무대: 출구에 평 레일");
            CellStage.Bump(World, ExitOf(exitRailUneven), 0, 0.1f);                                // 그 뒤 출구 바닥이 울퉁불퉁해졌다
            Assert.IsTrue(Rails.Place(ExitOf(exitRailBlocked), RailKind.Flat, Facing.East), "무대: 출구에 평 레일");
            CellStage.FillCell(World, ExitOf(exitRailBlocked), BlockType.WeakStone);               // 출구 칸이 메워짐
            World.FlushDirtyChunks();

            var rows = new (string label, Vector3Int c, string expected)[]
            {
                ("평평한 계단 한 단", ok, null),
                ("c 바닥이 10cm 솟음", cUneven, PlacementGround.UnevenReason),
                ("c 바닥에 구멍", cNoFloor, PlacementGround.NoFloorReason),
                ("디딤 없음(E 의 바닥이 비었다)", noStep, RailNetwork.RampStepReason),
                ("디딤 바닥이 10cm 솟음", stepUneven, RailNetwork.RampStepUnevenReason),
                ("머리 위 칸이 막힘", headBlocked, RailNetwork.RampHeadroomReason),
                ("출구 칸이 막힘", exitBlocked, RailNetwork.RampExitReason),
                ("출구 칸에 상자", exitBox, RailNetwork.RampExitReason),
                ("머리 위 칸에 레일", railAbove, RailNetwork.RampHeadroomReason),
                ("출구에 레일이 이미 있고 바닥이 울퉁불퉁(레일이 제 바닥을 증명 — 칸이 비었는지만 본다)", exitRailUneven, null),
                ("출구에 레일이 이미 있는데 칸이 메워짐", exitRailBlocked, RailNetwork.RampExitReason),
            };
            foreach (var row in rows)
            {
                string got = Why(row.c);
                sb.AppendLine($"        {row.label,-60} {row.c,-14} → {(got == null ? "OK" : $"\"{got}\"")}");
                Assert.AreEqual(row.expected, got, row.label);
            }

            // 가장자리·지표·입구 경사로
            var edge = new Vector3Int(0, WorldSettings.YOfDepth(TestDepth), 8);
            CellStage.Room(World, edge, new Vector3Int(1, 2, 1));
            var top = new Vector3Int(40, 0, 50);
            var zone = new Vector3Int(5, -1, (int)SurfaceWorld.LaneZ);
            World.FlushDirtyChunks();
            string westEdge = Why(edge, Facing.West), onTop = Why(top), inZone = Why(zone);
            sb.AppendLine($"        지상으로 오르는 경사(x=0 에서 서쪽, 출구가 광산 밖)               → \"{westEdge}\"");
            sb.AppendLine($"        광산 윗면 {top} (출구가 한 칸 위 = 맵 밖 하늘)           → \"{onTop}\"");
            sb.AppendLine($"        입구 경사로 구간 {zone}                                   → \"{inZone}\"");
            Debug.Log(sb.ToString());

            Assert.AreEqual(RailNetwork.RampStepReason, westEdge, "지상 판은 경사 레일의 출구 바닥이 아니다");
            Assert.AreEqual(RailNetwork.RampStepReason, onTop, "광산 윗면에서는 더 오를 수 없다");
            Assert.AreEqual("입구 경사로에는 평 레일을 놓는다", inZone);

            // 그리고 정말 놓이고 사슬이 이어진다: 평(뒤) - 경사 - 평(출구)
            var back = ok + Facing.West.Delta();
            CellStage.Room(World, back, new Vector3Int(1, 2, 1));
            World.FlushDirtyChunks();
            Assert.IsTrue(Rails.Place(back, RailKind.Flat, Facing.East), Reason(back, RailKind.Flat, Facing.East));
            Assert.IsTrue(Rails.Place(ok, RailKind.Ramp, Facing.East), Reason(ok, RailKind.Ramp, Facing.East));
            Assert.IsTrue(Rails.Place(ExitOf(ok), RailKind.Flat, Facing.East), Reason(ExitOf(ok), RailKind.Flat, Facing.East));
            var chain = new List<Vector3Int>();
            Assert.IsTrue(Rails.TryGetChain(back, chain)); Assert.AreEqual(3, chain.Count);
            yield return null;
        }

        // ── 1-c. 입구 경사로 구역의 레버·하역장 (B-2 에서 행동이 바뀌었다) ───────────────────────

        [UnityTest]
        public IEnumerator 입구_경사로_위에는_레버와_하역장이_안_놓이고_경사로_가장자리와_착지에는_레일_옆에_놓인다()
        {
            int z = (int)SurfaceWorld.LaneZ;
            var sb = new StringBuilder("[검증] 입구 경사로 구역의 레버·하역장" + System.Environment.NewLine);

            // 경사로 컬럼(x 2~10, z 30~32)의 칸은 박스 위 공기다 — 박스가 받치는 건 표면 추종 레일뿐이라 레버·하역장은 거부된다 (지형 바닥은 박스 0.9m 아래)
            var inZone = new Vector3Int(5, RailNetwork.SurfaceRampCell(5, z).y, z - 1);   // 경사로 옆 줄(z=30)의 표면 칸
            var aboveZone = new Vector3Int(5, 0, z - 1);
            bool leverIn = Yard.CanInstallLever(inZone, Facing.East, out string leverInWhy);
            bool dockIn = Yard.CanInstallDock(aboveZone, Facing.East, out string dockInWhy);
            sb.AppendLine($"        경사로 위 레버 {inZone}: {leverIn} \"{leverInWhy}\" / 하역장 {aboveZone}: {dockIn} \"{dockInWhy}\"");

            // 경사로 바로 위 광산 윗면(x=1)·착지(x=11)는 보통 칸이다. 표면 추종 레일 옆에 놓인다 — 이웃 찾기가 경사로 컬럼을 표면 칸 키로 읽는다.
            var rampRail = RailNetwork.SurfaceRampCell(2, z);
            Assert.IsTrue(Rails.Place(rampRail, RailKind.Flat, Facing.East));
            var topLever = new Vector3Int(SurfaceWorld.TrenchStartX - 1, 0, z);
            bool leverTop = Yard.CanInstallLever(topLever, Facing.East, out string leverTopWhy);
            var landing = new Vector3Int(SurfaceWorld.TrenchEndX, -SurfaceWorld.TrenchDepth, z);
            Assert.IsTrue(Rails.Place(landing, RailKind.Flat, Facing.East), Reason(landing, RailKind.Flat, Facing.East));
            var landingSide = landing + Facing.North.Delta();   // z=32 — 착지 구간의 옆 칸 (트렌치 안, x=11 은 경사로 컬럼 밖)
            bool leverLanding = Yard.CanInstallLever(landingSide, Facing.South, out string leverLandingWhy);
            bool dockLanding = Yard.CanInstallDock(landingSide, Facing.South, out string dockLandingWhy);
            sb.AppendLine($"        경사로 첫 레일 {rampRail} 의 서쪽 광산 윗면 {topLever}: 레버 {leverTop} \"{leverTopWhy ?? "-"}\" / 착지 {landing} 옆 {landingSide}: 레버 {leverLanding} \"{leverLandingWhy ?? "-"}\" 하역장 {dockLanding} \"{dockLandingWhy ?? "-"}\"");
            Debug.Log(sb.ToString());

            Assert.IsFalse(leverIn); Assert.AreEqual(ConveyorNetwork.EntranceRampReason, leverInWhy);
            Assert.IsFalse(dockIn); Assert.AreEqual(ConveyorNetwork.EntranceRampReason, dockInWhy);
            Assert.IsTrue(leverTop, leverTopWhy);
            Assert.IsTrue(leverLanding, leverLandingWhy);
            Assert.IsTrue(dockLanding, dockLandingWhy);
            Inv.Add(ItemType.Lever, 1);
            var lever = Yard.InstallLever(topLever, Facing.East);
            Assert.IsNotNull(lever); Assert.AreEqual(rampRail, lever.RailCell, "레버는 경사로 첫 컬럼의 표면 칸 키 레일에 붙는다");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 입구_경사로_구역의_모든_비레일_설치물은_같은_가드_문구로_거부되고_가장자리_지상과_착지에는_놓인다()
        {
            // 경사로 구역(x 2~10, z 30~32, 표면 칸과 그 위 공기)의 지형 바닥은 박스 0.9m 아래다 — 지형 판정(PlacementGround)에 맡기면 Uneven/NoFloor 가 나오고
            // Uneven 문구는 "평탄화 도구로 다듬을 수 있다" 인데 평탄화는 경사로 컬럼을 거부한다(거짓 안내). 그래서 컨베이어·상자·용광로·주조기·조합기·언로더·판매기·
            // 레버·하역장이 전부 한 가드(ConveyorNetwork.CheckSupport 첫 줄)에서 같은 문구를 받는다.
            var conveyors = Yard.Conveyors;
            var guard = ConveyorNetwork.EntranceRampReason;
            var sb = new StringBuilder("[검증] 입구 경사로 구역의 비레일 설치물 (모든 구역 칸)" + System.Environment.NewLine);

            string Ask(string what, Vector3Int c, bool expectGuard)
            {
                string why;
                bool ok;
                switch (what)
                {
                    case "컨베이어": ok = conveyors.CanPlace(c, out why); break;
                    case "상자": ok = Yard.CanInstallBox(c, out why); break;
                    case "용광로": ok = Yard.CanInstallFurnace(c, out why); break;
                    case "주조기": ok = Yard.CanInstallCaster(c, out why); break;
                    case "조합기": ok = Yard.CanInstallCombiner(c, out why); break;
                    case "언로더": ok = Yard.CanInstallUnloader(c, out why); break;
                    case "판매기": ok = Yard.CanInstallVendor(c, out why); break;
                    case "레버": ok = Yard.CanInstallLever(c, Facing.East, out why); break;
                    default: ok = Yard.CanInstallDock(c, Facing.East, out why); break;
                }
                if (expectGuard) { Assert.IsFalse(ok, $"{what} {c}: 경사로 구역인데 놓인다"); Assert.AreEqual(guard, why, $"{what} {c}"); }
                return ok ? "OK" : why;
            }

            string[] kinds = { "컨베이어", "상자", "용광로", "주조기", "조합기", "언로더", "판매기", "레버", "하역장" };
            int z0 = SurfaceWorld.TrenchMinZ, z1 = SurfaceWorld.TrenchMaxZ;
            int checkedCells = 0, wouldBeUneven = 0, wouldBeNoFloor = 0, wouldBeOther = 0;
            for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchEndX; x++)
            for (int z = z0; z <= z1; z++)
            for (int y = RailNetwork.SurfaceRampCell(x, z).y; y <= 0; y++)
            {
                var c = new Vector3Int(x, y, z);
                Assert.IsTrue(RailNetwork.IsSurfaceRampZone(c), $"{c} 는 경사로 구역이어야 한다");

                // 대조군: 가드가 없었다면 이 칸이 지형 판정(PlacementGround)에서 받았을 사유 — Uneven 이면 "평탄화 도구로 다듬을 수 있다" 는 거짓 안내가 됐다.
                var terrain = PlacementGround.Evaluate(World.Field, c);
                if (terrain == PlacementGround.Verdict.Uneven) wouldBeUneven++;
                else if (terrain == PlacementGround.Verdict.NoFloor) wouldBeNoFloor++;
                else wouldBeOther++;
                foreach (var kind in kinds)
                {
                    // 판매기는 지상 전용(y ≥ 0)이라 땅속 칸(y < 0)은 그 사유가 먼저 나온다 — 가드 앞에 있는 기존 순서.
                    if (kind == "판매기" && y < 0) { Assert.AreEqual(MachineYard.VendorGroundOnlyReason, Ask(kind, c, false), $"판매기 {c}"); continue; }
                    Ask(kind, c, true);
                    checkedCells++;
                }
            }

            // 점유가 가드보다 먼저다: 표면 칸에 레일이 있으면 그 칸은 "레일이 있는 칸이다", 레일 바로 위 칸은 가드.
            var key = RailNetwork.SurfaceRampCell(5, (int)SurfaceWorld.LaneZ);
            Assert.IsTrue(Rails.Place(key, RailKind.Flat, Facing.East));
            string onRail = Ask("상자", key, false);
            string aboveRail = Ask("상자", key + Vector3Int.up, true);
            StringAssert.EndsWith("있는 칸이다", onRail, "레일이 놓인 표면 칸은 점유 사유가 먼저");
            Assert.AreNotEqual(guard, onRail);

            // 경사로 가장자리 지상(x=1)과 착지(x=11)는 보통 칸이다 — 같은 설치물이 놓인다.
            var top = new Vector3Int(SurfaceWorld.TrenchStartX - 1, 0, (int)SurfaceWorld.LaneZ);
            var landing = new Vector3Int(SurfaceWorld.TrenchEndX, -SurfaceWorld.TrenchDepth, (int)SurfaceWorld.LaneZ);
            foreach (var kind in new[] { "컨베이어", "상자", "용광로", "주조기", "조합기", "언로더" })
            {
                string atTop = Ask(kind, top, false), atLanding = Ask(kind, landing, false);
                sb.AppendLine($"        {kind}: 경사로 서쪽 가장자리 {top} {atTop} / 착지 {landing} {atLanding}");
                Assert.AreEqual("OK", atTop, $"{kind} {top}");
                Assert.AreEqual("OK", atLanding, $"{kind} {landing}");
            }
            string vendorTop = Ask("판매기", top, false);   // 지상 전용 — 광산 윗면(y=0)은 놓인다
            Assert.AreEqual("OK", vendorTop, $"판매기 {top}");

            sb.AppendLine($"        경사로 구역의 칸 × 설치물 질의 {checkedCells}번 — 전부 가드 문구 \"{guard}\"; 레일이 있는 표면 칸 \"{onRail}\", 그 위 칸 \"{aboveRail}\"");
            sb.AppendLine($"        대조군(가드가 없었다면 지형 판정이 줬을 사유, 구역 칸 {wouldBeUneven + wouldBeNoFloor + wouldBeOther}개): Uneven(\"평탄화로 다듬을 수 있다\" 거짓 안내) {wouldBeUneven} / NoFloor {wouldBeNoFloor} / 그 밖 {wouldBeOther}");
            Assert.Greater(wouldBeUneven, 0, "경사로 구역에 Uneven 칸이 하나도 없으면 이 가드가 필요한 이유(거짓 안내)를 증명할 수 없다");
            Debug.Log(sb.ToString());
            yield return null;
        }

        // ── 2. 연결·사슬·폴리라인 ────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 평_레일은_자동으로_이어지고_경사_레일은_앞뒤로만_이어진다()
        {
            // ㄱ자: 북으로 3, 동으로 2
            var a = Cell(20, TestDepth, 20);
            var line = Line(a, Facing.North, 3);
            var corner = line[2];
            var east1 = corner + Facing.East.Delta(); var east2 = east1 + Facing.East.Delta();
            Carve2(east1); Carve2(east2);
            Assert.IsTrue(Rails.Place(east1, RailKind.Flat, Facing.East));
            Assert.IsTrue(Rails.Place(east2, RailKind.Flat, Facing.East));

            Rails.TryGet(corner, out var cp);
            int cornerMask = Rails.ConnectionMask(cp);
            Rails.TryGet(line[1], out var mp);
            int midMask = Rails.ConnectionMask(mp);

            var chain = new List<Vector3Int>();
            bool chainOk = Rails.TryGetChain(line[1], chain);

            // 경사: 평(뒤) → 경사 → 평(앞, 한 칸 위)
            var r0 = Cell(30, TestDepth, 30);
            Carve2(r0);
            Assert.IsTrue(Rails.Place(r0, RailKind.Flat, Facing.North));
            var ramp = r0 + Facing.North.Delta();
            Carve2(ramp);
            var top = ramp + Facing.North.Delta() + Vector3Int.up;   // 디딤 블록 위
            Carve2(top);
            Assert.IsTrue(Rails.Place(ramp, RailKind.Ramp, Facing.North), Reason(ramp, RailKind.Ramp, Facing.North));
            Assert.IsTrue(Rails.Place(top, RailKind.Flat, Facing.North), Reason(top, RailKind.Flat, Facing.North));
            // 경사 옆 칸의 평 레일은 경사와 안 이어진다
            var side = ramp + Facing.East.Delta();
            Carve2(side);
            Assert.IsTrue(Rails.Place(side, RailKind.Flat, Facing.North), Reason(side, RailKind.Flat, Facing.North));
            Rails.TryGet(ramp, out var rp);
            int rampMask = Rails.ConnectionMask(rp);
            var rampChain = new List<Vector3Int>();
            Rails.TryGetChain(ramp, rampChain);
            var poly = new List<Vector3>();
            Rails.BuildPolyline(rampChain, poly);

            var sb = new StringBuilder("[검증] 자동 연결과 사슬" + System.Environment.NewLine);
            sb.AppendLine($"        ㄱ자 모서리 {corner} 연결 마스크 {System.Convert.ToString(cornerMask, 2).PadLeft(4, '0')} (S+E 여야), 가운데 {System.Convert.ToString(midMask, 2).PadLeft(4, '0')} (N+S)");
            sb.AppendLine($"        사슬(가운데에서 시작): {chain.Count}칸 {chain[0]} … {chain[chain.Count - 1]}");
            sb.AppendLine($"        경사 {ramp} 마스크 {System.Convert.ToString(rampMask, 2).PadLeft(4, '0')} (N+S 만, 옆 {side} 제외) 사슬 {rampChain.Count}칸");
            for (int i = 0; i < poly.Count; i++) sb.AppendLine($"          폴리라인[{i}] {poly[i]}");
            Debug.Log(sb.ToString());

            Assert.AreEqual((1 << (int)Facing.South) | (1 << (int)Facing.East), cornerMask, "모서리가 남·동으로 이어져야 한다");
            Assert.AreEqual((1 << (int)Facing.North) | (1 << (int)Facing.South), midMask);
            Assert.IsTrue(chainOk);
            Assert.AreEqual(5, chain.Count);
            Assert.AreEqual(a, chain[0]); Assert.AreEqual(east2, chain[4]);
            Assert.AreEqual((1 << (int)Facing.North) | (1 << (int)Facing.South), rampMask, "경사는 앞뒤로만");
            Assert.AreEqual(3, rampChain.Count, "경사 사슬은 평-경사-평 셋 (옆 칸 제외)");
            // 폴리라인 높이: 뒤 평 0.08 → 경사 앞 가장자리 1.08 → 위 평 1.08
            float y0 = r0.y + RailSettings.DeckHeight;
            Assert.AreEqual(y0, poly[0].y, 1e-3f);
            Assert.AreEqual(y0 + 1f, poly[poly.Count - 1].y, 1e-3f);
            for (int i = 1; i < poly.Count; i++) Assert.GreaterOrEqual(poly[i].y, poly[i - 1].y - 1e-4f, "폴리라인이 내려갔다 올라간다");
            yield return null;
        }

        // ── 3. 입구 경사로 ───────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 입구_경사로_위_레일은_표면을_따르고_위아래_평_레일과_이어진다()
        {
            int z = (int)SurfaceWorld.LaneZ;
            // 스테이징 없이 **맨 트렌치**에서 통과해야 한다 (B-1 에서는 테스트가 입구 경사로 칸을 미리 비워 두었다 — 기록: x=2·4·7·9 컬럼이 옛 칸 판정에서 고체로 읽혔다). 표면 추종 레일은 경사로 박스가 받쳐
            // 지형 판정(칸이 비었나·바닥)에서 면제라 키 칸 안에 트렌치 지형이 솟아 있어도 놓인다 — 아래 로그가 그 칸의 지형 판정을 같이 찍는다.
            var sb = new StringBuilder("[검증] 입구 경사로 레일 (컬럼 x 2~10, z 31) — 맨 트렌치, 스테이징 없음" + System.Environment.NewLine);
            sb.AppendLine("        x   칸 키            표면 y(중심)  덱 서쪽/동쪽   종류          키 칸의 지형 판정(PlacementGround, 면제라 안 본다)");

            var top = new Vector3Int(SurfaceWorld.TrenchStartX - 1, 0, z);   // (1,0,31) 광산 상단면
            Assert.IsTrue(Rails.Place(top, RailKind.Flat, Facing.East), Reason(top, RailKind.Flat, Facing.East));
            for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchEndX; x++)
            {
                var c = RailNetwork.SurfaceRampCell(x, z);
                var terrain = PlacementGround.Evaluate(World.Field, c, out float dev);
                Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East), $"x={x}: {Reason(c, RailKind.Flat, Facing.East)}");
                Rails.TryGet(c, out var p);
                sb.AppendLine($"        {x,-3} {c,-17} {RailNetwork.SurfaceRampTop(x + 0.5f),8:0.000}   " +
                              $"{RailNetwork.EdgeHeight(p, Facing.West):0.000}/{RailNetwork.EdgeHeight(p, Facing.East):0.000}   {p.Kind,-11}   {terrain} (어긋남 {dev:0.000}m)");
                Assert.AreEqual(RailKind.SurfaceRamp, p.Kind, "경사로 컬럼의 평 레일은 표면 추종이어야 한다");
                Assert.AreEqual(Mathf.FloorToInt(RailNetwork.SurfaceRampTop(x + 0.5f)), c.y);
            }
            var landing = new Vector3Int(SurfaceWorld.TrenchEndX, -SurfaceWorld.TrenchDepth, z);   // (11,-5,31)
            sb.AppendLine($"        이음 칸 위 {top}: {PlacementGround.Evaluate(World.Field, top)} / 착지 {landing}: {PlacementGround.Evaluate(World.Field, landing)} (둘 다 Ok 여야 — 자연 지형 그대로)");
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(World.Field, top), "경사로 바로 위 광산 윗면 칸이 지지 판정을 통과하지 못한다");
            Assert.AreEqual(PlacementGround.Verdict.Ok, PlacementGround.Evaluate(World.Field, landing), "착지 칸(y=-5 평면, 밀도 0.75/0.25)이 지지 판정을 통과하지 못한다");
            Assert.IsTrue(Rails.Place(landing, RailKind.Flat, Facing.East), Reason(landing, RailKind.Flat, Facing.East));

            var chain = new List<Vector3Int>();
            bool ok = Rails.TryGetChain(top, chain);
            var poly = new List<Vector3>();
            Rails.BuildPolyline(chain, poly);
            float maxGap = 0f;
            for (int i = 1; i < poly.Count; i++)
            {
                // 경사면 위 점은 표면 함수 + 덱 높이와 일치해야 한다 (x 2~11 구간)
                if (poly[i].x >= SurfaceWorld.TrenchStartX && poly[i].x <= SurfaceWorld.TrenchEndX)
                    maxGap = Mathf.Max(maxGap, Mathf.Abs(poly[i].y - (RailNetwork.SurfaceRampTop(poly[i].x) + RailSettings.DeckHeight)));
            }
            sb.AppendLine($"        사슬 {chain.Count}칸 ({chain[0]} → {chain[chain.Count - 1]}), 폴리라인 {poly.Count}점, 표면과의 최대 차 {maxGap:0.0000}m");
            sb.AppendLine($"        첫 점 {poly[0]} 끝 점 {poly[poly.Count - 1]}");
            Debug.Log(sb.ToString());

            Assert.IsTrue(ok);
            Assert.AreEqual(11, chain.Count, "위 평 1 + 경사로 9 + 착지 1");
            Assert.AreEqual(top, chain[0]); Assert.AreEqual(landing, chain[10]);
            Assert.Less(maxGap, 0.001f, "경사로 위 폴리라인이 표면을 안 따른다");
            Assert.AreEqual(RailSettings.DeckHeight, poly[0].y, 1e-3f);
            Assert.AreEqual(-SurfaceWorld.TrenchDepth + RailSettings.DeckHeight, poly[poly.Count - 1].y, 1e-3f);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 경사로를_조준하면_표면_레일_칸이_잡히고_Q_홀드가_컬럼마다_놓는다()
        {
            int z = (int)SurfaceWorld.LaneZ;
            // 경사로 바로 위쪽 지상(x=1)에 서서 경사면을 내려다본다. 사거리 5m 라 컬럼 2~4 까지 닿는다 (5.5 는 5.3m).
            var stand = new Vector3Int(SurfaceWorld.TrenchStartX - 1, 0, z);
            AimRig.Stand(bootstrap, stand, Facing.East);
            Inv.SetSlot(0, ItemType.Rail, 30);
            bootstrap.Hotbar.Select(0);

            var sb = new StringBuilder("[검증] 경사로 조준과 Q 홀드" + System.Environment.NewLine);
            var hits = new List<Vector3Int>();
            const int Columns = 3;
            for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchStartX + Columns; x++)
            {
                // 경사면 위의 점(표면 + 0.01)을 본다
                AimRig.LookAt(bootstrap, new Vector3(x + 0.5f, RailNetwork.SurfaceRampTop(x + 0.5f) + 0.01f, z + 0.5f));
                bool got = Interactor.TryGetAimCell(out var cell);
                sb.AppendLine($"        x={x}.5 표면 조준 → 칸 {(got ? cell.ToString() : "없음")} (기대 {RailNetwork.SurfaceRampCell(x, z)})");
                if (got) hits.Add(cell);
                Interactor.HandleContinuousPlace();
            }
            int placed = 0;
            for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchStartX + Columns; x++)
                if (Rails.Has(RailNetwork.SurfaceRampCell(x, z))) placed++;
            sb.AppendLine($"        홀드로 {Columns}컬럼 지남 → 놓인 표면 레일 {placed}개, 인벤 레일 {Inv.TotalCount(ItemType.Rail)}");

            // 멀리 뛰기(1컬럼 건너뜀) 도 키 y 가 달라도 사이가 채워진다 (2: y -1, 4: y -2)
            Rails.Clear(); Inv.SetSlot(0, ItemType.Rail, 30);
            Interactor.ReleasePlaceHold();
            AimRig.LookAt(bootstrap, new Vector3(2.5f, RailNetwork.SurfaceRampTop(2.5f) + 0.01f, z + 0.5f));
            Interactor.HandleContinuousPlace();
            AimRig.LookAt(bootstrap, new Vector3(4.5f, RailNetwork.SurfaceRampTop(4.5f) + 0.01f, z + 0.5f));
            Interactor.HandleContinuousPlace();
            int jumped = 0;
            for (int x = 2; x <= 4; x++) if (Rails.Has(RailNetwork.SurfaceRampCell(x, z))) jumped++;
            sb.AppendLine($"        2 → 4 컬럼 점프(키 y -1 → -2): 놓인 레일 {jumped}개 (3 이면 사이를 채웠다)");
            Debug.Log(sb.ToString());

            Assert.AreEqual(Columns, hits.Count, "경사로 표면을 조준했는데 칸을 못 잡았다");
            for (int i = 0; i < hits.Count; i++) Assert.AreEqual(RailNetwork.SurfaceRampCell(SurfaceWorld.TrenchStartX + i, z), hits[i]);
            Assert.AreEqual(Columns, placed);
            Assert.AreEqual(3, jumped, "높이가 다른 표면 칸 사이를 보간하지 않았다");
            yield return null;
        }

        // ── 4. 레버·하역장 자리 ──────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 하역장은_레일_끝_옆에만_레버는_아무_레일_옆에_놓이고_하역장_끝은_더_잇지_못한다()
        {
            var a = Cell(20, TestDepth, 20);
            var line = Line(a, Facing.North, 4);
            var endSide = line[3] + Facing.East.Delta();   // 끝 칸 옆
            var midSide = line[1] + Facing.East.Delta();   // 가운데 칸 옆
            var midSide2 = line[2] + Facing.East.Delta();
            var farSide = line[1] + Facing.East.Delta() * 2;   // 레일에서 두 칸 — 옆이 아니다
            Carve2(endSide); Carve2(midSide); Carve2(midSide2); Carve2(farSide);
            Inv.SetSlot(0, ItemType.Lever, 2); Inv.SetSlot(1, ItemType.Dock, 2); Inv.SetSlot(2, ItemType.Loader, 1);

            // 하역장: 가운데 옆은 거부, 끝 옆은 된다
            bool dockMidOk = Yard.CanInstallDock(midSide, Facing.West, out string dockMidWhy);
            bool dockEndOk = Yard.CanInstallDock(endSide, Facing.West, out string dockEndWhy);
            var dock = Yard.InstallDock(endSide, Facing.West, DockMode.Unload);
            // 같은 끝에 적재장은 못 붙는다 (끝 하나에 하나), 반대쪽 끝엔 된다
            var endSide2 = line[3] + Facing.West.Delta(); Carve2(endSide2);
            bool secondOnSameEnd = Yard.CanInstallDock(endSide2, Facing.East, out string secondWhy);
            var otherEnd = line[0] + Facing.East.Delta(); Carve2(otherEnd);
            var loader = Yard.InstallDock(otherEnd, Facing.West, DockMode.Load);
            // 레버: 양 끝이 하역장·적재장으로 찼어도 가운데 옆에 붙는다. 두 칸 떨어지면 안 된다. 하역장 끝 옆(다른 면)도 된다.
            bool leverMidOk = Yard.CanInstallLever(midSide, Facing.West, out string leverMidWhy);
            bool leverFarOk = Yard.CanInstallLever(farSide, Facing.West, out string leverFarWhy);
            var lever = Yard.InstallLever(midSide, Facing.West);
            bool leverAtDockEnd = Yard.CanInstallLever(endSide2, Facing.East, out string leverAtDockEndWhy);
            // 하역장이 붙은 끝을 더 이으려 하면 거부 — 수레가 거기 안 서게 된다
            var extend = line[3] + Facing.North.Delta(); Carve2(extend);
            bool extendOk = Yard.CanPlaceRail(extend, RailKind.Flat, Facing.North, out string extendWhy);

            Debug.Log($"[검증] 레버·하역장 자리 (4칸 사슬, 남쪽 끝 적재장 / 북쪽 끝 하역장)\n" +
                      $"        하역장 가운데 옆: {dockMidOk} \"{dockMidWhy}\" / 끝 옆: {dockEndOk} \"{dockEndWhy ?? "-"}\" → 설치 {dock != null}, 붙은 레일 {dock?.RailCell}\n" +
                      $"        같은 끝 반대편에 적재장: {secondOnSameEnd} \"{secondWhy}\" / 다른 끝에 적재장: {loader != null} {loader}\n" +
                      $"        레버 가운데 옆: {leverMidOk} \"{leverMidWhy ?? "-"}\" → 설치 {lever != null} 붙은 레일 {lever?.RailCell} / 두 칸 떨어져: {leverFarOk} \"{leverFarWhy}\" / 하역장 끝의 다른 면: {leverAtDockEnd} \"{leverAtDockEndWhy ?? "-"}\"\n" +
                      $"        하역장 붙은 끝을 잇기: {extendOk} \"{extendWhy}\"\n" +
                      $"        인벤: 레버 {Inv.TotalCount(ItemType.Lever)} 하역장 {Inv.TotalCount(ItemType.Dock)} 적재장 {Inv.TotalCount(ItemType.Loader)}");

            Assert.IsFalse(dockMidOk); StringAssert.Contains("끝", dockMidWhy);
            Assert.IsTrue(dockEndOk);
            Assert.IsNotNull(dock); Assert.AreEqual(line[3], dock.RailCell);
            Assert.IsFalse(secondOnSameEnd);
            Assert.IsNotNull(loader); Assert.AreEqual(line[0], loader.RailCell); Assert.AreEqual(DockMode.Load, loader.Mode);
            Assert.IsTrue(leverMidOk, leverMidWhy);
            Assert.IsNotNull(lever); Assert.AreEqual(line[1], lever.RailCell);
            Assert.IsFalse(leverFarOk); StringAssert.Contains("레일 옆", leverFarWhy);
            Assert.IsTrue(leverAtDockEnd, leverAtDockEndWhy);
            Assert.IsFalse(extendOk); StringAssert.Contains("붙은 끝", extendWhy);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Lever)); Assert.AreEqual(1, Inv.TotalCount(ItemType.Dock)); Assert.AreEqual(0, Inv.TotalCount(ItemType.Loader));
            yield return null;
        }

        // ── 5. 지지 소실 ────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 레일_아래를_파면_회수되고_자리가_없으면_남는다()
        {
            var a = Cell(20, TestDepth, 20);
            var line = Line(a, Facing.North, 3);
            for (int i = 0; i < Inv.SlotCount; i++) Inv.SetSlot(i, ItemType.IronOre, 100);
            Inv.SetSlot(0, ItemType.Rail, 99);   // 자리 1

            foreach (var c in line) Carve(c + Vector3Int.down);
            int swept1 = Yard.SweepRailSupports();
            int left1 = Rails.Count;
            Inv.SetSlot(1, ItemType.None, 0);
            int swept2 = Yard.SweepRailSupports();

            Debug.Log($"[검증] 레일 지지 소실 (3개, 자리 1)\n" +
                      $"        스윕1: 회수 {swept1}, 남음 {left1} / 빈 칸 뒤 스윕2: 회수 {swept2}, 남음 {Rails.Count}, 인벤 레일 {Inv.TotalCount(ItemType.Rail)} (총량 102)");
            Assert.AreEqual(1, swept1); Assert.AreEqual(2, left1);
            Assert.AreEqual(2, swept2); Assert.AreEqual(0, Rails.Count);
            Assert.AreEqual(102, Inv.TotalCount(ItemType.Rail) + Rails.Count);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 평탄화한_바닥_위의_레일은_스윕이_여러_번_돌아도_안_걷히고_바닥을_직접_없애면_회수되며_스윕은_설치보다_느슨하다()
        {
            var sb = new StringBuilder("[검증] 지지 소실 스윕 — 평탄화한 바닥 / 직접 편집 / 느슨한 판정" + System.Environment.NewLine);
            var origin = Cell(44, TestDepth, 30);
            CellStage.Room(World, origin, new Vector3Int(6, 2, 1));
            Vector3Int At(int i) => origin + Facing.East.Delta() * i;
            CellStage.Bump(World, At(1), 0, 0.10f);    // Uneven
            CellStage.Notch(World, At(2), 0);          // NoFloor
            CellStage.HalfFill(World, At(3), 0.6f);    // Buried
            World.FlushDirtyChunks();
            for (int i = 1; i <= 3; i++) Assert.IsFalse(Rails.CanPlace(At(i), RailKind.Flat, Facing.East, out _), $"무대: {At(i)} 는 거부돼야 한다");
            for (int i = 1; i <= 3; i++) Assert.IsTrue(Flatten(At(i)).Ok, $"{At(i)} 평탄화");
            for (int i = 0; i <= 5; i++) Assert.IsTrue(Rails.Place(At(i), RailKind.Flat, Facing.East), $"{At(i)}: {Reason(At(i), RailKind.Flat, Facing.East)}");

            // 평탄화한 바닥(0.75/0.25 모양 — 이진 스테이징의 1.0/0 과 다르다) 위의 레일이 스윕 10번을 견딘다
            int swept = 0;
            for (int i = 0; i < 10; i++) swept += Yard.SweepRailSupports();
            sb.AppendLine($"        평탄화한 바닥 위 레일 {Rails.Count}개, 스윕 10번: 회수 {swept}");
            Assert.AreEqual(0, swept, "설치 직후 스윕이 레일을 걷었다 (설치 통과 ⊂ 스윕 유지가 깨졌다)");
            Assert.AreEqual(6, Rails.Count);

            // 느슨한 판정: 바닥이 10cm 솟았다고 이미 놓인 레일을 걷지 않는다 (설치라면 Uneven 으로 거부될 모양)
            CellStage.Bump(World, At(0), 0, 0.10f); World.FlushDirtyChunks();
            Assert.AreEqual(PlacementGround.Verdict.Uneven, PlacementGround.Evaluate(World.Field, At(0)), "무대: 설치 판정으로는 Uneven 이어야 한다");
            swept = Yard.SweepRailSupports();
            sb.AppendLine($"        바닥이 10cm 솟음(설치 판정 Uneven): 스윕 회수 {swept}");
            Assert.AreEqual(0, swept, "10cm 솟은 바닥 때문에 레일이 걷혔다");

            // 바닥을 직접 편집(굴착 보호를 우회)으로 없애면 회수된다 — 받치는 바닥이 비었다
            CellStage.ClearCell(World, At(2) + Vector3Int.down); World.FlushDirtyChunks();
            swept = Yard.SweepRailSupports();
            sb.AppendLine($"        {At(2)} 아래 칸을 직접 비움: 스윕 회수 {swept}, 그 칸 레일 {Rails.Has(At(2))}, 인벤 레일 {Inv.TotalCount(ItemType.Rail)}");
            Assert.AreEqual(1, swept); Assert.IsFalse(Rails.Has(At(2)));
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Rail));

            // 칸이 지형으로 메워져도 회수된다
            CellStage.FillCell(World, At(4), BlockType.WeakStone); World.FlushDirtyChunks();
            swept = Yard.SweepRailSupports();
            sb.AppendLine($"        {At(4)} 칸을 메움: 스윕 회수 {swept}, 남은 레일 {Rails.Count}, 인벤 레일 {Inv.TotalCount(ItemType.Rail)}");
            Assert.AreEqual(1, swept); Assert.IsFalse(Rails.Has(At(4)));
            Assert.AreEqual(4, Rails.Count); Assert.AreEqual(2, Inv.TotalCount(ItemType.Rail));
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 바닥이_사라진_레일은_인벤이_가득이면_회수되지_않고_제자리에_남았다가_자리가_나면_회수된다()
        {
            var a = Cell(44, TestDepth, 36);
            var line = Line(a, Facing.East, 4);
            for (int i = 0; i < Inv.SlotCount; i++) Inv.SetSlot(i, ItemType.IronOre, 100);   // 인벤 가득
            foreach (var c in line) CellStage.ClearCell(World, c + Vector3Int.down);
            World.FlushDirtyChunks();

            int swept1 = Yard.SweepRailSupports();
            int left1 = Rails.Count;
            Inv.SetSlot(3, ItemType.None, 0);   // 자리 한 칸 (레일 쌓임 100)
            int swept2 = Yard.SweepRailSupports();
            Debug.Log($"[검증] 인벤 가득 + 바닥 소실: 스윕1 회수 {swept1}, 남음 {left1} / 자리가 생긴 뒤 스윕2 회수 {swept2}, 남음 {Rails.Count}, 인벤 레일 {Inv.TotalCount(ItemType.Rail)}");
            Assert.AreEqual(0, swept1, "자리가 없는데 레일을 걷었다 — 산 물건이 사라진다");
            Assert.AreEqual(4, left1);
            Assert.AreEqual(4, swept2); Assert.AreEqual(0, Rails.Count);
            Assert.AreEqual(4, Inv.TotalCount(ItemType.Rail));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 표면_추종_레일과_지상_판_레일은_지형_판정과_스윕에서_면제다()
        {
            int z = (int)SurfaceWorld.LaneZ;
            var sb = new StringBuilder("[검증] 면제 — 표면 추종(경사로 박스가 받침) / 지상 판(프리미티브)" + System.Environment.NewLine);

            // 표면 추종: 키 칸이 지형으로 메워져 있고 바로 아래가 허공이어도 놓이고 스윕이 안 걷는다
            var key = RailNetwork.SurfaceRampCell(5, z);
            CellStage.FillCell(World, key, BlockType.WeakStone);
            CellStage.ClearCell(World, key + Vector3Int.down);
            World.FlushDirtyChunks();
            var verdict = PlacementGround.Evaluate(World.Field, key);
            bool placed = Rails.Place(key, RailKind.Flat, Facing.East);
            Rails.TryGet(key, out var piece);

            // 같은 상태의 보통 칸은 거부된다 — 그래서 위 결과가 면제의 증거다
            var plain = Cell(30, TestDepth, 40);
            CellStage.FillCell(World, plain, BlockType.WeakStone);
            bool plainOk = Rails.CanPlace(plain, RailKind.Flat, Facing.East, out string plainWhy);

            // 지상 판(웅덩이 포함): 지형 표본이 없는 프리미티브라 바닥 판정을 안 본다
            var ground = new Vector3Int(-20, 0, z);   // 웅덩이(x -32 ± 5) 밖의 지상 평지
            var pond = new Vector3Int((int)SurfaceWorld.ValleyX, 0, z);
            bool groundPlaced = Rails.Place(ground, RailKind.Flat, Facing.East);
            bool pondPlaced = Rails.Place(pond, RailKind.Flat, Facing.East);

            int swept = 0;
            for (int i = 0; i < 10; i++) swept += Yard.SweepRailSupports();
            sb.AppendLine($"        표면 키 칸 {key} (지형 판정 {verdict}, 바닥 비움): 놓임={placed} 종류 {piece.Kind} / 같은 상태의 보통 칸 {plain}: {plainOk} \"{plainWhy}\"");
            sb.AppendLine($"        지상 {ground}: {groundPlaced}, 웅덩이 {pond}: {pondPlaced} → 스윕 10번 회수 {swept}, 남은 레일 {Rails.Count}");
            Debug.Log(sb.ToString());

            Assert.AreNotEqual(PlacementGround.Verdict.Ok, verdict, "무대: 키 칸은 일반 판정으로는 거부돼야 한다");
            Assert.IsTrue(placed); Assert.AreEqual(RailKind.SurfaceRamp, piece.Kind);
            Assert.IsFalse(plainOk); Assert.AreEqual(PlacementGround.BuriedReason, plainWhy);
            Assert.IsTrue(groundPlaced); Assert.IsTrue(pondPlaced);
            Assert.AreEqual(0, swept); Assert.AreEqual(3, Rails.Count);
            yield return null;
        }

        // ── 5-b. 굴착 보호 — 경사 레일의 출구 칸과 디딤 ───────────────────────────────

        struct Owned { public int[] Index; public ushort[] Density; public byte[] Material; }

        /// <summary>칸 + 그 아래 지지 칸(= PlacementGround.OwnedSamples, 표본 16개)의 밀도·재질 스냅샷.</summary>
        Owned Snapshot(Vector3Int cell)
        {
            PlacementGround.OwnedSamples(cell, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1);
            var idx = new List<int>();
            for (int k = k0; k <= k1; k++)
            for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                idx.Add(DensityField.Index(i, j, k));
            var snap = new Owned { Index = idx.ToArray(), Density = new ushort[idx.Count], Material = new byte[idx.Count] };
            for (int n = 0; n < snap.Index.Length; n++)
            {
                snap.Density[n] = World.Field.Density[snap.Index[n]];
                snap.Material[n] = World.Field.Material[snap.Index[n]];
            }
            return snap;
        }

        int ChangedSince(Owned snap)
        {
            int changed = 0;
            for (int n = 0; n < snap.Index.Length; n++)
                if (World.Field.Density[snap.Index[n]] != snap.Density[n] || World.Field.Material[snap.Index[n]] != snap.Material[n]) changed++;
            return changed;
        }

        /// <summary>계단 한 단(c 와 출구 E)을 약한 돌 한가운데에 판다 — 둘레 재질을 통일해(광석·암반이 구에 섞이면 인벤·티어가 변수가 된다) 갱도 폭 1, 높이 2.</summary>
        Vector3Int BuildStairOne(int z)
        {
            var c = Cell(44, TestDepth, z);
            CellStage.FillMaterial(World, new Vector3Int(c.x - 3, c.y - 3, z - 3), new Vector3Int(8, 9, 7), BlockType.WeakStone);
            CellStage.StairUp(World, c, Facing.East, 1, BlockType.WeakStone);
            World.FlushDirtyChunks();
            return c;
        }

        /// <summary>갱도 북쪽 벽(z+1 면)에서 칸 바닥 위 0.3m 를 겨눈다 — 구(반지름 0.8 / 1.6)가 그 칸의 바닥 지지 칸 윗층까지 걸친다.</summary>
        void AimWall(Vector3Int cell)
        {
            var eye = new Vector3(cell.x + 0.5f, cell.y + 1.0f, cell.z + 0.2f);
            var target = new Vector3(cell.x + 0.5f, cell.y + 0.3f, cell.z + 1.0f);
            MiningRig.LookFrom(bootstrap, eye, target);
            bootstrap.Miner.Tick(false, 0f);
        }

        int DigWall(Vector3Int cell, int ticks)
        {
            var ledger = new MiningRig.Ledger(bootstrap.Miner);
            for (int t = 0; t < ticks; t++)
            {
                AimWall(cell);
                ledger.Step();
            }
            return ledger.Ticks;
        }

        [UnityTest]
        public IEnumerator 경사_레일은_자기_칸과_출구_칸과_그_디딤_바닥을_굴착이_못_깎고_걷으면_깎인다()
        {
            var sb = new StringBuilder("[검증] 경사 레일 굴착 보호 — 칸 c, 출구 E, 디딤(E 의 지지 칸 = c+동). 사슬 끝 경사(출구에 레일 없음)" + System.Environment.NewLine);
            Vector3Int ExitOf(Vector3Int c) => c + Facing.East.Delta() + Vector3Int.up;
            var miner = bootstrap.Miner;
            Assert.IsNotNull(miner.Protection, "무대: 부트스트랩이 Miner.Protection 을 Yard 로 배선해야 한다");
            int z = 10;

            foreach (var tool in new[] { PickaxeTier.Wood, PickaxeTier.Drill })
            {
                var guarded = BuildStairOne(z); z += 8;
                var control = BuildStairOne(z); z += 8;   // 대조군은 **다른 계단**이다 — 첫 구가 벽을 파 물러난 자리에선 구가 지지 칸에 안 닿는다
                Assert.IsTrue(Rails.Place(guarded, RailKind.Ramp, Facing.East), Reason(guarded, RailKind.Ramp, Facing.East));
                Assert.IsTrue(Rails.Place(control, RailKind.Ramp, Facing.East), Reason(control, RailKind.Ramp, Facing.East));
                Assert.IsFalse(Rails.Has(ExitOf(guarded)), "무대: 출구에 레일이 없는 사슬 끝 경사여야 한다");
                var owned = new[] { Snapshot(guarded), Snapshot(ExitOf(guarded)) };
                var controlOwned = new[] { Snapshot(control), Snapshot(ExitOf(control)) };
                MiningRig.Equip(bootstrap, tool);
                miner.Protection = Yard;

                int ticksC = DigWall(guarded, 100);
                int ticksE = DigWall(ExitOf(guarded), 100);
                int changedC = ChangedSince(owned[0]), changedE = ChangedSince(owned[1]);
                sb.AppendLine($"        {tool}: 깎기 틱 {ticksC}+{ticksE}, 보호 표본 c {owned[0].Index.Length}개 중 바뀐 것 {changedC} / 출구+디딤 {owned[1].Index.Length}개 중 바뀐 것 {changedE}");
                Assert.Greater(ticksC, 5, $"{tool}: 깎기가 안 돌았다 — 무대 문제");
                Assert.AreEqual(0, changedC, $"{tool}: 경사 레일 칸과 그 아래 바닥이 깎였다");
                Assert.AreEqual(0, changedE, $"{tool}: 경사 레일 출구 칸과 디딤(출구의 바닥)이 깎였다 — 레일이 허공에 선다");

                // 대조군: 같은 계단을 보호 없이 파면 출구+디딤 표본이 깎인다 — 구가 실제로 거기까지 닿았다는 증거
                miner.Protection = null;
                DigWall(control, 100);
                DigWall(ExitOf(control), 100);
                int controlChanged = ChangedSince(controlOwned[0]) + ChangedSince(controlOwned[1]);
                int controlStep = ChangedSince(controlOwned[1]);
                sb.AppendLine($"        {tool} 대조군(보호 끔): 같은 표본 중 바뀐 것 {controlChanged} (출구+디딤 쪽 {controlStep})");
                Assert.Greater(controlStep, 0, $"{tool}: 보호를 꺼도 출구+디딤이 안 깎인다 — 구가 안 닿는 무대라 위 단언이 아무것도 증명하지 못한다");
                miner.Protection = Yard;
            }
            Debug.Log(sb.ToString());
            yield return null;
        }

        [UnityTest]
        public IEnumerator 경사_레일의_보호_칸_진리표는_출구와_디딤을_포함하고_머리_위와_표면_추종은_제외하며_걷으면_풀린다()
        {
            var c = Cell(20, TestDepth, 20);
            var step = c + Facing.East.Delta();                 // 디딤 = 출구의 지지 칸
            var exit = step + Vector3Int.up;                    // 출구
            var head = c + Vector3Int.up;                       // 머리 위
            CellStage.StairUp(World, c, Facing.East, 1);
            World.FlushDirtyChunks();
            Assert.IsTrue(Rails.Place(c, RailKind.Ramp, Facing.East), Reason(c, RailKind.Ramp, Facing.East));

            var rows = new (string label, Vector3Int cell, bool protectedExpected)[]
            {
                ("경사 레일 칸", c, true),
                ("그 아래 지지 칸", c + Vector3Int.down, true),
                ("출구 칸", exit, true),
                ("출구의 지지 칸(디딤)", step, true),
                ("머리 위 칸(공기 — 지킬 표본이 없다)", head, false),
                ("출구 바로 위", exit + Vector3Int.up, false),
                ("디딤 아래 칸", step + Vector3Int.down, false),
                ("뒤 칸(서쪽)", c + Facing.West.Delta(), false),
                ("옆 칸(북쪽)", c + Facing.North.Delta(), false),
            };
            var sb = new StringBuilder("[검증] 경사 레일 보호 칸 진리표 (MachineYard.IsCellProtected)" + System.Environment.NewLine);
            foreach (var row in rows)
            {
                bool got = Yard.IsCellProtected(row.cell);
                sb.AppendLine($"        {row.label,-36} {row.cell,-14} → {got}");
                Assert.AreEqual(row.protectedExpected, got, row.label);
            }

            // 다른 방향으로 오르는 경사도 같은 규칙 (출구 = c + 오르는 방향 + 위)
            var c2 = Cell(30, TestDepth, 30);
            CellStage.StairUp(World, c2, Facing.North, 1);
            World.FlushDirtyChunks();
            Assert.IsTrue(Rails.Place(c2, RailKind.Ramp, Facing.North));
            var exit2 = c2 + Facing.North.Delta() + Vector3Int.up;
            Assert.IsTrue(Yard.IsCellProtected(exit2)); Assert.IsTrue(Yard.IsCellProtected(c2 + Facing.North.Delta()));
            Assert.IsFalse(Yard.IsCellProtected(c2 + Facing.East.Delta()), "오르는 방향이 아닌 옆 칸은 지키지 않는다");

            // 표면 추종 레일은 제외 (박스가 받친다)
            var key = RailNetwork.SurfaceRampCell(5, (int)SurfaceWorld.LaneZ);
            Assert.IsTrue(Rails.Place(key, RailKind.Flat, Facing.East));
            bool keyProtected = Yard.IsCellProtected(key), belowKey = Yard.IsCellProtected(key + Vector3Int.down);
            sb.AppendLine($"        표면 추종 레일 칸 {key}: {keyProtected} / 그 아래 {belowKey} (둘 다 false)");

            // 걷으면 풀린다 — 별도 색인이 없어 철거 경로가 어디든 같은 답이다
            Assert.IsTrue(Rails.Remove(c));
            sb.AppendLine($"        경사 레일을 걷은 뒤: 칸 {Yard.IsCellProtected(c)} 출구 {Yard.IsCellProtected(exit)} 디딤 {Yard.IsCellProtected(step)} (전부 false)");
            Debug.Log(sb.ToString());
            Assert.IsFalse(keyProtected); Assert.IsFalse(belowKey);
            Assert.IsFalse(Yard.IsCellProtected(c)); Assert.IsFalse(Yard.IsCellProtected(exit)); Assert.IsFalse(Yard.IsCellProtected(step));
            yield return null;
        }

        [UnityTest]
        public IEnumerator 계단은_다듬고_놓고_다음_칸을_다듬는_순서로_짤_수_있고_놓은_경사_레일의_칸_출구_디딤은_평탄화가_거부한다()
        {
            var sb = new StringBuilder("[검증] 계단 짜는 순서 — 다듬고 → 놓고 → 다음 칸 다듬고 → 놓고, 놓은 뒤엔 보호" + System.Environment.NewLine);
            var origin = Cell(30, TestDepth, 46);
            CellStage.FillMaterial(World, new Vector3Int(origin.x - 2, origin.y - 3, origin.z - 3), new Vector3Int(5, 12, 12), BlockType.WeakStone);   // 광석·광맥이 끼지 않게
            var start = origin + Facing.South.Delta();
            var walk = new Vector3Int[5];
            for (int i = 0; i < walk.Length; i++) walk[i] = origin + (Facing.North.Delta() + Vector3Int.up) * i;

            Assert.IsTrue(Flatten(start).Ok);
            Assert.IsTrue(Rails.Place(start, RailKind.Flat, Facing.North), Reason(start, RailKind.Flat, Facing.North));
            Assert.IsTrue(Flatten(walk[0]).Ok);
            for (int i = 0; i < 4; i++)
            {
                var next = Flatten(walk[i + 1]);   // 출구가 될 다음 칸을 먼저 다듬는다 — 앞서 놓은 경사 레일들은 이 칸을 안 지킨다
                Assert.IsTrue(next.Ok, $"{walk[i + 1]} 평탄화가 거부됐다: {next.Reason}");
                Assert.IsTrue(Rails.Place(walk[i], RailKind.Ramp, Facing.North), $"경사 {i}: {Reason(walk[i], RailKind.Ramp, Facing.North)}");

                // 놓은 직후: 그 경사 레일의 칸·출구는 평탄화가 거부한다 (바닥을 고치다 레일이 허공에 서지 않게)
                var onRamp = Flatten(walk[i]);
                var onExit = Flatten(walk[i + 1]);
                sb.AppendLine($"        경사 {i} 를 놓은 뒤: 그 칸 {walk[i]} 평탄화 → {onRamp.Refusal}, 출구 {walk[i + 1]} 평탄화 → {onExit.Refusal} (\"{onExit.Reason}\")");
                Assert.AreEqual(FlattenRefusal.Protected, onRamp.Refusal);
                Assert.AreEqual(FlattenRefusal.Protected, onExit.Refusal);
                Assert.AreEqual(TerrainFlattener.ProtectedReason, onExit.Reason);
            }
            Assert.IsTrue(Rails.Place(walk[4], RailKind.Flat, Facing.North), Reason(walk[4], RailKind.Flat, Facing.North));
            var chain = new List<Vector3Int>();
            Assert.IsTrue(Rails.TryGetChain(start, chain)); Assert.AreEqual(6, chain.Count);

            // 걷으면 다시 다듬을 수 있다 (꼭대기 평 레일도 설치물이라 같이 걷는다)
            var whileStanding = Flatten(walk[4]);
            Assert.IsTrue(Rails.Remove(walk[3])); Assert.IsTrue(Rails.Remove(walk[4]));
            var afterRemove = Flatten(walk[4]);
            sb.AppendLine($"        꼭대기 평 레일이 선 출구 {walk[4]} 평탄화 → {whileStanding.Refusal} / 경사 3 과 꼭대기를 걷은 뒤 → {(afterRemove.Ok ? "허용" : afterRemove.Reason)}");
            Debug.Log(sb.ToString());
            Assert.AreEqual(FlattenRefusal.Protected, whileStanding.Refusal);
            Assert.IsTrue(afterRemove.Ok, afterRemove.Reason);
            yield return null;
        }

        // ── 6. 세이브 ────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 레일_레버_하역장이_세이브를_왕복하고_주행_중_저장은_발_아래_칸에_정렬돼_멈춘다()
        {
            int z = (int)SurfaceWorld.LaneZ;
            // 지하 직선 + 경사 하나 + 입구 경사로 표면 3칸
            var a = Cell(20, TestDepth, 20);
            var line = Line(a, Facing.North, 3);
            var ramp = line[2] + Facing.North.Delta(); Carve2(ramp);
            var top = ramp + Facing.North.Delta() + Vector3Int.up; Carve2(top);
            Assert.IsTrue(Rails.Place(ramp, RailKind.Ramp, Facing.North), Reason(ramp, RailKind.Ramp, Facing.North));
            Assert.IsTrue(Rails.Place(top, RailKind.Flat, Facing.North));
            for (int x = 2; x < 5; x++) Assert.IsTrue(Rails.Place(RailNetwork.SurfaceRampCell(x, z), RailKind.Flat, Facing.East));
            var leverCell = line[0] + Facing.East.Delta(); Carve2(leverCell);
            var dockCell = top + Facing.East.Delta(); Carve2(dockCell);
            Inv.SetSlot(0, ItemType.Lever, 1); Inv.SetSlot(1, ItemType.Loader, 1);
            Assert.IsNotNull(Yard.InstallLever(leverCell, Facing.West));
            Assert.IsNotNull(Yard.InstallDock(dockCell, Facing.West, DockMode.Load));

            var before = new List<RailPiece>(Rails.All);
            var cart = bootstrap.Cart;
            Inv.Add(ItemType.Minecart, 1);
            Assert.IsTrue(Yard.InstallCart(line[0]));
            var polyChain = new List<Vector3Int> { line[0], line[1], line[2] };
            var poly = new List<Vector3>(); Rails.BuildPolyline(polyChain, poly);
            Assert.IsTrue(cart.BeginTravel(poly));
            Yard.Step(1f / 60f); Yard.Step(1f / 60f);
            Vector3 midTravel = cart.transform.position;
            bool travelingBefore = cart.IsTraveling;
            Assert.IsTrue(Yard.CartRailCell(out var midCell));

            var save = SaveSystem.Save(World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath,
                                       cart, Yard, bootstrap.Hotbar);
            Assert.IsTrue(save.Ok, save.Message);

            Yard.Clear();
            Assert.AreEqual(0, Rails.Count);
            Assert.IsFalse(Yard.CartPlaced, "Clear 가 수레를 내리지 않았다");
            var load = SaveSystem.Load(World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath,
                                       cart, Yard, bootstrap.Hotbar);
            yield return null;

            var after = new List<RailPiece>(Rails.All);
            var lever = Yard.Levers.Count > 0 ? Yard.Levers[0] : null;
            var dock = Yard.Docks.Count > 0 ? Yard.Docks[0] : null;
            string json = File.ReadAllText(savePath);

            Debug.Log($"[검증] 2c 세이브 왕복 (버전 {SaveFormat.CurrentVersion})\n" +
                      $"        레일 {before.Count} → {after.Count}, 레버 {Yard.LeverCount} (붙은 레일 {lever?.RailCell}, wired={lever?.IsWired}), " +
                      $"하역장 {Yard.DockCount} (모드 {dock?.Mode}, 붙은 레일 {dock?.RailCell}, wired={dock?.IsWired})\n" +
                      $"        주행 중 저장: 저장 전 달리는 중={travelingBefore} @ {midTravel} (칸 {midCell}) → 복원 후 달리는 중={cart.IsTraveling}, 설치={Yard.CartPlaced}, 위치 {cart.transform.position}, 파일 placed={json.Contains("\"placed\": true")}\n" +
                      $"        파일에 \"rails\" {json.Contains("\"rails\"")}, \"levers\" {json.Contains("\"levers\"")}, \"docks\" {json.Contains("\"docks\"")}");

            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(before.Count, after.Count);
            foreach (var p in before)
            {
                Assert.IsTrue(Rails.TryGet(p.Cell, out var q), $"{p.Cell} 가 복원되지 않았다");
                Assert.AreEqual(p.Kind, q.Kind); Assert.AreEqual(p.Facing, q.Facing);
            }
            Assert.IsNotNull(lever); Assert.IsTrue(lever.IsWired); Assert.AreEqual(line[0], lever.RailCell);
            Assert.IsNotNull(dock); Assert.AreEqual(DockMode.Load, dock.Mode); Assert.IsTrue(dock.IsWired); Assert.AreEqual(top, dock.RailCell);
            Assert.IsTrue(travelingBefore);
            Assert.IsFalse(cart.IsTraveling, "복원된 수레가 옛 폴리라인으로 계속 달린다");
            Assert.IsTrue(Yard.CartPlaced && Yard.CartRailCell(out var afterCell) && afterCell == midCell, "주행 중 저장한 발 아래 칸이 아니다");
            Rails.TryGet(midCell, out var underPiece);
            Assert.Less(Vector3.Distance(cart.transform.position, RailNetwork.CenterPoint(underPiece)), 0.01f, "그 칸의 덱 중심에 정렬되지 않았다");
        }

        [UnityTest]
        public IEnumerator 평탄화로_짠_계단과_경사_레일이_세이브를_왕복하고_복원_직후_스윕이_안_걷는다()
        {
            var origin = Cell(30, TestDepth, 46);
            CellStage.FillMaterial(World, new Vector3Int(origin.x - 2, origin.y - 3, origin.z - 3), new Vector3Int(5, 12, 12), BlockType.WeakStone);
            var start = origin + Facing.South.Delta();
            var walk = new Vector3Int[5];
            for (int i = 0; i < walk.Length; i++) walk[i] = origin + (Facing.North.Delta() + Vector3Int.up) * i;
            var cells = new List<Vector3Int> { start };
            cells.AddRange(walk);
            foreach (var c in cells) Assert.IsTrue(Flatten(c).Ok, $"{c} 평탄화");
            Assert.IsTrue(Rails.Place(start, RailKind.Flat, Facing.North));
            for (int i = 0; i < 4; i++) Assert.IsTrue(Rails.Place(walk[i], RailKind.Ramp, Facing.North));
            Assert.IsTrue(Rails.Place(walk[4], RailKind.Flat, Facing.North));
            var before = new List<RailPiece>(Rails.All);

            var save = SaveSystem.Save(World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath,
                                       bootstrap.Cart, Yard, bootstrap.Hotbar);
            Assert.IsTrue(save.Ok, save.Message);

            Yard.Clear();
            Assert.AreEqual(0, Rails.Count);
            var load = SaveSystem.Load(World, bootstrap.PlayerController.transform, bootstrap.PlayerController, Inv,
                                       bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath,
                                       bootstrap.Cart, Yard, bootstrap.Hotbar);
            yield return null;
            World.FlushDirtyChunks();
            Assert.IsTrue(load.Ok, load.Message);
            Assert.AreEqual(before.Count, Rails.Count);

            var verdicts = new StringBuilder();
            foreach (var c in cells)
            {
                var v = PlacementGround.Evaluate(World.Field, c, out float dev);
                verdicts.Append($"{c}:{v}({dev:0.000}) ");
                Assert.AreEqual(PlacementGround.Verdict.Ok, v, $"{c}: 복원한 지형의 바닥이 평평하지 않다");
            }
            int swept = 0;
            for (int i = 0; i < 10; i++) swept += Yard.SweepRailSupports();
            Debug.Log($"[검증] 평탄화한 계단 세이브 왕복 (v{SaveFormat.CurrentVersion}) — 레일 {before.Count} → {Rails.Count}, 복원 직후 스윕 10번 회수 {swept}\n        지지 판정 {verdicts}");
            Assert.AreEqual(0, swept, "복원 직후 스윕이 평탄화한 계단 위의 레일을 걷었다 — 지형(밀도·재질)이 설치물보다 먼저 완전히 복원돼야 한다");
            foreach (var p in before)
            {
                Assert.IsTrue(Rails.TryGet(p.Cell, out var q), $"{p.Cell} 가 복원되지 않았다");
                Assert.AreEqual(p.Kind, q.Kind); Assert.AreEqual(p.Facing, q.Facing);
            }
            // 복원한 보호도 그대로다 — 출구와 디딤 (별도 색인이 없어 복원 경로가 판정을 안 거쳐도 같은 답이다)
            Assert.IsTrue(Yard.IsCellProtected(walk[1]) && Yard.IsCellProtected(walk[0] + Facing.North.Delta()));
        }
    }
}
