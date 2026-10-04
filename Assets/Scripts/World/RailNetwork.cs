using System;
using System.Collections.Generic;
using ProjectMine.Voxel;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 레일 조각의 종류. byte 로 고정한다 — 세이브에 그대로 들어가고 ItemType(Rail + 값)으로도 쓰인다.
    /// </summary>
    public enum RailKind : byte
    {
        /// <summary>평 레일. 방향 없음 — 이웃 레일과 자동으로 이어진다(ㄱ자 포함). Facing 은 이웃이 없을 때 그리는 축.</summary>
        Flat = 0,

        /// <summary>경사 레일. 한 칸 안에서 1블록을 오른다(45°). Facing = 오르는 쪽. 뒤(같은 높이)와 앞(한 칸 위)에만 이어진다.</summary>
        Ramp = 1,

        /// <summary>
        /// 광산 입구 경사로(프리미티브 박스, 29°) 위의 레일. 플레이어는 평 레일을 놓지만 그 칸이 경사로 컬럼이면
        /// 이 종류가 된다 — 덱 높이가 경사로 표면을 따르고 x 축 이웃과 높이 차와 무관하게 이어진다.
        /// </summary>
        SurfaceRamp = 2,
    }

    public struct RailPiece
    {
        public Vector3Int Cell;
        public RailKind Kind;
        public Facing Facing;
    }

    public static class RailSettings
    {
        /// <summary>레일 윗면(바퀴가 닿는 면)의 바닥 기준 높이. 컨베이어 판(0.08)과 같다.</summary>
        public const float DeckHeight = 0.08f;

        /// <summary>한 칸에 붙을 수 있는 이웃 레일 수. 셋이면 분기다 — 레일은 갈라지지 않는다.</summary>
        public const int MaxNeighbors = 2;

        /// <summary>경사 레일 한 칸이 올리는 높이(블록).</summary>
        public const int RampRise = 1;

        /// <summary>
        /// 45° 경사의 주행 경로가 **양쪽 가장자리에서 이만큼은 수평**인 거리. 캡슐(반지름 0.3, 키 0.9)이 칸 경계를 넘는 동안
        /// 높이가 중간이면 옆 칸의 블록에 걸린다 — 위쪽 가장자리에서는 디딤 블록 윗모서리가 캡슐 바닥을 파고들고
        /// (모서리까지 (0.08+0.3)/√2 = 0.27 &lt; 0.32), 아래쪽 가장자리에서는 캡슐 윗공이 앞 칸의 두 칸 위 블록(y+2)에 닿는다
        /// (첫 구현에서 실측: 내려올 때 Sides 충돌로 0.07 m 뒤처졌다 되돌아옴). 가장자리 0.2 씩을 수평으로 두고 가운데 0.6 에서
        /// 한 블록을 오르면(59°) 경계를 넘을 때는 늘 바닥 높이 아니면 꼭대기 높이라 어느 블록에도 닿지 않는다.
        /// 그림(경사 판)은 그대로 45° — 수레가 가장자리 근처에서 판보다 최대 0.2 떠 있거나 묻혀 보인다.
        /// </summary>
        public const float RampShoulder = 0.2f;
    }

    /// <summary>
    /// 레일망. MonoBehaviour 가 아니다 — MachineYard 가 소유하고, 씬 없이 테스트에서 돌아간다.
    ///
    /// **컨베이어와 다른 점.** 벨트는 칸마다 아이템이 흐르지만 레일은 아무것도 흐르지 않는다 — 수레(하나)가
    /// 그 위를 달릴 뿐이다. 그래서 병렬 배열이 아니라 사전 하나면 되고, 프레임마다 도는 Tick 도 없다.
    /// 레일망이 하는 일은 셋뿐이다: (1) 놓을 수 있는가, (2) 어느 칸이 어느 칸과 이어지는가, (3) 수레가 따라갈
    /// 폴리라인(칸 가장자리·중심의 덱 높이 점들).
    ///
    /// **분기 없음.** 어떤 칸도 이웃 레일이 셋 이상이면 설치가 거부된다. 그러면 레일망은 사슬들의 집합이고
    /// 사슬마다 끝이 둘이라, 레버의 "반대편 끝" 이 늘 하나로 정해진다.
    /// </summary>
    public class RailNetwork
    {
        public VoxelWorld World { get; set; }

        /// <summary>칸을 차지한 다른 설치물의 이름(상자·추출기·레버·하역장·컨베이어). 없으면 null. MachineYard 가 물린다.</summary>
        public Func<Vector3Int, string> OccupiedBy { get; set; }

        readonly Dictionary<Vector3Int, RailPiece> pieces = new Dictionary<Vector3Int, RailPiece>(256);

        public int Count => pieces.Count;

        /// <summary>놓거나 걷어낼 때마다 오른다. 렌더러가 행렬을 다시 만들지 판단하는 기준 — 레일은 벨트와 달리 프레임마다 변하지 않는다.</summary>
        public int Version { get; private set; }
        public IEnumerable<RailPiece> All => pieces.Values;

        public bool Has(Vector3Int c) => pieces.ContainsKey(c);
        public bool TryGet(Vector3Int c, out RailPiece piece) => pieces.TryGetValue(c, out piece);

        // ── 입구 경사로 (SurfaceWorld 의 박스) ──────────────────────────────

        /// <summary>이 x, z 컬럼이 입구 경사로 위인가 (x 2~10, z 30~32). 높이는 안 본다 — 칸이 있으면 <see cref="IsSurfaceRampZone"/>.</summary>
        public static bool IsSurfaceRampColumn(int x, int z) =>
            x >= SurfaceWorld.TrenchStartX && x < SurfaceWorld.TrenchEndX &&
            z >= SurfaceWorld.TrenchMinZ && z <= SurfaceWorld.TrenchMaxZ;

        /// <summary>
        /// 이 칸이 입구 경사로 구간(트렌치 y -5~0) 안인가. 같은 컬럼이라도 그 아래 갱도(y ≤ -6)는 보통 칸이다 —
        /// 컬럼만 보면 트렌치 밑을 지나는 지하 레일이 표면 칸으로 튀어 사슬이 끊긴다.
        /// </summary>
        public static bool IsSurfaceRampZone(Vector3Int c) =>
            IsSurfaceRampColumn(c.x, c.z) && c.y <= 0 && c.y >= SurfaceRampCell(c.x, c.z).y;   // 표면 셀과 그 위 공기만 — 경사로 밑 암반(x 2~8 의 y -5 등)은 보통 칸

        /// <summary>경사로 표면 높이 y = -5 (x - 2) / 9. x=2 에서 0, x=11 에서 -5.</summary>
        public static float SurfaceRampTop(float x) =>
            -SurfaceWorld.TrenchDepth * (x - SurfaceWorld.TrenchStartX) /
            (float)(SurfaceWorld.TrenchEndX - SurfaceWorld.TrenchStartX);

        /// <summary>경사로 컬럼 x 의 레일 칸 키. y 는 칸 중심 표면 높이의 floor — 컬럼마다 하나뿐이다.</summary>
        public static Vector3Int SurfaceRampCell(int x, int z) =>
            new Vector3Int(x, Mathf.FloorToInt(SurfaceRampTop(x + 0.5f)), z);

        /// <summary>
        /// 경사로 표면 위의 한 점(조준 레이가 맞은 곳)이 속한 레일 칸. 경사로 컬럼 밖이면 false.
        /// </summary>
        public static bool TrySurfaceRampCellAt(Vector3 point, out Vector3Int cell)
        {
            int x = Mathf.FloorToInt(point.x);
            int z = Mathf.FloorToInt(point.z);
            if (!IsSurfaceRampColumn(x, z)) { cell = default; return false; }
            cell = SurfaceRampCell(x, z);
            return true;
        }

        /// <summary>경사로 컬럼 x 에서 dx 만큼 옆 컬럼의 레일 칸 키. 경사로를 벗어나면 위(y=0)/아래(착지면 y=-5)의 평 칸.</summary>
        static Vector3Int SurfaceRampNeighborKey(int x, int z)
        {
            if (IsSurfaceRampColumn(x, z)) return SurfaceRampCell(x, z);
            if (x < SurfaceWorld.TrenchStartX) return new Vector3Int(x, 0, z);
            return new Vector3Int(x, -SurfaceWorld.TrenchDepth, z);
        }

        /// <summary>플레이어가 고른 종류를 그 칸에 맞는 종류로. 경사로 컬럼 위의 평 레일은 표면 추종이 된다.</summary>
        public static RailKind EffectiveKind(Vector3Int c, RailKind requested)
        {
            if (requested == RailKind.Flat && IsSurfaceRampColumn(c.x, c.z) && SurfaceRampCell(c.x, c.z) == c)
                return RailKind.SurfaceRamp;
            return requested;
        }

        // ── 판정 ─────────────────────────────────────────────────────────────
        //
        // 지형 질문은 **지지 판정 한 곳**(<see cref="PlacementGround"/>)이 답한다 — 컨베이어·상자·판매기 …와 같은 함수다. 레일이 더하는 것은 셋뿐이다:
        //  (1) 레일은 레일 위에 안 쌓는다(컨베이어의 "바로 아래가 컨베이어면 지지" 예외가 없다),
        //  (2) 지상 판(웅덩이 포함)은 프리미티브 박스라 지형을 안 묻는다,
        //  (3) 입구 경사로 표면 추종 레일은 경사로 박스가 받쳐서 지형 판정·스윕에서 통째로 면제다.

        /// <summary>
        /// 이 칸 안에 지형이 없는가(<see cref="PlacementGround.IsClear"/>: 칸 표본 8개가 전부 공기 — 평균이 아니다). 광산 윗면 y=0 칸은 맵 밖 표본이 공기라 그대로 비어 있다.
        /// 지상 판·월드가 없는 리그는 지형을 안 본다.
        /// </summary>
        bool IsTerrainClear(Vector3Int c)
        {
            if (World == null || !PlacementGround.InMine(c)) return true;
            return PlacementGround.IsClear(World.Field, c);
        }

        /// <summary>이 칸이 비어 있는가 — 레일이 이미 있으면 아니다. 지형은 <see cref="IsTerrainClear"/>.</summary>
        public bool IsCellFree(Vector3Int c) => !pieces.ContainsKey(c) && IsTerrainClear(c);

        /// <summary>
        /// 이 칸의 바닥이 레일을 받치는가 — **설치 판정(엄격)**. 지상 판 위(웅덩이 포함)는 그대로 지지된다. 웅덩이를 포함하는 이유: 웅덩이는 콜라이더 없는 판이라
        /// 수레는 지나가는데 레일만 못 놓으면 통로 한가운데가 끊긴다. 광산 발자국 안은 지형이 그 칸 바닥을 평평하고 단단하게 받쳐야 한다
        /// (<see cref="PlacementGround.Evaluate"/> — 사유는 NoFloor / Uneven 이 <see cref="PlacementGround"/> 문구 그대로 나온다). 칸이 막힌 것(Buried)은 호출한 쪽이 먼저 거른다.
        /// 발자국 밖인데 지상 판도 아니면 받치는 게 없다. 레일은 레일 위에 쌓지 않으므로 컨베이어와 달리 "바로 아래가 설치물" 예외가 없다.
        /// </summary>
        public bool CheckFloor(Vector3Int c, out string reason)
        {
            reason = null;
            if (SurfaceWorld.IsGroundPlaneCell(c)) return true;
            if (World == null || !PlacementGround.InMine(c)) { reason = PlacementGround.NoFloorReason; return false; }

            var verdict = PlacementGround.Evaluate(World.Field, c);
            if (verdict == PlacementGround.Verdict.Ok) return true;
            reason = PlacementGround.ReasonOf(verdict);
            return false;
        }

        /// <summary>
        /// 이 칸이 어느 경사 레일의 **출구(c + 오르는 방향 + 위 한 칸)** 인가 — 굴착 보호가 출구 칸과 그 아래 지지 칸(= 디딤)을 지키려고 묻는다
        /// (<see cref="MachineYard.IsCellProtected"/>). 출구에 레일이 있든 없든(사슬 끝 경사) 경사 레일이 그 칸을 소유한다.
        /// 사전 조회 4번뿐이라 별도 색인이 없다 — 철거·복원·Clear 어느 경로든 같은 답이다.
        /// </summary>
        public bool IsRampExit(Vector3Int cell)
        {
            if (pieces.Count == 0) return false;
            for (int d = 0; d < 4; d++)
            {
                var facing = (Facing)d;
                if (pieces.TryGetValue(cell - facing.Delta() - Vector3Int.up, out var p) && p.Kind == RailKind.Ramp && p.Facing == facing)
                    return true;
            }
            return false;
        }

        /// <summary>레일 좌표 범위: 광산 발자국 안(y WorldSettings.MinY..0, 2e-1부터 -64..0) 또는 지상 판(웅덩이 포함) 의 y=0.</summary>
        public static bool InBounds(Vector3Int c) =>
            ConveyorSettings.InBounds(c) || (c.y == ConveyorSettings.MaxCellY && SurfaceWorld.IsGroundPlaneCell(c));

        public const string BranchReason = "레일은 갈라지지 않는다 (이웃 레일은 둘까지)";
        public const string RampStepReason = "경사 레일 앞에 디딜 블록이 있어야 한다";
        public const string RampStepUnevenReason = "경사 레일 앞 디딤 바닥이 평평하지 않다 (평탄화 도구로 다듬을 수 있다)";
        public const string RampHeadroomReason = "경사 레일 위 칸이 비어 있어야 한다";
        public const string RampExitReason = "경사 레일이 올라가는 칸이 비어 있어야 한다";

        /// <summary>
        /// 설치할 수 있는가. 안 되면 이유를 준다 (HUD 에 그대로 띄운다). 호출자가 준 종류는 <see cref="EffectiveKind"/> 로 바뀔 수 있다.
        /// 판정은 컨베이어와 같은 순서(경계 → 중복 → 블록 안 → 점유 → 지지)에 레일만의 것(분기·경사)을 더한 것이다.
        ///
        /// **평 레일 c** = 칸이 비었고(<see cref="PlacementGround.IsClear"/>) 바닥이 평평하고 단단하다(<see cref="CheckFloor"/>).
        /// **경사 레일(c, 오르는 방향 d)** 은 같은 c 에 더해, 출구 E = c + d + 위 한 칸이 다음 셋을 만족해야 한다 — 옛 "앞 칸이 통째 고체(디딤)" 는 E 의 바닥으로 갈음했다
        /// (E 의 지지 칸 = c + d 가 곧 디딤이다. 평탄화한 계단 두 칸(바닥 y, y+1)이 경사 레일 하나의 정의다):
        ///  - 디딤: E 의 바닥이 평평하고 단단하다 (<see cref="PlacementGround.Evaluate"/>, 지상 판 예외 없음 — 지상으로 오르는 경사는 없다). 비었으면 <see cref="RampStepReason"/>, 평평하지 않으면 <see cref="RampStepUnevenReason"/>
        ///  - 머리 위: c 의 위 칸이 비었고 레일이 없다 → <see cref="RampHeadroomReason"/>
        ///  - 출구: E 가 비었고(E 에 레일이 이미 있으면 그 레일이 제 바닥을 증명하므로 칸이 비었는지만 본다) 다른 설치물이 없다 → <see cref="RampExitReason"/>
        /// **입구 경사로 표면 추종 레일**은 경사로 박스가 받치므로 지형 판정(칸이 비었나·바닥)을 통째로 건너뛴다.
        /// </summary>
        public bool CanPlace(Vector3Int c, RailKind kind, Facing facing, out string reason)
        {
            kind = EffectiveKind(c, kind);

            if (!InBounds(c)) { reason = PlacementGround.OutOfMineReason; return false; }
            if (SurfaceWorld.IsBlockedByStructure(c, out reason)) return false;   // 상점 건물 안
            if (pieces.ContainsKey(c)) { reason = "이미 레일이 있다"; return false; }
            // 표면 추종은 경사로 박스가 받친다 — 키 칸 안에 트렌치 지형이 최대 ~0.18m 솟아 있어도(표본은 공기) 엄격한 칸 판정이 거부하면 안 된다
            if (kind != RailKind.SurfaceRamp && !IsTerrainClear(c)) { reason = PlacementGround.BuriedReason; return false; }
            string occupant = OccupiedBy?.Invoke(c);
            if (occupant != null) { reason = $"{Korean.Subject(occupant)} 있는 칸이다"; return false; }

            if (kind == RailKind.Ramp)
            {
                if (IsSurfaceRampZone(c)) { reason = "입구 경사로에는 평 레일을 놓는다"; return false; }
                if (!CheckFloor(c, out reason)) return false;
                Vector3Int exit = c + facing.Delta() + Vector3Int.up;
                bool exitHasRail = pieces.ContainsKey(exit);
                if (!exitHasRail)
                {
                    // 디딤(= 출구의 바닥). Buried 면 출구가 막힌 것이라 아래 머리 위 검사 뒤에 출구 사유로 거부한다.
                    var step = World != null ? PlacementGround.Evaluate(World.Field, exit) : PlacementGround.Verdict.NoFloor;
                    if (step == PlacementGround.Verdict.NoFloor || step == PlacementGround.Verdict.OutOfMine) { reason = RampStepReason; return false; }
                    if (step == PlacementGround.Verdict.Uneven) { reason = RampStepUnevenReason; return false; }
                }
                if (pieces.ContainsKey(c + Vector3Int.up) || !IsTerrainClear(c + Vector3Int.up)) { reason = RampHeadroomReason; return false; }
                if (!IsTerrainClear(exit)) { reason = RampExitReason; return false; }
                if (OccupiedBy?.Invoke(exit) != null) { reason = RampExitReason; return false; }
            }
            else if (kind == RailKind.Flat)
            {
                if (!CheckFloor(c, out reason)) return false;
            }
            // SurfaceRamp: 경사로 박스가 받친다

            var piece = new RailPiece { Cell = c, Kind = kind, Facing = facing };
            int n = NeighborsOf(piece, scratchNeighbors);
            if (n > RailSettings.MaxNeighbors) { reason = BranchReason; return false; }
            for (int i = 0; i < n; i++)
            {
                if (Degree(scratchNeighbors[i]) + 1 > RailSettings.MaxNeighbors) { reason = BranchReason; return false; }
            }

            reason = null;
            return true;
        }

        readonly List<Vector3Int> scratchNeighbors = new List<Vector3Int>(4);
        readonly List<Vector3Int> scratchNeighbors2 = new List<Vector3Int>(4);

        /// <summary>놓는다. 자리를 못 쓰면 false. 종류는 칸에 맞게 바뀔 수 있다 (경사로 컬럼 → SurfaceRamp).</summary>
        public bool Place(Vector3Int c, RailKind kind, Facing facing)
        {
            if (!CanPlace(c, kind, facing, out _)) return false;
            kind = EffectiveKind(c, kind);
            pieces[c] = new RailPiece { Cell = c, Kind = kind, Facing = facing };
            Version++;
            return true;
        }

        public bool Remove(Vector3Int c)
        {
            if (!pieces.Remove(c)) return false;
            Version++;
            return true;
        }

        /// <summary>세이브 복원 전용 — 판정 없이 놓는다. 경계·중복만 본다.</summary>
        public bool Restore(Vector3Int c, RailKind kind, Facing facing)
        {
            if (!InBounds(c)) return false;
            if (pieces.ContainsKey(c)) return false;
            pieces[c] = new RailPiece { Cell = c, Kind = kind, Facing = facing };
            Version++;
            return true;
        }

        public void Clear() { pieces.Clear(); Version++; }

        // ── 연결 ─────────────────────────────────────────────────────────────

        /// <summary>
        /// 조각 a 가 방향 d 로 이어질 상대 칸. 이어질 수 있는 칸이 있으면 true (그 칸에 레일이 있는지는 안 본다).
        ///
        /// 평 레일: 같은 높이의 이웃, 그 이웃이 이쪽을 등지고 오르는 경사 레일, 또는 한 칸 아래에서 이쪽으로 올라오는
        /// 경사 레일. 경사 레일: 뒤(같은 높이 평 레일 / 한 칸 아래에서 같은 방향으로 올라온 경사), 앞(한 칸 위 평 레일 /
        /// 같은 방향으로 계속 오르는 경사). 표면 추종: x 축 이웃 컬럼의 레일 칸(높이는 컬럼이 정한다).
        /// </summary>
        bool TargetOf(in RailPiece a, Facing d, out Vector3Int target)
        {
            target = default;
            Vector3Int delta = d.Delta();
            switch (a.Kind)
            {
                case RailKind.Flat:
                {
                    Vector3Int same = a.Cell + delta;
                    if (IsSurfaceRampZone(same))
                    {
                        // 경사로 컬럼으로 넘어간다 — 그 컬럼의 표면 칸
                        target = SurfaceRampCell(same.x, same.z);
                        return true;
                    }
                    if (pieces.TryGetValue(same, out var p))
                    {
                        if (p.Kind == RailKind.Flat || (p.Kind == RailKind.Ramp && p.Facing == d))
                        {
                            target = same;
                            return true;
                        }
                        return false;
                    }
                    Vector3Int below = same + Vector3Int.down;
                    if (pieces.TryGetValue(below, out var q) && q.Kind == RailKind.Ramp && q.Facing == d.Opposite())
                    {
                        target = below;
                        return true;
                    }
                    target = same;   // 아직 아무것도 없는 이웃 — 평 레일이 놓이면 이어진다
                    return true;
                }
                case RailKind.Ramp:
                {
                    if (d == a.Facing.Opposite())
                    {
                        Vector3Int back = a.Cell + delta;
                        if (pieces.TryGetValue(back + Vector3Int.down, out var q) && q.Kind == RailKind.Ramp && q.Facing == a.Facing)
                        {
                            target = back + Vector3Int.down;
                            return true;
                        }
                        target = back;
                        return true;
                    }
                    if (d == a.Facing)
                    {
                        target = a.Cell + delta + Vector3Int.up;
                        return true;
                    }
                    return false;
                }
                case RailKind.SurfaceRamp:
                {
                    if (d != Facing.East && d != Facing.West) return false;
                    target = SurfaceRampNeighborKey(a.Cell.x + delta.x, a.Cell.z);
                    return true;
                }
            }
            return false;
        }

        /// <summary>a 와 b 가 서로 이어지는가 — 양쪽 다 상대를 자기 이웃으로 계산해야 한다.</summary>
        bool Connected(in RailPiece a, in RailPiece b)
        {
            bool ab = false, ba = false;
            for (int d = 0; d < 4 && !ab; d++)
                if (TargetOf(a, (Facing)d, out var t) && t == b.Cell) ab = true;
            if (!ab) return false;
            for (int d = 0; d < 4 && !ba; d++)
                if (TargetOf(b, (Facing)d, out var t) && t == a.Cell) ba = true;
            return ba;
        }

        /// <summary>조각(놓여 있거나 놓으려는 것)에 실제로 이어지는 이웃 레일 칸들. 개수를 돌려준다.</summary>
        public int NeighborsOf(in RailPiece a, List<Vector3Int> into)
        {
            into.Clear();
            for (int d = 0; d < 4; d++)
            {
                if (!TargetOf(a, (Facing)d, out var t)) continue;
                if (!pieces.TryGetValue(t, out var b)) continue;
                if (b.Cell == a.Cell) continue;
                if (!Connected(a, b)) continue;
                if (!into.Contains(t)) into.Add(t);
            }
            return into.Count;
        }

        /// <summary>놓여 있는 칸의 이웃 레일 칸들. 레일이 없으면 0.</summary>
        public int Neighbors(Vector3Int c, List<Vector3Int> into)
        {
            into.Clear();
            return pieces.TryGetValue(c, out var p) ? NeighborsOf(p, into) : 0;
        }

        public int Degree(Vector3Int c) => Neighbors(c, scratchNeighbors2);

        /// <summary>렌더러·고스트용: 이 조각이 이어지는 방향 비트 (bit d = Facing d 로 이웃 있음).</summary>
        public int ConnectionMask(in RailPiece a)
        {
            int mask = 0;
            for (int d = 0; d < 4; d++)
            {
                if (!TargetOf(a, (Facing)d, out var t)) continue;
                if (!pieces.TryGetValue(t, out var b) || b.Cell == a.Cell) continue;
                if (Connected(a, b)) mask |= 1 << d;
            }
            return mask;
        }

        // ── 사슬 ─────────────────────────────────────────────────────────────

        /// <summary>
        /// start 가 속한 사슬을 한쪽 끝에서 다른 쪽 끝까지 순서대로. 고리(끝이 없음)면 false.
        /// </summary>
        public bool TryGetChain(Vector3Int start, List<Vector3Int> chain)
        {
            chain.Clear();
            if (!pieces.ContainsKey(start)) return false;

            var side = new List<Vector3Int>(4);
            Neighbors(start, side);

            // 한쪽으로 끝까지
            var forward = new List<Vector3Int>();
            if (side.Count > 0 && !Walk(start, side[0], forward)) return false;
            var backward = new List<Vector3Int>();
            if (side.Count > 1 && !Walk(start, side[1], backward)) return false;

            for (int i = backward.Count - 1; i >= 0; i--) chain.Add(backward[i]);
            chain.Add(start);
            chain.AddRange(forward);
            return true;
        }

        /// <summary>prev → next 로 출발해 막다른 끝까지 걷는다. start 로 돌아오면 고리 → false.</summary>
        bool Walk(Vector3Int start, Vector3Int next, List<Vector3Int> into)
        {
            Vector3Int prev = start;
            Vector3Int cur = next;
            var nb = new List<Vector3Int>(4);
            int guard = pieces.Count + 2;
            while (guard-- > 0)
            {
                if (cur == start) return false;
                into.Add(cur);
                Neighbors(cur, nb);
                Vector3Int following = default;
                bool found = false;
                foreach (var n in nb)
                {
                    if (n == prev) continue;
                    following = n;
                    found = true;
                    break;
                }
                if (!found) return true;
                prev = cur;
                cur = following;
            }
            return false;
        }

        // ── 폴리라인 ─────────────────────────────────────────────────────────

        public static Vector3 FloorCenter(Vector3Int cell) => ConveyorShape.FloorCenter(cell);

        /// <summary>조각 중심의 덱 높이 (월드 y).</summary>
        public static float CenterHeight(in RailPiece p)
        {
            switch (p.Kind)
            {
                case RailKind.Ramp: return p.Cell.y + RailSettings.RampRise * 0.5f + RailSettings.DeckHeight;
                case RailKind.SurfaceRamp: return SurfaceRampTop(p.Cell.x + 0.5f) + RailSettings.DeckHeight;
                default: return p.Cell.y + RailSettings.DeckHeight;
            }
        }

        /// <summary>조각의 d 쪽 가장자리 덱 높이 (월드 y).</summary>
        public static float EdgeHeight(in RailPiece p, Facing d)
        {
            switch (p.Kind)
            {
                case RailKind.Ramp:
                    return p.Cell.y + (d == p.Facing ? RailSettings.RampRise : 0f) + RailSettings.DeckHeight;
                case RailKind.SurfaceRamp:
                    return SurfaceRampTop(d == Facing.East ? p.Cell.x + 1 : p.Cell.x) + RailSettings.DeckHeight;
                default:
                    return p.Cell.y + RailSettings.DeckHeight;
            }
        }

        public static Vector3 CenterPoint(in RailPiece p)
        {
            var f = FloorCenter(p.Cell);
            return new Vector3(f.x, CenterHeight(p), f.z);
        }

        public static Vector3 EdgePoint(in RailPiece p, Facing d)
        {
            var f = FloorCenter(p.Cell);
            var delta = d.Delta();
            return new Vector3(f.x + delta.x * 0.5f, EdgeHeight(p, d), f.z + delta.z * 0.5f);
        }

        /// <summary>a 에서 이웃 b 로 나가는 방향 (수평 4방위).</summary>
        static Facing DirectionTo(Vector3Int a, Vector3Int b)
        {
            int dx = b.x - a.x, dz = b.z - a.z;
            if (Mathf.Abs(dx) >= Mathf.Abs(dz)) return dx >= 0 ? Facing.East : Facing.West;
            return dz >= 0 ? Facing.North : Facing.South;
        }

        /// <summary>
        /// 사슬을 수레가 따라갈 점들로 편다: 첫 칸 중심 → (가장자리 → 안쪽 점들)* → 마지막 칸 중심.
        /// 가장자리 점은 양쪽 조각이 같은 높이를 주므로(연결 규칙) 폴리라인이 끊기지 않는다.
        /// 45° 경사 칸의 안쪽은 중심 한 점이 아니라 <see cref="RailSettings.RampShoulder"/> 어깨를 둔 두 점이다.
        /// </summary>
        public void BuildPolyline(List<Vector3Int> chain, List<Vector3> points)
        {
            points.Clear();
            for (int i = 0; i < chain.Count; i++)
            {
                if (!pieces.TryGetValue(chain[i], out var p)) continue;
                Facing? toPrev = i > 0 ? DirectionTo(chain[i], chain[i - 1]) : (Facing?)null;
                Facing? toNext = i + 1 < chain.Count ? DirectionTo(chain[i], chain[i + 1]) : (Facing?)null;
                if (toPrev.HasValue)
                {
                    var edge = EdgePoint(p, toPrev.Value);
                    if (points.Count == 0 || (points[points.Count - 1] - edge).sqrMagnitude > 1e-6f) points.Add(edge);
                }
                AppendInterior(p, toPrev, toNext, points);
                if (toNext.HasValue) points.Add(EdgePoint(p, toNext.Value));
            }
        }

        /// <summary>
        /// 칸 안쪽 점들. 평·표면 추종은 중심 하나. 45° 경사는 낮은 쪽 가장자리에서 <see cref="RailSettings.RampShoulder"/> 만큼
        /// 수평 → 가운데에서 한 블록 오름 → 위쪽 가장자리 앞 어깨에서 다시 수평 (두 점). 오르든 내리든 같은 모양(순서만 반대).
        /// 사슬 끝의 경사 칸(한쪽이 없음)은 **낮은 어깨에서 서거나 출발한다** — 수레는 판 위가 아니라 칸 바닥에 서 있으므로
        /// 꼭대기 높이에서 끝나면 도착 뒤 한 블록 떨어진다. 높은 어깨는 위쪽 가장자리를 실제로 지날 때만 넣는다.
        /// </summary>
        void AppendInterior(in RailPiece p, Facing? toPrev, Facing? toNext, List<Vector3> points)
        {
            if (p.Kind != RailKind.Ramp || (!toPrev.HasValue && !toNext.HasValue))
            {
                points.Add(CenterPoint(p));
                return;
            }
            var f = FloorCenter(p.Cell);
            var up = p.Facing.Delta();
            float lowY = p.Cell.y + RailSettings.DeckHeight;
            float highY = p.Cell.y + RailSettings.RampRise + RailSettings.DeckHeight;
            float k = 0.5f - RailSettings.RampShoulder;   // 중심에서 어깨까지
            var lowShoulder = new Vector3(f.x - up.x * k, lowY, f.z - up.z * k);
            var highShoulder = new Vector3(f.x + up.x * k, highY, f.z + up.z * k);
            bool usesHighEdge = (toPrev.HasValue && toPrev.Value == p.Facing) || (toNext.HasValue && toNext.Value == p.Facing);
            // 낮은 곳에서 높은 곳으로 지나는가: 다음 칸이 오르는 쪽이거나, (끝 칸이면) 이전 칸이 낮은 쪽
            bool goesUp = toNext.HasValue ? toNext.Value == p.Facing : toPrev.Value == p.Facing.Opposite();
            if (!usesHighEdge) { points.Add(lowShoulder); return; }
            if (goesUp) { points.Add(lowShoulder); points.Add(highShoulder); }
            else { points.Add(highShoulder); points.Add(lowShoulder); }
        }

        // ── 지지 소실 ────────────────────────────────────────────────────────

        readonly List<Vector3Int> sweepScratch = new List<Vector3Int>();

        /// <summary>
        /// 이미 놓인 레일을 **계속 두어도 되는가** — 지지 소실 스윕의 판정. 설치 판정(<see cref="CheckFloor"/>)보다 **느슨하다**:
        /// 설치는 바닥이 평평해야 하지만 스윕은 받치는 게 남아 있기만 하면 둔다(이웃 굴착의 둥근 모서리·세이브 양자화로 라인이 통째로 사라지면 안 된다).
        /// 기존 지지 예외가 먼저고 지형 판정은 그 앞 분기를 통과 못 한 칸에만 쓴다: 지상 판(웅덩이 포함)은 둔다 → 광산 발자국 안은
        /// <see cref="PlacementGround.SweepOk"/>(지지 칸 윗층 열 4개가 고체이고 칸 안 고체가 절반 미만 — 받치는 바닥이 비었거나 칸이 메워지면 회수).
        /// 표면 추종 레일·수레가 선 칸은 이 함수 앞에서 이미 걸러진다. 경사 레일의 출구 바닥은 안 본다 — 굴착 보호가 그 칸을 지킨다.
        /// </summary>
        bool StillSupported(Vector3Int c)
        {
            if (SurfaceWorld.IsGroundPlaneCell(c)) return true;
            if (World == null || !PlacementGround.InMine(c)) return false;
            return PlacementGround.SweepOk(World.Field, c);
        }

        /// <summary>
        /// 지지를 잃은(아래 블록이 파인 / 칸이 메워진) 레일을 걷어낸다. 컨베이어와 같은 규칙 —
        /// <paramref name="tryReclaim"/> 이 인벤에 **실제로** 받았을 때만 지운다. 못 받으면 제자리에 둔다.
        /// 표면 추종 레일은 경사로 박스가 받치므로 대상이 아니다. 걷어낸 개수를 돌려준다.
        /// </summary>
        public int SweepUnsupported(Func<RailKind, bool> tryReclaim = null, Vector3Int? keep = null)
        {
            sweepScratch.Clear();
            foreach (var p in pieces.Values)
            {
                if (p.Kind == RailKind.SurfaceRamp) continue;
                if (keep.HasValue && p.Cell == keep.Value) continue;   // 수레가 선 칸 — 걷어내면 수레가 레일 없이 뜬다 (X 도 거부하는 칸)
                if (StillSupported(p.Cell)) continue;
                sweepScratch.Add(p.Cell);
            }
            int n = 0;
            foreach (var c in sweepScratch)
            {
                var p = pieces[c];
                if (tryReclaim != null && !tryReclaim(p.Kind)) continue;
                pieces.Remove(c);
                Version++;
                n++;
            }
            return n;
        }

        public override string ToString() => $"레일 {Count}개";
    }
}
