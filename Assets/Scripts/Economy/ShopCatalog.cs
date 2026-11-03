using ProjectMine.Voxel;
using ProjectMine.World;

namespace ProjectMine.Economy
{
    public enum ShopGoodKind
    {
        Pickaxe,
        Minecart,
        Extractor,
        StorageBox,
        Conveyor,
        Rail,      // Variant = RailKind (Flat / Ramp)
        Lever,
        Dock,      // Variant = DockMode (Unload 하역장 / Load 적재장)
        Vendor,    // 자동 판매기 (2d-1)
        Furnace,   // 용광로 (2d-2)
        Caster,    // 주조기 (2d-2)
        Combiner,  // 조합기 (2d-2)
        Unloader,  // 언로더 (2e-2 후속) — 저장고 → 컨베이어
        Flattener, // 평탄화 도구 (B-2) — 단품(곡괭이처럼 "보유 중"이면 못 산다), 곡괭이 구획. 소모하지 않는다
        Vehicle,   // 차량 (3단계) — Variant = VehicleKind. 종류당 한 대라 수레처럼 "보유 중"(인벤 + 설치된 것)이면 못 산다. "차량" 구획
    }

    /// <summary>
    /// 상점에서 파는 물건 하나.
    ///
    /// 값은 전부 PriceTable / 각 티어표에서 끌어온다. 여기에 가격을 복사해 두지 않는다 —
    /// 두 곳에 있으면 반드시 어긋난다.
    /// </summary>
    public readonly struct ShopGood
    {
        public readonly ShopGoodKind Kind;

        /// <summary>PickaxeTier / ExtractorTier / StorageTier 의 값. 변종이 없는 것(수레 등)은 0.</summary>
        public readonly int Variant;

        public ShopGood(ShopGoodKind kind, int variant = 0)
        {
            Kind = kind;
            Variant = variant;
        }

        /// <summary>버튼 이름과 테스트 식별에 쓰는 안정된 키.</summary>
        public string Id => Kind switch
        {
            ShopGoodKind.Pickaxe => $"Pickaxe_{(PickaxeTier)Variant}",
            ShopGoodKind.Extractor => $"Extractor_{(ExtractorTier)Variant}",
            ShopGoodKind.StorageBox => $"StorageBox_{(StorageTier)Variant}",
            ShopGoodKind.Conveyor => $"Conveyor_{(ConveyorKind)Variant}",
            ShopGoodKind.Rail => $"Rail_{(RailKind)Variant}",
            ShopGoodKind.Dock => $"Dock_{(DockMode)Variant}",
            ShopGoodKind.Vehicle => $"Vehicle_{(VehicleKind)Variant}",   // 같은 Kind 에 변종이 여럿이면 이 줄이 없을 때 Id 가 충돌한다 (ShopView 사전 키)
            _ => Kind.ToString(),
        };

        public string DisplayName => Kind switch
        {
            ShopGoodKind.Pickaxe => PriceTable.DisplayName((PickaxeTier)Variant),
            ShopGoodKind.Extractor => ExtractorSpec.DisplayName((ExtractorTier)Variant),
            ShopGoodKind.Minecart => "광산수레",
            ShopGoodKind.StorageBox => StorageSpec.DisplayName((StorageTier)Variant),
            ShopGoodKind.Conveyor => ConveyorSpec.DisplayName((ConveyorKind)Variant),
            ShopGoodKind.Rail => (RailKind)Variant == RailKind.Ramp ? "경사 레일" : "레일",
            ShopGoodKind.Lever => "레버",
            ShopGoodKind.Dock => (DockMode)Variant == DockMode.Load ? "적재장" : "하역장",
            ShopGoodKind.Vendor => "자동 판매기",
            ShopGoodKind.Furnace => "용광로",
            ShopGoodKind.Caster => "주조기",
            ShopGoodKind.Combiner => "조합기",
            ShopGoodKind.Unloader => "언로더",
            ShopGoodKind.Flattener => "평탄화 도구",
            ShopGoodKind.Vehicle => VehicleSpec.DisplayName((VehicleKind)Variant),
            _ => Kind.ToString(),
        };

        public int Price => Kind switch
        {
            ShopGoodKind.Pickaxe => PriceTable.PickaxePrice((PickaxeTier)Variant),
            ShopGoodKind.Extractor => PriceTable.ExtractorPrice((ExtractorTier)Variant),
            ShopGoodKind.Minecart => PriceTable.MinecartPrice,
            ShopGoodKind.StorageBox => PriceTable.StoragePrice((StorageTier)Variant),
            ShopGoodKind.Conveyor => PriceTable.ConveyorPrice((ConveyorKind)Variant),
            ShopGoodKind.Rail => PriceTable.RailPrice((RailKind)Variant),
            ShopGoodKind.Lever => PriceTable.LeverPrice,
            ShopGoodKind.Dock => PriceTable.DockPrice,
            ShopGoodKind.Vendor => PriceTable.VendorPrice,
            ShopGoodKind.Furnace => PriceTable.FurnacePrice,
            ShopGoodKind.Caster => PriceTable.CasterPrice,
            ShopGoodKind.Combiner => PriceTable.CombinerPrice,
            ShopGoodKind.Unloader => PriceTable.UnloaderPrice,
            ShopGoodKind.Flattener => PriceTable.FlattenerPrice,
            ShopGoodKind.Vehicle => VehicleSpec.Price((VehicleKind)Variant),   // 단일 출처: PriceTable.VehiclePrice
            _ => 0,
        };

        /// <summary>SPEC 7장: 장비 판매가 = 구매가의 70%.</summary>
        public int Resale => UnityEngine.Mathf.FloorToInt(Price * PriceTable.EquipmentResaleRate);

        /// <summary>
        /// 여러 개 살 수 있는가.
        /// 곡괭이와 수레와 평탄화 도구와 차량은 한 개뿐이고(보유/미보유 — 차량은 종류당 한 대), 추출기와 상자는 개수로 쌓인다.
        /// </summary>
        public bool Stackable => Kind == ShopGoodKind.Extractor
                                 || Kind == ShopGoodKind.StorageBox
                                 || Kind == ShopGoodKind.Conveyor
                                 || Kind == ShopGoodKind.Rail
                                 || Kind == ShopGoodKind.Lever
                                 || Kind == ShopGoodKind.Dock
                                 || Kind == ShopGoodKind.Vendor
                                 || Kind == ShopGoodKind.Furnace
                                 || Kind == ShopGoodKind.Caster
                                 || Kind == ShopGoodKind.Combiner
                                 || Kind == ShopGoodKind.Unloader;

        /// <summary>
        /// 한 번에 여러 개 사는 버튼을 붙일 것인가.
        /// 컨베이어는 라인 하나에 수십 개가 들어간다. 클릭당 1개면 상점에서 100번을 눌러야 한다.
        /// </summary>
        public bool BulkBuy => Kind == ShopGoodKind.Conveyor || Kind == ShopGoodKind.Rail;

        /// <summary>한 번에 사는 개수.</summary>
        public const int BulkAmount = 10;

        /// <summary>목록에서 이 물건이 속한 구획 제목.</summary>
        public string SectionTitle => Kind switch
        {
            ShopGoodKind.Pickaxe => "곡괭이",
            // B-2: 평탄화 도구도 "곡괭이" 구획이다 — 곡괭이처럼 한 번 사면 끝나는 소모 안 하는 도구라 새 구획(제목 28 + 간격 4)을 열지 않는다.
            ShopGoodKind.Flattener => "곡괭이",
            // 2e-2 후속: 광산수레는 "레일" 구획으로 옮겼다. 상품 한 개짜리 구획이 제목 한 줄(28px)+간격(4px)을 통째로 먹는데,
            // 언로더 1행(28px)이 늘면서 상점 패널이 1080 천장에 닿았기 때문이다 — 그리고 수레는 레일 위에서만 움직이고 놓이는
            // 레일 전용 설치물(SPEC 4-1)이라 레일 구획이 오히려 자연스럽다(레버·하역장이 이미 거기 얹혀 있다).
            ShopGoodKind.Minecart => "레일",
            ShopGoodKind.Extractor => "추출기",
            ShopGoodKind.StorageBox => "저장고",   // 상자·금고·컨테이너 (2e-2 전에는 "상자" 구획이었다)
            ShopGoodKind.Conveyor => "컨베이어",
            ShopGoodKind.Rail => "레일",
            ShopGoodKind.Lever => "레일",
            ShopGoodKind.Dock => "레일",
            // 판매기만을 위한 구획을 새로 열면 제목 한 줄만큼 패널이 더 길어진다 — 레버·하역장이
            // "레일" 구획에 얹혀가는 것과 같은 이유로 상자 구획에 함께 둔다(둘 다 "벨트 끝에 놓는
            // 고정 설치물"이라 어색하지 않다). ShopView 패널 높이를 아껴야 했다(2d-1).
            ShopGoodKind.Vendor => "저장고",
            // 언로더도 "저장고" 구획에 둔다 — 저장고에서 벨트로 꺼내는 부속이라 저장고 옆이 제자리이고, 새 구획을 열 자리도 없다.
            ShopGoodKind.Unloader => "저장고",
            // 용광로·주조기·조합기도 같은 이유로 새 구획을 열지 않는다 — "추출기" 구획에 얹는다
            // (둘 다 "자원을 자동으로 만들어 내는 생산 설치물"이라 어색하지 않다). 새 구획을 열면
            // 제목+3행(약 128px)이 늘어 1080 캔버스 천장을 넘겼다 — 기존 구획에 얹으면 행 3개(90px)만 는다(2d-2).
            ShopGoodKind.Furnace => "추출기",
            ShopGoodKind.Caster => "추출기",
            ShopGoodKind.Combiner => "추출기",
            // 차량은 자기 구획이다 (ATV·소형 트럭·대형 트럭). 새 구획 하나는 제목 28 + 간격 4 라 상점 패널 높이가 늘어난다 — ShopView 의 RowHeight 주석 참고.
            ShopGoodKind.Vehicle => "차량",
            _ => Kind.ToString(),
        };

        public override string ToString() => $"{DisplayName}({Price:N0})";
    }

