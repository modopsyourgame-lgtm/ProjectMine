using System.Collections.Generic;

namespace ProjectMine.World
{
    /// <summary>
    /// 플레이어가 바닥에 놓을 수 있는 것의 **종류**.
    ///
    /// 종류(Kind)와 변종(Variant)을 갈라 둔 이유:
    /// 상자는 한때 1종류뿐이라 "무엇을 놓을지" 를 고를 일이 없었다. 금고·컨테이너가 추가되면(2e-2)
    /// 상자도 추출기와 똑같이 **가진 것 중 하나를 고르는** 상황이 되므로 처음부터 갈라 뒀다 —
    /// 그때 가서 상자 전용 선택 코드를 또 짜면 추출기 쪽과 규칙이 어긋난다
    /// (실제로 상점이 그 길을 갔다가 ShopCatalog 로 한 곳에 모았다).
    /// 그래서 2e-2 는 아래 All 에 줄 둘(금고·컨테이너 = StorageBox 의 변종 1·2)만 추가하면 됐다.
    /// </summary>
    public enum PlaceableKind
    {
        Extractor,
        StorageBox,
        Conveyor,
        Rail,      // Variant = RailKind (Flat / Ramp)
        Lever,
        Dock,      // Variant = DockMode (Unload 하역장 / Load 적재장)
        Vendor,    // 자동 판매기 (2d-1) — 지상에만
        Furnace,   // 용광로 (2d-2) — 위치 제한 없음
        Caster,    // 주조기 (2d-2)
        Combiner,  // 조합기 (2d-2)
        Minecart,  // 레일 칸에만, 한 대 (SPEC 4-1)
        Unloader,  // 언로더 (2e-2 후속, SPEC 19장) — 붙은 저장고 → 앞쪽 컨베이어. 방향이 있다(R 로 돌린다)
        Flattener, // 평탄화 도구 (B-2) — 놓는 게 아니라 Q 로 쓴다: 조준 칸의 바닥을 채우고 위를 비운다. 소모하지 않는다. 지형 판정은 TerrainFlattener 가 한다
        Vehicle,   // 차량 (3단계, SPEC 22장) — Variant = VehicleKind (ATV / 소형 트럭 / 대형 트럭). 칸이 아니라 조준한 점에 놓는다(VehicleYard), 종류당 한 대. 판정은 VehicleYard.CanInstall
    }

