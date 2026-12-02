using ProjectMine.Voxel;
using ProjectMine.World;

namespace ProjectMine.Items
{
    /// <summary>
    /// 인벤에 들어가는 모든 것. SPEC 3장 광석 3종 + 6장 사금 + 4장 곡괭이 3종 + 11장 상자·추출기 3종 + 12장 컨베이어 6종
    /// + 14장 레일 2종·레버·하역장 + 4-1 광산수레(레일 전용 설치물 — 인벤 아이템이다) + 15장 판매기·정밀 컨베이어 2종
    /// (2d-1) + 16장 주괴 3종·합금 3종·용광로·주조기·조합기 (2d-2) + 17장 다이아몬드·에메랄드·드릴 (2e-1)
    /// + 18장 금고·컨테이너 (2e-2, 저장고 3티어 — 상자 20 뒤의 21·22) + 19장 언로더 (2e-2 후속, 하역장·적재장 옆 56)
    /// — 컨베이어는 8종, 설치물은 3종 늘었다가(2d-2) 그대로다, 곡괭이류는 4종(드릴 포함). + B-2 평탄화 도구(14, 도구 묶음 — 곡괭이 뒤의 빈 값).
    /// + 차량 3종 (61~63, 수레 묶음의 다음 빈 값 — 3단계 ATV 61, 4단계 소형 트럭 62·대형 트럭 63. 값은 VehicleKind 순서와 같다).
    ///
    /// **값을 바꾸지 마라.** 세이브가 (int) 로 그대로 쓴다. 광석 1~4 는 예전 파일과 같고, 다이아몬드·에메랄드(5·6)는
    /// 그 뒤를 채운 것(1~9 가 원래 "광석/원자재" 묶음이었다 — WoodPickaxe=10 앞의 남는 자리),
    /// 나머지는 종류별로 10단위 묶음이라 사람이 파일을 읽을 때 무엇인지 보인다.
    /// </summary>
    public enum ItemType : byte
    {
        None = 0,
        CopperOre = 1,
        IronOre = 2,
        GoldOre = 3,
        GoldDust = 4,   // 사금 (SPEC 6장 계곡)
        DiamondOre = 5, // 2e-1, 깊이 40 아래 전용
        EmeraldOre = 6, // 2e-1, 깊이 40 아래 전용

        WoodPickaxe = 10,
        IronPickaxe = 11,
        SteelPickaxe = 12,
        Drill = 13,     // 2e-1. 곡괭이 다음 채굴 도구 — 더 빠르고, 바닥 암반을 뚫는 유일한 도구
        Flattener = 14, // B-2. 평탄화 도구 — 곡괭이가 아니라 핫바에서 골라 Q 로 쓴다 (조준 칸의 바닥을 채우고 위를 비운다). 소모하지 않는다

        StorageBox = 20,
        Vault = 21,       // 금고 60칸 (2e-2)
        Container = 22,   // 컨테이너 100칸 (2e-2)

        ExtractorPortable = 30,
        ExtractorFixed = 31,
        ExtractorLarge = 32,

        ConveyorStraight = 40,
        ConveyorTurnLeft = 41,
        ConveyorTurnRight = 42,
        ConveyorVertical = 43,
        ConveyorMerge = 44,
        ConveyorSplit = 45,
        ConveyorPrecisionLeft = 46,   // 정밀좌 (2d-1)
        ConveyorPrecisionRight = 47,  // 정밀우 (2d-1)

        Rail = 50,        // 평 레일 (RailKind.Flat)
        RailRamp = 51,    // 경사 레일 (RailKind.Ramp)
        Lever = 52,
        Dock = 53,        // 하역장 (수레 → 벨트/상자, DockMode.Unload)
        Loader = 54,      // 적재장 (벨트/상자 → 수레, DockMode.Load)
        Vendor = 55,      // 자동 판매기 (2d-1)
        Unloader = 56,    // 언로더 (2e-2 후속, SPEC 19장) — 붙은 저장고 → 앞쪽 컨베이어. 하역장·적재장과 같은 "이송 설치물" 묶음