    /// <summary>
    /// **상점에서 파는 물건 목록. 여기 한 곳에서만 정의한다.**
    ///
    /// 상점 UI 도 이 목록을 돌며 행을 만들고, 테스트도 이 목록을 돌며 버튼이 실제로
    /// 그려졌는지 검사한다. 새 상품을 여기 한 줄 추가하면 UI 와 검사가 함께 따라온다.
    ///
    /// 이렇게 만든 이유: 2a 에서 추출기 3종과 상자를 만들어 놓고 **상점에 넣는 것을 빠뜨렸다.**
    /// 구매 경로를 코드로 직접 부르는 테스트만 있어서 213개가 전부 통과했는데도
    /// 플레이로는 살 방법이 없었다. 목록이 한 곳에 없으면 또 같은 일이 생긴다.
    /// </summary>
    public static class ShopCatalog
    {
        public static readonly ShopGood[] All =
        {
            new ShopGood(ShopGoodKind.Pickaxe, (int)PickaxeTier.Wood),
            new ShopGood(ShopGoodKind.Pickaxe, (int)PickaxeTier.Iron),
            new ShopGood(ShopGoodKind.Pickaxe, (int)PickaxeTier.Steel),
            new ShopGood(ShopGoodKind.Pickaxe, (int)PickaxeTier.Drill),
            new ShopGood(ShopGoodKind.Flattener),

            new ShopGood(ShopGoodKind.Minecart),

            new ShopGood(ShopGoodKind.Extractor, (int)ExtractorTier.Portable),
            new ShopGood(ShopGoodKind.Extractor, (int)ExtractorTier.Fixed),
            new ShopGood(ShopGoodKind.Extractor, (int)ExtractorTier.Large),
            new ShopGood(ShopGoodKind.Furnace),
            new ShopGood(ShopGoodKind.Caster),
            new ShopGood(ShopGoodKind.Combiner),

            new ShopGood(ShopGoodKind.StorageBox, (int)StorageTier.Box),
            new ShopGood(ShopGoodKind.StorageBox, (int)StorageTier.Vault),
            new ShopGood(ShopGoodKind.StorageBox, (int)StorageTier.Container),

            new ShopGood(ShopGoodKind.Conveyor, (int)ConveyorKind.Straight),
            new ShopGood(ShopGoodKind.Conveyor, (int)ConveyorKind.TurnLeft),
            new ShopGood(ShopGoodKind.Conveyor, (int)ConveyorKind.TurnRight),
            new ShopGood(ShopGoodKind.Conveyor, (int)ConveyorKind.Vertical),
            new ShopGood(ShopGoodKind.Conveyor, (int)ConveyorKind.Merge),
            new ShopGood(ShopGoodKind.Conveyor, (int)ConveyorKind.Split),
            new ShopGood(ShopGoodKind.Conveyor, (int)ConveyorKind.PrecisionLeft),
            new ShopGood(ShopGoodKind.Conveyor, (int)ConveyorKind.PrecisionRight),

            new ShopGood(ShopGoodKind.Rail, (int)RailKind.Flat),
            new ShopGood(ShopGoodKind.Rail, (int)RailKind.Ramp),
            new ShopGood(ShopGoodKind.Lever),
            new ShopGood(ShopGoodKind.Dock, (int)DockMode.Unload),
            new ShopGood(ShopGoodKind.Dock, (int)DockMode.Load),

            new ShopGood(ShopGoodKind.Vendor),
            new ShopGood(ShopGoodKind.Unloader),

            // 차량 3종 (3단계 ATV, 4단계 트럭 두 종) — VehicleKind 순서. 입구 단계가 모자라도 구매는 된다 (입구는 이동 가능성 게이트일 뿐 상품 게이트가 아니다).
            new ShopGood(ShopGoodKind.Vehicle, (int)VehicleKind.Atv),
            new ShopGood(ShopGoodKind.Vehicle, (int)VehicleKind.SmallTruck),
            new ShopGood(ShopGoodKind.Vehicle, (int)VehicleKind.LargeTruck),
        };

        /// <summary>표시 순서대로의 구획 목록. UI 가 이 순서로 묶어 그린다.</summary>
        public static readonly ShopGoodKind[] Sections =
        {
            ShopGoodKind.Pickaxe,      // 평탄화 도구도 이 구획에 함께 (SectionTitle 이 같다)
            ShopGoodKind.Extractor,
            ShopGoodKind.StorageBox,   // 판매기·언로더도 이 구획에 함께 (SectionTitle 이 같다)
            ShopGoodKind.Conveyor,
            ShopGoodKind.Rail,         // 광산수레·레버·하역장·적재장도 이 구획에 함께 (SectionTitle 이 같다)
            ShopGoodKind.Vehicle,      // 차량 (3단계) — 새 구획. ATV·소형 트럭·대형 트럭 (4단계)
        };

        /// <summary>구획에 속한 상품. 구획은 SectionTitle 이 같은 것끼리 — 레일 구획엔 레버·하역장도 든다.</summary>
        public static System.Collections.Generic.IEnumerable<ShopGood> Of(ShopGoodKind kind)
        {
            string title = new ShopGood(kind).SectionTitle;
            foreach (var g in All)
                if (g.SectionTitle == title) yield return g;
        }
    }
}
