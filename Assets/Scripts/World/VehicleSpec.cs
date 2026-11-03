using ProjectMine.Economy;
using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 차량 3종. 종류당 한 대뿐이다(수레처럼 "한 대"). 값은 세이브 값이다(<c>VehicleSave.kind</c>) — 바꾸지 마라.
    /// </summary>
    public enum VehicleKind
    {
        Atv = 0,
        SmallTruck = 1,
        LargeTruck = 2,
    }

    /// <summary>
    /// 차량의 **모든 수치의 단일 출처** (StorageSpec 과 같은 형). 치수·충돌 크기·성능·입구 요구 단계·이름·색이 여기 한 곳에만 있고,
    /// 모터·Vehicle·상점·세이브·스크린샷이 전부 이 표를 읽는다. 가격은 <see cref="PriceTable"/> 에 있고 <see cref="Price"/> 가 그대로 넘긴다.
    ///
    /// 수치는 설계 확정본 §1-2 표 그대로다 (밸런스가 아니라 **임시값**이다 — 가격·속도는 나중에 손맛으로 조절한다):
    /// <code>
    ///                      ATV    소형 트럭  대형 트럭
    ///   인벤 칸             15      50        100
    ///   명세 폭(자리표시자)  2.0     3.0       3.0       ← 사용자 명세. 차체 상자의 크기
    ///   충돌 유효 폭 E      1.70    2.55      2.55      ← 명세 폭 x 0.85. 굴·문을 고르는 보수적 설계 기준 (실제 통과 임계가 아니다 — 아래)
    ///   skinWidth          0.04    0.05      0.05
    ///   CC 반지름 r         0.81    1.225     1.225     ← E/2 - skin
    ///   CC 높이             1.70    2.55      2.55      ← E (>= 2r)
    ///   충돌 유효 높이       1.78    2.65      2.65      ← CC 높이 + 2 skin (이쪽도 보수적 설계 기준)
    ///   실제 통과 임계 폭    1.62    2.45      2.45      ← 2r. 스탠드인 CC 로 문 폭을 바꿔 잰 경계 (±0.05)
    ///   실제 통과 임계 높이  1.70    2.55      2.55      ← CC 높이. 〃
    ///   최대 속도 m/s       11      7         7
    ///   가속 m/s²           8       4         3
    ///   입구 요구 단계       2       3         3
    /// </code>
    ///
    /// **왜 충돌 몸체가 명세 폭의 85% 인가.** CharacterController 캡슐은 높이 >= 2r(월드 up 직립)이라 폭 3m 트럭은 지름 3m 의 구가 되는데,
    /// 드릴 한 줄 굴 단면 지름이 실측 약 3.0(반지름 1.50)이라 구조적으로 못 지난다 — "깊이 35 에서 지상까지 사람이 판 경사 갱도로 트럭을 몰고 올라온다" 가
    /// 성립하려면 충돌 몸체가 굴보다 충분히 작아야 한다. 곡괭이 굴(지름 1.44)은 어떤 차량도 못 지난다.
    /// 시각 자리표시자(명세 크기 상자)는 좁은 굴에서 벽을 0.15~0.25m 파고든 것처럼 보인다 — 실제 모델이 오면 충돌 형태도 다시 정한다.
    ///
    /// **E 는 "이보다 넓으면 반드시 지난다" 는 설계 기준이지 "이보다 좁으면 못 지난다" 는 임계가 아니다.** E = 2(r + skin) 는 캡슐이 벽에 *서는* 자리(r + skin)로 잰 폭인데,
    /// 틈을 지나는 데는 skin 이 안 든다(CharacterController 는 skin 만큼 겹쳐 지난다). 그래서 실제 임계는 폭 2r, 높이 CC 높이 — E·유효 높이보다 2·skin(0.08~0.10)씩 좁다
    /// (<see cref="PassThroughWidth"/> · <see cref="PassThroughHeight"/>, 경계 시험은 EntrancePassageTests). 입구 문과의 여유를 말할 땐 이쪽 임계로 다시 계산한 값을 쓴다
    /// (ATV 와 2단계 문 2.2 x 2.2: 폭 0.29/쪽 · 높이 0.50, 트럭과 3단계 문 3.0 x 3.5: 폭 0.275/쪽 · 높이 0.95 — E·유효 높이 기준이면 0.25/쪽 · 0.42, 0.225/쪽 · 0.85).
    /// </summary>
    public static class VehicleSpec
    {
        public const int KindCount = 3;

        // ── 인벤 칸 수 ──

        public const int AtvSlots = 15;
        public const int SmallTruckSlots = 50;
        public const int LargeTruckSlots = 100;

        public static int SlotCount(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return SmallTruckSlots;
                case VehicleKind.LargeTruck: return LargeTruckSlots;
                default: return AtvSlots;
            }
        }

        /// <summary>스택은 차량과 무관하게 칸당 100개다(<see cref="Inventory.StackSize"/>). 칸 수만 다르다.</summary>
        public static int Capacity(VehicleKind kind) => SlotCount(kind) * Inventory.StackSize;

        // ── 차체 치수 (시각 자리표시자 · 사용자 명세) ──

        /// <summary>명세 폭 (m). ATV 2, 트럭 3 은 사용자가 정했다.</summary>
        public static float BodyWidth(VehicleKind kind) => kind == VehicleKind.Atv ? 2.0f : 3.0f;

        /// <summary>차체 높이 (m). 트럭 3 은 사용자 명세, ATV 1.6 은 명세에 없어 내가 정했다 (낮은 사륜 바이크 느낌).</summary>
        public static float BodyHeight(VehicleKind kind) => kind == VehicleKind.Atv ? 1.6f : 3.0f;

        /// <summary>차체 길이 (m). 명세에 없다 — 정사각 발자국으로 둔다 (실제 모델이 오면 다시 정한다).</summary>
        public static float BodyLength(VehicleKind kind) => kind == VehicleKind.Atv ? 2.0f : 3.0f;

        public static Vector3 BodySize(VehicleKind kind) => new Vector3(BodyWidth(kind), BodyHeight(kind), BodyLength(kind));

        // ── 충돌 몸체 (CharacterController 직립 캡슐) ──

        /// <summary>충돌 유효 폭 / 명세 폭. 위 주석 참고.</summary>
        public const float CollisionWidthRatio = 0.85f;

        /// <summary>
        /// 충돌 유효 폭 E (m) = 2·(r + skin). 굴·문을 고를 때 쓰는 **보수적 설계 기준**이다 — 캡슐이 벽에 *서는* 자리(r + skin)에서 잰 폭이라 실제 통과 임계가 아니다.
        /// 실제로 틈을 지나는 데는 skin 이 안 든다(CharacterController 는 skin 만큼 겹쳐 지난다): 임계는 폭 <see cref="PassThroughWidth"/> (= 2r) 이다.
        /// 그래서 "문 &gt; E 면 반드시 지난다" 는 참이지만 "문 &lt; E 면 못 지난다" 는 거짓이다 (2r 와 E 사이 폭은 지난다). 경계 실측은 EntrancePassageTests.
        /// </summary>
        public static float EffectiveWidth(VehicleKind kind) => BodyWidth(kind) * CollisionWidthRatio;

        /// <summary>
        /// 실제로 지나는 문·굴의 최소 폭 (m) = 2r (skin 제외). 스탠드인 CharacterController 로 문 폭을 바꿔 가며 잰 임계다
        /// (이보다 0.05 좁으면 문틀에서 막히고 0.05 넓으면 지난다 — 실측: 정확히 2r 는 아직 막히고 +0.02 부터 지난다). <see cref="EffectiveWidth"/> 보다 2·skin 만큼 좁다.
        /// </summary>
        public static float PassThroughWidth(VehicleKind kind) => 2f * ControllerRadius(kind);

        /// <summary>
        /// 실제로 지나는 문·천장의 최소 높이 (m) = CC 높이 (skin 제외). 이보다 0.05 낮으면 문틀에서 막히고 0.05 높으면 지난다 (실측: 정확히 CC 높이는 아직 막히고 +0.02~0.03 부터 지난다).
        /// <see cref="EffectiveHeight"/> 보다 2·skin 만큼 낮다.
        /// </summary>
        public static float PassThroughHeight(VehicleKind kind) => ControllerHeight(kind);

        /// <summary>CharacterController.skinWidth (m).</summary>
        public static float SkinWidth(VehicleKind kind) => kind == VehicleKind.Atv ? 0.04f : 0.05f;

        /// <summary>CharacterController.radius (m) = E/2 - skin.</summary>
        public static float ControllerRadius(VehicleKind kind) => EffectiveWidth(kind) * 0.5f - SkinWidth(kind);

        /// <summary>CharacterController.height (m) = E. 캡슐은 높이가 지름(2r)보다 작을 수 없는데 E = 2r + 2 skin 이라 늘 넘는다.</summary>
        public static float ControllerHeight(VehicleKind kind) => EffectiveWidth(kind);

        /// <summary>
        /// 충돌 유효 높이 (m) = CC 높이 + 2 skin. 천장·문 높이를 고를 때 쓰는 **보수적 설계 기준**이다 (<see cref="EffectiveWidth"/> 와 같은 사정) —
        /// 실제 통과 임계는 <see cref="PassThroughHeight"/> (= CC 높이) 다.
        /// </summary>
        public static float EffectiveHeight(VehicleKind kind) => ControllerHeight(kind) + 2f * SkinWidth(kind);

        // ── 성능 ──

        /// <summary>최대 속도 (m/s). 걷기 4.5 / 달리기 7.5 / 수레 6 — ATV "빠름" 11 은 달리기보다 확실히 빨라야 구분되고, 트럭 "중간" 7 은 수레와 달리기 사이다.</summary>
        public static float MaxSpeed(VehicleKind kind) => kind == VehicleKind.Atv ? 11f : 7f;

        /// <summary>가속 (m/s²).</summary>
        public static float Acceleration(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return 4f;
                case VehicleKind.LargeTruck: return 3f;
                default: return 8f;
            }
        }

        /// <summary>후진 최대 속도 / 최대 속도.</summary>
        public const float ReverseSpeedRatio = 0.4f;

        public static float MaxReverseSpeed(VehicleKind kind) => MaxSpeed(kind) * ReverseSpeedRatio;

        /// <summary>최대 선회 속도 (°/s).</summary>
        public static float TurnRate(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return 80f;
                case VehicleKind.LargeTruck: return 70f;
                default: return 150f;
            }
        }

        /// <summary>
        /// 오를 수 있는 최대 경사각 (°) = CharacterController.slopeLimit. 입구 경사로 29.05°를 반드시 오르고, 걷기 실측 한계 35.1°보다 위에 여유를 두되,
        /// 직선 갱도 깊이 35 를 광산 폭(64m) 안에서 오르려면 35.5° 이상이 필요하다는 계산 때문에 40°(수평 41.7m)로 잡는다. 45° 이상은 "가파르다" 로 못 오른다.
        /// </summary>
        public const float MaxSlopeDegrees = 40f;

        /// <summary>넘는 턱 높이 상한 (m) = CharacterController.stepOffset 의 최댓값. 낮은 굴에서는 머리 위 여유가 이보다 작아 실제 값이 줄어든다.</summary>
        public const float MaxStepHeight = 1.0f;

        /// <summary>
        /// 턱 올라서기 걸음(막힌 뒤 한 번 더 미는 재시도)에서만 CharacterController.slopeLimit 을 이 각도(°)까지 푸는 값 (0 = 끔). **차량 종류와 무관한 한 값이다.**
        /// 사람이 드릴로 판 굴 바닥은 반지름 1.6 구를 1.5m 간격으로 이어 판 구 모양 홈이라, 홈 사이 능선에 굵은 캡슐이 걸치면 접촉 법선이 바닥 경사(37°)보다 훨씬 가파르다 —
        /// 실측: 트럭(반지름 1.225)이 54~63° 능선에 걸려 이 값을 끄면 깊이 35 갱도를 어느 자리에서도 못 올라온다. 풀되, **받아들이는 기준은 접촉 법선이 아니라 발자국 규모의 평균 경사**다
        /// (<c>VehicleMotor.LandingWalkable</c>: 앞뒤 ±1.5m 지면 높이의 최소제곱 기울기 ≤ 보증 40° + 허용 3°, 가파른 구간이 끊기지 않고 이어 오른 높이 ≤ 넘는 턱 한계 1.0m) —
        /// 홈 능선은 평균이 40° 안이면 넘고, 45° 이상 평면이나 지표 직굴 입구 림(0.75m 수평에 1.32m 상승)은 종류 불문 되돌려진다. 설계 한계(40° · 1.0m 턱)를 넘는 것을 새로 허용하지 않는다.
        /// (예전엔 트럭 70° / ATV 0° 로 갈렸고 착지는 접촉 법선 3레이로 봤다 — 트럭만 림을 넘고 37.5° 이상 굴에서 영구 정지했다.)
        /// </summary>
        public const float RidgeAssistSlopeDegrees = 70f;

        // ── 탑승 ──

        /// <summary>운전석 눈높이 (발 기준, m).</summary>
        public static float EyeHeight(VehicleKind kind) => kind == VehicleKind.Atv ? 1.5f : 2.2f;

        // ── 입구 ──

        /// <summary>
        /// 이 차량이 광산 입구를 지나가려면 필요한 확장 단계 (<see cref="EntranceStages"/>). ATV 는 2단계, 트럭은 3단계.
        /// **테스트 전용 명세 값이다 — 게임 코드 어디서도 읽지 않는다.** 입구 통과 여부는 문 단면(<see cref="EntranceStages.DoorWidth"/> · <see cref="EntranceStages.DoorHeight"/>)과 충돌 몸체의
        /// 지오메트리가 정한다(이 값을 바꿔도 통과/불통은 안 변한다). 설치 판정(<c>VehicleYard.CanInstall</c>)도 이 값을 안 본다 — 입구 단계와 Q 설치의 관계는 사용자 결정 사안이다.
        /// 이 값은 "이 차량이 지나는 가장 낮은 단계 문" 을 읽기 좋게 적어 둔 표이고, EditMode VehicleSpecTests 가 문 크기와 맞는지 확인한다(틀리면 거기서 깨진다).
        /// </summary>
        public static int RequiredEntranceStage(VehicleKind kind) => kind == VehicleKind.Atv ? 2 : 3;

        // ── 이름 · 색 · 가격 ──

        public static string DisplayName(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return "소형 트럭";
                case VehicleKind.LargeTruck: return "대형 트럭";
                default: return "ATV";
            }
        }

        /// <summary>칸에 찍을 약자 (<c>ItemDatabase.ShortName</c> 이 아이콘 노릇을 하는 것과 같은 자리).</summary>
        public static string ShortName(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return "소트럭";
                case VehicleKind.LargeTruck: return "대트럭";
                default: return "ATV";
            }
        }

        /// <summary>
        /// 몸통 색. ATV 초록 / 소형 트럭 주황 / 대형 트럭 짙은 빨강 — 상자 갈색·금고 강철색·컨테이너 붉은 갈색, 판매기 초록과는 크기·모양이 달라 헷갈리지 않는다.
        /// 게임(GameBootstrap)과 배치모드 스크린샷(MineValidation)이 같은 값을 쓰도록 여기 한 곳에만 둔다.
        /// </summary>
        public static Color BodyColor(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return new Color(0.92f, 0.55f, 0.14f);
                case VehicleKind.LargeTruck: return new Color(0.55f, 0.10f, 0.09f);
                default: return new Color(0.28f, 0.58f, 0.26f);
            }
        }

        public static int Price(VehicleKind kind) => PriceTable.VehiclePrice(kind);

        /// <summary>범위 밖 값(깨진 세이브 등)이면 false.</summary>
        public static bool IsValid(int kind) => kind >= (int)VehicleKind.Atv && kind <= (int)VehicleKind.LargeTruck;
    }
}