        Minecart = 60,    // 광산수레 (레일 칸에만 설치, 한 대)

        // 차량 (3단계 ATV, 4단계 트럭 두 종, SPEC 22장) — 수레 묶음의 다음 빈 값. 종류당 한 대라 개별 데이터가 없다 (Slot{Type,Count} 에는 변형 필드가 없어 종류마다 ItemType 하나다).
        // 값은 VehicleKind 순서와 같다: Atv 0, SmallTruck 1, LargeTruck 2 → 61 + kind. 세이브가 (int) 로 그대로 쓰는 값이라 바꾸지 마라.
        Atv = 61,         // ATV (VehicleKind.Atv) — 인벤 15칸, 폭 2m
        SmallTruck = 62,  // 소형 트럭 (VehicleKind.SmallTruck) — 인벤 50칸, 폭 2.5m
        LargeTruck = 63,  // 대형 트럭 (VehicleKind.LargeTruck) — 인벤 100칸, 폭 2.5m

        // 2d-2 가공품 — 새 블록(70대). 설치물이 아니다, 판매기·상점·상자·수레·정밀 컨베이어에서만 다룬다.
        CopperIngot = 70,
        IronIngot = 71,
        GoldIngot = 72,
        AlloyCopperIron = 73,   // 임시 이름. FurnaceSpec.AlloyOf 가 유일한 원천이다
        AlloyCopperGold = 74,
        AlloyIronGold = 75,

        // 2d-2 설치물 — 새 블록(80대).
        Furnace = 80,
        Caster = 81,
        Combiner = 82,
    }

    public static class ItemDatabase
    {
        /// <summary>인벤에 들어갈 수 있는 전 종류 (None 제외). 표시 순서이기도 하다.</summary>
        public static readonly ItemType[] AllItems =
        {
            ItemType.CopperOre, ItemType.IronOre, ItemType.GoldOre, ItemType.GoldDust,
            ItemType.DiamondOre, ItemType.EmeraldOre,
            ItemType.WoodPickaxe, ItemType.IronPickaxe, ItemType.SteelPickaxe, ItemType.Drill, ItemType.Flattener,
            ItemType.StorageBox, ItemType.Vault, ItemType.Container,
            ItemType.ExtractorPortable, ItemType.ExtractorFixed, ItemType.ExtractorLarge,
            ItemType.ConveyorStraight, ItemType.ConveyorTurnLeft, ItemType.ConveyorTurnRight,
            ItemType.ConveyorVertical, ItemType.ConveyorMerge, ItemType.ConveyorSplit,
            ItemType.ConveyorPrecisionLeft, ItemType.ConveyorPrecisionRight,
            ItemType.Rail, ItemType.RailRamp, ItemType.Lever, ItemType.Dock, ItemType.Loader,
            ItemType.Vendor, ItemType.Unloader,
            ItemType.Minecart,
            ItemType.Atv, ItemType.SmallTruck, ItemType.LargeTruck,
            ItemType.CopperIngot, ItemType.IronIngot, ItemType.GoldIngot,
            ItemType.AlloyCopperIron, ItemType.AlloyCopperGold, ItemType.AlloyIronGold,
            ItemType.Furnace, ItemType.Caster, ItemType.Combiner,
        };

        /// <summary>상점에 파는 것 = 광석과 사금뿐. 장비는 별도 경로(구매가의 70%)로 되판다. 가공품은 여기 없다 —
        /// SellEverything·InventoryTransfer.MoveEverything 은 "광석만" 이 그대로 맞다(2d-2 이전부터의 범위).
        /// 다이아몬드·에메랄드(2e-1)도 그대로 파는 원광석이라 여기 낀다 — 가공(용광로)은 안 받는다.</summary>
        public static readonly ItemType[] Ores =
        {
            ItemType.CopperOre, ItemType.IronOre, ItemType.GoldOre, ItemType.GoldDust,
            ItemType.DiamondOre, ItemType.EmeraldOre,
        };

