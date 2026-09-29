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
    /// 블록 데이터(VoxelWorld)와 실제 물리(Physics)를 나란히 찍어서 둘이 어긋나는 칸을 찾는다.
    /// 어긋나는 칸이 없다면 콜라이더 문제가 아니라 "어느 블록을 팠는가" 문제라는 뜻이다.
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

        [Header("검사 범위 (플레이어 기준)")]
        public int rangeX = 5;   // 좌우 5칸
        public int rangeY = 4;   // 발밑 1칸 ~ 머리 위 2칸
        public int rangeZ = 5;   // 앞뒤 5칸

        [Tooltip("정면으로 몇 칸까지 캡슐 통과 검사를 할지")]
        public int forwardProbeCells = 3;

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
            Vector3Int feetBlock = ToBlock(feet);

            sb.AppendLine();
            sb.AppendLine("[플레이어]");
            sb.AppendLine($"  발 위치      ({feet.x:0.000}, {feet.y:0.000}, {feet.z:0.000})   " +
                          $"블록 {feetBlock}  깊이 {WorldSettings.DepthOf(feetBlock.y)}");
            sb.AppendLine($"  카메라 위치  ({camPos.x:0.000}, {camPos.y:0.000}, {camPos.z:0.000})   " +
                          $"발에서 {camPos.y - feet.y:0.000}m 위");
            sb.AppendLine($"  캡슐         키 {capsuleHeight:0.00}m ({(controller.IsProne ? "엎드림" : "서 있음")}), " +
                          $"반지름 {capsuleRadius:0.00}m, 머리 끝 y {feet.y + capsuleHeight:0.000}");
            sb.AppendLine($"  시선 방향    ({forward.x:0.00}, {forward.y:0.00}, {forward.z:0.00})   " +
                          $"수평 성분 ({flat.x:0.00}, {flat.z:0.00}) → {AxisName(DominantStep(flat))}");

            if (miner != null)
            {
                sb.AppendLine($"  곡괭이       {miner.pickaxe}");
                sb.AppendLine(miner.HasTarget
                    ? $"  조준 블록    {miner.TargetBlock} ({miner.TargetType}), 파괴가능={miner.TargetBreakable}, 진행률={miner.Progress01:0.00}"
                    : "  조준 블록    없음");
            }

            // 캡슐이 실제로 점유하는 블록 층
            int legBlockY = Mathf.FloorToInt(feet.y + 0.1f);
            int headBlockY = Mathf.FloorToInt(feet.y + capsuleHeight - 0.05f);
            sb.AppendLine($"  점유 층      y {legBlockY} (다리) ~ y {headBlockY} (머리) = {headBlockY - legBlockY + 1}칸");
            sb.AppendLine($"               → 앞으로 가려면 정면의 이 {headBlockY - legBlockY + 1}칸이 전부 비어야 한다");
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
            public string Collider;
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
                Collider = hit.collider != null ? hit.collider.gameObject.name : "(null)",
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
                              $"지점 ({h.Point.x:0.00}, {h.Point.y:0.00}, {h.Point.z:0.00})  → {h.Collider}");
            }
        }

        // --- 2. 블록 vs 콜라이더 대조 격자 ---

        void AppendGridSection(StringBuilder sb, Vector3 feet)
        {
            Vector3Int c = ToBlock(feet);
            int halfX = rangeX / 2;
            int halfZ = rangeZ / 2;
            int minX = c.x - halfX, maxX = c.x + halfX;
            int minZ = c.z - halfZ, maxZ = c.z + halfZ;
            int minY = c.y - 1, maxY = c.y - 1 + rangeY - 1;

            sb.AppendLine();
            sb.AppendLine($"[블록 / 콜라이더 대조]  범위 x {minX}~{maxX}, y {minY}~{maxY}, z {minZ}~{maxZ}");
            sb.AppendLine("  표기: <종류2자><상태1자>");
            sb.AppendLine("    상태  # = 고체 블록        . = 공기, 칸 안에 콜라이더 없음 (정상)");
            sb.AppendLine("          ! = 공기인데 칸 안에 콜라이더가 있음 (이상)");
            sb.AppendLine("    종류  Ai=Air Di=Dirt We=WeakStone bA=BedrockA Ha=HardStone bB=BedrockB De=DeepStone bC=BedrockC Qz=Quartzite Ab=AbyssalStone bZ=BedrockBottom");
            sb.AppendLine("  격자는 위에서 내려다본 모양. 위쪽이 +Z, 오른쪽이 +X.");
            sb.AppendLine("  주의: 콜라이더는 '표면'만 있다. 꽉 찬 바위 내부에는 삼각형이 없는 게 정상이므로");
            sb.AppendLine("        고체 칸에 콜라이더가 안 잡히는 것은 이상이 아니다. 그래서 고체는 검사하지 않는다.");

            var mismatches = new List<string>();

            for (int y = maxY; y >= minY; y--)
            {
                sb.AppendLine();
                sb.Append($"  y = {y,-4} (깊이 {WorldSettings.DepthOf(y),2})   x→ ");
                for (int x = minX; x <= maxX; x++) sb.Append($"{x,5}");
                sb.AppendLine();

                for (int z = maxZ; z >= minZ; z--)
                {
                    sb.Append($"    z = {z,-4}          ");
                    for (int x = minX; x <= maxX; x++)
                    {
                        var block = new Vector3Int(x, y, z);
                        BlockType type = world.GetBlock(block);
                        bool solid = BlockDatabase.IsSolid(type);
                        // 고체 칸은 아예 질의하지 않는다. && 단축 평가로 out 이 미할당이 되지 않게 분리해서 쓴다.
                        string colliderNames = string.Empty;
                        bool hasCollider = false;
                        if (!solid) hasCollider = HasForeignCollider(block, out colliderNames);

                        // 고체 칸은 검사하지 않는다. 면 컬링 메쉬라 내부에는 콜라이더 삼각형이 없는 게 정상이다.
                        char status;
                        if (solid) status = '#';
                        else if (!hasCollider) status = '.';
                        else
                        {
                            status = '!';
                            mismatches.Add($"    [이상] {block} 깊이 {WorldSettings.DepthOf(y)}: 블록은 Air 인데 칸 안에 콜라이더 있음 → {colliderNames}");
                        }

                        sb.Append($"{TypeCode(type)}{status,-3}");
                    }
                    sb.AppendLine();
                }
            }

            sb.AppendLine();
            if (mismatches.Count == 0)
            {
                sb.AppendLine("  ==> 공기 칸에 남은 콜라이더 0건. 이 범위에서는 블록 데이터와 물리가 일치한다.");
            }
            else
            {
                sb.AppendLine($"  ==> 공기 칸에 남은 콜라이더 {mismatches.Count}건:");
                foreach (var m in mismatches) sb.AppendLine(m);
            }
        }

        // --- 3. 정면 통과 검사 ---

        void AppendForwardSection(StringBuilder sb, Vector3 feet, float capsuleHeight, float capsuleRadius)
        {
            Vector3 forward = cam.transform.forward;
            Vector3Int step = DominantStep(new Vector3(forward.x, 0f, forward.z));
            Vector3Int start = ToBlock(feet);

            sb.AppendLine();
            sb.AppendLine($"[정면 캡슐 통과 검사]  방향 {AxisName(step)}, 캡슐 키 {capsuleHeight:0.00}m 반지름 {capsuleRadius:0.00}m");
            sb.AppendLine("  각 칸 중앙에 현재 발 높이로 캡슐을 놓고 겹치는 콜라이더가 있는지 본다.");

            if (step == Vector3Int.zero)
            {
                sb.AppendLine("  수평 시선 성분이 0이라 검사 불가 (똑바로 위/아래를 보고 있다).");
                return;
            }

            for (int i = 1; i <= forwardProbeCells; i++)
            {
                Vector3Int cell = start + step * i;
                Vector3 cellFeet = new Vector3(cell.x + 0.5f, feet.y, cell.z + 0.5f);
                Vector3 bottom = cellFeet + Vector3.up * capsuleRadius;
                Vector3 top = cellFeet + Vector3.up * (capsuleHeight - capsuleRadius);

                int hits = Physics.OverlapCapsuleNonAlloc(bottom, top, capsuleRadius * 0.98f,
                                                          OverlapBuffer, ~0, QueryTriggerInteraction.Ignore);
                var names = new List<string>();
                for (int h = 0; h < hits; h++)
                {
                    var col = OverlapBuffer[h];
                    if (col == null || IsOwnCollider(col)) continue;
                    names.Add($"{col.gameObject.name}({col.GetType().Name})");
                }

                // 그 칸에서 캡슐이 점유하는 블록 층의 데이터 상태도 같이 찍는다
                int legY = Mathf.FloorToInt(feet.y + 0.1f);
                int headY = Mathf.FloorToInt(feet.y + capsuleHeight - 0.05f);
                var layers = new StringBuilder();
                for (int y = legY; y <= headY; y++)
                {
                    BlockType t = world.GetBlock(cell.x, y, cell.z);
                    layers.Append($" y{y}={t}");
                }

                sb.AppendLine(names.Count == 0
                    ? $"  {i}칸 앞 {cell}  통과 가능      블록층:{layers}"
                    : $"  {i}칸 앞 {cell}  막힘 → {string.Join(", ", names)}   블록층:{layers}");
            }
        }

        // --- 4. 스윕 검사 ---

        /// <summary>
        /// 칸 중앙에 캡슐을 놓는 검사(Overlap)는 칸 경계에 딱 붙은 벽을 놓칠 수 있다.
        /// 콜라이더 삼각형이 정확히 경계 평면 위에 있기 때문이다.
        /// 실제로 걸어갈 때 막히는지는 "쓸어가며(sweep)" 봐야 정확하다.
        /// </summary>
        void AppendSweepSection(StringBuilder sb, Vector3 feet, float capsuleHeight, float capsuleRadius)
        {
            Vector3 forward = cam.transform.forward;
            Vector3Int step = DominantStep(new Vector3(forward.x, 0f, forward.z));

            sb.AppendLine();
            sb.AppendLine("[전진 스윕 검사]  현재 위치에서 캡슐을 앞으로 쓸어보며 먼저 부딪히는 것을 찾는다");
            if (step == Vector3Int.zero)
            {
                sb.AppendLine("  수평 시선 성분이 0이라 검사 불가.");
                return;
            }

            Vector3 dir = new Vector3(step.x, 0f, step.z);
            float maxDistance = forwardProbeCells;
            Vector3 bottom = feet + Vector3.up * (capsuleRadius + 0.02f);
            Vector3 top = feet + Vector3.up * (capsuleHeight - capsuleRadius - 0.02f);

            if (Physics.CapsuleCast(bottom, top, capsuleRadius * 0.98f, dir, out var hit,
                                    maxDistance, ~0, QueryTriggerInteraction.Ignore))
            {
                Vector3 hitCell = feet + dir * hit.distance;
                sb.AppendLine($"  {hit.distance:0.00}m 앞에서 막힘 → {hit.collider.gameObject.name}");
                sb.AppendLine($"    부딪힌 지점 ({hit.point.x:0.00}, {hit.point.y:0.00}, {hit.point.z:0.00}), " +
                              $"법선 ({hit.normal.x:0.0}, {hit.normal.y:0.0}, {hit.normal.z:0.0})");
                sb.AppendLine($"    그 지점의 블록 {ToBlock(hit.point - hit.normal * 0.1f)} = " +
                              $"{world.GetBlock(ToBlock(hit.point - hit.normal * 0.1f))}");
                sb.AppendLine($"    (참고 위치 {ToBlock(hitCell)})");
            }
            else
            {
                sb.AppendLine($"  {maxDistance:0}m 까지 막히는 것 없음 — 걸어서 지나갈 수 있다.");
            }
        }

        // --- 유틸 ---

        static Vector3Int ToBlock(Vector3 p) => new Vector3Int(
            Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y), Mathf.FloorToInt(p.z));

        bool HasForeignCollider(Vector3Int block, out string names)
        {
            Vector3 center = new Vector3(block.x + 0.5f, block.y + 0.5f, block.z + 0.5f);
            int hits = Physics.OverlapBoxNonAlloc(center, new Vector3(0.4f, 0.4f, 0.4f),
                                                  OverlapBuffer, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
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

        static string TypeCode(BlockType type)
        {
            switch (type)
            {
                case BlockType.Air: return "Ai";
                case BlockType.Dirt: return "Di";
                case BlockType.WeakStone: return "We";
                case BlockType.BedrockA: return "bA";
                case BlockType.HardStone: return "Ha";
                case BlockType.BedrockB: return "bB";
                case BlockType.DeepStone: return "De";
                case BlockType.BedrockC: return "bC";
                case BlockType.Quartzite: return "Qz";
                case BlockType.AbyssalStone: return "Ab";
                case BlockType.BedrockBottom: return "bZ";
                default: return "??";
            }
        }
    }
}