    /// <summary>
    /// 놓을 수 있는 것 하나. 종류 + 변종 번호로만 이루어진 값이다.
    ///
    /// 이름 같은 값은 각 등급표(ExtractorSpec 등)에서 끌어온다.
    /// ShopGood 과 같은 규칙이다 — 여기에 값을 복사해 두면 반드시 어긋난다.
    /// </summary>
    public readonly struct Placeable
    {
        public readonly PlaceableKind Kind;

        /// <summary>ExtractorTier / StorageTier / VehicleKind 의 값. 변종이 없는 종류는 0.</summary>
        public readonly int Variant;

        public Placeable(PlaceableKind kind, int variant = 0)
        {
            Kind = kind;
            Variant = variant;
        }

        /// <summary>세이브·테스트·버튼 이름에 쓰는 안정된 키. ShopGood.Id 와 같은 모양이다.</summary>
        public string Id => Kind switch
        {
            PlaceableKind.Extractor => $"Extractor_{(ExtractorTier)Variant}",
            PlaceableKind.StorageBox => $"StorageBox_{(StorageTier)Variant}",
            PlaceableKind.Conveyor => $"Conveyor_{(ConveyorKind)Variant}",
            PlaceableKind.Rail => $"Rail_{(RailKind)Variant}",
            PlaceableKind.Dock => $"Dock_{(DockMode)Variant}",
            PlaceableKind.Vehicle => $"Vehicle_{(VehicleKind)Variant}",   // 같은 Kind 에 변종이 여럿(차량 3종)이면 이 줄이 없을 때 키가 충돌한다
            _ => Kind.ToString(),
        };

        /// <summary>변종까지 포함한 이름. "대형 추출기" / "상자".</summary>
        public string DisplayName => Kind switch
        {
            PlaceableKind.Extractor => ExtractorSpec.DisplayName((ExtractorTier)Variant),
            PlaceableKind.StorageBox => StorageSpec.DisplayName((StorageTier)Variant),
            PlaceableKind.Conveyor => ConveyorSpec.DisplayName((ConveyorKind)Variant),
            PlaceableKind.Rail => (RailKind)Variant == RailKind.Ramp ? "경사 레일" : "레일",
            PlaceableKind.Lever => "레버",
            PlaceableKind.Dock => (DockMode)Variant == DockMode.Load ? "적재장" : "하역장",
            PlaceableKind.Vendor => "자동 판매기",
            PlaceableKind.Furnace => "용광로",
            PlaceableKind.Caster => "주조기",
            PlaceableKind.Combiner => "조합기",
            PlaceableKind.Minecart => "광산수레",
            PlaceableKind.Unloader => "언로더",
            PlaceableKind.Flattener => "평탄화 도구",
            PlaceableKind.Vehicle => VehicleSpec.DisplayName((VehicleKind)Variant),
            _ => Kind.ToString(),
        };

        /// <summary>변종을 뺀 종류 이름. TAB 패널의 구획 제목에 쓴다.</summary>
        public string KindName => Kind switch
        {
            PlaceableKind.Extractor => "추출기",
            PlaceableKind.StorageBox => "상자",
            PlaceableKind.Conveyor => "컨베이어",
            PlaceableKind.Rail => "레일",
            PlaceableKind.Lever => "레버",
            PlaceableKind.Dock => "하역장",
            PlaceableKind.Vendor => "판매기",
            PlaceableKind.Furnace => "용광로",
            PlaceableKind.Caster => "주조기",
            PlaceableKind.Combiner => "조합기",
            PlaceableKind.Minecart => "수레",
            PlaceableKind.Unloader => "언로더",
            PlaceableKind.Flattener => "평탄화 도구",
            PlaceableKind.Vehicle => "차량",
            _ => Kind.ToString(),
        };

        /// <summary>
        /// 같은 종류·같은 변종인가.
        /// 구조체 기본 Equals 는 리플렉션을 타고 박싱도 하므로 직접 비교한다.
        /// </summary>
        public bool Same(in Placeable other) => Kind == other.Kind && Variant == other.Variant;

        public override string ToString() => DisplayName;
    }