        /// <summary>2d-2 가공품 — 주괴 3종 + 합금 3종. 설치물이 아니다, 판매기가 광석과 똑같이 판다.</summary>
        public static readonly ItemType[] Refined =
        {
            ItemType.CopperIngot, ItemType.IronIngot, ItemType.GoldIngot,
            ItemType.AlloyCopperIron, ItemType.AlloyCopperGold, ItemType.AlloyIronGold,
        };

        /// <summary>
        /// 정밀 컨베이어가 지정할 수 있는 것, 벨트 위에서 실제로 그려지는 것 — 광석 4종 + 가공품 6종.
        /// <see cref="Ores"/> 는 일부러 안 건드렸다(상점 일괄 판매·수레↔인벤 일괄 이동은 여전히 광석만이다) —
        /// 여기(PrecisionConveyorView, ConveyorRenderer)만 가공품까지 넓힌다.
        /// </summary>
        public static readonly ItemType[] FilterableItems = BuildFilterableItems();

        static ItemType[] BuildFilterableItems()
        {
            var list = new ItemType[Ores.Length + Refined.Length];
            Ores.CopyTo(list, 0);
            Refined.CopyTo(list, Ores.Length);
            return list;
        }

        public static bool IsOre(ItemType type) =>
            type == ItemType.CopperOre || type == ItemType.IronOre
            || type == ItemType.GoldOre || type == ItemType.GoldDust
            || type == ItemType.DiamondOre || type == ItemType.EmeraldOre;

        /// <summary>
        /// 벨트를 탈 수 있는 것 = 정밀 컨베이어·언로더가 지정할 수 있는 것 (<see cref="FilterableItems"/> 안에 있는가).
        /// 언로더의 지정은 저장고에서 꺼내 벨트에 올릴 종류라 설치물·곡괭이 같은 것은 처음부터 못 고른다 —
        /// 깨진 세이브가 엉뚱한 값을 넣어도 여기서 걸러진다.
        /// </summary>
        public static bool IsFilterable(ItemType type) => System.Array.IndexOf(FilterableItems, type) >= 0;

        static readonly bool[] KnownItemIds = BuildKnownItemIds();

        static bool[] BuildKnownItemIds()
        {
            var known = new bool[byte.MaxValue + 1];
            known[(int)ItemType.None] = true;
            foreach (var type in AllItems) known[(int)type] = true;
            return known;
        }

        internal static bool TryReadSavedType(int id, out ItemType type)
        {
            // int 원본을 먼저 검사해야 257이 구리(1)로 잘려 복원되지 않는다.
            bool known = (uint)id < KnownItemIds.Length && KnownItemIds[id];
            type = known ? (ItemType)id : ItemType.None;
            return known;
        }

        public static bool IsRefined(ItemType type) =>
            type == ItemType.CopperIngot || type == ItemType.IronIngot || type == ItemType.GoldIngot
            || type == ItemType.AlloyCopperIron || type == ItemType.AlloyCopperGold || type == ItemType.AlloyIronGold;

        public static bool IsPickaxe(ItemType type) =>
            type == ItemType.WoodPickaxe || type == ItemType.IronPickaxe || type == ItemType.SteelPickaxe
            || type == ItemType.Drill;

        public static bool IsSmelter(ItemType type) =>
            type == ItemType.Furnace || type == ItemType.Caster || type == ItemType.Combiner;

        /// <summary>저장고 3티어(상자·금고·컨테이너). 2e-2.</summary>
        public static bool IsStorage(ItemType type) =>
            type == ItemType.StorageBox || type == ItemType.Vault || type == ItemType.Container;

        /// <summary>
        /// 평탄화 도구 (B-2). 곡괭이처럼 소모하지 않고 핫바에 들고 쓰는 도구지만 장착 개념은 없다 — 고른 칸이 곧 Q 가 쓰는 것이라
        /// 설치물과 같은 길(<see cref="IsPlaceable"/> · <see cref="TryGetPlaceable"/>)로 다룬다. 그래서 굴착을 시작하면 선택이 풀리는 규칙(SPEC 13장)도 그대로 받는다.
        /// </summary>
        public static bool IsFlattener(ItemType type) => type == ItemType.Flattener;

