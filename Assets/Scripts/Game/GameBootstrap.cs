using System.Collections.Generic;
using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.UI;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ProjectMine.Game
{
    /// <summary>
    /// 씬에 이 컴포넌트 하나만 놓으면 광산 / 지상 구역 / 플레이어 / 경제 / UI 가 만들어진다.
    /// 프리팹·씬 에셋을 손으로 관리하지 않아도 되게 전부 코드로 조립한다.
    ///
    /// 플레이어는 SPEC 2장 지상 구역의 상점 앞에서 시작한다.
    /// </summary>
    public class GameBootstrap : MonoBehaviour
    {
        [Header("배경")]
        [Tooltip("SPEC 9장: 광산 내부는 항상 깜깜하다. 조명 시스템은 범위 밖이라 배경만 어둡게 둔다.")]
        public Color background = new Color(0.02f, 0.02f, 0.03f, 1f);

        [Tooltip("게임 씬에서 시작할 때 슬롯을 자동으로 불러온다.")]
        public bool loadSaveOnStartup;

        /// <summary>시험에서 실제 게임 폴더와 분리된 슬롯을 사용한다.</summary>
        public string SavePath { get; set; }

        [Header("개발용 치트")]
        [Tooltip("치트 전체 스위치. 끄면 시작 소지금과 F5~F9 / 1/2/3 단축키가 전부 죽는다. 출시 전에 끈다.")]
        public bool debugCheats = true;

        [Tooltip("시작 소지금. 기본 0 (SPEC 7장). debugCheats 가 꺼져 있으면 무시하고 0 으로 시작한다.")]
        public int debugStartMoney = 0;

        public VoxelWorld World { get; private set; }
        public SurfaceWorld Surface { get; private set; }
        public FirstPersonController PlayerController { get; private set; }
        public PlayerMiner Miner { get; private set; }
        public GoldPanning Panning { get; private set; }
        public SurfaceInteractor Interactor { get; private set; }
        /// <summary>조준한 점에서 깎일 구의 범위 표시 (B-1 이전의 블록 하이라이트를 대체). 프로퍼티 이름은 호환을 위해 유지.</summary>
        public CarveIndicator Highlight { get; private set; }
        public PlayerDiagnostics Diagnostics { get; private set; }
        public Camera PlayerCamera { get; private set; }

        public Inventory Inventory { get; private set; }
        public HotbarView HotbarView { get; private set; }
        public Finances Finances { get; private set; }
        public PickaxeRack Pickaxes { get; private set; }
        public Shop Shop { get; private set; }
        public GameClock Clock { get; private set; }
        public HudView Hud { get; private set; }
        public ShopView ShopView { get; private set; }
        public DebugCheats Cheats { get; private set; }
        public PauseMenuView PauseMenu { get; private set; }
        public PauseMenuController Pause { get; private set; }
        public Minecart Cart { get; private set; }
        public MachineYard Yard { get; private set; }

        /// <summary>자유 주행 차량 3종(ATV·소형 트럭·대형 트럭)의 소유·설치·틱. 실체는 시작할 때 만들어 꺼 둔다 — 놓으면 켠다 (<see cref="BuildVehicles"/>).</summary>
        public VehicleYard Vehicles { get; private set; }
        public StorageView MachineView { get; private set; }
        public InventoryPanelView InventoryPanel { get; private set; }
        public LeverView LeverView { get; private set; }
        public DockView DockView { get; private set; }
        public DockView VendorView { get; private set; }
        public PrecisionConveyorView PrecisionView { get; private set; }

        /// <summary>2e-2 후속 언로더의 지정 창 — 정밀 컨베이어의 지정 창(PrecisionConveyorView)을 재사용한 다른 인스턴스.</summary>
        public PrecisionConveyorView UnloaderView { get; private set; }
        public DockView FurnaceView { get; private set; }
        public DockView CasterView { get; private set; }
        public DockView CombinerView { get; private set; }

        /// <summary>지금 무엇을 설치할지. TAB 패널·R 순환·조준 안내가 모두 이걸 본다.</summary>
        /// <summary>화면 하단 빠른 선택. 무엇을 설치할지의 **유일한** 원천이다.</summary>
        public Hotbar Hotbar { get; private set; }

        /// <summary>커서·조작 소유권. 모달이 하나라도 열려 있으면 조작을 막는다.</summary>
        public UiGate Gate { get; private set; }
        public StorageView CartView { get; private set; }

        /// <summary>상점 앞에 수레를 두면 그 안의 아이템도 판매 대상이 된다 (m).</summary>
        public float cartShopRange = 8f;

        void Awake()
        {
            World = BuildWorld();
            Surface = BuildSurface(World);
            BuildEconomy();
            BuildPlayer(World, Surface);
            BuildCart(Surface);
            BuildYard(Surface);
            BuildVehicles(Surface);
            BuildCheats();
            BuildUi();
            WireInteractions();
            BuildPauseController();

            Debug.Log($"[GameBootstrap] 시작 — {Finances}, 상환 기한 {GameClock.LoanTermDays}일" +
                      $"({GameClock.LoanTermYears}년), 곡괭이 {Pickaxes}. " +
                      "E = 상점/사금(광산 입구 확장 포함), TAB = 인벤토리, 1~9 = 핫바, Q = 설치·평탄화 도구 / X = 철거 / R = 방향 회전, F1 = 진단 덤프" +
                      $"\n[차량] 실체 {VehicleSpec.KindCount}개 준비(꺼 둠). ATV·소형 트럭·대형 트럭은 상점(구매·70% 재판매)에서 사거나 F8 로 받아 인벤에 든다(종류당 한 대) — Q 로 조준한 자리에 시선 방향으로 설치, F 탑승/하차(탑승 중 W/A/S/D 운전 · 우클릭 홀드 자유시점), E 인벤(탑승 중에도, 상점 8m 안에서는 판매 합산), X 철거(내용물 포함 회수), 세이브(v{ProjectMine.Save.SaveFormat.CurrentVersion})" +
                      (debugCheats ? "\n[치트 켜짐] F5 = 소지금 +10,000, F6 = 인벤 채우기, F7 = 곡괭이 전 티어 + 광산 입구 3단계, F8 = 설치물·평탄화 도구·차량 세 대(ATV·소형·대형 트럭), F9 = 테스트 광맥"
                                   : "\n[치트 꺼짐]"));
        }

        VoxelWorld BuildWorld()
        {
            var go = new GameObject("VoxelWorld");
            go.transform.SetParent(transform, false);
            var world = go.AddComponent<VoxelWorld>();
            world.Generate();
            return world;
        }

        SurfaceWorld BuildSurface(VoxelWorld world)
        {
            var go = new GameObject("SurfaceWorld");
            go.transform.SetParent(transform, false);
            var surface = go.AddComponent<SurfaceWorld>();
            surface.Build(world);
            return surface;
        }

        void BuildEconomy()
        {
            Inventory = Inventory.CreatePlayer();   // 핫바 9 + 본 격자 9. 전부 빈 칸으로 시작한다

            // SPEC 7장은 소지금 0 / 부채 10,000 이다. debugStartMoney 는 개발용 예외라
            // 치트가 꺼져 있으면 값이 뭐든 무시한다.
            int startMoney = debugCheats ? debugStartMoney : 0;
            Finances = new Finances(startMoney);
            if (startMoney != 0)
                Debug.Log($"[치트] 시작 소지금 {startMoney:N0} (debugStartMoney)");

            Pickaxes = new PickaxeRack(Inventory);   // 맨손으로 시작한다 (SPEC 1장 루프). 보유는 인벤에서 파생
            Shop = new Shop(Inventory, Finances, Pickaxes);

            var clockGo = new GameObject("GameClock");
            clockGo.transform.SetParent(transform, false);
            Clock = clockGo.AddComponent<GameClock>();
        }

        /// <summary>
        /// SPEC 4-1 광산수레. 실체는 하나뿐이고 레일 칸에 설치(MachineYard.InstallCart)되기 전에는 씬에 있되 꺼져 있다.
        /// 만들어 두고 켜고 끄는 쪽이, 설치할 때 조립하는 것보다 세이브 복원이 단순하다.
        /// </summary>
        void BuildCart(SurfaceWorld surface)
        {
            var go = new GameObject("Minecart");
            go.transform.SetParent(transform, false);

            Cart = go.AddComponent<Minecart>();
            Cart.BuildBody(surface != null
                ? surface.CreateUnlitMaterial(new Color(0.45f, 0.32f, 0.20f))   // 나무색 수레
                : null);

            go.SetActive(false);   // 설치되기 전엔 없는 것과 같다. 위치는 InstallCart 가 정한다.
        }

        /// <summary>
        /// 핫바는 재고가 0 이 되어도 칸을 바꾸지 않는다.
        ///
        /// 예전 PlaceableSelection 은 재고가 떨어지면 다른 변종으로 자동으로 옮겨갔다.
        /// 핫바에서는 그게 재앙이다 — 컨베이어를 다 쓰는 순간 내가 고른 칸이 저절로 바뀌어
        /// 다음 Q 가 엉뚱한 것을 놓는다. 개수가 0 으로 흐려질 뿐 칸은 그대로 둔다.
        /// </summary>
        /// <summary>
        /// 핫바에서 곡괭이 칸을 고르면 장착한다. 보유하지 않은 티어면 아무 일도 안 한다 —
        /// 여기서 지급해 버리면 상점을 거치지 않고 곡괭이가 생긴다.
        /// </summary>
        void OnHotbarSelectionChanged(int index)
        {
            heldType = Hotbar != null ? Hotbar.Current.Type : ItemType.None;
            EquipFromHotbar();
        }

        /// <summary>굴착 시작 — 고른 칸이 설치물이면 손을 비운다. 곡괭이·광석 칸은 그대로다.</summary>
        void OnMiningStarted() => Hotbar?.DeselectPlaceable();

        /// <summary>
        /// 고른 핫바 칸에 곡괭이가 들어 있으면 장착한다. 다른 칸을 골라도 장착은 풀지 않는다 (SPEC 13).
        /// </summary>
        void EquipFromHotbar()
        {
            if (Hotbar == null || Pickaxes == null) return;
            if (!Hotbar.TryGetPickaxe(out var tier)) return;
            Pickaxes.Equip(tier);
        }

        /// <summary>고른 칸에 마지막으로 들어 있던 종류. 내용이 바뀌었는지 가리는 기준이다.</summary>
        ItemType heldType;

        /// <summary>
        /// 선택이 바뀌거나 세이브가 복원되면 기준을 지금 고른 칸으로 맞춘다.
        /// 안 맞추면 불러온 뒤 첫 광석을 캐는 순간 "칸이 바뀌었다" 로 오인해 파일의 장착을 덮어쓴다.
        /// </summary>
        void SyncHeldType()
        {
            heldType = Hotbar != null ? Hotbar.Current.Type : ItemType.None;
        }

        /// <summary>
        /// 인벤이 바뀌었을 때 — **고른 칸의 종류가 바뀐 경우에만** 장착을 다시 본다.
        /// 드래그로 곡괭이를 고른 칸에 넣거나 상점에서 산 곡괭이가 그 칸에 들어오면 SelectionChanged 가 안 난다.
        /// 반대로 매번 재평가하면 상위 곡괭이를 산 뒤 광석 하나만 캐도(인벤 변경) 고른 칸의 하위 곡괭이로 되돌아간다.
        /// </summary>
        void OnInventoryChangedForEquip()
        {
            if (Hotbar == null) return;
            var now = Hotbar.Current.Type;
            if (now == heldType) return;
            heldType = now;
            EquipFromHotbar();
        }

        /// <summary>2a 설치물(추출기 / 상자) 관리자.</summary>
        void BuildYard(SurfaceWorld surface)
        {
            var go = new GameObject("MachineYard");
            go.transform.SetParent(transform, false);
            Yard = go.AddComponent<MachineYard>();
            Yard.world = World;
            Yard.PlayerInventory = Inventory;   // 철거한 것이 돌아갈 곳
            Yard.Finances = Finances;           // 2d-1 판매기가 파는 순간 여기로 적립한다 — Shop 과 같은 인스턴스
            Hotbar = new Hotbar(Inventory);

            if (surface != null)
            {
                Yard.extractorMaterial = surface.CreateUnlitMaterial(new Color(0.22f, 0.55f, 0.62f));
                Yard.boxMaterial = surface.CreateUnlitMaterial(StorageSpec.BodyColor(StorageTier.Box));
                Yard.leverMaterial = surface.CreateUnlitMaterial(new Color(0.70f, 0.20f, 0.18f));   // 빨간 레버
                Yard.dockMaterial = surface.CreateUnlitMaterial(new Color(0.30f, 0.34f, 0.40f));    // 회색 하역장
                Yard.vendorMaterial = surface.CreateUnlitMaterial(new Color(0.20f, 0.46f, 0.28f));  // 초록 판매기

                // 2e-2 저장고 상위 티어 — 상자(갈색)와 색·크기·띠 셋이 다 다르다(값은 StorageSpec 한 곳에 있다).
                Yard.vaultMaterial = surface.CreateUnlitMaterial(StorageSpec.BodyColor(StorageTier.Vault));
                Yard.containerMaterial = surface.CreateUnlitMaterial(StorageSpec.BodyColor(StorageTier.Container));
                Yard.storageAccentMaterial = surface.CreateUnlitMaterial(StorageSpec.AccentColor);

                // 2e-2 후속 언로더 — 호박색 몸통(다른 설치물과 안 겹치는 색) + 어두운 주둥이·출력 화살표(위 저장고 어두운 색 재사용) +
                // 저장고 쪽의 밝은 연결관·입력 화살촉(호박색 위에서 잘 갈리는 크림색). 어두운 것 = 나가는 쪽, 밝은 것 = 들어오는 쪽.
                Yard.unloaderMaterial = surface.CreateUnlitMaterial(new Color(0.88f, 0.58f, 0.12f));
                Yard.unloaderIntakeMaterial = surface.CreateUnlitMaterial(new Color(1.0f, 0.97f, 0.75f));

                // 2d-2 용광로/주조기/조합기 몸통 — 중립 회갈색 셋, 서로 살짝만 다르게(형태로 이미 구분된다).
                Yard.furnaceMaterial = surface.CreateUnlitMaterial(new Color(0.34f, 0.30f, 0.28f));
                Yard.casterMaterial = surface.CreateUnlitMaterial(new Color(0.40f, 0.36f, 0.30f));
                Yard.combinerMaterial = surface.CreateUnlitMaterial(new Color(0.36f, 0.32f, 0.38f));
                // 용광로 표식 — 지금 녹이는 금속 색(비었으면 무채색). 광석 지층 색과 맞춰 같은 금속임을 알 수 있게.
                Yard.furnaceIdleMaterial = surface.CreateUnlitMaterial(new Color(0.5f, 0.5f, 0.5f));
                Yard.furnaceCopperMaterial = surface.CreateUnlitMaterial(new Color(0.878f, 0.541f, 0.235f));
                Yard.furnaceIronMaterial = surface.CreateUnlitMaterial(new Color(0.784f, 0.784f, 0.808f));
                Yard.furnaceGoldMaterial = surface.CreateUnlitMaterial(new Color(0.941f, 0.769f, 0.188f));
                // 주조기·조합기 표식 — 용광로에 붙었는가(초록/회색). 정밀 컨베이어의 지정 광종 표식과 같은 발상.
                Yard.linkedMaterial = surface.CreateUnlitMaterial(new Color(0.30f, 0.80f, 0.35f));
                Yard.unlinkedMaterial = surface.CreateUnlitMaterial(new Color(0.55f, 0.55f, 0.55f));
            }
            Yard.Cart = Cart;   // 레일 주행·하역장 판정이 수레를 본다

            // 2b 컨베이어망. world 를 넣은 뒤에 붙여야 지지 판정이 지형을 본다.
            Yard.BindConveyors(surface);
        }

        /// <summary>
        /// 차량 3종. 수레(<see cref="BuildCart"/>)처럼 실체를 시작할 때 만들어 꺼 두고, 놓으면 켠다. 야드는 **GameBootstrap 의 자식**이다 — 청크(<c>VoxelWorld</c>) 아래에 두면
        /// 청크 재생성에 휩쓸린다. 수레 API 는 건드리지 않고 병렬 경로로 둔다 (의존은 VehicleYard → MachineYard 한 방향, 반대 방향은 <see cref="MachineYard.ExtraOccupant"/> 훅 하나).
        ///
        /// 물리 레이어: <see cref="PhysicsLayers.Ensure"/> 가 차량↔플레이어·수레·차량을 끈다. 그 행렬이 플레이어를 통과시키려면 **플레이어 오브젝트가 레이어 8** 이어야 하는데,
        /// 지금까지는 수레 배선(<c>Minecart.ApplyCollisionIgnore</c>)만 8 을 매겼다 — 수레 배선이 바뀌어도 차량이 플레이어를 막지 않게 여기서도 직접 매긴다 (멱등).
        /// </summary>
        void BuildVehicles(SurfaceWorld surface)
        {
            PhysicsLayers.Ensure();
            if (PlayerController != null) PlayerController.gameObject.layer = PhysicsLayers.Player;

            var go = new GameObject("VehicleYard");
            go.transform.SetParent(transform, false);
            Vehicles = go.AddComponent<VehicleYard>();
            Vehicles.world = World;
            Vehicles.Machines = Yard;                 // 차량이 설치물을 장애물로 본다 (총수 0 이면 모터가 질의 자체를 건너뛴다)
            Vehicles.PlayerInventory = Inventory;     // 설치가 한 개를 빼고 철거가 한 개 + 내용물을 돌려주는 곳
            Vehicles.ItemOf = kind => ItemDatabase.ItemOf(kind);   // 종류 → 인벤 아이템 (ATV 61 · 소형 트럭 62 · 대형 트럭 63)
            Vehicles.PlayerBody = PlayerController != null ? PlayerController.GetComponent<CharacterController>() : null;

            Material marker = surface != null ? surface.CreateUnlitMaterial(new Color(0.95f, 0.93f, 0.80f)) : null;   // 앞쪽 표식: 어느 쪽이 앞인지만 알아보면 된다
            Vehicles.BuildAll(kind => surface != null ? surface.CreateUnlitMaterial(VehicleSpec.BodyColor(kind)) : null, marker);

            // 반대 방향: 차량이 선 칸에는 설치물(컨베이어·레일 포함)을 못 놓는다.
            if (Yard != null) Yard.ExtraOccupant = Vehicles.ExtraOccupantName;
        }

        void BuildCheats()
        {
            var go = new GameObject("DebugCheats");
            go.transform.SetParent(transform, false);
            Cheats = go.AddComponent<DebugCheats>();
            Cheats.cheatsEnabled = debugCheats;
            Cheats.Finances = Finances;
            Cheats.Inventory = Inventory;
            Cheats.Pickaxes = Pickaxes;
            Cheats.World = World;

            // F7 의 입구 확장 (돈·순서 무시하고 3단계까지) — 상점과 같은 설치물 질의·광석 회계를 쓴다. 판 뒤엔 열려 있는 상점 UI 를 새로 그린다.
            Cheats.Yard = Yard;
            Cheats.Ore = Miner != null ? Miner.Ore : null;
            Cheats.EntranceForced = () => Shop?.NotifyEntranceChanged();
            if (Vehicles != null)
            {
                Cheats.VehicleAt = Vehicles.OverlapsBounds;                 // 차가 선 자리는 F7 이 안 파고 F9 광맥도 안 놓는다
                Cheats.VehiclePlaced = kind => Vehicles.IsPlaced(kind) || Vehicles.HasStoredVehicleItem(kind);
            }

            // 곡괭이 1/2/3 은 DebugCheats 가 PickaxeRack 을 거쳐 처리한다.
            // PlayerMiner 쪽 경로는 랙을 건너뛰어서 상점 표시와 어긋나므로 켜지 않는다.
            Miner.debugTierHotkeys = false;
        }

        void BuildPlayer(VoxelWorld world, SurfaceWorld surface)
        {
            var playerGo = new GameObject("Player");
            playerGo.transform.SetParent(transform, false);
            playerGo.transform.position = surface.PlayerSpawn;
            playerGo.transform.rotation = Quaternion.Euler(0f, 90f, 0f);   // 광산 쪽(+X)을 본다

            playerGo.AddComponent<CharacterController>();

            var camGo = new GameObject("PlayerCamera");
            camGo.transform.SetParent(playerGo.transform, false);
            PlayerCamera = camGo.AddComponent<Camera>();
            PlayerCamera.tag = "MainCamera";
            PlayerCamera.clearFlags = CameraClearFlags.SolidColor;
            PlayerCamera.backgroundColor = background;
            PlayerCamera.nearClipPlane = 0.05f;
            PlayerCamera.farClipPlane = 300f;
            camGo.AddComponent<AudioListener>();

            PlayerController = playerGo.AddComponent<FirstPersonController>();
            PlayerController.SetCamera(PlayerCamera);   // 필드 직접 대입은 눈높이가 반영되지 않는다

            Miner = playerGo.AddComponent<PlayerMiner>();
            Miner.world = world;
            Miner.cam = PlayerCamera;
            Miner.Inventory = Inventory;
            Miner.groundBlocker = surface != null ? surface.EntranceRamp : null;   // B-1: 경사로 박스 위를 겨누면 그 밑 지형이 조준되지 않게
            Miner.Unequip();   // SPEC 1장 루프: 사금을 팔아 나무 곡괭이부터 산다

            Panning = playerGo.AddComponent<GoldPanning>();
            Panning.Inventory = Inventory;
            Panning.PondCenter = surface.PondCenter;
            Panning.pondRadius = SurfaceWorld.PondRadius;

            var probe = playerGo.AddComponent<MiningPerformanceProbe>();
            probe.world = world;
            probe.cam = PlayerCamera;

            // 깎을 범위 표시는 플레이어가 아니라 월드 공간에 놓인다. 조준한 점 좌표로 직접 이동하기 때문에
            // 플레이어 밑에 두면 부모 변환이 한 번 더 끼어들어 좌표가 어긋난다.
            var indicatorGo = new GameObject("CarveIndicator");
            indicatorGo.transform.SetParent(transform, false);
            Highlight = indicatorGo.AddComponent<CarveIndicator>();
            Highlight.miner = Miner;

            Diagnostics = playerGo.AddComponent<PlayerDiagnostics>();
            Diagnostics.world = world;
            Diagnostics.cam = PlayerCamera;
            Diagnostics.controller = PlayerController;
            Diagnostics.miner = Miner;

            Interactor = playerGo.AddComponent<SurfaceInteractor>();
            Interactor.ShopDoor = surface.ShopDoor;
        }

        void BuildUi()
        {
            var invGo = new GameObject("InventoryUI");
            invGo.transform.SetParent(transform, false);
            HotbarView = invGo.AddComponent<HotbarView>();
            HotbarView.Bind(Hotbar, Inventory, Pickaxes);

            var hudGo = new GameObject("HudUI");
            hudGo.transform.SetParent(transform, false);
            Hud = hudGo.AddComponent<HudView>();
            Hud.Bind(Finances, Clock);

            var shopGo = new GameObject("ShopUI");
            shopGo.transform.SetParent(transform, false);
            ShopView = shopGo.AddComponent<ShopView>();
            ShopView.Bind(Shop, Inventory, Finances, Pickaxes);

            var cartGo = new GameObject("MinecartUI");
            cartGo.transform.SetParent(transform, false);
            CartView = cartGo.AddComponent<StorageView>();
            CartView.Bind(Inventory, Cart.Inventory, "광산수레");

            // 추출기와 상자가 같은 패널을 돌려 쓴다. 열 때마다 Bind 로 대상을 갈아 끼운다.
            var machineGo = new GameObject("MachineUI");
            machineGo.transform.SetParent(transform, false);
            MachineView = machineGo.AddComponent<StorageView>();
            MachineView.Bind(Inventory, new Inventory(1), "상자");

            // 2c 레버 / 하역장 UI. 둘 다 IModalView — 아래 Gate.Register 한 줄로 배타·커서·ESC 가 따라온다.
            var leverGo = new GameObject("LeverUI");
            leverGo.transform.SetParent(transform, false);
            LeverView = leverGo.AddComponent<LeverView>();
            var dockGo = new GameObject("DockUI");
            dockGo.transform.SetParent(transform, false);
            DockView = dockGo.AddComponent<DockView>();

            // 2d-1 판매기 / 정밀 컨베이어 UI. 판매기는 DockView 와 모양이 같아 같은 클래스를 다른 GameObject 로 쓴다.
            var vendorGo = new GameObject("VendorUI");
            vendorGo.transform.SetParent(transform, false);
            VendorView = vendorGo.AddComponent<DockView>();
            var precisionGo = new GameObject("PrecisionConveyorUI");
            precisionGo.transform.SetParent(transform, false);
            PrecisionView = precisionGo.AddComponent<PrecisionConveyorView>();

            // 2e-2 후속 언로더 지정 창 — 정밀 컨베이어 지정 창의 다른 인스턴스(제목·해제 문구·상태 4줄만 다르다).
            // 처음 그려지기 전에 Configure 해야 상태 줄 수가 반영된다.
            var unloaderGo = new GameObject("UnloaderUI");
            unloaderGo.transform.SetParent(transform, false);
            UnloaderView = unloaderGo.AddComponent<PrecisionConveyorView>();
            UnloaderView.Configure("언로더", "해제 — 아무 종류나 꺼낸다", 4);

            // 2d-2 용광로/주조기/조합기 UI. 셋 다 DockView 와 모양이 같아(제목+상태+닫기) 같은 클래스를 쓴다.
            var furnaceGo = new GameObject("FurnaceUI");
            furnaceGo.transform.SetParent(transform, false);
            FurnaceView = furnaceGo.AddComponent<DockView>();
            var casterGo = new GameObject("CasterUI");
            casterGo.transform.SetParent(transform, false);
            CasterView = casterGo.AddComponent<DockView>();
            var combinerGo = new GameObject("CombinerUI");
            combinerGo.transform.SetParent(transform, false);
            CombinerView = combinerGo.AddComponent<DockView>();

            // TAB 재고 패널. 상점/보관(10) 위, ESC 메뉴(20) 아래에 뜬다.
            var gateGo = new GameObject("UiGate");
            gateGo.transform.SetParent(transform, false);
            Gate = gateGo.AddComponent<UiGate>();

            var stockGo = new GameObject("InventoryPanelUI");
            stockGo.transform.SetParent(transform, false);
            InventoryPanel = stockGo.AddComponent<InventoryPanelView>();
            InventoryPanel.Bind(Hotbar, Inventory, Pickaxes, HotbarView);   // 열리는 동안 하단 핫바가 드롭 대상이 된다

            var pauseGo = new GameObject("PauseMenuUI");
            pauseGo.transform.SetParent(transform, false);
            PauseMenu = pauseGo.AddComponent<PauseMenuView>();
        }

        void BuildPauseController()
        {
            var go = new GameObject("PauseMenuController");
            go.transform.SetParent(transform, false);
            Pause = go.AddComponent<PauseMenuController>();

            Pause.view = PauseMenu;
            Pause.hud = Hud;
            Pause.shopView = ShopView;
            Pause.interactor = Interactor;
            Pause.savePath = SavePath;
            int sceneIndex = gameObject.scene.buildIndex;
            if (sceneIndex >= 0) Pause.ReloadScene = () => SceneManager.LoadSceneAsync(sceneIndex);

            Pause.world = World;
            Pause.player = PlayerController.transform;
            Pause.controller = PlayerController;
            Pause.miner = Miner;
            Pause.panning = Panning;
            Pause.clock = Clock;

            Pause.inventory = Inventory;
            Pause.finances = Finances;
            Pause.pickaxes = Pickaxes;

            Pause.cart = Cart;
            Pause.yard = Yard;
            Pause.vehicles = Vehicles;   // v16 세이브: 설치된 차량의 위치·인벤을 싣고, 불러올 때 먼저 전부 치운다
            Pause.hotbar = Hotbar;
            Pause.inventoryPanel = InventoryPanel;
            Pause.gate = Gate;
            Pause.cartView = CartView;
            Pause.machineView = MachineView;

            // 불러오면 랙 내용이 통째로 바뀐다. 미너가 든 곡괭이를 다시 맞춰 준다.
            Pause.AfterLoad = () =>
            {
                SyncPickaxe();
                if (CartView != null) CartView.Refresh();
            };

            // 필드를 다 채운 뒤에 불러야 한다. AddComponent 가 이미 Awake 를 돌려버린 뒤라
            // 구독을 Awake 에 두면 clock 이 null 인 상태로 지나간다.
            Pause.Bind(loadSaveOnStartup);
        }

        void WireInteractions()
        {
            Interactor.controller = PlayerController;
            Interactor.miner = Miner;
            Interactor.panning = Panning;
            Interactor.shopView = ShopView;
            Interactor.hud = Hud;
            Interactor.clock = Clock;
            Interactor.finances = Finances;
            Interactor.cart = Cart;
            Interactor.cartView = CartView;
            // 상점이 "수레가 설치돼 있는가" 를 물을 수 있게 연결한다 — 인벤에 없어도 설치돼 있으면 두 대째를 막는다.
            Shop.CartPlaced = () => Yard != null && Yard.CartPlaced;
            // 차량도 같다 — 종류당 한 대라 인벤에 있든 땅에 있든 더 못 산다 ("보유 중").
            Shop.VehiclePlaced = kind => Vehicles != null && (Vehicles.IsPlaced(kind) || Vehicles.HasStoredVehicleItem(kind));

            WireEntrance();

            Interactor.yard = Yard;
            Interactor.vehicles = Vehicles;   // Q 설치 · X 철거 · F 탑승/하차 · E 인벤 · 운전 입력, 그리고 평탄화가 차량 캡슐과 겹치는 자리를 거부하는 것
            Interactor.BindVehicleHooks();    // 카메라가 차를 따라가고(RiderFollow), 저장이 하차 자리를 적고(DismountSpot), 불러오기가 탑승을 푼다(RiderReleased)
            // 굴착 보호 (B-2): 설치물이 선 칸과 그 아래 지지 바닥은 곡괭이·드릴 구가 깎지 않는다. Yard 는 BuildPlayer 보다 늦게 만들어져 여기서 잇는다.
            if (Miner != null) Miner.Protection = Yard;
            Interactor.inventoryPanel = InventoryPanel;
            Interactor.hotbar = Hotbar;
            Interactor.ghost = Yard != null ? Yard.Ghost : null;
            Interactor.gate = Gate;
            Interactor.machineView = MachineView;
            Interactor.world = World;
            Interactor.playerInventory = Inventory;
            Interactor.surface = Surface;
            Interactor.leverView = LeverView;
            Interactor.dockView = DockView;
            Interactor.vendorView = VendorView;
            Interactor.precisionView = PrecisionView;
            Interactor.unloaderView = UnloaderView;
            Interactor.furnaceView = FurnaceView;
            Interactor.casterView = CasterView;
            Interactor.combinerView = CombinerView;

            // 2c: 수레와 플레이어 캡슐은 서로 충돌하지 않는다 — 1칸 갱도에서 플레이어가 레일 위에 서 있어도 수레가 지나가고,
            // 타는 동안 겹쳐도 된다. CC 를 껐다 켜면 풀리므로 수레가 스스로 다시 건다.
            if (Cart != null && PlayerController != null)
                Cart.IgnoreCollisionWith(PlayerController.GetComponent<CharacterController>());

            // 타는 동안 / 철거 모드 중엔 굴착이 없다 (Q 설치는 인터랙터가 직접 막는다). 차량도 IsRiding 이라 같이 막힌다.
            if (Miner != null && PlayerController != null)
                Miner.InputLocked = () => PlayerController.IsRiding || (Interactor != null && Interactor.DemolitionMode);

            // 곡괭이 칸을 고르면 장착한다. 세이브 복원은 Restore(silent) 라 이걸 쏘지 않는다 —
            // 장착의 원천은 파일의 pickaxes.equipped 하나여야 한다.
            // 인벤 내용이 바뀌어 고른 칸에 곡괭이가 들어오는 경우도 같은 규칙을 탄다.
            if (Hotbar != null) Hotbar.SelectionChanged += OnHotbarSelectionChanged;
            if (Hotbar != null) Hotbar.Changed += SyncHeldType;   // 세이브 복원(silent)도 여기로 온다
            if (Inventory != null) Inventory.Changed += OnInventoryChangedForEquip;
            // 굴착을 시작하면 설치물 선택을 푼다 — 파는 동안 고스트가 시야에 남지 않게. 곡괭이 장착은 그대로다 (SPEC 13장).
            if (Miner != null) Miner.MiningStarted += OnMiningStarted;

            // 커서·조작 소유권을 한 곳으로 모은다. 열릴 수 있는 모달을 전부 등록한다.
            Gate.controller = PlayerController;
            Gate.miner = Miner;
            Gate.panning = Panning;
            Gate.clock = Clock;
            Gate.hud = Hud;
            // 모달 뷰는 전부 여기 등록한다 — 등록된 것끼리 한 번에 하나만 열리고(UiGate.TryOpen),
            // 열린 동안 커서·조작·크로스헤어·게임 입력(SurfaceInteractor.ModalOpen)이 같이 막힌다.
            // 2c 의 레버·하역장 UI 도 IModalView 를 구현하고 여기 한 줄이면 된다.
            Gate.Register(ShopView);
            Gate.Register(CartView);
            Gate.Register(MachineView);
            Gate.Register(InventoryPanel);
            Gate.Register(LeverView);
            Gate.Register(DockView);
            Gate.Register(VendorView);
            Gate.Register(PrecisionView);
            Gate.Register(UnloaderView);
            Gate.Register(FurnaceView);
            Gate.Register(CasterView);
            Gate.Register(CombinerView);
            Gate.Register(PauseMenu, pausesTime: true);   // ESC 메뉴만 게임 시간까지 멈춘다

            // 상점 앞 레일에 설치한 수레의 아이템도 판매 대상에 들어간다 (SPEC 4-1). 상자도 같은 규칙, 같은 거리(2a).
            // 2c 부터는 **8m 안의 수레와 상자 전부** — 하역장이 상자에 부어 놓은 광석이 옆에 선 수레에 가리면 안 된다.
            // 거리 판정은 여기서 한다. Shop 은 Minecart 를 직접 모른다. 인벤에 든 수레는 늘 비어 있어 셀 것이 없다.
            Shop.NearbyStorages = () =>
            {
                nearbyStorages.Clear();
                if (Yard != null && Yard.CartPlaced && Cart != null)
                {
                    Vector3 d = Cart.transform.position - Surface.ShopDoor;
                    d.y = 0f;
                    if (d.magnitude <= cartShopRange) nearbyStorages.Add(Cart.Inventory);
                }
                // 차량 인벤도 같은 식이다 — 상점 문에서 **발 위치 수평 거리** cartShopRange 이내 (차체 가장자리 기준이 아니다). 멀리 세운 차의 광석은 안 팔린다.
                if (Vehicles != null)
                {
                    Vehicles.VehiclesNear(Surface.ShopDoor, cartShopRange, nearbyVehicles);
                    for (int i = 0; i < nearbyVehicles.Count; i++)
                        nearbyStorages.Add(nearbyVehicles[i].Inventory);
                }
                if (Yard != null)
                    foreach (var box in Yard.BoxesNear(Surface.ShopDoor, cartShopRange))
                        nearbyStorages.Add(box.Inventory);
                return nearbyStorages;
            };

            // 곡괭이를 사거나 팔면 미너에 즉시 반영된다.
            Pickaxes.Changed += SyncPickaxe;
            SyncPickaxe();
        }

        readonly List<Inventory> nearbyStorages = new List<Inventory>(4);
        readonly List<Vehicle> nearbyVehicles = new List<Vehicle>(VehicleSpec.KindCount);   // 위 람다가 쓰는 재사용 목록 (할당 없이)

        // ── 광산 입구 확장 (상점 별도 행) ──

        /// <summary>입구 확장 계획 객체 — 미리보기(상점 UI 를 그릴 때마다)와 실행이 같은 것을 재사용한다 (<see cref="EntranceExpander.Plan"/> 이 매번 처음 상태로 되돌린다).</summary>
        readonly EntrancePlan entrancePlan = new EntrancePlan();

        /// <summary>설치물 이름 질의 — 메서드 그룹을 질의마다 새로 만들지 않게 한 번만 만든다.</summary>
        System.Func<Vector3Int, string> installNameAt;

        /// <summary>차량 겹침 질의 (<see cref="VehicleYard.OverlapsBounds"/>) — 위와 같은 이유로 한 번만 만든다.</summary>
        System.Func<Bounds, string> vehicleAt;

        /// <summary>
        /// 입구 확장이 읽는 바깥 상태: 광석을 받을 플레이어 인벤, 굴착·평탄화와 **같은** 광석 회계(<c>PlayerMiner.Ore</c>),
        /// 설치물 질의(보호 칸 + 이름 — 컨베이어·입구 경사로 표면 추종 레일까지), 차량 훅(<c>VehicleAt</c> — 설치된 차량이 파낼 상자와 겹치면 구매 거부).
        /// </summary>
        EntranceContext EntranceCtx() => new EntranceContext
        {
            Inventory = Inventory,
            Ore = Miner != null ? Miner.Ore : null,
            Protection = Yard,
            InstallNameAt = installNameAt,
            VehicleAt = vehicleAt,
        };

        /// <summary>
        /// 상점의 입구 콜백을 월드·야드에 잇는다 (<c>Shop.CartPlaced</c> 와 같은 방식 — Economy 는 World 를 모른다).
        /// 판정과 파기는 <see cref="EntranceExpander"/> 가 하고, 돈은 <c>Shop.TryBuyEntrance</c> 가 만진다 (월드가 거부하면 돈은 안 빠진다).
        /// 구매가 성공하면 <c>Shop.EntranceChanged</c> 로 열려 있는 상점 UI 가 새로 그려진다.
        /// </summary>
        void WireEntrance()
        {
            if (Shop == null || World == null) return;
            if (Yard != null) installNameAt = Yard.BlockingInstallName;
            if (Vehicles != null) vehicleAt = Vehicles.OverlapsBounds;

            Shop.EntranceStage = () => World.EntranceStage;

            // 미리보기: 지형은 안 건드린다. 계획이 거부면 그 사유, 아니면 null (Plan 이 Ok 면 Reason 을 null 로 둔다).
            Shop.EntranceBlockReason = stage => EntranceExpander.Plan(World, stage, EntranceCtx(), entrancePlan).Reason;

            // 실행: 계획이 허용이면 곧바로 판다 (Plan → Apply 가 한 호출). 거부 사유 또는 null.
            Shop.ExpandEntrance = stage =>
            {
                var plan = EntranceExpander.TryExpand(World, stage, EntranceCtx(), entrancePlan);
                if (!plan.Applied) return plan.Reason ?? Shop.EntranceUnavailable;

                Debug.Log($"[입구] {stage}단계({EntranceStages.Name(stage)})로 넓혔다 — 바뀐 표본 {plan.ChangeCount:N0}개, 깎은 부피 {plan.RemovedVolume:0.0} m³, " +
                          $"광석 {plan.OreItemsGained}개 받음");
                return null;
            };
        }

        void SyncPickaxe()
        {
            if (Pickaxes.Equipped.HasValue) Miner.pickaxe = Pickaxes.Equipped.Value;
            else Miner.Unequip();
        }

        void OnDestroy()
        {
            if (Pickaxes != null) Pickaxes.Changed -= SyncPickaxe;
            if (Hotbar != null) Hotbar.SelectionChanged -= OnHotbarSelectionChanged;
            if (Hotbar != null) Hotbar.Changed -= SyncHeldType;
            if (Inventory != null) Inventory.Changed -= OnInventoryChangedForEquip;
            if (Miner != null) Miner.MiningStarted -= OnMiningStarted;
        }
    }
}
