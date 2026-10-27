using ProjectMine.Economy;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 광산 입구 확장 단계 표 — **단계 값의 단일 출처** (이름·문 크기·파는 상자·가격). EntranceExpander·상점·세이브·스크린샷·테스트가 전부 여기를 읽는다.
    ///
    /// 입구는 착지 끝 벽(x=15 평면)에 뚫는 직사각 단면 갱도(문)다 — 트렌치(폭 3.0m, 레일 3차선)는 건드리지 않는다:
    /// <code>
    ///   단계  이름     문 폭 x 높이   파는 구간 (x)      가격
    ///    1   사람 크기   (문 없음)      —                  — (기본: 사람은 직접 판 굴로 들어간다)
    ///    2   ATV        2.2 x 2.2     14.5 → 18.5       2,000
    ///    3   트럭        3.0 x 3.5     14.5 → 18.5       5,000
    /// </code>
    /// 문 단면의 중심 z 는 트렌치 중심(31.5), 바닥은 착지면과 같은 정수 평면 y=-5 (<see cref="PlacementGround.FlatTolerance"/> 안이라 바닥에 설치물을 바로 놓을 수 있다).
    /// 파기는 x 14.5 부터 시작해 착지 공기와 겹쳐 끝 벽을 확실히 연다. 깊이 18.5 는 이 시드의 자연 광맥 (19,-4,31) 과 0.5m 이상 띄우려는 값이다.
    /// 3단계 상자는 2단계 상자를 포함한다 (폭·높이가 더 크고 x 구간이 같다) — 2단계를 건너뛰고 3단계만 파도 같은 모양이 나온다.
    ///
    /// **"1단계에서 ATV·트럭이 못 들어간다" 의 뜻:** 문(x=15 평면의 열린 단면)이 없어 차량이 광산 안으로 못 들어간다.
    /// 알려진 구멍: 플레이어가 드릴로 광산 윗면이나 벽 어디든 직접 굴을 파면 단계와 무관하게 차량이 들어갈 수 있다 — 입구는 "공식 통로" 지 유일한 관문이 아니다.
    /// </summary>
    public static class EntranceStages
    {
        /// <summary>첫 단계(기본 상태) / 마지막 단계.</summary>
        public const int First = 1;
        public const int Last = 3;

        /// <summary>문 단면 중심 z = 트렌치 중심 (SurfaceWorld.TrenchMinZ ~ TrenchMaxZ+1 의 한가운데 = 31.5).</summary>
        public const float CenterZ = (SurfaceWorld.TrenchMinZ + SurfaceWorld.TrenchMaxZ + 1) * 0.5f;

        /// <summary>문 바닥 y = 착지면 (-SurfaceWorld.TrenchDepth = -5).</summary>
        public const float FloorY = -SurfaceWorld.TrenchDepth;

        /// <summary>파는 구간 x. 끝 벽(x=15)보다 0.5m 앞에서 시작해 착지 공기와 겹친다.</summary>
        public const float DigStartX = 14.5f;
        public const float DigEndX = 18.5f;

        /// <summary>1(기본)~3 사이인가.</summary>
        public static bool IsValid(int stage) => stage >= First && stage <= Last;

        /// <summary>구매로 만들 수 있는 단계인가 (2~3). 1단계는 처음부터 갖고 있다.</summary>
        public static bool IsExpandable(int stage) => stage > First && stage <= Last;

        public static string Name(int stage)
        {
            switch (stage)
            {
                case 2: return "ATV 크기";
                case 3: return "트럭 크기";
                default: return "사람 크기";
            }
        }

        /// <summary>문 폭 (m, z 방향). 1단계는 문이 없어 0.</summary>
        public static float DoorWidth(int stage)
        {
            switch (stage)
            {
                case 2: return 2.2f;
                case 3: return 3.0f;
                default: return 0f;
            }
        }

        /// <summary>문 높이 (m, 바닥 <see cref="FloorY"/> 에서 위로). 1단계는 문이 없어 0.</summary>
        public static float DoorHeight(int stage)
        {
            switch (stage)
            {
                case 2: return 2.2f;
                case 3: return 3.5f;
                default: return 0f;
            }
        }

        public static bool HasDoor(int stage) => stage > First && stage <= Last;

        /// <summary>구매 가격 (임시값, <see cref="PriceTable"/>). 1단계는 0.</summary>
        public static int Price(int stage) => PriceTable.EntranceStagePrice(stage);

        /// <summary>문 단면 상자의 최소·최대 모서리 (월드 좌표). 문이 없는 단계는 크기 0 인 상자다.</summary>
        public static Bounds DigBounds(int stage)
        {
            float w = DoorWidth(stage), h = DoorHeight(stage);
            var min = new Vector3(DigStartX, FloorY, CenterZ - w * 0.5f);
            var max = new Vector3(DigEndX, FloorY + h, CenterZ + w * 0.5f);
            var b = new Bounds();
            b.SetMinMax(min, max);
            return b;
        }

        /// <summary>
        /// 단계 상자의 부호 있는 거리 (m, 안쪽이 음수). <c>TerrainGenerator.EntranceSignedDistance</c> 와 같은 방식 — 면마다의 거리 중 최댓값이라
        /// 면은 어느 위치든 정수에 가까운 평면에 정확히 선다 (선형 SDF). 문이 없는 단계는 +무한대(아무것도 안 판다).
        /// </summary>
        public static float SignedDistance(int stage, float x, float y, float z)
        {
            if (!HasDoor(stage)) return float.PositiveInfinity;
            return SignedDistance(DoorWidth(stage), DoorHeight(stage), x, y, z);
        }

        /// <summary>
        /// 임의 폭 x 높이 문 상자(중심 z = <see cref="CenterZ"/>, 바닥 <see cref="FloorY"/>, x 구간 <see cref="DigStartX"/>~<see cref="DigEndX"/>)의 부호 있는 거리.
        /// 단계 문(<see cref="SignedDistance(int,float,float,float)"/>)이 이 식을 그대로 쓴다 — 통과 임계를 재는 테스트가 문 치수만 바꿔 같은 모양의 문을 파는 용도로도 쓴다.
        /// </summary>
        public static float SignedDistance(float doorWidth, float doorHeight, float x, float y, float z)
        {
            float hw = doorWidth * 0.5f;
            float top = FloorY + doorHeight;
            float sdx = Mathf.Max(DigStartX - x, x - DigEndX);
            float sdz = Mathf.Abs(z - CenterZ) - hw;
            float sdy = Mathf.Max(FloorY - y, y - top);
            return Mathf.Max(Mathf.Max(sdx, sdz), sdy);
        }
    }
}