        /// <summary>차량 아이템 (ATV 61 · 소형 트럭 62 · 대형 트럭 63).</summary>
        public static bool IsVehicle(ItemType type) =>
            type == ItemType.Atv || type == ItemType.SmallTruck || type == ItemType.LargeTruck;

        public static bool IsPlaceable(ItemType type) =>
            IsStorage(type) || IsExtractor(type) || IsConveyor(type) || IsRail(type)
            || type == ItemType.Lever || IsDock(type) || type == ItemType.Minecart || type == ItemType.Vendor
            || type == ItemType.Unloader || IsSmelter(type) || IsFlattener(type) || IsVehicle(type);

        public static bool IsDock(ItemType type) => type == ItemType.Dock || type == ItemType.Loader;

        public static bool IsRail(ItemType type) => type == ItemType.Rail || type == ItemType.RailRamp;

        public static bool IsExtractor(ItemType type) =>
            type == ItemType.ExtractorPortable || type == ItemType.ExtractorFixed || type == ItemType.ExtractorLarge;

        public static bool IsConveyor(ItemType type) =>
            (int)type >= (int)ItemType.ConveyorStraight && (int)type <= (int)ItemType.ConveyorPrecisionRight;

        // ── 곡괭이 ↔ 아이템 ──

        public static ItemType ItemOf(PickaxeTier tier)
        {
            switch (tier)
            {
                case PickaxeTier.Wood: return ItemType.WoodPickaxe;
                case PickaxeTier.Iron: return ItemType.IronPickaxe;
                case PickaxeTier.Steel: return ItemType.SteelPickaxe;
                case PickaxeTier.Drill: return ItemType.Drill;
                default: return ItemType.None;
            }
        }

        /// <summary>곡괭이 아이템의 티어. 곡괭이가 아니면 false.</summary>
        public static bool TryGetPickaxe(ItemType type, out PickaxeTier tier)
        {
            switch (type)
            {
                case ItemType.WoodPickaxe: tier = PickaxeTier.Wood; return true;
                case ItemType.IronPickaxe: tier = PickaxeTier.Iron; return true;
                case ItemType.SteelPickaxe: tier = PickaxeTier.Steel; return true;
                case ItemType.Drill: tier = PickaxeTier.Drill; return true;
                default: tier = default; return false;
            }
        }

        // ── 설치물 ↔ 아이템 ──

        public static ItemType ItemOf(in Placeable p)
        {
            switch (p.Kind)
            {
                case PlaceableKind.StorageBox: return ItemOf((StorageTier)p.Variant);
                case PlaceableKind.Vendor: return ItemType.Vendor;
                case PlaceableKind.Unloader: return ItemType.Unloader;
                case PlaceableKind.Minecart: return ItemType.Minecart;
                case PlaceableKind.Furnace: return ItemType.Furnace;
                case PlaceableKind.Caster: return ItemType.Caster;
                case PlaceableKind.Combiner: return ItemType.Combiner;
                case PlaceableKind.Flattener: return ItemType.Flattener;
                case PlaceableKind.Vehicle: return ItemOf((VehicleKind)p.Variant);
                case PlaceableKind.Extractor:
                    switch ((ExtractorTier)p.Variant)
                    {
                        case ExtractorTier.Portable: return ItemType.ExtractorPortable;
                        case ExtractorTier.Fixed: return ItemType.ExtractorFixed;
                        case ExtractorTier.Large: return ItemType.ExtractorLarge;
                        default: return ItemType.None;
                    }
                case PlaceableKind.Conveyor:
                    int k = p.Variant;
                    return k >= 0 && k <= (int)ConveyorKind.PrecisionRight
                        ? (ItemType)((int)ItemType.ConveyorStraight + k)
                        : ItemType.None;
                case PlaceableKind.Rail:
                    // 표면 추종(SurfaceRamp)은 평 레일을 놓은 것이다 — 철거하면 평 레일로 돌아온다.
                    return p.Variant == (int)RailKind.Ramp ? ItemType.RailRamp : ItemType.Rail;
                case PlaceableKind.Lever: return ItemType.Lever;
                case PlaceableKind.Dock: return p.Variant == (int)DockMode.Load ? ItemType.Loader : ItemType.Dock;
                default: return ItemType.None;
            }
        }

