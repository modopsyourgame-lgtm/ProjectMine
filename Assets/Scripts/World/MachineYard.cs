using System.Collections.Generic;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 설치된 추출기와 상자를 모아 관리한다. 설치·철거·저장이 전부 여기를 거친다.
    ///
    /// **광맥 하나당 추출기 1대** 규칙은 광맥 원점 좌표를 키로 쓴 사전으로 지킨다.
    /// 광맥은 3x3x3 덩어리라 어느 칸(어느 표본)을 조준하든 같은 원점이 나오므로
    /// (<see cref="VoxelWorld.TryGetVeinOriginAt"/>), 덩어리 옆칸을 짚어 두 대를 놓는 우회가 막힌다.
    /// </summary>
    public class MachineYard : MonoBehaviour, IProtectionSource
    {
        public VoxelWorld world;
        /// <summary>
        /// 설치물이 나오고 돌아가는 플레이어 인벤. GameBootstrap 이 넣어준다.
        /// 설치물 재고는 더 이상 여기(옛 MachineStock)에 없다 — 인벤 아이템이다.
        /// 설치는 여기서 한 개를 뺀다(고른 핫바 칸이 지정되면 그 칸, 아니면 같은 종류 아무 칸).
        /// null 이면(에디터 스크린샷 리그) 재고 검사 없이 놓고, 철거한 것은 그냥 사라진다.
        /// </summary>
        public Items.Inventory PlayerInventory { get; set; }

        /// <summary>
        /// 인벤에서 설치물 한 개를 뺀다. fromSlot 이 지정되면 그 칸(핫바)에서, 아니면 종류로.
        /// 인벤이 없으면(리그) 성공으로 친다.
        /// </summary>
        bool Consume(Items.ItemType item, int fromSlot)
        {
            if (PlayerInventory == null) return true;
            if (fromSlot >= 0)
            {
                var slot = PlayerInventory.GetSlot(fromSlot);
                if (slot.Type != item || slot.Count <= 0) return false;
                return PlayerInventory.TakeFromSlot(fromSlot, 1) == 1;
            }
            return PlayerInventory.Remove(item, 1) == 1;
        }

        /// <summary>몸통에 쓸 머티리얼. GameBootstrap 이 지상과 같은 Unlit 을 넣어준다.</summary>
        public Material extractorMaterial;
        public Material boxMaterial;
        public Material leverMaterial;
        public Material dockMaterial;
        public Material vendorMaterial;

        [Header("2e-2 금고 / 컨테이너 (없으면 상자 재질로 그린다)")]
        public Material vaultMaterial;
        public Material containerMaterial;
        /// <summary>금고·컨테이너의 띠·손잡이·문 틈새. 어두운 색이라 상자와 몸통 색이 비슷해도 한눈에 갈린다.</summary>
        public Material storageAccentMaterial;

        [Header("2e-2 후속 언로더 (없으면 상자 재질로 그린다)")]
        /// <summary>몸통. 주둥이·화살표는 어두운 색(storageAccentMaterial)을 같이 쓴다.</summary>
        public Material unloaderMaterial;
        /// <summary>저장고 쪽의 연결관·윗면 입력 화살촉 — 몸통과 갈리는 밝은 색.</summary>
        public Material unloaderIntakeMaterial;

        [Header("2d-2 용광로 / 주조기 / 조합기")]
        public Material furnaceMaterial;
        public Material casterMaterial;
        public Material combinerMaterial;
        /// <summary>표식 색 — 용광로가 지금 녹이는 금속(비었으면 idle). 셋 다 GameBootstrap 이 넣어준다.</summary>
        public Material furnaceIdleMaterial;
        public Material furnaceCopperMaterial;
        public Material furnaceIronMaterial;
        public Material furnaceGoldMaterial;
        /// <summary>표식 색 — 주조기·조합기가 용광로에 붙었는가(연결됨=초록 / 안 됨=회색).</summary>
        public Material linkedMaterial;
        public Material unlinkedMaterial;

        /// <summary>2d-1 판매 크레딧. GameBootstrap 이 Shop 과 같은 인스턴스를 넣어준다 — 소지금은 한 곳뿐이다.</summary>
        public Economy.Finances Finances { get; set; }

        /// <summary>2c 광산수레. 레일 주행·하역장 판정이 본다. GameBootstrap 이 넣어준다 (없는 리그면 null).</summary>
        public Minecart Cart { get; set; }

        /// <summary>수레가 레일 위에 설치돼 있는가 (= 실체가 켜져 있는가). 인벤에 든 수레는 꺼져 있다 (SPEC 4-1).</summary>
        public bool CartPlaced => Cart != null && Cart.gameObject.activeSelf;

        public const string CartRailOnlyReason = "레일 위에만 놓을 수 있다";
        public const string CartOnlyOneReason = "수레는 한 대뿐이다";

        /// <summary>
        /// 수레를 이 칸에 놓을 수 있는가. 레일 칸이면 된다 — 지지·점유·경계는 레일이 놓일 때 이미 통과했다.
        /// 한 대뿐이므로 설치돼 있으면 거부.
        /// </summary>
        public bool CanInstallCart(Vector3Int cell, out string reason)
        {
            if (Cart == null) { reason = "수레가 없다"; return false; }
            if (CartPlaced) { reason = CartOnlyOneReason; return false; }
            var key = RailNetwork.IsSurfaceRampZone(cell) ? RailNetwork.SurfaceRampCell(cell.x, cell.z) : cell;
            if (Rails == null || !Rails.Has(key)) { reason = CartRailOnlyReason; return false; }
            reason = null;
            return true;
        }

        /// <summary>수레를 레일 칸에 설치한다. 인벤에서 한 개를 뺀다. 그 칸의 덱 중심에 정렬돼 켜진다. 못 놓으면 false.</summary>
        public bool InstallCart(Vector3Int cell, int fromSlot = -1)
        {
            if (!CanInstallCart(cell, out _)) return false;
            if (!Consume(Items.ItemType.Minecart, fromSlot)) return false;
            SeatCart(cell);
            Debug.Log($"[수레] 설치 @ {cell} → {Cart.transform.position}");
            return true;
        }

        /// <summary>세이브 복원 전용 — 재고 검사 없이 놓는다. 그 칸에 레일이 없으면(손상된 파일) false.</summary>
        public bool RestoreCart(Vector3Int cell)
        {
            if (Cart == null || Rails == null) return false;
            var key = RailNetwork.IsSurfaceRampZone(cell) ? RailNetwork.SurfaceRampCell(cell.x, cell.z) : cell;
            if (!Rails.Has(key)) return false;
            SeatCart(key);
            return true;
        }

        /// <summary>레일 조각의 중심(덱 높이)에 발을 두고 레일 축을 바라보게 한 뒤 켠다. 설치·복원이 같은 식을 쓴다.</summary>
        void SeatCart(Vector3Int cell)
        {
            var key = RailNetwork.IsSurfaceRampZone(cell) ? RailNetwork.SurfaceRampCell(cell.x, cell.z) : cell;
            Rails.TryGet(key, out var piece);
            Vector3 foot = RailNetwork.CenterPoint(piece);
            // 몸통 방향: 이어진 이웃이 있으면 그 축(북/남 이웃이면 z 축), 없으면 조각의 방향
            int mask = Rails.ConnectionMask(piece);
            bool ns = (mask & ((1 << (int)Facing.North) | (1 << (int)Facing.South))) != 0;
            bool ew = (mask & ((1 << (int)Facing.East) | (1 << (int)Facing.West))) != 0;
            Vector3 forward = ns && !ew ? Vector3.forward : ew && !ns ? Vector3.right : new Vector3(piece.Facing.Delta().x, 0f, piece.Facing.Delta().z);
            Cart.EndTravel();
            Cart.gameObject.SetActive(true);
            Cart.Seat(foot, forward);
        }

        /// <summary>수레를 철거할 수 있는가 (설치돼 있고, 달리는 중이 아니고, 수레와 내용물이 인벤에 들어간다).</summary>
        public bool CanRemoveCart(out string reason)
        {
            if (!CartPlaced) { reason = "설치된 수레가 없다"; return false; }
            if (Cart.IsTraveling) { reason = CartTravelingReason; return false; }
            if (!CanTakeBackWithContents(Items.ItemType.Minecart, Cart.Inventory)) { reason = null; return false; }   // 사유는 인터랙터의 인벤 가득 안내
            reason = null;
            return true;
        }

        /// <summary>
        /// 철거. 수레 한 개와 **안에 든 것까지** 인벤으로 돌아온다. 전부 들어갈 자리가 없으면 철거하지 않는다 (상자와 같은 규칙).
        /// 실체는 파괴하지 않고 끈다 — 하나뿐이라 다음 설치가 다시 켠다.
        /// </summary>
        public bool RemoveCart()
        {
            if (!CanRemoveCart(out _)) return false;
            if (!MoveContentsToPlayer(Cart.Inventory, out int moved)) return false;
            Cart.EndTravel();
            Cart.gameObject.SetActive(false);
            PlayerInventory?.Add(Items.ItemType.Minecart, 1);
            Debug.Log($"[수레] 철거" + (moved > 0 ? $" — 안에 있던 {moved}개도 인벤으로" : ""));
            return true;
        }

        /// <summary>컨베이어 몸통 색을 만들 때 쓴다. GameBootstrap 이 넣어준다.</summary>
        public SurfaceWorld surface;

        readonly Dictionary<Vector3Int, Extractor> byVein = new Dictionary<Vector3Int, Extractor>();
        readonly List<StorageBox> boxes = new List<StorageBox>();

        /// <summary>추출기가 서 있는 칸(Extractor.CellOf). 벨트·상자 설치 판정이 이 칸을 피한다.</summary>
        readonly HashSet<Vector3Int> extractorCells = new HashSet<Vector3Int>();

        /// <summary>칸 → 상자. 벨트 끝이 어느 상자로 넣을지 O(1)로 찾는다.</summary>
        readonly Dictionary<Vector3Int, StorageBox> boxAt = new Dictionary<Vector3Int, StorageBox>();

        // ── 2d-1 자동 판매기 ──
        readonly List<Vendor> vendors = new List<Vendor>();
        readonly Dictionary<Vector3Int, Vendor> vendorAt = new Dictionary<Vector3Int, Vendor>();

        public IReadOnlyList<Vendor> Vendors => vendors;
        public int VendorCount => vendors.Count;
        public Vendor VendorAtCell(Vector3Int cell) => vendorAt.TryGetValue(cell, out var v) ? v : null;

        // ── 2e-2 후속 언로더 ──
        readonly List<Unloader> unloaders = new List<Unloader>();
        readonly Dictionary<Vector3Int, Unloader> unloaderAt = new Dictionary<Vector3Int, Unloader>();

        /// <summary>
        /// 다음 Step 에서 먼저 볼 언로더 번호 — **마지막으로 꺼낸 언로더의 다음**. 한 저장고에 언로더가 여럿 붙어 재고가
        /// 모자랄 때 늘 같은 것이 먼저 가져가지 않게 한다(병합·주조기 커서와 같은 라운드로빈, SPEC 19장).
        /// </summary>
        int unloaderCursor;

        public IReadOnlyList<Unloader> Unloaders => unloaders;
        public int UnloaderCount => unloaders.Count;
        public Unloader UnloaderAtCell(Vector3Int cell) => unloaderAt.TryGetValue(cell, out var u) ? u : null;

        // ── 2d-2 용광로·주조기·조합기 ──
        readonly List<Furnace> furnaces = new List<Furnace>();
        readonly Dictionary<Vector3Int, Furnace> furnaceAt = new Dictionary<Vector3Int, Furnace>();
        readonly List<Caster> casters = new List<Caster>();
        readonly Dictionary<Vector3Int, Caster> casterAt = new Dictionary<Vector3Int, Caster>();
        readonly List<Combiner> combiners = new List<Combiner>();
        readonly Dictionary<Vector3Int, Combiner> combinerAt = new Dictionary<Vector3Int, Combiner>();

        public IReadOnlyList<Furnace> Furnaces => furnaces;
        public IReadOnlyList<Caster> Casters => casters;
        public IReadOnlyList<Combiner> Combiners => combiners;
        public int FurnaceCount => furnaces.Count;
        public int CasterCount => casters.Count;
        public int CombinerCount => combiners.Count;
        public Furnace FurnaceAtCell(Vector3Int cell) => furnaceAt.TryGetValue(cell, out var f) ? f : null;
        public Caster CasterAtCell(Vector3Int cell) => casterAt.TryGetValue(cell, out var c) ? c : null;
        public Combiner CombinerAtCell(Vector3Int cell) => combinerAt.TryGetValue(cell, out var c) ? c : null;

        // ── 2c 레일·레버·하역장 ──
        /// <summary>레일망. 컨베이어망과 같이 여기가 소유한다.</summary>
        public RailNetwork Rails { get; private set; }

        readonly RailRenderer railRenderer = new RailRenderer();
        public RailRenderer RailRenderer => railRenderer;

        readonly List<Lever> levers = new List<Lever>();
        readonly Dictionary<Vector3Int, Lever> leverAt = new Dictionary<Vector3Int, Lever>();
        readonly List<Dock> docks = new List<Dock>();
        readonly Dictionary<Vector3Int, Dock> dockAt = new Dictionary<Vector3Int, Dock>();

        public IReadOnlyList<Lever> Levers => levers;
        public IReadOnlyList<Dock> Docks => docks;
        public int LeverCount => levers.Count;
        public int DockCount => docks.Count;
        public Lever LeverAtCell(Vector3Int cell) => leverAt.TryGetValue(cell, out var l) ? l : null;
        public Dock DockAtCell(Vector3Int cell) => dockAt.TryGetValue(cell, out var d) ? d : null;

        /// <summary>
        /// 2b 컨베이어망. MonoBehaviour 가 아니라 여기가 소유하고 Update 에서 굴린다 —
        /// 독립 Update 를 두면 추출기와의 순서가 프레임마다 달라진다(2a 의 2배 산출 사고와 같은 함정).
        /// </summary>
        public ConveyorNetwork Conveyors { get; private set; }

        readonly ConveyorRenderer conveyorRenderer = new ConveyorRenderer();

        /// <summary>설치 미리보기. 벨트 렌더러와 같은 자리에서 그린다.</summary>
        public PlacementGhost Ghost { get; } = new PlacementGhost();

        /// <summary>테스트가 렌더 상태를 들여다볼 수 있게 열어 둔다.</summary>
        public ConveyorRenderer ConveyorRenderer => conveyorRenderer;

        [Tooltip("지지 블록이 사라진 벨트를 걷어내는 주기(초).")]
        public float supportSweepInterval = 0.25f;

        float sweepTimer;

        void Awake()
        {
            Conveyors = new ConveyorNetwork { World = world, SinkAt = SinkAtCell, SellAt = TrySell, MeltAt = TryMelt, OccupiedBy = OccupantOf };
            Rails = new RailNetwork { World = world, OccupiedBy = RailOccupantOf };
        }

        /// <summary>GameBootstrap 이 world 를 나중에 넣어 줄 수 있으므로 다시 물려준다.</summary>
        public void BindConveyors(SurfaceWorld surfaceWorld)
        {
            if (Conveyors == null) Conveyors = new ConveyorNetwork();
            Conveyors.World = world;
            Conveyors.SinkAt = SinkAtCell;
            Conveyors.SellAt = TrySell;
            Conveyors.MeltAt = TryMelt;
            Conveyors.OccupiedBy = OccupantOf;
            if (Rails == null) Rails = new RailNetwork();
            Rails.World = world;
            Rails.OccupiedBy = RailOccupantOf;
            surface = surfaceWorld;
            conveyorRenderer.Build(surfaceWorld);
            railRenderer.Build(surfaceWorld);
            Ghost.Build(surfaceWorld);
        }

        public StorageBox BoxAtCell(Vector3Int cell) =>
            boxAt.TryGetValue(cell, out var b) ? b : null;

        /// <summary>
        /// 벨트 끝이 넣을 인벤. 상자면 그 인벤. **싣기 하역장**이면 그 옆 레일 칸에 수레가 서 있을 때만 수레 인벤 —
        /// 수레가 없거나 달리는 중이거나 내리기 모드면 null 이라 벨트가 선다(역압). 내리기 하역장으로 들어오는 벨트가
        /// 수레에 도로 넣는 순환이 생기지 않는 것도 이 조건 덕이다.
        /// **언로더는 벨트가 넣는 곳이 아니다** — 여기서 null 이라 언로더를 향한 벨트는 끝에서 멈춘다(역압, SPEC 12·19장).
        /// 언로더는 저장고에서 벨트로 나가는 한쪽 길뿐이다.
        /// </summary>
        public Items.Inventory SinkAtCell(Vector3Int cell)
        {
            if (boxAt.TryGetValue(cell, out var b)) return b.Inventory;
            if (dockAt.TryGetValue(cell, out var d) && d.Mode == DockMode.Load && CartIsAt(d)) return Cart.Inventory;
            return null;
        }

        /// <summary>
        /// 설치물이 아닌 무언가가 이 칸을 차지하고 있으면 그 이름, 아니면 null — **차량이 선 칸에는 설치물을 놓을 수 없다**는 반대 방향 판정의 훅이다
        /// (<c>GameBootstrap</c> 이 <see cref="VehicleYard.ExtraOccupantName"/> 를 잇는다, 사유 "ATV가 있는 칸이다"). 차량이 설치물을 장애물로 보는 쪽은
        /// <see cref="HasObstacleAt"/> 이고 이쪽은 그 역방향이다 — 의존은 VehicleYard → MachineYard 한 방향이라 이 훅이 없으면 MachineYard 는 차량을 모른다.
        /// <see cref="OccupantOf"/> 와 <see cref="RailOccupantOf"/> 끝에서 부른다 — 설치물 12종·컨베이어·레일의 설치 판정이 전부 둘 중 하나를 거친다.
        /// 굴착 보호(<see cref="IsCellProtected"/>)·장애물 질의(<see cref="HasObstacleAt"/>)·입구 확장의 이름 질의(<see cref="BlockingInstallName"/>)는 설치물만 본다 —
        /// 차량은 파지 못하게 막는 대상이 아니고(굴착은 허용, 차는 중력으로 재안착), 입구 확장은 차량을 자기 훅(<c>EntranceContext.VehicleAt</c>)으로 따로 본다.
        /// </summary>
        public System.Func<Vector3Int, string> ExtraOccupant { get; set; }

        /// <summary>이 칸을 차지한 설치물 이름. 없으면 null. 벨트·상자·추출기·레일 설치 판정이 같이 쓴다. 마지막에 <see cref="ExtraOccupant"/>(차량)를 본다.</summary>
        public string OccupantOf(Vector3Int cell) => InstallNameAt(cell) ?? ExtraOccupant?.Invoke(cell);

        /// <summary>이 칸의 설치물 이름 (컨베이어 제외 — <see cref="BlockingInstallName"/> 이 따로 센다). 차량은 안 본다.</summary>
        string InstallNameAt(Vector3Int cell)
        {
            if (boxAt.TryGetValue(cell, out var box)) return box.DisplayName;   // 상자 / 금고 / 컨테이너
            if (extractorCells.Contains(cell)) return "추출기";
            if (leverAt.ContainsKey(cell)) return "레버";
            if (dockAt.ContainsKey(cell)) return "하역장";
            if (vendorAt.ContainsKey(cell)) return "판매기";
            if (unloaderAt.ContainsKey(cell)) return "언로더";
            if (furnaceAt.ContainsKey(cell)) return "용광로";
            if (casterAt.ContainsKey(cell)) return "주조기";
            if (combinerAt.ContainsKey(cell)) return "조합기";
            if (Rails != null && Rails.Has(cell)) return "레일";
            return null;
        }

        // ── 굴착 보호 (IProtectionSource) ─────────────────────────────────────

        /// <summary>
        /// 이 칸의 표본을 깎거나 다듬으면 안 되는가 — **설치물이 선 칸과 그 바로 아래 지지 칸**(<see cref="PlacementGround.OwnedSamples"/> 와 같은 표본 집합).
        /// 칸에 설치물이 있거나, 바로 위 칸에 설치물이 있어 이 칸이 그 지지 칸이면 참이다. 굴착 구(<see cref="TerrainCarver"/>)가 설치물에 걸치면
        /// 그 칸의 표본만 남기고 나머지만 깎이고, 조준점이 보호 칸이면 아무것도 안 깎고 사유를 띄운다. 지우려면 철거 모드로 먼저 걷는다(철거는 이 보호를 안 거친다).
        ///
        /// **별도 색인을 두지 않는다.** 설치·철거·세이브 복원(<c>Restore*</c> 는 판정을 안 거친다)·<see cref="Clear"/> 어느 경로든 설치물 사전이 곧 진실이라,
        /// 증분으로 유지하는 보호 집합은 경로 하나만 빠져도 라인이 무너진다. 그래서 묻는 순간 사전들에서 즉석으로 계산한다(칸마다 사전 조회 열몇 번 — 굴착 한 틱에
        /// 구가 걸치는 칸 상자가 ≤5x5x5 라 무시할 만하다).
        ///
        /// 입구 경사로 표면 추종 레일(<see cref="RailKind.SurfaceRamp"/>)은 박스(프리미티브)가 받치므로 지형을 지킬 이유가 없어 제외한다.
        /// 경사 레일은 자기 칸·그 아래 지지 칸에 더해 **출구 칸(c + 오르는 방향 + 위 한 칸)과 그 아래 지지 칸(디딤)** 도 지킨다 — 출구에 레일이 아직 없어도 마찬가지다
        /// (<see cref="RailNetwork.IsRampExit"/>). 경사 레일 바로 위 머리 칸(c + 위)은 공기라 지킬 표본이 없다.
        /// </summary>
        public bool IsCellProtected(Vector3Int cell) =>
            HasInstallAt(cell) || HasInstallAt(cell + Vector3Int.up) ||
            (Rails != null && (Rails.IsRampExit(cell) || Rails.IsRampExit(cell + Vector3Int.up)));

        /// <summary>이 칸에 설치물(어느 종류든)이 서 있는가. 컨베이어는 <see cref="OccupantOf"/> 가 안 보므로 따로 묻는다.</summary>
        bool HasInstallAt(Vector3Int cell)
        {
            if (Conveyors != null && Conveyors.Has(cell)) return true;
            if (boxAt.ContainsKey(cell) || extractorCells.Contains(cell)) return true;
            if (leverAt.ContainsKey(cell) || dockAt.ContainsKey(cell)) return true;
            if (vendorAt.ContainsKey(cell) || unloaderAt.ContainsKey(cell)) return true;
            if (furnaceAt.ContainsKey(cell) || casterAt.ContainsKey(cell) || combinerAt.ContainsKey(cell)) return true;
            // 레일은 표면 추종(입구 경사로 박스가 받침)만 빼고 지킨다. 경사 레일은 자기 칸 + 출구 칸(c+d+up)과 각각의 아래 지지 칸(= 디딤 c+d)까지 지켜야 한다 —
            // 출구 칸 쪽은 <see cref="RailNetwork.IsRampExit"/> 가 <see cref="IsCellProtected"/> 에서 따로 묻는다(출구에 레일이 없는 사슬 끝 경사도 출구 바닥을 소유한다).
            if (Rails != null && Rails.TryGet(cell, out var piece) && piece.Kind != RailKind.SurfaceRamp) return true;
            return false;
        }

        /// <summary>
        /// 이 칸을 차지한 설치물 이름 — **입구 확장이 지형을 깎기 전에 묻는다** (<see cref="EntranceExpander"/>, 사유 문구에 이름·칸 좌표가 들어간다).
        /// <see cref="OccupantOf"/> 가 컨베이어를 안 보고 <see cref="IsCellProtected"/> 가 입구 경사로 표면 추종 레일을 일부러 빼는 것과 달리,
        /// 여기는 **컨베이어와 표면 추종 레일까지 전부** 센다 — 확장이 그 칸의 표본을 깎으면 박스가 받치는 레일이라도 라인이 끊기기 때문이다. 없으면 null.
        /// </summary>
        public string BlockingInstallName(Vector3Int cell)
        {
            if (Conveyors != null && Conveyors.Has(cell)) return "컨베이어";
            return InstallNameAt(cell);   // 상자·추출기·레버·하역장·판매기·언로더·용광로·주조기·조합기·레일(표면 추종 포함) — 차량은 입구 확장의 VehicleAt 훅이 따로 본다
        }

        /// <summary>
        /// 이 칸이 **차량이 못 지나는 장애물**인가 — 컨베이어 + 모든 설치물 사전 + 레일 (설계: 설치물은 높이와 무관하게 칸 전체 높이의 벽이다, 0.08m 레일도 막는다).
        /// **입구 경사로 표면 추종 레일(<see cref="RailKind.SurfaceRamp"/>)은 장애물이 아니다** — 경사로는 차량이 지나가는 길이다 (결정으로 기록).
        /// 설치물이 하나도 없으면 사전 조회 없이 곧바로 false 다 (차량이 서브스텝마다 칸 100~125개를 묻는 비용을 지운다).
        /// <see cref="IsCellProtected"/> 의 "그 칸에 설치물이 선 칸" 판정(<see cref="HasInstallAt"/>)의 공개판 — 지지 칸·경사 레일 출구는 포함하지 않는다.
        /// </summary>
        public bool HasObstacleAt(Vector3Int cell)
        {
            if (!HasAnyInstall) return false;
            return HasInstallAt(cell);
        }

        /// <summary>설치물(컨베이어·레일 포함)이 하나라도 있는가. <see cref="HasObstacleAt"/> 의 얼리아웃 — 개수 필드 몇 개를 더할 뿐이라 싸다.</summary>
        public bool HasAnyInstall =>
            (Conveyors != null && Conveyors.Count > 0) || (Rails != null && Rails.Count > 0) ||
            boxAt.Count > 0 || extractorCells.Count > 0 || leverAt.Count > 0 || dockAt.Count > 0 ||
            vendorAt.Count > 0 || unloaderAt.Count > 0 || furnaceAt.Count > 0 || casterAt.Count > 0 || combinerAt.Count > 0;

        /// <summary>레일 설치 판정용 — 레일 자신은 RailNetwork 가 이미 보므로 벨트까지만. 마지막에 <see cref="ExtraOccupant"/>(차량).</summary>
        string RailOccupantOf(Vector3Int cell)
        {
            if (boxAt.TryGetValue(cell, out var box)) return box.DisplayName;
            if (extractorCells.Contains(cell)) return "추출기";
            if (leverAt.ContainsKey(cell)) return "레버";
            if (dockAt.ContainsKey(cell)) return "하역장";
            if (vendorAt.ContainsKey(cell)) return "판매기";
            if (unloaderAt.ContainsKey(cell)) return "언로더";
            if (furnaceAt.ContainsKey(cell)) return "용광로";
            if (casterAt.ContainsKey(cell)) return "주조기";
            if (combinerAt.ContainsKey(cell)) return "조합기";
            if (Conveyors != null && Conveyors.Has(cell)) return "컨베이어";
            return ExtraOccupant?.Invoke(cell);
        }

        /// <summary>
        /// target 칸에 판매기가 있고 item 이 판매가 매겨진 것이면 즉시 팔고 true.
        /// 컨베이어(ConveyorNetwork.SellAt)와 하역장(UnloadOne) 양쪽이 이 하나만 부른다 —
        /// "설치물은 판매가가 없어 거부된다" 규칙과 판매 기록이 두 곳에서 갈라지지 않게.
        /// </summary>
        bool TrySell(Vector3Int target, Items.ItemType item)
        {
            if (!vendorAt.TryGetValue(target, out var vendor)) return false;
            int price = Economy.PriceTable.SellPrice(item);
            if (price <= 0) return false;   // 설치물 등 판매가 없는 것은 거부 — 벨트가 역압으로 멈춘다
            vendor.RecordSale(price);
            Finances?.Earn(price);
            return true;
        }

        /// <summary>
        /// target 칸에 용광로가 있고 item 이 광석/사금이면 받아 녹이기 시작한다(2d-2). 이미 다른 광종으로
        /// 잠겨 있거나 버퍼가 가득 찼으면 Furnace.TryAcceptOre 자체가 거부한다 — 그때는 벨트가 역압으로 멈춘다.
        /// </summary>
        bool TryMelt(Vector3Int target, Items.ItemType item)
        {
            return furnaceAt.TryGetValue(target, out var furnace) && furnace.TryAcceptOre(item);
        }

        public IReadOnlyCollection<Extractor> Extractors => byVein.Values;
        public IReadOnlyList<StorageBox> Boxes => boxes;
        public int ExtractorCount => byVein.Count;
        public int BoxCount => boxes.Count;

        /// <summary>이 광맥에 이미 추출기가 있는가.</summary>
        public bool HasExtractorOn(Vector3Int veinOrigin) => byVein.ContainsKey(veinOrigin);

        public Extractor ExtractorOn(Vector3Int veinOrigin) =>
            byVein.TryGetValue(veinOrigin, out var e) ? e : null;

        // --- 설치 ---

        /// <summary>
        /// 광맥에 추출기를 설치한다. 인벤에서 한 대를 뺀다 — <paramref name="fromSlot"/> 이 지정되면
        /// 그 핫바 칸에서(0 이 되면 회색 0), 아니면 같은 종류 아무 칸에서.
        /// 이미 다른 추출기가 붙어 있거나 인벤에 없으면 null.
        /// </summary>
        public Extractor InstallExtractor(Vector3Int veinOrigin, BlockType veinType, ExtractorTier tier,
                                          int fromSlot = -1)
        {
            if (!CanInstallExtractor(veinOrigin, veinType, out _)) return null;
            if (!Consume(Items.ItemDatabase.ItemOf(tier), fromSlot)) return null;

            var go = new GameObject($"Extractor_{tier}_{veinOrigin.x}_{veinOrigin.y}_{veinOrigin.z}");
            go.transform.SetParent(transform, false);

            // 덩어리 윗면의 한 칸(+x+z) 바닥 한가운데. 자리는 Extractor.FootOf 하나가 정한다 —
            // 고스트·이송 칸·세이브 복원이 전부 같은 식을 읽는다.
            go.transform.position = Extractor.FootOf(veinOrigin);

            var extractor = go.AddComponent<Extractor>();
            extractor.Install(tier, veinOrigin, veinType);
            extractor.BuildBody(extractorMaterial);

            byVein[veinOrigin] = extractor;
            extractorCells.Add(Extractor.CellOf(veinOrigin));
            Debug.Log($"[추출기] 설치 — {ExtractorSpec.DisplayName(tier)} @ 광맥 {veinOrigin} ({veinType}). " +
                      $"설치된 추출기 {byVein.Count}대");
            return extractor;
        }

        /// <summary>인벤에 이 아이템 한 개 들어갈 자리가 있는가. 철거 전에 묻는다.</summary>
        public bool CanTakeBack(Items.ItemType item) =>
            PlayerInventory == null || PlayerInventory.RoomFor(item) >= 1;

        /// <summary>
        /// 설치물 한 개와 안에 든 것 **전부**가 인벤에 들어가는가. 하나라도 못 들어가면 false —
        /// 철거는 "전부 돌아오거나 아예 안 하거나" 다. 종류마다 따로 물으면 빈 칸 하나를 둘이 같이 세므로
        /// Inventory.CanAcceptAll 로 한꺼번에 본다.
        /// </summary>
        public bool CanTakeBackWithContents(Items.ItemType item, Items.Inventory contents)
        {
            if (PlayerInventory == null) return true;
            var wanted = contents != null ? contents.Contents() : new List<Items.Inventory.Slot>();
            wanted.Insert(0, new Items.Inventory.Slot { Type = item, Count = 1 });
            return PlayerInventory.CanAcceptAll(wanted);
        }

        /// <summary>
        /// 내용물을 플레이어 인벤으로 옮긴다. 실제로 들어간 만큼만 설치물에서 빼므로 시뮬레이션(CanAcceptAll)과
        /// 어긋나는 일이 생겨도 남은 것은 설치물 안에 그대로다 — 그때는 false 를 돌려주고 철거를 멈춘다.
        /// 옮긴 것이 없으면 아무것도 바뀌지 않는다.
        /// </summary>
        bool MoveContentsToPlayer(Items.Inventory contents, out int moved)
        {
            moved = 0;
            if (PlayerInventory == null || contents == null) return true;
            foreach (var slot in contents.Contents())
            {
                int added = PlayerInventory.Add(slot.Type, slot.Count);
                contents.Remove(slot.Type, added);
                moved += added;
            }
            if (contents.TotalCount() > 0)
            {
                Debug.LogError($"[설치물] 내용물 {contents.TotalCount()}개가 인벤에 못 들어갔다 — 철거를 멈춘다 (자리 검사와 실제 넣기가 어긋났다)");
                return false;
            }
            return true;
        }

        /// <summary>
        /// 철거. 설치물과 **안에 든 것까지** 인벤으로 돌아온다. 전부 들어갈 자리가 없으면 철거하지 않는다 —
        /// 땅에 놓인 물건도, 그 안의 광석도 소리 없이 사라지면 안 된다. 예전엔 내용물을 로그만 남기고 버렸다.
        /// 순서: 자리 검사 → 내용물 이동 → (전부 옮겨졌을 때만) 목록에서 빼고 설치물 아이템을 주고 파괴.
        /// </summary>
        public bool RemoveExtractor(Extractor extractor)
        {
            if (extractor == null || !byVein.ContainsKey(extractor.VeinOrigin)) return false;
            var item = Items.ItemDatabase.ItemOf(extractor.Tier);
            if (!CanTakeBackWithContents(item, extractor.Inventory)) return false;
            if (!MoveContentsToPlayer(extractor.Inventory, out int moved)) return false;

            byVein.Remove(extractor.VeinOrigin);
            extractorCells.Remove(Extractor.CellOf(extractor.VeinOrigin));
            PlayerInventory?.Add(item, 1);
            Debug.Log($"[추출기] 철거 — {ExtractorSpec.DisplayName(extractor.Tier)} @ 광맥 {extractor.VeinOrigin}" +
                      (moved > 0 ? $", 안에 있던 {moved}개도 인벤으로" : ""));

            Destroy(extractor.gameObject);
            return true;
        }

        /// <summary>
        /// 상자를 **칸에 맞춰** 놓는다.
        ///
        /// 예전에는 임의의 Vector3 였다. 컨베이어가 "출력 칸에 상자가 있는가" 를 물어야 하는데
        /// 중심이 x=10.02 면 몸통(±0.4m)은 눈에 칸 9 에 반쯤 걸쳐 있으면서 floor 는 칸 10 을 준다.
        /// 플레이어는 보이는 칸에 벨트를 대고 아이템은 영원히 정체한다.
        /// 두 상자가 같은 칸에 겹치는 것도 여기서 막는다.
        /// </summary>
        /// <summary>
        /// 이 칸에 상자를 놓을 수 있는가. **재고를 건드리지 않는다** — 고스트가 이걸 물어본다.
        ///
        /// 예전에는 InstallBox 가 "이미 상자가 있나" 만 보고 바로 놓았다. 지형을 안 보니
        /// 점프 중에 놓으면 공중에 뜨고, 벽을 보고 놓으면 바위 속으로 들어갔다.
        /// 컨베이어와 **같은 지지·점유 규칙**을 쓴다 — 둘 다 바닥에 놓는 물건이다(<see cref="CheckFloorCell"/>).
        /// </summary>
        public bool CanInstallBox(Vector3Int cell, out string reason)
        {
            if (boxAt.TryGetValue(cell, out var existing)) { reason = $"이미 {Korean.Subject(existing.DisplayName)} 있다"; return false; }
            return CheckFloorCell(cell, out reason);
        }

        /// <summary>추출기 자리 칸 안에 다른 광맥이 있다 — 곡괭이도 평탄화도 광맥은 못 치우므로 이 광맥에는 영영 못 놓는다(자연 광맥의 약 2%).</summary>
        public const string ExtractorVeinBlockedReason = "위 광맥이 막고 있어 설치할 수 없다";

        /// <summary>
        /// 추출기 자리 칸이 흙·돌로 막혀 있다(칸 안 표본 중 고체가 있고 그게 광맥은 아니다). 파내거나 평탄화 도구로 비운다 —
        /// 곡괭이로 파고 나면 광맥 위에 부분 밀도 껍질이 남아 다음 사유가 <see cref="PlacementGround.UnevenReason"/> 으로 이어지는 일이 흔하다(광맥은 곡괭이로 못 깎는다).
        /// </summary>
        public const string ExtractorBuriedReason = "광맥 위 칸을 파내야 한다 (추출기 자리)";

        /// <summary>
        /// 이 광맥에 추출기를 놓을 수 있는가. 재고를 건드리지 않는다 — 고스트·안내·Q 가 전부 이 하나를 묻는다.
        ///
        /// **(원점, 광종) 인자를 믿는다.** 월드의 광맥 재질을 다시 검증하지 않는다 — "이 조준점이 광맥인가" 는 입력 층이 필드에서 가려 원점을 넘기고
        /// (<see cref="Extractor.TryFindAimedVein"/>), 통합 테스트는 광맥이 없는 곳의 원점으로 추출기를 놓는다(가짜 광맥). 순서는 사유 우선순위다:
        /// 광맥인가 → 1대 규칙 → 점유(벨트·저장고·그 밖의 설치물) → 다른 광맥이 막음 → 지지 판정(<see cref="PlacementGround"/>). 점유 문구가 지형 사유에 가려지면 안 된다.
        ///
        /// 지형은 추출기 자리 칸 하나만 본다 — 칸 안이 비어 있고 바닥(광맥 윗면)이 평평하고 단단해야 한다. 대형·고정형 몸통이 위 칸으로 삐져나오는 것은 보지 않는다(SPEC 11장).
        /// 광맥 윗면은 광맥 표본이 불변이라 늘 단단하다 — 껍질(광맥 위에 남은 부분 밀도 흙)이 있으면 평평하지 않아 거부되고 평탄화 도구가 치운다.
        /// </summary>
        public bool CanInstallExtractor(Vector3Int veinOrigin, BlockType veinType, out string reason)
        {
            if (!VeinDistribution.IsVein(veinType)) { reason = "광맥이 아니다"; return false; }
            if (HasExtractorOn(veinOrigin)) { reason = "이미 추출기가 설치돼 있다"; return false; }

            var cell = Extractor.CellOf(veinOrigin);
            if (Conveyors != null && Conveyors.Has(cell)) { reason = "추출기 자리에 컨베이어가 있다"; return false; }
            if (boxAt.TryGetValue(cell, out var boxOnTop)) { reason = "추출기 자리에 " + Korean.Subject(boxOnTop.DisplayName) + " 있다"; return false; }
            // 그 밖의 점유(레버·하역장·레일 2c, 판매기·용광로·주조기·조합기 2d, 언로더)는 이름을 OccupantOf 한 곳이 안다.
            // 예전엔 여기에 레버·하역장·레일만 손으로 적혀 있어서, 판매기·용광로·주조기·조합기가 선 칸에도 추출기가 겹쳐
            // 설 수 있었다(2e-2 후속에서 언로더를 이 검사에 넣다가 발견해 함께 고쳤다).
            string occupant = OccupantOf(cell);
            if (occupant != null) { reason = "추출기 자리에 " + Korean.Subject(occupant) + " 있다"; return false; }

            // 광산 발자국 안(윗면 y=0 포함 — F9 치트 광맥은 윗면이 지표다)만 지형을 본다. 발자국 밖은 지상 프리미티브라 밀도 장이 없다.
            if (world != null && PlacementGround.InMine(cell))
            {
                var field = world.Field;
                if (CellHasSolidVein(field, cell)) { reason = ExtractorVeinBlockedReason; return false; }

                var verdict = PlacementGround.Evaluate(field, cell);
                if (verdict != PlacementGround.Verdict.Ok)
                {
                    reason = verdict == PlacementGround.Verdict.Buried ? ExtractorBuriedReason : PlacementGround.ReasonOf(verdict);
                    return false;
                }
            }
            reason = null;
            return true;
        }

        /// <summary>
        /// 이 칸 안에 고체(밀도 ≥ Iso)이면서 광맥 재질인 표본이 하나라도 있는가 — 다른 광맥이 추출기 자리를 막고 있다.
        /// 광맥은 칸에 정렬된 6x6x6 표본이라 칸은 통째로 광맥이거나 아니다. 밀도로 거르는 것은 입구 트렌치가 광맥 위 껍질을 0.75 로 낮춰도 고체로 남기 때문이다.
        /// </summary>
        static bool CellHasSolidVein(DensityField field, Vector3Int cell)
        {
            PlacementGround.Base(cell, out int i0, out int j0, out int k0);
            int n = WorldSettings.SamplesPerMeter;
            for (int dk = 0; dk < n; dk++)
            for (int dj = 0; dj < n; dj++)
            for (int di = 0; di < n; di++)
                if (field.DensityAt(i0 + di, j0 + dj, k0 + dk) >= DensityScale.Iso
                    && VeinDistribution.IsVein(field.MaterialAt(i0 + di, j0 + dj, k0 + dk))) return true;
            return false;
        }

        /// <summary>
        /// 저장고(상자·금고·컨테이너)를 놓는다. 인벤에서 그 티어의 아이템 한 개를 뺀다 (InstallExtractor 와 같은 규칙).
        /// 티어를 안 주면 상자다 — 2e-2 이전 호출부가 그대로 상자를 놓는다.
        /// </summary>
        public StorageBox InstallBox(Vector3Int cell, float yaw = 0f, int fromSlot = -1,
                                     StorageTier tier = StorageTier.Box)
        {
            var item = Items.ItemDatabase.ItemOf(tier);
            if (item == Items.ItemType.None) return null;   // 범위 밖 티어
            if (!CanInstallBox(cell, out _)) return null;
            if (!Consume(item, fromSlot)) return null;

            var box = SpawnBox(cell, yaw, tier);
            Debug.Log($"[{box.DisplayName}] 설치 @ 칸 {cell} — 설치된 저장고 {boxes.Count}개");
            return box;
        }

        StorageBox SpawnBox(Vector3Int cell, float yaw, StorageTier tier)
        {
            var go = new GameObject($"StorageBox_{tier}_{cell.x}_{cell.y}_{cell.z}");
            go.transform.SetParent(transform, false);

            // 몸통(StorageSpec.BodySize)은 티어마다 크기가 다르지만 전부 한 칸(XZ ≤ 0.96, 높이 ≤ 1.0) 안에 들고,
            // BuildBody 가 localPosition y = 높이/2 로 놓으므로 칸 바닥에 원점을 두면 몸통이 칸 안에 정확히 들어간다.
            go.transform.position = new Vector3(cell.x + 0.5f, cell.y, cell.z + 0.5f);

            // 금고·컨테이너는 몸통이 칸을 거의 꽉 채운다(0.9 / 0.96) — 임의 각도로 놓이면 45° 에서 대각선(1.27~1.36m)이
            // 칸 밖으로 삐져나가 옆 벨트·설치물과 겹쳐 보인다. "차지하는 칸은 1칸" 이라 90° 단위로 맞춘다.
            // 상자(0.8)는 예전 그대로 임의 각도다(세이브의 방향 복원이 그 값을 쓴다).
            if (tier != StorageTier.Box) yaw = Mathf.Round(yaw / 90f) * 90f;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            var box = go.AddComponent<StorageBox>();
            box.Bind(cell, tier);
            switch (tier)
            {
                case StorageTier.Vault:
                    box.BuildBody(vaultMaterial != null ? vaultMaterial : boxMaterial, storageAccentMaterial);
                    break;
                case StorageTier.Container:
                    box.BuildBody(containerMaterial != null ? containerMaterial : boxMaterial, storageAccentMaterial);
                    break;
                default:
                    box.BuildBody(boxMaterial);
                    break;
            }
            boxes.Add(box);
            boxAt[cell] = box;
            return box;
        }

        /// <summary>철거. 저장고와 안에 든 것 전부가 인벤으로 돌아온다. 전부 들어갈 자리가 없으면 철거하지 않는다.</summary>
        public bool RemoveBox(StorageBox box)
        {
            if (box == null || !boxes.Contains(box)) return false;
            var item = Items.ItemDatabase.ItemOf(box.Tier);
            if (!CanTakeBackWithContents(item, box.Inventory)) return false;
            if (!MoveContentsToPlayer(box.Inventory, out int moved)) return false;
            boxes.Remove(box);

            boxAt.Remove(box.Cell);
            PlayerInventory?.Add(item, 1);
            Debug.Log($"[{box.DisplayName}] 철거" + (moved > 0 ? $" — 안에 있던 {moved}개도 인벤으로" : ""));

            Destroy(box.gameObject);
            return true;
        }

        /// <summary>
        /// 판매기를 놓을 수 있는가. **지상(y ≥ 0)** 인지부터 본다 — 광산 안이면 다른 사유(블록 안·바닥
        /// 없음 등)가 먼저 통과해 버릴 수 있어서, 이 검사가 나머지보다 앞서야 한다(SPEC 15장).
        /// 그 외 규칙은 상자와 같다(상점 건물 안·웅덩이 거부, 평평하고 단단한 바닥 위에만 — <see cref="CheckFloorCell"/>).
        /// "지상" 은 y ≥ 0 이라 **광산 윗면(y=0) 발자국 칸**에는 놓인다(B-2에서 광산 안 설치 차단이 걷혔다).
        /// </summary>
        public const string VendorGroundOnlyReason = "지상에만 놓을 수 있다";

        public bool CanInstallVendor(Vector3Int cell, out string reason)
        {
            if (cell.y < 0) { reason = VendorGroundOnlyReason; return false; }
            if (vendorAt.ContainsKey(cell)) { reason = "이미 판매기가 있다"; return false; }
            return CheckFloorCell(cell, out reason);
        }

        public Vendor InstallVendor(Vector3Int cell, int fromSlot = -1)
        {
            if (!CanInstallVendor(cell, out _)) return null;
            if (!Consume(Items.ItemType.Vendor, fromSlot)) return null;

            var vendor = SpawnVendor(cell);
            Debug.Log($"[판매기] 설치 @ 칸 {cell} — 설치된 판매기 {vendors.Count}개");
            return vendor;
        }

        Vendor SpawnVendor(Vector3Int cell)
        {
            var go = new GameObject($"Vendor_{cell.x}_{cell.y}_{cell.z}");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(cell.x + 0.5f, cell.y, cell.z + 0.5f);

            var vendor = go.AddComponent<Vendor>();
            vendor.Bind(cell);
            vendor.BuildBody(vendorMaterial != null ? vendorMaterial : boxMaterial);

            vendors.Add(vendor);
            vendorAt[cell] = vendor;
            return vendor;
        }

        public bool RemoveVendor(Vendor vendor)
        {
            if (vendor == null || !vendors.Contains(vendor)) return false;
            if (!CanTakeBack(Items.ItemType.Vendor)) return false;

            vendors.Remove(vendor);
            vendorAt.Remove(vendor.Cell);
            PlayerInventory?.Add(Items.ItemType.Vendor, 1);
            Debug.Log($"[판매기] 철거 — 누적 {vendor.SoldCount}개 / {vendor.Revenue:N0}원은 기록에서도 사라진다");

            Destroy(vendor.gameObject);
            return true;
        }

        /// <summary>세이브 복원 전용 — 재고 검사 없이 놓고 누계를 되돌린다.</summary>
        public Vendor RestoreVendor(Vector3Int cell, int soldCount, int revenue)
        {
            if (vendorAt.ContainsKey(cell)) return null;
            var vendor = SpawnVendor(cell);
            vendor.Restore(soldCount, revenue);
            return vendor;
        }

        // ═══════════════════════════════════════════════════════════════════
        // 2d-2 — 용광로 / 주조기 / 조합기
        // ═══════════════════════════════════════════════════════════════════
        //
        // 셋 다 Vendor 와 같은 모양(List + Dictionary<Vector3Int,T>, Spawn/Install/Remove/Restore)을
        // 그대로 따른다. **위치 제한은 없다** — Vendor 의 "지상만" 검사(CanInstallVendor 맨 앞줄)는
        // 여기 옮기지 않는다(SPEC 16장 "설치 위치 제한을 두지 않는다").

        public bool CanInstallFurnace(Vector3Int cell, out string reason) => CanInstallSmelter(cell, "용광로", out reason);
        public bool CanInstallCaster(Vector3Int cell, out string reason) => CanInstallSmelter(cell, "주조기", out reason);
        public bool CanInstallCombiner(Vector3Int cell, out string reason) => CanInstallSmelter(cell, "조합기", out reason);

        /// <summary>용광로·주조기·조합기 공통 자리 판정 — 상자와 같은 규칙(위치 제한 없음, <see cref="CheckFloorCell"/>).</summary>
        bool CanInstallSmelter(Vector3Int cell, string displayName, out string reason)
        {
            if (furnaceAt.ContainsKey(cell) || casterAt.ContainsKey(cell) || combinerAt.ContainsKey(cell))
            { reason = $"이미 {Korean.Subject(displayName)} 있다"; return false; }
            return CheckFloorCell(cell, out reason);
        }

        public Furnace InstallFurnace(Vector3Int cell, int fromSlot = -1)
        {
            if (!CanInstallFurnace(cell, out _)) return null;
            if (!Consume(Items.ItemType.Furnace, fromSlot)) return null;
            var furnace = SpawnFurnace(cell);
            Debug.Log($"[용광로] 설치 @ 칸 {cell} — 설치된 용광로 {furnaces.Count}대");
            return furnace;
        }

        public Caster InstallCaster(Vector3Int cell, int fromSlot = -1)
        {
            if (!CanInstallCaster(cell, out _)) return null;
            if (!Consume(Items.ItemType.Caster, fromSlot)) return null;
            var caster = SpawnCaster(cell);
            Debug.Log($"[주조기] 설치 @ 칸 {cell} — 설치된 주조기 {casters.Count}대");
            return caster;
        }

        public Combiner InstallCombiner(Vector3Int cell, int fromSlot = -1)
        {
            if (!CanInstallCombiner(cell, out _)) return null;
            if (!Consume(Items.ItemType.Combiner, fromSlot)) return null;
            var combiner = SpawnCombiner(cell);
            Debug.Log($"[조합기] 설치 @ 칸 {cell} — 설치된 조합기 {combiners.Count}대");
            return combiner;
        }

        Furnace SpawnFurnace(Vector3Int cell)
        {
            var go = new GameObject($"Furnace_{cell.x}_{cell.y}_{cell.z}");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(cell.x + 0.5f, cell.y, cell.z + 0.5f);

            var furnace = go.AddComponent<Furnace>();
            furnace.Bind(cell);
            furnace.BuildBody(furnaceMaterial != null ? furnaceMaterial : boxMaterial);
            furnace.SetIndicatorMaterial(furnaceIdleMaterial != null ? furnaceIdleMaterial : furnaceMaterial);

            furnaces.Add(furnace);
            furnaceAt[cell] = furnace;
            return furnace;
        }

        Caster SpawnCaster(Vector3Int cell)
        {
            var go = new GameObject($"Caster_{cell.x}_{cell.y}_{cell.z}");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(cell.x + 0.5f, cell.y, cell.z + 0.5f);

            var caster = go.AddComponent<Caster>();
            caster.Bind(cell);
            caster.BuildBody(casterMaterial != null ? casterMaterial : boxMaterial);
            caster.SetLinkColor(unlinkedMaterial != null ? unlinkedMaterial : casterMaterial);

            casters.Add(caster);
            casterAt[cell] = caster;
            return caster;
        }

        Combiner SpawnCombiner(Vector3Int cell)
        {
            var go = new GameObject($"Combiner_{cell.x}_{cell.y}_{cell.z}");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(cell.x + 0.5f, cell.y, cell.z + 0.5f);

            var combiner = go.AddComponent<Combiner>();
            combiner.Bind(cell);
            combiner.BuildBody(combinerMaterial != null ? combinerMaterial : boxMaterial);
            combiner.SetLinkColor(unlinkedMaterial != null ? unlinkedMaterial : combinerMaterial);

            combiners.Add(combiner);
            combinerAt[cell] = combiner;
            return combiner;
        }

        /// <summary>
        /// 철거. 안 녹은 광석(OreBuffer)은 다른 설치물과 같은 규칙으로 인벤에 돌아온다. **녹은 금속은
        /// 아이템이 아니라 돌려줄 방법이 없다** — 그대로 사라진다(SPEC 16장이 명시한 전제를 그대로 따른다).
        /// </summary>
        public bool RemoveFurnace(Furnace furnace)
        {
            if (furnace == null || !furnaces.Contains(furnace)) return false;
            if (!CanTakeBackWithContents(Items.ItemType.Furnace, furnace.OreBuffer)) return false;
            if (!MoveContentsToPlayer(furnace.OreBuffer, out int moved)) return false;

            int lostMolten = furnace.MoltenAmount;
            furnaces.Remove(furnace);
            furnaceAt.Remove(furnace.Cell);
            PlayerInventory?.Add(Items.ItemType.Furnace, 1);
            Debug.Log($"[용광로] 철거" + (moved > 0 ? $" — 안 녹은 광석 {moved}개도 인벤으로" : "") +
                      (lostMolten > 0 ? $", 녹은 금속 {lostMolten}은 아이템이 아니라 사라졌다" : ""));

            Destroy(furnace.gameObject);
            return true;
        }

        public bool RemoveCaster(Caster caster)
        {
            if (caster == null || !casters.Contains(caster)) return false;
            if (!CanTakeBackWithContents(Items.ItemType.Caster, caster.OutputBuffer)) return false;
            if (!MoveContentsToPlayer(caster.OutputBuffer, out int moved)) return false;

            casters.Remove(caster);
            casterAt.Remove(caster.Cell);
            PlayerInventory?.Add(Items.ItemType.Caster, 1);
            Debug.Log($"[주조기] 철거" + (moved > 0 ? $" — 만든 주괴 {moved}개도 인벤으로" : ""));

            Destroy(caster.gameObject);
            return true;
        }

        public bool RemoveCombiner(Combiner combiner)
        {
            if (combiner == null || !combiners.Contains(combiner)) return false;
            if (!CanTakeBackWithContents(Items.ItemType.Combiner, combiner.OutputBuffer)) return false;
            if (!MoveContentsToPlayer(combiner.OutputBuffer, out int moved)) return false;

            combiners.Remove(combiner);
            combinerAt.Remove(combiner.Cell);
            PlayerInventory?.Add(Items.ItemType.Combiner, 1);
            Debug.Log($"[조합기] 철거" + (moved > 0 ? $" — 만든 합금 {moved}개도 인벤으로" : ""));

            Destroy(combiner.gameObject);
            return true;
        }

        /// <summary>세이브 복원 전용 — 재고 검사 없이 놓는다.</summary>
        public Furnace RestoreFurnace(Vector3Int cell, Items.ItemType oreType, int oreCount, int moltenAmount, int lockedMetal)
        {
            if (furnaceAt.ContainsKey(cell)) return null;
            var furnace = SpawnFurnace(cell);
            furnace.Restore(oreType, oreCount, moltenAmount, lockedMetal);
            return furnace;
        }

        public Caster RestoreCaster(Vector3Int cell, Items.ItemType outputType, int outputCount)
        {
            if (casterAt.ContainsKey(cell)) return null;
            var caster = SpawnCaster(cell);
            caster.Restore(outputType, outputCount);
            return caster;
        }

        public Combiner RestoreCombiner(Vector3Int cell, Items.ItemType outputType, int outputCount)
        {
            if (combinerAt.ContainsKey(cell)) return null;
            var combiner = SpawnCombiner(cell);
            combiner.Restore(outputType, outputCount);
            return combiner;
        }

        /// <summary>cell 의 4방위 이웃 중 용광로가 있는 것들. 조합기 판정과 주조기·조합기의 연결 표식이 같이 쓴다.</summary>
        public int AdjacentFurnaces(Vector3Int cell, Furnace[] buffer)
        {
            int n = 0;
            for (int k = 0; k < 4 && n < buffer.Length; k++)
                if (furnaceAt.TryGetValue(cell + ((Facing)k).Delta(), out var f)) buffer[n++] = f;
            return n;
        }

        // ═══════════════════════════════════════════════════════════════════
        // 2e-2 후속 — 언로더 (붙은 저장고 → 앞쪽 컨베이어, SPEC 19장)
        // ═══════════════════════════════════════════════════════════════════
        //
        // Vendor·용광로와 같은 모양(List + Dictionary<Vector3Int,T>, Spawn/Install/Remove/Restore)이다. 다른 점 셋:
        //  1) **방향(Facing)이 있다** — 내보내는 쪽. R 로 돌리고, 저장한다.
        //  2) 저장하는 것은 자리·방향·지정 종류뿐이다. 붙은 저장고·출구 벨트는 매 Step 이웃에서 다시 찾는다
        //     (주조기가 용광로를 찾는 것과 같다) — 복원 순서가 상관없고 "끊어진 링크" 라는 상태가 없다.
        //  3) **버퍼가 없다** — 철거해도 돌려줄 내용물이 없다(인벤에 아이템 하나 들어갈 자리만 본다).

        /// <summary>
        /// 바닥에 놓는 1칸 설치물의 공통 자리 판정 — 상자·판매기·용광로·주조기·조합기·언로더가 전부 이 하나를 쓴다(예전엔 각자 복사본이었다).
        /// 컨베이어 판정(<see cref="ConveyorNetwork.CanPlace"/>)과 같은 순서·같은 지형 질의다. 각 설치물 고유의 첫 검사(이미 있다 / 판매기 지상 한정)는 호출한 쪽이 먼저 한다.
        /// <c>Conveyors == null</c>(리그)이면 지형·점유를 안 보고 통과한다.
        /// </summary>
        bool CheckFloorCell(Vector3Int cell, out string reason)
        {
            reason = null;
            if (Conveyors == null) return true;
            return CheckFloorChain(cell, out reason);
        }

        /// <summary>
        /// 자리 판정 사슬 본체 — **웅덩이 → 경계 → 상점 건물 → 칸이 막힘(벨트·지형) → 다른 설치물 → 지지** 순서다.
        /// 점유 검사가 지지(지형) 검사보다 **먼저**라 "추출기 자리에 X 가 있다" 같은 문구가 지형 사유에 가려지지 않는다.
        /// 막힘·지지의 지형 질의는 <see cref="ConveyorNetwork.IsCellFree"/> / <see cref="ConveyorNetwork.CheckSupport"/> 한 곳이 하고 거기서
        /// <see cref="PlacementGround"/> 를 부른다 — 설치물 12종이 같은 판정을 쓴다. 입구 경사로 구역 거부(<see cref="ConveyorNetwork.EntranceRampReason"/>)도
        /// 그 <c>CheckSupport</c> 첫 줄이라 점유 검사 뒤·지형 질의 앞에서 모든 비레일 설치물이 같은 사유를 받는다. 벨트가 이미 있는 칸은 "블록 안에는 놓을 수 없다" 로 나온다(예전 그대로).
        /// 레버·하역장(<see cref="CanInstallStation"/>)은 <c>Conveyors == null</c> 이어도 이 사슬을 타되 지형 두 줄(막힘·지지)만 건너뛴다.
        /// </summary>
        bool CheckFloorChain(Vector3Int cell, out string reason)
        {
            if (cell.y == 0 && SurfaceWorld.IsGroundPlaneCell(cell) && SurfaceWorld.IsPondCell(cell)) { reason = ConveyorNetwork.PondReason; return false; }
            if (!ConveyorSettings.InBoundsWithSurface(cell)) { reason = PlacementGround.OutOfMineReason; return false; }
            if (SurfaceWorld.IsBlockedByStructure(cell, out reason)) return false;
            if (Conveyors != null && !Conveyors.IsCellFree(cell)) { reason = PlacementGround.BuriedReason; return false; }
            string occupant = OccupantOf(cell);   // 추출기 칸·레일·레버·하역장 …도 여기서 걸린다 (반대 방향 판정과 대칭)
            if (occupant != null) { reason = $"{Korean.Subject(occupant)} 있는 칸이다"; return false; }
            if (Conveyors != null && !Conveyors.CheckSupport(cell, out reason)) return false;
            reason = null;
            return true;
        }

        /// <summary>
        /// 이 칸에 언로더를 놓을 수 있는가. 재고를 건드리지 않는다 — 고스트가 묻는다. **붙은 저장고가 있어야 놓이는 것은 아니다** —
        /// 용광로 옆 주조기처럼 연결은 매 Step 다시 찾으므로(저장고를 나중에 붙여도, 떼도 된다) 놓는 순간에는 묻지 않고,
        /// 지금 붙은 저장고가 몇 개인지는 <see cref="StorageMaskAround"/> 가 고스트·안내에 알려 준다.
        /// </summary>
        public bool CanInstallUnloader(Vector3Int cell, out string reason)
        {
            if (unloaderAt.ContainsKey(cell)) { reason = "이미 언로더가 있다"; return false; }
            return CheckFloorCell(cell, out reason);
        }

        /// <summary>언로더를 놓는다. 인벤에서 한 개를 뺀다(고른 핫바 칸이 지정되면 그 칸에서). facing 은 **내보내는 쪽**이다.</summary>
        public Unloader InstallUnloader(Vector3Int cell, Facing facing, int fromSlot = -1)
        {
            if (!CanInstallUnloader(cell, out _)) return null;
            if (!Consume(Items.ItemType.Unloader, fromSlot)) return null;

            var unloader = SpawnUnloader(cell, facing, Items.ItemType.None);
            Debug.Log($"[언로더] 설치 @ 칸 {cell} → {facing.DisplayName()}쪽, 붙은 저장고 {UnloaderShape.IntakeCount(unloader.IntakeMask)}개 — 설치된 언로더 {unloaders.Count}개");
            return unloader;
        }

        Unloader SpawnUnloader(Vector3Int cell, Facing facing, Items.ItemType filter)
        {
            var go = new GameObject($"Unloader_{cell.x}_{cell.y}_{cell.z}");
            go.transform.SetParent(transform, false);
            go.transform.position = ConveyorShape.FloorCenter(cell);

            var unloader = go.AddComponent<Unloader>();
            unloader.Bind(cell, facing);
            var body = unloaderMaterial != null ? unloaderMaterial : boxMaterial;
            var dark = storageAccentMaterial != null ? storageAccentMaterial : body;
            var light = unloaderIntakeMaterial != null ? unloaderIntakeMaterial : body;
            unloader.BuildBody(body, dark, light);
            unloader.SetFilter(filter);   // 벨트를 탈 수 없는 종류면 거부돼 미지정으로 남는다
            RefreshUnloaderMarker(unloader);
            unloader.SetIntakeMask(StorageMaskAround(cell, facing));

            unloaders.Add(unloader);
            unloaderAt[cell] = unloader;
            return unloader;
        }

        /// <summary>
        /// 철거. 버퍼가 없어 돌려줄 내용물이 없다 — 인벤에 언로더 한 개 들어갈 자리만 본다(없으면 거부).
        /// 꺼내던 저장고에서는 아무것도 사라지지 않는다.
        /// </summary>
        public bool RemoveUnloader(Unloader unloader)
        {
            if (unloader == null || !unloaders.Contains(unloader)) return false;
            if (!CanTakeBack(Items.ItemType.Unloader)) return false;

            unloaders.Remove(unloader);
            unloaderAt.Remove(unloader.Cell);
            PlayerInventory?.Add(Items.ItemType.Unloader, 1);
            Debug.Log($"[언로더] 철거 @ 칸 {unloader.Cell} — 꺼낸 개수 {unloader.Moved}개는 기록에서 사라진다");

            Destroy(unloader.gameObject);
            return true;
        }

        /// <summary>세이브 복원 전용 — 재고 검사 없이 놓는다. 벨트를 탈 수 없는 지정 종류는 미지정으로 복원된다.</summary>
        public Unloader RestoreUnloader(Vector3Int cell, Facing facing, Items.ItemType filter)
        {
            if (unloaderAt.ContainsKey(cell)) return null;
            return SpawnUnloader(cell, facing, filter);
        }

        /// <summary>지정 종류를 바꾼다(UI 가 부른다). 벨트를 탈 수 없는 종류는 거부하고 false. None 이면 지정 해제.</summary>
        public bool SetUnloaderFilter(Unloader unloader, Items.ItemType item)
        {
            if (unloader == null || !unloaders.Contains(unloader)) return false;
            if (!unloader.SetFilter(item)) return false;
            RefreshUnloaderMarker(unloader);
            return true;
        }

        readonly Dictionary<Items.ItemType, Material> unloaderMarkerMaterials = new Dictionary<Items.ItemType, Material>();

        /// <summary>지정 종류 표식 재질 — 벨트 위 아이템과 같은 색(ConveyorRenderer.ItemColorOf). 미지정이면 null(표식 없음).</summary>
        Material UnloaderMarkerMaterial(Items.ItemType item)
        {
            if (item == Items.ItemType.None) return null;
            if (unloaderMarkerMaterials.TryGetValue(item, out var cached) && cached != null) return cached;
            var made = surface != null ? surface.CreateUnlitMaterial(ConveyorRenderer.ItemColorOf(item)) : boxMaterial;
            unloaderMarkerMaterials[item] = made;
            return made;
        }

        void RefreshUnloaderMarker(Unloader unloader) => unloader.SetMarker(UnloaderMarkerMaterial(unloader.Filter));

        /// <summary>
        /// cell 의 앞(facing)을 뺀 세 방향 중 **저장고가 붙은 쪽**을 비트로 (비트 k = <see cref="Facing"/> k). 실물의 연결관·고스트의
        /// 연결관·꺼내는 원천이 전부 이 하나를 본다 — 보이는 것과 꺼내는 곳이 다를 수 없다. 저장하지 않는다(매번 이웃에서).
        /// </summary>
        public int StorageMaskAround(Vector3Int cell, Facing facing)
        {
            int mask = 0;
            for (int k = 0; k < 4; k++)
            {
                if ((Facing)k == facing) continue;
                if (boxAt.ContainsKey(cell + ((Facing)k).Delta())) mask |= 1 << k;
            }
            return mask;
        }

        readonly StorageBox[] unloadSources = new StorageBox[4];

        /// <summary>
        /// 언로더 전부의 한 프레임. 각자 초당 <see cref="Unloader.ItemsPerSecond"/> 개까지 — 크레딧이 1 이 되면 한 개 꺼내고,
        /// 막혀 있으면 크레딧을 1 에서 멈춘다(풀려도 몰아서 꺼내지 않는다). **시작 위치는 마지막으로 꺼낸 언로더의 다음**이다 —
        /// 한 저장고에 언로더가 여럿 붙어 재고가 모자랄 때(예: 초당 2개만 들어오는 저장고에 둘) 늘 앞선 것이 가져가 뒤의 것이
        /// 굶는 일을 막는다. 재고가 넉넉하면 서로 상관없이 각자 초당 2개다.
        /// </summary>
        void StepUnloaders(float dt)
        {
            int n = unloaders.Count;
            if (n == 0) return;

            int start = unloaderCursor % n;
            for (int k = 0; k < n; k++)
            {
                int index = (start + k) % n;
                var u = unloaders[index];
                if (u == null) continue;

                // 연결관 표식은 실제 이웃에서 다시 — 저장고를 붙이면 생기고 떼면 사라진다.
                u.SetIntakeMask(StorageMaskAround(u.Cell, u.Facing));

                u.Credit = Mathf.Min(u.Credit + Unloader.ItemsPerSecond * dt, 1f);
                if (u.Credit < 1f - 1e-4f) continue;   // 1/60 초 프레임에서 30프레임(=0.5초)에 정확히 한 개 — 부동소수 오차로 한 프레임 밀리지 않게

                if (TryUnloadOne(u))
                {
                    u.Credit = Mathf.Max(0f, u.Credit - 1f);
                    unloaderCursor = (index + 1) % n;
                }
            }
        }

        /// <summary>
        /// 언로더 하나가 한 개 꺼내 앞 벨트에 올린다. 못 하면 false — **이때 저장고에서는 아무것도 빠지지 않는다.**
        ///  1. 앞 칸의 벨트가 이 언로더 칸을 입력으로 인정하고 **지금 비어 있어야** 한다(아니면 안 꺼낸다 — 막히면 저장고에 그대로).
        ///  2. 원천은 앞을 뺀 세 방향에 붙은 **저장고**(boxAt)뿐이다. 수레·추출기·용광로·주조기·조합기·판매기는 안 본다.
        ///  3. 저장고가 여럿이면 커서부터 번갈아, 꺼낼 게 있는 첫 저장고에서 한 개(비었거나 지정 종류가 없는 저장고는 건너뛴다).
        ///  4. 벨트에 **먼저** 올리고 성공했을 때만 저장고에서 뺀다 (DrainToConveyor 와 같은 순서).
        /// </summary>
        bool TryUnloadOne(Unloader u)
        {
            if (Conveyors == null || Conveyors.Count == 0) return false;

            Vector3Int front = u.Cell + u.Facing.Delta();
            int belt = Conveyors.IndexAt(front);
            if (belt < 0 || !Conveyors.Accepts(belt, u.Cell)) return false;

            int n = 0;
            for (int k = 0; k < 4; k++)
            {
                var side = (Facing)k;
                if (side == u.Facing) continue;
                if (boxAt.TryGetValue(u.Cell + side.Delta(), out var box)) unloadSources[n++] = box;
            }
            if (n == 0) return false;

            int start = u.SourceCursor % n;
            for (int j = 0; j < n; j++)
            {
                int s = (start + j) % n;
                var inventory = unloadSources[s].Inventory;
                var type = PickUnloadType(inventory, u.Filter);
                if (type == Items.ItemType.None) continue;

                if (!Conveyors.TryInjectInto(front, u.Cell, type)) return false;
                inventory.Remove(type, 1);
                u.SourceCursor = (s + 1) % n;
                u.Moved++;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 이 저장고에서 꺼낼 종류. 지정했으면 그것(없으면 None), 미지정이면 **벨트를 탈 수 있는 종류 중 순서상 첫 번째로
        /// 들어 있는 것**(<see cref="Items.ItemDatabase.FilterableItems"/> — 광석 6종 다음 주괴·합금 6종, 정밀 컨베이어 지정 목록과
        /// 같은 순서). 주괴·합금도 꺼낸다 — 보관함 UI 에 행이 없어 손으로 못 꺼내던 것에 처음으로 출구가 생겼다(SPEC 18장 미해결).
        /// </summary>
        static Items.ItemType PickUnloadType(Items.Inventory inventory, Items.ItemType filter)
        {
            if (filter != Items.ItemType.None)
                return inventory.TotalCount(filter) > 0 ? filter : Items.ItemType.None;
            foreach (var type in Items.ItemDatabase.FilterableItems)
                if (inventory.TotalCount(type) > 0) return type;
            return Items.ItemType.None;
        }

        /// <summary>
        /// 언로더 UI 용 상태 — 지정 / 꺼내는 곳(붙은 저장고) / 내보내는 곳(앞 벨트) / 꺼낸 개수. 꾸미지 않는다(SPEC 19장).
        /// 어느 저장고에서 어느 쪽으로 나가는지를 글로도 말해 준다 — 몸통의 화살표·연결관과 같은 정보다.
        /// </summary>
        public string UnloaderStatus(Unloader u)
        {
            if (u == null) return "";

            string pick = u.Filter == Items.ItemType.None
                ? "지정 없음 — 아무 종류나 꺼낸다"
                : $"지정: {Items.ItemDatabase.DisplayName(u.Filter)} (이것만 꺼낸다)";

            var names = new List<string>(3);
            for (int k = 0; k < 4; k++)
            {
                var side = (Facing)k;
                if (side == u.Facing) continue;
                if (boxAt.TryGetValue(u.Cell + side.Delta(), out var box)) names.Add(box.DisplayName);
            }
            string source = names.Count > 0
                ? $"꺼내는 곳: 붙은 저장고 {names.Count}개 ({string.Join(", ", names)})"
                : "꺼내는 곳: 붙은 저장고가 없다";

            bool connected = Conveyors != null && Conveyors.AcceptsFrom(u.Cell + u.Facing.Delta(), u.Cell);
            string outlet = connected
                ? $"내보내는 곳: {u.Facing.DisplayName()}쪽 벨트"
                : $"내보내는 곳: {u.Facing.DisplayName()}쪽 — 받아 줄 벨트가 없다";

            return $"{pick}\n{source}\n{outlet}\n꺼낸 개수 {u.Moved:N0}개 · 초당 {Unloader.ItemsPerSecond:0.#}개";
        }

        // --- 찾기 ---

        /// <summary>이 지점에서 가장 가까운 설치물. 추출기와 상자를 함께 본다.</summary>
        public Component NearestPlaceable(Vector3 point, float range)
        {
            Component best = null;
            float bestDistance = range;

            foreach (var e in byVein.Values)
            {
                if (e == null) continue;
                float d = Flat(e.transform.position, point);
                if (d < bestDistance) { bestDistance = d; best = e; }
            }
            foreach (var b in boxes)
            {
                if (b == null) continue;
                float d = Flat(b.transform.position, point);
                if (d < bestDistance) { bestDistance = d; best = b; }
            }
            foreach (var l in levers)
            {
                if (l == null) continue;
                float d = Flat(l.transform.position, point);
                if (d < bestDistance) { bestDistance = d; best = l; }
            }
            foreach (var k in docks)
            {
                if (k == null) continue;
                float d = Flat(k.transform.position, point);
                if (d < bestDistance) { bestDistance = d; best = k; }
            }
            foreach (var v in vendors)
            {
                if (v == null) continue;
                float d = Flat(v.transform.position, point);
                if (d < bestDistance) { bestDistance = d; best = v; }
            }
            foreach (var u in unloaders)
            {
                if (u == null) continue;
                float d = Flat(u.transform.position, point);
                if (d < bestDistance) { bestDistance = d; best = u; }
            }
            foreach (var f in furnaces)
            {
                if (f == null) continue;
                float d = Flat(f.transform.position, point);
                if (d < bestDistance) { bestDistance = d; best = f; }
            }
            foreach (var c in casters)
            {
                if (c == null) continue;
                float d = Flat(c.transform.position, point);
                if (d < bestDistance) { bestDistance = d; best = c; }
            }
            foreach (var c in combiners)
            {
                if (c == null) continue;
                float d = Flat(c.transform.position, point);
                if (d < bestDistance) { bestDistance = d; best = c; }
            }
            return best;
        }

        static float Flat(Vector3 a, Vector3 b)
        {
            a.y = 0f; b.y = 0f;
            return Vector3.Distance(a, b);
        }

        /// <summary>상점 판매에 넣을 상자들 — 문에서 range 안에 있는 것 전부, 가까운 순.</summary>
        public List<StorageBox> BoxesNear(Vector3 point, float range)
        {
            var list = new List<StorageBox>();
            foreach (var b in boxes)
                if (b != null && Flat(b.transform.position, point) <= range) list.Add(b);
            list.Sort((a, c) => Flat(a.transform.position, point).CompareTo(Flat(c.transform.position, point)));
            return list;
        }

        /// <summary>상점 판매에 넣을 상자 인벤. 상점 문에서 range 안에 있는 것 중 가장 가까운 하나.</summary>
        public StorageBox NearestBox(Vector3 point, float range)
        {
            StorageBox best = null;
            float bestDistance = range;
            foreach (var b in boxes)
            {
                if (b == null) continue;
                float d = Flat(b.transform.position, point);
                if (d < bestDistance) { bestDistance = d; best = b; }
            }
            return best;
        }

        /// <summary>
        /// 한 프레임. 순서가 규칙이다.
        ///  1. 추출기가 인접 벨트로 내용물을 밀어낸다 — **Tick 보다 먼저** 해야 한다.
        ///     Extractor.Tick 은 가득 차면 곧바로 반환하므로, 나중에 빼내면 가득 찬 추출기가
        ///     영원히 멈춘 채로 남는다("연결하면 버퍼가 차지 않는다" 가 그 순간 거짓이 된다).
        ///  2. 추출기가 산출한다.
        ///  3. 벨트가 한 칸씩 옮긴다.
        ///  4. 이따금 지지를 잃은 벨트를 걷어낸다.
        /// </summary>
        void Update() => Step(Time.deltaTime);

        /// <summary>프레임에 기대지 않고 직접 굴릴 수 있는 이음매. 테스트가 이걸 부른다.</summary>
        public void Step(float dt)
        {
            if (dt <= 0f) return;

            foreach (var e in byVein.Values)
            {
                if (e == null) continue;
                RefreshOutlet(e);
                DrainToConveyor(e);
                e.Tick(dt);
                DrainToConveyor(e);   // 방금 나온 한 개도 곧바로 태운다
            }

            // 2c: 하역장은 벨트가 옮기기 전에 수레에서 꺼내(내리기) 벨트에 태운다 — 추출기와 같은 자리.
            foreach (var d in docks)
            {
                if (d == null) continue;
                RefreshDockWiring(d);
                StepDock(d, dt);
            }

            // 2e-2 후속: 언로더도 벨트가 옮기기 전에 저장고에서 꺼내 앞 벨트에 올린다 — 하역장·추출기와 같은 자리.
            StepUnloaders(dt);

            Conveyors?.Tick(dt);

            // 2d-2: 벨트가 이번 프레임에 막 넣어준 광석까지 같은 프레임에 녹이도록 Conveyors.Tick 뒤에 둔다
            // (광석 투입은 Conveyors.Tick 안의 Deliver → MeltAt 경로다 — 추출기처럼 스스로 만들어내지 않는다).
            foreach (var f in furnaces)
            {
                if (f == null) continue;
                f.Tick(dt);
                f.SetIndicatorMaterial(FurnaceIndicatorMaterial(f.LockedMetal));
            }

            foreach (var c in casters)
            {
                if (c == null) continue;
                RefreshFurnaceLinks(c.Cell, out int linkedN);
                c.SetLinkedFurnaces(furnaceLinkBuffer, linkedN);
                c.SetLinkColor(linkedN > 0 ? linkedMaterial : unlinkedMaterial);
                RefreshCasterOutlet(c);
                DrainCasterOutput(c);
                c.Tick(dt);
                DrainCasterOutput(c);
            }

            foreach (var c in combiners)
            {
                if (c == null) continue;
                RefreshFurnaceLinks(c.Cell, out int linkedN);
                c.SetLinkedFurnaces(furnaceLinkBuffer, linkedN);
                c.SetLinkColor(c.TryGetActiveMetals(out _, out _) ? linkedMaterial : unlinkedMaterial);
                RefreshCombinerOutlet(c);
                DrainCombinerOutput(c);
                c.Tick(dt);
                DrainCombinerOutput(c);
            }

            // 2c: 수레 주행은 여기서 굴린다 — Minecart 에는 Update 가 없다. 테스트가 Step 하나로 전부 굴린다.
            if (Cart != null && Cart.IsTraveling) Cart.TickTravel(dt);

            sweepTimer += dt;
            if (sweepTimer < supportSweepInterval) return;
            sweepTimer = 0f;
            SweepConveyorSupports();
            SweepRailSupports();
        }

        /// <summary>
        /// 지지를 잃은 벨트를 실려 있던 광석과 함께 걷어내 인벤으로 돌려준다.
        /// **인벤이 둘 다 못 받는 벨트는 걷어내지 않는다** — 지지 없이 떠 있지만 사라지지는 않는다.
        /// 자리가 생기면 다음 스윕(0.25초)이 회수한다. 산 물건은 어떤 경로로도 사라지지 않는다.
        /// 예전엔 걷어낸 뒤에 인벤에 넣어 보고 못 넣으면 잃었다.
        ///
        /// 지형이 바뀔 때마다 이벤트를 쏘지 않고 주기로 훑는 이유: 굴착 말고도 세이브 복원(VoxelDelta)이
        /// 한 번에 수만 표본을 바꾸고, 치트도 지형을 바꾼다. 어느 경로로 지형이 바뀌든 같은 검사로 잡힌다.
        /// 판정은 <see cref="ConveyorNetwork.SweepUnsupported"/> — 설치 판정보다 느슨하다(받치는 게 남아 있기만 하면 둔다).
        /// 굴착은 설치물과 지지 칸을 깎지 못하니(<see cref="IsCellProtected"/>) 이 스윕이 걷는 것은 평탄화·직접 편집·치트처럼 보호를 거치지 않고 바닥이 사라진 경우다.
        /// </summary>
        public int SweepConveyorSupports()
        {
            if (Conveyors == null || Conveyors.Count == 0) return 0;

            int n = Conveyors.SweepUnsupported(TryReclaimConveyor);
            int deferred = Conveyors.Deferred;
            if (n > 0 || deferred != DeferredConveyors)
            {
                Debug.Log($"[컨베이어] 지지 블록이 사라져 {n}개를 회수했다 (인벤으로 돌아감" +
                          (deferred > 0 ? $", 인벤이 가득 차 {deferred}개는 제자리에 남겨 둔다" : "") + $"). {Conveyors}");
            }
            DeferredConveyors = deferred;
            return n;
        }

        /// <summary>
        /// 벨트 하나와 그 위에 실려 있던 광석을 인벤에 실제로 넣는다. 둘 다 들어갈 때만 true — 그때만 스윕이 걷어낸다.
        /// 실린 광석도 플레이어 것이라 벨트와 함께 돌아온다 (예전엔 사라졌다).
        /// </summary>
        bool TryReclaimConveyor(ConveyorKind kind, Items.ItemType carried)
        {
            if (PlayerInventory == null) return true;
            var belt = Items.ItemDatabase.ItemOf(kind);
            if (carried == Items.ItemType.None) return PlayerInventory.Add(belt, 1) == 1;

            var both = new List<Items.Inventory.Slot>
            {
                new Items.Inventory.Slot { Type = belt, Count = 1 },
                new Items.Inventory.Slot { Type = carried, Count = 1 },
            };
            if (!PlayerInventory.CanAcceptAll(both)) return false;
            PlayerInventory.Add(belt, 1);
            PlayerInventory.Add(carried, 1);
            return true;
        }

        /// <summary>지지를 잃었지만 인벤이 가득 차 아직 제자리에 남아 있는 벨트 수. 진단·테스트용.</summary>
        public int DeferredConveyors { get; private set; }

        /// <summary>
        /// 배출구를 벨트 배치에 맞춘다. 받아 주는 벨트가 붙은 쪽마다 홈통이 나오고, 떼면 사라진다.
        /// 이송(DrainToConveyor)도 같은 방향들만 쓴다 — 홈통은 저쪽인데 아이템은 이쪽으로 가면 거짓말이다.
        /// </summary>
        public void RefreshOutlet(Extractor e)
        {
            int n = 0;
            if (Conveyors != null && Conveyors.Count > 0)
                n = Conveyors.GetOutlets(Extractor.CellOf(e.VeinOrigin), outletBuffer);
            e.SetOutlets(outletBuffer, n);
        }

        readonly Vector3Int[] outletBuffer = new Vector3Int[ConveyorNetwork.MaxOutlets];

        /// <summary>
        /// 추출기 안의 것을 배출구 벨트로 밀어낸다. 출구가 여럿이면 **번갈아** 보낸다 — 커서에서 시작해
        /// 다 시도하고, 성공한 출구의 다음으로 커서를 옮긴다. 막힌 출구는 건너뛴다 (분산 벨트 TryHandOff 와 같은 규칙).
        /// 벨트가 없으면 아무 일도 없다 — 그때는 예전처럼 자기 버퍼에 쌓인다.
        /// </summary>
        void DrainToConveyor(Extractor e)
        {
            if (Conveyors == null || Conveyors.Count == 0) return;
            int n = e.OutletCount;
            if (n <= 0) return;

            var produced = e.Produced;
            if (produced == Items.ItemType.None) return;

            var from = Extractor.CellOf(e.VeinOrigin);
            for (int guard = 0; guard < 4; guard++)
            {
                if (e.Inventory.TotalCount(produced) <= 0) return;

                int start = e.OutletCursor % n;
                bool sent = false;
                for (int k = 0; k < n && !sent; k++)
                {
                    int b = (start + k) % n;
                    if (!Conveyors.TryInjectInto(from + e.OutletAt(b), from, produced)) continue;
                    e.Inventory.Remove(produced, 1);
                    e.OutletCursor = (b + 1) % n;
                    sent = true;
                }
                if (!sent) return;   // 전부 막혔다 — 버퍼에 쌓인다 (역압)
            }
        }

        // ═══════════════════════════════════════════════════════════════════
        // 2d-2 — 용광로 표식 / 주조기·조합기 배출 (Extractor 의 RefreshOutlet/DrainToConveyor 와 같은 방식)
        // ═══════════════════════════════════════════════════════════════════

        Material FurnaceIndicatorMaterial(MetalKind? locked)
        {
            if (!locked.HasValue) return furnaceIdleMaterial != null ? furnaceIdleMaterial : furnaceMaterial;
            switch (locked.Value)
            {
                case MetalKind.Copper: return furnaceCopperMaterial != null ? furnaceCopperMaterial : furnaceMaterial;
                case MetalKind.Iron: return furnaceIronMaterial != null ? furnaceIronMaterial : furnaceMaterial;
                case MetalKind.Gold: return furnaceGoldMaterial != null ? furnaceGoldMaterial : furnaceMaterial;
                default: return furnaceMaterial;
            }
        }

        readonly Furnace[] furnaceLinkBuffer = new Furnace[4];

        /// <summary>cell 에 인접한 용광로를 furnaceLinkBuffer 에 채운다. 매 Step 다시 계산한다 — 저장하지 않는다.</summary>
        void RefreshFurnaceLinks(Vector3Int cell, out int n) => n = AdjacentFurnaces(cell, furnaceLinkBuffer);

        void RefreshCasterOutlet(Caster c)
        {
            int n = 0;
            if (Conveyors != null && Conveyors.Count > 0) n = Conveyors.GetOutlets(c.Cell, outletBuffer);
            c.SetOutlets(outletBuffer, n);
        }

        void DrainCasterOutput(Caster c)
        {
            if (Conveyors == null || Conveyors.Count == 0) return;
            int n = c.OutletCount;
            if (n <= 0) return;
            var slot = c.OutputBuffer.GetSlot(0);
            if (!slot.HasItem) return;
            var produced = slot.Type;

            for (int guard = 0; guard < 4; guard++)
            {
                if (c.OutputBuffer.TotalCount(produced) <= 0) return;
                int start = c.OutletCursor % n;
                bool sent = false;
                for (int k = 0; k < n && !sent; k++)
                {
                    int b = (start + k) % n;
                    if (!Conveyors.TryInjectInto(c.Cell + c.OutletAt(b), c.Cell, produced)) continue;
                    c.OutputBuffer.Remove(produced, 1);
                    c.OutletCursor = (b + 1) % n;
                    sent = true;
                }
                if (!sent) return;
            }
        }

        void RefreshCombinerOutlet(Combiner c)
        {
            int n = 0;
            if (Conveyors != null && Conveyors.Count > 0) n = Conveyors.GetOutlets(c.Cell, outletBuffer);
            c.SetOutlets(outletBuffer, n);
        }

        void DrainCombinerOutput(Combiner c)
        {
            if (Conveyors == null || Conveyors.Count == 0) return;
            int n = c.OutletCount;
            if (n <= 0) return;
            var slot = c.OutputBuffer.GetSlot(0);
            if (!slot.HasItem) return;
            var produced = slot.Type;

            for (int guard = 0; guard < 4; guard++)
            {
                if (c.OutputBuffer.TotalCount(produced) <= 0) return;
                int start = c.OutletCursor % n;
                bool sent = false;
                for (int k = 0; k < n && !sent; k++)
                {
                    int b = (start + k) % n;
                    if (!Conveyors.TryInjectInto(c.Cell + c.OutletAt(b), c.Cell, produced)) continue;
                    c.OutputBuffer.Remove(produced, 1);
                    c.OutletCursor = (b + 1) % n;
                    sent = true;
                }
                if (!sent) return;
            }
        }

        void LateUpdate()
        {
            conveyorRenderer.Render(Conveyors);
            railRenderer.Render(Rails);
        }

        /// <summary>세이브 복원 전에 판을 비운다. 수레는 내린다 — 복원이 파일의 칸에 다시 놓는다.</summary>
        public void Clear()
        {
            foreach (var e in byVein.Values)
                if (e != null) Destroy(e.gameObject);
            byVein.Clear();
            extractorCells.Clear();

            foreach (var b in boxes)
                if (b != null) Destroy(b.gameObject);
            boxes.Clear();
            boxAt.Clear();
            Conveyors?.Clear();

            foreach (var l in levers)
                if (l != null) Destroy(l.gameObject);
            levers.Clear();
            leverAt.Clear();
            foreach (var d in docks)
                if (d != null) Destroy(d.gameObject);
            docks.Clear();
            dockAt.Clear();

            foreach (var v in vendors)
                if (v != null) Destroy(v.gameObject);
            vendors.Clear();
            vendorAt.Clear();

            foreach (var u in unloaders)
                if (u != null) Destroy(u.gameObject);
            unloaders.Clear();
            unloaderAt.Clear();
            unloaderCursor = 0;

            foreach (var f in furnaces)
                if (f != null) Destroy(f.gameObject);
            furnaces.Clear();
            furnaceAt.Clear();
            foreach (var c in casters)
                if (c != null) Destroy(c.gameObject);
            casters.Clear();
            casterAt.Clear();
            foreach (var c in combiners)
                if (c != null) Destroy(c.gameObject);
            combiners.Clear();
            combinerAt.Clear();

            Rails?.Clear();
            if (Cart != null)
            {
                Cart.EndTravel();
                Cart.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// 세이브 복원 전용. 재고 검사 없이 그대로 놓는다.
        /// 자리는 저장된 좌표가 아니라 광맥 원점에서 다시 계산한다 — 그래야 몸통 자리를 바꿔도
        /// 옛 세이브의 추출기가 예전 자리(네 칸 꼭짓점)에 남지 않는다. 세이브 버전을 올릴 일이 아니다.
        ///
        /// **판정을 안 거친다**(<see cref="CanInstallExtractor"/> 도, 광맥이 지금 월드에 있는지도). 산 물건은 복원에서 사라지지 않는다 —
        /// 광맥이 없는 곳이면 환불도 거부도 하지 않고 경고만 남긴다(지형을 먼저 완전히 복원한 뒤 부르므로 정상 세이브에서는 안 난다).
        /// </summary>
        public Extractor RestoreExtractor(Vector3Int veinOrigin, BlockType veinType, ExtractorTier tier)
        {
            if (byVein.ContainsKey(veinOrigin)) return null;

            if (world != null && !(world.TryGetVeinOriginAt(veinOrigin.x, veinOrigin.y, veinOrigin.z, out var foundOrigin, out _) && foundOrigin == veinOrigin))
                Debug.LogWarning($"[추출기] 복원한 추출기의 광맥 {veinOrigin} ({veinType}) 이 지금 월드에 없다 — 그대로 세운다 (치트 광맥 표가 복원되지 않았거나 다른 지형의 세이브일 수 있다).");

            var go = new GameObject($"Extractor_{tier}_{veinOrigin.x}_{veinOrigin.y}_{veinOrigin.z}");
            go.transform.SetParent(transform, false);
            go.transform.position = Extractor.FootOf(veinOrigin);

            var extractor = go.AddComponent<Extractor>();
            extractor.Install(tier, veinOrigin, veinType);
            extractor.BuildBody(extractorMaterial);
            byVein[veinOrigin] = extractor;
            extractorCells.Add(Extractor.CellOf(veinOrigin));
            return extractor;
        }

        /// <summary>세이브 복원 전용.</summary>
        public StorageBox RestoreBox(Vector3Int cell, float yaw, StorageTier tier = StorageTier.Box)
        {
            if (boxAt.ContainsKey(cell)) return null;
            return SpawnBox(cell, yaw, tier);
        }

        // ═══════════════════════════════════════════════════════════════════
        // 2c — 레일 / 레버 / 하역장 / 수레 주행
        // ═══════════════════════════════════════════════════════════════════

        public const string RailEndOnlyReason = "레일 끝 옆에만 놓을 수 있다";
        public const string RailSideOnlyReason = "레일 옆에만 놓을 수 있다";
        public const string RailEndTakenReason = "하역장이 붙은 끝이다";
        public const string CartOnRailReason = "수레가 위에 있다";
        public const string CartTravelingReason = "수레가 달리는 중이다";

        // ── 레일 ──

        /// <summary>레일을 놓을 수 있는가. RailNetwork 판정 + "레버·하역장이 붙은 끝을 이으면 안 된다" + 고리 금지.</summary>
        public bool CanPlaceRail(Vector3Int cell, RailKind kind, Facing facing, out string reason)
        {
            if (Rails == null) { reason = "레일망이 없다"; return false; }
            if (!Rails.CanPlace(cell, kind, facing, out reason)) return false;

            var piece = new RailPiece { Cell = cell, Kind = RailNetwork.EffectiveKind(cell, kind), Facing = facing };
            int n = Rails.NeighborsOf(piece, railScratch);
            for (int i = 0; i < n; i++)
            {
                // 이 이웃이 지금 끝 칸(이웃 ≤ 1)이고 하역장이 붙어 있으면, 이어 붙이는 순간 끝이 아니게 된다 — 수레가 거기 안 선다.
                // 레버는 상관없다 (어느 칸 옆이든 되고, 레버 쪽 끝은 당길 때 사슬에서 다시 찾는다).
                // 외톨이(이웃 0)에 하나를 붙이는 것은 여전히 끝이라 된다 — 정거장 끝부터 깔기 시작하거나 걷어낸 중간 칸을 되놓는 길.
                if (Rails.Degree(railScratch[i]) == 1 && HasDockAt(railScratch[i])) { reason = RailEndTakenReason; return false; }
            }
            if (n == 2)
            {
                // 두 이웃이 이미 같은 사슬이면 고리가 된다 — 레버가 끝을 못 찾는다.
                if (Rails.TryGetChain(railScratch[0], railChain) && railChain.Contains(railScratch[1]))
                {
                    reason = "레일이 고리가 된다";
                    return false;
                }
            }
            reason = null;
            return true;
        }

        readonly List<Vector3Int> railScratch = new List<Vector3Int>(4);
        readonly List<Vector3Int> railChain = new List<Vector3Int>(256);
        readonly List<Vector3> railPath = new List<Vector3>(512);

        /// <summary>레일을 놓는다. 인벤에서 한 개를 뺀다. 못 놓으면 false.</summary>
        public bool PlaceRail(Vector3Int cell, RailKind kind, Facing facing, int fromSlot = -1)
        {
            if (!CanPlaceRail(cell, kind, facing, out _)) return false;
            var item = Items.ItemDatabase.ItemOf(kind);
            if (!Consume(item, fromSlot)) return false;
            if (!Rails.Place(cell, kind, facing))
            {
                PlayerInventory?.Add(item, 1);
                return false;
            }
            return true;
        }

        /// <summary>철거할 수 있는가 — 수레가 그 위에 서 있거나 달리는 중이면 안 된다.</summary>
        public bool CanRemoveRail(Vector3Int cell, out string reason)
        {
            reason = null;
            if (Rails == null || !Rails.Has(cell)) return false;
            if (Cart != null && Cart.IsTraveling) { reason = CartTravelingReason; return false; }
            if (Cart != null && CartRailCell(out var under) && under == cell) { reason = CartOnRailReason; return false; }
            return true;
        }

        /// <summary>철거. 레일 한 개가 인벤으로 돌아온다(표면 추종도 평 레일로). 자리가 없으면 거부.</summary>
        public bool RemoveRail(Vector3Int cell, out bool refused)
        {
            refused = false;
            if (!CanRemoveRail(cell, out _)) return false;
            if (!Rails.TryGet(cell, out var piece)) return false;
            var item = Items.ItemDatabase.ItemOf(piece.Kind == RailKind.Ramp ? RailKind.Ramp : RailKind.Flat);
            if (!CanTakeBack(item)) { refused = true; return false; }
            Rails.Remove(cell);
            PlayerInventory?.Add(item, 1);
            return true;
        }

        /// <summary>지지를 잃은 레일을 걷어낸다(컨베이어와 같은 규칙: 인벤에 실제로 들어간 것만). 달리는 중엔 건드리지 않는다.</summary>
        public int SweepRailSupports()
        {
            if (Rails == null || Rails.Count == 0) return 0;
            if (Cart != null && Cart.IsTraveling) return 0;
            // 수레가 선 칸의 레일은 걷어내지 않는다 (X 철거도 거부하는 칸) — 지지 없이 떠 있어도 수레는 그 위에 남는다.
            Vector3Int? keep = CartRailCell(out var underCart) ? underCart : (Vector3Int?)null;
            int n = Rails.SweepUnsupported(kind =>
            {
                if (PlayerInventory == null) return true;
                return PlayerInventory.Add(Items.ItemDatabase.ItemOf(kind == RailKind.Ramp ? RailKind.Ramp : RailKind.Flat), 1) == 1;
            }, keep);
            if (n > 0) Debug.Log($"[레일] 지지 블록이 사라져 {n}개를 회수했다. {Rails}");
            return n;
        }

        /// <summary>이 레일 칸에 붙은 하역장·적재장이 있는가. 끝 하나에 하나만 — 수레가 서는 자리를 둘이 나눠 쓰지 않는다.</summary>
        bool HasDockAt(Vector3Int railCell)
        {
            for (int d = 0; d < 4; d++)
            {
                var n = railCell + ((Facing)d).Delta();
                if (dockAt.TryGetValue(n, out var k) && k.IsWired && k.RailCell == railCell) return true;
            }
            return false;
        }

        // ── 수레 위치 ──

        /// <summary>
        /// 수레 발 위치가 속한 레일 칸. 입구 경사로 컬럼은 (x, z) 만으로 찾는다 — 표면 셀 키의 y 는 칸 중심 기준이라
        /// 수레가 칸 가장자리에 서 있으면 발 높이의 floor 와 어긋나기 때문이다. 없으면 false.
        /// </summary>
        public bool CartRailCell(out Vector3Int cell)
        {
            cell = default;
            if (Cart == null || Rails == null || !Cart.gameObject.activeSelf) return false;
            Vector3 foot = Cart.transform.position;
            int x = Mathf.FloorToInt(foot.x), z = Mathf.FloorToInt(foot.z);
            if (RailNetwork.IsSurfaceRampZone(new Vector3Int(x, Mathf.FloorToInt(foot.y + 0.3f), z)))
            {
                cell = RailNetwork.SurfaceRampCell(x, z);
                return Rails.Has(cell);
            }
            // 발은 바닥 위 0~0.3 (덱 0.08, 45° 경사 중간은 최대 +1) — 아래로 두 칸까지 훑는다.
            int y0 = Mathf.FloorToInt(foot.y + 0.3f);
            for (int dy = 0; dy >= -1; dy--)
            {
                var c = new Vector3Int(x, y0 + dy, z);
                if (Rails.Has(c)) { cell = c; return true; }
            }
            return false;
        }

        /// <summary>수레가 레일 위에 서 있는가(달리는 중 아님).</summary>
        public bool CartOnRail => Cart != null && !Cart.IsTraveling && CartRailCell(out _);

        bool CartIsAt(Dock d) =>
            d.IsWired && Cart != null && !Cart.IsTraveling && CartRailCell(out var c) && c == d.RailCell;

        // ── 레버 / 하역장 설치 ──

        /// <summary>
        /// 레버·하역장 공통 자리 판정: 빈 칸, 지지, 점유 없음, 그리고 **바로 옆(4방위)에 레일 칸**이 있어야 한다.
        /// 하역장·적재장(endOnly)은 그 레일 칸이 **사슬의 끝**이어야 하고 끝 하나에 하나만 — 수레는 끝에만 서기 때문이다.
        /// 레버는 어느 레일 칸 옆이든 된다 — 적재장·하역장이 양 끝을 차지한 사슬에도 레버가 붙어야 한다.
        /// 어느 방향의 레일에 붙을지는 시선(facing)이 가리키는 쪽을 먼저 보고, 없으면 처음 찾은 쪽.
        /// </summary>
        bool CanInstallStation(Vector3Int cell, Facing facing, bool endOnly, out Vector3Int railCell, out Facing toRail, out string reason)
        {
            railCell = default; toRail = facing;
            string notFound = endOnly ? RailEndOnlyReason : RailSideOnlyReason;
            // 입구 경사로 위(박스 위 공기 칸)에는 못 놓는다 — 공통 사슬이 한다(ConveyorNetwork.CheckSupport 의 EntranceRampReason): 점유 검사 뒤, 지형 지지 질의 앞.
            // 경사로 가장자리 지상(x=1)·착지(x≥11)는 보통 칸이라 레일 옆에 놓인다 — 레일 이웃 찾기가 경사로 컬럼을 표면 칸 키로 바꿔 읽는다(아래).
            if (!CheckFloorChain(cell, out reason)) return false;   // 리그(Conveyors == null)면 지형 두 줄(막힘·지지)만 건너뛴다
            if (Rails == null) { reason = notFound; return false; }

            bool found = false;
            for (int k = 0; k < 4 && !found; k++)
            {
                var d = (Facing)(((int)facing + k) & 3);
                var n = cell + d.Delta();
                // 같은 높이 이웃, 또는 입구 경사로 컬럼의 표면 셀
                Vector3Int candidate = RailNetwork.IsSurfaceRampZone(n) ? RailNetwork.SurfaceRampCell(n.x, n.z) : n;
                if (!Rails.Has(candidate)) continue;
                if (endOnly)
                {
                    if (Rails.Degree(candidate) > 1) continue;
                    if (HasDockAt(candidate)) continue;   // 끝 하나에 하나만
                }
                railCell = candidate; toRail = d; found = true;
            }
            if (!found) { reason = notFound; return false; }
            reason = null;
            return true;
        }

        public bool CanInstallLever(Vector3Int cell, Facing facing, out string reason) =>
            CanInstallStation(cell, facing, false, out _, out _, out reason);

        public bool CanInstallDock(Vector3Int cell, Facing facing, out string reason) =>
            CanInstallStation(cell, facing, true, out _, out _, out reason);

        public Lever InstallLever(Vector3Int cell, Facing facing, int fromSlot = -1)
        {
            if (!CanInstallStation(cell, facing, false, out var railCell, out var toRail, out _)) return null;
            if (!Consume(Items.ItemType.Lever, fromSlot)) return null;
            var lever = SpawnLever(cell, toRail);
            lever.Wire(railCell, true);
            Debug.Log($"[레버] 설치 @ {cell} → 레일 {railCell}");
            return lever;
        }

        public Dock InstallDock(Vector3Int cell, Facing facing, DockMode mode, int fromSlot = -1)
        {
            if (!CanInstallStation(cell, facing, true, out var railCell, out var toRail, out _)) return null;
            if (!Consume(Items.ItemDatabase.ItemOf(mode), fromSlot)) return null;   // 하역장/적재장은 다른 아이템이다
            var dock = SpawnDock(cell, toRail, mode);
            dock.Wire(railCell, true);
            dock.BuildArm(dockMaterial, toRail);
            Debug.Log($"[하역장] 설치 @ {cell} [{dock.ModeName}] → 레일 끝 {railCell}");
            return dock;
        }

        Lever SpawnLever(Vector3Int cell, Facing facing)
        {
            var go = new GameObject($"Lever_{cell.x}_{cell.y}_{cell.z}");
            go.transform.SetParent(transform, false);
            go.transform.position = ConveyorShape.FloorCenter(cell);
            var d = facing.Delta();
            go.transform.rotation = Quaternion.LookRotation(new Vector3(d.x, 0f, d.z), Vector3.up);
            var lever = go.AddComponent<Lever>();
            lever.Bind(cell, facing);
            lever.BuildBody(leverMaterial != null ? leverMaterial : boxMaterial);
            levers.Add(lever);
            leverAt[cell] = lever;
            return lever;
        }

        Dock SpawnDock(Vector3Int cell, Facing facing, DockMode mode)
        {
            var go = new GameObject($"Dock_{cell.x}_{cell.y}_{cell.z}");
            go.transform.SetParent(transform, false);
            go.transform.position = ConveyorShape.FloorCenter(cell);
            var dock = go.AddComponent<Dock>();
            dock.Bind(cell, facing);
            dock.Mode = mode;
            dock.BuildBody(dockMaterial != null ? dockMaterial : boxMaterial);
            docks.Add(dock);
            dockAt[cell] = dock;
            return dock;
        }

        public bool RemoveLever(Lever lever)
        {
            if (lever == null || !levers.Contains(lever)) return false;
            if (!CanTakeBack(Items.ItemType.Lever)) return false;
            levers.Remove(lever);
            leverAt.Remove(lever.Cell);
            PlayerInventory?.Add(Items.ItemType.Lever, 1);
            Destroy(lever.gameObject);
            return true;
        }

        public bool RemoveDock(Dock dock)
        {
            if (dock == null || !docks.Contains(dock)) return false;
            if (!CanTakeBack(Items.ItemDatabase.ItemOf(dock.Mode))) return false;
            docks.Remove(dock);
            dockAt.Remove(dock.Cell);
            PlayerInventory?.Add(Items.ItemDatabase.ItemOf(dock.Mode), 1);
            Destroy(dock.gameObject);
            return true;
        }

        /// <summary>레버가 붙은 레일 칸이 아직 있는가 — 레일이 철거·회수되면 풀린다(레버는 남는다, 붙은 레일 없음).</summary>
        void RefreshLeverWiring(Lever l)
        {
            if (l.IsWired && Rails.Has(l.RailCell)) return;
            // 붙었던 레일이 사라졌으면 설치 때와 같은 규칙으로 4방위를 다시 본다 (바라본 쪽 먼저) — 옆에 새 레일을 깔면 다시 붙는다.
            if (FindAdjacentRail(l.Cell, l.Facing, false, out var railCell, out var toRail))
            {
                l.Facing = toRail;
                l.Wire(railCell, true);
            }
            else l.Wire(l.RailCell, false);
        }

        void RefreshDockWiring(Dock d)
        {
            if (d.IsWired && Rails.Has(d.RailCell)) return;
            if (FindAdjacentRail(d.Cell, d.Facing, true, out var railCell, out var toRail))
            {
                if (toRail != d.Facing) { d.Facing = toRail; d.BuildArm(dockMaterial, toRail); }
                d.Wire(railCell, true);
            }
            else d.Wire(d.RailCell, false);
        }

        /// <summary>cell 의 4방위 이웃 중 붙을 레일 칸. facing 쪽 먼저. endOnly 면 사슬 끝(이웃 ≤ 1)이고 하역장이 없는 칸만.</summary>
        bool FindAdjacentRail(Vector3Int cell, Facing facing, bool endOnly, out Vector3Int railCell, out Facing toRail)
        {
            railCell = default; toRail = facing;
            if (Rails == null) return false;
            for (int k = 0; k < 4; k++)
            {
                var d = (Facing)(((int)facing + k) & 3);
                var n = cell + d.Delta();
                Vector3Int candidate = RailNetwork.IsSurfaceRampZone(n) ? RailNetwork.SurfaceRampCell(n.x, n.z) : n;
                if (!Rails.Has(candidate)) continue;
                if (endOnly && (Rails.Degree(candidate) > 1 || HasDockAt(candidate))) continue;
                railCell = candidate; toRail = d;
                return true;
            }
            return false;
        }

        // ── 레버: 출발 ──

        public const string CartNotOnRailReason = "수레가 이 레일 위에 없다";
        public const string LeverNotWiredReason = "레버 옆에 레일이 없다";
        public const string RailLoopReason = "레일이 고리라 끝이 없다";

        /// <summary>
        /// 레버를 당긴다. 붙은 레일의 사슬 위에 수레가 있어야 한다. 목적지는 **레버 반대편 끝** — 수레가 이미 거기
        /// 있으면 레버 쪽 끝으로 온다(호출). "레버 쪽 끝" 은 레버가 붙은 칸에서 사슬을 따라 가까운 끝이다 (레버가 사슬
        /// 중간에 붙어 있어도 규칙은 같다). 달리는 중이면 거부. 성공하면 true, 아니면 reason.
        /// </summary>
        public bool PullLever(Lever lever, IRailRider rider, out string reason)
        {
            reason = null;
            if (lever == null || Rails == null) { reason = LeverNotWiredReason; return false; }
            RefreshLeverWiring(lever);
            if (!lever.IsWired) { reason = LeverNotWiredReason; return false; }
            if (Cart == null || !Cart.gameObject.activeSelf) { reason = CartNotOnRailReason; return false; }
            if (Cart.IsTraveling) { reason = CartTravelingReason; return false; }
            if (!CartRailCell(out var cartCell)) { reason = CartNotOnRailReason; return false; }
            if (!Rails.TryGetChain(lever.RailCell, railChain)) { reason = RailLoopReason; return false; }
            int cartIndex = railChain.IndexOf(cartCell);
            if (cartIndex < 0) { reason = CartNotOnRailReason; return false; }

            // 레버 쪽 끝이 사슬의 어느 끝인가 — 레버 칸에서 가까운 쪽 (같으면 앞쪽)
            int leverEnd = LeverEndIndex(lever);
            int farEnd = leverEnd == 0 ? railChain.Count - 1 : 0;
            int target = cartIndex == farEnd ? leverEnd : farEnd;
            if (target == cartIndex) { reason = "수레가 이미 거기 있다"; return false; }

            // 수레 칸 → 목적지 방향으로 사슬 조각
            var segment = new List<Vector3Int>(Mathf.Abs(target - cartIndex) + 1);
            int step = target > cartIndex ? 1 : -1;
            for (int i = cartIndex; i != target + step; i += step) segment.Add(railChain[i]);
            Rails.BuildPolyline(segment, railPath);
            if (!Cart.BeginTravel(railPath, rider)) { reason = "레일이 너무 짧다"; return false; }
            lever.Pulls++;
            Debug.Log($"[레버] 출발: {segment.Count}칸, {Cart.LastTravelLength:0.0}m, 탑승={(rider != null)}");
            return true;
        }

        // ── F 로 직접 탑승 ──

        /// <summary>
        /// F — 레버 없이 바로 탄다. 지금 서 있는 레일 사슬 **전체**(양 끝)를 경로로 잡는다 — 레버처럼 한쪽
        /// 끝만 목적지로 정하지 않는다. 자동으로 출발하지 않는다(<see cref="Minecart.BeginManualRide"/>) —
        /// 손닿는 거리(3m)·달리는 중인지는 호출자(SurfaceInteractor.RideBlockedReason)가 먼저 본다.
        /// </summary>
        public bool BeginManualRide(IRailRider rider, out string reason)
        {
            reason = null;
            if (Cart == null || !Cart.gameObject.activeSelf) { reason = CartNotOnRailReason; return false; }
            if (Cart.IsTraveling) { reason = CartTravelingReason; return false; }
            if (Rails == null || !CartRailCell(out var cartCell)) { reason = CartNotOnRailReason; return false; }
            if (!Rails.TryGetChain(cartCell, railChain)) { reason = RailLoopReason; return false; }
            Rails.BuildPolyline(railChain, railPath);
            if (!Cart.BeginManualRide(railPath, rider)) { reason = "레일이 너무 짧다"; return false; }
            return true;
        }

        /// <summary>
        /// F 로 내릴 때 설 자리 — 지금 있는 레일 칸의 이웃 칸(사슬을 따라 앞이나 뒤) 중심. 좁은 갱도(폭 1칸)에서는
        /// "옆" 이 아니라 "앞뒤" 만 비어 있으므로 사슬 이웃을 쓴다 — 수레 자신의 칸에 내리면 몸통과 겹친다.
        /// 이웃이 없으면(외톨이 레일 끝) 지금 칸 그대로 — 수레와 겹치더라도 갈 곳이 없다.
        /// </summary>
        public bool TryFindDismountSpot(out Vector3 foot)
        {
            foot = default;
            if (Rails == null || !CartRailCell(out var cartCell) || !Rails.TryGet(cartCell, out var here)) return false;
            if (Rails.Neighbors(cartCell, railScratch) > 0 && Rails.TryGet(railScratch[0], out var neighbor))
                foot = RailNetwork.CenterPoint(neighbor);
            else
                foot = RailNetwork.CenterPoint(here);
            return true;
        }

        /// <summary>railChain(레버 사슬) 안에서 레버 쪽 끝의 인덱스 — 레버가 붙은 칸에서 가까운 끝. 같으면 0.</summary>
        int LeverEndIndex(Lever lever)
        {
            int idx = railChain.IndexOf(lever.RailCell);
            if (idx < 0) return 0;
            int last = railChain.Count - 1;
            return idx <= last - idx ? 0 : last;
        }

        /// <summary>레버 UI 용 상태 한 줄.</summary>
        public string LeverStatus(Lever lever)
        {
            if (lever == null || Rails == null) return "";
            RefreshLeverWiring(lever);
            if (!lever.IsWired) return "옆에 레일이 없다";
            if (!Rails.TryGetChain(lever.RailCell, railChain)) return "레일이 고리라 끝이 없다";
            string cart;
            if (Cart == null || !Cart.gameObject.activeSelf) cart = "수레 없음";
            else if (Cart.IsTraveling) cart = "달리는 중";
            else if (CartRailCell(out var c) && railChain.Contains(c))
            {
                int idx = railChain.IndexOf(c), leverEnd = LeverEndIndex(lever), farEnd = leverEnd == 0 ? railChain.Count - 1 : 0;
                cart = idx == leverEnd ? "이 끝에 있음" : idx == farEnd ? "반대편 끝에 있음" : "중간에 있음";
            }
            else cart = "이 레일 위에 없음";
            return $"레일 {railChain.Count}칸 · 수레: {cart}";
        }

        // ── 하역장 처리 ──

        /// <summary>
        /// 하역장·적재장이 옮기는 것 = 광석 전부(ItemDatabase.Ores — 구리·철·금·사금·다이아몬드·에메랄드).
        /// 예전엔 네 종류를 손으로 적어 둬서 2e-1 이 다이아몬드·에메랄드를 늘렸을 때 하역장이 그것만 못 옮겼다 —
        /// 수레 안의 다이아몬드가 영원히 안 내려갔다(2e-2 에서 발견). 광석 목록을 한 곳에서 따라가게 고쳤다.
        /// </summary>
        static readonly Items.ItemType[] DockItems = Items.ItemDatabase.Ores;

        /// <summary>
        /// 초당 Dock.ItemsPerSecond 개씩. 내리기: 수레 → 인접 벨트(추출기와 같은 GetOutlets 라운드로빈) → 인접 상자.
        /// 싣기: 인접 상자 → 수레 (벨트 → 수레는 벨트 쪽 Deliver 가 SinkAt 로 넣는다). 받을 곳이 없으면 크레딧을 1 에서 멈춘다.
        /// </summary>
        void StepDock(Dock d, float dt)
        {
            if (!CartIsAt(d)) { d.Credit = 0f; return; }
            d.Credit = Mathf.Min(d.Credit + Dock.ItemsPerSecond * dt, Dock.ItemsPerSecond);   // 한 프레임에 몰아 처리하지 않는다
            var cart = Cart.Inventory;

            while (d.Credit >= 1f)
            {
                bool moved = d.Mode == DockMode.Unload ? UnloadOne(d, cart) : LoadOne(d, cart);
                if (!moved) break;
                d.Credit -= 1f;
                d.Transferred++;
            }
            if (d.Credit > 1f) d.Credit = 1f;   // 막혀 있으면 1 만 들고 기다린다
        }

        bool UnloadOne(Dock d, Items.Inventory cart)
        {
            foreach (var item in DockItems)
            {
                if (cart.TotalCount(item) <= 0) continue;
                // 1) 하역장을 입력으로 받아 주는 벨트
                if (Conveyors != null && Conveyors.Count > 0)
                {
                    int n = Conveyors.GetOutlets(d.Cell, outletBuffer);
                    for (int k = 0; k < n; k++)
                    {
                        int b = (d.OutletCursor + k) % n;
                        if (!Conveyors.TryInjectInto(d.Cell + outletBuffer[b], d.Cell, item)) continue;
                        cart.Remove(item, 1);
                        d.OutletCursor = (b + 1) % n;
                        return true;
                    }
                }
                // 2) 인접 상자
                for (int k = 0; k < 4; k++)
                {
                    if (!boxAt.TryGetValue(d.Cell + ((Facing)k).Delta(), out var box)) continue;
                    if (box.Inventory.Add(item, 1) != 1) continue;
                    cart.Remove(item, 1);
                    return true;
                }
                // 3) 인접 판매기 (2d-1) — 벨트를 거치지 않고 바로 옆이어도 팔린다
                for (int k = 0; k < 4; k++)
                {
                    if (!TrySell(d.Cell + ((Facing)k).Delta(), item)) continue;
                    cart.Remove(item, 1);
                    return true;
                }
            }
            return false;
        }

        bool LoadOne(Dock d, Items.Inventory cart)
        {
            for (int k = 0; k < 4; k++)
            {
                if (!boxAt.TryGetValue(d.Cell + ((Facing)k).Delta(), out var box)) continue;
                foreach (var item in DockItems)
                {
                    if (box.Inventory.TotalCount(item) <= 0) continue;
                    if (cart.RoomFor(item) <= 0) continue;   // 이 광종은 수레에 자리가 없다 — 다른 광종·다른 상자는 실린다
                    box.Inventory.Remove(item, 1);
                    cart.Add(item, 1);
                    return true;
                }
            }
            return false;
        }

        /// <summary>판매기 UI 용 상태 한 줄. 꾸미지 않는다 — 누적 판매 개수와 매출뿐(SPEC 15장).</summary>
        public string VendorStatus(Vendor v) => v == null ? "" : $"누적 판매 {v.SoldCount}개 · 매출 {v.Revenue:N0}원";

        /// <summary>용광로 UI 용 상태. 꾸미지 않는다 — 녹이는 금속·저장량·진행률뿐(SPEC 16장).</summary>
        public string FurnaceStatus(Furnace f)
        {
            if (f == null) return "";
            string metal = f.LockedMetal.HasValue ? FurnaceSpec.DisplayName(f.LockedMetal.Value) : "비어 있음";
            return $"녹이는 금속: {metal}\n" +
                   $"광석 버퍼: {f.OreBuffer.TotalCount()}/{FurnaceSpec.OreCapacity}\n" +
                   $"녹은 금속: {f.MoltenAmount}/{FurnaceSpec.MoltenCapacity} (진행 {f.Progress01 * 100f:F0}%)";
        }

        /// <summary>주조기 UI 용 상태. 만드는 금속·주괴 버퍼·연결 상태(SPEC 16장).</summary>
        public string CasterStatus(Caster c)
        {
            if (c == null) return "";
            string metal = c.TargetMetal.HasValue ? FurnaceSpec.DisplayName(c.TargetMetal.Value) : "미정";
            string link = c.LinkedCount > 0 ? $"용광로 {c.LinkedCount}대와 연결됨" : "연결 안 됨 — 용광로가 옆에 없다";
            return $"만드는 금속: {metal}\n" +
                   $"주괴 버퍼: {c.OutputBuffer.TotalCount()}/{FurnaceSpec.OutputCapacity}\n" +
                   link;
        }

        /// <summary>조합기 UI 용 상태. 합금 버퍼·연결 상태(SPEC 16장) — 조합기는 항상 정확히 두 금속이 있어야 돈다.</summary>
        public string CombinerStatus(Combiner c)
        {
            if (c == null) return "";
            string link;
            if (c.TryGetActiveMetals(out var a, out var b))
                link = $"연결됨 — {FurnaceSpec.DisplayName(a)} + {FurnaceSpec.DisplayName(b)}";
            else if (c.LinkedCount <= 0)
                link = "연결 안 됨 — 용광로가 옆에 없다";
            else
                link = "연결 안 됨 — 서로 다른 금속 두 종류가 필요하다";
            return $"합금 버퍼: {c.OutputBuffer.TotalCount()}/{FurnaceSpec.OutputCapacity}\n" + link;
        }

        /// <summary>하역장 UI 용 상태 한 줄.</summary>
        public string DockStatus(Dock d)
        {
            if (d == null) return "";
            RefreshDockWiring(d);
            int belts = 0, boxesNear = 0;
            for (int k = 0; k < 4; k++)
            {
                var n = d.Cell + ((Facing)k).Delta();
                if (Conveyors != null && Conveyors.Has(n)) belts++;
                if (boxAt.ContainsKey(n)) boxesNear++;
            }
            string cart = !d.IsWired ? "옆에 레일 끝이 없다" : CartIsAt(d) ? "수레 있음" : "수레 없음";
            return $"{d.ModeName} · {cart} · 초당 {Dock.ItemsPerSecond:0.#}개 · 벨트 {belts}개 상자 {boxesNear}개 · 옮김 {d.Transferred}개";
        }

        // ── 세이브 복원 ──

        public bool RestoreRail(Vector3Int cell, RailKind kind, Facing facing) => Rails != null && Rails.Restore(cell, kind, facing);

        public Lever RestoreLever(Vector3Int cell, Facing facing)
        {
            if (leverAt.ContainsKey(cell)) return null;
            var lever = SpawnLever(cell, facing);
            RefreshLeverWiring(lever);
            return lever;
        }

        public Dock RestoreDock(Vector3Int cell, Facing facing, DockMode mode)
        {
            if (dockAt.ContainsKey(cell)) return null;
            var dock = SpawnDock(cell, facing, mode);
            RefreshDockWiring(dock);
            dock.BuildArm(dockMaterial, facing);
            return dock;
        }

        public override string ToString() =>
            $"추출기 {byVein.Count}대 / 상자 {boxes.Count}개 / 컨베이어 {(Conveyors != null ? Conveyors.Count : 0)}개" +
            $" / 레일 {(Rails != null ? Rails.Count : 0)}개 / 레버 {levers.Count} / 하역장 {docks.Count} / 판매기 {vendors.Count}" +
            $" / 언로더 {unloaders.Count} / 용광로 {furnaces.Count} / 주조기 {casters.Count} / 조합기 {combiners.Count}";
    }
}
