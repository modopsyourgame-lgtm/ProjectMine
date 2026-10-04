using UnityEngine;

namespace ProjectMine.Voxel
{
    /// <summary>
    /// **조준 칸 — 조준선이 맞힌 점·법선에서 설치·평탄화가 겨누는 1m 정수 칸을 구하는 순수 함수 하나** (B-2).
    ///
    /// 옛 코드는 레이캐스트가 칸을 두 개 내고(<c>VoxelHit.Block</c> = 맞은 점 안쪽 칸, <c>VoxelHit.BlockNormal</c> = 법선의 지배 축) 미너가
    /// <c>PlacementCell = TargetBlock + TargetNormal</c> 로 합쳤다. 이 함수가 그 합을 점·법선만으로 대신한다(옛 필드는 호환 층이라 B-2 끝에 지운다):
    ///
    /// <code>
    ///   axis = DominantAxis(normal)                              // 법선에서 절댓값이 가장 큰 축 하나, ±1 (동률은 y → x → z 순)
    ///   cell = floor(point - axis * 0.25) + axis                 // 점에서 면 안쪽으로 0.25m 물러선 칸의 면 바깥 이웃
    /// </code>
    ///
    /// **옛 공식과 비트 단위로 같다** — 설계 문서 §5 의 첫 초안(바닥 쪽 <c>floor(p.y+0.5)</c>, 수평 <c>floor(p+n·0.25)</c>, 경계 |n.y|=0.5)은
    /// 옛 칸과 어긋나는 조준이 있어(PlayMode <c>AimCellEquivalenceTests</c> 가 그 수를 센다) 버렸다. 옛 쪽이 정답인 이유:
    ///
    ///  - **바닥 칸의 y 경계가 정수+0.25 다.** 표면이 칸 바닥 평면 y0 에서 0.25m 넘게 솟으면 그 칸의 아래층 표본(L0 = y0+0.25)이 고체가 되어
    ///    <see cref="PlacementGround"/> 가 Buried 로 보는 칸이다 — 이때 한 칸 위(y0+1)가 잡혀야 조준 칸과 지지 판정이 같은 말을 한다.
    ///    초안의 경계(정수+0.5)는 그 사이(0.25~0.5m 솟음)에서 막힌 칸을 겨눈다. 평평한 정수 평면(자연 윗면·평탄화·이진 스테이징)이나 반 칸 계단(정수+0.5)에서는
    ///    경계가 0.25m 떨어져 있어 ±1e-3 의 반올림 잡음에 안 흔들린다.
    ///  - **바닥을 맞히면 수평 칸은 맞은 점이 속한 칸이다**(<c>floor(p.x)</c>, <c>floor(p.z)</c>). 초안처럼 법선 수평 성분만큼 밀면 기울어진 바닥에서
    ///    맞은 점이 없는 이웃 칸이 잡힌다.
    ///  - **바닥/벽의 갈림은 법선의 지배 축이다**(바닥은 기울기 45° 이하). 초안의 |n.y|≥0.5 는 60° 까지를 바닥으로 읽어 45~60° 비탈을 다르게 읽는다.
    ///
    /// 면 종류별로 풀어 쓰면:
    ///  - 바닥 쪽(축 +y): (floor(x), floor(y-0.25)+1, floor(z)) — 맞은 점 위의 칸.
    ///  - 옆면(축 ±x/±z): 그 축만 벽 바깥 이웃, 나머지는 <c>floor</c> — 벽 앞 칸, 높이는 조준한 높이.
    ///  - 천장 쪽(축 -y): (floor(x), floor(y+0.25)-1, floor(z)) — 천장 아래 칸. 설치는 NoFloor 로 거부되고 평탄화는 칸 아래 판을 채운다(설계 §5).
    ///  - 법선이 0(시작점이 이미 고체 안): <c>floor(point)</c> — 옛 레이캐스트의 "고체 안" 약속과 같다.
    ///
    /// **알려진 한계(옛 공식에서 물려받은 것)**: 지배 축은 법선의 연속 함수가 아니라 경계(기울기 정확히 45°, 두 수평 성분이 같은 모서리)에서 칸이 뛴다.
    /// 동률은 y → x → z 순으로 결정적이지만(정확히 같을 때), 수치 잡음으로 한쪽이 1e-6 만 커져도 축이 바뀐다 — 부동소수 동률은 믿을 수 없다.
    /// 실측(AimCellEquivalenceTests): 정확히 45° 인 평면 비탈을 내려다본 조준 213건 중 95건이 옆 칸(비탈 아래 이웃)을, 나머지가 바닥 칸을 골랐다 —
    /// 같은 비탈 위에서 시선이 조금만 흔들려도 칸이 둘 사이를 오간다. 45° 비탈은 평탄화 계단·경사 레일의 정규 모양이므로 도구 쪽이 알아야 한다.
    /// 이것까지 흡수하는 완충(히스테리시스)을 넣으면 옛 칸과 어긋나므로 이 함수는 넣지 않았다. 필요하면 호출하는 쪽(평탄화 도구의 Q 홀드)이 이전 칸을 기억해서 거른다.
    ///
    /// 순수 정적 함수라 Unity 월드가 필요 없다. 지상 평면 칸·입구 경사로 칸(박스·평면 교차로 정해지는 후보)은 이 함수의 대상이 아니다 —
    /// <c>SurfaceInteractor.TryGetAimCell</c> 이 복셀 히트(이 함수)·지상 평면·경사로 중 가장 가까운 것을 고르는 순서는 그대로다.
    /// </summary>
    public static class AimCell
    {
        /// <summary>
        /// 점이 면 안쪽으로 물러서는 거리 (m) = 표본 한 층(0.5m)의 절반. 이 값 때문에 평평한 정수 평면에서 칸 경계까지 0.25m 의 여유가 생긴다.
        /// 옛 레이캐스트(<c>VoxelRaycast</c>)의 상수와 같다 — 바꾸면 옛 칸과 어긋난다.
        /// </summary>
        public const float Inset = 0.25f;