        public static ItemType ItemOf(StorageTier tier)
        {
            switch (tier)
            {
                case StorageTier.Vault: return ItemType.Vault;
                case StorageTier.Container: return ItemType.Container;
                case StorageTier.Box: return ItemType.StorageBox;
                default: return ItemType.None;   // 범위 밖 값 — 상자로 뭉개지 않고 아무것도 아님으로 돌려 호출부가 거부하게 한다
            }
        }

        /// <summary>
        /// 차량 종류의 인벤 아이템 (ATV 61 · 소형 트럭 62 · 대형 트럭 63). 범위 밖 값(깨진 세이브 등)은 <see cref="ItemType.None"/> 이고,
        /// 아이템이 없는 종류는 상점·핫바·철거 회수가 아이템을 다루지 않는다 (<see cref="VehicleYard.ItemOf"/> 의 규칙).
        /// </summary>
        public static ItemType ItemOf(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.Atv: return ItemType.Atv;
                case VehicleKind.SmallTruck: return ItemType.SmallTruck;
                case VehicleKind.LargeTruck: return ItemType.LargeTruck;
                default: return ItemType.None;   // 범위 밖 값 — 상자로 뭉개지 않고 아무것도 아님으로 돌려 호출부가 거부하게 한다
            }
        }

        /// <summary>차량 아이템이 가리키는 종류. 차량 아이템이 아니면 false.</summary>
        public static bool TryGetVehicle(ItemType type, out VehicleKind kind)
        {
            switch (type)
            {
                case ItemType.Atv: kind = VehicleKind.Atv; return true;
                case ItemType.SmallTruck: kind = VehicleKind.SmallTruck; return true;
                case ItemType.LargeTruck: kind = VehicleKind.LargeTruck; return true;
                default: kind = default; return false;
            }
        }

        public static ItemType ItemOf(ExtractorTier tier) => ItemOf(new Placeable(PlaceableKind.Extractor, (int)tier));
        public static ItemType ItemOf(ConveyorKind kind) => ItemOf(new Placeable(PlaceableKind.Conveyor, (int)kind));
        public static ItemType ItemOf(RailKind kind) => ItemOf(new Placeable(PlaceableKind.Rail, (int)kind));
        public static ItemType ItemOf(DockMode mode) => ItemOf(new Placeable(PlaceableKind.Dock, (int)mode));

        /// <summary>설치물 아이템이 놓는 것. 설치물이 아니면 false.</summary>
        public static bool TryGetPlaceable(ItemType type, out Placeable placeable)
        {
            if (type == ItemType.StorageBox) { placeable = new Placeable(PlaceableKind.StorageBox, (int)StorageTier.Box); return true; }
            if (type == ItemType.Vault) { placeable = new Placeable(PlaceableKind.StorageBox, (int)StorageTier.Vault); return true; }
            if (type == ItemType.Container) { placeable = new Placeable(PlaceableKind.StorageBox, (int)StorageTier.Container); return true; }
            if (type == ItemType.Vendor) { placeable = new Placeable(PlaceableKind.Vendor); return true; }
            if (type == ItemType.Unloader) { placeable = new Placeable(PlaceableKind.Unloader); return true; }
            if (type == ItemType.Minecart) { placeable = new Placeable(PlaceableKind.Minecart); return true; }
            if (type == ItemType.Furnace) { placeable = new Placeable(PlaceableKind.Furnace); return true; }
            if (type == ItemType.Caster) { placeable = new Placeable(PlaceableKind.Caster); return true; }
            if (type == ItemType.Combiner) { placeable = new Placeable(PlaceableKind.Combiner); return true; }
            if (type == ItemType.Flattener) { placeable = new Placeable(PlaceableKind.Flattener); return true; }
            if (TryGetVehicle(type, out var vehicleKind)) { placeable = new Placeable(PlaceableKind.Vehicle, (int)vehicleKind); return true; }
            if (IsExtractor(type))
            {
                placeable = new Placeable(PlaceableKind.Extractor, (int)type - (int)ItemType.ExtractorPortable);
                return true;
            }
            if (IsConveyor(type))
            {
                placeable = new Placeable(PlaceableKind.Conveyor, (int)type - (int)ItemType.ConveyorStraight);
                return true;
            }
            if (type == ItemType.Rail) { placeable = new Placeable(PlaceableKind.Rail, (int)RailKind.Flat); return true; }
            if (type == ItemType.RailRamp) { placeable = new Placeable(PlaceableKind.Rail, (int)RailKind.Ramp); return true; }
            if (type == ItemType.Lever) { placeable = new Placeable(PlaceableKind.Lever); return true; }
            if (type == ItemType.Dock) { placeable = new Placeable(PlaceableKind.Dock, (int)DockMode.Unload); return true; }
            if (type == ItemType.Loader) { placeable = new Placeable(PlaceableKind.Dock, (int)DockMode.Load); return true; }
            placeable = default;
            return false;
        }

