using System.Collections;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.UI;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// 모달(상점·수레·설치물·인벤·ESC 메뉴)은 **한 번에 하나**다. 어느 순서로 열고 닫든
    /// 커서·이동·굴착·사금·시계·크로스헤어는 UiGate 하나가 정하고, 그 값은 "지금 열려 있는 것이 있는가" 만 따른다.
    ///
    /// 키 입력 대신 메서드를 직접 부른다(HandleInteract = E, ToggleInventory = TAB, Pause.HandleEscape = ESC).
    /// 커서 잠금은 -nographics 배치모드에서 늘 None 이라 로그로만 남기고 단언하지 않는다.
    /// </summary>
    public class ModalExclusionTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;

        ProjectMine.Player.SurfaceInteractor Interactor => bootstrap.Interactor;
        Inventory Inv => bootstrap.Inventory;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = 1f / 60f;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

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

        /// <summary>상점 문 앞으로 옮긴다 (CharacterController 는 껐다 켜야 위치가 먹는다).</summary>
        void StandAtShop()
        {
            var cc = bootstrap.PlayerController.GetComponent<CharacterController>();
            cc.enabled = false;
            bootstrap.PlayerController.transform.position = bootstrap.Surface.ShopDoor + Vector3.up * 0.2f;
            cc.enabled = true;
            Assert.IsTrue(Interactor.NearShop, "무대: 상점 문 앞이 아니다");
        }

        string GateState() =>
            $"이동={bootstrap.PlayerController.enabled} 굴착={bootstrap.Miner.enabled} 사금={bootstrap.Panning.enabled} " +
            $"시계={bootstrap.Clock.enabled} 크로스헤어={bootstrap.Hud.CrosshairVisible} 커서={Cursor.lockState} | " +
            $"열림: 상점={bootstrap.ShopView.IsOpen} 수레={bootstrap.CartView.IsOpen} 설치물={bootstrap.MachineView.IsOpen} " +
            $"인벤={bootstrap.InventoryPanel.IsOpen} 레버={bootstrap.LeverView.IsOpen} 하역장={bootstrap.DockView.IsOpen} " +
            $"메뉴={bootstrap.Pause.IsOpen} / ModalOpen={Interactor.ModalOpen}";

        /// <summary>게이트가 쓰는 다섯 값을 한 번에 단언한다.</summary>
        void AssertGate(string when, bool blocked, bool paused)
        {
            Assert.AreEqual(!blocked, bootstrap.PlayerController.enabled, $"{when}: 이동");
            Assert.AreEqual(!blocked, bootstrap.Miner.enabled, $"{when}: 굴착");
            Assert.AreEqual(!blocked, bootstrap.Panning.enabled, $"{when}: 사금");
            Assert.AreEqual(!paused, bootstrap.Clock.enabled, $"{when}: 시계");
            Assert.AreEqual(!blocked, bootstrap.Hud.CrosshairVisible, $"{when}: 크로스헤어");
        }

        [UnityTest]
        public IEnumerator 인벤이_열린_채_E를_눌러도_상점이_열리지_않는다()
        {
            StandAtShop();
            Interactor.SetInventoryOpen(true);
            yield return null;
            string before = GateState();

            Interactor.HandleInteract();   // E
            yield return null;

            Debug.Log($"[검증] 인벤 위에서 E\n        열기 전: {before}\n        E 뒤:   {GateState()}\n" +
                      $"        (수정 전: 상점이 인벤 차단판 아래에 열려 마우스가 닿지 않는 채 두 모달이 겹쳤다)");

            Assert.IsFalse(bootstrap.ShopView.IsOpen, "인벤이 열려 있는데 E 로 상점이 열렸다");
            Assert.IsTrue(bootstrap.InventoryPanel.IsOpen, "인벤이 닫혔다");
            Assert.IsTrue(Interactor.ModalOpen);
            AssertGate("인벤 열림", blocked: true, paused: false);

            Interactor.SetInventoryOpen(false);
            yield return null;
            AssertGate("인벤 닫음", blocked: false, paused: false);

            // 대조군: 인벤을 닫은 뒤 같은 자리에서 E 는 상점을 연다 (무대가 살아 있다는 증거)
            Interactor.HandleInteract();
            yield return null;
            Assert.IsTrue(bootstrap.ShopView.IsOpen, "대조군: 인벤을 닫았는데도 E 로 상점이 안 열린다 — 무대 문제");
            AssertGate("상점 열림", blocked: true, paused: false);
            Interactor.SetShopOpen(false);
        }

        [UnityTest]
        public IEnumerator 상점이_열린_채_TAB을_눌러도_인벤이_열리지_않는다()
        {
            Interactor.SetShopOpen(true);
            yield return null;
            Interactor.ToggleInventory();   // TAB
            yield return null;

            Debug.Log($"[검증] 상점 위에서 TAB\n        {GateState()}");

            Assert.IsTrue(bootstrap.ShopView.IsOpen);
            Assert.IsFalse(bootstrap.InventoryPanel.IsOpen, "상점 위에 인벤이 열렸다");
            AssertGate("상점 열림", blocked: true, paused: false);
            Assert.IsFalse(bootstrap.Pause.Open(), "상점 위에 메뉴가 직접 Open 으로 열렸다");

            Interactor.SetShopOpen(false);
            yield return null;
            AssertGate("상점 닫음", blocked: false, paused: false);

            // 수레·설치물 위에서도 TAB 은 안 열린다
            Interactor.SetCartOpen(true); Interactor.ToggleInventory(); yield return null;
            bool overCart = bootstrap.InventoryPanel.IsOpen;
            Interactor.SetCartOpen(false);
            Interactor.SetMachineOpen(true, new Inventory(Inventory.MinecartSlotCount), "상자"); Interactor.ToggleInventory(); yield return null;
            bool overMachine = bootstrap.InventoryPanel.IsOpen;
            Interactor.SetMachineOpen(false, null);
            yield return null;
            Assert.IsFalse(overCart || overMachine, "수레·설치물 위에 인벤이 열렸다");
            AssertGate("전부 닫음", blocked: false, paused: false);

            // 대조군: 아무것도 없으면 TAB 은 연다
            Interactor.ToggleInventory(); yield return null;
            Assert.IsTrue(bootstrap.InventoryPanel.IsOpen, "대조군: 아무것도 없는데 TAB 이 인벤을 안 연다");
            Interactor.SetInventoryOpen(false);
        }

        [UnityTest]
        public IEnumerator ESC_메뉴가_열린_동안은_다른_모달이_열리지_않고_게임_입력이_막힌다()
        {
            StandAtShop();
            bootstrap.Pause.Open();
            yield return null;
            bool modalWhilePaused = Interactor.ModalOpen;

            Interactor.ToggleInventory();   // TAB
            Interactor.HandleInteract();    // E (상점 앞)
            yield return null;

            Debug.Log($"[검증] ESC 메뉴 위에서 TAB / E\n        {GateState()}\n" +
                      $"        메뉴가 열린 동안 ModalOpen={modalWhilePaused} (true 여야 Q/X/R/숫자키가 막힌다)\n" +
                      $"        (수정 전: ModalOpen 이 메뉴를 몰라 TAB 으로 인벤이, E 로 상점이 메뉴 아래에 열렸고 Q 로 설치도 됐다)");

            Assert.IsTrue(bootstrap.Pause.IsOpen);
            Assert.IsFalse(bootstrap.InventoryPanel.IsOpen, "메뉴 위에 인벤이 열렸다");
            Assert.IsFalse(bootstrap.ShopView.IsOpen, "메뉴 위에 상점이 열렸다");
            Assert.IsTrue(modalWhilePaused, "메뉴가 열려 있는데 ModalOpen 이 false 다 — Q/X/R 이 산다");
            AssertGate("메뉴 열림", blocked: true, paused: true);

            bootstrap.Pause.Close();
            yield return null;
            AssertGate("메뉴 닫음", blocked: false, paused: false);
        }

        [UnityTest]
        public IEnumerator 상점_수레_설치물은_E로_닫힌다()
        {
            var sb = new StringBuilder("[검증] E 는 열린 패널을 닫는다" + System.Environment.NewLine);

            Interactor.SetShopOpen(true); yield return null;
            Interactor.HandleInteract(); yield return null;
            sb.AppendLine($"        상점 → E: 열림={bootstrap.ShopView.IsOpen}, {GateState()}");
            bool shopClosed = !bootstrap.ShopView.IsOpen;
            AssertGate("상점 E 닫음", blocked: false, paused: false);

            Interactor.SetMachineOpen(true, new Inventory(Inventory.MinecartSlotCount), "상자"); yield return null;
            Assert.IsTrue(bootstrap.MachineView.IsOpen, "무대: 설치물 UI 가 안 열렸다");
            Interactor.HandleInteract(); yield return null;
            sb.AppendLine($"        설치물 → E: 열림={bootstrap.MachineView.IsOpen}");
            bool machineClosed = !bootstrap.MachineView.IsOpen;
            AssertGate("설치물 E 닫음", blocked: false, paused: false);

            Interactor.SetCartOpen(true); yield return null;
            Assert.IsTrue(bootstrap.CartView.IsOpen, "무대: 수레 UI 가 안 열렸다");
            Interactor.HandleInteract(); yield return null;
            sb.AppendLine($"        수레 → E: 열림={bootstrap.CartView.IsOpen}");
            bool cartClosed = !bootstrap.CartView.IsOpen;
            AssertGate("수레 E 닫음", blocked: false, paused: false);
            Debug.Log(sb.ToString());

            Assert.IsTrue(shopClosed && machineClosed && cartClosed, "E 로 안 닫힌 패널이 있다");
        }

        [UnityTest]
        public IEnumerator ESC는_열린_것을_닫고_아무것도_없으면_메뉴를_토글한다()
        {
            var sb = new StringBuilder("[검증] ESC 체인 (HandleEscape) — 상점 → 수레 → 설치물 → 인벤 → 메뉴" + System.Environment.NewLine);
            var pause = bootstrap.Pause;

            Interactor.SetShopOpen(true); yield return null;
            pause.HandleEscape(); yield return null;
            sb.AppendLine($"        상점 열고 ESC: 상점={bootstrap.ShopView.IsOpen} 메뉴={pause.IsOpen} | {GateState()}");
            bool shopEsc = !bootstrap.ShopView.IsOpen && !pause.IsOpen;
            AssertGate("상점 ESC", blocked: false, paused: false);

            Interactor.SetCartOpen(true); yield return null;
            pause.HandleEscape(); yield return null;
            bool cartEsc = !bootstrap.CartView.IsOpen && !pause.IsOpen;
            sb.AppendLine($"        수레 열고 ESC: 수레={bootstrap.CartView.IsOpen} 메뉴={pause.IsOpen}");

            Interactor.SetMachineOpen(true, new Inventory(Inventory.MinecartSlotCount), "상자"); yield return null;
            pause.HandleEscape(); yield return null;
            bool machineEsc = !bootstrap.MachineView.IsOpen && !pause.IsOpen;
            sb.AppendLine($"        설치물 열고 ESC: 설치물={bootstrap.MachineView.IsOpen} 메뉴={pause.IsOpen}");

            Interactor.SetInventoryOpen(true); yield return null;
            pause.HandleEscape(); yield return null;
            bool invEsc = !bootstrap.InventoryPanel.IsOpen && !pause.IsOpen;
            sb.AppendLine($"        인벤 열고 ESC: 인벤={bootstrap.InventoryPanel.IsOpen} 메뉴={pause.IsOpen}");
            AssertGate("인벤 ESC", blocked: false, paused: false);

            pause.HandleEscape(); yield return null;
            bool menuOpened = pause.IsOpen;
            sb.AppendLine($"        아무것도 없이 ESC: 메뉴={pause.IsOpen} | {GateState()}");
            AssertGate("메뉴 열림", blocked: true, paused: true);
            pause.HandleEscape(); yield return null;
            bool menuClosed = !pause.IsOpen;
            sb.AppendLine($"        다시 ESC: 메뉴={pause.IsOpen} | {GateState()}");
            AssertGate("메뉴 닫힘", blocked: false, paused: false);
            Debug.Log(sb.ToString());

            Assert.IsTrue(shopEsc, "상점이 ESC 로 안 닫혔거나 메뉴가 같이 열렸다");
            Assert.IsTrue(cartEsc, "수레 UI 가 ESC 로 안 닫혔거나 메뉴가 같이 열렸다");
            Assert.IsTrue(machineEsc, "설치물 UI 가 ESC 로 안 닫혔거나 메뉴가 같이 열렸다");
            Assert.IsTrue(invEsc, "인벤이 ESC 로 안 닫혔거나 메뉴가 같이 열렸다");
            Assert.IsTrue(menuOpened && menuClosed, "메뉴 토글이 안 된다");
        }

        [UnityTest]
        public IEnumerator 겹쳐_열리지_않으므로_어느_순서로_닫아도_얼지_않는다()
        {
            var sb = new StringBuilder("[검증] 모달 여닫기 순서" + System.Environment.NewLine);

            // 1) 설치물 UI 를 연 채 메뉴를 직접 Open — 거부되어야 하고, 설치물을 닫으면 풀린다
            Interactor.SetMachineOpen(true, new Inventory(Inventory.MinecartSlotCount), "상자"); yield return null;
            bootstrap.Pause.Open(); yield return null;
            sb.AppendLine($"        설치물 열고 메뉴 Open: {GateState()}");
            bool pauseRefused = !bootstrap.Pause.IsOpen;
            AssertGate("설치물+메뉴 시도", blocked: true, paused: false);
            Interactor.SetMachineOpen(false, null); yield return null;
            AssertGate("설치물 닫음", blocked: false, paused: false);

            // 2) 메뉴를 연 채 인벤·수레·설치물을 열어도 전부 거부, 메뉴를 닫으면 풀린다 (시계 포함)
            bootstrap.Pause.Open(); yield return null;
            Interactor.SetInventoryOpen(true);
            Interactor.SetCartOpen(true);
            Interactor.SetMachineOpen(true, new Inventory(Inventory.MinecartSlotCount), "상자");
            yield return null;
            sb.AppendLine($"        메뉴 열고 인벤·수레·설치물 시도: {GateState()}");
            bool othersRefused = !bootstrap.InventoryPanel.IsOpen && !bootstrap.CartView.IsOpen && !bootstrap.MachineView.IsOpen;
            AssertGate("메뉴+시도", blocked: true, paused: true);
            bootstrap.Pause.Close(); yield return null;
            AssertGate("메뉴 닫음", blocked: false, paused: false);

            // 3) 닫힌 것을 또 닫아도 결과가 같다 (카운터가 아니다)
            Interactor.SetInventoryOpen(true); yield return null;
            Interactor.SetCartOpen(false);
            Interactor.SetShopOpen(false);
            Interactor.SetMachineOpen(false, null);
            yield return null;
            sb.AppendLine($"        인벤 열고 닫힌 것들을 또 닫음: {GateState()}");
            AssertGate("인벤 유지", blocked: true, paused: false);
            Interactor.SetInventoryOpen(false);
            Interactor.SetInventoryOpen(false);
            yield return null;
            AssertGate("인벤 두 번 닫음", blocked: false, paused: false);
            Debug.Log(sb.ToString());

            Assert.IsTrue(pauseRefused, "설치물 UI 위에 메뉴가 열렸다");
            Assert.IsTrue(othersRefused, "메뉴 위에 다른 모달이 열렸다");
        }

        // ── 2c 레버 · 하역장 UI ─────────────────────────────────────────────

        /// <summary>깊이 6 에 레일 3칸 + 레버 + 하역장을 놓는다 (레버는 남쪽 끝 옆, 하역장은 북쪽 끝 옆).</summary>
        (Lever lever, Dock dock) BuildStations()
        {
            var world = bootstrap.World;
            var yard = bootstrap.Yard;
            int y = ProjectMine.Voxel.WorldSettings.YOfDepth(6);
            var cells = new[] { new Vector3Int(20, y, 20), new Vector3Int(20, y, 21), new Vector3Int(20, y, 22) };
            var leverCell = new Vector3Int(21, y, 20);
            var dockCell = new Vector3Int(21, y, 22);
            foreach (var c in cells) { world.SetBlock(c, ProjectMine.Voxel.BlockType.Air); world.SetBlock(c + Vector3Int.up, ProjectMine.Voxel.BlockType.Air); }
            foreach (var c in new[] { leverCell, dockCell }) { world.SetBlock(c, ProjectMine.Voxel.BlockType.Air); world.SetBlock(c + Vector3Int.up, ProjectMine.Voxel.BlockType.Air); }
            world.FlushDirtyChunks();
            foreach (var c in cells) Assert.IsTrue(yard.Rails.Place(c, RailKind.Flat, Facing.North), $"무대: 레일 {c}");
            Inv.Add(ItemType.Lever, 1); Inv.Add(ItemType.Dock, 1);
            var lever = yard.InstallLever(leverCell, Facing.West);
            var dock = yard.InstallDock(dockCell, Facing.West, DockMode.Unload);
            Assert.IsNotNull(lever, "무대: 레버"); Assert.IsNotNull(dock, "무대: 하역장");
            return (lever, dock);
        }

        [UnityTest]
        public IEnumerator 레버와_하역장_UI도_모달_배타를_따른다_E_ESC로_닫히고_메뉴_인벤_위에선_안_열린다()
        {
            var sb = new StringBuilder("[검증] 레버·하역장 UI 모달 규칙" + System.Environment.NewLine);
            var (lever, dock) = BuildStations();
            var pause = bootstrap.Pause;

            // 열림 → 게이트 막힘, 상태 문구
            Interactor.SetLeverOpen(lever); yield return null;
            sb.AppendLine($"        레버 열림: {GateState()}");
            sb.AppendLine($"        레버 상태: \"{bootstrap.LeverView.StatusText}\"");
            bool leverOpened = bootstrap.LeverView.IsOpen;
            string leverStatus = bootstrap.LeverView.StatusText;
            AssertGate("레버 열림", blocked: true, paused: false);
            // 레버 위에서 TAB — 인벤은 안 열린다. E 는 레버를 닫는다
            Interactor.ToggleInventory(); yield return null;
            bool invRefusedOverLever = !bootstrap.InventoryPanel.IsOpen && bootstrap.LeverView.IsOpen;
            Interactor.HandleInteract(); yield return null;
            bool leverClosedByE = !bootstrap.LeverView.IsOpen;
            sb.AppendLine($"        레버 위 TAB: 인벤={bootstrap.InventoryPanel.IsOpen} / E → 레버={bootstrap.LeverView.IsOpen} | {GateState()}");
            AssertGate("레버 E 닫음", blocked: false, paused: false);

            // 하역장: ESC 로 닫힌다 (메뉴는 안 열린다)
            Interactor.SetDockOpen(dock); yield return null;
            bool dockOpened = bootstrap.DockView.IsOpen;
            sb.AppendLine($"        하역장 열림: {GateState()}");
            AssertGate("하역장 열림", blocked: true, paused: false);
            pause.HandleEscape(); yield return null;
            bool dockClosedByEsc = !bootstrap.DockView.IsOpen && !pause.IsOpen;
            sb.AppendLine($"        하역장 ESC: 하역장={bootstrap.DockView.IsOpen} 메뉴={pause.IsOpen}");
            AssertGate("하역장 ESC 닫음", blocked: false, paused: false);

            // 레버: ESC 로 닫힌다
            Interactor.SetLeverOpen(lever); yield return null;
            pause.HandleEscape(); yield return null;
            bool leverClosedByEsc = !bootstrap.LeverView.IsOpen && !pause.IsOpen;
            AssertGate("레버 ESC 닫음", blocked: false, paused: false);

            // 메뉴·인벤 위에서는 안 열린다
            pause.Open(); yield return null;
            Interactor.SetLeverOpen(lever); Interactor.SetDockOpen(dock); yield return null;
            bool refusedOverMenu = !bootstrap.LeverView.IsOpen && !bootstrap.DockView.IsOpen && pause.IsOpen;
            sb.AppendLine($"        메뉴 위 시도: {GateState()}");
            AssertGate("메뉴+시도", blocked: true, paused: true);
            pause.Close(); yield return null;
            Interactor.SetInventoryOpen(true); yield return null;
            Interactor.SetLeverOpen(lever); yield return null;
            bool refusedOverInv = !bootstrap.LeverView.IsOpen && bootstrap.InventoryPanel.IsOpen;
            Interactor.SetInventoryOpen(false); yield return null;
            AssertGate("전부 닫음", blocked: false, paused: false);
            Debug.Log(sb.ToString());

            Assert.IsTrue(leverOpened && dockOpened, "레버·하역장 UI 가 안 열렸다");
            Assert.IsTrue(invRefusedOverLever, "레버 위에 인벤이 열렸다");
            Assert.IsTrue(leverClosedByE, "레버 UI 가 E 로 안 닫혔다");
            Assert.IsTrue(dockClosedByEsc && leverClosedByEsc, "ESC 로 안 닫혔거나 메뉴가 같이 열렸다");
            Assert.IsTrue(refusedOverMenu && refusedOverInv, "메뉴·인벤 위에 레버/하역장 UI 가 열렸다");
            StringAssert.Contains("레일 3칸", leverStatus);
        }

        [UnityTest]
        public IEnumerator 타고_가는_동안_TAB_ESC를_열고_닫아도_탑승이_유지되고_굴착은_막힌다()
        {
            var (lever, dock) = BuildStations();
            var yard = bootstrap.Yard;
            var player = bootstrap.PlayerController;
            var cart = bootstrap.Cart;
            // 수레를 레버 끝 레일 칸에 설치(인벤 → 레일), 플레이어를 그 옆에 (CC 는 껐다 켜야 위치가 먹는다)
            int y = ProjectMine.Voxel.WorldSettings.YOfDepth(6);
            Inv.Add(ItemType.Minecart, 1);
            Assert.IsTrue(yard.InstallCart(new Vector3Int(20, y, 20)), "무대: 수레 설치");
            var pcc = player.GetComponent<CharacterController>();
            pcc.enabled = false; player.transform.position = new Vector3(20.5f, y, 21.5f); pcc.enabled = true;
            Physics.SyncTransforms();
            cart.ApplyCollisionIgnore();   // CC 를 토글하면 충돌 무시가 풀린다
            yield return null;

            Assert.IsTrue(Interactor.PullLever(lever, true, out string why), why);
            bool ridingStart = player.IsRiding;
            bool minerLocked = bootstrap.Miner.InputLocked != null && bootstrap.Miner.InputLocked();
            yard.Step(1f / 60f);
            Interactor.ToggleInventory(); yield return null;
            bool ridingWithInv = player.IsRiding; string invState = GateState();
            Interactor.ToggleInventory(); yield return null;
            bootstrap.Pause.HandleEscape(); yield return null;
            bool ridingWithMenu = player.IsRiding; string menuState = GateState();
            bootstrap.Pause.HandleEscape(); yield return null;
            int n = 0;
            while (cart.IsTraveling && n++ < 600) yard.Step(1f / 60f);
            bool ridingEnd = player.IsRiding;
            bool minerFree = !(bootstrap.Miner.InputLocked != null && bootstrap.Miner.InputLocked());

            Debug.Log($"[검증] 탑승 중 모달\n" +
                      $"        출발 직후 탑승={ridingStart} 굴착 잠금={minerLocked}\n" +
                      $"        TAB 열림: 탑승={ridingWithInv} | {invState}\n" +
                      $"        ESC 메뉴: 탑승={ridingWithMenu} | {menuState}\n" +
                      $"        도착({n}프레임): 탑승={ridingEnd} 굴착 잠금 해제={minerFree} | {GateState()}");

            Assert.IsTrue(ridingStart && minerLocked);
            Assert.IsTrue(ridingWithInv && ridingWithMenu, "모달을 여닫았더니 탑승이 풀렸다");
            Assert.IsFalse(ridingEnd); Assert.IsTrue(minerFree);
            AssertGate("도착 뒤", blocked: false, paused: false);
        }
    }
}
