using System.Collections.Generic;
using System.Text;
using ProjectMine.Player;
using ProjectMine.Voxel;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectMine.Game
{
    /// <summary>
    /// F1 진단 덤프. "파냈는데 못 지나간다" 증상의 원인을 좁히기 위한 개발 도구다.
    ///
    /// 밀도 장(VoxelWorld.Field)과 실제 물리(Physics)를 나란히 찍어서 둘이 어긋나는 점을 찾는다.
    /// 어긋나는 점이 없다면 콜라이더 문제가 아니라 "어디를 얼마나 팠는가" 문제라는 뜻이다.
    /// (B-1 이전에는 1m 칸 단위로 대조했다. 지금 지형은 0.5m 표본의 밀도이고 표면이 칸과 상관없이 놓이므로
    /// 칸이 아니라 점으로 대조한다 — 밀도가 표면에서 0.5m 이상 떨어진 점에 콜라이더가 있으면 유령이다.)
    ///
    /// 출력은 Debug.Log 한 번으로 나가므로 콘솔에서 통째로 복사할 수 있다.
    /// </summary>
    public class PlayerDiagnostics : MonoBehaviour
    {
        public VoxelWorld world;
        public Camera cam;
        public FirstPersonController controller;
        public PlayerMiner miner;

        [Tooltip("이 키를 누르면 콘솔에 진단 덤프를 출력한다.")]
        public Key dumpKey = Key.F1;

        [Header("검사 범위 (플레이어 기준, 표본 간격 0.5m 단위)")]
        public int rangeX = 5;   // 좌우 5점 (±1m)
        public int rangeY = 6;   // 발밑 0.5m ~ 머리 위 1.5m 쯤 6층
        public int rangeZ = 5;   // 앞뒤 5점 (±1m)

        [Tooltip("정면으로 몇 m 까지 캡슐 통과 검사를 할지")]
        public int forwardProbeCells = 3;

        /// <summary>점 주위 이 반지름 안에 콜라이더가 있으면 '근처에 콜라이더' 로 본다 (m).</summary>
        const float ColliderProbeRadius = 0.2f;

        static readonly Collider[] OverlapBuffer = new Collider[16];

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard[dumpKey].wasPressedThisFrame)
                Debug.Log(BuildReport());
        }

        public string BuildReport()
        {
            if (world == null || cam == null || controller == null)
                return "[진단] world / cam / controller 중 연결되지 않은 것이 있다.";

            var characterController = controller.GetComponent<CharacterController>();
            Vector3 feet = controller.transform.position;
            float capsuleHeight = characterController.height;
            float capsuleRadius = characterController.radius;

            var sb = new StringBuilder();
            sb.AppendLine("================ ProjectMine 진단 덤프 (F1) ================");
            AppendPlayerSection(sb, feet, capsuleHeight, capsuleRadius);
            AppendControllerSection(sb, characterController);
            AppendCollisionSection(sb, characterController);
            AppendGridSection(sb, feet);
            AppendForwardSection(sb, feet, capsuleHeight, capsuleRadius);
            AppendSweepSection(sb, feet, capsuleHeight, capsuleRadius);
            sb.AppendLine("============================================================");
            return sb.ToString();
        }

        // --- 1. 플레이어 상태 ---

        void AppendPlayerSection(StringBuilder sb, Vector3 feet, float capsuleHeight, float capsuleRadius)
        {
            Vector3 camPos = cam.transform.position;
            Vector3 forward = cam.transform.forward;
            Vector3 flat = new Vector3(forward.x, 0f, forward.z).normalized;
            var chunk = VoxelWorld.ChunkCoordOfPoint(feet);

            sb.AppendLine();
            sb.AppendLine("[플레이어]");
            sb.AppendLine($"  발 위치      ({feet.x:0.000}, {feet.y:0.000}, {feet.z:0.000})   " +
                          $"깊이 {WorldSettings.DepthOf(Mathf.FloorToInt(feet.y))}  청크 {chunk}  밀도 {world.Field.Sample(feet + Vector3.up * 0.1f):0.00}");
            sb.AppendLine($"  카메라 위치  ({camPos.x:0.000}, {camPos.y:0.000}, {camPos.z:0.000})   " +
                          $"발에서 {camPos.y - feet.y:0.000}m 위");
            sb.AppendLine($"  캡슐         키 {capsuleHeight:0.00}m ({(controller.IsProne ? "엎드림" : "서 있음")}), " +
                          $"반지름 {capsuleRadius:0.00}m, 머리 끝 y {feet.y + capsuleHeight:0.000}");
            sb.AppendLine($"  시선 방향    ({forward.x:0.00}, {forward.y:0.00}, {forward.z:0.00})   " +
                          $"수평 성분 ({flat.x:0.00}, {flat.z:0.00}) → {AxisName(DominantStep(flat))}");

            Vector3 gn = controller.GroundNormal;
            float slope = Mathf.Acos(Mathf.Clamp(gn.y, -1f, 1f)) * Mathf.Rad2Deg;
            sb.AppendLine($"  접지         {(controller.Grounded ? "서 있음(isGrounded)" : "공중")}, 밟은 면 법선 ({gn.x:0.00}, {gn.y:0.00}, {gn.z:0.00}) = 기울기 {slope:0}도 (slopeLimit {controller.slopeLimit:0}도)");

            if (miner != null)
            {
                sb.AppendLine($"  곡괭이       {miner.pickaxe} (구 반지름 {miner.CarveRadius:0.0}m)");
                sb.AppendLine(miner.HasTarget
                    ? $"  조준점       ({miner.TargetPoint.x:0.00}, {miner.TargetPoint.y:0.00}, {miner.TargetPoint.z:0.00}) ({miner.TargetType}), 거리 {miner.TargetDistance:0.00}m, 파괴가능={miner.TargetBreakable}, 진행률={miner.Progress01:0.00}"
                    : "  조준점       없음");
            }

            // 캡슐이 점유하는 높이 구간과 머리 위 여유
            Vector3 headTop = feet + Vector3.up * (capsuleHeight - capsuleRadius);
            bool roof = Physics.SphereCast(headTop, capsuleRadius * 0.9f, Vector3.up, out var roofHit, 1.5f, controller.GroundQueryMask, QueryTriggerInteraction.Ignore);
            sb.AppendLine($"  점유 높이    y {feet.y:0.00} ~ {feet.y + capsuleHeight:0.00} ({capsuleHeight:0.00}m)");
            sb.AppendLine(roof
                ? $"  머리 위 여유 {roofHit.distance:0.00}m (캡슐 위쪽에서 위로 구 스윕, 천장 {roofHit.collider.gameObject.name})"
                : "  머리 위 여유 1.5m 이상 (천장 없음)");
        }

        // --- 1b. CharacterController 실측값 ---

        /// <summary>
        /// 캡슐이 통로보다 큰지 숫자로 확인한다.
        /// 1블록 = 1m 이므로 유효 폭이 1.0 이상이면 1칸 폭 통로를 물리적으로 못 지나간다.
        /// </summary>
        public static void AppendControllerSection(StringBuilder sb, CharacterController cc)
        {
            float effectiveWidth = cc.radius * 2f + cc.skinWidth * 2f;
            float effectiveHeight = cc.height + cc.skinWidth * 2f;

            sb.AppendLine();
            sb.AppendLine("[CharacterController 실측]");
            sb.AppendLine($"  height       {cc.height:0.000} m");
            sb.AppendLine($"  radius       {cc.radius:0.000} m");
            sb.AppendLine($"  skinWidth    {cc.skinWidth:0.000} m");
            sb.AppendLine($"  center       ({cc.center.x:0.000}, {cc.center.y:0.000}, {cc.center.z:0.000})");
            sb.AppendLine($"  stepOffset   {cc.stepOffset:0.000} m");
            sb.AppendLine($"  slopeLimit   {cc.slopeLimit:0.0} 도");
            sb.AppendLine($"  minMoveDistance {cc.minMoveDistance:0.0000} m");
            sb.AppendLine();
            sb.AppendLine($"  유효 폭   = radius*2 + skinWidth*2 = {cc.radius:0.000}*2 + {cc.skinWidth:0.000}*2 = " +
                          $"{effectiveWidth:0.000} m  → 1칸(1.0m) 통로 {(effectiveWidth < 1f ? $"통과 가능 (여유 {1f - effectiveWidth:0.000}m)" : "통과 불가")}");
            sb.AppendLine($"  유효 높이 = height + skinWidth*2 = {cc.height:0.000} + {cc.skinWidth:0.000}*2 = " +
                          $"{effectiveHeight:0.000} m  → 2칸(2.0m) 통로 {(effectiveHeight < 2f ? $"통과 가능 (여유 {2f - effectiveHeight:0.000}m)" : "통과 불가")}");

            // stepOffset 은 위로 쓸어올리는 거리다. 천장 여유보다 크면 전진 자체가 방해받을 수 있다.
            float headroom = 2f - effectiveHeight;
            if (cc.stepOffset > headroom)
                sb.AppendLine($"  주의: stepOffset({cc.stepOffset:0.00}m) 이 2칸 통로 천장 여유({headroom:0.00}m) 보다 크다.");
        }

        // --- 1c. 최근 충돌 ---

        struct HitRecord
        {
            public Collider Collider;
            public Vector3 Point;
            public Vector3 Normal;
            public int Frame;
        }

        readonly List<HitRecord> recentHits = new List<HitRecord>();
        const int MaxHitRecords = 8;

        /// <summary>CharacterController.Move 가 무언가에 부딪힐 때마다 Unity 가 불러준다.</summary>
        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            recentHits.Add(new HitRecord
            {
                Collider = hit.collider,   // 이름 문자열은 보고서를 만들 때 푼다 — 충돌마다(매 프레임 몇 번) 문자열을 만들지 않는다
                Point = hit.point,
                Normal = hit.normal,
                Frame = Time.frameCount,
            });
            if (recentHits.Count > MaxHitRecords) recentHits.RemoveAt(0);
        }

        void AppendCollisionSection(StringBuilder sb, CharacterController cc)
        {
            sb.AppendLine();
            sb.AppendLine("[직전 Move 충돌 상태]");
            sb.AppendLine($"  collisionFlags  {cc.collisionFlags}   (None=자유, Sides=옆이 막힘, Above=천장, Below=바닥)");
            sb.AppendLine($"  isGrounded      {cc.isGrounded}");
            sb.AppendLine($"  velocity        ({cc.velocity.x:0.00}, {cc.velocity.y:0.00}, {cc.velocity.z:0.00})");

            if (recentHits.Count == 0)
            {
                sb.AppendLine("  최근 충돌 기록 없음 (아직 아무것도 부딪히지 않았다)");
                return;
            }

            sb.AppendLine($"  최근 충돌 {recentHits.Count}건 (오래된 것부터, 현재 프레임 {Time.frameCount}):");
            foreach (var h in recentHits)
            {
                string dir = Mathf.Abs(h.Normal.y) > 0.7f
                    ? (h.Normal.y > 0f ? "바닥" : "천장")
                    : "옆면";
                sb.AppendLine($"    f{h.Frame,-8} {dir}  법선 ({h.Normal.x,5:0.00},{h.Normal.y,5:0.00},{h.Normal.z,5:0.00})  " +
                              $"지점 ({h.Point.x:0.00}, {h.Point.y:0.00}, {h.Point.z:0.00})  → {(h.Collider != null ? h.Collider.gameObject.name : "(이미 사라진 콜라이더)")}");
            }
        }

        // --- 2. 밀도 vs 콜라이더 대조 격자 ---

        void AppendGridSection(StringBuilder sb, Vector3 feet)
        {
            var field = world.Field;
            int halfX = rangeX / 2;
            int halfZ = rangeZ / 2;
            int ci = WorldSettings.SampleIndexOf(feet.x), ck = WorldSettings.SampleIndexOf(feet.z);
            int cj = WorldSettings.SampleIndexOfY(feet.y);
            int i0 = ci - halfX, i1 = ci + halfX;
            int k0 = ck - halfZ, k1 = ck + halfZ;
            int j0 = cj - 1, j1 = cj - 1 + rangeY - 1;

            sb.AppendLine();
            sb.AppendLine($"[밀도 / 콜라이더 대조]  표본 간격 {WorldSettings.SampleSize}m, x {WorldSettings.SampleCenter(i0):0.00}~{WorldSettings.SampleCenter(i1):0.00}, " +
                          $"y {WorldSettings.SampleCenterY(j0):0.00}~{WorldSettings.SampleCenterY(j1):0.00}, z {WorldSettings.SampleCenter(k0):0.00}~{WorldSettings.SampleCenter(k1):0.00}");
            sb.AppendLine("  표기: <밀도 0~9><상태 1자>   밀도 9 = 꽉 참(1.0), 0 = 빔. 표본 중심에서의 밀도다. 밀도 4.5 쯤을 지나는 곳에 표면(콜라이더)이 있다.");
            sb.AppendLine("    상태  # = 고체 표본       . = 공기 표본, 근처에 콜라이더 없음 (정상)");
            sb.AppendLine("          ~ = 공기 표본인데 표면이 가까워 콜라이더가 닿음 (벽·바닥 근처라서 정상)");
            sb.AppendLine("          ! = 이웃 표본 27개가 전부 같은 쪽(표면이 0.5m 안에 없다)인데 콜라이더가 닿음 (이상 — 유령 콜라이더)");
            sb.AppendLine("  격자는 위에서 내려다본 모양. 위쪽이 +Z, 오른쪽이 +X.");
            sb.AppendLine("  주의: 콜라이더는 '표면'만 있다. 꽉 찬 바위 내부에는 삼각형이 없는 게 정상이므로 고체 표본에 콜라이더가 안 잡히는 것은 이상이 아니다.");

            var mismatches = new List<string>();

            for (int j = j1; j >= j0; j--)
            {
                float y = WorldSettings.SampleCenterY(j);
                sb.AppendLine();
                sb.Append($"  y = {y,6:0.00} (깊이 {WorldSettings.DepthOf(Mathf.FloorToInt(y)),2})   x→ ");
                for (int i = i0; i <= i1; i++) sb.Append($"{WorldSettings.SampleCenter(i),6:0.00}");
                sb.AppendLine();

                for (int k = k1; k >= k0; k--)
                {
                    sb.Append($"    z = {WorldSettings.SampleCenter(k),6:0.00}             ");
                    for (int i = i0; i <= i1; i++)
                    {
                        ushort raw = field.DensityAt(i, j, k);
                        bool solid = raw >= DensityScale.Iso;
                        var p = new Vector3(WorldSettings.SampleCenter(i), y, WorldSettings.SampleCenter(k));
                        bool near = HasForeignCollider(p, out string colliderNames);

                        char status;
                        if (!near) status = solid ? '#' : '.';
                        else if (NeighborhoodUniform(field, i, j, k, solid))
                        {
                            status = '!';
                            mismatches.Add($"    [이상] ({p.x:0.00}, {p.y:0.00}, {p.z:0.00}) 깊이 {WorldSettings.DepthOf(Mathf.FloorToInt(y))}: " +
                                           $"{(solid ? "고체 속" : "빈 곳")}인데 표면이 0.5m 안에 없다 — 콜라이더 {colliderNames}");
                        }
                        else status = solid ? '#' : '~';

                        sb.Append($" {Mathf.Clamp(Mathf.RoundToInt(raw * DensityScale.Inverse * 9f), 0, 9)}{status}   ");
                    }
                    sb.AppendLine();
                }
            }

            sb.AppendLine();
            if (mismatches.Count == 0)
            {
                sb.AppendLine("  ==> 표면에서 먼 곳에 남은 콜라이더 0건. 이 범위에서는 밀도 데이터와 물리가 일치한다.");
            }
            else
            {
                sb.AppendLine($"  ==> 표면에서 먼 곳에 남은 콜라이더 {mismatches.Count}건:");
                foreach (var m in mismatches) sb.AppendLine(m);
            }
        }

        /// <summary>표본 (i,j,k) 와 그 이웃 26개가 전부 같은 쪽(고체/공기)인가 — 참이면 표면이 이 표본에서 0.5m 안에 없다.</summary>
        static bool NeighborhoodUniform(DensityField field, int i, int j, int k, bool solid)
        {
            for (int dk = -1; dk <= 1; dk++)
            for (int dj = -1; dj <= 1; dj++)
            for (int di = -1; di <= 1; di++)
                if ((field.DensityAt(i + di, j + dj, k + dk) >= DensityScale.Iso) != solid) return false;
            return true;
        }

        // --- 3. 정면 통과 검사 ---

        void AppendForwardSection(StringBuilder sb, Vector3 feet, float capsuleHeight, float capsuleRadius)
        {
            Vector3 forward = cam.transform.forward;
            Vector3 flat = new Vector3(forward.x, 0f, forward.z);

            sb.AppendLine();
            sb.AppendLine($"[정면 캡슐 통과 검사]  방향 {AxisName(DominantStep(flat))}, 캡슐 키 {capsuleHeight:0.00}m 반지름 {capsuleRadius:0.00}m");
            sb.AppendLine("  시선 방향으로 1m 간격(지형은 칸이 아니라 매끈한 면이다)에 현재 발 높이로 캡슐을 놓고 겹치는 콜라이더가 있는지 본다.");

            if (flat.sqrMagnitude < 1e-6f)
            {
                sb.AppendLine("  수평 시선 성분이 0이라 검사 불가 (똑바로 위/아래를 보고 있다).");
                return;
            }
            flat.Normalize();

            for (int i = 1; i <= forwardProbeCells; i++)
            {
                Vector3 probeFeet = feet + flat * i;
                Vector3 bottom = probeFeet + Vector3.up * capsuleRadius;
                Vector3 top = probeFeet + Vector3.up * (capsuleHeight - capsuleRadius);

                int hits = Physics.OverlapCapsuleNonAlloc(bottom, top, capsuleRadius * 0.98f,
                                                          OverlapBuffer, controller.GroundQueryMask, QueryTriggerInteraction.Ignore);
                var names = new List<string>();
                for (int h = 0; h < hits; h++)
                {
                    var col = OverlapBuffer[h];
                    if (col == null || IsOwnCollider(col)) continue;
                    names.Add($"{col.gameObject.name}({col.GetType().Name})");
                }

                // 그 자리의 밀도를 발 / 허리 / 머리 높이에서 같이 찍는다 (캡슐이 겹치는 곳이 고체인지 표면 근처인지)
                var densities = new StringBuilder();
                foreach (float h in new[] { 0.1f, capsuleHeight * 0.5f, capsuleHeight - 0.1f })
                    densities.Append($" y+{h:0.00}={world.Field.Sample(probeFeet + Vector3.up * h):0.00}");

                sb.AppendLine(names.Count == 0
                    ? $"  {i}m 앞 ({probeFeet.x:0.00}, {probeFeet.z:0.00})  통과 가능      밀도:{densities}"
                    : $"  {i}m 앞 ({probeFeet.x:0.00}, {probeFeet.z:0.00})  막힘 → {string.Join(", ", names)}   밀도:{densities}");
            }
        }

        // --- 4. 스윕 검사 ---

        /// <summary>
        /// 정지한 자리에 캡슐을 놓는 검사(Overlap)는 표면에 딱 붙은 벽을 놓칠 수 있다.
        /// 실제로 걸어갈 때 막히는지는 "쓸어가며(sweep)" 봐야 정확하다.
        /// </summary>
        void AppendSweepSection(StringBuilder sb, Vector3 feet, float capsuleHeight, float capsuleRadius)
        {
            Vector3 forward = cam.transform.forward;
            Vector3 dir = new Vector3(forward.x, 0f, forward.z);

            sb.AppendLine();
            sb.AppendLine("[전진 스윕 검사]  현재 위치에서 캡슐을 앞으로 쓸어보며 먼저 부딪히는 것을 찾는다");
            if (dir.sqrMagnitude < 1e-6f)
            {
                sb.AppendLine("  수평 시선 성분이 0이라 검사 불가.");
                return;
            }
            dir.Normalize();

            float maxDistance = forwardProbeCells;
            Vector3 bottom = feet + Vector3.up * (capsuleRadius + 0.02f);
            Vector3 top = feet + Vector3.up * (capsuleHeight - capsuleRadius - 0.02f);

            if (Physics.CapsuleCast(bottom, top, capsuleRadius * 0.98f, dir, out var hit,
                                    maxDistance, controller.GroundQueryMask, QueryTriggerInteraction.Ignore))
            {
                sb.AppendLine($"  {hit.distance:0.00}m 앞에서 막힘 → {hit.collider.gameObject.name}");
                sb.AppendLine($"    부딪힌 지점 ({hit.point.x:0.00}, {hit.point.y:0.00}, {hit.point.z:0.00}), " +
                              $"법선 ({hit.normal.x:0.0}, {hit.normal.y:0.0}, {hit.normal.z:0.0}) = 기울기 {Mathf.Acos(Mathf.Clamp(hit.normal.y, -1f, 1f)) * Mathf.Rad2Deg:0}도");
                sb.AppendLine($"    그 지점 안쪽 재질 {world.Field.MaterialNear(hit.point - hit.normal * 0.1f)}, 밀도 {world.Field.Sample(hit.point - hit.normal * 0.1f):0.00}");
            }
            else
            {
                sb.AppendLine($"  {maxDistance:0}m 까지 막히는 것 없음 — 걸어서 지나갈 수 있다.");
            }
        }

        // --- 유틸 ---

        bool HasForeignCollider(Vector3 point, out string names)
        {
            int hits = Physics.OverlapSphereNonAlloc(point, ColliderProbeRadius,
                                                     OverlapBuffer, controller.GroundQueryMask, QueryTriggerInteraction.Ignore);
            var found = new List<string>();
            for (int i = 0; i < hits; i++)
            {
                var col = OverlapBuffer[i];
                if (col == null || IsOwnCollider(col)) continue;
                found.Add($"{col.gameObject.name}({col.GetType().Name})");
            }
            names = string.Join(", ", found);
            return found.Count > 0;
        }

        /// <summary>플레이어 자신의 CharacterController 는 제외해야 한다. 안 그러면 모든 칸이 막힌 걸로 나온다.</summary>
        bool IsOwnCollider(Collider col)
        {
            Transform player = controller.transform;
            return col.transform == player || col.transform.IsChildOf(player);
        }

        static Vector3Int DominantStep(Vector3 flat)
        {
            if (flat.sqrMagnitude < 1e-6f) return Vector3Int.zero;
            return Mathf.Abs(flat.x) >= Mathf.Abs(flat.z)
                ? new Vector3Int(flat.x >= 0 ? 1 : -1, 0, 0)
                : new Vector3Int(0, 0, flat.z >= 0 ? 1 : -1);
        }

        static string AxisName(Vector3Int step)
        {
            if (step == Vector3Int.zero) return "없음";
            if (step.x > 0) return "+X";
            if (step.x < 0) return "-X";
            return step.z > 0 ? "+Z" : "-Z";
        }
    }
}