        // ── 이름 ──

        /// <summary>
        /// 칸에 찍을 약자. 아이콘 에셋이 없어서 글자가 아이콘 노릇을 한다.
        /// 컨베이어 여덟 종류(정밀좌·정밀우 포함, 2d-1)는 방향까지 한눈에 갈려야 하므로 흐름 모양을 글자로 그린다.
        /// </summary>
        public static string ShortName(ItemType type)
        {
            switch (type)
            {
                case ItemType.CopperOre: return "Cu";
                case ItemType.IronOre: return "Fe";
                case ItemType.GoldOre: return "Au";
                case ItemType.GoldDust: return "사금";
                case ItemType.DiamondOre: return "다이아";
                case ItemType.EmeraldOre: return "에메";
                case ItemType.WoodPickaxe: return "나무";
                case ItemType.IronPickaxe: return "철";
                case ItemType.SteelPickaxe: return "강철";
                case ItemType.Drill: return "드릴";
                case ItemType.Flattener: return "평탄";
                case ItemType.StorageBox: return "상자";
                case ItemType.Vault: return "금고";
                case ItemType.Container: return "컨테";
                case ItemType.Minecart: return "수레";
                case ItemType.Atv: return VehicleSpec.ShortName(VehicleKind.Atv);
                case ItemType.SmallTruck: return VehicleSpec.ShortName(VehicleKind.SmallTruck);
                case ItemType.LargeTruck: return VehicleSpec.ShortName(VehicleKind.LargeTruck);
                case ItemType.ExtractorPortable: return "휴대";
                case ItemType.ExtractorFixed: return "고정";
                case ItemType.ExtractorLarge: return "대형";
                case ItemType.ConveyorStraight: return "↑직진";
                case ItemType.ConveyorTurnLeft: return "↰좌측";
                case ItemType.ConveyorTurnRight: return "↱우측";
                case ItemType.ConveyorVertical: return "⇕수직";
                case ItemType.ConveyorMerge: return "Y병합";
                case ItemType.ConveyorSplit: return "人분산";
                case ItemType.ConveyorPrecisionLeft: return "↰|정밀좌";
                case ItemType.ConveyorPrecisionRight: return "↱|정밀우";
                case ItemType.Rail: return "═레일";
                case ItemType.RailRamp: return "⟋경사";
                case ItemType.Lever: return "레버";
                case ItemType.Dock: return "하역";
                case ItemType.Loader: return "적재";
                case ItemType.Vendor: return "판매";
                case ItemType.Unloader: return "언로";
                case ItemType.CopperIngot: return "Cu괴";
                case ItemType.IronIngot: return "Fe괴";
                case ItemType.GoldIngot: return "Au괴";
                case ItemType.AlloyCopperIron: return "CuFe합";
                case ItemType.AlloyCopperGold: return "CuAu합";
                case ItemType.AlloyIronGold: return "FeAu합";
                case ItemType.Furnace: return "용광";
                case ItemType.Caster: return "주조";
                case ItemType.Combiner: return "조합";
                default: return "";
            }
        }

