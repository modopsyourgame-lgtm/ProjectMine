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

        /// <summary>촘촘하게 판 곡괭이 굴 실측 폭 1.536m보다 6.4cm 큰 업무용 ATV의 차체 한도 (m).</summary>
        public const float AtvBodySize = 1.60f;

        /// <summary>차체 치수는 시각 모델의 한도와 충돌 캡슐에 공통 적용한다.</summary>
        public static float BodyWidth(VehicleKind kind) => kind == VehicleKind.Atv ? AtvBodySize : 2.5f;

        // 직립 캡슐의 높이는 지름 이상이다. ATV는 지름과 같은 높이를 쓴다.
        public static float BodyHeight(VehicleKind kind) => kind == VehicleKind.Atv ? BodyWidth(kind) : 3.0f;

        public static float BodyLength(VehicleKind kind) => BodyWidth(kind);

        public static Vector3 BodySize(VehicleKind kind) => new Vector3(BodyWidth(kind), BodyHeight(kind), BodyLength(kind));

        public static float SkinWidth(VehicleKind kind) => kind == VehicleKind.Atv ? 0.04f : 0.05f;
        public static float ControllerRadius(VehicleKind kind) => BodyWidth(kind) * 0.5f;
        public static float ControllerHeight(VehicleKind kind) => BodyHeight(kind);

        // 문의 통과 임계는 캡슐 치수다. 설치물 거리와 지형 보호에는 스킨 여유를 더한다.
        public static float PassThroughWidth(VehicleKind kind) => BodyWidth(kind);
        public static float PassThroughHeight(VehicleKind kind) => BodyHeight(kind);
        public static float EffectiveWidth(VehicleKind kind) => BodyWidth(kind) + 2f * SkinWidth(kind);
        public static float EffectiveHeight(VehicleKind kind) => BodyHeight(kind) + 2f * SkinWidth(kind);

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

        /// <summary>출발 조향의 목표 각속도 비율과 최대 목표에 도달하는 주행 속도 (m/s).</summary>
        public const float LowSpeedTurnFraction = 0.42f;
        public const float FullTurnSpeed = 1.5f;

        public static float TurnAcceleration(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return 360f;
                case VehicleKind.LargeTruck: return 240f;
                default: return 800f;
            }
        }

        public static float TurnDeceleration(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return 560f;
                case VehicleKind.LargeTruck: return 360f;
                default: return 1080f;
            }
        }

        /// <summary>경사 기울기에 더하는 시각 피치(x)·롤(y)의 최대 절댓값 (도).</summary>
        public static Vector2 BodyLeanLimits(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return new Vector2(3f, 5f);
                case VehicleKind.LargeTruck: return new Vector2(3.5f, 6f);
                default: return new Vector2(2.5f, 4f);
            }
        }

        /// <summary>시각 차체 스프링의 고유 각주파수 (rad/s).</summary>
        public static float BodyLeanFrequency(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return 12f;
                case VehicleKind.LargeTruck: return 10f;
                default: return 14f;
            }
        }

        public const float BodyLeanDampingRatio = 0.65f;
        public const float BodyLeanTargetFraction = 0.9f;
        public const float BodyLeanLateralFull = 8f;

        /// <summary>
        /// 보증하는 경사각 (°). 한 줄 ATV·두 줄 트럭 갱도의 명목 각도 45°에 삼각형 법선 오차를 더해 CC와 착지 검사에 적용한다.
        /// </summary>
        public const float MaxSlopeDegrees = 45f;
        public const float ClimbToleranceDegrees = 3f;

        /// <summary>단이 져 있는 일반 턱의 높이 상한 (m).</summary>
        public const float MaxStepHeight = 1.0f;

        /// <summary>지표 직굴 림처럼 경사진 면이 이어지는 턱의 상승 한계와 최소 수평 길이 (m).</summary>
        public const float MaxInclinedStepHeight = 1.4f;
        public const float MinInclinedStepRun = 0.75f;
        public const float UphillSpeedFraction = 0.60f;
        public const float UphillPathSpeedFraction = 0.98f;
        public const float CrossSlopeDegrees = 22f;
        public const float CrossSlopeSlideSpeed = 1.5f;
        public const float MaxBodyRollDegrees = 12f;
        public const float RidgeAssistProgressFraction = 0.65f;
        public const float RidgeAssistSpeedFraction = 0.76f;
        public const float RidgeSpeedLossPerAcceleration = 2f;

        /// <summary>턱 윗면 후보 각도 (°). 굴 바닥의 가파른 모서리를 단의 윗면으로 읽지 않는다.</summary>
        public const float LedgeTopMaxSlopeDegrees = 43f;

        /// <summary>
        /// 턱 올라서기 걸음에서만 허용하는 국부 접촉 각도 (°). 드릴 홈 사이 능선의 순간 각도가 54~66°까지 튈 수 있어
        /// 완만한 구간의 주행을 이어 주되, 착지는 발자국 규모의 평균 경사와 연속 상승 높이로 검증한다.
        /// </summary>
        public const float RidgeAssistSlopeDegrees = 70f;

        // ── 탑승 ──

        /// <summary>3인칭 추적 카메라가 바라보는 높이 (차량 발 기준, m).</summary>
        public static float EyeHeight(VehicleKind kind) => kind == VehicleKind.Atv ? 1.5f : 2.2f;

        public const float DriverStandingHeight = 1.77f;

        /// <summary>앉은 광부의 엉덩이가 닿는 지점 (차량 발 기준, m).</summary>
        public static Vector3 DriverSeat(VehicleKind kind) => kind switch
        {
            VehicleKind.SmallTruck => new Vector3(0.25f, 1.60f, 0.30f),
            VehicleKind.LargeTruck => new Vector3(-0.30f, 1.62f, 1.16f),
            _ => new Vector3(0f, 1.11f, -0.25f),
        };

        public const float AtvCameraDistance = 4.5f;
        public const float CameraWheelStep = 0.5f;

        /// <summary>최소·기본·최대 카메라 거리 (m).</summary>
        public static (float Min, float Default, float Max) CameraDistances(VehicleKind kind)
        {
            switch (kind)
            {
                case VehicleKind.SmallTruck: return (3f, 5f, 8f);
                case VehicleKind.LargeTruck: return (3.5f, 5.5f, 9f);
                default: return (2.5f, AtvCameraDistance, 7f);
            }
        }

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
