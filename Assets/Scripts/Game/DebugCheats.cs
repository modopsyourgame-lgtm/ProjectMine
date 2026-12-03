using System.Text;
using ProjectMine.Economy;
using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectMine.Game
{
    /// <summary>
    /// 개발용 치트. 테스트할 때마다 돈을 벌지 않아도 되게 하는 목적이다.
    ///
    ///   F5 → 소지금 +10,000
    ///   F6 → 인벤을 광석으로 가득 채우기
    ///   F7 → 곡괭이 3티어 + 드릴 전부 지급 + 광산 입구를 3단계(트럭 크기)까지 곧바로 확장 (돈·순서 무시, 설치물·광맥이 막으면 파지 않고 사유를 로그로)
    ///   F8 → 추출기 3티어·상자·금고·컨테이너·언로더(2e-2 후속) 각 5개 + 평탄화 도구(B-2) 1개 + 차량 세 대(ATV·소형 트럭·대형 트럭, 3~4단계) 각 1대 지급
    ///        (평탄화 도구·차량은 이미 있으면 — 땅에 설치된 차량 포함 — 안 준다. 종류마다 따로 센다)
    ///   F9 → 광산 입구 근처 지표면에 테스트용 광맥 6개 배치 (입구 문 자리는 피한다)
    ///   1/2/3/4 → 곡괭이 티어 전환(4 = 드릴, 2e-1)
    ///
    /// cheatsEnabled 하나로 전부 켜고 끈다. 출시 전에는 이 값만 끄면 된다.
    /// 쓸 때마다 콘솔에 로그를 남긴다. 나중에 "왜 돈이 이만큼이지" 하고 헷갈리지 않게.
    /// </summary>
    public class DebugCheats : MonoBehaviour
    {
        [Tooltip("개발용 치트 전체 스위치. 출시 전에 끈다.")]
        public bool cheatsEnabled = true;

        [Header("단축키")]
        public Key addMoneyKey = Key.F5;
        public Key fillInventoryKey = Key.F6;
        public Key grantPickaxesKey = Key.F7;
        public Key grantMachinesKey = Key.F8;
        public Key placeVeinsKey = Key.F9;

        [Header("값")]
        public int moneyPerPress = 10000;

        [Tooltip("F8 한 번에 지급할 설치물 개수 (티어마다, 상자도 같은 수).")]
        public int machinesPerPress = 5;

        public Finances Finances { get; set; }
        public Inventory Inventory { get; set; }
        public PickaxeRack Pickaxes { get; set; }

        /// <summary>2a 설치물 재고. GameBootstrap 이 넣어준다.</summary>

        /// <summary>F9 테스트 광맥을 놓을 월드. GameBootstrap 이 넣어준다.</summary>
        public VoxelWorld World { get; set; }

        /// <summary>F7 입구 확장이 설치물을 묻는 야드 (보호 칸 + 이름). GameBootstrap 이 넣어준다. null 이면 설치물 검사를 안 한다.</summary>
        public MachineYard Yard { get; set; }

        /// <summary>F7 입구 확장이 광석을 정산하는 회계 — 굴착·평탄화와 같은 인스턴스(<c>PlayerMiner.Ore</c>). null 이면 광석을 회계하지 않는다.</summary>
        public OreCollector Ore { get; set; }

        /// <summary>
        /// 월드 좌표 상자와 겹치는 설치된 차량의 이름 (없으면 null) — F7 입구 확장(<c>EntranceContext.VehicleAt</c>)과 F9 테스트 광맥이 차 위에 안 생기게 한다
        /// (<c>VehicleYard.OverlapsBounds</c>). GameBootstrap 이 넣는다. null 이면 차량 검사를 안 한다.
        /// </summary>
        public System.Func<Bounds, string> VehicleAt { get; set; }

        /// <summary>
        /// 이 종류의 차량이 땅에 설치돼 있는가 (<c>VehicleYard.IsPlaced</c>) — F8 차량 지급이 "이미 있으면 안 준다" 를 인벤뿐 아니라 설치된 것까지 센다 (상점의 "보유 중" 과 같은 규칙).
        /// GameBootstrap 이 넣는다. null 이면 인벤만 센다.
        /// </summary>
        public System.Func<VehicleKind, bool> VehiclePlaced { get; set; }

        /// <summary>F7 이 입구를 실제로 판 뒤에 부른다 (열려 있는 상점 UI 를 새로 그리게 하려는 것). 없으면 안 부른다.</summary>
        public System.Action EntranceForced { get; set; }

        void Update()
        {
            if (!cheatsEnabled) return;

            var keyboard = Keyboard.current;
            if (keyboard == null) return;

            if (Pressed(keyboard, addMoneyKey)) HandleKey(addMoneyKey);
            else if (Pressed(keyboard, fillInventoryKey)) HandleKey(fillInventoryKey);
            else if (Pressed(keyboard, grantPickaxesKey)) HandleKey(grantPickaxesKey);
            else if (Pressed(keyboard, grantMachinesKey)) HandleKey(grantMachinesKey);
            else if (Pressed(keyboard, placeVeinsKey)) HandleKey(placeVeinsKey);

            // 숫자키 1/2/3 은 더 이상 여기서 안 듣는다 — 핫바가 1~9 를 쓴다.
            // HandleKey(Key.Digit1~3) 경로는 남겨 둔다. 테스트가 그걸로 티어를 바꾼다.
        }

        /// <summary>
        /// Keyboard 인덱서는 index = (int)key - 1 로 배열을 쳐서 Key.None(0) 에 예외를 던진다.
        /// 단축키가 인스펙터에 노출된 public 필드라 "F6 은 안 쓴다" 며 None 으로 비워 둘 수 있고,
        /// 그러면 매 프레임 ArgumentOutOfRangeException 이 쏟아진다. 여기서 걸러낸다.
        /// </summary>
        static bool Pressed(Keyboard keyboard, Key key) =>
            key != Key.None && keyboard[key].wasPressedThisFrame;

        /// <summary>
        /// 키 하나를 처리한다. 입력에서 분리해 뒀기 때문에 테스트에서 키보드 없이 부를 수 있다.
        /// 처리했으면 true. cheatsEnabled 가 꺼져 있으면 아무것도 하지 않고 false.
        /// </summary>
        public bool HandleKey(Key key)
        {
            if (!cheatsEnabled) return false;

            if (key == addMoneyKey) { AddMoney(); return true; }
            if (key == fillInventoryKey) { FillInventory(); return true; }
            if (key == grantPickaxesKey) { GrantAllPickaxes(); GrantEntranceStage(); return true; }
            if (key == grantMachinesKey) { GrantMachines(); return true; }
            if (key == placeVeinsKey) { PlaceTestVeins(); return true; }
            if (key == Key.Digit1) { EquipTier(PickaxeTier.Wood); return true; }
            if (key == Key.Digit2) { EquipTier(PickaxeTier.Iron); return true; }
            if (key == Key.Digit3) { EquipTier(PickaxeTier.Steel); return true; }
            if (key == Key.Digit4) { EquipTier(PickaxeTier.Drill); return true; }   // 2e-1
            return false;
        }

        // --- 치트 ---

        public void AddMoney()
        {
            if (!cheatsEnabled || Finances == null) return;

            int before = Finances.Money;
            Finances.Earn(moneyPerPress);
            Debug.Log($"[치트] 소지금 +{moneyPerPress:N0}  ({before:N0} → {Finances.Money:N0})");
        }

        /// <summary>
        /// 인벤의 빈 자리를 광석으로 꽉 채운다. 구리 / 철 / 금을 빈 칸 수에 맞춰 나누고 나머지는 구리에 준다.
        /// (빈 18칸이면 구리 6 + 철 6 + 금 6 스택 = 1,800개)
        /// **비우지 않는다** — 곡괭이·설치물이 같은 인벤에 있어서 Clear 를 하면 맨손이 된다.
        /// </summary>
        public void FillInventory()
        {
            if (!cheatsEnabled || Inventory == null) return;

            const int stack = ProjectMine.Items.Inventory.StackSize;
            int free = 0;
            for (int i = 0; i < Inventory.SlotCount; i++)
                if (Inventory.GetSlot(i).IsEmpty) free++;
            int each = free / 3;
            int copper = Inventory.Add(ItemType.CopperOre, stack * (free - each * 2));
            int iron = Inventory.Add(ItemType.IronOre, stack * each);
            int gold = Inventory.Add(ItemType.GoldOre, stack * each);

            Debug.Log($"[치트] 인벤 채우기 — 구리 {copper} / 철 {iron} / 금 {gold} " +
                      $"= {Inventory.TotalCount()}개, {Inventory.UsedSlots()}칸 사용\n" +
                      $"        {Inventory}");
        }

        public void GrantAllPickaxes()
        {
            if (!cheatsEnabled || Pickaxes == null) return;

            var sb = new StringBuilder("[치트] 곡괭이 전 티어 지급 —");
            foreach (var tier in new[] { PickaxeTier.Wood, PickaxeTier.Iron, PickaxeTier.Steel, PickaxeTier.Drill })
            {
                if (!Pickaxes.Owns(tier)) Pickaxes.Add(tier);
                sb.Append($" {PriceTable.DisplayName(tier)}");
            }
            sb.Append($" (장착: {Pickaxes})");
            Debug.Log(sb.ToString());
        }

        /// <summary>
        /// 광산 입구를 마지막 단계(3, 트럭 크기)까지 곧바로 판다 — **돈·순서를 무시**한다 (2단계를 건너뛴 직행도 된다. 3단계 상자가 2단계를 포함한다).
        /// 설치물·광맥·차량이 그 자리에 있으면 거부 규칙은 지킨다: 파지 않고 사유를 로그로 남긴다. 이미 3단계면 아무것도 안 한다 (몇 번 눌러도 안전).
        /// 인벤이 가득 차도 거부하지 않는다 — 광석은 들어가는 만큼만 받고 못 받은 몫은 회계에 남는다 (<see cref="EntranceExpander.ForceApply"/>).
        /// </summary>
        public void GrantEntranceStage()
        {
            if (!cheatsEnabled || World == null) return;

            int target = EntranceStages.Last;
            if (World.EntranceStage >= target)
            {
                Debug.Log($"[치트] 광산 입구는 이미 {World.EntranceStage}단계({EntranceStages.Name(World.EntranceStage)})다. 더 넓히지 않는다.");
                return;
            }

            int before = World.EntranceStage;
            var ctx = new EntranceContext
            {
                Inventory = Inventory,
                Ore = Ore,
                Protection = Yard,
                InstallNameAt = Yard != null ? (System.Func<Vector3Int, string>)Yard.BlockingInstallName : null,
                VehicleAt = VehicleAt,
            };
            string refusal = EntranceExpander.ForceApply(World, target, ctx);
            if (refusal != null)
            {
                Debug.Log($"[치트] 광산 입구를 {target}단계로 넓히지 못했다 — {refusal} (지형은 그대로다)");
                return;
            }

            Debug.Log($"[치트] 광산 입구 {before}단계 → {target}단계({EntranceStages.Name(target)}) — 돈·순서 무시하고 곧바로 팠다. " +
                      $"문 폭 {EntranceStages.DoorWidth(target):0.#}m x 높이 {EntranceStages.DoorHeight(target):0.#}m");
            EntranceForced?.Invoke();
        }

        /// <summary>
        /// 2a 설치물 지급. 추출기 3티어 + 상자·금고·컨테이너(2e-2) 각 5개와 평탄화 도구(B-2)·차량 세 대(ATV·소형 트럭·대형 트럭, 3~4단계) 1개씩을 인벤에 넣는다.
        /// 상점을 다녀오지 않고 광맥 앞에서 바로 시험할 수 있어야 한다. 인벤이 차면 들어간 만큼만.
        /// </summary>
        public void GrantMachines()
        {
            if (!cheatsEnabled || Inventory == null) return;

            int put = 0;
            foreach (var tier in new[] { ExtractorTier.Portable, ExtractorTier.Fixed, ExtractorTier.Large })
                put += Inventory.Add(ItemDatabase.ItemOf(tier), machinesPerPress);
            put += Inventory.Add(ItemType.StorageBox, machinesPerPress);
            put += Inventory.Add(ItemType.Vault, machinesPerPress);       // 2e-2
            put += Inventory.Add(ItemType.Container, machinesPerPress);   // 2e-2
            put += Inventory.Add(ItemType.Unloader, machinesPerPress);    // 2e-2 후속

            // 평탄화 도구(B-2)는 소모하지 않는 단품이다 — 이미 갖고 있으면 더 주지 않는다 (상점도 "보유 중" 이면 못 산다).
            bool flattenerGiven = false;
            if (Inventory.TotalCount(ItemType.Flattener) == 0)
            {
                int gave = Inventory.Add(ItemType.Flattener, 1);
                put += gave;
                flattenerGiven = gave > 0;
            }

            // 차량 세 대(ATV·소형 트럭·대형 트럭, 3~4단계)도 종류당 한 대뿐이다 — 인벤에 있거나 땅에 설치돼 있으면 더 주지 않는다 (상점 "보유 중" 과 같은 규칙).
            // 이미 가진 종류만 건너뛰므로 일부만 가진 상태에서 눌러도 나머지만 채워진다.
            var vehiclesGiven = new StringBuilder();
            for (int i = 0; i < VehicleSpec.KindCount; i++)
            {
                var kind = (VehicleKind)i;
                var item = ItemDatabase.ItemOf(kind);
                if (item == ItemType.None || Inventory.TotalCount(item) > 0) continue;
                if (VehiclePlaced != null && VehiclePlaced(kind)) continue;

                int gave = Inventory.Add(item, 1);
                put += gave;
                if (gave > 0) vehiclesGiven.Append($" + {VehicleSpec.DisplayName(kind)} 1대");
            }

            Debug.Log($"[치트] 설치물 지급 — 추출기 3티어·상자·금고·컨테이너·언로더 각 {machinesPerPress}개" +
                      $"{(flattenerGiven ? " + 평탄화 도구 1개" : "")}{vehiclesGiven} (인벤에 {put}개 들어감)\n" +
                      $"        {Inventory}");
        }

        /// <summary>
        /// 테스트용 광맥 배치 좌표. (x, z) 와 광종.
        ///
        /// 깊이 0(블록 y = -1)에 놓는다. 지상 프리미티브 지면은 x -90~0 만 덮고
        /// 광산 발자국(x 0~64) 위는 복셀 상단면이 곧 지면이라(SurfaceWorld.BuildGround),
        /// 여기 놓으면 지표면에 그대로 드러난다. 파묻히지 않는다.
        ///
        /// 서로 14~16m 떨어뜨렸다. 회수 동선을 보는 게 목적이라 다닥다닥 붙으면 의미가 없다.
        /// 광산 입구 트렌치(x 2~11, z 30~32)는 파여 있으므로 x 16 부터 시작한다.
        /// </summary>
        // 간격 14~16m. 3x3x3 자연 광맥과 겹치면 3칸 비켜 놓는데, 그래도 11m 이상 떨어지는 간격이다.
        static readonly (int x, int z, BlockType vein)[] TestVeinSpots =
        {
            (16, 31, BlockType.CopperVein),
            (24, 45, BlockType.CopperVein),
            (30, 31, BlockType.IronVein),
            (38, 17, BlockType.IronVein),
            (44, 31, BlockType.GoldVein),
            (24, 17, BlockType.GoldVein),
        };

        /// <summary>
        /// F9 — 광산 입구 근처 지표면에 테스트용 광맥을 놓는다.
        /// 광맥을 찾아 파 내려가는 시간을 없애고 추출기 회수 동선만 보기 위한 것이다.
        /// 이미 놓여 있으면 아무것도 하지 않는다.
        /// </summary>
        public void PlaceTestVeins()
        {
            if (!cheatsEnabled || World == null) return;

            if (World.VeinOverrideCount > 0)
            {
                Debug.Log($"[치트] 테스트 광맥이 이미 {World.VeinOverrideCount}개 놓여 있다. 중복 생성하지 않는다.");
                return;
            }

            // 덩어리가 3x3x3 이라 원점을 깊이 2 에 둔다. 윗줄이 깊이 0 — 즉 지표면에 드러난다.
            // 원점을 깊이 0 에 두면 덧줄이 y = 0 이 되어 월드 밖이라 배치 자체가 거부된다.
            int y = WorldSettings.YOfDepth(VeinDistribution.VeinSize - 1);
            var sb = new StringBuilder("[치트] 테스트 광맥 배치 (윗줄이 깊이 0 — 지표면)" + System.Environment.NewLine);
            int placed = 0;

            // 3x3x3 자연 광맥은 깊이 1 까지 올라온다(원점 깊이 3, 윗면 깊이 1). 테스트 광맥(깊이 0~2)과
            // 겹치면 배치가 거부되므로, 그 자리는 옆으로 3칸씩 비켜 다시 시도한다 (간격 14~16m 라 11m 는 남는다).
            // 입구 문(3단계 상자)과 겹치는 자리도 건너뛴다: 첫 자리 (16,31) 은 끝 벽 1m 뒤라 문 천장을 광맥으로 메워 F7 이 판 문을 막거나,
            // 광맥이 먼저 놓이면 F7 의 입구 확장이 "광맥이 있어서" 거부된다 — 어느 순서로 눌러도 둘이 함께 쓰이게 한다.
            var shifts = new[] { (0, 0), (3, 0), (-3, 0), (0, 3), (0, -3), (3, 3), (-3, -3) };
            foreach (var (x, z, vein) in TestVeinSpots)
            {
                bool ok = false;
                (int dx, int dz) used = (0, 0);
                foreach (var (dx, dz) in shifts)
                {
                    if (OverlapsEntranceDoor(x + dx, y, z + dz)) continue;
                    if (VehicleAt != null && VehicleAt(VeinBounds(x + dx, y, z + dz)) != null) continue;   // 차가 서 있는 자리는 피한다 — 광맥은 고체라 차 몸 안에 생기면 차가 껍질을 뚫고 떨어진다
                    if (!World.PlaceVein(new Vector3Int(x + dx, y, z + dz), vein)) continue;
                    ok = true; used = (dx, dz);
                    break;
                }
                if (ok) placed++;
                sb.AppendLine($"        {vein,-11} ({x,2}, {z,2}) " +
                              (ok ? (used == (0, 0) ? "배치" : $"배치 (자연 광맥·입구 문을 피해 ({x + used.dx}, {z + used.dz}) 로 비킴)")
                                  : "실패 — 이미 광맥이 있거나 범위 밖"));
            }

            World.FlushDirtyChunks();
            sb.AppendLine($"        {placed}/{TestVeinSpots.Length}개 배치. 광산 입구(x {SurfaceWorld.TrenchStartX}~{SurfaceWorld.TrenchEndX}) 동쪽으로 14~16m 간격");
            Debug.Log(sb.ToString());
        }

        /// <summary>이 원점의 3x3x3 광맥 덩어리가 입구 문 단면(마지막 단계 상자 <see cref="EntranceStages.DigBounds"/>)과 겹치는가.</summary>
        static bool OverlapsEntranceDoor(int x, int y, int z) =>
            EntranceStages.DigBounds(EntranceStages.Last).Intersects(VeinBounds(x, y, z));

        /// <summary>이 원점의 3x3x3 광맥 덩어리가 차지하는 월드 상자.</summary>
        static Bounds VeinBounds(int x, int y, int z)
        {
            int size = VeinDistribution.VeinSize;
            var vein = new Bounds();
            vein.SetMinMax(new Vector3(x, y, z), new Vector3(x + size, y + size, z + size));
            return vein;
        }

        /// <summary>
        /// 티어 전환. 보유하지 않은 티어면 먼저 지급한다.
        /// PickaxeRack 을 거치므로 상점 UI 표시와 어긋나지 않는다.
        /// </summary>
        public void EquipTier(PickaxeTier tier)
        {
            if (!cheatsEnabled || Pickaxes == null) return;

            bool granted = !Pickaxes.Owns(tier);
            if (granted) Pickaxes.Add(tier);
            else Pickaxes.Equip(tier);

            Debug.Log($"[치트] 곡괭이 {PriceTable.DisplayName(tier)} " +
                      $"{(granted ? "지급 후 장착" : "장착")} ({tier.SpeedMultiplier():0.#}x)");
        }
    }
}
