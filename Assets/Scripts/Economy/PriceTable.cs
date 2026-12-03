using ProjectMine.Items;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;

namespace ProjectMine.Economy
{
    /// <summary>
    /// 가격표. SPEC 4장(곡괭이 가격), 6장(사금 개당 5), 3장(광석 상대비 1:3:10 + 개당 판매가)에서 온다.
    /// </summary>
    public static class PriceTable
    {
        /// <summary>
        /// 상대 가치 1 에 대응하는 기준가. SPEC 에 없는 튜닝값이라 여기서 정한다.
        /// 판매가 = 상대가치 x 기준가 x PriceScale(0.2) 이므로 상대 가치 1당 35 다.
        /// 상대비 2:3:10 과 합쳐 구리 70 / 철 105 / 금 350.
        ///
        /// 왜 올렸나 — SPEC 1장 시작 루프(사금 -> 곡괭이 -> 광산)가 끊겨 있었다.
        /// 깊이 5 를 나무 곡괭이로 파면 블록당 1.2초, 구리 등장 5.694%, 드랍 1개라
        /// 초당 구리 0.04745개가 나온다. 사금은 5초에 평균 2개 x 5 = 초당 2 이므로
        /// 광산이 사금의 1.5배(초당 3)를 넘으려면 구리가 개당 64 이상이어야 한다(경계값 63.22).
        /// 구리 70 이면 초당 3.32 로 사금의 1.66배다. 개당 5 였을 때는 초당 0.24, 사금의 1/8 이었다.
        ///
        /// 왜 기준가만 올리지 않았나 — 얕은 층에 나오는 광석은 구리뿐인데,
        /// 기준가는 전역 스칼라라 같은 배수가 심층의 금에도 그대로 붙는다.
        /// 기준가만으로 구리 70 을 만들면(기준가 350) 금이 700 이 되고
        /// 깊이 37 강철 수익이 초당 75.6 이 되어 부채 10,000 이 2분 12초에 사라진다.
        /// 구리 상대 가치를 1 -> 2 로 올려 절반을 부담시키면 기준가가 175 로 끝나고
        /// 심층 수익이 초당 43.7 로 42% 낮아진다. 얕은 층 1.66배는 그대로다.
        /// </summary>
        public const int OreBasePrice = 175;

        /// <summary>SPEC 6장: 사금 판매가는 개당 5 (절대가).</summary>
        public const int GoldDustPrice = 5;

        /// <summary>SPEC 7장: 장비 판매가 = 구매가의 70%.</summary>
        public const float EquipmentResaleRate = 0.7f;

        public static int SellPrice(ItemType type)
        {
            if (type == ItemType.GoldDust) return GoldDustPrice;
            int relative = ItemDatabase.RelativeValue(type);
            if (relative <= 0) return 0;
            return Mathf.RoundToInt(relative * OreBasePrice * ItemDatabase.PriceScale);
        }

        /// <summary>
        /// SPEC 4장 + 17장(2e-1) 곡괭이/드릴 가격.
        ///
        /// 드릴 20,000 — 강철(4,000)의 정확히 5배. 속도도 정확히 2배(4x→8x)로 기존 "곡괭이 티어마다 배로"
        /// 진행을 그대로 잇지만, 드릴은 속도만 오르는 게 아니라 바닥 암반을 뚫어 맵의 절반 가까이(24개 층)를
        /// 새로 여는 물건이라 곡괭이 티어들(8배→5배로 배율이 줄어드는 추세)보다 비싼 값을 받아야 한다.
        /// 강철 곡괭이(4,000)까지 이미 산 플레이어 기준 깊이 37 심층암 채굴(초당 ≈43.7원, PriceTable.OreBasePrice
        /// 주석 참고)로 20,000 을 모으려면 약 458초(7~8분) — "다음 장비"로 납득 가능한 거리다.
        /// </summary>
        public static int PickaxePrice(PickaxeTier tier)
        {
            switch (tier)
            {
                case PickaxeTier.Wood: return 100;
                case PickaxeTier.Iron: return 800;
                case PickaxeTier.Steel: return 4000;
                case PickaxeTier.Drill: return 20000;
                default: return 0;
            }
        }

