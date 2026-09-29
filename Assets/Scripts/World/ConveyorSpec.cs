using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 컨베이어 종류. byte 로 고정한다 — 세이브에 그대로 들어가고 ItemType(ConveyorStraight + 값)으로도 쓰인다.
    ///
    /// 방향(Facing)과 종류(Kind)를 갈라 둔 이유: 좌회전 벨트를 네 방향으로 따로 두면 종류가 24개가 된다.
    /// 종류는 "어디서 받아 어디로 보내는가" 의 모양만 정하고, 절대 방향은 Facing 이 정한다.
    /// </summary>
    public enum ConveyorKind : byte
    {
        Straight = 0,   // 직진
        TurnLeft = 1,   // 좌측
        TurnRight = 2,  // 우측
        Vertical = 3,   // 수직 (올림/내림은 설치할 때 시선으로 정한다)
        Merge = 4,      // 병합 — 뒤/좌/우에서 받아 앞으로
        Split = 5,      // 분산 — 앞/좌/우로 균등 분배
        PrecisionLeft = 6,   // 정밀좌 (2d-1) — 지정 광종만 좌로, 나머지는 앞
        PrecisionRight = 7,  // 정밀우 (2d-1) — 지정 광종만 우로, 나머지는 앞
    }

    /// <summary>
    /// 4방위. Unity 좌표에서 +Z 가 북, +X 가 동이다.
    /// 값 순서가 시계방향(N→E→S→W)이라 좌/우 회전이 ±1 로 끝난다.
    /// </summary>
    public enum Facing : byte
    {
        North = 0,
        East = 1,
        South = 2,
        West = 3,
    }

    public static class FacingExtensions
    {
        static readonly Vector3Int[] Deltas =
        {
            new Vector3Int(0, 0, 1),    // North
            new Vector3Int(1, 0, 0),    // East
            new Vector3Int(0, 0, -1),   // South
            new Vector3Int(-1, 0, 0),   // West
        };

        static readonly string[] Names = { "북", "동", "남", "서" };

        public static Vector3Int Delta(this Facing f) => Deltas[(int)f & 3];

        /// <summary>시계방향 90도. 북을 보고 오른쪽으로 돌면 동이다.</summary>
        public static Facing Right(this Facing f) => (Facing)(((int)f + 1) & 3);

        public static Facing Left(this Facing f) => (Facing)(((int)f + 3) & 3);

        public static Facing Opposite(this Facing f) => (Facing)(((int)f + 2) & 3);

        public static string DisplayName(this Facing f) => Names[(int)f & 3];

        /// <summary>플레이어의 yaw(도)를 가장 가까운 4방위로 스냅한다. yaw 0 = 북(+Z).</summary>
        public static Facing FromYaw(float yawDegrees)
        {
            int q = Mathf.RoundToInt(yawDegrees / 90f);
            return (Facing)(((q % 4) + 4) % 4);
        }

        /// <summary>렌더링용 회전. 진행축이 +Z 인 메쉬를 이 방향으로 돌린다.</summary>
        public static Quaternion Rotation(this Facing f) => Quaternion.Euler(0f, (int)f * 90f, 0f);
    }

    /// <summary>
    /// 컨베이어 등급표. 속도·가격·연결 규칙만 담는 순수 데이터라 MonoBehaviour 가 아니다.
    ///
    /// **Facing 은 "나가는 방향" 이다.** 들어오는 방향이 아니다.
    /// 그래야 걸어가면서 까는 조작이 자연스럽다 — 플레이어가 바라보는 쪽이 곧 물건이 가는 쪽이다.
    /// 모퉁이도 이 규약 덕분에 저절로 맞는다: 동쪽으로 걷다가 북쪽으로 몸을 돌려 좌측 벨트를 놓으면
    /// facing=북, 입력 칸 = 서쪽(= 방금 지나온 칸)이 되어 앞 벨트와 그대로 이어진다.
    ///
    /// **받는 쪽이 방향을 따진다.** 미는 쪽만 보면 직진·좌측·우측·병합이 전부 같은 물건이 된다
    /// (아무 이웃이나 빈 칸이면 받아 주므로). 그래서 Inputs 로 "이 칸이 받아 주는 이웃" 을 못 박는다.
    /// 덕분에 마주 본 두 직진 벨트가 아이템을 무한 왕복시키는 일도 구조적으로 사라진다 —
    /// 서로 상대의 입력 칸이 아니기 때문이다.
    ///
    /// **처리량이 왜 초당 2개인가.**
    /// 기준은 "컨베이어 하나가 추출기 여러 대를 감당해야 자동화의 의미가 있다" 이다.
    /// 대형 추출기가 초당 0.1개를 내므로 초당 2개면 **대형 20대분**이다.
    /// 한 라인에 광맥 20개를 물릴 일은 없으므로 2b 에서 벨트는 병목이 되지 않는다 —
    /// 그래야 플레이어가 "벨트가 느려서 막혔나" 를 의심하지 않고 라인 설계에만 집중한다.
    ///
    /// **왜 칸당 1개인가.** 한 칸에 여러 개를 실으면 칸마다 큐를 들고 위치를 각각 굴려야 한다.
    /// 칸당 1개면 상태가 (아이템 1개, 진행도 1개)로 끝나서 배열 두 개로 전부 표현된다.
    /// 초당 2개는 곧 "1m 를 0.5초에 지난다" 라 눈으로 흐름이 보이는 속도이기도 하다.
    /// </summary>
    public static class ConveyorSpec
    {
        /// <summary>초당 옮기는 개수 = 초당 지나는 칸 수. 전 종류가 같다.</summary>
        public const float ItemsPerSecond = 2f;

        /// <summary>한 칸을 지나는 데 걸리는 초.</summary>
        public const float SecondsPerCell = 1f / ItemsPerSecond;

        /// <summary>한 칸에 실을 수 있는 개수.</summary>
        public const int ItemsPerCell = 1;

        /// <summary>출력·입력 방향의 최대 개수(분산 3, 병합 3). 배열을 한 번만 잡으려고 상수로 둔다.</summary>
        public const int MaxPorts = 3;

        /// <summary>대형 추출기 몇 대분인가. 근거 문구와 테스트가 같은 식을 쓴다.</summary>
        public static float LargeExtractorsPerLine =>
            ItemsPerSecond / ExtractorSpec.ItemsPerSecond(ExtractorTier.Large);

        public static readonly ConveyorKind[] AllKinds =
        {
            ConveyorKind.Straight, ConveyorKind.TurnLeft, ConveyorKind.TurnRight,
            ConveyorKind.Vertical, ConveyorKind.Merge, ConveyorKind.Split,
            ConveyorKind.PrecisionLeft, ConveyorKind.PrecisionRight,
        };

        public static string DisplayName(ConveyorKind kind)
        {
            switch (kind)
            {
                case ConveyorKind.Straight: return "직진 컨베이어";
                case ConveyorKind.TurnLeft: return "좌측 컨베이어";
                case ConveyorKind.TurnRight: return "우측 컨베이어";
                case ConveyorKind.Vertical: return "수직 컨베이어";
                case ConveyorKind.Merge: return "병합 컨베이어";
                case ConveyorKind.Split: return "분산 컨베이어";
                case ConveyorKind.PrecisionLeft: return "정밀 컨베이어 (좌)";
                case ConveyorKind.PrecisionRight: return "정밀 컨베이어 (우)";
                default: return "컨베이어";
            }
        }

        /// <summary>
        /// 개당 가격.
        ///
        /// **직진이 압도적 다수라 가장 싸야 한다.** 라인 하나에 직진 수십 개 + 특수 부품 한두 개다.
        /// 직진 10 이면 30칸 라인이 300 — 휴대용 추출기 한 대 값이고, 깊이 20 손 채굴 26초분이다.
        /// 특수 부품은 개수가 적으므로 비싸도 총액에 거의 영향이 없다.
        /// 곡선(15) &lt; 수직(30) &lt; 분기(40) &lt; 정밀(60) 는 해결해 주는 문제의 크기 순이다 —
        /// 곡선은 돌아가면 되고, 수직은 굴착으로 못 넘는 높이를 넘겨 주고, 분기(병합·분산)는 라인 구조를 바꾸고,
        /// **정밀(2d-1)은 분산보다 더 큰 문제를 푼다** — 아무 가지로나 보내는 게 아니라 아이템 종류를 보고 갈라서
        /// 여러 광종이 섞인 라인을 자동으로 분류한다. 분산(40) 위에 확실한 간격을 두어 60으로 잡았다.
        /// </summary>
        public static int Price(ConveyorKind kind)
        {
            switch (kind)
            {
                case ConveyorKind.Straight: return 10;
                case ConveyorKind.TurnLeft: return 15;
                case ConveyorKind.TurnRight: return 15;
                case ConveyorKind.Vertical: return 30;
                case ConveyorKind.Merge: return 40;
                case ConveyorKind.Split: return 40;
                case ConveyorKind.PrecisionLeft: return 60;
                case ConveyorKind.PrecisionRight: return 60;
                default: return 0;
            }
        }

        /// <summary>
        /// 이 칸이 아이템을 내보낼 이웃 칸들. 배열 순서가 곧 분산의 라운드로빈 순서다.
        /// 수직은 위/아래로 나가므로 <paramref name="up"/> 이 방향을 정한다.
        ///
        /// **정밀좌·정밀우는 지금 실려 있는 아이템(<paramref name="carried"/>)과 지정 광종
        /// (<paramref name="filter"/>)에 따라 포트가 단 하나로 정해진다** — 분산처럼 "여러 후보 중
        /// 되는 곳" 이 아니라 "이 아이템이 갈 곳은 정확히 여기 하나" 다. 그래서 호출부(TryHandOff)의
        /// 라운드로빈 루프가 그대로 돌아도 대체 경로 없이 그 한 곳만 시도하고, PointsAt 도 "지금 이
        /// 아이템이 정말 그쪽으로 가는가" 를 정확히 답한다 — 병합이 갈라지는 쪽에 붙어 아직 안 나가는
        /// 다른 아이템을 잘못 당겨가는 일이 이걸로 막힌다.
        /// </summary>
        public static void Outputs(ConveyorKind kind, Facing facing, Vector3Int cell, bool up,
                                   ItemType carried, ItemType filter,
                                   Vector3Int[] into, out int count)
        {
            switch (kind)
            {
                case ConveyorKind.Straight:
                case ConveyorKind.TurnLeft:
                case ConveyorKind.TurnRight:
                case ConveyorKind.Merge:
                    into[0] = cell + facing.Delta(); count = 1; break;

                case ConveyorKind.Vertical:
                    into[0] = cell + (up ? Vector3Int.up : Vector3Int.down); count = 1; break;

                case ConveyorKind.Split:
                    into[0] = cell + facing.Delta();
                    into[1] = cell + facing.Left().Delta();
                    into[2] = cell + facing.Right().Delta();
                    count = 3; break;

                case ConveyorKind.PrecisionLeft:
                case ConveyorKind.PrecisionRight:
                {
                    bool toSide = carried != ItemType.None && carried == filter;
                    Facing side = kind == ConveyorKind.PrecisionLeft ? facing.Left() : facing.Right();
                    into[0] = cell + (toSide ? side.Delta() : facing.Delta());
                    count = 1;
                    break;
                }

                default:
                    count = 0; break;
            }
        }

        /// <summary>
        /// 이 칸이 **받아 주는** 이웃 칸들. 여기에 없는 칸에서 밀어넣으면 거부한다.
        ///
        /// 위/아래 칸은 여기 넣지 않는다 — 수직 벨트가 미는 경우는 종류와 무관하게 항상 받아 주므로
        /// (Accepts 에서 따로 처리) 종류별 표에 넣으면 오히려 규칙이 두 벌이 된다.
        ///
        /// 좌측 벨트의 입력이 왜 facing.Left() 쪽인가: 동쪽으로 오던 아이템이 왼쪽으로 꺾여 북으로 나가면
        /// facing 은 북이고 아이템은 서쪽 칸에서 온 것이다. 북의 왼쪽이 서다.
        /// </summary>
        public static void Inputs(ConveyorKind kind, Facing facing, Vector3Int cell,
                                  Vector3Int[] into, out int count)
        {
            switch (kind)
            {
                case ConveyorKind.Straight:
                case ConveyorKind.Split:
                case ConveyorKind.Vertical:
                case ConveyorKind.PrecisionLeft:
                case ConveyorKind.PrecisionRight:
                    into[0] = cell - facing.Delta(); count = 1; break;

                case ConveyorKind.TurnLeft:
                    into[0] = cell + facing.Left().Delta(); count = 1; break;

                case ConveyorKind.TurnRight:
                    into[0] = cell + facing.Right().Delta(); count = 1; break;

                case ConveyorKind.Merge:
                    into[0] = cell - facing.Delta();
                    into[1] = cell + facing.Left().Delta();
                    into[2] = cell + facing.Right().Delta();
                    count = 3; break;

                default:
                    count = 0; break;
            }
        }
    }

    /// <summary>
    /// 컨베이어 칸이 살 수 있는 좌표 범위.
    ///
    /// **WorldSettings.InBounds 를 쓰면 안 된다.** 복셀은 y ∈ [WorldSettings.MinY, 0) 이지만 벨트는 블록 **위** 칸에 산다.
    /// 광산 상단면(블록 y=-1) 위에 서면 발밑 칸이 y=0 인데, 그건 복셀 기준으로는 월드 밖이다.
    /// 그대로 InBounds 로 걸러 버리면 광산 지표면 64x64 전체에서 설치가 조용히 무반응이 된다.
    /// </summary>
    public static class ConveyorSettings
    {
        public const int MinCellY = Voxel.WorldSettings.MinY;      // 2e-1: -64 (WorldSettings.Depth 를 그대로 따라간다)
        public const int MaxCellY = 0;                              // 포함. 지표면 층.

        public static bool InBounds(Vector3Int c) =>
            c.x >= 0 && c.x < Voxel.WorldSettings.SizeX &&
            c.z >= 0 && c.z < Voxel.WorldSettings.SizeZ &&
            c.y >= MinCellY && c.y <= MaxCellY;

        /// <summary>지상 프리미티브 지면 위(x &lt; 0)도 포함한 넓은 판정. 광산 발자국 밖은 y=0 만 허용한다.</summary>
        public static bool InBoundsWithSurface(Vector3Int c) =>
            InBounds(c) || (c.y == MaxCellY && SurfaceWorld.IsGroundCell(c));

        /// <summary>월드 좌표 → 발밑 칸. 프레임 없이도 단언할 수 있게 여기 둔다.</summary>
        public static Vector3Int CellOf(Vector3 position) => new Vector3Int(
            Mathf.FloorToInt(position.x), Mathf.FloorToInt(position.y), Mathf.FloorToInt(position.z));

        /// <summary>벨트 판의 두께. 렌더 높이와 아이템 높이가 이 값을 공유한다.</summary>
        public const float Thickness = 0.08f;
    }
}
