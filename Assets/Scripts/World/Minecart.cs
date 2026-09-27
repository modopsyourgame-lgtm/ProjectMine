using System;
using System.Collections.Generic;
using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 레일 주행에 태운 것. 플레이어(FirstPersonController)가 구현한다 — World 가 Player 를 몰라도 되게 인터페이스로.
    /// </summary>
    public interface IRailRider
    {
        /// <summary>수레가 한 프레임 움직였다. foot 은 수레 발 위치.</summary>
        void OnCartMoved(Vector3 foot);

        /// <summary>도착했다(또는 주행이 끊겼다). 내린다.</summary>
        void OnRideEnded();
    }

    /// <summary>
    /// SPEC 4-1 광산수레 — **레일 전용 설치물**. 인벤 20칸(스택 100 = 2,000개). 상점에서 사면 인벤 아이템이고, 레일 칸을 조준해
    /// Q 로 설치하면 그 칸의 덱 위에 정렬돼 선다. 움직이는 길은 하나 — 레버가 보내는 레일 주행(SPEC 14장). 밀기는 없다.
    ///
    /// **왜 CharacterController 로 움직이는가.** 주행은 힘·관성·중력 없이 매 프레임 폴리라인 위의 점으로 Move 한다.
    /// Rigidbody 면 좁은 갱도에서 끼거나 벽을 뚫고, 그냥 transform 대입이면 벽·플레이어에 막히는 것을 모른다.
    /// CharacterController.Move 는 스윕 이동이라 막히면 그 자리에 서고(스톨 가드가 주행을 끝낸다) 레이어 행렬로 플레이어를 통과한다.
    /// 서 있는 동안은 아무것도 하지 않는다 — 중력도 없다. 레일 덱은 콜라이더가 아니라 중력을 주면 경사 칸 바닥으로 가라앉는다.
    ///
    /// 실체는 GameBootstrap 이 하나만 만들어 두고, 설치/철거는 켜고 끄는 것이다 (MachineYard.InstallCart/RemoveCart).
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class Minecart : MonoBehaviour
    {
        [Header("몸 크기 (m)")]
        // 1칸(1m) 갱도를 지나야 한다. 지름 0.60 이면 양쪽에 0.20 씩 남는다.
        // 플레이어(반지름 0.35)보다 일부러 작게 잡았다 — 플레이어가 지나간 길은 수레도 지나가야 한다.
        [Tooltip("수레 반지름. 1칸 갱도를 지나려면 0.5 보다 충분히 작아야 한다.")]
        public float radius = 0.30f;

        [Tooltip("수레 높이. 낮아서 2칸 갱도 천장에는 닿지 않는다.")]
        public float height = 0.9f;

        [Header("충돌")]
        [Tooltip("그냥 넘어가는 턱 높이. 주행 중엔 0 으로 둔다 (레일이 높이를 정한다).")]
        public float stepOffset = 0.15f;
        public float skinWidth = 0.02f;

        [Tooltip("오를 수 있는 경사 각도. 광산 입구 경사로가 29도다 (주행은 높이를 직접 주므로 경사 레일 경로 59도와 무관).")]
        public float slopeLimit = 50f;

        [Header("상호작용 범위 (m)")]
        [Tooltip("수레 인벤 E 와 [타고 출발] 이 되는 거리.")]
        public float interactRange = 3f;

        [Header("레일")]
        [Tooltip("레일 위 자동 주행 속도 (m/s). 걷기 4.5 보다 확실히 빠르고 달리기 7.5 보다는 느리다 (SPEC 14장).")]
        public float railSpeed = 6f;

        /// <summary>몸통 큐브 크기·바닥에서의 높이. 실물(BuildBody)과 고스트(PlacementGhost.ShowCart)가 같은 값을 읽는다.</summary>
        public static readonly Vector3 BodySize = new Vector3(0.60f, 0.675f, 0.66f);
        public const float BodyOffsetY = 0.36f;

        public Inventory Inventory { get; } = new Inventory(Inventory.MinecartSlotCount);

        CharacterController controller;

        // ── 레일 주행 상태 ──
        readonly List<Vector3> path = new List<Vector3>(64);
        readonly List<float> cumulative = new List<float>(64);
        float traveled;
        float pathLength;
        bool traveling;
        IRailRider rider;

        public bool IsTraveling => traveling;
        public IRailRider Rider => rider;

        /// <summary>
        /// 탑승자가 조향을 놓았을 때(ManualSteer≈0) 자동으로 나아갈지. 레버 [출발]/[타고 출발]로 보낸 주행은
        /// true — 무인 수레도 보내야 하니 손을 놓으면 계속 간다. F 로 직접 탄 주행(<see cref="BeginManualRide"/>)은
        /// false — 사람이 밀어야 가고, 손을 놓으면 그 자리에 선다.
        /// </summary>
        public bool AutoAdvance { get; private set; } = true;

        /// <summary>주행이 끝났다(도착). 하역장·UI 가 듣는다.</summary>
        public event Action TravelEnded;

        /// <summary>진단: 마지막 주행에서 실제로 달린 거리(폴리라인 길이).</summary>
        public float LastTravelLength { get; private set; }

        /// <summary>마지막 Move 의 충돌 플래그. 벽에 막혔는지 테스트에서 본다.</summary>
        public CollisionFlags LastCollisionFlags { get; private set; }

        void Awake() => EnsureController();

        /// <summary>
        /// 수레와 플레이어의 레이어. CharacterController.Move 는 <see cref="Physics.IgnoreCollision"/> 을 보지 않고
        /// **레이어 충돌 행렬**만 본다 — 짝 무시로는 1칸 갱도에서 플레이어를 못 지나갔다(테스트에서 스톨). 이름 없는
        /// 사용자 레이어 8·9 를 쓴다. 지형·상점·지면은 Default 라 둘 다 그대로 부딪힌다.
        /// </summary>
        public const int CartLayer = 9;
        public const int PlayerLayer = 8;

        /// <summary>서로 충돌하지 않을 상대(플레이어 CC).</summary>
        Collider ignored;

        public void IgnoreCollisionWith(Collider other)
        {
            ignored = other;
            ApplyCollisionIgnore();
        }

        /// <summary>
        /// 레이어를 매기고 행렬에서 둘을 뗀다. 콜라이더를 껐다 켜도 레이어는 남지만, 세이브 로드·테스트·주행 프레임이
        /// 안전하게 다시 부를 수 있게 멱등으로 둔다 (짝 무시도 덤으로 건다).
        /// </summary>
        public void ApplyCollisionIgnore()
        {
            EnsureController();
            if (ignored == null || controller == null) return;
            gameObject.layer = CartLayer;
            ignored.gameObject.layer = PlayerLayer;
            Physics.IgnoreLayerCollision(CartLayer, PlayerLayer, true);
            if (!controller.enabled || !ignored.enabled || !isActiveAndEnabled) return;
            Physics.IgnoreCollision(controller, ignored, true);
        }

        void OnEnable() => ApplyCollisionIgnore();

        void EnsureController()
        {
            if (controller != null) return;

            controller = GetComponent<CharacterController>();
            controller.height = height;
            controller.radius = radius;
            controller.center = new Vector3(0f, height * 0.5f, 0f);   // 발바닥이 원점
            controller.stepOffset = stepOffset;
            controller.skinWidth = skinWidth;
            controller.slopeLimit = slopeLimit;
        }

        /// <summary>
        /// 눈에 보이는 몸통. 콜라이더는 CharacterController 가 담당하므로 프리미티브의 것은 지운다.
        /// (콜라이더가 둘이면 수레가 자기 자신에 걸린다)
        /// </summary>
        public void BuildBody(Material material)
        {
            if (transform.Find("Body") != null) return;

            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            var boxCollider = body.GetComponent<Collider>();
            if (boxCollider != null)
            {
                boxCollider.enabled = false;   // Destroy 는 프레임 끝까지 미뤄진다 — 그 사이 수레·레이가 걸리지 않게 바로 끈다
                if (Application.isPlaying) Destroy(boxCollider);
                else DestroyImmediate(boxCollider);   // 에디터 배치모드 스크린샷도 이걸 부른다
            }

            body.transform.SetParent(transform, false);
            body.transform.localScale = BodySize;
            body.transform.localPosition = new Vector3(0f, BodyOffsetY, 0f);
            if (material != null) body.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        // --- 설치 위치 ---

        /// <summary>
        /// 발을 이 점에, 몸통을 이 방향으로 놓는다 (설치·세이브 복원). CharacterController 가 켜진 채 position 을 대입하면
        /// 다음 Move 가 옛 위치로 되돌리므로 껐다 켠다 — 에디터 리그처럼 원래 꺼져 있었으면 꺼 둔 채로.
        /// </summary>
        public void Seat(Vector3 foot, Vector3 forward)
        {
            EnsureController();
            bool wasEnabled = controller.enabled;
            if (wasEnabled) controller.enabled = false;
            transform.position = foot;
            forward.y = 0f;
            if (forward.sqrMagnitude > 1e-6f) transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
            if (wasEnabled) controller.enabled = true;
            Physics.SyncTransforms();
            ApplyCollisionIgnore();
        }

        // --- 레일 주행 ---

        /// <summary>
        /// 폴리라인을 따라 달리기 시작한다. 점이 둘 미만이면 false.
        /// 힘·관성 없음 — 매 프레임 진행 거리를 railSpeed·dt 만큼 늘려 그 점으로 CharacterController.Move 한다.
        /// 높이는 레일이 정한다(경사로에서도 중력·미끄러짐 없음).
        /// </summary>
        public bool BeginTravel(List<Vector3> points, IRailRider passenger = null)
        {
            if (!BeginTravelCore(points, passenger)) return false;
            AutoAdvance = true;
            return true;
        }

        /// <summary>
        /// F 로 직접 탄다 — 레버를 거치지 않는다. 경로는 **지금 서 있는 레일 사슬 전체**(양 끝)라 어느 쪽으로도
        /// 몰 수 있고, 진행 거리는 지금 실제 위치에 맞춰(경로 위에서 가장 가까운 점) 시작해 자동으로 나아가지
        /// 않는다 — 탑승자가 W/S 로 밀어야 간다(<see cref="AutoAdvance"/> false).
        /// </summary>
        public bool BeginManualRide(List<Vector3> points, IRailRider passenger)
        {
            Vector3 here = transform.position;
            if (!BeginTravelCore(points, passenger)) return false;
            AutoAdvance = false;
            traveled = NearestTraveled(points, here);
            return true;
        }

        /// <summary>BeginTravel/BeginManualRide 공통 셋업. 점이 둘 미만이면 false.</summary>
        bool BeginTravelCore(List<Vector3> points, IRailRider passenger)
        {
            if (points == null || points.Count < 2) return false;
            EnsureController();

            path.Clear();
            cumulative.Clear();
            float total = 0f;
            for (int i = 0; i < points.Count; i++)
            {
                if (i > 0) total += Vector3.Distance(points[i - 1], points[i]);
                path.Add(points[i]);
                cumulative.Add(total);
            }
            pathLength = total;
            LastTravelLength = total;
            traveled = 0f;
            traveling = true;
            // 주행 중엔 턱 오르기(stepOffset)를 끈다. CharacterController 는 옆으로 쓸기 전에 stepOffset 만큼 캡슐을 들어 올리는데,
            // 45° 경사를 내려올 때 그 0.15 때문에 윗공이 옆 칸의 두 칸 위 블록(y+2)에 걸려 Sides 로 멈췄다 (실측).
            // 레일 경로는 높이를 스스로 정하므로 턱을 오를 일이 없다. 도착하면 되돌린다.
            controller.stepOffset = 0f;
            rider = passenger;
            stalledFrames = 0;
            Stalled = false;
            return true;
        }

        /// <summary>points 중 position 에 가장 가까운 점까지의 누적 거리. 서 있는 위치를 전체 경로의 진행 거리로 옮긴다.</summary>
        static float NearestTraveled(List<Vector3> points, Vector3 position)
        {
            float best = 0f, bestSq = float.MaxValue, cum = 0f;
            for (int i = 0; i < points.Count; i++)
            {
                if (i > 0) cum += Vector3.Distance(points[i - 1], points[i]);
                float sq = (points[i] - position).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = cum; }
            }
            return best;
        }

        /// <summary>주행을 끊는다(도착 처리와 같다). 탄 사람은 내린다.</summary>
        public void EndTravel()
        {
            if (!traveling) return;
            traveling = false;
            if (controller != null) controller.stepOffset = stepOffset;
            var r = rider;
            rider = null;
            r?.OnRideEnded();
            ApplyCollisionIgnore();   // 마지막 OnCartMoved 의 토글 뒤에도 무시가 남아 있어야 내린 자리에서 걸어 나온다
            TravelEnded?.Invoke();
        }

        /// <summary>진행 거리 → 폴리라인 위의 점.</summary>
        Vector3 PointAt(float distance)
        {
            if (distance <= 0f) return path[0];
            if (distance >= pathLength) return path[path.Count - 1];
            for (int i = 1; i < path.Count; i++)
            {
                if (distance > cumulative[i]) continue;
                float segLen = cumulative[i] - cumulative[i - 1];
                float t = segLen > 1e-6f ? (distance - cumulative[i - 1]) / segLen : 1f;
                return Vector3.Lerp(path[i - 1], path[i], t);
            }
            return path[path.Count - 1];
        }

        /// <summary>
        /// 탑승자가 이번 프레임 주는 조향: +1 전진(W) / -1 후진(S) / 0 없음(=자동). 탑승자가 없으면 안 본다 —
        /// 레버 [출발]로 보낸 빈 수레는 늘 자동으로 끝까지 간다. SurfaceInteractor 가 타는 동안 매 프레임 채운다.
        /// </summary>
        public float ManualSteer { get; set; }

        /// <summary>
        /// 주행 한 프레임. **MachineYard.Step 이 부른다** — 수레에는 Update 가 없다. 그래야 추출기·하역장·벨트와
        /// 순서가 고정되고, 테스트가 Step 하나로 전부 굴리며 한 프레임에 두 번 도는 일이 없다.
        /// 목표점에 못 닿는 프레임(벽·플레이어에 막힘)이 이어지면 그 자리에서 멈춘다 — 영원히 "달리는 중" 으로 잠기지 않게.
        /// </summary>
        public void TickTravel(float deltaTime)
        {
            if (!traveling || deltaTime <= 0f) return;
            EnsureController();
            // 탄 사람의 CharacterController 는 프레임마다 껐다 켜지며(OnCartMoved) 그때마다 Unity 가 충돌 무시를 잊는다 —
            // Move 직전에 매번 다시 건다. 안 그러면 위에 앉은 플레이어 캡슐에 자기가 막혀 첫 프레임부터 스톨이다.
            ApplyCollisionIgnore();

            // 탑승자가 W/S 를 누른 프레임은 사람이 몬다(자동 진행을 그 프레임만 대신한다) — 손을 떼면(조향 0)
            // AutoAdvance 가 이어받는다: 레버로 보낸 주행(자동, 탑승자가 없어도)은 계속 나아가고(+1),
            // F 로 직접 탄 주행은 사람이 밀 때만 가므로 그 자리에 선다(0).
            float steer = (rider != null && Mathf.Abs(ManualSteer) > 1e-3f) ? ManualSteer : (AutoAdvance ? 1f : 0f);
            traveled = Mathf.Clamp(traveled + steer * railSpeed * deltaTime, 0f, pathLength);
            Vector3 target = PointAt(traveled);
            LastTravelTarget = target;
            Vector3 delta = target - transform.position;

            // 후진 중엔 방향을 돌리지 않는다 — 레일 차량은 앞뒤 어느 쪽으로 미끄러져도 같은 모습이다(A/D 가 없어
            // 옆을 볼 일도 없다). 돌리면 방향이 바뀔 때마다 몸통이 홱 뒤집힌다.
            if (steer > 0f)
            {
                Vector3 look = delta;
                look.y = 0f;
                if (look.sqrMagnitude > 1e-6f)
                    transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
            }

            Vector3 before = transform.position;
            LastCollisionFlags = controller.Move(delta);
            rider?.OnCartMoved(transform.position);

            // 스톨 가드: 요청한 만큼의 10% 도 못 움직인 프레임이 30번 이어지면 막힌 것이다.
            float wanted = delta.magnitude, got = (transform.position - before).magnitude;
            if (wanted > 1e-4f && got < wanted * 0.1f) stalledFrames++; else stalledFrames = 0;
            if (stalledFrames >= StallFrames)
            {
                Stalled = true;
                Debug.LogWarning($"[수레] 레일이 막혀 {traveled:0.0}/{pathLength:0.0}m 에서 멈춘다 (충돌 {LastCollisionFlags})");
                EndTravel();
                return;
            }

            // 도착은 **끝점을 실제로 밟았을 때**. 수동으로 후진해 시작 쪽 끝(0)으로 되돌아가는 것은 도착이 아니다 —
            // 그냥 거기서 멈춘다(0 밑으로는 Clamp 가 막는다). 진행 거리만 보면 막힌 채 끝에서 3m(스톨 30프레임분)
            // 안이면 스톨 판정 전에 "정상 도착" 으로 끝나 왜 못 미쳤는지 알 수 없다 — 끝점에 못 닿으면 스톨 가드가 이어서 판정한다.
            // F 로 직접 탄 주행(AutoAdvance=false)은 "도착" 이 없다 — 경로가 사슬 전체(양 끝)라 끝에 닿아도
            // 그냥 거기서 멈출 뿐이고, 내리는 것은 오직 F(SurfaceInteractor.DismountCart)뿐이다.
            if (AutoAdvance && traveled >= pathLength && (transform.position - path[path.Count - 1]).sqrMagnitude < ArriveTolerance * ArriveTolerance)
                EndTravel();
        }

        /// <summary>끝점에 이만큼 안이면 도착이다.</summary>
        public const float ArriveTolerance = 0.05f;

        /// <summary>연속으로 이만큼 못 움직이면 막힌 것으로 본다 (60fps 에서 0.5초).</summary>
        public const int StallFrames = 30;
        int stalledFrames;

        /// <summary>마지막 주행이 막혀서 끝났는가 (도착이 아니라).</summary>
        public bool Stalled { get; private set; }

        /// <summary>진단용: 마지막 TickTravel 의 목표점과 진행 거리.</summary>
        public Vector3 LastTravelTarget { get; private set; }
        public float Traveled => traveled;

        // --- 상호작용 ---

        public bool InRange(Vector3 point)
        {
            Vector3 d = transform.position - point;
            d.y = 0f;
            return d.magnitude <= interactRange;
        }

        public override string ToString() =>
            $"수레 {Inventory.TotalCount()}/{Inventory.Capacity}개 " +
            $"({Inventory.UsedSlots()}/{Inventory.SlotCount}칸)" +
            (traveling ? $" 주행 중 {traveled:0.0}/{pathLength:0.0}m" : "");
    }
}
