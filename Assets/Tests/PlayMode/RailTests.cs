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
        void Carve(Vector3Int c) => World.SetBlock(c.x, c.y, c.z, BlockType.Air);
        void Carve2(Vector3Int c) { Carve(c); Carve(c + Vector3Int.up); }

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
            World.SetBlock(front.x, front.y, front.z, BlockType.WeakStone);
            World.SetBlock(r.x, r.y + 1, r.z, BlockType.WeakStone);   // 머리 위를 막으면 거부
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
            LegacyStaging.CarveEntranceRampCells(World);   // B-1: 새 지형 트렌치의 칸 판정을 옛 블록 세계처럼 (LegacyStaging 주석)
            var sb = new StringBuilder("[검증] 입구 경사로 레일 (컬럼 x 2~10, z 31)" + System.Environment.NewLine);
            sb.AppendLine("        x   칸 키            표면 y(중심)  덱 서쪽/동쪽   종류");

            var top = new Vector3Int(SurfaceWorld.TrenchStartX - 1, 0, z);   // (1,0,31) 광산 상단면
            Assert.IsTrue(Rails.Place(top, RailKind.Flat, Facing.East), Reason(top, RailKind.Flat, Facing.East));
            for (int x = SurfaceWorld.TrenchStartX; x < SurfaceWorld.TrenchEndX; x++)
            {
                var c = RailNetwork.SurfaceRampCell(x, z);
                Assert.IsTrue(Rails.Place(c, RailKind.Flat, Facing.East), $"x={x}: {Reason(c, RailKind.Flat, Facing.East)}");
                Rails.TryGet(c, out var p);
                sb.AppendLine($"        {x,-3} {c,-17} {RailNetwork.SurfaceRampTop(x + 0.5f),8:0.000}   " +
                              $"{RailNetwork.EdgeHeight(p, Facing.West):0.000}/{RailNetwork.EdgeHeight(p, Facing.East):0.000}   {p.Kind}");
                Assert.AreEqual(RailKind.SurfaceRamp, p.Kind, "경사로 컬럼의 평 레일은 표면 추종이어야 한다");
                Assert.AreEqual(Mathf.FloorToInt(RailNetwork.SurfaceRampTop(x + 0.5f)), c.y);
            }
            var landing = new Vector3Int(SurfaceWorld.TrenchEndX, -SurfaceWorld.TrenchDepth, z);   // (11,-5,31)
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
            LegacyStaging.CarveEntranceRampCells(World);   // B-1: 새 지형 트렌치의 칸 판정을 옛 블록 세계처럼 (LegacyStaging 주석)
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

        // ── 6. 세이브 ────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 레일_레버_하역장이_세이브를_왕복하고_주행_중_저장은_발_아래_칸에_정렬돼_멈춘다()
        {
            int z = (int)SurfaceWorld.LaneZ;
            LegacyStaging.CarveEntranceRampCells(World);   // B-1: 새 지형 트렌치의 칸 판정을 옛 블록 세계처럼 (LegacyStaging 주석)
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
    }
}