        /// <summary>
        /// SPEC 1장 광산수레 가격. SPEC 8장에 값이 없어 여기서 정한다.
        ///
        /// 400 인 이유. 적재량으로는 값을 매길 수 없다 — 수레 2,000칸을 구리로 채우면 140,000 이라
        /// 어떤 가격을 붙여도 "무조건 산다" 가 된다. 그래서 **진행 순서**로 잡았다.
        ///   - 나무 곡괭이 100 과 철 곡괭이 800 사이. 곡괭이 다음에 살 물건이라는 게 값에서 읽힌다.
        ///   - 깊이 5 를 나무 곡괭이로 파면 초당 3.32 이므로 120초, 사금으로만 모으면 200초다.
        ///   - 철 곡괭이(800)의 정확히 절반이라 "수레 먼저냐 곡괭이 먼저냐" 가 실제 선택이 된다.
        ///     수레를 사면 철 곡괭이가 120초 늦어진다.
        /// </summary>
        public const int MinecartPrice = 400;

        /// <summary>
        /// 2a 상자 가격. 20칸이라 수레와 적재량이 같지만 움직이지 않아서 더 싸다.
        /// 수레(400)의 절반인 200 으로 잡아 "먼저 사는 물건" 으로 읽히게 했다.
        /// </summary>
        public const int StorageBoxPrice = 200;

        /// <summary>
        /// 2e-2 저장고 상위 티어(임시값 — 밸런스는 2e 가 끝난 뒤 한 번에 잡는다). 칸당 가격이 티어마다
        /// 10 → 15 → 20 으로 오르는 한 줄짜리 규칙이다: 상자 200 (20칸 x 10) / 금고 900 (60칸 x 15) /
        /// 컨테이너 2,000 (100칸 x 20).
        ///
        /// 왜 칸당 가격이 오르는가. 상자를 여러 개 놓으면 되는데(금고 = 상자 3개, 컨테이너 = 상자 5개 분량)
        /// 그래도 굳이 큰 것을 사는 이유는 **한 칸에 모으는 편의**다 — 상자 다섯 개는 컨베이어·하역장을 다섯 군데
        /// 이어야 하지만 컨테이너 하나는 한 곳이면 된다. 그 편의가 값이어야 하므로 같은 용량의 상자 값
        /// (금고 600 / 컨테이너 1,000)보다 확실히 비싸되(1.5배 / 2배), 칸이 클수록 편의도 커지니 배율이 오른다.
        /// 진행 순서로 봐도 맞는 자리다 — 금고 900 은 철 곡괭이(800) 바로 위·고정형 추출기(1,500) 아래,
        /// 컨테이너 2,000 은 고정형 추출기(1,500) 위·강철 곡괭이(4,000) 아래에서 후반 자동화 라인의 종착지로 산다.
        /// </summary>
        public const int VaultPrice = 900;
        public const int ContainerPrice = 2000;

        public static int StoragePrice(StorageTier tier)
        {
            switch (tier)
            {
                case StorageTier.Vault: return VaultPrice;
                case StorageTier.Container: return ContainerPrice;
                case StorageTier.Box: return StorageBoxPrice;
                default: return 0;
            }
        }

        /// <summary>
        /// 2a 추출기 가격. 티어가 오를수록 산출이 2~2.5배씩 오르고 가격은 5배씩 오른다.
        /// 뒤 티어일수록 본전 뽑는 시간이 길어져야 "그래도 살까" 가 고민이 된다.
        ///
        /// 휴대용 300  — 수레(400)보다 싸다. 광맥을 처음 만났을 때 바로 지를 수 있어야 한다
        /// 고정형 1,500 — 철 곡괭이(800)와 강철(4,000) 사이
        /// 대형 6,000  — 강철 곡괭이(4,000) 다음 목표
        /// </summary>
        public static int ExtractorPrice(ExtractorTier tier)
        {
            switch (tier)
            {
                case ExtractorTier.Portable: return 300;
                case ExtractorTier.Fixed: return 1500;
                case ExtractorTier.Large: return 6000;
                default: return 0;
            }
        }

        /// <summary>
        /// 2b 컨베이어 가격. 근거는 ConveyorSpec.Price 주석에 있다 —
        /// 여기서 다시 적지 않고 그대로 넘긴다 (가격이 두 곳에 있으면 반드시 어긋난다).
        /// </summary>
        public static int ConveyorPrice(ConveyorKind kind) => ConveyorSpec.Price(kind);

