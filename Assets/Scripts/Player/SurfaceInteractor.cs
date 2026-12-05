using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectMine.Player
{
    /// <summary>
    /// 지상 상호작용 묶음: 상점 열기(E), 사금 홀드 진행 표시, 기한 만료 판정.
    ///
    /// 상점이 열려 있는 동안에는 커서를 풀고 굴착/시점 조작을 막는다.
    /// 안 그러면 버튼을 누를 수 없다.
    /// </summary>
    public class SurfaceInteractor : MonoBehaviour
    {
        [Tooltip("이 거리 안에서 E 를 누르면 상점이 열린다.")]
        public float shopRange = 6f;

        public Vector3 ShopDoor { get; set; }

        public FirstPersonController controller;
        public PlayerMiner miner;
        public GoldPanning panning;
        public ShopView shopView;
        public HudView hud;
        public GameClock clock;
        public Finances finances;

        [Header("광산수레")]
        public Minecart cart;
        public StorageView cartView;

        [Header("2a 설치물")]
        public MachineYard yard;
        public StorageView machineView;
        public VoxelWorld world;

        [Header("차량")]
        /// <summary>
        /// 차량 야드 (GameBootstrap 이 넣는다). Q 설치 · X 철거 · F 탑승/하차 · E 인벤 · 운전 입력이 전부 이걸 거친다 — 수레 분기는 안 건드리고 **병렬 경로**로 둔다
        /// (수레 API 를 쓰는 테스트가 약 270곳이다). 평탄화가 차량 캡슐과 겹치는 자리를 거부하게 하는 데도 쓴다(<see cref="FlattenContextNow"/>).
        /// </summary>
        public VehicleYard vehicles;

        readonly System.Collections.Generic.List<PlayerCapsule> vehicleCapsules = new System.Collections.Generic.List<PlayerCapsule>(VehicleSpec.KindCount);

        /// <summary>인벤 뷰(<see cref="machineView"/>)가 지금 보여 주는 차량 (뷰가 닫혔으면 null). 철거·하차가 이 뷰를 같이 닫는다.</summary>
        public Vehicle OpenVehicle => machineView != null && machineView.IsOpen ? openVehicle : null;

        Vehicle openVehicle;

        [Header("2c 레일")]
        /// <summary>입구 경사로 조준(콜라이더 하나에만 레이캐스트)에 쓴다. GameBootstrap 이 넣어준다.</summary>
        public SurfaceWorld surface;
        public LeverView leverView;
        public DockView dockView;

        [Header("2d-1 자동 판매기 / 정밀 컨베이어")]
        /// <summary>판매기는 DockView 와 똑같이 "제목 + 상태 한 줄 + 닫기" 뿐이라 같은 뷰 클래스를 다른 인스턴스로 쓴다.</summary>
        public DockView vendorView;
        public PrecisionConveyorView precisionView;

        [Header("2d-2 용광로 / 주조기 / 조합기")]
        /// <summary>셋 다 "제목 + 상태(여러 줄) + 닫기" 뿐인 읽기 전용 창이라 DockView 를 그대로 다른 인스턴스로 쓴다.</summary>
        public DockView furnaceView;
        public DockView casterView;
        public DockView combinerView;

        [Header("2e-2 후속 언로더")]
        /// <summary>
        /// 언로더의 지정 창. **정밀 컨베이어의 지정 창(PrecisionConveyorView)을 그대로 재사용**한다 — 종류를 하나 고르거나 해제하는
        /// 같은 모양이라 제목·해제 문구·상태 줄 수만 바꾼 다른 인스턴스다(GameBootstrap 이 Configure 한다).
        /// </summary>
        public PrecisionConveyorView unloaderView;

        /// <summary>진단용 누계. 레일 홀드가 실제로 반복됐는지 테스트가 센다.</summary>
        public int placedRails;
        public int removedRails;

        Lever openLever;
        Dock openDock;
        Vendor openVendor;
        Vector3Int openPrecisionCell;
        Furnace openFurnace;
        Caster openCaster;
        Combiner openCombiner;
        Unloader openUnloader;

        /// <summary>설치물 UI 가 열릴 때 플레이어 쪽 인벤으로 쓴다.</summary>
        public Inventory playerInventory;

        [Tooltip("이 거리 안의 설치물을 열거나 철거한다.")]
        public float placeableRange = 3f;

        [Header("인벤토리 (TAB)")]
        public InventoryPanelView inventoryPanel;

        /// <summary>지금 무엇을 설치할지. 화면 하단 핫바가 유일한 원천이다.</summary>
        public Hotbar hotbar;

        /// <summary>설치 미리보기. MachineYard 가 그린다.</summary>
        public PlacementGhost ghost;

        /// <summary>커서·조작 소유권. 모달이 열리고 닫힐 때마다 Refresh 를 부른다.</summary>
        public UiGate gate;

        bool termNotified;

        /// <summary>상점 문 앞에 있는가.</summary>
        public bool NearShop
        {
            get
            {
                Vector3 flat = transform.position - ShopDoor;
                flat.y = 0f;
                return flat.sqrMagnitude <= shopRange * shopRange;
            }
        }

        void Update()
        {
            CheckLoanTerm();

            var keyboard = Keyboard.current;
            bool ePressed = keyboard != null && keyboard.eKey.wasPressedThisFrame;
            bool fPressed = keyboard != null && keyboard.fKey.wasPressedThisFrame;

            EnsureRideConsistent();   // 탄 차량이 사라졌으면(불러오기·낙하) 탑승 상태가 고착되지 않게 푼다

            // ESC 는 PauseMenuController 가 전부 처리한다 (상점이 열려 있으면 그쪽에서 SetShopOpen(false) 를 부른다).
            // 여기서도 ESC 를 보면 스크립트 실행 순서에 따라 상점이 닫히고 같은 프레임에 메뉴가 열린다.
            if (ePressed) HandleInteract();
            // F 는 레버를 거치지 않는 수레·차량 탑승·하차 전용이다 — 타고 있든 아니든, 리딩 분기보다 먼저 처리해서
            // 같은 프레임에 탄 뒤 바로 W/S 가 먹게 한다(아래 riding 분기가 이어서 돈다).
            if (fPressed) HandleRideToggle();
            if (keyboard != null && keyboard.tabKey.wasPressedThisFrame) ToggleInventory();

            // 차량 운전 입력 — 모달·ESC 메뉴가 열려 있으면 0 이다(아래 ModalOpen 분기가 return 하기 **전에** 와야 한다: 조향이 얼어붙은 채 계속 달리면 안 된다).
            if (RidingVehicle != null)
            {
                UpdateVehicleInput(ReadDriveKeys(keyboard));
                var mouse = Mouse.current;
                bool freeLook = !ModalOpen && Cursor.lockState == CursorLockMode.Locked && mouse != null && mouse.rightButton.isPressed;
                controller.UpdateVehicleLook(freeLook, freeLook ? mouse.delta.ReadValue() : Vector2.zero);
            }

            // 패널이 열려 있으면 게임 쪽 입력은 전부 죽는다.
            // 안 그러면 인벤을 보면서 Q 로 벨트를 깔고 숫자키가 칸을 바꾼다.
            // (E 와 TAB 은 닫기용이라 위에서 먼저 처리했다)
            if (ModalOpen)
            {
                // 모달이 열리면 철거 모드도 같이 풀린다(주의 항목) — 레버 UI 등에서 좌클릭이 철거로 새면 안 된다.
                SetDemolitionMode(false);
                if (ghost != null) ghost.Hide();
                // 미너가 꺼져 조준이 갱신되지 않으므로 열기 직전 안내("철 곡괭이 필요")가 그대로 남고,
                // 홀드 안내("E 를 눌러 상점 열기")는 지금 E 가 닫기 키라 거짓말이다. TAB 인벤 패널이
                // 화면 아래쪽(핫바 위)에 붙어 둘 다 패널 뒤로 비쳐 보이므로 모달이 열린 동안은 감춘다.
                HideWorldPrompts();
                // 쥔 채로 패널을 열었다 닫으면 그 사이 시선이 어디로 갔는지 모른다 — 홀드 사슬을 끊는다.
                EndFlattenInput();
                return;
            }

            // Q/X 는 눌린 순간과 누르고 있는 동안이 하는 일이 다르다.
            // **홀드는 컨베이어에만 먹는다.** 추출기·상자까지 홀드로 열어 두면
            // Q 를 1초만 누르면 상자 60개가 발 앞에 쏟아지고, X 는 옆에 있던 추출기를 순식간에 걷어 간다
            // (내용물은 이제 인벤으로 돌아오지만 되돌리기 번거롭다). 한 번에 하나씩만.

            // 타는 동안은 설치·철거를 하지 않는다 (SPEC 14장). 시선·E·TAB 은 살아 있다.
            // W/S 는 산다 — 레일 위에서 직접 몬다(수동 조향). Minecart.TickTravel 이 매 프레임 이 값을 읽는다.
            bool riding = controller != null && controller.IsRiding;
            if (riding)
            {
                // 고스트·"설치 (Q)" 안내가 그대로 따라다니면 Q 가 죽은 것과 어긋난다 — 모달이 열린 때와 같이 감춘다.
                EndFlattenInput();
                SetDemolitionMode(false);
                if (ghost != null) ghost.Hide();
                if (hud != null) hud.HideHold();

                var drivenVehicle = RidingVehicle;
                if (drivenVehicle != null)
                {
                    // 차량: 입력은 위에서 이미 Vehicle.Input 에 넣었다. 안내는 W/A/S/D(수레는 W/S 만 쓴다 — 그 문구는 그대로다).
                    // 방금 낸 사유(낙하 구제 등)는 붙잡아 둔 시간 동안 상시 운전 안내가 덮지 않는다 — 덮으면 사용자는 아무 이유도 못 읽는다.
                    // (탑승을 시작할 때 낡은 사유는 지운다: BeginVehicleRide)
                    bool noticeHeld = explicitNoticeFrame == Time.frameCount || Time.unscaledTime < explicitNoticeUntil;
                    if (hud != null && !noticeHeld) hud.ShowBlocker(VehicleDriveHelp(drivenVehicle));
                }
                else
                {
                    explicitNoticeUntil = -1f;
                    if (cart != null)
                    {
                        float steer = 0f;
                        if (keyboard != null)
                        {
                            if (keyboard.wKey.isPressed) steer += 1f;
                            if (keyboard.sKey.isPressed) steer -= 1f;
                        }
                        cart.ManualSteer = steer;
                    }
                    if (hud != null) hud.ShowBlocker("[W/S] 운전");
                }

                HandleMouseWheel();
                UpdateCrosshair();
                return;
            }

            if (keyboard != null && keyboard.xKey.wasPressedThisFrame) ToggleDemolitionMode();
            var placementMouse = Mouse.current;
            if (FlattenSelected)
            {
                if (DemolitionMode || placementMouse == null || !placementMouse.rightButton.isPressed) EndFlattenInput();
                else if (placementMouse.rightButton.wasPressedThisFrame)
                {
                    flattenInputHeld = true;
                    HandleFlatten();
                }
                else if (flattenInputHeld) HandleContinuousFlatten();
            }
            else
            {
                if (flattenInputHeld) EndFlattenInput();
                if (keyboard != null && keyboard.qKey.wasPressedThisFrame) HandlePlace();
                else if (keyboard != null && !DemolitionMode && keyboard.qKey.isPressed) HandleContinuousPlace();
                else ReleasePlaceHold();
            }
            if (keyboard != null)
            {
                if (!DemolitionMode && keyboard.rKey.wasPressedThisFrame) HandleRotate();
                HandleHotbarKeys(keyboard);
            }

            if (DemolitionMode && placementMouse != null)
            {
                bool shiftHeld = keyboard != null && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
                if (shiftHeld) HandleDemolitionSweep();
                if (placementMouse.leftButton.wasPressedThisFrame) HandleDemolitionClick();
                if (placementMouse.rightButton.wasPressedThisFrame) HandleDemolitionCancel();
            }

            HandleMouseWheel();

            UpdateHoldBar();
            UpdateBlockerNotice();
            UpdateCrosshair();
            if (DemolitionMode) { TickPendingRemovals(); UpdateDemolitionHighlight(); } else UpdateGhost();
        }

        /// <summary>
        /// 조준 대상(굴착 블록이든 설치 칸이든)이 있는가. 크로스헤어 농도와 설치 안내가 같은 정의를 쓴다 —
        /// 굴착·설치가 같은 레이를 쓰므로 판정도 하나다: TryGetAimCell 이 참이면 무언가를 보고 있다.
        /// </summary>
        public bool HasAimTarget => (miner != null && miner.HasTarget) || TryGetAimCell(out _);

        /// <summary>크로스헤어 농도. 조준 대상이 있으면 진하고, 없으면 옅다.</summary>
        public void UpdateCrosshair()
        {
            if (hud == null) return;
            hud.SetCrosshairAimed(HasAimTarget);
        }

        /// <summary>
        /// 조준한 블록이 파괴 불가면 이유를 화면에 띄운다. 조준을 풀면 사라진다.
        ///
        /// 모달이 열려 있으면(상점/수레/설치물/인벤/일시정지) 조준 자체가 갱신되지 않으므로 남아 있던 안내를
        /// 지운다. 안 그러면 상점 화면 위에 "철 곡괭이 필요" 가 떠 있는다. 미너가 꺼진 것만으로는 지우지 않는다 —
        /// 게임에선 모달과 같은 뜻이지만 테스트 리그는 미너를 끄고 조준을 직접 돌리므로, 그때도 누른 사유는 남아야 한다.
        /// </summary>
        public void UpdateBlockerNotice()
        {
            if (hud == null) return;
            // Q/X 를 누른 프레임의 사유("바닥을 조준해야 한다", "인벤이 가득 차서 회수할 수 없다")는 이 프레임만은
            // 상시 안내가 덮어쓰지 않는다 — 같은 프레임에 덮이면 테스트도 사람도 그 사유를 읽을 수 없다.
            if (explicitNoticeFrame == Time.frameCount) return;

            // 상시 힌트 위에 붙잡아 두는 사유(하차 직후 · 낙하 구제) — 모달이 열리면 위에서 말한 것처럼 지워진다(HideWorldPrompts).
            if (!ModalOpen && Time.unscaledTime < noticeOverHintsUntil) return;

            // 철거 모드는 무엇보다 먼저다 — Q 도 굴착도 죽어 있으니 설치 안내·파괴 불가 사유를 보여줘 봐야 거짓말이다.
            // 방금 좌클릭한 결과("3개 철거") 는 explicitNoticeUntil 동안 그대로 남는다 — 다른 안내와 같은 규칙이다.
            if (DemolitionMode)
            {
                if (Time.unscaledTime < explicitNoticeUntil) return;
                ShowStanding(DemolitionStatus());
                return;
            }

            // 설치물을 들고 있으면 "지금 여기 놓을 수 있는가" 가 조준 안내보다 급하다.
            // 설치는 조준 칸에 하므로 암반을 조준하고 있어도 그 위에 놓는 안내가 맞다.
            string hint = PlacementHint();
            if (hint != null) { ShowStanding(hint); return; }

            if (ModalOpen) { hud.HideBlocker(); explicitNoticeUntil = -1f; return; }   // 모달 위에는 아무 안내도, 붙잡아 둔 사유도 없다

            // E 상호작용 힌트("[E] 추출기")가 굴착 차단 사유보다 먼저다. 추출기·상자 등이 서 있는 칸의 밑·옆 블록은
            // 거의 항상 굴착 불가(광맥이거나 티어 부족)인데, HandleInteract 는 그 블록 상태를 전혀 안 본다 — 그런데
            // 여기서 굴착 사유를 먼저 보여주면 눌러서 실제로 열리는 E 는 영영 화면에 안 뜬다. "곡괭이 필요" 앞에서
            // 정작 E 를 누르면 추출기가 열리는 모순이 그래서 생겼다.
            string interact = InteractHint();
            if (interact != null) { ShowStanding(interact); return; }

            if (miner == null || !miner.enabled || !miner.HasTarget || miner.TargetBreakable)
            {
                // 누른 사유는 noticeHoldSeconds 동안 남는다 — 상시 안내가 할 말이 없을 때만. 1프레임(16ms) 뒤에 지우면
                // 하늘을 보고 Q, 빈 칸으로 Q, 가득 찬 인벤으로 상자에 X 를 눌렀을 때의 이유를 아무도 못 읽는다.
                if (Time.unscaledTime < explicitNoticeUntil) return;
                hud.HideBlocker();
                return;
            }

            // 광맥은 MiningBlockerText 가 사유를 낸다(파괴 불가 사유 중 하나) — 여기서 따로 안 만든다.
            ShowStanding(MiningBlockerText.Of(miner.Blocker, miner.TargetType));
        }

        /// <summary>
        /// 화면에 늘 뜨는 "[E] 무엇" 안내 — 지금 E 를 누르면 실제로 열릴 것과 **정확히 같은 우선순위**로 고른다
        /// (HandleInteract 를 그대로 따라간다. 거짓 힌트를 보이면 안 된다). 아무것도 못 열면(예: 수레가 달리는 중)
        /// 안내도 없다 — 눌러도 거절만 당할 힌트보다는 없는 쪽이 낫다.
        /// </summary>
        public string InteractHint()
        {
            if (yard == null) return null;

            // 2c: 조준선이 지나는 레버·하역장이 가장 먼저다 (HandleInteract 와 같은 순서).
            if (TryGetAimStation(out var aimLever, out var aimDock))
                return aimLever != null ? "[E] 레버" : $"[E] {DockDisplayName(aimDock)}";

            // 2d-1: 조준한 벨트가 정밀 컨베이어면 (HandleInteract 와 같은 순서).
            if (TryGetAimPrecisionConveyor(out _)) return "[E] 정밀 컨베이어";

            // 2d-1: 조준한 판매기 (HandleInteract 와 같은 순서 — 수레 3m 판정보다 먼저다).
            if (TryGetAimVendor(out _)) return "[E] 판매기";

            // 2d-2: 조준한 용광로·주조기·조합기 — 판매기와 같은 자리(수레 3m 판정보다 먼저다). 셋 다
            // 다른 설치물과 면으로 맞닿아 있는 것이 정상 배치라 판매기가 겪은 것과 같은 함정을 피해야 한다.
            if (TryGetAimFurnace(out _)) return "[E] 용광로";
            if (TryGetAimCaster(out _)) return "[E] 주조기";
            if (TryGetAimCombiner(out _)) return "[E] 조합기";

            // 2e-2 후속: 조준선이 지나는 언로더 — 같은 이유로 수레·상점보다 먼저다(하역장·적재장 옆에 놓는 물건이라).
            if (TryGetAimUnloader(out _)) return "[E] 언로더";

            if (NearShop) return "[E] 상점";

            // F(탑승)는 3m 안이거나 조준 중이면 뜬다 — E(수레·차량 인벤)보다 범위가 넓다(조준은 사거리까지).
            // 둘 다 뜨는 자리(3m 안)에선 같이 보여준다 — F 를 누르면 실제로 탈 수 있어야 하는 힌트다.
            // 수레와 차량 중 무엇을 가리키는지는 **F·E 가 실제로 고르는 함수와 같은 것**(PickRideTarget)이 정한다 — 힌트가 거짓말하지 않게.
            var rideTarget = PickRideTarget(out var rideVehicle, out _);
            if (rideTarget == RideTarget.Vehicle)
            {
                if (!rideVehicle.InRange(transform.position) || rideVehicle.IsMoving) return VehicleRideOnlyHint;   // E 는 3m 안이고 서 있을 때만 먹는다
                return VehicleInteractHints[(int)rideVehicle.Kind];
            }
            bool cartPlaced = yard.CartPlaced && cart != null;
            bool cartNear = cartPlaced && cart.InRange(transform.position);
            if (rideTarget == RideTarget.Cart)
                return cart.IsTraveling ? null : cartNear ? "[E] 수레   [F] 탑승" : "[F] 탑승";

            var nearest = PickNearbyPlaceable();
            if (nearest is Extractor) return "[E] 추출기";
            if (nearest is StorageBox nearBox) return $"[E] {nearBox.DisplayName}";
            if (nearest is Lever) return "[E] 레버";
            if (nearest is Dock nearDock) return $"[E] {DockDisplayName(nearDock)}";
            if (nearest is Vendor) return "[E] 판매기";
            if (nearest is Unloader) return "[E] 언로더";
            if (nearest is Furnace) return "[E] 용광로";
            if (nearest is Caster) return "[E] 주조기";
            if (nearest is Combiner) return "[E] 조합기";

            // 사금은 E 로 여는 패널이 아니라 홀드다 — "누르면 무엇" 은 같은 자리에서 알려주고,
            // 진행률(홀드 바)은 따로다(UpdateHoldBar). 이미 진행 중이면 여기서 또 말하지 않는다.
            if (panning != null && panning.InRange && !panning.Blocked && panning.Progress01 <= 0f)
                return "[E] 사금 (홀드)";

            return null;
        }

        static string DockDisplayName(Dock d) => ItemDatabase.DisplayName(ItemDatabase.ItemOf(d.Mode));

        /// <summary>상시 안내가 할 말이 생기면 그것이 누른 사유를 대신한다 — 붙잡아 둘 이유가 없어진다.</summary>
        void ShowStanding(string text)
        {
            hud.ShowBlocker(text);
            explicitNoticeUntil = -1f;
        }

        /// <summary>
        /// 어떤 모달이든 열려 있는가. 게임 쪽 입력(Q/X/R/숫자키/휠·E 로 열기·TAB)을 죽이는 판정.
        /// UiGate 에 등록된 모달 전부 — **ESC 메뉴 포함** — 를 본다. 예전엔 여기 네 개를 따로 나열해
        /// 메뉴가 열린 채 Q 로 설치가 되고 TAB 으로 인벤이 메뉴 아래에 열렸다. 2c 에서 새 모달을 만들면
        /// Gate.Register 한 줄로 여기까지 같이 막힌다. 게이트가 없는 리그에서만 예전 목록을 쓴다.
        /// </summary>
        public bool ModalOpen =>
            gate != null ? gate.AnyOpen
            : (shopView != null && shopView.IsOpen)
              || (cartView != null && cartView.IsOpen)
              || (machineView != null && machineView.IsOpen)
              || (inventoryPanel != null && inventoryPanel.IsOpen);

        static readonly UnityEngine.InputSystem.Key[] HotbarKeys =
        {
            UnityEngine.InputSystem.Key.Digit1, UnityEngine.InputSystem.Key.Digit2,
            UnityEngine.InputSystem.Key.Digit3, UnityEngine.InputSystem.Key.Digit4,
            UnityEngine.InputSystem.Key.Digit5, UnityEngine.InputSystem.Key.Digit6,
            UnityEngine.InputSystem.Key.Digit7, UnityEngine.InputSystem.Key.Digit8,
            UnityEngine.InputSystem.Key.Digit9,
        };

        /// <summary>숫자키 1~9. R 순환을 대체한다 — 무엇이 골라졌는지 화면에 늘 보이고 바로 고를 수 있다.</summary>
        void HandleHotbarKeys(UnityEngine.InputSystem.Keyboard keyboard)
        {
            for (int i = 0; i < HotbarKeys.Length; i++)
                if (keyboard[HotbarKeys[i]].wasPressedThisFrame) { SelectHotbar(i); return; }
        }

        /// <summary>마우스 휠. 손을 숫자열로 옮기지 않고 옆 칸으로 넘어갈 수 있다.</summary>
        void HandleMouseWheel()
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null) return;

            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) < 0.01f) return;
            int direction = scroll > 0f ? -1 : 1;
            var vehicle = RidingVehicle;
            if (vehicle != null)
            {
                float distance = vehicles.CameraDistance(vehicle.Kind) + direction * VehicleSpec.CameraWheelStep;
                bool firstPerson = direction < 0 && distance <= VehicleSpec.CameraDistances(vehicle.Kind).Min;
                controller.SetVehicleCameraDistance(vehicles.SetCameraDistance(vehicle.Kind, distance, firstPerson), firstPerson);
                vehicle.HideDriverFromRideCamera(controller.RideCameraHidesDriver);
                return;
            }
            StepHotbar(direction);   // 위로 굴리면 왼쪽 칸
        }

        /// <summary>
        /// 옆 칸으로 한 칸 이동(휠). 테스트가 입력 없이 부를 수 있게 분리해 뒀다.
        /// 핫바에서 무엇을 고르는 것은 철거 모드를 자동으로 끈다(주의 항목).
        /// </summary>
        public void StepHotbar(int direction)
        {
            if (hotbar == null) return;
            SetDemolitionMode(false);
            bool wasFlatten = FlattenSelected;
            if (hotbar.Step(direction) && (wasFlatten || FlattenSelected)) EndFlattenInput();
        }

        /// <summary>
        /// 숫자키. 테스트가 키보드 없이 부를 수 있게 입력에서 분리해 뒀다.
        /// **이미 고른 칸의 키를 다시 누르면 해제**돼 맨손이 된다(SPEC 13장) — 휠(<see cref="StepHotbar"/>)은 해제하지 않는다.
        /// 핫바에서 무엇을 고르는 것은 철거 모드를 자동으로 끈다(주의 항목) — 다른 행동을 시작한 것이다.
        /// </summary>
        public bool SelectHotbar(int index)
        {
            if (hotbar == null) return false;
            SetDemolitionMode(false);
            bool wasFlatten = FlattenSelected;
            bool changed = hotbar.Toggle(index);
            if (changed && (wasFlatten || FlattenSelected)) EndFlattenInput();
            return changed;
        }

        /// <summary>
        /// Q/X 가 띄우는 사유. 같은 프레임의 UpdateBlockerNotice 가 덮어쓰지 않도록 프레임을 기억하고,
        /// 상시 안내가 할 말이 없는 동안은 <see cref="noticeHoldSeconds"/> 만큼 남겨 둔다 (다른 안내가 생기면 그것이 대신한다).
        /// </summary>
        void Notice(string message, bool overHints = false)
        {
            if (hud == null) return;
            hud.ShowBlocker(message);
            explicitNoticeFrame = Time.frameCount;
            explicitNoticeUntil = Time.unscaledTime + noticeHoldSeconds;
            noticeOverHintsUntil = overHints ? explicitNoticeUntil : -1f;
        }

        internal void ShowMiningToolRequired() => Notice("핫바에서 곡괭이 또는 드릴을 고르면 캘 수 있다", overHints: true);

        [Tooltip("Q/X 를 눌렀을 때의 거부 사유를 상시 안내가 지우지 않고 남겨 두는 시간(초). 다른 안내가 생기면 그것이 대신한다.")]
        public float noticeHoldSeconds = 1.5f;

        int explicitNoticeFrame = -1;
        float explicitNoticeUntil = -1f;

        /// <summary>
        /// 이 시각까지는 **상시 힌트("[E] ATV   [F] 탑승" 등)도 사유를 덮지 못한다**. 보통 사유는 상시 안내가 할 말이 생기면 그것에 자리를 내주는데(<see cref="ShowStanding"/>),
        /// 하차 직후(좁아서 차 안에 내렸다)·낙하 구제(월드 밖으로 떨어져 되돌렸다)는 차 곁이라 곧바로 차량 힌트가 떠서 사유가 1프레임 만에 사라진다 — 이 둘만 힌트 위에 붙잡아 둔다.
        /// </summary>
        float noticeOverHintsUntil = -1f;

        /// <summary>
        /// 설치물을 들고 있을 때 조준 칸이 쓸 수 있는 자리인지, 어느 방향으로 놓이는지 알려준다.
        /// </summary>
        public string PlacementHint()
        {
            if (!TryGetPlan(out var plan)) return null;
            // 놓일 칸이 없고 조준 대상도 없으면(하늘·사거리 밖) 안내도 없다 — 고스트·크로스헤어와 같은 판정.
            // 예전엔 "바닥을 조준해야 한다 (5m 안)" 가 하늘을 보는 내내 떠 있었다. Q 를 눌렀을 때의 이유(HandlePlace)는 그대로다.
            if (!plan.HasCell && !HasAimTarget) return null;

            string what = plan.Pick.DisplayName;
            if (plan.Pick.Kind == PlaceableKind.Conveyor)
            {
                what += $" ({plan.Facing.DisplayName()}";
                what += (ConveyorKind)plan.Pick.Variant == ConveyorKind.Vertical
                        ? plan.LiftUp ? " 올림)" : " 내림)"
                        : ")";
            }
            else if (plan.Pick.Kind == PlaceableKind.Rail && (RailKind)plan.Pick.Variant == RailKind.Ramp)
            {
                what += $" ({plan.Facing.DisplayName()} 오름)";
            }
            else if (plan.Pick.Kind == PlaceableKind.Unloader)
            {
                // 어느 쪽으로 내보내고 몇 개의 저장고에서 꺼내는지를 놓기 전에 글로도 말한다(고스트의 화살표·연결관과 같은 정보).
                int sources = UnloaderShape.IntakeCount(plan.IntakeMask);
                what += sources > 0
                    ? $" ({plan.Facing.DisplayName()}쪽으로 · 저장고 {sources}개에서)"
                    : $" ({plan.Facing.DisplayName()}쪽으로 · 붙은 저장고 없음)";
            }

            if (plan.Stock <= 0) return $"{what} {OutOfStockHint(plan.Pick)}";
            if (!plan.Allowed) return $"{what} — {plan.Reason}";
            if (plan.Pick.Kind == PlaceableKind.Flattener) return FlattenAllowedHint(plan.Flatten);
            return $"[Q] {what}";
        }

        /// <summary>
        /// 핫바 칸이 0 일 때의 사유. 본 격자에 같은 것이 남아 있으면 "핫바 칸이 0개"(TAB 에서 채우면 된다),
        /// 아예 없으면 "재고 없음"(상점에서 사야 한다) — 방법은 화면에 안 적는다(9절, 안내는 사유만).
        /// </summary>
        string OutOfStockHint(in Placeable pick)
        {
            // 수레는 한 대뿐이라 설치돼 있으면 "상점에서 사라" 가 거짓말이다 (상점은 "보유 중" 으로 거부한다) — 걷으라고 안내한다
            if (pick.Kind == PlaceableKind.Minecart && yard != null && yard.CartPlaced) return MachineYard.CartOnlyOneReason;
            // 차량도 같다 — 종류마다 한 대뿐이라 이미 땅에 있으면 "상점에서 사라" 가 거짓말이다
            if (pick.Kind == PlaceableKind.Vehicle && vehicles != null && vehicles.IsPlaced((VehicleKind)pick.Variant)) return VehicleYard.OnlyOneReason;
            var item = ItemDatabase.ItemOf(pick);
            bool elsewhere = playerInventory != null && playerInventory.TotalCount(item) > 0;
            return elsewhere ? "핫바 칸이 0개" : "재고 없음";
        }

        /// <summary>
        /// 지금 Q 를 누르면 일어날 일. 고스트·안내 문구·실제 설치가 **모두 이걸 본다**.
        ///
        /// 문맥이 아니라 **손에 든 것**이 무엇을 놓을지 정한다. 예전에는 광맥을 조준 중이면
        /// 무조건 추출기였고 핫바가 무엇을 가리키든 상관없었다 —
        /// 그러면 "핫바에 든 것이 놓인다" 는 약속을 지킬 수 없다.
        /// </summary>
        public struct PlacePlan
        {
            public Placeable Pick;
            public int Stock;
            public bool Allowed;
            public string Reason;

            /// <summary>놓일 칸이 정해졌는가. 사거리 밖을 조준하면 false 고 고스트도 안 뜬다.</summary>
            public bool HasCell;

            /// <summary>컨베이어·상자가 놓일 칸 — 조준선이 가리키는 칸.</summary>
            public Vector3Int Cell;

            /// <summary>컨베이어가 아이템을 내보낼 방향. 바라보는 쪽 + R 회전.</summary>
            public Facing Facing;
            public bool LiftUp;

            /// <summary>언로더가 이 칸에 놓이면 저장고가 붙는 쪽(비트 k = 절대 방향 k, 앞은 뺀다). 고스트의 연결관·안내가 본다.</summary>
            public int IntakeMask;

            /// <summary>추출기가 붙을 광맥 원점.</summary>
            public Vector3Int VeinOrigin;
            public Voxel.BlockType VeinType;

            /// <summary>
            /// 차량이 놓일 자리 — 조준이 맞힌 점·법선과 방향(시선 yaw, 도). 칸이 아니라 **점**에 놓이므로(<c>VehicleYard.FootFor</c>) <see cref="Cell"/> 만으로는 모자란다.
            /// 구조체 필드라 할당이 없다 (<see cref="TryGetPlan"/> 은 프레임당 2~3번 불린다).
            /// </summary>
            public Vector3 VehiclePoint;
            public Vector3 VehicleNormal;
            public float VehicleYaw;

            /// <summary>조준 점이 어디서 왔는가 (지형 · 지상 평면 · 입구 경사로) — 세 곳 모두 차량을 놓을 수 있다.</summary>
            public AimSource VehicleSource;

            /// <summary>
            /// 평탄화 도구일 때 조준 칸의 계획. **재사용 객체**(<see cref="aimFlattenPlan"/>)라 프레임마다 새로 안 만든다 — 다음 <see cref="TryGetPlan"/> 이 덮어쓰니
            /// 이 계획은 계산한 직후에만 읽는다. 지형이 아닌 곳(지상 평면 · 입구 경사로)을 겨누면 null.
            /// </summary>
            public FlattenPlan Flatten;
        }

        /// <summary>
        /// 지금 Q 를 누르면 일어날 일. 고스트·안내 문구·실제 설치가 **모두 이걸 본다** — 설치 가능 여부와 거부 사유는 설치물 종류마다
        /// 모델(MachineYard·ConveyorNetwork·RailNetwork)의 판정 하나가 정하고(지지는 <see cref="ProjectMine.Voxel.PlacementGround"/>),
        /// 여기서는 조준 칸을 잡아 그 판정을 부를 뿐이라 고스트가 초록인데 Q 가 거부하는 일이 없다.
        /// </summary>
        public bool TryGetPlan(out PlacePlan plan)
        {
            plan = default;
            if (yard == null || hotbar == null) return false;
            if (!hotbar.TryGetPlaceable(out var pick)) return false;

            SyncRotationTo(pick);

            plan.Pick = pick;
            plan.Stock = hotbar.Current.Count;   // 고른 핫바 칸의 개수. 본 격자의 같은 물건은 안 센다
            plan.Facing = FacingNow();
            plan.LiftUp = LiftUpNow();

            switch (pick.Kind)
            {
                case PlaceableKind.Extractor:
                {
                    // 원점은 조준점에서 가장 가까운 고체 표본의 칸으로 찾는다(Extractor.TryFindAimedVein) — 조준 재질(TargetType)을 정하는 표본과 같다.
                    if (!TryGetAimedVein(out var origin, out var type))
                    {
                        plan.Allowed = false;
                        plan.Reason = "광맥을 조준해야 한다";
                        return true;
                    }
                    plan.HasCell = true;
                    plan.VeinOrigin = origin;
                    plan.VeinType = type;
                    plan.Cell = Extractor.CellOf(origin);
                    plan.Allowed = yard.CanInstallExtractor(origin, type, out string why) && plan.Stock > 0;
                    plan.Reason = why;
                    return true;
                }

                case PlaceableKind.Conveyor:
                {
                    var kind = (ConveyorKind)pick.Variant;
                    plan.Facing = FacingFor(kind);

                    if (!TryGetAimCell(out plan.Cell))
                    {
                        plan.Allowed = false;
                        plan.Reason = AimReason;
                        return true;
                    }
                    plan.HasCell = true;
                    bool ok = yard.Conveyors != null && yard.Conveyors.CanPlace(plan.Cell, out string why);
                    plan.Reason = ok ? null : (yard.Conveyors == null ? "컨베이어망이 없다" : ReasonOf(plan.Cell));
                    plan.Allowed = ok && plan.Stock > 0;
                    return true;
                }

                case PlaceableKind.Rail:
                {
                    plan.Facing = FacingForRail();
                    if (!TryGetAimCell(out plan.Cell))
                    {
                        plan.Allowed = false;
                        plan.Reason = AimReason;
                        return true;
                    }
                    plan.HasCell = true;
                    bool ok = yard.CanPlaceRail(plan.Cell, (RailKind)pick.Variant, plan.Facing, out string why);
                    plan.Reason = ok ? null : why;
                    plan.Allowed = ok && plan.Stock > 0;
                    return true;
                }

                case PlaceableKind.Lever:
                case PlaceableKind.Dock:
                {
                    if (!TryGetAimCell(out plan.Cell))
                    {
                        plan.Allowed = false;
                        plan.Reason = AimReason;
                        return true;
                    }
                    plan.HasCell = true;
                    bool ok = pick.Kind == PlaceableKind.Lever
                        ? yard.CanInstallLever(plan.Cell, plan.Facing, out string why)
                        : yard.CanInstallDock(plan.Cell, plan.Facing, out why);
                    plan.Reason = ok ? null : why;
                    plan.Allowed = ok && plan.Stock > 0;
                    return true;
                }

                case PlaceableKind.Minecart:
                {
                    // 레일 칸에만. 입구 경사로 위 조준은 TryGetAimCell 이 표면 칸 키를 주므로 그대로 판정한다.
                    if (!TryGetAimCell(out plan.Cell))
                    {
                        plan.Allowed = false;
                        plan.Reason = AimReason;
                        return true;
                    }
                    plan.HasCell = true;
                    bool ok = yard.CanInstallCart(plan.Cell, out string why);
                    plan.Reason = ok ? null : why;
                    plan.Allowed = ok && plan.Stock > 0;
                    return true;
                }

                case PlaceableKind.Vendor:
                {
                    if (!TryGetAimCell(out plan.Cell))
                    {
                        plan.Allowed = false;
                        plan.Reason = AimReason;
                        return true;
                    }
                    plan.HasCell = true;
                    plan.Allowed = yard.CanInstallVendor(plan.Cell, out string why) && plan.Stock > 0;
                    plan.Reason = why;
                    return true;
                }

                case PlaceableKind.Unloader:
                {
                    // 방향 = 내보내는 쪽 = 바라보는 쪽 + R 회전 (컨베이어·레일과 같은 규약).
                    plan.Facing = FacingForRail();
                    if (!TryGetAimCell(out plan.Cell))
                    {
                        plan.Allowed = false;
                        plan.Reason = AimReason;
                        return true;
                    }
                    plan.HasCell = true;
                    plan.IntakeMask = yard.StorageMaskAround(plan.Cell, plan.Facing);
                    plan.Allowed = yard.CanInstallUnloader(plan.Cell, out string why) && plan.Stock > 0;
                    plan.Reason = why;
                    return true;
                }

                case PlaceableKind.Furnace:
                case PlaceableKind.Caster:
                case PlaceableKind.Combiner:
                {
                    if (!TryGetAimCell(out plan.Cell))
                    {
                        plan.Allowed = false;
                        plan.Reason = AimReason;
                        return true;
                    }
                    plan.HasCell = true;
                    bool ok = pick.Kind == PlaceableKind.Furnace ? yard.CanInstallFurnace(plan.Cell, out string why)
                            : pick.Kind == PlaceableKind.Caster ? yard.CanInstallCaster(plan.Cell, out why)
                            : yard.CanInstallCombiner(plan.Cell, out why);
                    plan.Allowed = ok && plan.Stock > 0;
                    plan.Reason = why;
                    return true;
                }

                case PlaceableKind.Flattener:
                    PlanFlatten(ref plan);
                    return true;

                case PlaceableKind.Vehicle:
                {
                    // 지표의 맞닿는 면(y=0)에서 조준·물리 오차 2cm만 허용한다. 카메라가 아니라 플레이어의 발 높이를 본다.
                    const float surfaceTolerance = 0.02f;
                    const string surfaceOnlyReason = "차량은 지상에서만 꺼낼 수 있다";
                    bool belowSurface = transform.position.y < -surfaceTolerance;
                    // (default 로 새면 차량이 상자 설치로 가 버린다 — 이 case 가 없으면 InstallBox 가 불린다.)
                    if (vehicles == null || !TryGetAim(out var aim))
                    {
                        plan.Allowed = false;
                        plan.Reason = belowSurface ? surfaceOnlyReason : vehicles == null ? "차량 야드가 없다" : AimReason;
                        return true;
                    }
                    plan.HasCell = true;
                    plan.Cell = aim.Cell;
                    plan.VehiclePoint = aim.Point;
                    plan.VehicleNormal = aim.Normal;
                    plan.VehicleSource = aim.Source;
                    plan.VehicleYaw = transform.eulerAngles.y;
                    var kind = (VehicleKind)pick.Variant;
                    if (belowSurface || aim.Point.y < -surfaceTolerance
                        || VehicleYard.FootFor(kind, aim.Point, aim.Normal).y < -surfaceTolerance)
                    {
                        plan.Reason = surfaceOnlyReason;
                        return true;
                    }
                    bool ok = vehicles.CanInstall(kind, aim.Point, aim.Normal, plan.VehicleYaw, out string why);
                    plan.Allowed = ok && plan.Stock > 0;
                    plan.Reason = ok ? null : why;
                    return true;
                }

                default:   // 상자
                {
                    if (!TryGetAimCell(out plan.Cell))
                    {
                        plan.Allowed = false;
                        plan.Reason = AimReason;
                        return true;
                    }
                    plan.HasCell = true;
                    plan.Allowed = yard.CanInstallBox(plan.Cell, out string why) && plan.Stock > 0;
                    plan.Reason = why;
                    return true;
                }
            }
        }

        /// <summary>
        /// 레일 방향: 바라보는 쪽 + R 회전. 경사 레일은 오르는 쪽, 평 레일은 이웃이 없을 때 그리는 축.
        /// **언로더의 방향(내보내는 쪽)도 같은 식이다**(2e-2 후속).
        /// </summary>
        public Facing FacingForRail()
        {
            Facing f = FacingNow();
            for (int i = 0; i < rotateSteps; i++) f = f.Right();
            return f;
        }

        string ReasonOf(Vector3Int cell)
        {
            yard.Conveyors.CanPlace(cell, out string why);
            return why;
        }

        const string AimReason = "바닥을 조준해야 한다 (5m 안)";

        /// <summary>
        /// 설치 미리보기를 갱신한다. 판정은 TryGetPlan 하나만 쓰므로
        /// 고스트가 초록인데 Q 가 거부하는 일이 생길 수 없다.
        /// </summary>
        public void UpdateGhost()
        {
            if (ghost == null) return;
            if (DemolitionMode) { ghost.Hide(); return; }   // 그 사이엔 UpdateDemolitionHighlight 가 같은 고스트를 빌려 쓴다

            if (!TryGetPlan(out var plan) || !plan.HasCell) { ghost.Hide(); return; }

            string reason = plan.Stock <= 0 ? $"{plan.Pick.DisplayName} 재고 없음" : plan.Reason;

            switch (plan.Pick.Kind)
            {
                case PlaceableKind.Extractor:
                    if (plan.VeinType == Voxel.BlockType.Air) { ghost.Hide(); return; }
                    ghost.ShowExtractor(plan.VeinOrigin, (ExtractorTier)plan.Pick.Variant,
                                        plan.Allowed, reason);
                    break;
                case PlaceableKind.Conveyor:
                    ghost.ShowConveyor(plan.Cell, (ConveyorKind)plan.Pick.Variant,
                                       plan.Facing, plan.LiftUp, plan.Allowed, reason);
                    break;
                case PlaceableKind.Rail:
                {
                    var kind = RailNetwork.EffectiveKind(plan.Cell, (RailKind)plan.Pick.Variant);
                    var piece = new RailPiece { Cell = plan.Cell, Kind = kind, Facing = plan.Facing };
                    int mask = yard.Rails != null ? yard.Rails.ConnectionMask(piece) : 0;
                    ghost.ShowRail(piece, mask, plan.Allowed, reason);
                    break;
                }
                case PlaceableKind.Lever:
                    ghost.ShowLever(plan.Cell, plan.Allowed, reason);
                    break;
                case PlaceableKind.Dock:
                    ghost.ShowDock(plan.Cell, plan.Allowed, reason);
                    break;
                case PlaceableKind.Minecart:
                {
                    // 레일 칸이면 그 덱 위에, 아니면 조준 칸 바닥에 (빨강)
                    var key = RailNetwork.IsSurfaceRampZone(plan.Cell) ? RailNetwork.SurfaceRampCell(plan.Cell.x, plan.Cell.z) : plan.Cell;
                    Vector3 foot = yard.Rails != null && yard.Rails.TryGet(key, out var under)
                        ? RailNetwork.CenterPoint(under)
                        : RailNetwork.FloorCenter(plan.Cell);
                    ghost.ShowCart(key, foot, plan.Allowed, reason);
                    break;
                }
                case PlaceableKind.Vendor:
                    ghost.ShowVendor(plan.Cell, plan.Allowed, reason);
                    break;
                case PlaceableKind.Unloader:
                    ghost.ShowUnloader(plan.Cell, plan.Facing, plan.IntakeMask, plan.Allowed, reason);
                    break;
                case PlaceableKind.Furnace:
                    ghost.ShowFurnace(plan.Cell, plan.Allowed, reason);
                    break;
                case PlaceableKind.Caster:
                    ghost.ShowCaster(plan.Cell, plan.Allowed, reason);
                    break;
                case PlaceableKind.Combiner:
                    ghost.ShowCombiner(plan.Cell, plan.Allowed, reason);
                    break;
                case PlaceableKind.Flattener:
                    ghost.ShowFlatten(plan.Cell, plan.Allowed, reason, TerrainFlattener.FlattenClearHeight,
                                      plan.Flatten != null ? FillDepthOf(plan.Flatten, plan.Cell) : 0f,
                                      plan.Flatten != null && plan.Flatten.HeadroomLimited);
                    break;
                case PlaceableKind.Vehicle:
                {
                    // 실물과 같은 자리·방향: 발 = FootFor(점, 법선), 상자 중심 = 발 + BodyCenterOffsetY — Vehicle.BuildBody 가 상자를 놓는 높이다.
                    var kind = (VehicleKind)plan.Pick.Variant;
                    Vector3 center = VehicleYard.FootFor(kind, plan.VehiclePoint, plan.VehicleNormal) + Vector3.up * Vehicle.BodyCenterOffsetY(kind);
                    ghost.ShowVehicle(center, plan.VehicleYaw, VehicleSpec.BodySize(kind), plan.Allowed, reason);
                    break;
                }
                default:
                    ghost.ShowBox(plan.Cell, plan.Allowed, reason, tier: (StorageTier)plan.Pick.Variant);
                    break;
            }
        }

        // ── 조준 칸 ──────────────────────────────────────────────────────────

        /// <summary>
        /// 설치 조준 칸 — 굴착과 같은 레이(화면 중앙, 5m)가 맞힌 블록의 **맞은 면 바깥 칸**.
        /// 바닥을 보면 그 위 칸, 벽을 보면 벽 앞 칸이다. 발밑에 놓던 예전 방식은 카메라 바로 아래라
        /// 어디에 놓이는지 보이지 않았다.
        ///
        /// 지상 평지(x&lt;0)는 복셀이 아니라 박스라 복셀 레이캐스트에 안 잡힌다. y=0 평면과 교차시켜 메우고,
        /// 복셀 히트가 더 가까우면 그쪽을 쓴다 (지면 너머 광산 블록이 잡히는 일을 막는다).
        /// 사거리는 미너의 reach 하나를 같이 쓴다 — 굴착 사거리와 설치 사거리가 따로 놀면 안 된다.
        /// </summary>
        public bool TryGetAimCell(out Vector3Int cell)
        {
            bool aimed = TryGetAim(out var aim);
            cell = aim.Cell;
            return aimed;
        }

        /// <summary>조준 칸이 어디서 왔는가 — 평탄화는 지형일 때만 쓸 수 있다.</summary>
        public enum AimSource
        {
            /// <summary>복셀(밀도) 지형을 맞혔다 — 맞은 점·법선에서 <see cref="AimCell.FromHit"/> 로 구한 칸.</summary>
            Terrain,
            /// <summary>지상 평지(x&lt;0) — 복셀이 아니라 프리미티브 박스라 y=0 평면 교차로 메운 칸.</summary>
            GroundPlane,
            /// <summary>입구 경사로(프리미티브 박스) — 맞은 컬럼의 표면 추종 레일 칸.</summary>
            EntranceRamp,
        }

        /// <summary>조준 결과 한 번. <see cref="Point"/>/<see cref="Normal"/> 은 칸을 정한 맞은 점과 법선이다.</summary>
        public struct AimInfo
        {
            public Vector3Int Cell;
            public AimSource Source;
            public Vector3 Point;
            public Vector3 Normal;
        }

        /// <summary>
        /// 조준 칸과 그 출처. 후보 세 개(복셀 지형 · 지상 평면 · 입구 경사로) 중 가장 가까운 것을 고른다 — 순서는 예전 그대로다:
        /// 경사로 ≤ 평면·복셀이면 경사로, 아니면 평면이 복셀보다 가까울 때만 평면, 나머지는 복셀.
        /// 복셀 칸은 미너의 레이가 맞힌 점·법선에서 <see cref="AimCell.FromHit"/> 한 함수로 구한다 (B-1 임시 호환 층의 칸 필드와 같은 칸 —
        /// 설치·고스트·평탄화가 전부 이 칸을 쓰므로 "평탄화 → 같은 곳 재조준 → 같은 칸" 이 성립한다).
        /// </summary>
        public bool TryGetAim(out AimInfo aim)
        {
            aim = default;
            if (miner == null || miner.cam == null) return false;

            var cam = miner.cam.transform;
            Vector3 origin = cam.position;
            Vector3 dir = cam.forward;
            float reach = miner.reach;

            float voxelDist = miner.HasTarget ? miner.TargetDistance : float.PositiveInfinity;

            float planeDist = float.PositiveInfinity;
            Vector3Int planeCell = default;
            Vector3 planePoint = default;
            if (origin.y > 0f && dir.y < -1e-4f)
            {
                float t = -origin.y / dir.y;
                if (t <= reach)
                {
                    Vector3 p = origin + dir * t;
                    var c = new Vector3Int(Mathf.FloorToInt(p.x), 0, Mathf.FloorToInt(p.z));
                    if (SurfaceWorld.IsGroundCell(c)) { planeDist = t; planeCell = c; planePoint = p; }
                }
            }

            // 2c: 입구 경사로(프리미티브 박스)는 복셀·평면 어느 쪽에도 안 잡힌다. 그 콜라이더 하나에만 레이를 쏜다 —
            // 레이어 없이도 다른 콜라이더(지면·상점·수레)에 안 걸린다. 맞은 점의 컬럼이 표면 추종 레일 칸이 된다.
            float rampDist = float.PositiveInfinity;
            Vector3Int rampCell = default;
            Vector3 rampPoint = default, rampNormal = Vector3.up;
            if (surface != null && surface.EntranceRamp != null
                && surface.EntranceRamp.Raycast(new Ray(origin, dir), out var rampHit, reach)
                && RailNetwork.TrySurfaceRampCellAt(rampHit.point, out var rc))
            {
                rampDist = rampHit.distance;
                rampCell = rc;
                rampPoint = rampHit.point;
                rampNormal = rampHit.normal;
            }

            if (float.IsPositiveInfinity(voxelDist) && float.IsPositiveInfinity(planeDist) && float.IsPositiveInfinity(rampDist)) return false;
            if (rampDist <= planeDist && rampDist <= voxelDist)
            {
                aim = new AimInfo { Cell = rampCell, Source = AimSource.EntranceRamp, Point = rampPoint, Normal = rampNormal };
            }
            else if (planeDist < voxelDist)
            {
                aim = new AimInfo { Cell = planeCell, Source = AimSource.GroundPlane, Point = planePoint, Normal = Vector3.up };
            }
            else
            {
                aim = new AimInfo
                {
                    Cell = AimCell.FromHit(miner.TargetPoint, miner.TargetNormalF),
                    Source = AimSource.Terrain,
                    Point = miner.TargetPoint,
                    Normal = miner.TargetNormalF,
                };
            }
            return true;
        }

        // ── 방향 ────────────────────────────────────────────────────────────

        /// <summary>지금 바라보는 수평 방향을 4방위로 스냅한 것. 회전의 기준이다.</summary>
        public Facing FacingNow() => FacingExtensions.FromYaw(transform.eulerAngles.y);

        /// <summary>
        /// 이 종류를 지금 놓으면 아이템이 나갈 방향.
        ///
        /// 직진·병합·분산·수직은 바라보는 쪽. 좌측·우측은 **바라보는 쪽에서 들어와 꺾인 쪽**이다 —
        /// 동쪽으로 깔던 라인 끝에서 동쪽을 본 채 좌측을 놓으면 북쪽으로 나간다. 라인을 따라
        /// 걸어온 방향이 곧 들어오는 방향이라 R 없이 바로 꺾인다.
        /// 거기에 R 로 돌린 만큼(90도 x n)이 더해진다.
        /// </summary>
        public Facing FacingFor(ConveyorKind kind)
        {
            Facing look = FacingNow();
            Facing f = kind == ConveyorKind.TurnLeft ? look.Left()
                     : kind == ConveyorKind.TurnRight ? look.Right()
                     : look;
            for (int i = 0; i < rotateSteps; i++) f = f.Right();
            return f;
        }

        /// <summary>수직 컨베이어의 방향. 기본은 올림, R 로 내림과 오간다.</summary>
        public bool LiftUpNow() => !liftDown;

        /// <summary>R 로 돌린 횟수(0~3). 바라보는 방향에 더해진다. 든 것이 바뀌면 0 으로.</summary>
        public int RotateSteps => rotateSteps;
        int rotateSteps;
        bool liftDown;
        Placeable rotationOwner;

        /// <summary>
        /// 회전 상태는 **든 것**에 붙는다. 직진을 두 번 돌려 놓고 좌측 칸으로 바꾸면 좌측은 기본 방향부터다 —
        /// 안 그러면 칸을 바꿀 때마다 고스트가 어디를 보는지 먼저 확인해야 한다.
        /// </summary>
        void SyncRotationTo(in Placeable pick)
        {
            if (pick.Kind == rotationOwner.Kind && pick.Variant == rotationOwner.Variant) return;
            rotationOwner = pick;
            rotateSteps = 0;
            liftDown = false;
        }

        /// <summary>
        /// R — 방향 회전. 컨베이어를 들고 있을 때만 먹는다(레일 2c, 언로더 2e-2 후속도).
        /// 수평 종류는 90도씩 시계방향(북→동→남→서). 수직은 올림/내림을 뒤집는다 —
        /// 수직의 수평 방향(어느 쪽에서 받는가)은 몸을 돌려 정한다. 8가지를 한 키로 돌리면 못 쓴다.
        /// 예전의 "R = 종류 순환" 은 핫바가 대신한다. 되돌리지 않는다.
        /// </summary>
        public void HandleRotate()
        {
            if (hotbar == null || !hotbar.TryGetPlaceable(out var pick)) return;
            if (pick.Kind != PlaceableKind.Conveyor && pick.Kind != PlaceableKind.Rail
                && pick.Kind != PlaceableKind.Unloader) return;   // 레일도 R 로 돈다 (2c), 언로더도 (내보내는 쪽 — 2e-2 후속)

            SyncRotationTo(pick);
            if (pick.Kind == PlaceableKind.Conveyor && (ConveyorKind)pick.Variant == ConveyorKind.Vertical) liftDown = !liftDown;
            else rotateSteps = (rotateSteps + 1) & 3;
        }

        /// <summary>
        /// E 키 하나로 상점 / 레버·하역장 / 정밀 컨베이어 / 판매기 / 용광로·주조기·조합기 / 수레 인벤 /
        /// 상자·추출기를 모두 다룬다. 우선순위를 한 곳에서 정한다 — 아래 순서는 실제 코드 순서와 같다
        /// (InteractHint 의 화면 안내도 같은 순서).
        ///
        /// 1. 열려 있는 패널이 있으면 닫는다
        /// 2. 조준선이 지나는 레버·하역장이 있으면 그것을 연다
        /// 3. 조준한 벨트가 정밀 컨베이어면 지정 광종 선택 UI 를 연다
        /// 4. 조준한 판매기가 있으면 그것을 연다 (레버·하역장·정밀 컨베이어처럼 수레 3m 판정보다 먼저다 —
        ///    안 그러면 SPEC 15장이 권한 자리(하역장 옆)에 놓은 판매기가 수레에 항상 가려진다)
        /// 5. 조준한 용광로·주조기·조합기가 있으면 그것을 연다 (판매기와 같은 이유 — 셋 다 서로 면에
        ///    맞닿는 배치가 정상이라 아이밍 우선순위가 없으면 이웃 기계·수레에 가려진다, SPEC 16장)
        /// 5-1. 조준선이 지나는 칸에 언로더가 있으면 그것을 연다 (2e-2 후속 — 하역장·적재장 옆에 놓는 물건이라 같은 이유)
        /// 6. 상점 앞이면 상점을 연다
        /// 7. 설치된 수레가 3m 안이면 수레 인벤을 연다 (달리는 중이면 거부)
        /// 8. 가장 가까운 상자·추출기·레버·하역장·판매기·언로더·용광로·주조기·조합기 — **다만 조준선이 지나는 칸에 언로더나 저장고가
        ///    있으면 그것이 먼저**다(<see cref="PickNearbyPlaceable"/>: 언로더는 늘 저장고 바로 옆이라 거리로만 고르면 조준한 것과 다른 쪽이 열린다)
        ///
        /// 수레 밀기는 없다 — 수레는 레일 전용 설치물이다 (SPEC 4-1). 테스트에서 키보드 없이 부를 수 있게 입력에서 분리해 뒀다.
        /// </summary>
        public void HandleInteract()
        {
            if (DemolitionMode) SetDemolitionMode(false);   // E 로 상호작용을 시작한 것 — 모드를 끈다 (주의 항목)

            if (shopView != null && shopView.IsOpen) { SetShopOpen(false); return; }
            if (cartView != null && cartView.IsOpen) { SetCartOpen(false); return; }
            if (machineView != null && machineView.IsOpen) { SetMachineOpen(false, null); return; }
            if (leverView != null && leverView.IsOpen) { SetLeverOpen(null); return; }
            if (dockView != null && dockView.IsOpen) { SetDockOpen(null); return; }
            if (vendorView != null && vendorView.IsOpen) { SetVendorOpen(null); return; }
            if (precisionView != null && precisionView.IsOpen) { SetPrecisionOpen(false); return; }
            if (furnaceView != null && furnaceView.IsOpen) { SetFurnaceOpen(null); return; }
            if (casterView != null && casterView.IsOpen) { SetCasterOpen(null); return; }
            if (combinerView != null && combinerView.IsOpen) { SetCombinerOpen(null); return; }
            if (unloaderView != null && unloaderView.IsOpen) { SetUnloaderOpen(null); return; }

            // 모달은 한 번에 하나다. 인벤(TAB)·ESC 메뉴가 열려 있으면 E 는 아무것도 열지 않는다 —
            // 예전엔 인벤 위에서 E 를 누르면 상점이 인벤 차단판 아래에 열려 마우스가 닿지 않는 채 겹쳤다.
            // 닫기는 TAB/ESC 가 한다.
            if (ModalOpen) return;
            // 타는 동안 E 는 수레 인벤만 연다 — 레버·하역장·상점·가장 가까운 설치물은 잡히지 않는다(F 로 내릴
            // 때까지 다른 곳엔 손이 안 닿는다는 SPEC 14장 규칙 그대로). 위 IsOpen 검사가 이미 닫기는 처리했다.
            if (controller != null && controller.IsRiding)
            {
                // 차량을 타고 있으면 **그 차량의** 인벤이다 (수레와 같은 규칙). 열기 직전 운전 입력을 0 으로 내린다 — 인벤을 보는 사이에는
                // 운전 입력을 안 읽으므로(모달) 남은 조향으로 계속 달리면 안 된다. 차는 마찰로 서서히 선다. 탑승은 유지된다.
                var drivenVehicle = RidingVehicle;
                if (drivenVehicle != null) { OpenVehicleInventory(drivenVehicle); return; }

                // 인벤을 보는 동안은 riding 분기(아래)가 안 돌아 W/S 를 안 읽는다 — 열기 직전 조향이 남아
                // 인벤을 보는 사이에도 계속 움직이지 않게 0 으로 내린다(레버 자동 주행이면 자동이 이어받는다).
                if (cart != null && cart.gameObject.activeSelf) { cart.ManualSteer = 0f; SetCartOpen(true); }
                return;
            }

            // 2c: **조준선이 지나는** 레버·하역장이 수레보다 먼저다. 둘 다 수레 옆에 서는 물건이라 거리로 재면 늘 수레가 이긴다
            // (수레 인벤 3m). 몸통에는 콜라이더가 없어 조준 칸만 보면 손잡이를 보고 눌러도 레이가 뒤 바닥에 맞으므로,
            // 레이가 지나는 칸들을 차례로 본다 (TryGetAimStation).
            if (TryGetAimStation(out var aimLever, out var aimDock))
            {
                if (aimLever != null) { SetLeverOpen(aimLever); return; }
                SetDockOpen(aimDock); return;
            }

            // 2d-1: 조준한 벨트가 정밀 컨베이어면 지정 광종 선택 UI. 다른 종류의 벨트는 E 로 열 것이 없다.
            if (TryGetAimPrecisionConveyor(out var precisionCell)) { SetPrecisionOpen(true, precisionCell); return; }

            // 2d-1: 조준한 판매기 — 레버·하역장과 같은 이유로 수레 3m 판정보다 먼저다(TryGetAimVendor 주석 참고).
            if (TryGetAimVendor(out var aimVendor)) { SetVendorOpen(aimVendor); return; }

            // 2d-2: 조준한 용광로·주조기·조합기 — 판매기와 같은 자리·같은 이유. 주조기·조합기는 SPEC 이
            // 요구하는 배치(용광로에 면으로 붙는다)가 곧 다른 설치물 옆이라, 우선순위를 놓치면 판매기가
            // 겪은 것과 같은 "영원히 못 연다" 버그가 재현된다.
            if (TryGetAimFurnace(out var aimFurnace)) { SetFurnaceOpen(aimFurnace); return; }
            if (TryGetAimCaster(out var aimCaster)) { SetCasterOpen(aimCaster); return; }
            if (TryGetAimCombiner(out var aimCombiner)) { SetCombinerOpen(aimCombiner); return; }

            // 2e-2 후속: 조준선이 지나는 언로더 — 하역장·적재장 옆(수레 3m 안)에 놓는 물건이라 같은 이유로 수레·상점보다 먼저다.
            if (TryGetAimUnloader(out var aimUnloader)) { SetUnloaderOpen(aimUnloader); return; }

            if (NearShop) { SetShopOpen(true); return; }

            // 수레 · 차량 인벤. 둘 중 무엇인지는 F·힌트가 고르는 것과 **같은 함수**(PickRideTarget — 조준한 쪽, 아니면 가까운 쪽)가 정한다.
            // 차량은 차체 가장자리 3m 안이어야 열리고(안 닿으면 아무것도 안 열려 아래 근처 설치물로 넘어간다 — 힌트도 "[F] 탑승" 뿐이다),
            // 달리는 차량(> 0.5 m/s)은 거부 안내다. 상점 6m 는 위에서 이미 먼저 먹었다.
            var rideTarget = PickRideTarget(out var rideVehicle, out _);
            if (rideTarget == RideTarget.Vehicle)
            {
                if (rideVehicle.InRange(transform.position))
                {
                    if (rideVehicle.IsMoving) { Notice(MovingVehicleReason(rideVehicle)); return; }
                    OpenVehicleInventory(rideVehicle);
                    return;
                }
            }
            else
            {
                // 달리는 수레는 열 수 없다 — 주행이 끝나면 다시. 설치돼 있고 손닿는 거리(3m)일 때만 — 멀리서 달리는 수레가
                // 옆 상자·추출기 E 까지 막으면 안 되고, 철거돼 꺼진 수레가 마지막 자리에서 빈 인벤을 열어도 안 된다.
                bool cartNear = yard != null && yard.CartPlaced && cart.InRange(transform.position);
                if (cartNear && cart.IsTraveling) { Notice(MachineYard.CartTravelingReason); return; }
                if (cartNear) { SetCartOpen(true); return; }
            }

            // 2a: 가까운 추출기나 상자를 연다 (2c: 레버·하역장도 — 가장 가까운 것이 레버인데 아무 일도 없으면 안 된다)
            if (yard == null) return;
            var nearest = PickNearbyPlaceable();
            if (nearest is Extractor extractor)
                SetMachineOpen(true, extractor.Inventory, ExtractorSpec.DisplayName(extractor.Tier),
                               allowPut: false,
                               visibleItems: VisibleItemsOf(extractor),
                               // 델리게이트라 Refresh 마다 다시 계산된다 — 차오르는 동안 남은 시간이 줄어든다.
                               status: () => $"{ExtractorSpec.RateText(extractor.Tier)}   " +
                                             $"{ExtractorSpec.FillText(extractor.Tier, extractor.Inventory.TotalCount())}");
            else if (nearest is StorageBox box)
                SetMachineOpen(true, box.Inventory, box.DisplayName);
            else if (nearest is Lever nearLever)
                SetLeverOpen(nearLever);
            else if (nearest is Dock nearDock)
                SetDockOpen(nearDock);
            else if (nearest is Vendor nearVendor)
                SetVendorOpen(nearVendor);
            else if (nearest is Unloader nearUnloader)
                SetUnloaderOpen(nearUnloader);
            else if (nearest is Furnace nearFurnace)
                SetFurnaceOpen(nearFurnace);
            else if (nearest is Caster nearCaster)
                SetCasterOpen(nearCaster);
            else if (nearest is Combiner nearCombiner)
                SetCombinerOpen(nearCombiner);
        }

        /// <summary>
        /// 조준선(화면 중앙 레이, 굴착 사거리)이 지나는 칸에 있는 레버·하역장. 조준 칸 하나가 아니라 레이를 0.2m 씩 걸어
        /// 지나는 칸을 전부 본다 — 몸통(손잡이 0.74, 받침 0.5)에 콜라이더가 없어 그냥 조준 칸만 보면 몸통을 보고 눌러도
        /// 뒤 바닥 칸이 잡히기 때문이다. 굴착 레이가 블록에 맞았으면 거기까지만 본다(벽 너머는 안 잡힌다).
        /// </summary>
        public bool TryGetAimStation(out Lever lever, out Dock dock)
        {
            lever = null; dock = null;
            if (yard == null || miner == null || miner.cam == null) return false;
            var cam = miner.cam.transform;
            float limit = miner.HasTarget ? Mathf.Min(miner.reach, miner.TargetDistance + 0.5f) : miner.reach;
            Vector3 origin = cam.position, dir = cam.forward;
            Vector3Int last = new Vector3Int(int.MinValue, 0, 0);
            for (float t = 0f; t <= limit; t += 0.2f)
            {
                Vector3 p = origin + dir * t;
                var c = new Vector3Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y), Mathf.FloorToInt(p.z));
                if (c == last) continue;
                last = c;
                lever = yard.LeverAtCell(c);
                if (lever != null) return true;
                dock = yard.DockAtCell(c);
                if (dock != null) return true;
            }
            return false;
        }

        /// <summary>
        /// 조준선(굴착 사거리, 블록에 맞았으면 거기까지)이 설치된 수레의 몸통을 지나는가. 몸통엔 콜라이더가 없어(주행이 CC 스윕이라
        /// 프리미티브 콜라이더를 지운다) 굴착 레이는 그냥 통과하고, TryGetAimCell 은 몸통 **뒤** 바닥 칸을 준다 — 2m 에서 몸통 한가운데를
        /// 보면 레이는 수레 칸 경계 밖(0.79m 뒤)에 닿는다. 그 칸의 레일이 수레 대신 뽑히면 안 되므로 X 는 이걸로 수레를 먼저 찾는다.
        /// 몸통은 레일 축을 따라 도는데, 축과 무관한 정사각 AABB(긴 변)로 감싼다 — 몇 cm 너그러운 쪽이 낫다.
        /// </summary>
        public bool AimHitsCart() => !float.IsPositiveInfinity(AimCartDistance());

        /// <summary><see cref="AimHitsCart"/> 의 거리판 — 조준선이 수레 몸통을 맞히는 거리 (못 맞히면 +무한). 차량과 어느 쪽이 더 가까운지 견줄 때 쓴다.</summary>
        float AimCartDistance()
        {
            if (yard == null || !yard.CartPlaced || miner == null || miner.cam == null) return float.PositiveInfinity;
            var cam = miner.cam.transform;
            float limit = miner.HasTarget ? Mathf.Min(miner.reach, miner.TargetDistance + 0.5f) : miner.reach;
            float side = Mathf.Max(Minecart.BodySize.x, Minecart.BodySize.z);
            var box = new Bounds(yard.Cart.transform.position + Vector3.up * Minecart.BodyOffsetY,
                                 new Vector3(side, Minecart.BodySize.y, side));
            return box.IntersectRay(new Ray(cam.position, cam.forward), out float dist) && dist <= limit ? dist : float.PositiveInfinity;
        }

        /// <summary>
        /// 조준선(굴착 사거리, 블록에 맞았으면 거기까지)이 맞히는 가장 가까운 설치된 차량과 그 거리. 못 맞히면 null. 차량 몸통에는 지형 레이가 안 닿으므로
        /// 차량 자신의 판정(<see cref="Vehicle.Raycast"/> — CharacterController 캡슐, 못 맞히면 눈에 보이는 상자)을 쓴다. 한계 거리는 수레(<see cref="AimCartDistance"/>)와 같은 식이다.
        /// </summary>
        Vehicle AimedVehicle(out float distance)
        {
            distance = float.PositiveInfinity;
            if (vehicles == null || miner == null || miner.cam == null) return null;
            var cam = miner.cam.transform;
            float limit = miner.HasTarget ? Mathf.Min(miner.reach, miner.TargetDistance + 0.5f) : miner.reach;
            var v = vehicles.RaycastNearest(new Ray(cam.position, cam.forward), limit, out var hit);
            if (v != null) distance = hit.distance;
            return v;
        }

        // ── 수레 · 차량 고르기 (F · E · 힌트가 같은 함수를 쓴다) ──

        enum RideTarget { None, Cart, Vehicle }

        /// <summary>
        /// F(탑승) · E(인벤) · 화면 힌트가 **같이 쓰는** 대상 고르기. 수레와 차량 중:
        /// ① 조준선이 맞힌 것이 있으면 그중 거리가 가까운 쪽 (<paramref name="aimed"/> = true — 멀어도 조준했으면 그쪽이다. 3m 밖이라 못 타면 사유를 알린다)
        /// ② 없으면 손닿는 범위 안에서 더 가까운 쪽 (수레: 발 위치 수평 3m, 차량: 차체 가장자리 수평 3m).
        /// 둘 다 없으면 None. 이 함수가 힌트와 동작의 유일한 근거다 — 힌트가 "[E] ATV" 라고 하는데 E 가 수레를 여는 일이 없다.
        /// </summary>
        RideTarget PickRideTarget(out Vehicle vehicle, out bool aimed)
        {
            vehicle = null;
            aimed = false;
            bool cartPlaced = yard != null && yard.CartPlaced && cart != null;

            float cartAim = cartPlaced ? AimCartDistance() : float.PositiveInfinity;
            Vehicle aimedVehicle = AimedVehicle(out float vehicleAim);
            if (!float.IsPositiveInfinity(cartAim) || aimedVehicle != null)
            {
                aimed = true;
                if (aimedVehicle != null && vehicleAim <= cartAim) { vehicle = aimedVehicle; return RideTarget.Vehicle; }
                return RideTarget.Cart;
            }

            Vector3 here = transform.position;
            float cartNear = float.PositiveInfinity;
            if (cartPlaced && cart.InRange(here))
            {
                Vector3 d = cart.transform.position - here;
                d.y = 0f;
                cartNear = d.magnitude;
            }
            Vehicle nearVehicle = vehicles != null ? vehicles.NearestInRange(here) : null;
            float vehicleNear = nearVehicle != null ? nearVehicle.EdgeDistance(here) : float.PositiveInfinity;

            if (nearVehicle != null && vehicleNear < cartNear) { vehicle = nearVehicle; return RideTarget.Vehicle; }
            if (!float.IsPositiveInfinity(cartNear)) return RideTarget.Cart;
            return RideTarget.None;
        }

        /// <summary>
        /// Q — 설치. **핫바에 든 것을 놓는다.**
        ///
        /// 예전에는 조준 문맥이 정했다(광맥을 보면 추출기, 아니면 바닥 설치물).
        /// 핫바가 생긴 뒤로는 그게 거짓말이 된다 — 화면 하단에 컨베이어가 하이라이트돼 있는데
        /// 광맥을 보면 추출기가 나가기 때문이다. 손에 든 것이 무엇을 놓을지 정한다.
        /// F 를 안 쓰는 이유는 SPEC 9장이 헤드램프 키로 예약해 뒀기 때문이다.
        /// </summary>
        public void HandlePlace()
        {
            if (yard == null || FlattenSelected) return;
            if (controller != null && controller.IsRiding) return;
            if (DemolitionMode) SetDemolitionMode(false);   // Q 를 누르면 설치로 넘어간 것 — 모드를 풀고 이어서 놓는다 (주의 항목)

            if (!TryGetPlan(out var plan))
            {
                if (hotbar != null)
                {
                    var held = hotbar.Current;
                    Notice(!hotbar.HasSelection
                        ? "든 것이 없다"
                        : held.IsEmpty
                        ? "빈 칸이다"
                        : $"{ItemDatabase.DisplayName(held.Type)} 은(는) 설치할 수 없다");
                }
                ReleasePlaceHold();
                return;
            }

            // 누른 프레임의 칸을 홀드 사슬의 씨앗으로 심는다 — 거부된 칸(이미 벨트가 있는 라인 끝)이라도.
            // 다음 프레임에 시선이 몇 칸 뛰어 있으면 그 사이를 채워야 하기 때문이다.
            if ((plan.Pick.Kind == PlaceableKind.Conveyor || plan.Pick.Kind == PlaceableKind.Rail) && plan.HasCell) SeedPlaceHold(plan.Cell);
            else ReleasePlaceHold();

            if (plan.Stock <= 0)
            {
                Notice($"{plan.Pick.DisplayName} {OutOfStockHint(plan.Pick)}");
                return;
            }
            if (!plan.Allowed)
            {
                Notice(plan.Reason ?? "여기엔 놓을 수 없다");
                return;
            }

            // **고른 핫바 칸**에서 하나 뺀다. 종류로 빼면 본 격자의 같은 물건이 먼저 줄어
            // 손에 든 칸의 숫자가 안 움직인다. 0 이 되면 칸은 회색 0 으로 남는다 (Inventory.TakeFromSlot).
            int heldSlot = hotbar != null ? hotbar.SelectedIndex : -1;
            switch (plan.Pick.Kind)
            {
                case PlaceableKind.Extractor:
                    yard.InstallExtractor(plan.VeinOrigin, plan.VeinType, (ExtractorTier)plan.Pick.Variant, heldSlot);
                    break;

                case PlaceableKind.Conveyor:
                    PlaceConveyor(plan);
                    break;

                case PlaceableKind.Rail:
                    PlaceRail(plan);
                    break;

                case PlaceableKind.Lever:
                    yard.InstallLever(plan.Cell, plan.Facing, heldSlot);
                    break;

                case PlaceableKind.Dock:
                    yard.InstallDock(plan.Cell, plan.Facing, (DockMode)plan.Pick.Variant, heldSlot);
                    break;

                case PlaceableKind.Minecart:
                    yard.InstallCart(plan.Cell, heldSlot);
                    break;

                case PlaceableKind.Vendor:
                    yard.InstallVendor(plan.Cell, heldSlot);
                    break;

                case PlaceableKind.Unloader:
                    yard.InstallUnloader(plan.Cell, plan.Facing, heldSlot);
                    break;

                case PlaceableKind.Furnace:
                    yard.InstallFurnace(plan.Cell, heldSlot);
                    break;

                case PlaceableKind.Caster:
                    yard.InstallCaster(plan.Cell, heldSlot);
                    break;

                case PlaceableKind.Combiner:
                    yard.InstallCombiner(plan.Cell, heldSlot);
                    break;


                case PlaceableKind.Vehicle:
                    // 핫바 칸에서 아이템 한 개를 소비하고 조준한 점에 시선 방향으로 놓는다. 판정은 plan 이 이미 끝냈다(같은 CanInstall).
                    vehicles.Install((VehicleKind)plan.Pick.Variant, plan.VehiclePoint, plan.VehicleNormal, plan.VehicleYaw, heldSlot);
                    break;

                default:   // 저장고 (상자·금고·컨테이너 — 변종이 티어)
                    yard.InstallBox(plan.Cell, transform.eulerAngles.y, heldSlot, (StorageTier)plan.Pick.Variant);
                    break;
            }
        }

        /// <summary>계획대로 레일 한 칸. MachineYard.PlaceRail 이 고른 핫바 칸에서 하나 뺀다.</summary>
        void PlaceRail(in PlacePlan plan)
        {
            if (!plan.Allowed) return;
            int heldSlot = hotbar != null ? hotbar.SelectedIndex : -1;
            if (yard.PlaceRail(plan.Cell, (RailKind)plan.Pick.Variant, plan.Facing, heldSlot)) placedRails++;
        }

        /// <summary>고른 핫바 칸에서 한 개 뺀다 (컨베이어). 인벤이 없으면(테스트 리그) 조용히 넘어간다.</summary>
        void ConsumeHeld()
        {
            if (playerInventory == null || hotbar == null) return;
            playerInventory.TakeFromSlot(hotbar.SelectedIndex, 1);
        }

        // ── 2b 컨베이어 ──────────────────────────────────────────────────────

        /// <summary>
        /// Q 홀드 — 조준을 쓸면서 지나간 칸에 깐다. **컨베이어일 때만** 반복한다.
        /// 이미 깔린 칸은 조용히 넘어간다 (한 칸 위에 조준이 여러 프레임 머문다).
        ///
        /// **프레임 사이를 보간한다.** 조준은 프레임마다 한 칸뿐이라 시선을 빠르게 쓸면 사이 칸을 건너뛴다.
        /// 직전 프레임의 칸(씨앗)과 지금 칸이 같은 높이이고, 벨트가 흐르는 축으로 2 ≤ 거리 ≤ <see cref="sweepFillMaxCells"/>,
        /// 축에 수직인 어긋남 ≤ 1 이면 사이 칸을 씨앗의 줄을 따라(행 고정) 순서대로 깐다 (<see cref="CollectBetween"/>).
        /// 더 멀리 뛰었거나 높이가 다르거나 줄을 벗어났거나 조준을 잃었다가 돌아온 경우(다른 곳을 봤다 온 것)는
        /// 사슬이 끊겨 채우지 않는다. 재고는 칸마다 다시 읽는다 — 사이를 채우다 떨어지면 조준 칸도 안 깔린다.
        /// </summary>
        public void HandleContinuousPlace()
        {
            if (yard == null || FlattenSelected) return;
            if (yard.Conveyors == null) return;
            if (!TryGetPlan(out var plan)) { ReleasePlaceHold(); return; }
            if (plan.Pick.Kind == PlaceableKind.Rail) { HandleContinuousRail(plan); return; }
            if (plan.Pick.Kind != PlaceableKind.Conveyor) { ReleasePlaceHold(); return; }   // 상자·추출기·레버·하역장은 단발로만
            if (!plan.HasCell) { ReleasePlaceHold(); return; }

            // 직전 칸 → 지금 칸 사이. 사이 칸은 각각 자기 판정(자리·재고)을 거치고, 막힌 칸은 조용히 건너뛴다.
            if (hasPlaceSeed && placeSeed != plan.Cell && CollectBetween(placeSeed, plan.Cell, plan.Facing, 1, betweenCells))
            {
                foreach (var c in betweenCells) TryPlaceConveyorAt(c, plan);
                // 사이 칸이 재고를 썼다 — 계획의 Stock 은 그 전에 찍은 값이라 다시 읽는다. 안 그러면 0 인데 현재 칸이 공짜로 깔린다.
                if (hotbar != null) plan.Stock = hotbar.Current.Count;
            }
            SeedPlaceHold(plan.Cell);

            if (yard.Conveyors.Has(plan.Cell)) return;
            if (plan.Stock <= 0)
            {
                if (hud != null) hud.ShowBlocker($"{plan.Pick.DisplayName} {OutOfStockHint(plan.Pick)}");
                return;
            }
            if (!plan.Allowed)
            {
                if (hud != null) hud.ShowBlocker(plan.Reason);
                return;
            }
            PlaceConveyor(plan);
        }

        /// <summary>계획대로 한 칸 깐다. 판정은 이미 TryGetPlan 이 끝냈다.</summary>
        void PlaceConveyor(in PlacePlan plan)
        {
            var net = yard.Conveyors;
            if (net == null || !plan.Allowed) return;

            var kind = (ConveyorKind)plan.Pick.Variant;
            if (net.Place(plan.Cell, kind, plan.Facing, plan.LiftUp) < 0) return;

            ConsumeHeld();
            placedConveyors++;
        }

        /// <summary>
        /// 보간으로 지나간 칸 하나. 현재 프레임의 종류·방향을 쓴다 (SPEC 12장 "방향의 기본은 바라보는 쪽").
        /// 재고는 칸마다 다시 읽는다 — 계획의 Stock 은 한 번 찍은 값이라 사이 칸을 채우며 줄어드는 것을 모른다.
        /// 자리 판정은 조준 칸과 같은 CanPlace 하나다 (상자·추출기 칸은 MachineYard 가 점유로 알려 준다).
        /// </summary>
        void TryPlaceConveyorAt(Vector3Int cell, in PlacePlan plan)
        {
            var net = yard.Conveyors;
            if (net.Has(cell)) return;
            if (hotbar != null && hotbar.Current.Count <= 0) return;
            if (!net.CanPlace(cell, out _)) return;

            var kind = (ConveyorKind)plan.Pick.Variant;
            if (net.Place(cell, kind, plan.Facing, plan.LiftUp) < 0) return;
            ConsumeHeld();
            placedConveyors++;
        }

        /// <summary>
        /// 레일 Q 홀드. 컨베이어와 같은 보간이되 **높이는 비교하지 않는다** — 입구 경사로의 표면 추종 칸은 컬럼마다 y 가 달라
        /// 같은 줄인데도 y 가 바뀌기 때문이다. 사이 칸의 높이는 칸마다 정한다(경사로 컬럼이면 표면 칸, 아니면 씨앗 높이).
        /// 축은 시선 4방위(평 레일은 방향이 없다). 어긋남은 1칸까지.
        /// </summary>
        void HandleContinuousRail(PlacePlan plan)
        {
            if (yard.Rails == null || !plan.HasCell) { ReleasePlaceHold(); return; }
            var kind = (RailKind)plan.Pick.Variant;

            if (hasPlaceSeed && placeSeed != plan.Cell && CollectBetweenRail(placeSeed, plan.Cell, FacingNow(), 1, betweenCells))
            {
                foreach (var c in betweenCells) TryPlaceRailAt(c, kind, plan.Facing);
                if (hotbar != null) plan.Stock = hotbar.Current.Count;
            }
            SeedPlaceHold(plan.Cell);

            if (yard.Rails.Has(plan.Cell)) return;
            if (plan.Stock <= 0)
            {
                if (hud != null) hud.ShowBlocker($"{plan.Pick.DisplayName} {OutOfStockHint(plan.Pick)}");
                return;
            }
            if (!plan.Allowed)
            {
                if (hud != null) hud.ShowBlocker(plan.Reason);
                return;
            }
            PlaceRail(plan);
        }

        void TryPlaceRailAt(Vector3Int cell, RailKind kind, Facing facing)
        {
            if (yard.Rails.Has(cell)) return;
            if (hotbar != null && hotbar.Current.Count <= 0) return;
            if (!yard.CanPlaceRail(cell, kind, facing, out _)) return;
            int heldSlot = hotbar != null ? hotbar.SelectedIndex : -1;
            if (yard.PlaceRail(cell, kind, facing, heldSlot)) placedRails++;
        }

        /// <summary>
        /// CollectBetween 의 레일판 — y 를 비교하지 않고, 사이 칸의 y 를 칸마다 정한다
        /// (입구 경사로 컬럼이면 그 컬럼의 표면 칸, 아니면 씨앗의 y).
        /// </summary>
        bool CollectBetweenRail(Vector3Int a, Vector3Int b, Facing axis, int maxDrift, System.Collections.Generic.List<Vector3Int> into)
        {
            into.Clear();
            bool alongZ = axis == Facing.North || axis == Facing.South;
            int along = alongZ ? b.z - a.z : b.x - a.x;
            int drift = alongZ ? b.x - a.x : b.z - a.z;
            int n = Mathf.Abs(along);
            if (n < 2 || n > sweepFillMaxCells) return false;
            if (Mathf.Abs(drift) > maxDrift) return false;

            int step = along > 0 ? 1 : -1;
            for (int i = 1; i < n; i++)
            {
                int x = alongZ ? a.x : a.x + step * i;
                int z = alongZ ? a.z + step * i : a.z;
                into.Add(RailNetwork.IsSurfaceRampZone(new Vector3Int(x, a.y, z)) ? RailNetwork.SurfaceRampCell(x, z) : new Vector3Int(x, a.y, z));
            }
            return true;
        }

        /// <summary>
        /// 한 칸의 레일을 인벤으로. 없으면 false(refused=false). 수레가 위에 있거나 달리는 중이거나 자리가 없으면
        /// false(refused=true) + 안내. notify=false 면 묶음 철거가 끝에 한 번만 안내하려고 개별 사유를 죽인다.
        /// </summary>
        bool TryRemoveRailAt(Vector3Int cell, out bool refused, bool notify = true)
        {
            refused = false;
            if (yard.Rails == null || !yard.Rails.Has(cell)) return false;
            if (!yard.CanRemoveRail(cell, out string why))
            {
                refused = true;
                if (notify) Notice(why);
                return false;
            }
            if (!yard.RemoveRail(cell, out bool full))
            {
                if (full) { refused = true; if (notify) Notice(FullInventoryReason); }
                return false;
            }
            removedRails++;
            return true;
        }

        /// <summary>
        /// 한 칸의 벨트를 인벤으로 — 실려 있던 광석도 함께. 벨트가 없으면 false(refused=false), 둘이 들어갈 자리가
        /// 없으면 false(refused=true). 실린 광석을 그냥 지우면 손실이라 같이 돌려준다. notify 는 TryRemoveRailAt 과 같다.
        /// </summary>
        bool TryRemoveConveyorAt(Vector3Int cell, out bool refused, bool notify = true)
        {
            refused = false;
            var net = yard.Conveyors;
            int i = net.IndexAt(cell);
            if (i < 0) return false;

            var kind = net.KindOf(i);
            var item = ItemDatabase.ItemOf(kind);
            var carried = net.ItemOn(i);
            bool fits = playerInventory == null
                || (carried == ItemType.None
                    ? yard.CanTakeBack(item)
                    : playerInventory.CanAcceptAll(new System.Collections.Generic.List<Inventory.Slot>
                      {
                          new Inventory.Slot { Type = item, Count = 1 },
                          new Inventory.Slot { Type = carried, Count = 1 },
                      }));
            if (!fits)
            {
                refused = true;
                if (notify) Notice(FullInventoryReason);
                return false;
            }
            if (!net.Remove(cell)) return false;

            playerInventory?.Add(item, 1);
            if (carried != ItemType.None) playerInventory?.Add(carried, 1);
            removedConveyors++;
            return true;
        }

        // ── 철거 모드 ─────────────────────────────────────────────────────────
        //
        // 예전엔 X 를 누르는 즉시 조준한 것이 철거됐다 — 실수로 엉뚱한 것을 걷는 사고가 났다. 이제 X 는 **모드를
        // 켜고 끄는 토글**이다. 조준만으로는 아무것도 바뀌지 않는다 — 빨갛게 보일 뿐이다. 실제로 없애는 것은
        // 좌클릭(HandleDemolitionClick) 뿐이다. Shift 를 누른 채 둘러보면 지나간 것들이 선택에 쌓이고(HandleDemolitionSweep),
        // 좌클릭 한 번으로 전부 철거된다. 우클릭은 선택 취소(HandleDemolitionCancel).
        //
        // 기존 X 홀드의 칸-사이 보간(CollectBetween)은 여기 들어오지 않는다 — 새 기능이고, 프레임마다 조준을
        // 다시 보는 것으로 충분하다고 판단했다(9절 "안 만든 것"). Q 홀드의 보간은 그대로다(placeSeed 등, 아래).

        /// <summary>철거 대상 종류. 하이라이트·안내·실제 철거가 모두 이 하나로 나뉜다.</summary>
        public enum RemovalKind { Cart, Conveyor, Rail, Extractor, Box, Lever, Dock, Vendor, Furnace, Caster, Combiner, Unloader, Vehicle }

        /// <summary>
        /// 철거 대상 하나. Cell 은 늘 있다(칸이 곧 자리인 물건들의 정체성 — 수레는 서 있는 레일 칸). Object 는
        /// GameObject 로 존재하는 종류(수레 제외 — 하나뿐이라 Cell 만으로 충분)에 한해 있다. 둘이 같은 대상인가는
        /// SameAs 로 — Object 가 있으면 참조로, 없으면(컨베이어·레일·수레) 칸으로 비교한다.
        /// </summary>
        public readonly struct RemovalTarget
        {
            public readonly RemovalKind Kind;
            public readonly Vector3Int Cell;
            public readonly Component Object;
            public readonly string DisplayName;

            public RemovalTarget(RemovalKind kind, Vector3Int cell, Component obj, string displayName)
            {
                Kind = kind; Cell = cell; Object = obj; DisplayName = displayName;
            }

            public bool SameAs(in RemovalTarget other)
            {
                if (Kind != other.Kind) return false;
                return Object != null || other.Object != null ? ReferenceEquals(Object, other.Object) : Cell == other.Cell;
            }
        }

        /// <summary>철거 모드인가. **모달이 아니다** — 커서는 잠긴 채 이동은 된다(주의 항목). X 가 토글한다.</summary>
        public bool DemolitionMode { get; private set; }

        readonly System.Collections.Generic.List<RemovalTarget> demolitionSelection = new System.Collections.Generic.List<RemovalTarget>();

        /// <summary>지금까지 Shift 로 쌓은 선택. 테스트·HUD 개수 표시가 본다.</summary>
        public System.Collections.Generic.IReadOnlyList<RemovalTarget> DemolitionSelection => demolitionSelection;

        /// <summary>좌클릭으로 예약됐지만 아직 흔들리는 중인 철거. 같은 좌클릭에서 나온 것들은 JobId 로 묶여 같이 없어진다.</summary>
        public readonly struct PendingRemoval
        {
            public readonly RemovalTarget Target;
            public readonly float StartTime;
            public readonly int JobId;
            public PendingRemoval(RemovalTarget target, float startTime, int jobId) { Target = target; StartTime = startTime; JobId = jobId; }
        }

        [Tooltip("철거 좌클릭 뒤 실제로 없어지기까지 흔드는 시간(초). 그 사이 우클릭하면 취소된다.")]
        public float demolitionDelaySeconds = 1f;

        readonly System.Collections.Generic.List<PendingRemoval> pendingRemovals = new System.Collections.Generic.List<PendingRemoval>();
        int nextPendingJobId;

        /// <summary>흔들리는 중인 예약 철거. 테스트가 개수·상태를 본다.</summary>
        public System.Collections.Generic.IReadOnlyList<PendingRemoval> PendingRemovals => pendingRemovals;

        /// <summary>X — 철거 모드 토글. 타는 중엔 안 켜진다(SPEC 14장, 설치·철거 금지와 같다).</summary>
        public void ToggleDemolitionMode()
        {
            if (yard == null) return;
            if (controller != null && controller.IsRiding) return;
            SetDemolitionMode(!DemolitionMode);
        }

        /// <summary>
        /// 철거 모드를 켜고 끈다. 켜질 때 진행 중이던 Q 홀드 사슬을 끊고(주의 항목), 꺼질 때는 선택을 비우고
        /// 고스트를 감춘 뒤 화면에 "철거 모드 해제" 를 안내한다 — 다른 행동(Q/E/핫바 선택 등)이 모드를 대신
        /// 끄는 경우 사용자가 모르는 채로 남으면 안 되기 때문이다(주의 항목).
        /// </summary>
        void SetDemolitionMode(bool on)
        {
            if (DemolitionMode == on) return;
            DemolitionMode = on;
            demolitionSelection.Clear();
            pendingRemovals.Clear();   // 모드를 나가면 흔들리던 것도 취소된다 — 없던 일이 된다(주의 항목과 같은 원칙)
            if (on)
            {
                EndFlattenInput();
                noticeOverHintsUntil = -1f;   // 철거 상태 안내가 하차·낙하 사유에 가려지지 않게
            }
            else
            {
                if (ghost != null) ghost.Hide();
                Notice("철거 모드 해제");
            }
        }

        /// <summary>
        /// 지금 조준(또는 조준선이 지나는 칸)이 가리키는, 철거 가능한 대상 — **HandleInteract 와 같은 원칙**으로
        /// 실제 좌클릭이 건드릴 우선순위를 그대로 걷는다(수레 → 벨트 → 레일 → 레버·하역장 → 가장 가까운 것).
        /// 하이라이트·안내가 실제 철거와 다른 것을 가리키면 안 된다. 자리가 있는가(인벤 가득 등)는 여기서 안 본다 —
        /// 그건 좌클릭 시점에 실행 함수가 이미 하던 일이고, 묶음은 선택 전체를 합쳐 봐야 알 수 있다.
        /// </summary>
        public bool TryGetRemovalTarget(out RemovalTarget target)
        {
            target = default;
            if (yard == null) return false;

            // 차량: 조준선이 차량(CC 캡슐 · 보이는 상자)을 맞히면 수레보다 앞이다 — 둘이 겹쳐 조준되면 레이 거리가 짧은 쪽. 차 뒤 바닥 칸의 레일·벨트가 대신 뽑히지 않게
            // (수레를 맨 앞에 둔 이유와 같다) 컨베이어·레일보다도 먼저 본다. Object 가 Vehicle 이라 SameAs 가 참조로 비교한다.
            Vehicle aimedVehicle = AimedVehicle(out float vehicleDistance);
            bool cartAimed = yard.CartPlaced && yard.CartRailCell(out var underCart)
                             && ((TryGetAimCell(out var cartAim) && cartAim == underCart) || AimHitsCart());
            if (aimedVehicle != null && !(cartAimed && AimCartDistance() < vehicleDistance))
            {
                target = new RemovalTarget(RemovalKind.Vehicle, VehicleCellOf(aimedVehicle), aimedVehicle, aimedVehicle.DisplayName);
                return true;
            }

            if (cartAimed)
            {
                yard.CartRailCell(out var cartCell);
                target = new RemovalTarget(RemovalKind.Cart, cartCell, null, ItemDatabase.DisplayName(ItemType.Minecart));
                return true;
            }

            if (yard.Conveyors != null && TryGetAimCell(out var beltCell))
            {
                int bi = yard.Conveyors.IndexAt(beltCell);
                if (bi >= 0)
                {
                    target = new RemovalTarget(RemovalKind.Conveyor, beltCell, null, ConveyorSpec.DisplayName(yard.Conveyors.KindOf(bi)));
                    return true;
                }
            }

            if (yard.Rails != null && TryGetAimCell(out var railCell) && yard.Rails.TryGet(railCell, out var railPiece))
            {
                var railItem = ItemDatabase.ItemOf(railPiece.Kind == RailKind.Ramp ? RailKind.Ramp : RailKind.Flat);
                target = new RemovalTarget(RemovalKind.Rail, railCell, null, ItemDatabase.DisplayName(railItem));
                return true;
            }

            if (TryGetAimStation(out var aimLever, out var aimDock))
            {
                if (aimLever != null) { target = new RemovalTarget(RemovalKind.Lever, aimLever.Cell, aimLever, "레버"); return true; }
                target = new RemovalTarget(RemovalKind.Dock, aimDock.Cell, aimDock, DockDisplayName(aimDock));
                return true;
            }

            // 2d-2: 조준한 용광로·주조기·조합기는 아이밍 우선순위로 걷는다 — 셋 다 서로 면에 맞닿는 배치가
            // 정상이라(SPEC 16장), 유클리드 거리로만 고르면 조준한 것과 다른(더 가까운) 이웃 기계가
            // 대신 철거될 수 있다. HandleInteract 가 판매기에 아이밍 우선순위를 준 것과 같은 이유다.
            if (TryGetAimFurnace(out var aimFurnace))
            { target = new RemovalTarget(RemovalKind.Furnace, aimFurnace.Cell, aimFurnace, "용광로"); return true; }
            if (TryGetAimCaster(out var aimCaster))
            { target = new RemovalTarget(RemovalKind.Caster, aimCaster.Cell, aimCaster, "주조기"); return true; }
            if (TryGetAimCombiner(out var aimCombiner))
            { target = new RemovalTarget(RemovalKind.Combiner, aimCombiner.Cell, aimCombiner, "조합기"); return true; }

            // 2e-2 후속: 조준한 언로더 — 저장고 바로 옆이라 거리로 고르면 조준한 것과 다른 쪽이 걷힌다.
            if (TryGetAimUnloader(out var aimUnloader))
            { target = new RemovalTarget(RemovalKind.Unloader, aimUnloader.Cell, aimUnloader, "언로더"); return true; }

            var nearest = PickNearbyPlaceable();
            if (nearest is Extractor extractor)
            { target = new RemovalTarget(RemovalKind.Extractor, Extractor.CellOf(extractor.VeinOrigin), extractor, ExtractorSpec.DisplayName(extractor.Tier)); return true; }
            if (nearest is StorageBox box)
            { target = new RemovalTarget(RemovalKind.Box, box.Cell, box, box.DisplayName); return true; }
            if (nearest is Lever lever)
            { target = new RemovalTarget(RemovalKind.Lever, lever.Cell, lever, "레버"); return true; }
            if (nearest is Dock dock)
            { target = new RemovalTarget(RemovalKind.Dock, dock.Cell, dock, DockDisplayName(dock)); return true; }
            if (nearest is Vendor vendor)
            { target = new RemovalTarget(RemovalKind.Vendor, vendor.Cell, vendor, "자동 판매기"); return true; }
            if (nearest is Unloader unloader)
            { target = new RemovalTarget(RemovalKind.Unloader, unloader.Cell, unloader, "언로더"); return true; }
            if (nearest is Furnace furnace)
            { target = new RemovalTarget(RemovalKind.Furnace, furnace.Cell, furnace, "용광로"); return true; }
            if (nearest is Caster caster)
            { target = new RemovalTarget(RemovalKind.Caster, caster.Cell, caster, "주조기"); return true; }
            if (nearest is Combiner combiner)
            { target = new RemovalTarget(RemovalKind.Combiner, combiner.Cell, combiner, "조합기"); return true; }

            return false;
        }

        /// <summary>
        /// 좌클릭 — 철거 예약. 선택(Shift 로 쌓은 것)이 있으면 그걸 한꺼번에, 없으면 지금 조준한 것 하나만.
        /// **바로 없어지지 않는다** — demolitionDelaySeconds(1초) 동안 흔들리다가 TickPendingRemovals 가 실제로 걷는다.
        /// 그 사이 우클릭(HandleDemolitionCancel)하면 취소된다 — 실수로 누른 걸 되돌릴 틈을 주는 것이 이 지연의
        /// 존재 이유라, 취소가 안 되면 그냥 늦게 사라질 뿐인 연출이라 의미가 없다.
        /// 묶음은 자리가 모자라면 들어가는 만큼만 철거하고 나머지는 그대로 둔다(기존 아이템 손실 방지 규칙과 같다) —
        /// 개별 사유 대신 끝에 몇 개를 못 걷었는지 한 번만 안내한다(걷힐 때, 예약될 때가 아니다).
        /// </summary>
        public void HandleDemolitionClick()
        {
            if (!DemolitionMode || yard == null) return;

            if (demolitionSelection.Count > 0)
            {
                int job = nextPendingJobId++;
                float now = Time.time;
                foreach (var target in demolitionSelection)
                    if (!IsPending(target)) pendingRemovals.Add(new PendingRemoval(target, now, job));
                demolitionSelection.Clear();
                return;
            }

            if (TryGetRemovalTarget(out var single))
            {
                if (!IsPending(single)) pendingRemovals.Add(new PendingRemoval(single, Time.time, nextPendingJobId++));
                return;
            }

            // 철거할 게 없다 — 아무 일도 안 한다. 모드는 그대로 켜져 있고(주의 항목에서 뺐다),
            // 굴착도 그대로 막혀 있다(Miner.InputLocked 는 DemolitionMode 를 그대로 본다) —
            // 예전엔 여기서 모드를 끄고 그다음 프레임부터 굴착이 먹었지만, 그러면 철거 모드에서
            // 땅을 잘못 눌렀을 때 실수로 굴착이 시작될 수 있었다.
        }

        /// <summary>이미 흔들리는 중인 대상인가 — 같은 것을 두 번 예약하면 먼저 것이 걷힌 뒤 나중 잡이 "이미 없다" 로 실패한다.</summary>
        bool IsPending(in RemovalTarget target)
        {
            foreach (var p in pendingRemovals) if (p.Target.SameAs(target)) return true;
            return false;
        }

        /// <summary>
        /// 예약된 철거를 매 프레임 본다(Update 가 부른다). 같은 좌클릭에서 나온 잡(JobId)이 전부 demolitionDelaySeconds
        /// 를 채우면 그 잡만 실제로 걷는다 — 서로 다른 시점에 예약된 잡끼리는 섞이지 않는다(따로 눌렀으면 따로 없어진다).
        /// public 이다 — Interactor.enabled=false 인 테스트 리그가 Update() 없이 직접 시간을 흘려보내며 부른다.
        /// </summary>
        public void TickPendingRemovals()
        {
            if (pendingRemovals.Count == 0) return;
            float now = Time.time;
            while (TryTakeReadyJob(now, out var job))
            {
                if (job.Count == 1) { RemoveTarget(job[0], notifyOnFail: true); continue; }
                int removed = 0, skipped = 0;
                foreach (var t in job) if (RemoveTarget(t, notifyOnFail: false)) removed++; else skipped++;
                Notice(skipped > 0 ? $"{removed}개 철거, {skipped}개는 못 걷었다 (자리 없음 등)" : $"{removed}개 철거");
            }
        }

        bool TryTakeReadyJob(float now, out System.Collections.Generic.List<RemovalTarget> job)
        {
            job = null;
            int readyJobId = -1;
            for (int i = 0; i < pendingRemovals.Count; i++)
                if (now - pendingRemovals[i].StartTime >= demolitionDelaySeconds) { readyJobId = pendingRemovals[i].JobId; break; }
            if (readyJobId < 0) return false;

            job = new System.Collections.Generic.List<RemovalTarget>();
            for (int i = pendingRemovals.Count - 1; i >= 0; i--)
                if (pendingRemovals[i].JobId == readyJobId) { job.Add(pendingRemovals[i].Target); pendingRemovals.RemoveAt(i); }
            return true;
        }

        /// <summary>
        /// 흔드는 오프셋 — 시작 직후 짧게 키워서 뚝 끊기지 않게 하고, JobId 를 위상으로 써서 동시에 여럿이
        /// 예약돼도 똑같이 흔들리지 않는다. x/z 만 흔든다(위아래로 뜨면 판정 크기와 안 맞아 보인다).
        /// </summary>
        static Vector3 ShakeOffsetFor(in PendingRemoval p, float now)
        {
            float t = now - p.StartTime;
            float amp = 0.05f * Mathf.Clamp01(t / 0.15f);
            float phase = p.JobId * 2.4f;
            return new Vector3(Mathf.Sin(t * 40f + phase) * amp, 0f, Mathf.Cos(t * 53f + phase) * amp);
        }

        /// <summary>
        /// 대상 하나를 실제로 철거한다. 종류별 규칙(자리 검사·거부 사유)은 기존 MachineYard·TryRemove* 함수 그대로
        /// 재사용한다 — 여기서 새로 만들지 않는다. notifyOnFail 은 단일 철거일 때만 켠다(묶음은 끝에 한 번만).
        /// </summary>
        bool RemoveTarget(in RemovalTarget target, bool notifyOnFail)
        {
            switch (target.Kind)
            {
                case RemovalKind.Cart:
                    if (!yard.CanRemoveCart(out string cartWhy)) { if (notifyOnFail) Notice(cartWhy ?? FullInventoryReason); return false; }
                    if (!yard.RemoveCart()) { if (notifyOnFail) Notice(FullInventoryReason); return false; }
                    if (cartView != null && cartView.IsOpen) SetCartOpen(false);
                    return true;

                case RemovalKind.Vehicle:
                {
                    // 1초 지연 동안 상태가 바뀐다(탑승 · 주행 · 인벤 변화) — **실행 시점에 다시 검증**한다. 설치된 그 차량이 아니면 "가득 찼다" 같은 엉뚱한 안내가 나가지 않게 따로 가른다.
                    if (vehicles == null || !(target.Object is Vehicle vehicle) || !vehicle.IsPlaced)
                    {
                        if (notifyOnFail) Notice(VehicleYard.NotPlacedReason);
                        return false;
                    }
                    if (!vehicles.CanRemove(vehicle.Kind, out string vehicleWhy)) { if (notifyOnFail) Notice(vehicleWhy ?? FullInventoryReason); return false; }
                    if (!vehicles.Remove(vehicle.Kind)) { if (notifyOnFail) Notice(FullInventoryReason); return false; }
                    if (OpenVehicle == vehicle) SetMachineOpen(false, null);   // 걷힌 차의 인벤을 보여 주는 창이 남지 않게
                    return true;
                }

                case RemovalKind.Conveyor:
                    return TryRemoveConveyorAt(target.Cell, out _, notifyOnFail);

                case RemovalKind.Rail:
                    return TryRemoveRailAt(target.Cell, out _, notifyOnFail);

                case RemovalKind.Extractor:
                    if (target.Object is Extractor extractor && yard.RemoveExtractor(extractor)) return true;
                    if (notifyOnFail) Notice(FullInventoryReason);
                    return false;

                case RemovalKind.Box:
                    if (target.Object is StorageBox box && yard.RemoveBox(box)) return true;
                    if (notifyOnFail) Notice(FullInventoryReason);
                    return false;

                case RemovalKind.Lever:
                    if (target.Object is Lever lever && yard.RemoveLever(lever)) return true;
                    if (notifyOnFail) Notice(FullInventoryReason);
                    return false;

                case RemovalKind.Dock:
                    if (target.Object is Dock dock && yard.RemoveDock(dock)) return true;
                    if (notifyOnFail) Notice(FullInventoryReason);
                    return false;

                case RemovalKind.Vendor:
                    if (target.Object is Vendor vendor && yard.RemoveVendor(vendor)) return true;
                    if (notifyOnFail) Notice(FullInventoryReason);
                    return false;

                case RemovalKind.Unloader:
                    if (target.Object is Unloader unloader && yard.RemoveUnloader(unloader)) return true;
                    if (notifyOnFail) Notice(FullInventoryReason);
                    return false;

                case RemovalKind.Furnace:
                    if (target.Object is Furnace furnace && yard.RemoveFurnace(furnace)) return true;
                    if (notifyOnFail) Notice(FullInventoryReason);
                    return false;

                case RemovalKind.Caster:
                    if (target.Object is Caster caster && yard.RemoveCaster(caster)) return true;
                    if (notifyOnFail) Notice(FullInventoryReason);
                    return false;

                case RemovalKind.Combiner:
                    if (target.Object is Combiner combiner && yard.RemoveCombiner(combiner)) return true;
                    if (notifyOnFail) Notice(FullInventoryReason);
                    return false;

                default:
                    return false;
            }
        }

        /// <summary>우클릭 — 선택과 흔드는 중인 예약 철거를 전부 취소. 모드·조준은 그대로다.</summary>
        public void HandleDemolitionCancel()
        {
            if (!DemolitionMode) return;
            demolitionSelection.Clear();
            pendingRemovals.Clear();
        }

        /// <summary>
        /// Shift 를 누른 채 시선을 옮기면 지나간 칸의 철거 대상이 선택에 쌓인다(같은 것을 두 번 넣지 않는다).
        /// 매 프레임 지금 조준만 보므로 — 배치·(예전) 철거 홀드의 칸-사이 보간과 달리 — 아주 빠르게 휘두르면
        /// 사이 칸을 놓칠 수 있다. 새 기능이라 기존 보간 장치를 끌어오지 않았다(9절).
        /// </summary>
        public void HandleDemolitionSweep()
        {
            if (!DemolitionMode) return;
            if (!TryGetRemovalTarget(out var target)) return;
            if (IsPending(target)) return;   // 이미 흔들리는 중 — 다시 선택해 봐야 없어질 것이다
            foreach (var existing in demolitionSelection)
                if (existing.SameAs(target)) return;
            demolitionSelection.Add(target);
        }

        /// <summary>철거 모드의 화면 안내(조준 안내 자리). 선택 개수 → 지금 조준한 것의 이름 → 아무것도 없음, 순서.</summary>
        string DemolitionStatus()
        {
            if (demolitionSelection.Count > 0)
                return $"철거 모드 — {demolitionSelection.Count}개 선택됨";
            if (pendingRemovals.Count > 0)
                return $"철거 모드 — {pendingRemovals.Count}개 철거 중 (우클릭 취소)";
            if (TryGetRemovalTarget(out var target))
                return $"철거 모드 — {target.DisplayName}";
            return "철거 모드 — 철거할 것을 조준하라";
        }

        /// <summary>
        /// 철거 모드의 미리보기. 설치 고스트와 **같은 그리기**(PlacementGhost.Show*, GameObject 없음)를 빨강으로
        /// 재사용한다 — allowed:false 를 주면 그 종류의 실물 크기 그대로 빨간 판이 된다. 선택 전부 + 지금 조준
        /// (선택에 없으면)을 이번 프레임에 그린다. 매 프레임 Hide 부터 해서, 그릴 것이 없으면 지난 프레임이 안 남는다.
        /// UpdateGhost 처럼 public 이다 — Interactor.enabled=false 인 테스트 리그가 프레임타임을 직접 잰다.
        /// </summary>
        public void UpdateDemolitionHighlight()
        {
            if (ghost == null || yard == null) return;
            ghost.Hide();

            foreach (var t in demolitionSelection) DrawRemovalHighlight(t);

            float now = Time.time;
            foreach (var p in pendingRemovals) DrawRemovalHighlight(p.Target, ShakeOffsetFor(p, now));

            if (TryGetRemovalTarget(out var aim))
            {
                bool alreadyShown = IsPending(aim);
                if (!alreadyShown) foreach (var t in demolitionSelection) if (t.SameAs(aim)) { alreadyShown = true; break; }
                if (!alreadyShown) DrawRemovalHighlight(aim);
            }
        }

        void DrawRemovalHighlight(in RemovalTarget target, Vector3 shake = default)
        {
            switch (target.Kind)
            {
                case RemovalKind.Vehicle:
                    // 차량의 실제 위치·방향 그대로 (수레는 레일 중심에 그리지만 차량은 자유 주행이라 서 있는 자리가 곧 자리다)
                    if (target.Object is Vehicle shown && shown.IsPlaced)
                        ghost.ShowVehicle(shown.Foot + Vector3.up * Vehicle.BodyCenterOffsetY(shown.Kind), shown.transform.eulerAngles.y,
                                          VehicleSpec.BodySize(shown.Kind), false, target.DisplayName, shake);
                    return;
                case RemovalKind.Cart:
                    if (yard.Rails != null && yard.Rails.TryGet(target.Cell, out var cartPiece))
                        ghost.ShowCart(target.Cell, RailNetwork.CenterPoint(cartPiece), false, target.DisplayName, shake);
                    return;
                case RemovalKind.Conveyor:
                {
                    int i = yard.Conveyors != null ? yard.Conveyors.IndexAt(target.Cell) : -1;
                    if (i < 0) return;
                    ghost.ShowConveyor(target.Cell, yard.Conveyors.KindOf(i), yard.Conveyors.FacingOf(i), yard.Conveyors.LiftsUp(i), false, target.DisplayName, shake);
                    return;
                }
                case RemovalKind.Rail:
                {
                    if (yard.Rails == null || !yard.Rails.TryGet(target.Cell, out var piece)) return;
                    int mask = yard.Rails.ConnectionMask(piece);
                    ghost.ShowRail(piece, mask, false, target.DisplayName, shake);
                    return;
                }
                case RemovalKind.Extractor:
                    if (target.Object is Extractor extractor)
                        ghost.ShowExtractor(extractor.VeinOrigin, extractor.Tier, false, target.DisplayName, shake);
                    return;
                case RemovalKind.Box:
                    ghost.ShowBox(target.Cell, false, target.DisplayName, shake,
                                  target.Object is StorageBox removing ? removing.Tier : StorageTier.Box);
                    return;
                case RemovalKind.Lever:
                    ghost.ShowLever(target.Cell, false, target.DisplayName, shake);
                    return;
                case RemovalKind.Dock:
                    ghost.ShowDock(target.Cell, false, target.DisplayName, shake);
                    return;
                case RemovalKind.Vendor:
                    ghost.ShowVendor(target.Cell, false, target.DisplayName, shake);
                    return;
                case RemovalKind.Unloader:
                    if (target.Object is Unloader removingUnloader)
                        ghost.ShowUnloader(target.Cell, removingUnloader.Facing, removingUnloader.IntakeMask, false, target.DisplayName, shake);
                    return;
                case RemovalKind.Furnace:
                    ghost.ShowFurnace(target.Cell, false, target.DisplayName, shake);
                    return;
                case RemovalKind.Caster:
                    ghost.ShowCaster(target.Cell, false, target.DisplayName, shake);
                    return;
                case RemovalKind.Combiner:
                    ghost.ShowCombiner(target.Cell, false, target.DisplayName, shake);
                    return;
            }
        }

        // ── Q 홀드 보간 (그대로) ──────────────────────────────────────────────

        [Tooltip("Q 홀드가 한 프레임에 이 칸 수까지 뛰면 사이를 채운다. 더 멀면 '다른 곳을 봤다' 로 본다.")]
        public int sweepFillMaxCells = 4;

        Vector3Int placeSeed;
        bool hasPlaceSeed;
        bool flattenInputHeld;
        readonly System.Collections.Generic.List<Vector3Int> betweenCells = new System.Collections.Generic.List<Vector3Int>();

        void SeedPlaceHold(Vector3Int cell) { placeSeed = cell; hasPlaceSeed = true; }

        void EndFlattenInput()
        {
            flattenInputHeld = false;
            ReleasePlaceHold();
        }

        /// <summary>
        /// Q나 평탄화 우클릭을 놓았거나 사슬이 끊겼다. 다음 칸은 새 사슬에서 시작한다.
        /// 평탄화 홀드의 대기열과 "마지막으로 칸을 끝낸 카메라 자세" 도 같이 잊는다 — 새 홀드는 첫 칸부터 다시 센다.
        /// 45° 비탈 히스테리시스의 직전 칸은 고스트도 쓰므로 유지한다.
        /// </summary>
        public void ReleasePlaceHold()
        {
            hasPlaceSeed = false;
            flattenQueueHead = 0;
            flattenQueue.Clear();
            flattenPoseValid = false;
        }

        /// <summary>
        /// a 와 b 사이의 칸(둘 다 제외) — **씨앗 a 의 줄을 따라**, 벨트가 흐르는 축(<paramref name="axis"/>)으로.
        /// 같은 높이이고, 축 방향 거리가 2 이상 sweepFillMaxCells 이하이고, 축에 수직인 어긋남이 <paramref name="maxDrift"/>
        /// 이하일 때만 true. 사이 칸은 a 의 수직 좌표를 유지한다(행 고정) — 두 조준 칸을 그냥 직선으로 이으면 yaw 가 축에서
        /// 몇 도만 벗어나도 대각 계단이 생기고, 같은 방향 벨트끼리는 대각으로 이어지지 않아 "채워졌는데 안 흐르는" 줄이 된다.
        /// 수직 어긋남이 maxDrift 를 넘으면 다른 줄을 본 것이다 — 채우지 않는다.
        /// </summary>
        bool CollectBetween(Vector3Int a, Vector3Int b, Facing axis, int maxDrift, System.Collections.Generic.List<Vector3Int> into)
        {
            into.Clear();
            if (a.y != b.y) return false;
            bool alongZ = axis == Facing.North || axis == Facing.South;
            int along = alongZ ? b.z - a.z : b.x - a.x;
            int drift = alongZ ? b.x - a.x : b.z - a.z;
            int n = Mathf.Abs(along);
            if (n < 2 || n > sweepFillMaxCells) return false;
            if (Mathf.Abs(drift) > maxDrift) return false;

            int step = along > 0 ? 1 : -1;
            for (int i = 1; i < n; i++)
                into.Add(alongZ ? new Vector3Int(a.x, a.y, a.z + step * i) : new Vector3Int(a.x + step * i, a.y, a.z));
            return true;
        }

        // ── 평탄화 도구 (B-2) ─────────────────────────────────────────────────
        //
        // 핫바에서 고르고 Q 로 쓴다 (소모하지 않는다). **고른 칸이 곧 쓰는 것**이라(SPEC 13장) 설치물과 같은 계통(TryGetPlan → 안내 · 고스트 · Q · Q 홀드)을 탄다.
        // 고스트와 우클릭은 TerrainFlattener.Plan을 공유한다. 평탄화는 즉시 적용이다.
        bool FlattenSelected => hotbar != null && hotbar.Current.Type == ItemType.Flattener;
        bool CanUseFlattenInput => FlattenSelected && !DemolitionMode && !ModalOpen && (controller == null || !controller.IsRiding);

        /// <summary>지상 평면(x&lt;0 프리미티브 박스)을 겨눴다 — 밀도 지형이 아니라 다듬을 게 없다.</summary>
        public const string FlattenGroundReason = "지상은 다듬을 수 없다";

        /// <summary>
        /// 머리 위 칸(c+1)의 일부가 못 다듬는 재질(다른 광맥 · 바닥 암반 · 티어 모자란 암반)이라 그대로 남는다 — 칸 자체는 다듬어진다(<see cref="FlattenPlan.HeadroomLimited"/>).
        /// 고스트 사유(초록인데도 보인다) · 안내 · 쓴 뒤의 결과 안내가 **이 문구 한 곳**을 쓴다.
        /// </summary>
        public const string FlattenHeadroomReason = "머리 위 칸 일부는 못 비운다";

        public const string FlattenAlreadyFlatNotice = "이미 평평하다";

        [Tooltip("우클릭 홀드 평탄화가 한 프레임에 실제로 지형을 바꾸는 칸 수 상한 — 넘치는 칸은 다음 프레임으로 미룬다. 기본 4 = 계단 보간이 한 프레임에 낼 수 있는 최대 칸 수(사이 3 + 지금 1, sweepFillMaxCells=4)라 " +
                 "기본 설정에서는 걸리지 않고, sweepFillMaxCells 를 키워도 프레임 비용이 늘지 않게 막는다. 실측(깊이 20 단단한 돌 속 가로 한 줄, 청크 경계 걸침, 재메쉬 포함): " +
                 "비용은 칸 수가 아니라 건드린 청크 수에 비례한다 — 1~3칸 청크 4개 0.6ms / 4~8칸 청크 8개 1.1~1.3ms. 칸 하나 최악 3.3ms(S1, 병렬 CPU 경합 중 측정)를 청크 수 비율로 늘려도 4칸 < 7ms.")]
        public int flattenMaxCellsPerFrame = 4;

        [Tooltip("우클릭 홀드 평탄화: 칸을 하나 끝낸 뒤 카메라가 이 거리(m) 안에서 그대로면 새 칸을 안 잡는다.")]
        public float flattenHoldMoveMeters = 0.05f;

        [Tooltip("위와 같다 — 카메라 회전 한계(도).")]
        public float flattenHoldTurnDegrees = 0.5f;

        /// <summary>법선의 y 성분과 수평 지배 성분이 이 안으로 비슷하면 45° 비탈로 보고 직전 칸을 유지한다 (<see cref="StabilizeFlattenCell"/>).</summary>
        public const float FlattenTieBand = 0.1f;

        /// <summary>히스테리시스가 직전 칸을 붙드는 반경(m) — 맞은 점이 직전 프레임의 맞은 점에서 이 안일 때만 "같은 자리를 흔들며 보는 것" 으로 본다.</summary>
        public const float FlattenStickyMeters = 0.5f;

        const int flattenQueueLimit = 32;

        /// <summary>진단용 누계. 평탄화가 실제로 지형을 바꾼 칸 수 / 그때 인벤에 들어간 광석 수 — 연속 평탄화·폭주 방지 테스트가 센다.</summary>
        public int flattenedCells;
        public int flattenedOreItems;

        /// <summary>조준 칸의 계획 (<see cref="TryGetPlan"/> 이 매번 덮어쓴다) · 보간으로 지나간 칸을 처리하는 scratch 계획. 둘을 갈라야 사이 칸 계획이 조준 칸 계획의 Cell 을 덮지 않는다.</summary>
        readonly FlattenPlan aimFlattenPlan = new FlattenPlan();
        readonly FlattenPlan holdFlattenPlan = new FlattenPlan();

        /// <summary>홀드가 끝낼 칸 대기열. 프레임당 상한을 넘는 칸은 다음 프레임에 이어서 한다.</summary>
        readonly System.Collections.Generic.List<Vector3Int> flattenQueue = new System.Collections.Generic.List<Vector3Int>();
        int flattenQueueHead;

        /// <summary>마지막으로 칸을 끝낸 순간의 카메라 자세 — 이 자세에서 안 움직였으면 새 칸을 안 잡는다.</summary>
        bool flattenPoseValid;
        Vector3 flattenPosePosition;
        Quaternion flattenPoseRotation;

        /// <summary>45° 비탈 히스테리시스: 직전 평탄화 조준 칸.</summary>
        bool flattenAimRemembered;
        Vector3Int flattenAimCell;
        Vector3 flattenAimPoint;

        string flattenResult;
        float flattenResultUntil;
        int flattenHintKey = -1;
        string flattenHintText;

        CharacterController body;

        /// <summary>평탄화가 읽는 바깥 상태 — 곡괭이 · 인벤 · 광석 회계(굴착과 같은 인스턴스) · 설치물 보호 · 서 있는 플레이어 캡슐 · 설치된 차량 캡슐들.</summary>
        FlattenContext FlattenContextNow()
        {
            if (body == null && controller != null) body = controller.GetComponent<CharacterController>();
            var ctx = FlattenContext.Of(miner, body);
            if (ctx.Protection == null) ctx.Protection = yard;   // 미너에 아직 안 이어진 리그에서도 설치물 칸은 지킨다
            if (vehicles != null) { vehicles.Capsules(vehicleCapsules); ctx.Vehicles = vehicleCapsules; }   // 차 몸 안에 고체를 채우지 않는다
            return ctx;
        }

        /// <summary>
        /// 평탄화 도구를 든 <see cref="TryGetPlan"/>. 지형을 겨눴을 때만 계획이 선다 — 지상 평면 · 입구 경사로는 거부 문구를 준다.
        /// </summary>
        void PlanFlatten(ref PlacePlan plan)
        {
            if (!TryGetAim(out var aim))
            {
                flattenAimRemembered = false;
                plan.Allowed = false;
                plan.Reason = AimReason;
                return;
            }

            plan.HasCell = true;
            plan.Cell = StabilizeFlattenCell(aim);
            if (aim.Source != AimSource.Terrain)
            {
                plan.Allowed = false;
                plan.Reason = aim.Source == AimSource.GroundPlane ? FlattenGroundReason : TerrainFlattener.RampColumnReason;
                return;
            }
            if (world == null)
            {
                plan.Allowed = false;
                plan.Reason = AimReason;
                return;
            }

            var flatten = TerrainFlattener.Plan(world, plan.Cell, FlattenContextNow(), aimFlattenPlan);
            plan.Flatten = flatten;
            plan.Allowed = flatten.Ok && plan.Stock > 0;
            plan.Reason = flatten.Ok ? (flatten.HeadroomLimited && !flatten.AlreadyFlat ? FlattenHeadroomReason : null) : flatten.Reason;
        }

        /// <summary>
        /// **45° 비탈 흔들림 거르기.** <see cref="AimCell.FromHit"/> 의 지배 축은 정확히 45° 에서 바닥(위 칸) ↔ 옆(비탈 아래 이웃 칸)으로 뛴다 — 시선이 조금만 흔들려도 칸이 오간다
        /// (AimCellEquivalenceTests 가 센 값). 평탄화 계단이 정규적으로 만드는 모양이라 도구 쪽이 거른다: 법선의 y 성분과 수평 지배 성분이 <see cref="FlattenTieBand"/> 안으로
        /// 비슷하면 두 후보(바닥 쪽 · 옆쪽) 중 **직전 칸과 같은 것**이 있고 맞은 점이 직전 점 근처(<see cref="FlattenStickyMeters"/>)일 때 직전 칸을 유지한다.
        /// 설치물(컨베이어·레일)은 이걸 안 탄다 — 순수 <see cref="AimCell.FromHit"/> 그대로다.
        /// </summary>
        Vector3Int StabilizeFlattenCell(in AimInfo aim)
        {
            Vector3Int cell = aim.Cell;
            if (aim.Source != AimSource.Terrain)
            {
                flattenAimRemembered = false;
                return cell;
            }

            if (flattenAimRemembered && cell != flattenAimCell
                && (aim.Point - flattenAimPoint).sqrMagnitude <= FlattenStickyMeters * FlattenStickyMeters)
            {
                Vector3 n = aim.Normal;
                float ay = Mathf.Abs(n.y);
                float ah = Mathf.Max(Mathf.Abs(n.x), Mathf.Abs(n.z));
                if (Mathf.Max(ay, ah) > 0.3f && Mathf.Abs(ay - ah) <= FlattenTieBand)
                {
                    // 같은 맞은 점을 바닥으로 읽은 칸 / 옆(벽 앞)으로 읽은 칸. 직전 칸이 둘 중 하나면 그 칸을 그대로 둔다.
                    // 맞은 점이 직전 점에서 FlattenStickyMeters 안일 때만 — 시선이 다음 칸으로 실제로 옮겨 갔는데(비탈 위 다음 칸의 "옆 읽기" 는 직전 칸과 겹친다) 붙들면 안 된다.
                    Vector3Int floorReading = AimCell.FromHit(aim.Point, new Vector3(0f, n.y, 0f));
                    Vector3Int sideReading = AimCell.FromHit(aim.Point, new Vector3(n.x, 0f, n.z));
                    if (floorReading == flattenAimCell || sideReading == flattenAimCell) cell = flattenAimCell;
                }
            }

            flattenAimCell = cell;
            flattenAimPoint = aim.Point;
            flattenAimRemembered = true;
            return cell;
        }

        /// <summary>쓸 칸의 채울 바닥 판 두께(m). 칸 바닥 평면 아래로 밀도가 올라가는 표본 층의 깊이 — 아무것도 안 채우면 0.</summary>
        static float FillDepthOf(FlattenPlan flatten, Vector3Int cell)
        {
            PlacementGround.Base(cell, out _, out int j0, out _);
            int lowest = j0;
            for (int c = 0; c < flatten.ChangeCount; c++)
            {
                ref readonly FlattenChange change = ref flatten.Changes[c];
                if (change.J < lowest && change.NewDensity > change.OldDensity) lowest = change.J;
            }
            return (j0 - lowest) * WorldSettings.SampleSize;
        }

        /// <summary>평탄화 우클릭 시작. 거부된 칸도 홀드 보간의 시작점으로 기억한다.</summary>
        public void HandleFlatten()
        {
            if (!CanUseFlattenInput || !TryGetPlan(out var plan)) return;
            if (plan.HasCell) SeedPlaceHold(plan.Cell);
            else ReleasePlaceHold();

            if (plan.Stock <= 0)
            {
                Notice($"{plan.Pick.DisplayName} {OutOfStockHint(plan.Pick)}");
                return;
            }
            if (!plan.Allowed)
            {
                Notice(plan.Reason ?? "여기는 다듬을 수 없다");
                return;
            }
            UseFlattener(plan);
        }

        void UseFlattener(in PlacePlan plan)
        {
            var flatten = plan.Flatten;
            if (flatten == null || world == null) return;
            if (flatten.AlreadyFlat)
            {
                Notice(FlattenAlreadyFlatNotice);
                return;
            }
            if (!TerrainFlattener.Apply(world, flatten, FlattenContextNow()))
            {
                Notice(flatten.Reason ?? "여기엔 쓸 수 없다");
                return;
            }

            flattenedCells++;
            flattenedOreItems += flatten.OreItemsGained;
            RememberFlattenPose();
            ShowFlattenResult(flatten.OreItemsGained, flatten.HeadroomLimited);
        }

        /// <summary>
        /// 우클릭 홀드. 조준이 지나가는 칸마다 다듬는다.
        ///  1) **계단 보간** — 직전 칸과 지금 칸이 2~<see cref="sweepFillMaxCells"/> 칸 떨어져 있으면 사이 칸의 높이를 칸마다 선형 보간해 채운다 (<see cref="CollectBetweenFlatten"/>).
        ///  2) **프레임당 상한** — 실제로 지형을 바꾸는 칸이 <see cref="flattenMaxCellsPerFrame"/> 를 넘으면 나머지는 다음 프레임으로 미룬다.
        ///  3) **정지 카메라 폭주 방지** — 칸을 끝낸 뒤 카메라가 안 움직였으면 새 칸을 안 잡는다. 안 그러면 평탄화가 비운 자리 너머의 더 먼 면을 레이가 맞혀
        ///     사거리 끝까지 한 칸씩 행진한다.
        /// 막힌 칸(광맥 · 설치물 · 서 있는 자리 …)과 이미 평평한 칸은 조용히 건너뛴다 — 컨베이어 보간과 같은 정책이다. 조준을 잃거나 지상·경사로를 보면 사슬이 끊긴다.
        /// </summary>
        public void HandleContinuousFlatten()
        {
            if (world == null || !CanUseFlattenInput) return;
            if (!TryGetPlan(out var plan) || !plan.HasCell || plan.Flatten == null) { ReleasePlaceHold(); return; }

            // 대기열은 카메라가 정지해 있어도 비운다 (이미 잡은 칸이다). 새 칸을 잡는 것만 카메라가 움직였을 때다.
            bool takeNew = !flattenPoseValid || FlattenCameraMoved();
            if (takeNew && plan.Stock > 0)
            {
                if (hasPlaceSeed && placeSeed != plan.Cell && CollectBetweenFlatten(placeSeed, plan.Cell, FacingNow(), 1, betweenCells))
                    foreach (var c in betweenCells) EnqueueFlatten(c);
                EnqueueFlatten(plan.Cell);
                SeedPlaceHold(plan.Cell);
            }
            DrainFlattenQueue();
        }

        void EnqueueFlatten(Vector3Int cell)
        {
            if (flattenQueue.Count - flattenQueueHead >= flattenQueueLimit) flattenQueueHead++;   // 한도를 넘으면 가장 오래된 칸을 버린다
            flattenQueue.Add(cell);
        }

        void DrainFlattenQueue()
        {
            int budget = Mathf.Max(1, flattenMaxCellsPerFrame);
            var ctx = FlattenContextNow();
            int applied = 0, ore = 0;
            bool headroomLimited = false;

            while (flattenQueueHead < flattenQueue.Count && applied < budget)
            {
                Vector3Int cell = flattenQueue[flattenQueueHead++];
                var flatten = TerrainFlattener.Plan(world, cell, ctx, holdFlattenPlan);
                if (!flatten.Ok || flatten.AlreadyFlat) continue;   // 거부된 칸 · 이미 평평한 칸: 조용히 건너뛴다 (재메쉬 비용도 없다)
                if (!TerrainFlattener.Apply(world, flatten, ctx)) continue;

                applied++;
                flattenedCells++;
                flattenedOreItems += flatten.OreItemsGained;
                ore += flatten.OreItemsGained;
                headroomLimited |= flatten.HeadroomLimited;
            }

            if (flattenQueueHead >= flattenQueue.Count)
            {
                flattenQueue.Clear();
                flattenQueueHead = 0;
            }
            if (applied > 0)
            {
                RememberFlattenPose();
                ShowFlattenResult(ore, headroomLimited);
            }
        }

        void RememberFlattenPose()
        {
            if (miner == null || miner.cam == null) return;
            var t = miner.cam.transform;
            flattenPosePosition = t.position;
            flattenPoseRotation = t.rotation;
            flattenPoseValid = true;
        }

        /// <summary>칸을 끝낸 순간의 자세에서 카메라가 움직였는가 (직전 프레임이 아니라 **끝낸 순간** 기준이라 천천히 쓸어도 문턱을 넘으면 다음 칸을 잡는다).</summary>
        bool FlattenCameraMoved()
        {
            if (miner == null || miner.cam == null) return false;
            var t = miner.cam.transform;
            return (t.position - flattenPosePosition).sqrMagnitude > flattenHoldMoveMeters * flattenHoldMoveMeters
                   || Quaternion.Angle(t.rotation, flattenPoseRotation) > flattenHoldTurnDegrees;
        }

        /// <summary>
        /// <see cref="CollectBetween"/> 의 평탄화판 — 계단을 만들려면 직전·현재 칸의 높이가 달라도 된다. 사이 칸의 높이는 칸마다 **선형 보간**(반올림은 위로)한다.
        /// 거리·어긋남 규칙은 레일판과 같고(2 ≤ n ≤ <see cref="sweepFillMaxCells"/>, 축에 수직인 어긋남 ≤ <paramref name="maxDrift"/>, 줄은 씨앗 a 의 줄),
        /// 높이 차는 칸 수(n)를 넘으면 안 된다 — 45° 보다 가파르면 비탈이 아니라 "다른 곳을 봤다" 이다.
        /// </summary>
        bool CollectBetweenFlatten(Vector3Int a, Vector3Int b, Facing axis, int maxDrift, System.Collections.Generic.List<Vector3Int> into)
        {
            into.Clear();
            bool alongZ = axis == Facing.North || axis == Facing.South;
            int along = alongZ ? b.z - a.z : b.x - a.x;
            int drift = alongZ ? b.x - a.x : b.z - a.z;
            int n = Mathf.Abs(along);
            if (n < 2 || n > sweepFillMaxCells) return false;
            if (Mathf.Abs(drift) > maxDrift) return false;
            int dy = b.y - a.y;
            if (Mathf.Abs(dy) > n) return false;

            int step = along > 0 ? 1 : -1;
            for (int i = 1; i < n; i++)
            {
                int x = alongZ ? a.x : a.x + step * i;
                int z = alongZ ? a.z + step * i : a.z;
                int y = a.y + Mathf.FloorToInt(dy * (float)i / n + 0.5f);   // RoundToInt 는 .5 를 짝수로 보내 계단이 한쪽으로 쏠린다
                into.Add(new Vector3Int(x, y, z));
            }
            return true;
        }

        /// <summary>
        /// 쓴 뒤의 결과 안내 — "평탄화 — 광석 +n". 머리 위 일부를 못 비웠으면 같은 문구(<see cref="FlattenHeadroomReason"/>)를 덧붙인다.
        /// 1.5초(<see cref="noticeHoldSeconds"/>) 동안 방금 다듬은 칸을 그대로 보고 있으면 상시 안내가 "(이미 평평)" 대신 이 결과를 보인다 —
        /// 다른 칸을 보면 그 칸의 예측·거부 사유가 먼저다 (<see cref="FlattenAllowedHint"/>).
        /// </summary>
        void ShowFlattenResult(int oreItems, bool headroomLimited)
        {
            string text = oreItems > 0 ? $"평탄화 — 광석 +{oreItems}" : "평탄화";
            if (headroomLimited) text += $" ({FlattenHeadroomReason})";
            flattenResult = text;
            flattenResultUntil = Time.unscaledTime + noticeHoldSeconds;
            Notice(text);
        }

        /// <summary>
        /// 평탄화 도구를 들고 쓸 수 있는 칸을 겨눴을 때의 상시 안내. 방금 쓴 결과가 남아 있으면 그것, 아니면 "[우클릭] 평탄화 도구" 에 무엇이 일어날지를 괄호로
        /// (이미 평평 · 광석 +n · 머리 위 일부를 못 비움). 문구는 값이 바뀔 때만 만든다 — 프레임마다 도는 경로라 할당이 없어야 한다.
        /// </summary>
        string FlattenAllowedHint(FlattenPlan flatten)
        {
            bool already = flatten != null && flatten.AlreadyFlat;

            // 방금 다듬은 칸을 그대로 보고 있으면 "(이미 평평)" 보다 결과("평탄화 — 광석 +n")가 더 말이 된다. 다른 칸을 보면 그 칸의 예측이 먼저다.
            if (already && flattenResult != null && Time.unscaledTime < flattenResultUntil) return flattenResult;

            int ore = flatten != null && !already ? flatten.PredictedOreItems : 0;
            bool limited = flatten != null && flatten.HeadroomLimited && !already;
            int key = (already ? 1 : 0) | (limited ? 2 : 0) | (ore << 2);
            if (key != flattenHintKey)
            {
                flattenHintKey = key;
                string name = ItemDatabase.DisplayName(ItemType.Flattener);
                if (already) flattenHintText = $"[우클릭] {name} (이미 평평)";
                else if (ore > 0 && limited) flattenHintText = $"[우클릭] {name} (광석 +{ore} · {FlattenHeadroomReason})";
                else if (ore > 0) flattenHintText = $"[우클릭] {name} (광석 +{ore})";
                else if (limited) flattenHintText = $"[우클릭] {name} ({FlattenHeadroomReason})";
                else flattenHintText = $"[우클릭] {name}";
            }
            return flattenHintText;
        }

        public const string FullInventoryReason = "인벤이 가득 차서 회수할 수 없다";

        /// <summary>진단용 누계. 연속 설치·철거가 실제로 반복됐는지 테스트가 센다.</summary>
        public int placedConveyors;
        public int removedConveyors;

        /// <summary>광맥을 조준 중인가 — 조준 재질(<c>TargetType</c>)이 광맥이다. 원점까지 필요하면 <see cref="TryGetAimedVein"/>.</summary>
        public bool AimingAtVein() =>
            miner != null && miner.HasTarget && VeinDistribution.IsVein(miner.TargetType);

        /// <summary>
        /// 조준한 광맥의 원점·종류. 광맥을 안 보고 있으면 false. 고스트·안내·Q 가 전부 이 하나를 쓴다 —
        /// 조준점에서 가장 가까운 고체 표본의 칸으로 찾으므로(<see cref="Extractor.TryFindAimedVein"/>) 가장자리 껍질에서도 조준 재질과 같은 광맥을 가리킨다.
        /// 단 원점은 월드가 아는 광맥(자연 해시 · 세이브가 되살린 치트 원점 표)만 나온다 — 표에 없는 재질만의 광맥은 <see cref="AimingAtVein"/> 이 참이어도 false 다.
        /// </summary>
        public bool TryGetAimedVein(out Vector3Int origin, out Voxel.BlockType type)
        {
            origin = default;
            type = Voxel.BlockType.Air;
            if (miner == null || !miner.HasTarget || world == null) return false;
            return Extractor.TryFindAimedVein(world, miner.TargetPoint, miner.TargetNormalF, out origin, out type);
        }

        /// <summary>
        /// TAB — 인벤토리. **모달이다** — 커서를 풀고 이동·굴착을 막는다.
        ///
        /// 예전 재고 패널은 읽기 전용이라 멈추지 않았다. 이제는 클릭으로 핫바를 배치하므로
        /// 커서가 풀려야 하고, 커서가 풀리면 조작은 반드시 막아야 한다
        /// (안 그러면 좌클릭이 커서를 도로 잠그고 굴착이 시작된다).
        ///
        /// 다른 모달(상점·수레·설치물·ESC 메뉴)이 열려 있으면 열지 않는다. 둘이 겹치면 아래쪽 버튼으로 클릭이 샌다.
        /// </summary>
        public void ToggleInventory()
        {
            if (inventoryPanel == null) return;
            if (!inventoryPanel.IsOpen && ModalOpen) return;
            SetInventoryOpen(!inventoryPanel.IsOpen);
        }

        public void SetInventoryOpen(bool open)
        {
            if (inventoryPanel == null) return;
            if (ShowModal(inventoryPanel, open) && open) HideWorldPrompts();
        }

        /// <summary>
        /// 모달을 여닫는 **유일한 경로**. 게이트가 배타(한 번에 하나)·커서·조작·크로스헤어를 정한다.
        /// 열기가 거부되면(다른 모달이 열려 있다) false. 게이트가 없는 리그에서는 뷰만 여닫는다.
        /// 2c 의 레버·하역장 UI 도 IModalView 를 구현하고 Gate.Register 한 뒤 이걸로 여닫으면 된다.
        /// </summary>
        bool ShowModal(IModalView view, bool open)
        {
            if (view == null) return false;
            if (gate != null) return open ? gate.TryOpen(view) : gate.Close(view);
            if (open) view.Open(); else view.Close();
            return true;
        }

        /// <summary>조준 안내와 홀드 안내를 감춘다. 모달이 열린 동안은 둘 다 갱신되지 않는 낡은 정보다.</summary>
        void HideWorldPrompts()
        {
            if (hud == null) return;
            hud.HideBlocker();
            hud.HideHold();
            explicitNoticeUntil = -1f;   // 모달 위에 누른 사유가 남지 않게
            noticeOverHintsUntil = -1f;
        }

        /// <summary>
        /// 추출기 패널에 그릴 행. 그 추출기가 내는 광종 하나뿐이다 —
        /// 나머지 세 행은 영원히 0이고 버튼을 눌러도 아무 일이 없다.
        /// 산출물을 모르면(설치 전) 걸러내지 않는다.
        /// </summary>
        static ItemType[] VisibleItemsOf(Extractor extractor)
        {
            var produced = extractor.Produced;
            return produced == ItemType.None ? null : new[] { produced };
        }

        /// <summary>추출기/상자 인벤을 연다. 상점·수레와 같은 방식으로 조작을 막는다.</summary>
        public void SetMachineOpen(bool open, Inventory contents, string title = "상자", bool allowPut = true,
                                  ItemType[] visibleItems = null, System.Func<string> status = null)
        {
            if (machineView == null) return;

            openVehicle = null;   // 차량 인벤을 보여 주는 쪽(OpenVehicleInventory)이 열린 뒤에 다시 적는다 — 다른 걸 열거나 닫으면 차량 묶음이 풀린다
            if (open)
            {
                if (contents == null || playerInventory == null) return;
                if (gate != null && gate.AnyOpen && !machineView.IsOpen) return;   // 다른 모달 위에는 열지 않는다 (Bind 전에 거른다)
                machineView.Bind(playerInventory, contents, title, allowPut, visibleItems, status);   // Bind 가 Close 를 부르므로 Open 앞이어야 한다
            }
            ShowModal(machineView, open);
        }

        public void SetCartOpen(bool open)
        {
            if (cartView == null) return;
            ShowModal(cartView, open);
        }

        // ── 2c 레버 / 하역장 ──

        /// <summary>레버 UI 를 연다(lever != null) / 닫는다(null). 상점·수레와 같은 모달 규칙.</summary>
        public void SetLeverOpen(Lever lever)
        {
            if (leverView == null) return;
            if (lever != null)
            {
                if (gate != null && gate.AnyOpen && !leverView.IsOpen) return;
                openLever = lever;
                leverError = null;
                // 거부 사유는 창 안에 — 모달이 열린 동안 HUD 안내(Notice)는 매 프레임 지워져 보이지 않는다.
                leverView.Status = () => (yard != null ? yard.LeverStatus(openLever) : "") +
                                         (leverError != null ? "\n" + leverError : "");
                leverView.CanRide = () => CanRideCart();
                leverView.RideReason = () => RideBlockedReason();
                leverView.OnDepart = ride => DepartFromLever(ride);
                leverView.OnClose = () => SetLeverOpen(null);
                ShowModal(leverView, true);
            }
            else
            {
                ShowModal(leverView, false);
                openLever = null;
            }
        }

        /// <summary>하역장 UI. 상태를 읽는 창이라 Bind 로 제목·상태만 넣는다.</summary>
        public void SetDockOpen(Dock dock)
        {
            if (dockView == null) return;
            if (dock != null)
            {
                if (gate != null && gate.AnyOpen && !dockView.IsOpen) return;
                openDock = dock;
                dockView.Bind(dock.Mode == DockMode.Load ? "적재장" : "하역장", () => yard != null ? yard.DockStatus(openDock) : "");
                dockView.OnClose = () => SetDockOpen(null);
                ShowModal(dockView, true);
            }
            else
            {
                ShowModal(dockView, false);
                openDock = null;
            }
        }

        public Lever OpenLever => openLever;
        public Dock OpenDock => openDock;

        // ── 2d-1 자동 판매기 / 정밀 컨베이어 ──

        /// <summary>판매기 UI. 상태를 읽기만 하는 창이라 DockView 를 그대로 다른 인스턴스로 쓴다.</summary>
        public void SetVendorOpen(Vendor vendor)
        {
            if (vendorView == null) return;
            if (vendor != null)
            {
                if (gate != null && gate.AnyOpen && !vendorView.IsOpen) return;
                openVendor = vendor;
                vendorView.Bind("자동 판매기", () => yard != null ? yard.VendorStatus(openVendor) : "");
                vendorView.OnClose = () => SetVendorOpen(null);
                ShowModal(vendorView, true);
            }
            else
            {
                ShowModal(vendorView, false);
                openVendor = null;
            }
        }

        public Vendor OpenVendor => openVendor;

        /// <summary>
        /// 조준 칸(설치와 같은 계산)에 정밀 컨베이어가 있으면 그 칸. 벨트는 콜라이더가 없어 조준 레이가
        /// 그대로 바닥을 맞히므로, 설치 자리 계산(TryGetAimCell)이 곧 "지금 서 있는 벨트 칸" 이기도 하다.
        /// </summary>
        public bool TryGetAimPrecisionConveyor(out Vector3Int cell)
        {
            cell = default;
            if (yard == null || yard.Conveyors == null) return false;
            if (!TryGetAimCell(out cell)) return false;
            int i = yard.Conveyors.IndexAt(cell);
            if (i < 0) return false;
            var kind = yard.Conveyors.KindOf(i);
            return kind == ConveyorKind.PrecisionLeft || kind == ConveyorKind.PrecisionRight;
        }

        /// <summary>
        /// 조준 칸(설치와 같은 계산)에 판매기가 있으면 그것. 판매기도 벨트·레버·하역장처럼 몸통에
        /// 콜라이더가 없어 조준 레이가 그대로 바닥(=판매기가 선 칸)에 맞으므로 TryGetAimCell 하나로 된다.
        ///
        /// **왜 필요한가.** 판매기를 SPEC 15장이 권한 자리(하역장 바로 옆)에 두면 수레가 파킹하는
        /// 레일 칸에서 2m 안이라, 판매기 쪽으로 걸어가도 대부분 수레의 3m 안에도 함께 든다. HandleInteract
        /// 는 "3m 안이면 수레가 이긴다" 를 조준 우선순위(레버·하역장·정밀 컨베이어)보다 뒤에 두므로,
        /// 판매기가 그 순위에 없으면 E 는 항상 수레 인벤을 연다 — 판매기 쪽을 똑바로 조준해도 마찬가지다.
        /// 레버·하역장이 이미 "조준하면 수레보다 이긴다" 로 풀어 둔 것과 같은 길을 판매기에도 낸다.
        /// </summary>
        public bool TryGetAimVendor(out Vendor vendor)
        {
            vendor = null;
            if (yard == null) return false;
            if (!TryGetAimCell(out var cell)) return false;
            vendor = yard.VendorAtCell(cell);
            return vendor != null;
        }

        /// <summary>정밀 컨베이어의 지정 광종 선택 UI. E 로 열고 닫는다.</summary>
        public void SetPrecisionOpen(bool open, Vector3Int cell = default)
        {
            if (precisionView == null) return;
            if (open)
            {
                if (gate != null && gate.AnyOpen && !precisionView.IsOpen) return;
                openPrecisionCell = cell;
                precisionView.Status = () => PrecisionStatus(openPrecisionCell);
                precisionView.OnPick = ore => yard?.Conveyors?.SetFilter(openPrecisionCell, ore);
                precisionView.OnClear = () => yard?.Conveyors?.SetFilter(openPrecisionCell, ItemType.None);
                precisionView.OnClose = () => SetPrecisionOpen(false);
            }
            ShowModal(precisionView, open);
        }

        public bool PrecisionOpen => precisionView != null && precisionView.IsOpen;
        public Vector3Int OpenPrecisionCell => openPrecisionCell;

        string PrecisionStatus(Vector3Int cell)
        {
            if (yard == null || yard.Conveyors == null) return "";
            int i = yard.Conveyors.IndexAt(cell);
            if (i < 0) return "";
            var f = yard.Conveyors.FilterOf(i);
            return f == ItemType.None ? "지정 없음 — 전부 직진" : $"지정: {ItemDatabase.DisplayName(f)} (그쪽으로 갈라진다)";
        }

        // ── 2d-2 용광로 / 주조기 / 조합기 ──

        /// <summary>조준 칸(설치와 같은 계산)에 용광로가 있으면 그것. 판매기와 같은 이유로 TryGetAimCell 하나로 된다.</summary>
        public bool TryGetAimFurnace(out Furnace furnace)
        {
            furnace = null;
            if (yard == null) return false;
            if (!TryGetAimCell(out var cell)) return false;
            furnace = yard.FurnaceAtCell(cell);
            return furnace != null;
        }

        public bool TryGetAimCaster(out Caster caster)
        {
            caster = null;
            if (yard == null) return false;
            if (!TryGetAimCell(out var cell)) return false;
            caster = yard.CasterAtCell(cell);
            return caster != null;
        }

        public bool TryGetAimCombiner(out Combiner combiner)
        {
            combiner = null;
            if (yard == null) return false;
            if (!TryGetAimCell(out var cell)) return false;
            combiner = yard.CombinerAtCell(cell);
            return combiner != null;
        }

        // ── 2e-2 후속 언로더 ──

        /// <summary>
        /// 조준선(굴착 사거리, 블록에 맞았으면 거기까지)이 지나는 첫 **언로더** 또는 **저장고**. <see cref="TryGetAimStation"/> 처럼
        /// 레이를 0.2m 씩 걸어 지나는 칸을 차례로 본다 — 몸통에 콜라이더가 없어 조준 칸 하나만 보면 몸통을 보고 눌러도 뒤 바닥 칸이
        /// 잡힌다. unloaderOnly 면 저장고는 건너뛴다(E 우선순위에서 수레·상점보다 먼저 보는 것은 언로더뿐이다).
        /// </summary>
        bool TryGetAimedCell(bool unloaderOnly, out Unloader unloader, out StorageBox box)
        {
            unloader = null; box = null;
            if (yard == null || miner == null || miner.cam == null) return false;
            var cam = miner.cam.transform;
            float limit = miner.HasTarget ? Mathf.Min(miner.reach, miner.TargetDistance + 0.5f) : miner.reach;
            Vector3 origin = cam.position, dir = cam.forward;
            Vector3Int last = new Vector3Int(int.MinValue, 0, 0);
            for (float t = 0f; t <= limit; t += 0.2f)
            {
                Vector3 p = origin + dir * t;
                var c = new Vector3Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y), Mathf.FloorToInt(p.z));
                if (c == last) continue;
                last = c;
                unloader = yard.UnloaderAtCell(c);
                if (unloader != null) return true;
                if (unloaderOnly) continue;
                box = yard.BoxAtCell(c);
                if (box != null) return true;
            }
            return false;
        }

        /// <summary>조준선이 지나는 언로더. 판매기 등과 같은 이유로 수레·상점보다 먼저 본다(HandleInteract 5-1).</summary>
        public bool TryGetAimUnloader(out Unloader unloader) => TryGetAimedCell(true, out unloader, out _);

        /// <summary>
        /// "가장 가까운 설치물" 을 고르되, **조준선이 지나는 칸에 언로더나 저장고가 있으면 그것이 먼저**다(3m 안일 때).
        /// 언로더는 늘 저장고 바로 옆(1m)이라, 거리로만 고르면 컨테이너를 똑바로 보고 E·X 를 눌러도 몸에 더 가까운 언로더가
        /// 열리거나 철거된다 — 가벼운 상자 대신 언로더를 걷어 가는 일도 생긴다. 조준한 것이 없으면 예전 그대로 거리다.
        /// E 의 안내([E] 무엇)·실제 열기·철거 대상이 모두 이 하나를 쓴다 — 안내와 동작이 어긋나지 않게.
        /// </summary>
        Component PickNearbyPlaceable()
        {
            if (yard == null) return null;
            if (TryGetAimedCell(false, out var aimedUnloader, out var aimedBox))
            {
                Component aimed = aimedUnloader != null ? (Component)aimedUnloader : aimedBox;
                Vector3 d = aimed.transform.position - transform.position;
                d.y = 0f;
                if (d.magnitude <= placeableRange) return aimed;
            }
            return yard.NearestPlaceable(transform.position, placeableRange);
        }

        /// <summary>
        /// 언로더 UI 를 연다(unloader != null) / 닫는다(null). **정밀 컨베이어의 지정 창을 재사용한다** —
        /// SetPrecisionOpen 과 같은 모양이고, 무엇을 할지(지정 바꾸기·해제)만 다르다. 창 안의 상태(지정·꺼내는 저장고·출구·개수)는
        /// 열려 있는 동안 매 프레임 다시 읽는다.
        /// </summary>
        public void SetUnloaderOpen(Unloader unloader)
        {
            if (unloaderView == null) return;
            if (unloader != null)
            {
                if (gate != null && gate.AnyOpen && !unloaderView.IsOpen) return;
                openUnloader = unloader;
                unloaderView.Status = () => yard != null ? yard.UnloaderStatus(openUnloader) : "";
                unloaderView.OnPick = item => yard?.SetUnloaderFilter(openUnloader, item);
                unloaderView.OnClear = () => yard?.SetUnloaderFilter(openUnloader, ItemType.None);
                unloaderView.OnClose = () => SetUnloaderOpen(null);
                ShowModal(unloaderView, true);
            }
            else
            {
                ShowModal(unloaderView, false);
                openUnloader = null;
            }
        }

        public Unloader OpenUnloader => openUnloader;

        /// <summary>용광로 UI. 상태를 읽기만 하는 창이라 DockView 를 그대로 다른 인스턴스로 쓴다(판매기와 같은 방식).</summary>
        public void SetFurnaceOpen(Furnace furnace)
        {
            if (furnaceView == null) return;
            if (furnace != null)
            {
                if (gate != null && gate.AnyOpen && !furnaceView.IsOpen) return;
                openFurnace = furnace;
                furnaceView.Bind("용광로", () => yard != null ? yard.FurnaceStatus(openFurnace) : "");
                furnaceView.OnClose = () => SetFurnaceOpen(null);
                ShowModal(furnaceView, true);
            }
            else
            {
                ShowModal(furnaceView, false);
                openFurnace = null;
            }
        }

        public void SetCasterOpen(Caster caster)
        {
            if (casterView == null) return;
            if (caster != null)
            {
                if (gate != null && gate.AnyOpen && !casterView.IsOpen) return;
                openCaster = caster;
                casterView.Bind("주조기", () => yard != null ? yard.CasterStatus(openCaster) : "");
                casterView.OnClose = () => SetCasterOpen(null);
                ShowModal(casterView, true);
            }
            else
            {
                ShowModal(casterView, false);
                openCaster = null;
            }
        }

        public void SetCombinerOpen(Combiner combiner)
        {
            if (combinerView == null) return;
            if (combiner != null)
            {
                if (gate != null && gate.AnyOpen && !combinerView.IsOpen) return;
                openCombiner = combiner;
                combinerView.Bind("조합기", () => yard != null ? yard.CombinerStatus(openCombiner) : "");
                combinerView.OnClose = () => SetCombinerOpen(null);
                ShowModal(combinerView, true);
            }
            else
            {
                ShowModal(combinerView, false);
                openCombiner = null;
            }
        }

        public Furnace OpenFurnace => openFurnace;
        public Caster OpenCaster => openCaster;
        public Combiner OpenCombiner => openCombiner;

        /// <summary>레버 UI 의 마지막 거부 사유 (창 안에 표시). 열 때·성공하면 지운다.</summary>
        string leverError;
        public string LeverError => leverError;

        /// <summary>수레가 3m 안이면 탈 수 있다.</summary>
        public bool CanRideCart() => RideBlockedReason() == null;

        /// <summary>
        /// [타고 출발] 이 지금 비활성인 이유. 탈 수 있으면 null. 레버 UI 안에 이 문구를 그대로 보여준다 —
        /// 예전엔 수레가 3m 밖이면 버튼이 그냥 눌리지 않기만 했다.
        /// </summary>
        public string RideBlockedReason()
        {
            if (cart == null) return "수레가 없다";
            if (!cart.gameObject.activeSelf) return "수레가 설치돼 있지 않다";
            if (cart.IsTraveling) return "수레가 달리는 중이다";
            if (controller == null || !cart.InRange(transform.position)) return "수레가 3m 밖이다";
            return null;
        }

        // ── F 키 탑승·하차 (레버를 거치지 않는다) ──

        /// <summary>
        /// F — 타지 않았으면 타고, 탔으면 내린다. [타고 출발](레버)과 달리 **자동으로 출발하지 않는다** — 그 자리에
        /// 선 채로 타서 W/S 로 직접 몰거나 탄 채로 레버를 쓴다. 다른 모달이 열려 있으면 아무 일도 하지 않는다.
        /// </summary>
        public void HandleRideToggle()
        {
            if (controller == null || yard == null) return;
            if (controller.IsRiding)
            {
                var drivenVehicle = RidingVehicle;
                if (drivenVehicle != null) { DismountVehicle(drivenVehicle); return; }
                if (controller.IsRidingVehicle) { ReleaseVehicleRide(); return; }   // 차를 탔다고 믿는데 차가 사라졌다 — F 가 고착을 푼다 (EnsureRideConsistent 와 같은 안전장치)
                if (cart != null) DismountCart();
                return;
            }
            if (ModalOpen) return;

            // 수레와 차량 중 무엇을 가리키는가 — 힌트·E 와 같은 함수. 차량이 이기면 차량 경로, 아니면 아래 수레 경로가 예전 그대로 돈다.
            if (PickRideTarget(out var rideVehicle, out _) == RideTarget.Vehicle)
            {
                string vehicleBlocked = VehicleRideBlockedReason(rideVehicle);
                if (vehicleBlocked != null) { Notice(vehicleBlocked); return; }
                BeginVehicleRide(rideVehicle);
                return;
            }

            if (cart == null) return;
            string blocked = RideBlockedReason();
            if (blocked != null)
            {
                // 조준하거나 3m 안일 때만 사유를 알린다 — 수레와 아무 상관 없는 곳에서 F 를 눌러도 조용하다.
                if (AimHitsCart() || cart.InRange(transform.position)) Notice(blocked);
                return;
            }

            if (!yard.BeginManualRide(controller, out string why)) { Notice(why ?? "탈 수 없다"); return; }
            controller.BeginRide(cart.transform.position);
        }

        // ── 차량 탑승 · 하차 · 운전 · 인벤 ────────────────────────────────────────
        //
        // 수레 경로(RideBlockedReason · DismountCart · BeginManualRide)는 그대로 두고 차량은 병렬로 둔다.
        // 수레가 "레일 위의 점" 이라면 차량은 자유 주행하는 CharacterController 다 — 탑승 동안 플레이어 CC 는 꺼 두고(FirstPersonController.BeginVehicleRide),
        // WASD로 조향하고, 카메라는 차량이 움직인 직후(VehicleYard.Step → RiderFollow)에 따라간다.

        const string VehicleDriveHint = "[W/A/S/D] 운전   [F] 하차   [우클릭 홀드] 자유시점   [휠] 거리";
        const string VehicleDriveBlockedHint = VehicleDriveHint + "   (막혔다)";

        Vector3Int lastDrivingBlockerCell;
        string lastDrivingBlockerName;
        string lastDrivingBlockerHint;

        public string VehicleDriveHelp(Vehicle vehicle)
        {
            if (!vehicle.Blocked) return VehicleDriveHint;
            if (vehicle.Kind == VehicleKind.Atv || vehicle.Motor.BlockingInstallCell is not Vector3Int cell || yard == null)
                return VehicleDriveBlockedHint;
            if (cell.x < SurfaceWorld.TrenchEndX || cell.x >= EntranceStages.DigEndX ||
                cell.z < SurfaceWorld.TrenchMinZ || cell.z > SurfaceWorld.TrenchMaxZ || !yard.HasObstacleAt(cell))
                return VehicleDriveBlockedHint;

            string name = yard.BlockingInstallName(cell);
            if (name == null) return VehicleDriveBlockedHint;
            if (lastDrivingBlockerCell != cell || lastDrivingBlockerName != name)
            {
                lastDrivingBlockerCell = cell;
                lastDrivingBlockerName = name;
                lastDrivingBlockerHint = $"{VehicleDriveHint}   입구 {cell} {Korean.Subject(name)} 막고 있다";
            }
            return lastDrivingBlockerHint;
        }
        const string VehicleRideOnlyHint = "[F] 탑승";
        static readonly string[] VehicleInteractHints = BuildVehicleInteractHints();

        static string[] BuildVehicleInteractHints()
        {
            var hints = new string[VehicleSpec.KindCount];
            for (int i = 0; i < hints.Length; i++) hints[i] = $"[E] {VehicleSpec.DisplayName((VehicleKind)i)}   [F] 탑승";
            return hints;
        }

        /// <summary>지금 플레이어가 타고 있는 차량 (수레를 타고 있거나 안 탔으면 null).</summary>
        public Vehicle RidingVehicle => controller != null && controller.IsRidingVehicle && vehicles != null ? vehicles.Ridden : null;

        /// <summary>차량 칸 — 발 위치의 정수 칸 (철거 대상의 정체성 칸. 대상 비교는 Object 참조가 한다).</summary>
        static Vector3Int VehicleCellOf(Vehicle v) => Vector3Int.FloorToInt(v.Foot);

        /// <summary>달리는 차량의 E 거부 문구.</summary>
        static string MovingVehicleReason(Vehicle v) => $"{Korean.Subject(v.DisplayName)} {VehicleYard.MovingReason}";

        /// <summary>
        /// 이 차량에 지금 탈 수 없는 이유 (탈 수 있으면 null). 차체 가장자리 3m 밖이 거의 전부다 — 서 있든 달리든 탈 수는 있다(달리는 차는 타는 순간 운전자가 받는다).
        /// </summary>
        string VehicleRideBlockedReason(Vehicle v)
        {
            if (v == null || !v.IsPlaced) return VehicleYard.NotPlacedReason;
            if (controller == null || !v.InRange(transform.position)) return $"{Korean.Subject(v.DisplayName)} {Vehicle.InteractRange:0}m 밖이다";
            return null;
        }

        void BeginVehicleRide(Vehicle v)
        {
            if (DemolitionMode) SetDemolitionMode(false);
            v.Input = default;
            v.IsRidden = true;
            controller.BeginVehicleRide(v.Foot, v.EyeHeight, v.HeadingDeg, vehicles.CameraDistance(v.Kind),
                vehicles.CameraFirstPerson(v.Kind), v.DriverEye);
            v.HideDriverFromRideCamera(controller.RideCameraHidesDriver);
            v.Wake();

            // 타기 전에 누른 사유("철거 모드 해제", 설치 거부 …)는 운전 안내 위에 남지 않게 지운다 — 탄 뒤에 나온 사유만 운전 안내를 이긴다 (Update 의 riding 분기).
            explicitNoticeFrame = -1;
            explicitNoticeUntil = -1f;
            noticeOverHintsUntil = -1f;
        }

        /// <summary>
        /// 운전 입력 한 번 — 키(x = D−A, y = W−S)를 독립된 축으로 <see cref="Vehicle.Input"/> 에 넣는다. **모달이 열려 있으면 0** 이다(상점·인벤·ESC 메뉴 — 조향이 얼어붙은 채 계속 달리지 않게.
        /// 차는 마찰로 서서히 선다). 키보드를 읽는 접착부(<see cref="Update"/>)와 분리해 둔 이음매라 테스트가 키보드 없이 부른다.
        /// </summary>
        public void UpdateVehicleInput(Vector2 keys)
        {
            var v = RidingVehicle;
            if (v == null) return;
            if (ModalOpen) keys = Vector2.zero;
            v.Input = new VehicleInput { Move = keys };
        }

        static Vector2 ReadDriveKeys(Keyboard keyboard)
        {
            if (keyboard == null) return Vector2.zero;
            Vector2 keys = Vector2.zero;
            if (keyboard.wKey.isPressed) keys.y += 1f;
            if (keyboard.sKey.isPressed) keys.y -= 1f;
            if (keyboard.dKey.isPressed) keys.x += 1f;
            if (keyboard.aKey.isPressed) keys.x -= 1f;
            return keys;
        }

        /// <summary>
        /// 차량을 타고 있다면 안전하게 내릴 자리를 찾아 내린다. 달리는 중이어도 즉시 멈추고 내린다(수레와 같은 규칙).
        /// **자리가 없어도 거부하지 않는다** — 하차 후보가 전부 막히면 차 안(좌석 자리, <see cref="VehicleYard.CrampedDismountFoot"/>)에 내려 주고 안내한다.
        /// 거부하면 탑승 중에는 굴착·철거(X)·Q 가 전부 막혀 있어 수직 드릴 갱도 바닥 같은 좁은 곳에서 영원히 못 내리는 소프트락이 된다(플레이어는 차량을 통과하므로 차 안에 서도 해롭지 않다).
        /// 위치를 옮긴 **뒤에** 서기 판정을 한다(<see cref="FirstPersonController.EndVehicleRide"/>, H9). 열려 있던 그 차량의 인벤 창은 같이 닫는다.
        /// </summary>
        void DismountVehicle(Vehicle v)
        {
            bool roomy = TryFindDismountSpot(v, out Vector3 foot);
            if (!roomy) foot = VehicleYard.CrampedDismountFoot(v);
            v.Halt();
            v.IsRidden = false;
            if (OpenVehicle == v) SetMachineOpen(false, null);
            controller.EndVehicleRide(foot);
            if (!roomy) Notice(VehicleYard.CrampedDismountNotice, overHints: true);
        }

        bool TryFindDismountSpot(Vehicle v, out Vector3 foot) =>
            vehicles.TryFindDismountSpot(v, controller.radius, controller.standHeight, out foot);

        /// <summary>
        /// 탑승 상태가 차량과 어긋났으면 푼다 (H7): 플레이어는 차에 탔다고(<see cref="FirstPersonController.IsRidingVehicle"/>) 믿는데 그 차량이 없다 —
        /// 철거(탑승 중엔 막혀 있다) · 세이브 불러오기(<see cref="VehicleYard.ReleaseRiders"/> 가 먼저 풀지만 이중 안전) · 비활성화. 안 풀면 플레이어 CC 가 꺼진 채 영원히 못 내린다.
        /// 있는 자리에 내린다(좌석 위치). 매 프레임 <see cref="Update"/> 가 부르고, F 를 눌러도 부른다. public — 테스트가 Update 없이 부른다.
        /// </summary>
        public bool EnsureRideConsistent()
        {
            if (controller == null || !controller.IsRidingVehicle) return false;
            if (vehicles != null && vehicles.Ridden != null) return false;
            ReleaseVehicleRide();
            return true;
        }

        void ReleaseVehicleRide()
        {
            if (OpenVehicle != null) SetMachineOpen(false, null);
            controller.EndVehicleRide(controller.transform.position);
        }

        /// <summary>
        /// 차량 관련 훅을 야드에 건다 (GameBootstrap 이 부른다; 자기 야드를 따로 만드는 테스트 리그도 부르면 된다):
        /// 카메라 따라가기(<see cref="VehicleYard.RiderFollow"/>) · 저장 시 하차 자리(<see cref="VehicleYard.DismountSpot"/>) · 불러오기 때 탑승 해제(<see cref="VehicleYard.RiderReleased"/>).
        /// </summary>
        public void BindVehicleHooks()
        {
            if (vehicles == null) return;
            vehicles.RiderFollow = (v, dt) =>
            {
                if (controller == null) return;
                controller.OnVehicleMoved(v.Foot, v.HeadingDeg, dt, v.VisualLeanDegrees.y, v.DriverEye);
                v.HideDriverFromRideCamera(controller.RideCameraHidesDriver);
            };
            vehicles.DismountSpot = FindDismountSpotForSave;
            vehicles.RiderReleased -= OnVehicleRiderReleased;
            vehicles.RiderReleased += OnVehicleRiderReleased;
            vehicles.FellOutOfWorld -= OnVehicleFellOutOfWorld;
            vehicles.FellOutOfWorld += OnVehicleFellOutOfWorld;
        }

        /// <summary>차량이 월드 밖으로 떨어져 마지막 지면으로 되돌려졌다 (<see cref="VehicleYard.FellOutOfWorld"/>) — 타고 있었든 아니든 알린다.</summary>
        void OnVehicleFellOutOfWorld(Vehicle v) => Notice(VehicleYard.FellNotice, overHints: true);

        /// <summary>저장이 부르는 하차 자리 훅. **플레이어가 실제로 그 차량을 타고 있을 때만** 자리를 준다 (차량 쪽 플래그만 선 어긋난 상태에서는 플레이어 위치를 그대로 적는다).</summary>
        bool FindDismountSpotForSave(Vehicle v, out Vector3 foot)
        {
            foot = default;
            return controller != null && controller.IsRidingVehicle && v != null && v == RidingVehicle && TryFindDismountSpot(v, out foot);
        }

        /// <summary>세이브 불러오기가 탄 차량을 치우기 전에 탑승을 풀었다 — 플레이어 CC 를 켜 둔 채 일으켜 세운다 (이어서 불러오기가 위치를 옮긴다).</summary>
        void OnVehicleRiderReleased(Vehicle v)
        {
            if (controller == null || !controller.IsRidingVehicle) return;
            if (OpenVehicle == v) SetMachineOpen(false, null);
            controller.EndVehicleRide(controller.transform.position);
        }

        /// <summary>차량 인벤을 연다 — 기계 창(<see cref="machineView"/>)을 그 차량 인벤에 다시 묶는다(새 모달 · ESC 매핑 0개). 열기 직전 운전 입력을 0 으로 내린다.</summary>
        public void OpenVehicleInventory(Vehicle v)
        {
            if (v == null || machineView == null) return;
            v.Input = default;
            SetMachineOpen(true, v.Inventory, v.DisplayName, allowPut: true);
            if (machineView.IsOpen) openVehicle = v;
        }

        /// <summary>
        /// F — 내린다. 달리는 중이어도(레버 자동 주행이든 W/S 수동이든) 즉시 멈추고 그 자리에서 내린다 — 목적지에
        /// 닿을 때까지 기다리게 하지 않는다. 서는 자리는 레일 옆(사슬의 이웃 칸) 안전한 칸 — 벽 속·수레 위가 아니다.
        /// </summary>
        void DismountCart()
        {
            bool haveSpot = yard.TryFindDismountSpot(out var foot);
            cart.ManualSteer = 0f;
            cart.EndTravel();
            if (haveSpot) controller.PlaceFoot(foot);
        }

        /// <summary>
        /// 레버 UI 의 [출발]/[타고 출발]. 성공하면 UI 를 닫고 수레가 달린다. 타면 플레이어가 수레 위로 올라탄다.
        /// 실패 사유("수레가 이 레일 위에 없다" 등)는 안내로 1.5초.
        /// </summary>
        public bool DepartFromLever(bool ride)
        {
            if (yard == null || openLever == null) return false;
            if (ride && !CanRideCart()) { Notice(RideBlockedReason()); return false; }
            var lever = openLever;
            if (!yard.PullLever(lever, ride ? controller : null, out string why))
            {
                leverError = why;
                leverView?.Refresh();
                return false;
            }
            leverError = null;
            SetLeverOpen(null);
            if (ride) controller.BeginRide(cart.transform.position);
            return true;
        }

        /// <summary>테스트·치트용: 레버 UI 없이 바로 당긴다.</summary>
        public bool PullLever(Lever lever, bool ride, out string reason)
        {
            reason = null;
            if (yard == null) { reason = "설치물 관리자가 없다"; return false; }
            if (ride && !CanRideCart()) { reason = RideBlockedReason(); return false; }
            if (!yard.PullLever(lever, ride ? controller : null, out reason)) return false;
            if (ride) controller.BeginRide(cart.transform.position);
            return true;
        }

        /// <summary>기한이 지났는데 부채가 남아 있으면 파산 처리한다 (SPEC 7장).</summary>
        void CheckLoanTerm()
        {
            if (termNotified || clock == null || finances == null) return;
            if (!clock.TermExpired) return;

            termNotified = true;
            finances.NotifyTermExpired();
            if (finances.IsBankrupt)
                Debug.Log($"[경제] 상환 기한({GameClock.LoanTermDays}일) 만료. 남은 부채 {finances.Debt:N0} — 파산.");
        }

        public void SetShopOpen(bool open)
        {
            if (shopView == null) return;
            ShowModal(shopView, open);
        }

        /// <summary>
        /// 사금 채취의 **진행 중** 표시만 남긴다. "누르면 무엇" 은 이제 InteractHint 가 조준 안내 자리에서 맡는다 —
        /// 여기 남기면 화면 두 곳이 같은 말("E 를 눌러 ~")을 한다.
        /// </summary>
        void UpdateHoldBar()
        {
            if (hud == null) return;

            if (panning != null && panning.InRange)
            {
                if (panning.Blocked) { hud.ShowHold("인벤이 가득 찼다", 0f); return; }
                if (panning.Progress01 > 0f) { hud.ShowHold($"사금 채취 {panning.Progress01 * 100f:0}%", panning.Progress01); return; }
            }

            hud.HideHold();
        }
    }
}