    /// <summary>
    /// **놓을 수 있는 것의 목록. 여기 한 곳에서만 정의한다.**
    ///
    /// TAB 패널도 이 목록을 돌며 줄을 만들고, R 순환도 이 목록의 순서를 따르고,
    /// 테스트도 이 목록을 돈다. 새 설치물은 All 에 한 줄 넣으면 셋이 같이 따라온다.
    ///
    /// ShopCatalog 와 같은 구조지만 목록은 일부러 따로 둔다.
    /// 그쪽은 "살 수 있는 것" 이고 여기는 "놓을 수 있는 것" 이다 —
    /// 곡괭이는 사지만 놓지는 않으므로 두 목록은 겹치되 같지 않다.
    /// </summary>
    public static class PlaceableCatalog
    {
        /// <summary>
        /// 표시·순환 순서. 추출기는 약한 것부터 — R 을 누르면 등급이 올라가는 느낌이 된다.
        /// </summary>
        public static readonly Placeable[] All =
        {
            new Placeable(PlaceableKind.Extractor, (int)ExtractorTier.Portable),
            new Placeable(PlaceableKind.Extractor, (int)ExtractorTier.Fixed),
            new Placeable(PlaceableKind.Extractor, (int)ExtractorTier.Large),

            new Placeable(PlaceableKind.StorageBox, (int)StorageTier.Box),
            new Placeable(PlaceableKind.StorageBox, (int)StorageTier.Vault),
            new Placeable(PlaceableKind.StorageBox, (int)StorageTier.Container),

            new Placeable(PlaceableKind.Conveyor, (int)ConveyorKind.Straight),
            new Placeable(PlaceableKind.Conveyor, (int)ConveyorKind.TurnLeft),
            new Placeable(PlaceableKind.Conveyor, (int)ConveyorKind.TurnRight),
            new Placeable(PlaceableKind.Conveyor, (int)ConveyorKind.Vertical),
            new Placeable(PlaceableKind.Conveyor, (int)ConveyorKind.Merge),
            new Placeable(PlaceableKind.Conveyor, (int)ConveyorKind.Split),
            new Placeable(PlaceableKind.Conveyor, (int)ConveyorKind.PrecisionLeft),
            new Placeable(PlaceableKind.Conveyor, (int)ConveyorKind.PrecisionRight),

            new Placeable(PlaceableKind.Rail, (int)RailKind.Flat),
            new Placeable(PlaceableKind.Rail, (int)RailKind.Ramp),
            new Placeable(PlaceableKind.Lever),
            new Placeable(PlaceableKind.Dock, (int)DockMode.Unload),
            new Placeable(PlaceableKind.Dock, (int)DockMode.Load),
            new Placeable(PlaceableKind.Vendor),
            new Placeable(PlaceableKind.Unloader),

            new Placeable(PlaceableKind.Furnace),
            new Placeable(PlaceableKind.Caster),
            new Placeable(PlaceableKind.Combiner),

            new Placeable(PlaceableKind.Minecart),

            new Placeable(PlaceableKind.Flattener),

            // 차량 3종 (3단계 ATV, 4단계 트럭 두 종) — VehicleKind 순서.
            new Placeable(PlaceableKind.Vehicle, (int)VehicleKind.Atv),
            new Placeable(PlaceableKind.Vehicle, (int)VehicleKind.SmallTruck),
            new Placeable(PlaceableKind.Vehicle, (int)VehicleKind.LargeTruck),
        };

        /// <summary>
        /// 광맥에 붙이는 것(추출기)이 아니라 **바닥에 까는 것**. Q 는 광맥을 조준 중이 아니면 이 중 하나를 놓는다.
        /// 순서가 곧 R 순환 순서다 — 상자 다음에 컨베이어 8종(정밀좌·정밀우 포함, 2d-1).
        /// </summary>
        public static IEnumerable<Placeable> Ground()
        {
            foreach (var p in All)
                if (p.Kind != PlaceableKind.Extractor) yield return p;
        }

        public static int GroundCount()
        {
            int n = 0;
            foreach (var p in All)
                if (p.Kind != PlaceableKind.Extractor) n++;
            return n;
        }

        /// <summary>이 종류의 변종만 All 순서대로.</summary>
        public static IEnumerable<Placeable> Of(PlaceableKind kind)
        {
            foreach (var p in All)
                if (p.Kind == kind) yield return p;
        }

        /// <summary>이 종류의 변종 수. 순환할 때마다 열거자를 새로 만들지 않으려고 따로 둔다.</summary>
        public static int CountOf(PlaceableKind kind)
        {
            int n = 0;
            foreach (var p in All)
                if (p.Kind == kind) n++;
            return n;
        }

        /// <summary>
        /// 이 종류의 첫 변종 — 선택의 기본값(휴대용 추출기 / 상자).
        /// 목록에 없는 종류면 변종 0 을 만들어 돌려준다. 던지지 않는다:
        /// 선택은 UI 가 매 프레임 읽는 값이라 예외가 나면 화면이 통째로 멎는다.
        /// </summary>
        public static Placeable First(PlaceableKind kind)
        {
            foreach (var p in All)
                if (p.Kind == kind) return p;
            return new Placeable(kind);
        }

        /// <summary>카탈로그에 있는 조합인가. 밖에서 들어온 선택을 걸러낼 때 쓴다.</summary>
        public static bool Contains(in Placeable placeable)
        {
            foreach (var p in All)
                if (p.Same(placeable)) return true;
            return false;
        }
    }
}
