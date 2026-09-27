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
    /// 2c 리뷰에서 나온 구멍들 — 각각 수정 전에 실패하던 시나리오다.
    /// 주행 중 E 로 상자 열기 / 외톨이 레일 + 하역장 연장 / 레버 몸통 조준 E·X / 레버 재연결 / 레버 UI 거부 사유 /
    /// 탑승 중 고스트·안내 숨김 / 적재장 광종 건너뛰기 / 레일 칸 위 상자 거부 / 경사로 밑 y=-5 레일 연결 /
    /// 끝 3m 안 막힘도 스톨 / 사슬 끝 경사 도착 / X 철거 경로 / 내리기 하역장 쪽 벨트 정지 / 주행 중 지지 스윕 보류.
    /// </summary>
    public class RailReviewTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        RailNetwork Rails => bootstrap.Yard.Rails;
        ConveyorNetwork Net => bootstrap.Yard.Conveyors;
        Minecart Cart => bootstrap.Cart;
        Inventory Inv => bootstrap.Inventory;
        ProjectMine.Player.SurfaceInteractor Interactor => bootstrap.Interactor;

        const int TestDepth = 6;
        const float Dt = 1f / 60f;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = Dt;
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
        void Carve(Vector3Int c) => World.SetBlock(c.x, c.y, c.z, BlockType.Air);
        void Carve2(Vector3Int c) { Carve(c); Carve(c + Vector3Int.up); }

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

        /// <summary>수레를 레일 칸에 설치한다 (인벤 → 레일, 게임과 같은 경로). 놓여 있으면 먼저 걷는다.</summary>
        void PlaceCartOn(Vector3Int railCell)
        {
            if (Yard.CartPlaced) Assert.IsTrue(Yard.RemoveCart(), "무대: 먼저 놓인 수레를 못 걷었다");
            if (Inv.TotalCount(ItemType.Minecart) == 0) Inv.Add(ItemType.Minecart, 1);
            Yard.CanInstallCart(railCell, out var why);
            Assert.IsTrue(Yard.InstallCart(railCell), $"무대: {railCell} 에 수레를 못 놓았다: {why}");
        }

        string Reason(Vector3Int c, RailKind k, Facing f) { Rails.CanPlace(c, k, f, out var r); return r ?? "ok"; }

        List<Vector3Int> Line(Vector3Int from, Facing dir, int n)
        {
            var cells = new List<Vector3Int>();
            for (int i = 0; i < n; i++)
            {
                var c = from + dir.Delta() * i;
                Carve2(c);
                Assert.IsTrue(Rails.Place(c, RailKind.Flat, dir), $"{c}: {Reason(c, RailKind.Flat, dir)}");
                cells.Add(c);
            }
            World.FlushDirtyChunks();
            return cells;
        }

        Lever PutLever(Vector3Int railCell, Facing side)
        {
            var cell = railCell + side.Delta();
            Carve2(cell);
            Inv.Add(ItemType.Lever, 1);
            var l = Yard.InstallLever(cell, side.Opposite());
            Yard.CanInstallLever(cell, side.Opposite(), out var why);
            Assert.IsNotNull(l, $"{cell} 에 레버를 못 놓았다: {why}");
            return l;
        }

        Dock PutDock(Vector3Int railEnd, Facing side, DockMode mode)
        {
            var cell = railEnd + side.Delta();
            Carve2(cell);
            Inv.Add(ItemDatabase.ItemOf(mode), 1);
            var d = Yard.InstallDock(cell, side.Opposite(), mode);
            Yard.CanInstallDock(cell, side.Opposite(), out var why);
            Assert.IsNotNull(d, $"{cell} 에 {mode} 를 못 놓았다: {why}");
            return d;
        }

        StorageBox PutBox(Vector3Int cell)
        {
            Carve2(cell);
            Inv.Add(ItemType.StorageBox, 1);
            var box = Yard.InstallBox(cell);
            Yard.CanInstallBox(cell, out var why);
            Assert.IsNotNull(box, $"{cell} 에 상자를 못 놓았다: {why}");
            return box;
        }

        int RunUntilStopped(int maxFrames)
        {
            int n = 0;
            while (Cart.IsTraveling && n < maxFrames) { Yard.Step(Dt); n++; }
            return n;
        }

        void Run(float seconds) { int steps = Mathf.RoundToInt(seconds / Dt); for (int i = 0; i < steps; i++) Yard.Step(Dt); }

        // ── 1. 주행 중 E ────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 수레가_멀리서_달리는_동안_E는_옆_상자를_연다_수레가_가까울_때만_거부한다()
        {
            var line = Line(Cell(20, TestDepth, 20), Facing.East, 30);
            var lever = PutLever(line[0], Facing.North);
            PlaceCartOn(line[0]);
            // 플레이어는 서쪽 끝 옆(수레 3m 안), 상자는 플레이어 옆
            var stand = line[0] + Facing.South.Delta() * 2; Carve2(stand);
            var boxCell = stand + Facing.West.Delta();
            var box = PutBox(boxCell);
            AimRig.Stand(bootstrap, stand, Facing.West);   // 상자 쪽을 본다 (조준 칸엔 레버 없음)
            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            Yard.Step(Dt);
            Interactor.HandleInteract(); yield return null;
            bool refusedNear = !bootstrap.MachineView.IsOpen;
            string noticeNear = bootstrap.Hud.BlockerText;
            Interactor.SetMachineOpen(false, null); yield return null;

            for (int i = 0; i < 90; i++) Yard.Step(Dt);   // 9m 밖으로
            float dist = Vector3.Distance(Cart.transform.position, bootstrap.PlayerController.transform.position);
            Interactor.HandleInteract(); yield return null;
            bool openedFar = bootstrap.MachineView.IsOpen;
            Interactor.SetMachineOpen(false, null); yield return null;
            RunUntilStopped(2000);

            Debug.Log($"[검증] 주행 중 E\n" +
                      $"        수레가 옆(3m 안)에서 막 출발: 상자 열림={!refusedNear} 안내 \"{noticeNear}\"\n" +
                      $"        수레가 {dist:0.0}m 밖에서 달리는 중: 상자 열림={openedFar} (수정 전: \"수레가 달리는 중이다\" 만 뜨고 안 열렸다)");
            Assert.IsTrue(refusedNear); StringAssert.Contains("달리는 중", noticeNear);
            Assert.IsTrue(openedFar, "멀리서 달리는 수레가 상자 E 를 막았다");
        }

        // ── 2. 외톨이 레일 + 하역장 ─────────────────────────────────────────

        [UnityTest]
        public IEnumerator 하역장이_붙은_외톨이_레일에는_하나를_이을_수_있고_중간을_걷어낸_뒤_되놓을_수_있다()
        {
            var a = Cell(20, TestDepth, 30); Carve2(a);
            Assert.IsTrue(Rails.Place(a, RailKind.Flat, Facing.East));
            var dock = PutDock(a, Facing.North, DockMode.Unload);
            var b = a + Facing.East.Delta(); Carve2(b);
            Inv.Add(ItemType.Rail, 5);
            bool extendLone = Yard.CanPlaceRail(b, RailKind.Flat, Facing.East, out string whyLone);
            if (extendLone) Assert.IsTrue(Yard.PlaceRail(b, RailKind.Flat, Facing.East));
            else Assert.IsTrue(Rails.Place(b, RailKind.Flat, Facing.East));   // 거부여도 무대는 이어서 만든다 (아래에서 단언)
            var c = b + Facing.East.Delta(); Carve2(c);
            Assert.IsTrue(Yard.PlaceRail(c, RailKind.Flat, Facing.East));
            // 이제 a(하역장) 는 이웃 1 = 진짜 끝 → a 의 반대편에 잇는 것은 거부
            var beyond = a + Facing.West.Delta(); Carve2(beyond);
            bool extendEnd = Yard.CanPlaceRail(beyond, RailKind.Flat, Facing.East, out string whyEnd);
            // 중간 b 를 걷어내고 되놓는다
            Assert.IsTrue(Yard.RemoveRail(b, out _));
            bool reput = Yard.CanPlaceRail(b, RailKind.Flat, Facing.East, out string whyReput);
            Assert.IsTrue(Yard.PlaceRail(b, RailKind.Flat, Facing.East));
            var chain = new List<Vector3Int>(); Rails.TryGetChain(a, chain);

            Debug.Log($"[검증] 외톨이 레일 + 하역장\n" +
                      $"        외톨이 a 에 b 잇기: {extendLone} \"{whyLone}\" / 끝이 된 a 너머 잇기: {extendEnd} \"{whyEnd}\"\n" +
                      $"        중간 b 걷어낸 뒤 되놓기: {reput} \"{whyReput}\" → 사슬 {chain.Count}칸 (수정 전: 둘 다 \"하역장이 붙은 끝이다\")");
            Assert.IsTrue(extendLone); Assert.IsFalse(extendEnd); StringAssert.Contains("붙은 끝", whyEnd);
            Assert.IsTrue(reput); Assert.AreEqual(3, chain.Count);
            yield return null;
        }

        // ── 3. 레버 몸통 조준 E / X ───────────────────────────────────────────

        [UnityTest]
        public IEnumerator 레버_손잡이를_보고_E를_누르면_열리고_X를_누르면_철거된다()
        {
            var line = Line(Cell(20, TestDepth, 40), Facing.East, 4);
            var lever = PutLever(line[1], Facing.North);
            PlaceCartOn(line[3]);   // 수레는 레버에서 2m 안
            // 레버 남쪽 두 칸에 서서 손잡이(높이 0.74)를 본다 — 레이는 손잡이를 지나 뒤 바닥(북쪽 두 칸째)에 맞는다
            var stand = lever.Cell + Facing.South.Delta() * 2; Carve2(stand); Carve2(lever.Cell + Facing.South.Delta());
            Carve2(lever.Cell + Facing.North.Delta()); Carve2(lever.Cell + Facing.North.Delta() * 2); World.FlushDirtyChunks();
            AimRig.Stand(bootstrap, stand, Facing.North);
            AimRig.LookAt(bootstrap, RailNetwork.FloorCenter(lever.Cell) + Vector3.up * 0.74f);
            Interactor.TryGetAimCell(out var aimCell);
            bool station = Interactor.TryGetAimStation(out var aimLever, out _);
            Interactor.HandleInteract(); yield return null;
            bool leverOpen = bootstrap.LeverView.IsOpen;
            bool cartOpen = bootstrap.CartView.IsOpen;
            Interactor.SetLeverOpen(null); yield return null;
            int before = Inv.TotalCount(ItemType.Lever);
            RemoveAimed();
            yield return AdvancePastDemolitionDelay();   // 좌클릭은 예약 — 1초 흔든 뒤에야 실제로 걷힌다
            int after = Inv.TotalCount(ItemType.Lever);

            Debug.Log($"[검증] 레버 몸통 조준\n" +
                      $"        손잡이를 본 조준 칸 {aimCell} (레버 칸 {lever.Cell}) → 조준선 위 레버={station} ({aimLever == lever})\n" +
                      $"        E: 레버 UI={leverOpen} 수레 UI={cartOpen} / X: 레버 {before} → {after}개, 남은 레버 {Yard.LeverCount}");
            Assert.AreNotEqual(lever.Cell, aimCell, "무대: 손잡이를 봤는데 조준 칸이 레버 칸이다 — 콜라이더 없는 몸통을 재현하지 못했다");
            Assert.IsTrue(station && aimLever == lever);
            Assert.IsTrue(leverOpen); Assert.IsFalse(cartOpen);
            Assert.AreEqual(before + 1, after); Assert.AreEqual(0, Yard.LeverCount);
        }

        // ── 4. 레버 재연결 / UI 거부 사유 / 탑승 중 고스트 ─────────────────

        [UnityTest]
        public IEnumerator 붙은_레일이_사라진_레버는_다른_옆_칸의_새_레일에_다시_붙는다()
        {
            var a = Cell(20, TestDepth, 50); Carve2(a);
            Assert.IsTrue(Rails.Place(a, RailKind.Flat, Facing.East));
            var lever = PutLever(a, Facing.East);          // 레버는 a 의 동쪽, Facing=West
            var north = lever.Cell + Facing.North.Delta(); Carve2(north);
            Assert.IsTrue(Yard.RemoveRail(a, out _));
            string lost = Yard.LeverStatus(lever);
            Assert.IsTrue(Rails.Place(north, RailKind.Flat, Facing.East));
            string rewired = Yard.LeverStatus(lever);
            Debug.Log($"[검증] 레버 재연결\n        레일 철거 뒤: \"{lost}\" → 북쪽에 새 레일: \"{rewired}\" (Facing {lever.Facing}, 붙은 레일 {lever.RailCell})");
            StringAssert.Contains("레일이 없다", lost);
            StringAssert.Contains("레일 1칸", rewired);
            Assert.AreEqual(north, lever.RailCell);
            yield return null;
        }

        /// <summary>
        /// 2026-09-22: 타는 동안 고스트는 그대로 사라지지만, HUD 안내는 이제 완전히 비지 않는다 —
        /// "[W/S] 운전" 으로 바뀐다(탑승 중 수동 운전 조작 안내). "안내가 사라진다" 는 예전 기대와 달라져 이름도 바꿨다.
        /// </summary>
        [UnityTest]
        public IEnumerator 레버_UI의_출발이_거부되면_사유가_창_안에_남고_타는_동안_고스트는_사라지고_안내는_WS_운전으로_바뀐다()
        {
            var line = Line(Cell(20, TestDepth, 55), Facing.East, 6);
            var lever = PutLever(line[0], Facing.North);
            Assert.IsFalse(Yard.CartPlaced);   // 수레 미설치 (인벤에 든 채)
            Interactor.SetLeverOpen(lever); yield return null;
            Interactor.DepartFromLever(false); yield return null;
            string status = bootstrap.LeverView.StatusText;
            bool stillOpen = bootstrap.LeverView.IsOpen;
            Interactor.SetLeverOpen(null); yield return null;
            bootstrap.PlayerController.enabled = false;   // 게이트가 모달을 닫으며 켠다 — 켜진 채 위치를 대입하면 CC 가 되돌린다

            // 탑승: 레일 칸을 든 채 타면 고스트·안내가 사라진다
            PlaceCartOn(line[0]);
            var stand = line[0] + Facing.South.Delta(); Carve2(stand);
            AimRig.Stand(bootstrap, stand, Facing.East);
            AimRig.LookAtFloor(bootstrap, line[2]);
            Inv.SetSlot(0, ItemType.Rail, 5); bootstrap.Hotbar.Select(0);
            bootstrap.Interactor.enabled = true;
            yield return null;
            bool ghostBefore = Yard.Ghost.Visible;
            string hintBefore = Interactor.PlacementHint();
            Assert.IsTrue(Interactor.PullLever(lever, true, out string why), why);
            yield return null; yield return null;
            bool ghostRiding = Yard.Ghost.Visible;
            bool hudRiding = bootstrap.Hud.BlockerVisible;
            string hudTextRiding = bootstrap.Hud.BlockerText;
            bootstrap.Interactor.enabled = false;
            RunUntilStopped(2000);

            Debug.Log($"[검증] 레버 UI 거부 사유 / 탑승 중 고스트·안내\n" +
                      $"        레일 밖에서 [출발]: 창 유지={stillOpen} 상태 \"{status.Replace("\n", " | ")}\"\n" +
                      $"        타기 전 고스트={ghostBefore} 안내 \"{hintBefore}\" → 타는 중 고스트={ghostRiding} HUD 안내 보임={hudRiding} \"{hudTextRiding}\"");
            Assert.IsTrue(stillOpen); StringAssert.Contains("레일 위에 없다", status);
            Assert.IsTrue(ghostBefore);
            Assert.IsFalse(ghostRiding, "타는 중인데 설치 고스트가 그대로 남아 있다");
            Assert.IsTrue(hudRiding, "타는 중 조작 안내([W/S] 운전)가 안 뜬다");
            Assert.AreEqual("[W/S] 운전", hudTextRiding);
        }

        // ── 5. 적재장 광종 건너뛰기 / 상자가 레일 칸 거부 / y=-5 줄 ───────────

        [UnityTest]
        public IEnumerator 적재장은_자리_없는_광종을_건너뛰고_다른_광종을_싣는다()
        {
            var line = Line(Cell(20, TestDepth, 60), Facing.East, 3);
            var loader = PutDock(line[2], Facing.North, DockMode.Load);
            var box = PutBox(loader.Cell + Facing.North.Delta());
            box.Inventory.Add(ItemType.CopperOre, 50); box.Inventory.Add(ItemType.IronOre, 50);
            // 수레: 구리 19칸 가득 + 철 1칸 40 → 구리는 자리 없음, 철은 60 자리
            Cart.Inventory.Clear();
            Cart.Inventory.Add(ItemType.CopperOre, 1900);
            Cart.Inventory.Add(ItemType.IronOre, 40);
            PlaceCartOn(line[2]);
            Run(4f);
            int iron = Cart.Inventory.TotalCount(ItemType.IronOre), copper = Cart.Inventory.TotalCount(ItemType.CopperOre);
            Debug.Log($"[검증] 적재장 광종 건너뛰기 — 수레 구리 1900(가득)+철 40, 상자 구리 50·철 50, 4초\n" +
                      $"        수레 구리 {copper} 철 {iron} (기대 1900 / 90), 상자 남은 구리 {box.Inventory.TotalCount(ItemType.CopperOre)} 철 {box.Inventory.TotalCount(ItemType.IronOre)} (수정 전: 구리에서 멈춰 철도 0개)");
            Assert.AreEqual(1900, copper); Assert.AreEqual(90, iron);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 레일_레버_하역장_칸에는_상자를_놓을_수_없고_경사로_밑_y5_줄의_레일은_서로_이어진다()
        {
            var line = Line(Cell(20, TestDepth, 62), Facing.East, 3);
            var lever = PutLever(line[0], Facing.North);
            bool onRail = Yard.CanInstallBox(line[1], out string whyRail);
            bool onLever = Yard.CanInstallBox(lever.Cell, out string whyLever);
            // 경사로 밑: x 7,8 의 y -5 (표면 셀은 y -4)
            int z = (int)SurfaceWorld.LaneZ;
            var u1 = new Vector3Int(8, -5, z); var u2 = new Vector3Int(7, -5, z);
            Carve2(u1); Carve2(u2); World.FlushDirtyChunks();
            Assert.IsTrue(Rails.Place(u1, RailKind.Flat, Facing.East), Reason(u1, RailKind.Flat, Facing.East));
            Assert.IsTrue(Rails.Place(u2, RailKind.Flat, Facing.East), Reason(u2, RailKind.Flat, Facing.East));
            var chain = new List<Vector3Int>(); Rails.TryGetChain(u1, chain);
            PlaceCartOn(u1);
            bool onCell = Yard.CartRailCell(out var cartCell);
            bool zoneSurface = RailNetwork.IsSurfaceRampZone(new Vector3Int(8, -4, z)), zoneBelow = RailNetwork.IsSurfaceRampZone(u1);

            Debug.Log($"[검증] 상자 자리 / 경사로 밑 레일\n" +
                      $"        레일 칸에 상자: {onRail} \"{whyRail}\" / 레버 칸에 상자: {onLever} \"{whyLever}\"\n" +
                      $"        (8,-5)+(7,-5): 사슬 {chain.Count}칸, 수레 칸 {cartCell} (레일 위={onCell}); 표면 구간 판정: (8,-4)={zoneSurface} (8,-5)={zoneBelow}");
            Assert.IsFalse(onRail); StringAssert.Contains("레일이 있는", whyRail);
            Assert.IsFalse(onLever); StringAssert.Contains("레버가 있는", whyLever);
            Assert.AreEqual(2, chain.Count); Assert.IsTrue(onCell && cartCell == u1);
            Assert.IsTrue(zoneSurface); Assert.IsFalse(zoneBelow);
            yield return null;
        }

        // ── 6. 끝 3m 안 막힘 / 사슬 끝 경사 ────────────────────────────────

        [UnityTest]
        public IEnumerator 끝에서_3m_안에서_막혀도_스톨로_끝나고_정상_도착으로_속이지_않는다()
        {
            var line = Line(Cell(30, TestDepth, 20), Facing.East, 8);
            var lever = PutLever(line[0], Facing.North);
            PlaceCartOn(line[0]);
            var wall = line[6];
            World.SetBlock(wall.x, wall.y, wall.z, BlockType.WeakStone); World.SetBlock(wall.x, wall.y + 1, wall.z, BlockType.WeakStone);
            World.FlushDirtyChunks(); Physics.SyncTransforms();
            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("레일이 막혀"));
            int frames = RunUntilStopped(2000);
            Debug.Log($"[검증] 끝 3m 안 막힘 (8칸, 7번째를 메움 → 벽 앞 5.2m 지점, 끝까지 1.8m)\n" +
                      $"        {frames}프레임 뒤 멈춤 @ x {Cart.transform.position.x:0.00}, 막힘={Cart.Stalled}, 달리는 중={Cart.IsTraveling} (수정 전: 70프레임에 '정상 도착')");
            Assert.IsTrue(Cart.Stalled); Assert.IsFalse(Cart.IsTraveling);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 사슬이_경사_레일로_끝나면_그_칸의_낮은_어깨에_선다()
        {
            var a = Cell(30, TestDepth, 30); Carve2(a);
            Assert.IsTrue(Rails.Place(a, RailKind.Flat, Facing.North));
            var ramp = a + Facing.North.Delta(); Carve2(ramp);
            var step = ramp + Facing.North.Delta(); World.SetBlock(step.x, step.y, step.z, BlockType.WeakStone); Carve2(step + Vector3Int.up);
            Assert.IsTrue(Rails.Place(ramp, RailKind.Ramp, Facing.North), Reason(ramp, RailKind.Ramp, Facing.North));
            World.FlushDirtyChunks();
            var lever = PutLever(a, Facing.East);
            PlaceCartOn(a);
            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            RunUntilStopped(600);
            var end = Cart.transform.position;
            // 도착 뒤 몇 프레임 더 굴려도(중력이 없다 — 수레는 레일이 높이를 정한다) 그 자리다
            for (int i = 0; i < 30; i++) Yard.Step(Dt);
            var settled = Cart.transform.position;
            bool onCell = Yard.CartRailCell(out var endCell);
            Debug.Log($"[검증] 사슬 끝 경사 — 도착 {end} (경사 칸 바닥 y {ramp.y}, 낮은 어깨 y {ramp.y + RailSettings.DeckHeight:0.00}) → 30프레임 뒤 {settled}, 칸 {endCell} (레일 위={onCell})");
            Assert.AreEqual(ramp.y + RailSettings.DeckHeight, end.y, 0.05f, "경사 칸의 낮은 어깨에 서지 않았다");
            Assert.Less(Mathf.Abs(end.y - settled.y), 0.01f, "도착 뒤 움직였다");
            Assert.IsTrue(onCell && endCell == ramp);
            yield return null;
        }

        // ── 7. X 철거 경로 ───────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator X는_조준한_레일을_회수하고_수레_칸이면_수레를_걷으며_Shift_쓸기로_여러_칸을_묶어_철거하고_하역장은_제_아이템으로_돌아온다()
        {
            var line = Line(Cell(20, TestDepth, 58), Facing.East, 6);
            var loader = PutDock(line[5], Facing.North, DockMode.Load);
            PlaceCartOn(line[0]);
            // 시선이 어느 칸이든 닿게 줄 주변을 방으로 판다 (x 19~26, z 55~59, 2단)
            for (int x = 19; x <= 26; x++) for (int z = 55; z <= 59; z++) Carve2(new Vector3Int(x, line[0].y, z));
            World.FlushDirtyChunks();
            var stand = line[2] + Facing.South.Delta() * 2;
            AimRig.Stand(bootstrap, stand, Facing.North);
            Inv.Clear();
            var sb = new StringBuilder("[검증] X 철거 경로" + System.Environment.NewLine);

            // (a) 레일 하나 조준 X → 회수
            AimRig.LookAtFloor(bootstrap, line[2]);
            RemoveAimed();
            yield return AdvancePastDemolitionDelay();   // 좌클릭은 예약 — 1초 흔든 뒤에야 실제로 걷힌다
            sb.AppendLine($"        line[2] 조준 X → 레일 {Rails.Has(line[2])} 인벤 레일 {Inv.TotalCount(ItemType.Rail)}");
            bool a1 = !Rails.Has(line[2]) && Inv.TotalCount(ItemType.Rail) == 1;

            // (b) 수레가 선 칸 조준 X → 레일이 아니라 **수레**가 걷힌다(인벤으로, 내용물 포함). 레일은 남고 3m 안의 다른 것으로 넘어가지 않는다
            Cart.Inventory.Add(ItemType.GoldOre, 3);
            AimRig.LookAtFloor(bootstrap, line[0]);
            RemoveAimed();
            yield return AdvancePastDemolitionDelay();
            sb.AppendLine($"        수레 칸 line[0] 조준 X → 수레 설치={Yard.CartPlaced}, 인벤 수레 {Inv.TotalCount(ItemType.Minecart)} 금 {Inv.TotalCount(ItemType.GoldOre)}, 레일 {Rails.Has(line[0])} 적재장 {Yard.DockCount}개");
            bool b1 = !Yard.CartPlaced && Inv.TotalCount(ItemType.Minecart) == 1 && Inv.TotalCount(ItemType.GoldOre) == 3 && Rails.Has(line[0]) && Yard.DockCount == 1;
            Inv.Remove(ItemType.GoldOre, 3);
            PlaceCartOn(line[0]);   // 다시 놓는다 — 아래 홀드가 수레 칸을 건드리지 않는지 본다

            // (c) Shift 쓸기: line[1]·line[3]·line[4] 를 차례로 보며 선택에 쌓고 좌클릭 한 번에 묶어 철거 (line[2] 는 이미 없다).
            // 예전 X 홀드의 칸-사이 보간은 새 방식에 없다(9절) — 그래서 사이 칸도 직접 본다.
            if (!Interactor.DemolitionMode) Interactor.ToggleDemolitionMode();
            AimRig.LookAtFloor(bootstrap, line[1]);
            Interactor.HandleDemolitionSweep();
            AimRig.LookAtFloor(bootstrap, line[3]);
            Interactor.HandleDemolitionSweep();
            AimRig.LookAtFloor(bootstrap, line[4]);
            Interactor.HandleDemolitionSweep();
            int selected = Interactor.DemolitionSelection.Count;
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();
            sb.AppendLine($"        Shift 쓸기 line[1]/line[3]/line[4] → 선택 {selected}개 → 좌클릭: 남은 레일 {Rails.Count}개 (수레 밑 line[0] 과 line[5] 만 남아야), 인벤 레일 {Inv.TotalCount(ItemType.Rail)}");
            bool c1 = selected == 3 && Rails.Count == 2 && Rails.Has(line[0]) && Rails.Has(line[5]) && Inv.TotalCount(ItemType.Rail) == 4;

            // (d) 적재장 조준 X → 적재장 아이템으로 돌아온다 (하역장 아이템이 아니라)
            AimRig.LookAtFloor(bootstrap, loader.Cell);
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();
            sb.AppendLine($"        적재장 조준 X → 적재장 {Yard.DockCount}개, 인벤 적재장 {Inv.TotalCount(ItemType.Loader)} 하역장 {Inv.TotalCount(ItemType.Dock)}");
            bool d1 = Yard.DockCount == 0 && Inv.TotalCount(ItemType.Loader) == 1 && Inv.TotalCount(ItemType.Dock) == 0;

            // (e) 인벤 가득이면 레버 철거 거부
            var lever = PutLever(line[5], Facing.South);
            for (int i = 0; i < Inv.SlotCount; i++) Inv.SetSlot(i, ItemType.IronOre, 100);
            AimRig.LookAtFloor(bootstrap, lever.Cell);
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();
            sb.AppendLine($"        인벤 가득 + 레버 조준 X → 레버 {Yard.LeverCount}개, 안내 \"{bootstrap.Hud.BlockerText}\"");
            bool e1 = Yard.LeverCount == 1 && bootstrap.Hud.BlockerText.Contains("인벤");
            Debug.Log(sb.ToString());

            Assert.IsTrue(a1, "레일 조준 X 회수"); Assert.IsTrue(b1, "수레 밑 거부"); Assert.IsTrue(c1, "X 홀드");
            Assert.IsTrue(d1, "적재장 아이템"); Assert.IsTrue(e1, "인벤 가득 거부");
            yield return null;
        }

        // ── 8. 내리기 하역장 쪽 벨트 / 주행 중 스윕 보류 ──────────────────────

        [UnityTest]
        public IEnumerator 내리기_하역장을_향하는_벨트는_끝에서_서고_주행_중엔_지지_스윕이_레일을_건드리지_않는다()
        {
            var line = Line(Cell(40, TestDepth, 20), Facing.North, 12);
            var dock = PutDock(line[0], Facing.East, DockMode.Unload);
            var belts = new List<Vector3Int>();
            for (int i = 3; i >= 1; i--) { var c = dock.Cell + Facing.East.Delta() * i; Carve2(c); Assert.GreaterOrEqual(Net.Place(c, ConveyorKind.Straight, Facing.West, true), 0); belts.Add(c); }
            PlaceCartOn(line[0]);
            int cartBefore = Cart.Inventory.TotalCount();
            Net.TryInject(belts[0] + Facing.East.Delta(), ItemType.GoldOre);
            Run(3f);
            int onBelt = Net.ItemCount; var endItem = Net.ItemAt(belts[2]); int cartAfter = Cart.Inventory.TotalCount();

            // 주행 중 사슬 중간 아래를 판다 → 스윕이 보류, 도착 뒤 회수
            var lever = PutLever(line[0], Facing.West);
            Inv.SetSlot(0, ItemType.None, 0);
            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            Run(0.1f);
            Carve(line[6] + Vector3Int.down); World.FlushDirtyChunks();
            Run(0.6f);   // 스윕 두 번 이상
            int duringTravel = Rails.Count; bool traveling = Cart.IsTraveling;
            RunUntilStopped(2000);
            Run(0.6f);
            int afterArrival = Rails.Count;

            Debug.Log($"[검증] 내리기 하역장 쪽 벨트 / 주행 중 스윕\n" +
                      $"        하역장을 향하는 벨트에 금광석 1: 3초 뒤 벨트 위 {onBelt}개, 끝 칸 {endItem}, 수레 {cartBefore} → {cartAfter}개 (수레로 안 들어가야)\n" +
                      $"        주행 중 line[6] 아래를 팜: 0.6초 뒤 레일 {duringTravel}개 (달리는 중={traveling}) → 도착 뒤 스윕: {afterArrival}개, 인벤 레일 {Inv.TotalCount(ItemType.Rail)}");
            Assert.AreEqual(1, onBelt); Assert.AreEqual(ItemType.GoldOre, endItem); Assert.AreEqual(cartBefore, cartAfter);
            Assert.AreEqual(12, duringTravel); Assert.IsTrue(traveling);
            Assert.AreEqual(11, afterArrival); Assert.AreEqual(1, Inv.TotalCount(ItemType.Rail));
            yield return null;
        }
    }
}