        public static string DisplayName(ItemType type)
        {
            switch (type)
            {
                case ItemType.CopperOre: return "구리";
                case ItemType.IronOre: return "철";
                case ItemType.GoldOre: return "금";
                case ItemType.GoldDust: return "사금";
                case ItemType.DiamondOre: return "다이아몬드";
                case ItemType.EmeraldOre: return "에메랄드";
                case ItemType.WoodPickaxe: return "나무 곡괭이";
                case ItemType.IronPickaxe: return "철 곡괭이";
                case ItemType.SteelPickaxe: return "강철 곡괭이";
                case ItemType.Drill: return "드릴";
                case ItemType.Flattener: return "평탄화 도구";
                case ItemType.StorageBox: return "상자";
                case ItemType.Vault: return "금고";
                case ItemType.Container: return "컨테이너";
                case ItemType.Minecart: return "광산수레";
                case ItemType.Atv: return VehicleSpec.DisplayName(VehicleKind.Atv);
                case ItemType.SmallTruck: return VehicleSpec.DisplayName(VehicleKind.SmallTruck);
                case ItemType.LargeTruck: return VehicleSpec.DisplayName(VehicleKind.LargeTruck);
                case ItemType.ExtractorPortable: return "휴대용 추출기";
                case ItemType.ExtractorFixed: return "고정형 추출기";
                case ItemType.ExtractorLarge: return "대형 추출기";
                case ItemType.ConveyorStraight: return "직진 컨베이어";
                case ItemType.ConveyorTurnLeft: return "좌측 컨베이어";
                case ItemType.ConveyorTurnRight: return "우측 컨베이어";
                case ItemType.ConveyorVertical: return "수직 컨베이어";
                case ItemType.ConveyorMerge: return "병합 컨베이어";
                case ItemType.ConveyorSplit: return "분산 컨베이어";
                case ItemType.ConveyorPrecisionLeft: return "정밀 컨베이어 (좌)";
                case ItemType.ConveyorPrecisionRight: return "정밀 컨베이어 (우)";
                case ItemType.Rail: return "레일";
                case ItemType.RailRamp: return "경사 레일";
                case ItemType.Lever: return "레버";
                case ItemType.Dock: return "하역장";
                case ItemType.Loader: return "적재장";
                case ItemType.Vendor: return "자동 판매기";
                case ItemType.Unloader: return "언로더";
                case ItemType.CopperIngot: return "구리 주괴";
                case ItemType.IronIngot: return "철 주괴";
                case ItemType.GoldIngot: return "금 주괴";
                case ItemType.AlloyCopperIron: return "구리철 합금";
                case ItemType.AlloyCopperGold: return "구리금 합금";
                case ItemType.AlloyIronGold: return "철금 합금";
                case ItemType.Furnace: return "용광로";
                case ItemType.Caster: return "주조기";
                case ItemType.Combiner: return "조합기";
                default: return "없음";
            }
        }

        /// <summary>
        /// SPEC 3장 "가치 기준": 판매가는 상대 가치의 1/5 규모로 잡는다.
        /// 밀도를 5배로 올렸으므로 개당 가치를 1/5 로 낮춰야 단위 시간당 수익 기대값이 유지된다.
        ///
        /// 상대 가치(1:3:10) 자체는 건드리지 않았다. 그건 정의상 비율이라 5로 나눠도 같은 비율이고,
        /// 실제로 바뀐 건 절대 가격 기준이기 때문이다. 그래서 배율을 따로 둔다.
        /// 상점이 생기면 가격 = RelativeValue * 기준가 * PriceScale 로 쓴다.
        /// </summary>
        public const float PriceScale = 0.2f;

