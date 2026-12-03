using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using NUnit.Framework;
using ProjectMine.Economy;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 상호작용 키 안내([E] 힌트)와 철거 모드(X 토글 + 좌클릭/Shift 쓸기/우클릭) — 둘 다 "조작을 알 수 없다 /
    /// 실수로 걷는다" 사고를 막으려고 만들었다. 안내는 실제 E 동작과, 하이라이트는 실제 좌클릭 대상과
    /// 정확히 같아야 한다(거짓말하면 안 된다는 것이 요구 사항의 핵심이다).
    /// </summary>
    public class DemolitionModeTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        RailNetwork Rails => bootstrap.Yard.Rails;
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

        // --- 무대 (RailReviewTests / DockTests 와 같은 도우미) ---

        Vector3Int Cell(int x, int depth, int z) => new Vector3Int(x, WorldSettings.YOfDepth(depth), z);
        void Carve(Vector3Int c) => CellStage.ClearCell(World, c);
        void Carve2(Vector3Int c) { Carve(c); Carve(c + Vector3Int.up); }

        void Teleport(Transform t, Vector3 position)
        {
            var cc = t.GetComponent<CharacterController>();
            bool was = cc != null && cc.enabled;
            if (was) cc.enabled = false;
            t.position = position;
            if (was) cc.enabled = true;
            Physics.SyncTransforms();
        }

        /// <summary>철거 좌클릭 뒤 demolitionDelaySeconds 만큼 프레임을 흘려보내고 TickPendingRemovals 를 불러 실제로 걷는다.</summary>
        IEnumerator AdvancePastDemolitionDelay()
        {
            int frames = Mathf.CeilToInt(Interactor.demolitionDelaySeconds / Dt) + 1;
            for (int i = 0; i < frames; i++) yield return null;
            Interactor.TickPendingRemovals();
        }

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

        /// <summary>인벤에 수레를 넣고 레일 칸에 설치한다 (게임과 같은 경로).</summary>
        void PlaceCartOn(Vector3Int railCell)
        {
            if (Yard.CartPlaced) Assert.IsTrue(Yard.RemoveCart(), "무대: 먼저 놓인 수레를 못 걷었다");
            if (Inv.TotalCount(ItemType.Minecart) == 0) Inv.Add(ItemType.Minecart, 1);
            Yard.CanInstallCart(railCell, out var why);
            Assert.IsTrue(Yard.InstallCart(railCell), $"무대: {railCell} 에 수레를 못 놓았다: {why}");
        }

        /// <summary>광맥 하나를 고르고 추출기 칸을 파낸다 — 플레이어가 파낸 뒤 놓는 것과 같은 무대 (VeinStage, 깊은 쪽부터).</summary>
        bool FindVein(out Vector3Int origin, out BlockType type) => VeinStage.Find(World, out origin, out type);

        // ── 1. 상호작용 안내 ────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 상호작용_안내가_실제_E_동작과_같은_대상을_가리킨다()
        {
            var sb = new StringBuilder("[검증] 상호작용 안내 vs 실제 E" + System.Environment.NewLine);

            // 상점 문 앞
            Teleport(bootstrap.PlayerController.transform, bootstrap.Surface.ShopDoor);
            string shopHint = Interactor.InteractHint();
            Interactor.HandleInteract(); yield return null;
            bool shopOpened = bootstrap.ShopView.IsOpen;
            Interactor.SetShopOpen(false); yield return null;
            sb.AppendLine($"        상점 문 앞: 안내 \"{shopHint}\" → E: 상점 열림={shopOpened}");

            // 레일 + 설치된 수레 옆 (12칸 — 수레/레버는 서쪽 끝, 하역장은 동쪽 끝에 둬서 3m 안에서 서로 안 겹치게 한다)
            var line = Line(Cell(20, TestDepth, 20), Facing.East, 12);
            PlaceCartOn(line[1]);
            var cartStand = line[1] + Facing.South.Delta() * 2; Carve2(cartStand); Carve2(line[1] + Facing.South.Delta());
            Teleport(bootstrap.PlayerController.transform, RailNetwork.FloorCenter(cartStand));
            string cartHint = Interactor.InteractHint();
            Interactor.HandleInteract(); yield return null;
            bool cartOpened = bootstrap.CartView.IsOpen;
            Interactor.SetCartOpen(false); yield return null;
            bootstrap.PlayerController.enabled = false;   // 게이트가 모달을 닫으며 켠다 — 켜진 채 위치를 대입하면 CC 가 되돌린다
            sb.AppendLine($"        수레 3m 안: 안내 \"{cartHint}\" → E: 수레 인벤 열림={cartOpened}");

            // 레버 — 몸통(콜라이더 없음)을 봐도 조준선이 지나면 잡힌다
            var lever = PutLever(line[0], Facing.North);
            var leverStand = lever.Cell + Facing.South.Delta() * 2; Carve2(leverStand); Carve2(lever.Cell + Facing.South.Delta());
            Carve2(lever.Cell + Facing.North.Delta());
            AimRig.Stand(bootstrap, leverStand, Facing.North);
            AimRig.LookAt(bootstrap, RailNetwork.FloorCenter(lever.Cell) + Vector3.up * 0.74f);
            string leverHint = Interactor.InteractHint();
            Interactor.HandleInteract(); yield return null;
            bool leverOpened = bootstrap.LeverView.IsOpen;
            Interactor.SetLeverOpen(null); yield return null;
            bootstrap.PlayerController.enabled = false;   // 게이트가 모달을 닫으며 켠다 — 켜진 채 위치를 대입하면 CC 가 되돌린다
            sb.AppendLine($"        레버 몸통 조준: 안내 \"{leverHint}\" → E: 레버 UI 열림={leverOpened}");

            // 하역장(내리기) — 3m 안 최근접(조준선은 하늘을 봐 아무것도 안 지나게 한다 — TryGetAimStation 이 아니라
            // NearestPlaceable 폴백을 보는 것이 이 단계의 목적이다)
            var dock = PutDock(line[11], Facing.North, DockMode.Unload);
            Teleport(bootstrap.PlayerController.transform, RailNetwork.FloorCenter(dock.Cell) + new Vector3(0.3f, 0f, 0.3f));
            bootstrap.PlayerController.RestoreLook(0f, 89f); bootstrap.Miner.Tick(false, 0f);
            string dockHint = Interactor.InteractHint();
            Interactor.HandleInteract(); yield return null;
            bool dockOpened = bootstrap.DockView.IsOpen;
            Interactor.SetDockOpen(null); yield return null;
            bootstrap.PlayerController.enabled = false;
            sb.AppendLine($"        하역장 3m 안: 안내 \"{dockHint}\" → E: 하역장 UI 열림={dockOpened}");

            // 상자만 — 레버·하역장·수레·상점 어느 것도 안 닿는 자리
            var boxCell = Cell(40, TestDepth, 40); var boxStand = boxCell + Facing.South.Delta(); Carve2(boxStand);
            var box = PutBox(boxCell);
            Teleport(bootstrap.PlayerController.transform, RailNetwork.FloorCenter(boxStand));
            bootstrap.PlayerController.RestoreLook(0f, 89f); bootstrap.Miner.Tick(false, 0f);
            string boxHint = Interactor.InteractHint();
            Interactor.HandleInteract(); yield return null;
            bool boxOpened = bootstrap.MachineView.IsOpen;
            Interactor.SetMachineOpen(false, null); yield return null;
            bootstrap.PlayerController.enabled = false;
            sb.AppendLine($"        상자만 3m 안: 안내 \"{boxHint}\" → E: 설치물 UI 열림={boxOpened}");

            // 추출기만
            Assert.IsTrue(FindVein(out var origin, out var type), "무대: 광맥을 못 찾았다");
            Inv.Add(ItemType.ExtractorPortable, 1);
            var extractor = Yard.InstallExtractor(origin, type, ExtractorTier.Portable);
            Assert.IsNotNull(extractor, "무대: 추출기를 못 놓았다");
            Teleport(bootstrap.PlayerController.transform, extractor.transform.position + Vector3.up * 0.02f);
            bootstrap.PlayerController.RestoreLook(0f, 89f); bootstrap.Miner.Tick(false, 0f);
            string extractorHint = Interactor.InteractHint();
            Interactor.HandleInteract(); yield return null;
            bool extractorOpened = bootstrap.MachineView.IsOpen;
            sb.AppendLine($"        추출기 위: 안내 \"{extractorHint}\" → E: 설치물 UI 열림={extractorOpened}");

            Debug.Log(sb.ToString());

            StringAssert.Contains("[E]", shopHint); StringAssert.Contains("상점", shopHint); Assert.IsTrue(shopOpened);
            StringAssert.Contains("[E]", cartHint); StringAssert.Contains("수레", cartHint); Assert.IsTrue(cartOpened);
            StringAssert.Contains("[E]", leverHint); StringAssert.Contains("레버", leverHint); Assert.IsTrue(leverOpened);
            StringAssert.Contains("[E]", dockHint); StringAssert.Contains("하역장", dockHint); Assert.IsTrue(dockOpened);
            StringAssert.Contains("[E]", boxHint); StringAssert.Contains("상자", boxHint); Assert.IsTrue(boxOpened);
            StringAssert.Contains("[E]", extractorHint); StringAssert.Contains("추출기", extractorHint); Assert.IsTrue(extractorOpened);
        }

        [UnityTest]
        public IEnumerator 판매기는_E로_누적_판매를_보여주고_철거_모드로_걷힌다()
        {
            // 판매기는 지상(y=0)에만 놓인다 — 광산 안(Cell 도우미)이 아니라 실제 지상 평지 좌표를 쓴다.
            // (30,0,30)은 ConveyorTests 의 설치 판정 검증에서도 쓰는, 상점·웅덩이와 안 겹치는 자리다.
            var vendorCell = new Vector3Int(30, 0, 30);
            var stand = vendorCell + Facing.South.Delta();
            Inv.Add(ItemType.Vendor, 1);
            var vendor = Yard.InstallVendor(vendorCell);
            Assert.IsNotNull(vendor, "무대: 판매기를 못 놓았다");

            Teleport(bootstrap.PlayerController.transform, new Vector3(stand.x + 0.5f, 0.02f, stand.z + 0.5f));
            bootstrap.PlayerController.RestoreLook(0f, 89f); bootstrap.Miner.Tick(false, 0f);
            string hint = Interactor.InteractHint();
            Interactor.HandleInteract(); yield return null;
            bool opened = bootstrap.VendorView.IsOpen;
            string status = bootstrap.VendorView.StatusText;
            Interactor.SetVendorOpen(null); yield return null;
            bootstrap.PlayerController.enabled = false;   // 게이트가 모달을 닫으며 켠다

            Debug.Log($"[검증] 판매기 E 안내 + 철거\n" +
                      $"        3m 안: 안내 \"{hint}\" → E: 열림={opened}, 상태줄 \"{status}\"");

            StringAssert.Contains("[E]", hint); StringAssert.Contains("판매기", hint);
            Assert.IsTrue(opened, "E 로 판매기 UI 가 안 열렸다");
            StringAssert.Contains("0개", status, "갓 설치한 판매기의 누적이 0이 아니다");

            // 철거 — 가장 가까운 설치물 우선순위를 그대로 탄다
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var target), "철거 대상을 못 찾았다");
            Assert.AreEqual(ProjectMine.Player.SurfaceInteractor.RemovalKind.Vendor, target.Kind);
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();

            Debug.Log($"        철거 후 판매기 {Yard.VendorCount}개, 인벤 판매기 {Inv.TotalCount(ItemType.Vendor)}개");
            Assert.AreEqual(0, Yard.VendorCount, "판매기가 철거되지 않았다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Vendor), "철거한 판매기가 인벤으로 안 돌아왔다");
        }

        [UnityTest]
        public IEnumerator 판매기를_수레_3미터_안에_두면_조준으로_수레_대신_판매기가_열린다()
        {
            // SPEC 15장이 권하는 자리 — 하역장 바로 옆. 수레가 파킹하는 레일 칸에서 두 칸(=2m) 거리라
            // 수레의 3m 판정에도 함께 든다. 조준 우선순위가 없으면 E 는 늘 수레를 열어 판매기가
            // 사실상 안 열렸다 — advisor 리뷰가 잡은 버그, TryGetAimVendor 로 고쳤다.
            // 판매기는 지상(y=0)에만 놓이므로 이 무대 전체를 지상 평지에 짓는다(광산 안이 아니다).
            var railCell = new Vector3Int(60, 0, 60);
            Assert.IsTrue(Rails.Place(railCell, RailKind.Flat, Facing.East), "무대: 레일을 못 놓았다");
            PlaceCartOn(railCell);

            var dock = PutDock(railCell, Facing.East, DockMode.Unload);
            var vendorCell = dock.Cell + Facing.East.Delta();
            Inv.Add(ItemType.Vendor, 1);
            var vendor = Yard.InstallVendor(vendorCell);
            Assert.IsNotNull(vendor, "무대: 판매기를 못 놓았다");

            float toCart = Vector3.Distance(new Vector3(vendorCell.x, 0f, vendorCell.z),
                                            new Vector3(railCell.x, 0f, railCell.z));
            Assert.LessOrEqual(toCart, Cart.interactRange,
                              "무대 오류 — 판매기가 수레 3m 안에 있어야 이 버그를 재현한다");

            AimRig.AimAtFloor(bootstrap, vendorCell, Facing.North);   // 남쪽에서 접근 — 수레·하역장과 겹치지 않는 방향
            string hint = Interactor.InteractHint();
            Interactor.HandleInteract(); yield return null;
            bool vendorOpened = bootstrap.VendorView.IsOpen;
            bool cartOpened = bootstrap.CartView.IsOpen;

            Debug.Log($"[검증] 수레 3m 안의 판매기 — 조준하면 수레 대신 판매기가 열려야 한다\n" +
                      $"        판매기↔수레 거리 {toCart:0.0}m (수레 interactRange {Cart.interactRange:0.0}m 안)\n" +
                      $"        안내 \"{hint}\" → E: 판매기 열림={vendorOpened}, 수레 열림={cartOpened}");

            StringAssert.Contains("판매기", hint, "안내가 여전히 수레를 가리킨다");
            Assert.IsTrue(vendorOpened, "조준했는데 판매기가 안 열렸다 — 수레가 가로챘을 수 있다");
            Assert.IsFalse(cartOpened, "판매기를 조준했는데 수레 인벤이 열렸다");
        }

        [UnityTest]
        public IEnumerator 정밀_컨베이어는_조준하면_E로_지정_광종_선택_UI가_열린다()
        {
            var p = Cell(50, TestDepth, 5);
            Carve2(p);
            Assert.GreaterOrEqual(Yard.Conveyors.Place(p, ConveyorKind.PrecisionLeft, Facing.North, true), 0);

            AimRig.AimAtFloor(bootstrap, p, Facing.North);
            string hint = Interactor.InteractHint();
            Interactor.HandleInteract(); yield return null;
            bool opened = bootstrap.PrecisionView.IsOpen;

            Debug.Log($"[검증] 정밀 컨베이어 E 지정 UI\n" +
                      $"        조준: 안내 \"{hint}\" → E: 열림={opened}");
            StringAssert.Contains("[E]", hint); StringAssert.Contains("정밀", hint);
            Assert.IsTrue(opened, "E 로 정밀 컨베이어 UI 가 안 열렸다");

            // 구리 버튼을 실제로 눌러 지정한다
            bootstrap.PrecisionView.OreButton(0).onClick.Invoke();
            int idx = Yard.Conveyors.IndexAt(p);
            var filterAfterPick = Yard.Conveyors.FilterOf(idx);

            bootstrap.PrecisionView.ClearButton.onClick.Invoke();
            var filterAfterClear = Yard.Conveyors.FilterOf(idx);

            Interactor.SetPrecisionOpen(false); yield return null;

            Debug.Log($"        구리 버튼 클릭 후 지정 {filterAfterPick}, 해제 버튼 클릭 후 지정 {filterAfterClear}");
            Assert.AreEqual(ItemType.CopperOre, filterAfterPick, "버튼을 눌렀는데 지정 광종이 안 바뀌었다");
            Assert.AreEqual(ItemType.None, filterAfterClear, "해제 버튼을 눌렀는데 미지정으로 안 돌아왔다");
        }

        [UnityTest]
        public IEnumerator 정밀_컨베이어를_철거하면_인벤으로_돌아온다()
        {
            var p = Cell(55, TestDepth, 5);
            Carve2(p);
            Assert.GreaterOrEqual(Yard.Conveyors.Place(p, ConveyorKind.PrecisionRight, Facing.North, true), 0);
            Yard.Conveyors.SetFilter(p, ItemType.GoldOre);   // 지정된 채로도 철거·재고 환산이 맞는지 같이 본다

            int before = Inv.TotalCount(ItemType.ConveyorPrecisionRight);

            AimRig.AimAtFloor(bootstrap, p, Facing.North);
            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var target), "철거 대상을 못 찾았다");
            Assert.AreEqual(ProjectMine.Player.SurfaceInteractor.RemovalKind.Conveyor, target.Kind);
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();

            int after = Inv.TotalCount(ItemType.ConveyorPrecisionRight);
            Debug.Log($"[검증] 정밀 컨베이어 철거\n" +
                      $"        재고(정밀우) {before} → {after}개(+1이어야 한다), 남은 벨트 {Yard.Conveyors.Count}개");
            Assert.AreEqual(before + 1, after, "철거한 정밀 컨베이어가 인벤으로 안 돌아왔다 — 종류가 어긋났을 수 있다");
            Assert.IsFalse(Yard.Conveyors.Has(p), "철거됐는데 컨베이어망에 남아 있다");
        }

        [UnityTest]
        public IEnumerator 용광로는_E로_상태를_보여주고_철거_모드로_걷힌다()
        {
            var p = Cell(52, TestDepth, 5);
            Carve(p);
            Inv.Add(ItemType.Furnace, 1);
            var furnace = Yard.InstallFurnace(p);
            Assert.IsNotNull(furnace, "무대: 용광로를 못 놓았다");

            AimRig.AimAtFloor(bootstrap, p, Facing.North);
            string hint = Interactor.InteractHint();
            Interactor.HandleInteract(); yield return null;
            bool opened = bootstrap.FurnaceView.IsOpen;
            string status = bootstrap.FurnaceView.StatusText;
            Interactor.SetFurnaceOpen(null); yield return null;

            Debug.Log($"[검증] 용광로 E 안내 + 철거\n" +
                      $"        조준: 안내 \"{hint}\" → E: 열림={opened}, 상태 \"{status}\"");

            StringAssert.Contains("[E]", hint); StringAssert.Contains("용광로", hint);
            Assert.IsTrue(opened, "E 로 용광로 UI 가 안 열렸다");
            StringAssert.Contains("비어 있음", status, "갓 설치한 용광로의 상태가 비어 있음이 아니다");

            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.TryGetRemovalTarget(out var target), "철거 대상을 못 찾았다");
            Assert.AreEqual(ProjectMine.Player.SurfaceInteractor.RemovalKind.Furnace, target.Kind);
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();

            Debug.Log($"        철거 후 용광로 {Yard.FurnaceCount}개, 인벤 용광로 {Inv.TotalCount(ItemType.Furnace)}개");
            Assert.AreEqual(0, Yard.FurnaceCount, "용광로가 철거되지 않았다");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Furnace), "철거한 용광로가 인벤으로 안 돌아왔다");
        }

        [UnityTest]
        public IEnumerator 용광로를_수레_3미터_안에_두면_조준으로_수레_대신_용광로가_열린다()
        {
            // 판매기가 겪은 것과 같은 함정 — 용광로도 하역장 옆(수레 3m 안)에 놓일 수 있다.
            // TryGetAimFurnace 가 같은 우선순위를 가졌는지 확인한다.
            var railCell = new Vector3Int(60, 0, 60);
            Assert.IsTrue(Rails.Place(railCell, RailKind.Flat, Facing.East), "무대: 레일을 못 놓았다");
            PlaceCartOn(railCell);

            var dock = PutDock(railCell, Facing.East, DockMode.Unload);
            var furnaceCell = dock.Cell + Facing.East.Delta();
            Inv.Add(ItemType.Furnace, 1);
            var furnace = Yard.InstallFurnace(furnaceCell);
            Assert.IsNotNull(furnace, "무대: 용광로를 못 놓았다");

            float toCart = Vector3.Distance(new Vector3(furnaceCell.x, 0f, furnaceCell.z),
                                            new Vector3(railCell.x, 0f, railCell.z));
            Assert.LessOrEqual(toCart, Cart.interactRange, "무대 오류 — 용광로가 수레 3m 안에 있어야 이 버그를 재현한다");

            AimRig.AimAtFloor(bootstrap, furnaceCell, Facing.North);
            string hint = Interactor.InteractHint();
            Interactor.HandleInteract(); yield return null;
            bool furnaceOpened = bootstrap.FurnaceView.IsOpen;
            bool cartOpened = bootstrap.CartView.IsOpen;

            Debug.Log($"[검증] 수레 3m 안의 용광로 — 조준하면 수레 대신 용광로가 열려야 한다\n" +
                      $"        용광로↔수레 거리 {toCart:0.0}m, 안내 \"{hint}\" → E: 용광로 열림={furnaceOpened}, 수레 열림={cartOpened}");

            StringAssert.Contains("용광로", hint, "안내가 여전히 수레를 가리킨다");
            Assert.IsTrue(furnaceOpened, "조준했는데 용광로가 안 열렸다 — 수레가 가로챘을 수 있다");
            Assert.IsFalse(cartOpened, "용광로를 조준했는데 수레 인벤이 열렸다");
        }

        [UnityTest]
        public IEnumerator 상호작용_안내는_사금_홀드를_안내하고_수레가_달리는_중엔_아무것도_안내하지_않는다()
        {
            Teleport(bootstrap.PlayerController.transform, new Vector3(SurfaceWorld.ValleyX, 0.2f, SurfaceWorld.LaneZ));
            bootstrap.Panning.Tick(false, 0f);
            Assert.IsTrue(bootstrap.Panning.InRange, "무대: 웅덩이 판정이 안 됐다");
            string panningHint = Interactor.InteractHint();

            var line = Line(Cell(20, TestDepth, 25), Facing.East, 20);
            var lever = PutLever(line[0], Facing.North);
            PlaceCartOn(line[0]);
            Assert.IsTrue(Yard.PullLever(lever, null, out string why), why);
            Yard.Step(Dt);
            Teleport(bootstrap.PlayerController.transform, Cart.transform.position);   // 달리는 수레 바로 옆
            string travelingHint = Interactor.InteractHint();

            Debug.Log($"[검증] 사금 홀드 안내 / 달리는 수레 옆 안내\n" +
                      $"        웅덩이 안: \"{panningHint}\"\n" +
                      $"        달리는 수레 3m 안: \"{travelingHint}\" (null 이어야 — E 를 눌러도 거절뿐이다)");

            StringAssert.Contains("[E]", panningHint); StringAssert.Contains("사금", panningHint); StringAssert.Contains("홀드", panningHint);
            Assert.IsNull(travelingHint, "달리는 수레 옆에서 거짓 안내가 떴다");
            yield return null;
        }

        /// <summary>
        /// 2026-09-22 버그 재현: 조준한 블록이 굴착 불가(광맥·곡괭이 없음 등)면 UpdateBlockerNotice 가 그 사유를
        /// InteractHint 보다 먼저 보여줬다 — 추출기·상자가 실제로는 E 로 열리는데 화면엔 "곡괭이 필요" 만 떴다.
        /// HandleInteract 는 조준 블록 상태를 전혀 안 보므로(거리 기반), 안내와 실제 동작이 어긋났었다.
        /// </summary>
        [UnityTest]
        public IEnumerator E_안내는_조준한_블록이_굴착_불가여도_가려지지_않는다()
        {
            // 광맥 위 추출기 — 광맥은 항상 파괴 불가(Unbreakable)다. 옛 코드는 이 경우 MiningBlockerText 가 내는
            // "[Q] 추출기"(설치 전용 옛 문구)만 보여주고 InteractHint 의 "[E] 추출기" 는 절대 안 불렀다.
            Assert.IsTrue(FindVein(out var origin, out var type), "무대: 광맥을 못 찾았다");
            Inv.Add(ItemType.ExtractorPortable, 1);
            var extractor = Yard.InstallExtractor(origin, type, ExtractorTier.Portable);
            Assert.IsNotNull(extractor, "무대: 추출기를 못 놓았다");
            // Inv.Add 가 핫바에도 채워 놓을 수 있다 — 뭔가를 들고 있으면 설치 미리보기 안내가 먼저 뜨므로(의도된
            // 우선순위) 맨손으로 되돌려야 이 테스트가 보려는 것(E 안내 vs 굴착 차단 사유)만 남는다.
            bootstrap.Hotbar.Deselect();
            Teleport(bootstrap.PlayerController.transform, extractor.transform.position + Vector3.up * 0.02f);
            bootstrap.PlayerController.RestoreLook(0f, 89f); bootstrap.Miner.Tick(false, 0f);
            bool blockedAtExtractor = bootstrap.Miner.HasTarget && !bootstrap.Miner.TargetBreakable;
            Interactor.UpdateBlockerNotice();
            string extractorNotice = bootstrap.Hud.BlockerText;

            // 곡괭이가 없으면(NoPickaxe) 무엇을 봐도 파괴 불가다 — 상자 옆에서도 같은 문제가 있었는지 확인한다
            // (요청: "상자, 수레, 레버, 하역장도 같은 문제가 있는지 전부 확인해라").
            bootstrap.Miner.Unequip();
            var boxCell = Cell(45, TestDepth, 45); var boxStand = boxCell + Facing.South.Delta(); Carve2(boxStand);
            PutBox(boxCell);
            bootstrap.Hotbar.Deselect();   // PutBox 의 Inv.Add 도 핫바를 채울 수 있다 — 다시 맨손으로
            Teleport(bootstrap.PlayerController.transform, RailNetwork.FloorCenter(boxStand));
            bootstrap.PlayerController.RestoreLook(0f, 89f); bootstrap.Miner.Tick(false, 0f);
            bool blockedNearBox = bootstrap.Miner.HasTarget && !bootstrap.Miner.TargetBreakable;
            Interactor.UpdateBlockerNotice();
            string boxNotice = bootstrap.Hud.BlockerText;

            Debug.Log($"[검증] E 안내 — 조준 블록이 굴착 불가여도 안 가려진다\n" +
                      $"        추출기 위(광맥, 파괴 불가={blockedAtExtractor}): 안내 \"{extractorNotice}\" (\"[E] 추출기\" 여야 — 예전엔 \"[Q] 추출기\" 로 가려졌다)\n" +
                      $"        상자 옆(곡괭이 없음, 파괴 불가={blockedNearBox}): 안내 \"{boxNotice}\" (\"[E] 상자\" 여야 — 예전엔 \"곡괭이 필요\" 로 가려졌다)");

            Assert.IsTrue(blockedAtExtractor, "무대: 광맥이 파괴 가능으로 나온다 — 재현 조건이 아니다");
            Assert.AreEqual("[E] 추출기", extractorNotice);
            Assert.IsTrue(blockedNearBox, "무대: 곡괭이를 없앴는데도 파괴 가능으로 나온다");
            Assert.AreEqual("[E] 상자", boxNotice);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 레버_UI의_타고_출발_버튼은_수레가_멀면_사유를_보여주고_가까우면_눌린다()
        {
            var line = Line(Cell(20, TestDepth, 30), Facing.East, 6);
            var lever = PutLever(line[0], Facing.North);
            Teleport(bootstrap.PlayerController.transform, RailNetwork.FloorCenter(line[0]));   // 거리 판정의 기준점 — 안 옮기면 기본 스폰이라 둘 다 "멀다" 가 된다

            // 수레가 아직 인벤에만 있다(설치 전) — 타고 출발 불가
            string reasonNoCart = Interactor.RideBlockedReason();
            Interactor.SetLeverOpen(lever); yield return null;
            bool interactableNoCart = bootstrap.LeverView.RideButton.interactable;
            string labelNoCart = bootstrap.LeverView.RideButton.GetComponentInChildren<UnityEngine.UI.Text>().text;
            Interactor.SetLeverOpen(null); yield return null;
            bootstrap.PlayerController.enabled = false;

            // 수레를 레버에서 먼 칸에 설치 — 3m 밖
            PlaceCartOn(line[5]);
            string reasonFar = Interactor.RideBlockedReason();

            // 레버 옆으로 옮기면 탈 수 있다
            Assert.IsTrue(Yard.RemoveCart());
            PlaceCartOn(line[0]);
            bool canRideNear = Interactor.CanRideCart();
            string reasonNear = Interactor.RideBlockedReason();
            Interactor.SetLeverOpen(lever); yield return null;
            bool interactableNear = bootstrap.LeverView.RideButton.interactable;
            string labelNear = bootstrap.LeverView.RideButton.GetComponentInChildren<UnityEngine.UI.Text>().text;

            Debug.Log($"[검증] 레버 UI [타고 출발] 비활성 사유\n" +
                      $"        수레 미설치: 사유 \"{reasonNoCart}\", 버튼 활성={interactableNoCart}, 글자 \"{labelNoCart}\"\n" +
                      $"        수레 5칸 밖: 사유 \"{reasonFar}\"\n" +
                      $"        수레 옆(0칸): 사유 \"{reasonNear ?? "null(탈 수 있음)"}\", 버튼 활성={interactableNear}, 글자 \"{labelNear}\"");

            Assert.IsNotNull(reasonNoCart); StringAssert.Contains("수레", reasonNoCart);
            Assert.IsFalse(interactableNoCart); StringAssert.Contains(reasonNoCart, labelNoCart);
            Assert.IsNotNull(reasonFar); StringAssert.Contains("3m", reasonFar);
            Assert.IsTrue(canRideNear); Assert.IsNull(reasonNear);
            Assert.IsTrue(interactableNear); StringAssert.Contains("3m 안", labelNear);
            yield return null;
        }

        // ── 2. 철거 모드 토글 / 굴착·Q 차단 ──────────────────────────────────

        [UnityTest]
        public IEnumerator X는_철거_모드를_토글하고_모달이_열리면_풀리고_타는_중엔_안_켜진다()
        {
            bool offAtStart = Interactor.DemolitionMode;
            Interactor.ToggleDemolitionMode();
            bool onAfterFirst = Interactor.DemolitionMode;
            Interactor.ToggleDemolitionMode();
            bool offAfterSecond = Interactor.DemolitionMode;

            // 모달이 열리면 풀린다 — SetDemolitionMode(false) 는 Update() 의 ModalOpen 분기에서만 불린다.
            // Interactor 는 Setup() 에서 꺼 뒀으므로(다른 테스트처럼 공개 메서드를 직접 부르는 리그) 그 분기를
            // 타려면 실제로 한 프레임 켜서 돌려야 한다.
            Interactor.ToggleDemolitionMode();
            Interactor.enabled = true;
            Interactor.SetShopOpen(true); yield return null;
            Interactor.enabled = false;

            Debug.Log($"[검증] 철거 모드 토글\n" +
                      $"        시작 꺼짐={!offAtStart}, 첫 X 뒤 켜짐={onAfterFirst}, 두 번째 X 뒤 꺼짐={!offAfterSecond}\n" +
                      $"        상점 연 뒤 철거 모드={Interactor.DemolitionMode}");

            Assert.IsFalse(offAtStart);
            Assert.IsTrue(onAfterFirst); Assert.IsFalse(offAfterSecond);
            Assert.IsFalse(Interactor.DemolitionMode, "모달이 열렸는데 철거 모드가 안 풀렸다");
            Interactor.SetShopOpen(false); yield return null;
        }

        /// <summary>
        /// 굴착은 철거 모드 중엔 여전히 막힌다(InputLocked). Q 는 더 이상 막히지 않는다 — 모드를 끄고
        /// 그 자리에서 바로 설치한다(주의 항목: "설치할 때" 자동 해제). 옛 "Q 도 막힌다" 동작은 이번에 바뀌었다.
        /// </summary>
        [UnityTest]
        public IEnumerator 철거_모드_중엔_굴착이_막히고_Q는_모드를_끄고_바로_설치한다()
        {
            var line = Line(Cell(20, TestDepth, 35), Facing.East, 3);
            var ground = Cell(25, TestDepth, 35); Carve2(ground);
            Inv.SetSlot(0, ItemType.StorageBox, 3); bootstrap.Hotbar.Select(0);
            AimRig.Stand(bootstrap, ground + Facing.South.Delta(), Facing.North);
            AimRig.LookAtFloor(bootstrap, ground);

            bool lockedBefore = bootstrap.Miner.InputLocked != null && bootstrap.Miner.InputLocked();
            Interactor.ToggleDemolitionMode();
            bool lockedDuring = bootstrap.Miner.InputLocked != null && bootstrap.Miner.InputLocked();
            Interactor.HandlePlace();   // Q — 모드를 끄고 바로 놓는다 (주의 항목)
            bool modeOffAfterQ = !Interactor.DemolitionMode;
            int boxesAfterQ = Yard.BoxCount;
            bool lockedAfterQ = bootstrap.Miner.InputLocked != null && bootstrap.Miner.InputLocked();

            Debug.Log($"[검증] 철거 모드 중 굴착 차단 / Q 는 모드를 끄고 바로 설치\n" +
                      $"        모드 전 굴착 잠금={lockedBefore}, 모드 중 굴착 잠금={lockedDuring}\n" +
                      $"        Q → 모드 꺼짐={modeOffAfterQ}, 상자 {boxesAfterQ}개(1 이어야), 굴착 잠금 풀림={!lockedAfterQ}");

            Assert.IsFalse(lockedBefore);
            Assert.IsTrue(lockedDuring, "철거 모드 중인데 Miner.InputLocked 가 안 걸렸다");
            Assert.IsTrue(modeOffAfterQ, "Q 를 눌렀는데 철거 모드가 안 풀렸다");
            Assert.AreEqual(1, boxesAfterQ, "Q 가 모드를 끄고도 실제로는 안 놓았다");
            Assert.IsFalse(lockedAfterQ, "모드를 나갔는데도 굴착 잠금이 안 풀렸다");
            yield return null;
        }

        // ── 3. 좌클릭 단일 철거 (추출기·상자 — 다른 파일이 안 본 종류) ────────

        [UnityTest]
        public IEnumerator 철거_모드_좌클릭은_추출기와_상자를_각각_철거한다()
        {
            Assert.IsTrue(FindVein(out var origin, out var type), "무대: 광맥을 못 찾았다");
            Inv.Add(ItemType.ExtractorPortable, 1);
            var extractor = Yard.InstallExtractor(origin, type, ExtractorTier.Portable);
            Assert.IsNotNull(extractor);
            extractor.Inventory.Add(extractor.Produced, 5);

            // 상자 내용물은 추출기가 캐는 광종과 겹치면 안 된다 — 겹치면 "산출광 총량" 검사가 상자에서 돌아온
            // 몫까지 같이 세어 버린다. 광맥은 확률로 찾은 것이라 무엇이든 될 수 있다.
            var boxOre = extractor.Produced == ItemType.CopperOre ? ItemType.IronOre : ItemType.CopperOre;
            var boxCell = Cell(20, TestDepth, 40); var boxStand = boxCell + Facing.South.Delta(); Carve2(boxStand);
            var box = PutBox(boxCell);
            box.Inventory.Add(boxOre, 12);

            Teleport(bootstrap.PlayerController.transform, RailNetwork.FloorCenter(boxStand));
            Interactor.ToggleDemolitionMode();
            bool foundBox = Interactor.TryGetRemovalTarget(out var boxTarget)
                            && boxTarget.Kind == ProjectMine.Player.SurfaceInteractor.RemovalKind.Box;
            Interactor.HandleDemolitionClick();
            int boxesRightAfterClick = Yard.BoxCount;   // 아직 안 없어졌다 — 흔드는 중
            int pendingAfterBoxClick = Interactor.PendingRemovals.Count;
            yield return AdvancePastDemolitionDelay();
            int boxesLeft = Yard.BoxCount;
            int invBoxOre = Inv.TotalCount(boxOre);

            Teleport(bootstrap.PlayerController.transform, extractor.transform.position + Vector3.up * 0.02f);
            bool foundExtractor = Interactor.TryGetRemovalTarget(out var exTarget)
                                  && exTarget.Kind == ProjectMine.Player.SurfaceInteractor.RemovalKind.Extractor;
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();
            int extractorsLeft = Yard.ExtractorCount;

            Debug.Log($"[검증] 철거 모드 좌클릭 — 추출기 / 상자 (1초 흔들린 뒤 없어진다)\n" +
                      $"        상자 조준 대상={foundBox}(\"{boxTarget.DisplayName}\") → 좌클릭 직후 상자 {boxesRightAfterClick}개(그대로), 예약 {pendingAfterBoxClick}개 → 1초 뒤 상자 {boxesLeft}개, 인벤 {boxOre} {invBoxOre}\n" +
                      $"        추출기 조준 대상={foundExtractor}(\"{exTarget.DisplayName}\") → 1초 뒤 추출기 {extractorsLeft}대, 인벤 휴대용 {Inv.TotalCount(ItemType.ExtractorPortable)}, 산출광 {Inv.TotalCount(extractor.Produced)}");

            Assert.IsTrue(foundBox); StringAssert.Contains("상자", boxTarget.DisplayName);
            Assert.AreEqual(1, boxesRightAfterClick, "좌클릭 직후 바로 없어졌다 — 흔드는 시간이 없다");
            Assert.AreEqual(1, pendingAfterBoxClick);
            Assert.AreEqual(0, boxesLeft); Assert.AreEqual(12, invBoxOre);
            Assert.IsTrue(foundExtractor); StringAssert.Contains("추출기", exTarget.DisplayName);
            Assert.AreEqual(0, extractorsLeft); Assert.AreEqual(1, Inv.TotalCount(ItemType.ExtractorPortable)); Assert.AreEqual(5, Inv.TotalCount(extractor.Produced));
        }

        // ── 4. Shift 쓸기: 서로 다른 종류를 함께 선택 ─────────────────────────

        [UnityTest]
        public IEnumerator Shift_쓸기는_서로_다른_종류를_함께_선택하고_좌클릭_한_번에_묶어_철거한다()
        {
            var line = Line(Cell(20, TestDepth, 45), Facing.East, 4);
            var lever = PutLever(line[0], Facing.North);
            var boxCell = line[3] + Facing.North.Delta(); var boxStand = boxCell + Facing.North.Delta(); Carve2(boxStand);
            var box = PutBox(boxCell);

            Interactor.ToggleDemolitionMode();
            var leverStand2 = line[0] + Facing.South.Delta() * 2; Carve2(leverStand2);
            Carve2(line[0] + Facing.South.Delta());
            AimRig.Stand(bootstrap, leverStand2, Facing.North);
            AimRig.LookAt(bootstrap, RailNetwork.FloorCenter(lever.Cell) + Vector3.up * 0.74f);
            Interactor.HandleDemolitionSweep();   // 레버
            AimRig.Stand(bootstrap, line[1] + Facing.South.Delta(), Facing.North); Carve2(line[1] + Facing.South.Delta());
            AimRig.LookAtFloor(bootstrap, line[1]);
            Interactor.HandleDemolitionSweep();   // 레일 line[1]
            Teleport(bootstrap.PlayerController.transform, RailNetwork.FloorCenter(boxStand));
            bootstrap.PlayerController.RestoreLook(0f, 89f); bootstrap.Miner.Tick(false, 0f);   // 직전 레일 조준(먼 자리)이 안 남게 새로 고친다
            Interactor.HandleDemolitionSweep();   // 상자 (3m 안 최근접)
            Interactor.HandleDemolitionSweep();   // 같은 상자를 다시 봐도 중복으로 안 쌓인다

            int selected = Interactor.DemolitionSelection.Count;
            Interactor.HandleDemolitionClick();
            int railsRightAfterClick = Rails.Count;   // 아직 4개 그대로 — 흔드는 중
            yield return AdvancePastDemolitionDelay();

            Debug.Log($"[검증] Shift 쓸기 — 레버 + 레일 + 상자를 함께 (1초 뒤 한꺼번에 없어진다)\n" +
                      $"        선택 {selected}개(3 이어야, 중복 없이) → 좌클릭 직후 레일 {railsRightAfterClick}개(그대로) → 1초 뒤 레버 {Yard.LeverCount}개, 레일 {Rails.Count}개(3/4 남아야), 상자 {Yard.BoxCount}개\n" +
                      $"        인벤: 레버 {Inv.TotalCount(ItemType.Lever)} 레일 {Inv.TotalCount(ItemType.Rail)} 상자 {Inv.TotalCount(ItemType.StorageBox)}");

            Assert.AreEqual(3, selected, "서로 다른 세 종류가 한 선택에 안 쌓였다");
            Assert.AreEqual(4, railsRightAfterClick, "좌클릭 직후 바로 없어졌다 — 흔드는 시간이 없다");
            Assert.AreEqual(0, Yard.LeverCount); Assert.AreEqual(3, Rails.Count); Assert.AreEqual(0, Yard.BoxCount);
            Assert.AreEqual(1, Inv.TotalCount(ItemType.Lever)); Assert.AreEqual(1, Inv.TotalCount(ItemType.Rail)); Assert.AreEqual(1, Inv.TotalCount(ItemType.StorageBox));
        }

        // ── 5. 우클릭 취소 ────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 우클릭은_선택을_취소하고_조준_대상은_그대로_둔다()
        {
            var line = Line(Cell(20, TestDepth, 50), Facing.East, 3);
            Interactor.ToggleDemolitionMode();
            AimRig.Stand(bootstrap, line[0] + Facing.South.Delta(), Facing.North); Carve2(line[0] + Facing.South.Delta());
            AimRig.LookAtFloor(bootstrap, line[0]);
            Interactor.HandleDemolitionSweep();
            // 다음 칸으로 실제로 걸어야 한다 — 한 자리에 서서 옆 칸을 내려다보면 조준이 가까운 칸(line[0])에
            // 걸려 line[1] 을 못 본다(레일 덱 때문에 얕은 각도에서 앞 칸에 걸린다). Shift 쓸기는 실제로 쓸며 걷는 동작이다.
            AimRig.Stand(bootstrap, line[1] + Facing.South.Delta(), Facing.North); Carve2(line[1] + Facing.South.Delta());
            AimRig.LookAtFloor(bootstrap, line[1]);
            Interactor.HandleDemolitionSweep();
            int before = Interactor.DemolitionSelection.Count;

            var settings = InputSystem.settings;
            var previousBackground = settings.backgroundBehavior;
            var previousEditorInput = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse = InputSystem.AddDevice<Mouse>();
            mouse.MakeCurrent();
            Interactor.enabled = true;
            try
            {
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right));
                yield return null;
            }
            finally
            {
                Interactor.enabled = false;
                InputSystem.RemoveDevice(mouse);
                settings.backgroundBehavior = previousBackground;
                settings.editorInputBehaviorInPlayMode = previousEditorInput;
            }
            int afterCancel = Interactor.DemolitionSelection.Count;
            bool stillInMode = Interactor.DemolitionMode;
            bool railsUntouched = Rails.Count == 3;

            // 취소 뒤에도 조준한 것 하나는 좌클릭으로 여전히 철거된다 — 우클릭이 모드까지 죽이진 않는다
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();

            Debug.Log($"[검증] 우클릭 취소\n" +
                      $"        Shift 로 2개 선택({before}개) → 우클릭 → 선택 {afterCancel}개, 모드 유지={stillInMode}, 레일 그대로={railsUntouched}\n" +
                      $"        우클릭 뒤 좌클릭(지금 조준한 line[1]) → 1초 뒤 레일 {Rails.Count}개");

            Assert.AreEqual(2, before);
            Assert.AreEqual(0, afterCancel, "우클릭인데 선택이 안 비었다");
            Assert.IsTrue(stillInMode, "우클릭이 모드까지 꺼버렸다");
            Assert.IsTrue(railsUntouched, "선택만 했는데 레일이 지워졌다");
            Assert.AreEqual(2, Rails.Count, "취소 뒤 좌클릭이 단일 대상을 못 지웠다");
        }

        // ── 6. 렌더링 프레임타임 ──────────────────────────────────────────────

        [UnityTest]
        public IEnumerator 철거_모드_하이라이트는_여러_선택에서도_빠르다()
        {
            var line = Line(Cell(0, TestDepth, 55), Facing.East, 20);
            Interactor.ToggleDemolitionMode();
            // 실제로 줄을 따라 걸으며 쓴다 — 한 자리에 서서 20칸을 다 내려다볼 순 없다(조준은 가까운 칸에 걸린다).
            foreach (var c in line)
            {
                var s = c + Facing.South.Delta(); Carve2(s);
                AimRig.Stand(bootstrap, s, Facing.North);
                AimRig.LookAtFloor(bootstrap, c);
                Interactor.HandleDemolitionSweep();
            }
            int selected = Interactor.DemolitionSelection.Count;
            Assert.AreEqual(20, selected, "무대: 20칸이 다 선택되지 않았다");

            var csw = Stopwatch.StartNew();
            Interactor.UpdateDemolitionHighlight();
            csw.Stop();
            double cold = csw.Elapsed.TotalMilliseconds;

            var sw = Stopwatch.StartNew();
            const int frames = 60;
            for (int i = 0; i < frames; i++) Interactor.UpdateDemolitionHighlight();
            sw.Stop();
            double avg = sw.Elapsed.TotalMilliseconds / frames;

            Debug.Log($"[검증] 철거 모드 하이라이트 프레임타임 — 선택 {selected}개(레일)\n" +
                      $"        첫 프레임 {cold:0.000}ms, 그 뒤 {frames}프레임 평균 {avg:0.000}ms (드로우 건너뜀={Yard.Ghost.RenderSkipped})\n" +
                      $"        60fps 예산 16.67ms");

            Assert.Less(avg, 1.0, $"철거 하이라이트 {avg:0.00}ms/프레임은 너무 느리다");
            yield return null;
        }

        // ── 7. 안내 문구: 키+이름만, 조작법 설명은 없음(거부 사유는 유지) ──────

        [UnityTest]
        public IEnumerator 안내_문구는_키와_이름만_보여주고_조작법_설명은_없다()
        {
            // [E] — 동사("열기") 없이 키 + 대상만
            Teleport(bootstrap.PlayerController.transform, bootstrap.Surface.ShopDoor);
            string shopHint = Interactor.InteractHint();

            // 광맥(파괴 불가 사유 경로, MiningBlockerText) — "[Q] 추출기" 만, 방법 설명 없음 (SPEC 11장).
            // (B-1 에서는 추출기 설치가 광산 안에서 막혀 "광맥은 깎을 수 없다" 로 바꿔 뒀다가 B-2 에서 되돌렸다.)
            string veinHint = ProjectMine.Player.MiningBlockerText.Of(ProjectMine.Player.MiningBlocker.Unbreakable, BlockType.CopperVein);

            var ground = Cell(20, TestDepth, 60); Carve2(ground);
            var groundStand = ground + Facing.South.Delta(); Carve2(groundStand);
            AimRig.Stand(bootstrap, groundStand, Facing.North);
            AimRig.LookAtFloor(bootstrap, ground);

            // 재고 없음(회색 0, 본 격자에도 없음) — "(TAB 에서 채워라)"/"(상점에서 사라)" 같은 방법 설명 없음
            Inv.SetSlot(0, ItemType.StorageBox, 0); bootstrap.Hotbar.Select(0);
            Interactor.UpdateBlockerNotice();
            string outOfStockHint = bootstrap.Hud.BlockerText;

            // 든 것이 없다 — "(숫자키로 핫바 칸을 고른다)" 없음
            bootstrap.Hotbar.Deselect();
            Interactor.HandlePlace();
            string noSelectionNotice = bootstrap.Hud.BlockerText;
            yield return null;   // Notice() 가 쥔 explicitNoticeFrame 가드를 넘긴다 — 같은 프레임이면 다음 안내가 안 뜬다

            // 설치 가능 — "[Q] {이름}" 만, "설치 (Q)"/"방향 (R)" 없음
            Inv.SetSlot(0, ItemType.StorageBox, 3); bootstrap.Hotbar.Select(0);
            Interactor.UpdateBlockerNotice();
            string allowedHint = bootstrap.Hud.BlockerText;

            // 거부 사유는 유지 — 수레를 들고 레일 없는 바닥을 조준(기존 규칙, MinecartTests 와 같은 시나리오)
            Inv.SetSlot(1, ItemType.Minecart, 1); bootstrap.Hotbar.Select(1);
            Interactor.UpdateBlockerNotice();
            string blockedHint = bootstrap.Hud.BlockerText;

            Debug.Log($"[검증] 안내 문구 — 키+이름만, 조작법 설명 없음\n" +
                      $"        상점: \"{shopHint}\"\n" +
                      $"        광맥(파괴 불가): \"{veinHint}\"\n" +
                      $"        재고 없음: \"{outOfStockHint}\"\n" +
                      $"        든 것 없음: \"{noSelectionNotice}\"\n" +
                      $"        설치 가능: \"{allowedHint}\"\n" +
                      $"        설치 거부(레일 없는 바닥에 수레): \"{blockedHint}\"");

            Assert.AreEqual("[E] 상점", shopHint);
            Assert.AreEqual("[Q] 추출기", veinHint);
            StringAssert.EndsWith("재고 없음", outOfStockHint);
            StringAssert.DoesNotContain("TAB", outOfStockHint); StringAssert.DoesNotContain("상점에서", outOfStockHint);
            Assert.AreEqual("든 것이 없다", noSelectionNotice);
            StringAssert.DoesNotContain("숫자키", noSelectionNotice);
            StringAssert.StartsWith("[Q]", allowedHint);
            StringAssert.DoesNotContain("설치 (Q)", allowedHint); StringAssert.DoesNotContain("방향 (R)", allowedHint);
            StringAssert.Contains("—", blockedHint, "거부 사유(왜 안 되는지)는 남아 있어야 한다");
            StringAssert.Contains(MachineYard.CartRailOnlyReason, blockedHint);
            StringAssert.DoesNotContain("[Q]", blockedHint);
            yield return null;
        }

        // ── 8. 철거 모드 자동 해제: 다른 행동을 시작하면 풀린다 (굴착 시작은 더 이상 여기 없다) ──────

        [UnityTest]
        public IEnumerator 철거_모드는_핫바_선택_Q_설치_E_상호작용에_자동으로_풀리고_선택도_비워진다()
        {
            var line = Line(Cell(20, TestDepth, 58), Facing.East, 3);
            var ground = Cell(30, TestDepth, 58); Carve2(ground);
            Inv.SetSlot(0, ItemType.StorageBox, 5); bootstrap.Hotbar.Select(0);

            // (a) 숫자키 선택 — 모드 해제 + 선택 비워짐 + "철거 모드 해제" 안내
            AimRig.Stand(bootstrap, line[0] + Facing.South.Delta(), Facing.North); Carve2(line[0] + Facing.South.Delta());
            AimRig.LookAtFloor(bootstrap, line[0]);
            Interactor.ToggleDemolitionMode();
            Interactor.HandleDemolitionSweep();
            int selectedBeforeA = Interactor.DemolitionSelection.Count;
            Interactor.SelectHotbar(0);
            bool offAfterHotbarKey = !Interactor.DemolitionMode;
            int selectedAfterA = Interactor.DemolitionSelection.Count;
            Interactor.UpdateBlockerNotice();
            string noticeAfterA = bootstrap.Hud.BlockerText;

            // (b) 휠 — 모드 해제
            Interactor.ToggleDemolitionMode();
            Interactor.StepHotbar(1);
            bool offAfterWheel = !Interactor.DemolitionMode;

            // (e) E 상호작용(하늘을 보는 채라 아무것도 안 열려도) — 모드 해제
            Interactor.ToggleDemolitionMode();
            bootstrap.PlayerController.RestoreLook(0f, 89f); bootstrap.Miner.Tick(false, 0f);   // 하늘
            Interactor.HandleInteract();
            bool offAfterE = !Interactor.DemolitionMode;

            // (c) Q — 모드 해제 + 실제로 놓인다(같은 키 눌림이 설치까지 이어진다)
            var groundStand = ground + Facing.South.Delta(); Carve2(groundStand);
            AimRig.Stand(bootstrap, groundStand, Facing.North);
            AimRig.LookAtFloor(bootstrap, ground);
            Interactor.ToggleDemolitionMode();
            int boxesBeforeC = Yard.BoxCount;
            Interactor.HandlePlace();
            bool offAfterQ = !Interactor.DemolitionMode;
            int boxesAfterC = Yard.BoxCount;

            Debug.Log($"[검증] 철거 모드 자동 해제 — 다른 행동을 시작하면 풀린다\n" +
                      $"        (a) 숫자키 선택: 선택 {selectedBeforeA}개 → 해제={offAfterHotbarKey}, 선택 {selectedAfterA}개, 안내 \"{noticeAfterA}\"\n" +
                      $"        (b) 휠: 해제={offAfterWheel}\n" +
                      $"        (c) Q: 해제={offAfterQ}, 상자 {boxesBeforeC}→{boxesAfterC}개 (같은 키로 설치까지 이어짐)\n" +
                      $"        (e) E 상호작용: 해제={offAfterE}");

            Assert.AreEqual(1, selectedBeforeA, "무대: 스윕으로 하나를 선택해 뒀어야 한다");
            Assert.IsTrue(offAfterHotbarKey, "숫자키를 눌렀는데 철거 모드가 안 풀렸다");
            Assert.AreEqual(0, selectedAfterA, "모드가 풀렸는데 선택이 안 비워졌다");
            StringAssert.Contains("철거 모드 해제", noticeAfterA);
            Assert.IsTrue(offAfterWheel, "휠을 굴렸는데 철거 모드가 안 풀렸다");
            Assert.IsTrue(offAfterE, "E 를 눌렀는데 철거 모드가 안 풀렸다");
            Assert.IsTrue(offAfterQ, "Q 를 눌렀는데 철거 모드가 안 풀렸다");
            Assert.AreEqual(boxesBeforeC + 1, boxesAfterC, "Q 가 모드만 풀고 실제로는 안 놓았다");
            yield return null;
        }

        /// <summary>
        /// 새 규칙: 철거 대상이 없는 곳(흙·돌·광석 등)을 철거 모드에서 좌클릭해도 더 이상 굴착으로
        /// 넘어가지 않는다 — 모드가 그대로 유지되고, 블록도 그대로다. 예전엔 이 클릭이 모드를 끄고
        /// 그다음 프레임부터 좌클릭 홀드가 굴착으로 먹혔다(위 테스트가 예전엔 그걸 "정상 해제"로 검사했다).
        /// </summary>
        [UnityTest]
        public IEnumerator 철거_모드에서_대상_없는_곳을_좌클릭_홀드해도_블록이_그대로고_모드가_유지된다()
        {
            var target = Cell(45, TestDepth, 45);
            var stand = target + Facing.South.Delta();
            Carve2(stand);
            var originalBlock = CellStage.TypeOf(World, target);
            double massBefore = CellStage.CellMass(World, target);
            Assert.AreNotEqual(BlockType.Air, originalBlock, "무대: 조준 블록이 이미 비어 있다");

            bootstrap.Miner.pickaxe = PickaxeTier.Wood;   // 곡괭이가 없어서 안 캐진 것과 헷갈리지 않게 장착해 둔다
            AimRig.Stand(bootstrap, stand, Facing.North);
            AimRig.LookAtFloor(bootstrap, target);

            Interactor.ToggleDemolitionMode();
            Assert.IsTrue(Interactor.DemolitionMode, "무대: 철거 모드가 안 켜졌다");

            // 실제 좌클릭 "홀드" 를 흉내 낸다 — Miner.Update() 가 프레임마다 mineHeld 를 InputLocked 로
            // 거르는 것과 같은 식으로 직접 여러 프레임 Tick 한다(이 리그는 Miner.enabled=false 라 직접 민다).
            bool mineHeld = !(bootstrap.Miner.InputLocked != null && bootstrap.Miner.InputLocked());
            for (int i = 0; i < 30; i++) bootstrap.Miner.Tick(mineHeld, Dt);

            // 좌클릭 자체(HandleDemolitionClick)도 여러 번 눌러 본다 — 대상이 없으니 아무 일도 없어야 한다.
            Interactor.HandleDemolitionClick();
            Interactor.HandleDemolitionClick();

            var blockAfter = CellStage.TypeOf(World, target);
            double massAfter = CellStage.CellMass(World, target);

            Debug.Log($"[검증] 철거 모드 — 대상 없는 곳 좌클릭 홀드\n" +
                      $"        블록 {originalBlock} → {blockAfter}, 칸 질량 {massBefore:0.0000} → {massAfter:0.0000} (그대로여야 한다)\n" +
                      $"        굴착 진행도 {bootstrap.Miner.Progress01:0.00} (0 이어야 한다)\n" +
                      $"        철거 모드 유지={Interactor.DemolitionMode}");

            Assert.AreEqual(originalBlock, blockAfter, "대상 없는 곳을 철거 모드에서 눌렀는데 블록이 캐졌다");
            Assert.AreEqual(massBefore, massAfter, 1e-12, "대상 없는 곳을 철거 모드에서 눌렀는데 칸의 밀도가 변했다");
            Assert.AreEqual(0f, bootstrap.Miner.Progress01, "굴착 진행도가 올랐다 — 철거 모드에서 굴착이 새고 있다");
            Assert.IsTrue(Interactor.DemolitionMode, "대상 없는 곳을 눌렀는데 철거 모드가 풀렸다");
            yield return null;
        }

        // ── 9. 철거 연출: 1초 흔들림 / 그 사이 우클릭 취소 ──────────────────────

        [UnityTest]
        public IEnumerator 철거는_좌클릭_뒤_1초_흔들리다가_없어지고_그_사이_우클릭하면_취소된다()
        {
            var line = Line(Cell(0, TestDepth, 62), Facing.East, 4);
            var boxCell = line[3] + Facing.North.Delta(); var boxStand = boxCell + Facing.North.Delta(); Carve2(boxStand);
            var box = PutBox(boxCell);

            // 9a. 취소: 절반쯤 흔들리다가 우클릭하면 살아남는다 — 흔드는 시간이 "실수 방지" 구실을 하려면
            // 그냥 늦게 사라지는 연출이 아니라 실제로 되돌릴 수 있어야 한다.
            Interactor.ToggleDemolitionMode();
            AimRig.Stand(bootstrap, boxStand, Facing.South);
            AimRig.LookAtFloor(bootstrap, boxCell);
            Interactor.HandleDemolitionClick();
            int pendingRightAfterClick = Interactor.PendingRemovals.Count;
            int boxesRightAfterClick = Yard.BoxCount;

            int halfFrames = Mathf.RoundToInt(Interactor.demolitionDelaySeconds * 0.5f / Dt);
            for (int i = 0; i < halfFrames; i++) yield return null;
            Interactor.TickPendingRemovals();
            int boxesAtHalfway = Yard.BoxCount;   // 아직 살아 있어야 한다

            Interactor.HandleDemolitionCancel();
            int pendingAfterCancel = Interactor.PendingRemovals.Count;

            yield return AdvancePastDemolitionDelay();   // 원래 예정 시각을 한참 넘겨도
            int boxesAfterFullDelayPastCancel = Yard.BoxCount;   // 취소됐으니 그대로 있어야 한다

            // 9b. 다시 철거 — 이번엔 끝까지 흔들리게 둔다. 상자가 실제로 없어진다.
            Interactor.HandleDemolitionClick();
            yield return AdvancePastDemolitionDelay();
            int boxesAfterFullDelay = Yard.BoxCount;

            Debug.Log($"[검증] 철거 연출 — 1초 흔들림 / 우클릭 취소\n" +
                      $"        좌클릭 직후: 예약 {pendingRightAfterClick}개, 상자 {boxesRightAfterClick}개(그대로)\n" +
                      $"        0.5초 뒤(절반): 상자 {boxesAtHalfway}개(아직 그대로여야) → 우클릭 취소: 예약 {pendingAfterCancel}개\n" +
                      $"        취소 뒤 원래 시각을 넘겨도: 상자 {boxesAfterFullDelayPastCancel}개(살아남아야)\n" +
                      $"        다시 좌클릭 → 1초 뒤: 상자 {boxesAfterFullDelay}개(0 이어야)");

            Assert.AreEqual(1, pendingRightAfterClick);
            Assert.AreEqual(1, boxesRightAfterClick, "좌클릭 직후 바로 없어졌다 — 흔드는 시간이 없다");
            Assert.AreEqual(1, boxesAtHalfway, "절반 시간에 벌써 없어졌다");
            Assert.AreEqual(0, pendingAfterCancel, "우클릭인데 예약이 안 비었다");
            Assert.AreEqual(1, boxesAfterFullDelayPastCancel, "취소했는데 원래 시각이 되자 그래도 없어졌다");
            Assert.AreEqual(0, boxesAfterFullDelay, "다시 철거했는데 1초 뒤에도 안 없어졌다");
        }

        [UnityTest]
        public IEnumerator 철거_연출은_다중_선택_묶음에도_적용되고_서로_다른_시점의_예약은_따로_처리된다()
        {
            var line = Line(Cell(0, TestDepth, 58), Facing.East, 4);

            // 먼저 line[0] 하나만 단일 철거로 예약한다(잡 A).
            Interactor.ToggleDemolitionMode();
            AimRig.Stand(bootstrap, line[0] + Facing.South.Delta(), Facing.North); Carve2(line[0] + Facing.South.Delta());
            AimRig.LookAtFloor(bootstrap, line[0]);
            Interactor.HandleDemolitionClick();   // 잡 A 예약

            // 그 절반 시간 뒤, line[1]·line[2] 를 Shift 로 묶어 좌클릭(잡 B) — A 보다 늦게 시작했다.
            int halfFrames = Mathf.RoundToInt(Interactor.demolitionDelaySeconds * 0.5f / Dt);
            for (int i = 0; i < halfFrames; i++) yield return null;
            AimRig.Stand(bootstrap, line[1] + Facing.South.Delta(), Facing.North); Carve2(line[1] + Facing.South.Delta());
            AimRig.LookAtFloor(bootstrap, line[1]);
            Interactor.HandleDemolitionSweep();
            AimRig.Stand(bootstrap, line[2] + Facing.South.Delta(), Facing.North); Carve2(line[2] + Facing.South.Delta());
            AimRig.LookAtFloor(bootstrap, line[2]);
            Interactor.HandleDemolitionSweep();
            int selectedForB = Interactor.DemolitionSelection.Count;
            Interactor.HandleDemolitionClick();   // 잡 B 예약(2개)
            int pendingAfterBothJobs = Interactor.PendingRemovals.Count;

            // A 의 원래 시각이 되면 — B 는 아직 안 찼으므로 A 만 걷힌다(합쳐서 미뤄지면 안 된다).
            for (int i = 0; i < halfFrames + 2; i++) yield return null;
            Interactor.TickPendingRemovals();
            int railsAfterJobA = Rails.Count;   // 4 - 1(A) = 3
            int pendingAfterJobA = Interactor.PendingRemovals.Count;   // B의 2개만 남아야

            // B 의 원래 시각도 지나면 나머지 둘도 걷힌다.
            yield return AdvancePastDemolitionDelay();
            int railsAfterJobB = Rails.Count;   // 3 - 2 = 1

            Debug.Log($"[검증] 철거 연출 — 다중 선택 묶음 + 서로 다른 시점의 예약은 따로 처리\n" +
                      $"        잡 A(line[0]) 예약 → 0.5초 뒤 잡 B 선택 {selectedForB}개 예약 → 예약 합계 {pendingAfterBothJobs}개(3 이어야)\n" +
                      $"        A 의 원래 시각: 레일 {railsAfterJobA}개(3 이어야, A 만 걷힘), 남은 예약 {pendingAfterJobA}개(2 여야, B 는 안 걷힘)\n" +
                      $"        B 의 원래 시각도 지나면: 레일 {railsAfterJobB}개(1 이어야)");

            Assert.AreEqual(2, selectedForB);
            Assert.AreEqual(3, pendingAfterBothJobs);
            Assert.AreEqual(3, railsAfterJobA, "A 의 시각이 됐는데 안 걷혔거나 B 까지 같이 걷혔다");
            Assert.AreEqual(2, pendingAfterJobA, "A 만 걷혀야 하는데 B 예약까지 사라졌다");
            Assert.AreEqual(1, railsAfterJobB, "B 의 시각이 지났는데 안 걷혔다");
        }

        [UnityTest]
        public IEnumerator 흔드는_동안_고스트가_그려지고_렌더링은_빠르다()
        {
            var line = Line(Cell(0, TestDepth, 50), Facing.East, 10);
            Interactor.ToggleDemolitionMode();
            foreach (var c in line)
            {
                var s = c + Facing.South.Delta(); Carve2(s);
                AimRig.Stand(bootstrap, s, Facing.North);
                AimRig.LookAtFloor(bootstrap, c);
                Interactor.HandleDemolitionSweep();
            }
            int selected = Interactor.DemolitionSelection.Count;
            Interactor.HandleDemolitionClick();   // 10개 전부 예약 — 흔드는 중
            int pending = Interactor.PendingRemovals.Count;

            Interactor.UpdateDemolitionHighlight();
            bool visibleWhileShaking = Yard.Ghost.Visible;
            int drawCallsWhileShaking = Yard.Ghost.DrawCalls;

            var sw = Stopwatch.StartNew();
            const int frames = 60;
            for (int i = 0; i < frames; i++) Interactor.UpdateDemolitionHighlight();
            sw.Stop();
            double avg = sw.Elapsed.TotalMilliseconds / frames;

            Debug.Log($"[검증] 흔드는 동안 하이라이트 — 선택 {selected}개 전부 예약({pending}개)\n" +
                      $"        흔드는 중 고스트 보임={visibleWhileShaking}, 드로우 {drawCallsWhileShaking}회(0 초과여야, 건너뜀={Yard.Ghost.RenderSkipped})\n" +
                      $"        {frames}프레임 평균 {avg:0.000}ms (60fps 예산 16.67ms)");

            Assert.AreEqual(10, selected); Assert.AreEqual(10, pending);
            Assert.IsTrue(visibleWhileShaking || Yard.Ghost.RenderSkipped, "흔드는 중인데 고스트가 안 그려졌다");
            if (!Yard.Ghost.RenderSkipped) Assert.Greater(drawCallsWhileShaking, 0);
            Assert.Less(avg, 1.0, $"흔드는 하이라이트 {avg:0.00}ms/프레임은 너무 느리다");
            yield return null;
        }
    }
}
