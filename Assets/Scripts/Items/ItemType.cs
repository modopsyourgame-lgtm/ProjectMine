using ProjectMine.Voxel;
using ProjectMine.World;

namespace ProjectMine.Items
{
    /// <summary>
    /// 인벤에 들어가는 모든 것. SPEC 3장 광석 3종 + 6장 사금 + 4장 곡괭이 3종 + 11장 상자·추출기 3종 + 12장 컨베이어 6종
    /// + 14장 레일 2종·레버·하역장 + 4-1 광산수레(레일 전용 설치물 — 인벤 아이템이다) + 15장 판매기·정밀 컨베이어 2종
    /// (2d-1) — 컨베이어는 이제 8종이다.
    ///
    /// **값을 바꾸지 마라.** 세이브가 (int) 로 그대로 쓴다. 광석 1~4 는 예전 파일과 같고,
    /// 나머지는 종류별로 10단위 묶음이라 사람이 파일을 읽을 때 무엇인지 보인다.
    /// </summary>
    public enum ItemType : byte
    {
        None = 0,
        CopperOre = 1,
        IronOre = 2,
        GoldOre = 3,
        GoldDust = 4,   // 사금 (SPEC 6장 계곡)

        WoodPickaxe = 10,
        IronPickaxe = 11,
        SteelPickaxe = 12,

        StorageBox = 20,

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

        Minecart = 60,    // 광산수레 (레일 칸에만 설치, 한 대)
    }

    public static class ItemDatabase
    {
        /// <summary>인벤에 들어갈 수 있는 전 종류 (None 제외). 표시 순서이기도 하다.</summary>
        public static readonly ItemType[] AllItems =
        {
            ItemType.CopperOre, ItemType.IronOre, ItemType.GoldOre, ItemType.GoldDust,
            ItemType.WoodPickaxe, ItemType.IronPickaxe, ItemType.SteelPickaxe,
            ItemType.StorageBox,
            ItemType.ExtractorPortable, ItemType.ExtractorFixed, ItemType.ExtractorLarge,
            ItemType.ConveyorStraight, ItemType.ConveyorTurnLeft, ItemType.ConveyorTurnRight,
            ItemType.ConveyorVertical, ItemType.ConveyorMerge, ItemType.ConveyorSplit,
            ItemType.ConveyorPrecisionLeft, ItemType.ConveyorPrecisionRight,
            ItemType.Rail, ItemType.RailRamp, ItemType.Lever, ItemType.Dock, ItemType.Loader,
            ItemType.Vendor,
            ItemType.Minecart,
        };

        /// <summary>상점에 파는 것 = 광석과 사금뿐. 장비는 별도 경로(구매가의 70%)로 되판다.</summary>
        public static readonly ItemType[] Ores =
        {
            ItemType.CopperOre, ItemType.IronOre, ItemType.GoldOre, ItemType.GoldDust,
        };

        public static bool IsOre(ItemType type) =>
            type == ItemType.CopperOre || type == ItemType.IronOre
            || type == ItemType.GoldOre || type == ItemType.GoldDust;

        public static bool IsPickaxe(ItemType type) =>
            type == ItemType.WoodPickaxe || type == ItemType.IronPickaxe || type == ItemType.SteelPickaxe;

        public static bool IsPlaceable(ItemType type) =>
            type == ItemType.StorageBox || IsExtractor(type) || IsConveyor(type) || IsRail(type)
            || type == ItemType.Lever || IsDock(type) || type == ItemType.Minecart || type == ItemType.Vendor;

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
                default: tier = default; return false;
            }
        }

        // ── 설치물 ↔ 아이템 ──

        public static ItemType ItemOf(in Placeable p)
        {
            switch (p.Kind)
            {
                case PlaceableKind.StorageBox: return ItemType.StorageBox;
                case PlaceableKind.Vendor: return ItemType.Vendor;
                case PlaceableKind.Minecart: return ItemType.Minecart;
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

        public static ItemType ItemOf(ExtractorTier tier) => ItemOf(new Placeable(PlaceableKind.Extractor, (int)tier));
        public static ItemType ItemOf(ConveyorKind kind) => ItemOf(new Placeable(PlaceableKind.Conveyor, (int)kind));
        public static ItemType ItemOf(RailKind kind) => ItemOf(new Placeable(PlaceableKind.Rail, (int)kind));
        public static ItemType ItemOf(DockMode mode) => ItemOf(new Placeable(PlaceableKind.Dock, (int)mode));

        /// <summary>설치물 아이템이 놓는 것. 설치물이 아니면 false.</summary>
        public static bool TryGetPlaceable(ItemType type, out Placeable placeable)
        {
            if (type == ItemType.StorageBox) { placeable = new Placeable(PlaceableKind.StorageBox); return true; }
            if (type == ItemType.Vendor) { placeable = new Placeable(PlaceableKind.Vendor); return true; }
            if (type == ItemType.Minecart) { placeable = new Placeable(PlaceableKind.Minecart); return true; }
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
                case ItemType.WoodPickaxe: return "나무";
                case ItemType.IronPickaxe: return "철";
                case ItemType.SteelPickaxe: return "강철";
                case ItemType.StorageBox: return "상자";
                case ItemType.Minecart: return "수레";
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
                case ItemType.WoodPickaxe: return "나무 곡괭이";
                case ItemType.IronPickaxe: return "철 곡괭이";
                case ItemType.SteelPickaxe: return "강철 곡괭이";
                case ItemType.StorageBox: return "상자";
                case ItemType.Minecart: return "광산수레";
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
        public static int RelativeValue(ItemType type)
        {
            switch (type)
            {
                case ItemType.CopperOre: return 2;
                case ItemType.IronOre: return 3;
                case ItemType.GoldOre: return 10;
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
                default: return ItemType.None;
            }
        }
    }
}