        /// <summary>
        /// 2c 레일 가격. 컨베이어보다 **개당은 싸되** 길게 깔아 한 줄 값은 더 나간다.
        ///
        /// 평 레일 8 — 직진 컨베이어(10)보다 개당은 싸다. 지상 통로 72m + 입구 경사로 9칸 + 착지 3칸 = 84칸 ≈ 670 으로
        /// 수레(400) 한 대 값을 넘고 고정형 추출기(1,500)의 절반이다 — 깊이 20 손 채굴(초당 ≈11.5) 58초분.
        /// 경사 레일 25 — 수직 컨베이어(30)보다 싸되 평 레일 세 개 값. 깊이 35 까지 45° 로 잇는 데 경사 35 + 평 70 ≈ 1,435 →
        /// "지하 끝에서 상점 앞까지 한 줄" ≈ 2,100, 레버 2 + 하역장·적재장 까지 ≈ 2,900 으로 같은 구간 벨트(수직 35×30 + 직진
        /// 70×10 + 지상 84×10 ≈ 2,590)보다 **체계로는 비싸고 개당은 싸다** — 기획 지시 그대로. 기각한 값: 5/15 (총액이 벨트의 절반이라
        /// "비싸되" 가 안 됨).
        /// </summary>
        public static int RailPrice(RailKind kind) => kind == RailKind.Ramp ? 25 : 8;

        /// <summary>
        /// 2c 레버 150 — 상자(200) 아래, 나무 곡괭이(100) 위. 레일 한 줄에 하나 또는 둘(양 끝) 사는 물건이라
        /// 레일 한 줄(≈400~1,300)에 견줘 눈에 띄지 않을 만큼 싸게.
        /// </summary>
        public const int LeverPrice = 150;

        /// <summary>
        /// 2c 하역장·적재장 각 250 — 상자(200)에 "손 안 대고 옮겨 준다" 값을 얹은 것. 수레 한 대 값(400)보다는 싸다 —
        /// 수레 없이는 아무 소용 없는 물건이니 수레 다음에 사는 순서로 읽혀야 한다. 둘은 방향만 다르므로 값이 같다.
        /// </summary>
        public const int DockPrice = 250;

        /// <summary>
        /// 2d-1 자동 판매기 300 — 상자(200)에 "상점까지 걸어가지 않아도 된다" 값을 얹되, 하역장·적재장(250,
        /// 수레 ↔ 벨트 구간 하나만 자동화)보다는 비싸야 한다 — 판매기는 그 구간에 더해 상점 왕복 전체를 지운다.
        /// 그렇다고 수레(400, 자동화 전체의 시작 투자)보다 비쌀 이유는 없다. 250과 400 사이, 추출기 휴대용(300)과
        /// 같은 자리로 잡았다.
        /// </summary>
        public const int VendorPrice = 300;

        /// <summary>
        /// 2e-2 후속 언로더 400 (임시값) — 하역장·적재장(250)과 같은 계열이다: 수레 ↔ 벨트/상자 구간 하나를 손 안 대고
        /// 옮겨 주는 것처럼, 언로더는 저장고 → 벨트 구간 하나를 자동화한다(저장고에서 벨트로 나가는 길이 이것뿐이다).
        /// 거기에 **종류를 골라 꺼낸다**(용광로가 한 종류만 받으므로 필요하다)는 값을 얹었다 — 정밀 컨베이어(60)가 분산(40) 위에
        /// 1.5배를 받은 것과 같은 논리로 250 × 1.5 = 375 → 400 으로 올려 잡았다. 판매기(300)보다 위, 조합기(500)보다 아래 —
        /// 용광로 없이 혼자 도는 설치물이라 조합기보다 싸다. 상자(200) 한 개에 하나씩 붙이면 저장고 값의 두 배가 되지만,
        /// 금고(900)·컨테이너(2,000)에서는 눈에 띄지 않는 값이다 — 언로더는 큰 저장고와 짝이 되는 물건이다.
        /// 밸런스는 2e 전체가 끝난 뒤 한 번에 잡는다(SPEC 17장).
        /// </summary>
        public const int UnloaderPrice = 400;

        /// <summary>
        /// 2d-2 용광로 600 — 다음 자동화 계층을 여는 핵심 설치물이라 대형 추출기(6,000)까지는 아니어도
        /// 지금까지 가장 비싼 "생산" 설치물(추출기 휴대용 300)보다는 확실히 비싸야 한다. 수레(400)
        /// 다음, 고정형 추출기(1,500) 전 — "자동화를 한 단계 더 깊이 넣는 투자" 로 읽히는 자리.
        /// </summary>
        public const int FurnacePrice = 600;