        /// <summary>조준한 면 앞의 칸. 규칙은 클래스 설명을 보라.</summary>
        public static Vector3Int FromHit(Vector3 point, Vector3 normal)
        {
            Vector3Int axis = AxisOf(normal);
            return new Vector3Int(
                Mathf.FloorToInt(point.x - axis.x * Inset) + axis.x,
                Mathf.FloorToInt(point.y - axis.y * Inset) + axis.y,
                Mathf.FloorToInt(point.z - axis.z * Inset) + axis.z);
        }

        /// <summary>
        /// 법선의 지배 축: 절댓값이 가장 큰 축 하나만 남긴 ±1 벡터. 동률은 y → x → z 순(경사를 바닥으로 읽는 쪽이 이긴다).
        /// 법선이 0(시작점이 고체 안)이거나 NaN 이면 영벡터 — 이때 <see cref="FromHit"/> 은 점이 속한 칸 자체를 준다.
        /// 호출자가 "바닥(y&gt;0)/벽(y==0)/천장(y&lt;0)" 을 가를 때 같은 판정을 쓰도록 공개한다.
        /// </summary>
        public static Vector3Int AxisOf(Vector3 normal)
        {
            if (!(normal.sqrMagnitude > 1e-12f)) return Vector3Int.zero;   // 0 벡터·NaN 둘 다

            float ax = Mathf.Abs(normal.x), ay = Mathf.Abs(normal.y), az = Mathf.Abs(normal.z);
            if (ay >= ax && ay >= az) return new Vector3Int(0, normal.y >= 0f ? 1 : -1, 0);
            if (ax >= az) return new Vector3Int(normal.x >= 0f ? 1 : -1, 0, 0);
            return new Vector3Int(0, 0, normal.z >= 0f ? 1 : -1);
        }
    }
}