        /// <summary>
        /// SPEC 3장 자원 분포표의 상대 가치(비율). 절대 가격은 PriceScale 을 곱해서 쓴다.
        ///
        /// 구리가 2 인 이유: 얕은 층(깊이 3~9)에 나오는 광석은 구리뿐이라,
        /// 얕은 층 수익을 올리는 레버가 구리 상대 가치 하나밖에 없다.
        /// 기준가를 올리면 같은 배수가 심층의 금에도 그대로 붙어 후반이 통째로 부풀어 오른다.
        /// 그래서 구리만 1 -> 2 로 올렸다. 철 3 / 금 10 은 SPEC 원래 값 그대로다.
        /// </summary>
        /// <summary>
        /// 2d-2 가공품 가격 근거 — "임시값, 광석보다 확실히 비싸게" (SPEC 16장). 이 표(RelativeValue x 35)를
        /// 그대로 재사용한다. 새 판매가 계산식을 하나 더 만들지 않는다 — PriceTable.SellPrice 는 이미
        /// RelativeValue 하나만 보므로, 가공품도 여기에 값을 매기는 순간 판매기·상점에서 자동으로 팔린다
        /// (2d-1 이 판매기를 "판매가가 매겨진 것이면 받는다" 로 설계해 둔 덕이다).
        ///
        /// 주괴 = 원광석의 정확히 2배(제련 마진). 합금 = 두 주괴 상대가치의 합에 20%를 얹는다 — 용광로
        /// 두 대가 붙어야 하는 조합기 레시피가 주괴보다 손이 더 간다는 것을 값으로 반영한다.
        /// 구리철 12(420) / 구리금 29(1,015) / 철금 31(1,085). 전부 밸런스는 나중에 한 번에 잡는다.
        ///
        /// 2e-1 다이아몬드(20)·에메랄드(16) — SPEC 17장 "금보다 확실히 비싸야 한다" 요구에 따라 금(10)보다
        /// 확실히 위에 잡았다. 에메랄드보다 다이아몬드를 조금 더 비싸고 더 희귀하게 뒀다(OreDistribution.Bands
        /// 참고) — 근거는 순전히 진행상 "다이아몬드가 이 게임의 최상위 광물" 이라는 편의적 선택이다.
        /// 임시값 — 밸런스는 2e 전체가 끝난 뒤 한 번에 잡는다(SPEC 17장).
        /// </summary>
        public static int RelativeValue(ItemType type)
        {
            switch (type)
            {
                case ItemType.CopperOre: return 2;
                case ItemType.IronOre: return 3;
                case ItemType.GoldOre: return 10;
                case ItemType.DiamondOre: return 20;
                case ItemType.EmeraldOre: return 16;
                case ItemType.CopperIngot: return 4;
                case ItemType.IronIngot: return 6;
                case ItemType.GoldIngot: return 20;
                case ItemType.AlloyCopperIron: return 12;
                case ItemType.AlloyCopperGold: return 29;
                case ItemType.AlloyIronGold: return 31;
                // 사금은 SPEC 6장이 절대가(개당 5)를 직접 정하므로 상대 가치 체계에 넣지 않는다.
                // 장비는 상점 되팔기(구매가의 70%)라 여기 없다.
                default: return 0;
            }
        }

        /// <summary>
        /// DropOf 의 역. 컨베이어 위 아이템 색을 광석 블록 색과 맞추는 데 쓴다 —
        /// 색을 새로 정하면 같은 광석이 벨트 위와 지층에서 다른 색으로 보인다.
        /// </summary>
        public static BlockType BlockOf(ItemType item)
        {
            switch (item)
            {
                case ItemType.CopperOre: return BlockType.CopperOre;
                case ItemType.IronOre: return BlockType.IronOre;
                case ItemType.GoldOre: return BlockType.GoldOre;
                case ItemType.DiamondOre: return BlockType.DiamondOre;
                case ItemType.EmeraldOre: return BlockType.EmeraldOre;
                default: return BlockType.Air;
            }
        }

        /// <summary>블록을 캤을 때 나오는 아이템. 돌 계열은 아무것도 나오지 않는다.</summary>
        public static ItemType DropOf(BlockType block)
        {
            switch (block)
            {
                case BlockType.CopperOre: return ItemType.CopperOre;
                case BlockType.IronOre: return ItemType.IronOre;
                case BlockType.GoldOre: return ItemType.GoldOre;
                case BlockType.DiamondOre: return ItemType.DiamondOre;
                case BlockType.EmeraldOre: return ItemType.EmeraldOre;
                default: return ItemType.None;
            }
        }
    }
}