        /// <summary>
        /// 2d-2 주조기 350 — 하역장·적재장(250, 구간 하나만 자동화)보다 비싸되 용광로(600)보다는 싸다.
        /// 주조기 혼자서는 아무것도 못 만든다(용광로가 있어야 값어치가 생긴다)는 점이 하역장·적재장이
        /// "수레 없이는 소용없다" 던 것과 같은 자리다.
        /// </summary>
        public const int CasterPrice = 350;

        /// <summary>
        /// 2d-2 조합기 500 — 주조기보다 비싸다(용광로 두 대가 붙어야 도는 더 까다로운 레시피라서다),
        /// 그렇다고 용광로 한 대 값(600)을 넘길 이유는 없다.
        /// </summary>
        public const int CombinerPrice = 500;

        /// <summary>
        /// B-2 평탄화 도구 500 (임시값 — "가격·밸런스 재조정은 나중에" 지시에 따라 새 상품이라 값이 필요해 잡았다). 소모하지 않는 도구라
        /// 한 번 사면 끝이고, 채우는 재료는 무료다. 곡괭이 가격표 사이에서 자리를 잡았다: 철 곡괭이(800) 아래, 나무 곡괭이(100)·수레(400)
        /// 위 — 광산 안에 설치물을 놓으려면 바닥을 고르게 해야 하므로 수레·상자(200)와 같은 "자동화의 첫 구매" 대열에 든다.
        /// 판매는 다른 장비와 같은 70%(350). 밸런스는 B-2 전체가 끝난 뒤 사용자가 본다.
        /// </summary>
        public const int FlattenerPrice = 500;

        /// <summary>
        /// 광산 입구 확장 2단계(ATV 크기) / 3단계(트럭 크기) 가격 — **임시값**이다 ("가격·밸런스 전체 재조정은 하지 않는다" 지시에 따라 새 상품이라 값이 필요해 잡았다).
        /// 근거는 진행 순서다: 입구를 넓혀야 차가 들어가므로 차를 사기 전후에 사는 투자로 읽혀야 한다 — 2단계 2,000 은 컨테이너(2,000)와 같은 자리(후반 자동화 라인의 종착지 값),
        /// 3단계 5,000 은 강철 곡괭이(4,000) 위·대형 추출기(6,000) 아래이면서 소형 트럭(6,000)보다 싸다(2,000 < 5,000 < 6,000).
        /// 한 번 사면 끝이고 되팔 수 없다 (지형을 판 것이라 인벤 아이템이 아니다). 앞 단계를 먼저 사야 다음 단계를 살 수 있다.
        /// </summary>
        public const int EntranceStage2Price = 2000;
        public const int EntranceStage3Price = 5000;

        /// <summary>입구 확장 단계(2~3)의 가격. 1단계(기본)나 범위 밖이면 0.</summary>
        public static int EntranceStagePrice(int stage)
        {
            switch (stage)
            {
                case 2: return EntranceStage2Price;
                case 3: return EntranceStage3Price;
                default: return 0;
            }
        }

        /// <summary>
        /// 차량 가격 — **임시값**이다 (밸런스 전체 재조정은 하지 않는다). ATV 2,500 / 소형 트럭 6,000 / 대형 트럭 12,000.
        /// 수레(400)·컨테이너(2,000)·드릴(20,000) 사이에서 칸 수(15 / 50 / 100)가 늘수록 비싸고, 입구 단계(2,000 / 5,000)와 한 묶음으로 읽히게 잡았다:
        /// ATV 는 2단계 입구와 같은 자리, 트럭은 3단계 입구 위. 재판매는 다른 장비와 같은 70%.
        /// </summary>
        public const int AtvPrice = 2500;
        public const int SmallTruckPrice = 6000;
        public const int LargeTruckPrice = 12000;

        public static int VehiclePrice(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.Atv: return AtvPrice;
                case VehicleKind.SmallTruck: return SmallTruckPrice;
                case VehicleKind.LargeTruck: return LargeTruckPrice;
                default: return 0;
            }
        }

        /// <summary>SPEC 7장 장비 판매가 = 구매가의 70%.</summary>
        public static int PickaxeResale(PickaxeTier tier) =>
            Mathf.FloorToInt(PickaxePrice(tier) * EquipmentResaleRate);

        public static string DisplayName(PickaxeTier tier)
        {
            switch (tier)
            {
                case PickaxeTier.Wood: return "나무 곡괭이";
                case PickaxeTier.Iron: return "철 곡괭이";
                case PickaxeTier.Steel: return "강철 곡괭이";
                case PickaxeTier.Drill: return "드릴";
                default: return "곡괭이";
            }
        }
    }
}
