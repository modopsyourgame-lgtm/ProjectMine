using System.Collections.Generic;
using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 자유 주행 차량 한 대 (ATV·소형 트럭·대형 트럭). <see cref="Minecart"/> 가 레일 위의 점이라면 이쪽은 **WASD + 마우스로 지형을 달리는** 직립 CharacterController 다.
    /// 종류당 한 대뿐이고 실체는 <see cref="VehicleYard"/> 가 시작할 때 3개를 만들어 꺼 둔다(수레 BuildCart 선례) — 설치/철거는 켜고 끄는 것이다.
    ///
    /// **무엇이 어디 있나.** 움직임(조향·가속·경사·턱·접지·스톨·설치물/차량 밀어내기)은 <see cref="VehicleMotor"/>, 수치는 전부 <see cref="VehicleSpec"/>, 설치·철거·복원·조회는 <see cref="VehicleYard"/>.
    /// 이 컴포넌트는 그 셋을 잇는 몸이다: CharacterController 소유, 레이어, 명세 크기 상자 자리표시자, 인벤, 좌석, 범위 질의, 조준용 레이캐스트.
    ///
    /// **CC 설정은 한 번 복사하고 마는 게 아니다** (수레의 <c>EnsureController</c> 는 한 번만 복사해 값이 바뀌면 어긋났다 — H17). 모터가 매 틱 <see cref="VehicleSpec"/> 에서 만든 파라미터를 CC 에 다시 써 넣고,
    /// <see cref="SyncFromSpec"/> 이 설치·복원 때 파라미터 자체를 표에서 다시 읽는다.
    ///
    /// 레이어 10(<see cref="PhysicsLayers.Vehicle"/>) — 플레이어·수레·다른 차량과 충돌하지 않고 지형·지상·박스와만 부딪힌다. 시각 상자는 콜라이더가 없다(있으면 자기 CC 에 걸린다).
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class Vehicle : MonoBehaviour
    {
        /// <summary>E(인벤)·F(탑승/하차)·X(철거)가 되는 거리 — **차체 가장자리**(유효 반지름 r+skin)에서 수평 3m. 수레의 발 기준 3m 와 같은 3m 다.</summary>
        public const float InteractRange = 3f;

        /// <summary>이 속도(m/s)를 넘으면 "달리는 중" 이다. 달리는 차량은 인벤을 열 수도, 걷을 수도 없다.</summary>
        public const float MovingSpeed = 0.5f;

        /// <summary>지형이 바뀐 뒤 서 있는 차량이 재안착하려고 Tick 을 이어 돌리는 프레임 수 — 콜라이더가 <see cref="Voxel.VoxelWorld.Revision"/> 보다 한 프레임 늦게 갱신되기 때문에 한 번이 아니라 몇 번 더 본다.</summary>
        public const int RestFrames = 4;

        public VehicleKind Kind { get; private set; }

        /// <summary>차량 인벤 (ATV 15칸 …). 칸 수는 <see cref="VehicleSpec.SlotCount"/>.</summary>
        public Inventory Inventory { get; private set; }

        public VehicleMotor Motor { get; private set; }
        public CharacterController Controller { get; private set; }

        /// <summary>
        /// 이번 프레임 운전 입력. **인터랙터가 매 프레임 채운다** — 모달·일시정지 중에는 0 으로 둬서 조향이 얼어붙은 채 계속 달리지 않게 한다.
        /// <see cref="VehicleYard.Step"/> 이 이걸 <see cref="Tick"/> 에 넣는다. 결정적 테스트는 이 필드를 거치지 않고 <see cref="Tick"/> 에 입력을 직접 준다.
        /// </summary>
        public VehicleInput Input;

        /// <summary>플레이어가 타고 있는가. 인터랙터(탑승/하차)가 세운다. 타고 있으면 철거도 안 되고 서 있어도 매 프레임 Tick 한다.</summary>
        public bool IsRidden { get; set; }

        public string DisplayName => VehicleSpec.DisplayName(Kind);

        /// <summary>**설치돼 있는가** (실체가 켜져 있는가). 인벤에 든 차량은 꺼져 있다.</summary>
        public bool IsPlaced => gameObject.activeSelf;

        // ── 상태 (모터가 정한다) ──

        /// <summary>부호 있는 전진 속도 (m/s). 후진이면 음수.</summary>
        public float Speed => Motor != null ? Motor.Speed : 0f;

        /// <summary>달리는 중인가 (|속도| &gt; <see cref="MovingSpeed"/>).</summary>
        public bool IsMoving => Mathf.Abs(Speed) > MovingSpeed;

        /// <summary>운전자가 가려는데 막혔다 (스톨 가드 — 속도를 누르지는 않는다). 안내만 띄운다.</summary>
        public bool Blocked => Motor != null && Motor.Blocked;

        public float HeadingDeg => Motor != null ? Motor.HeadingDeg : transform.eulerAngles.y;

        /// <summary>발바닥 위치 (CharacterController 원점). 땅 위에 서면 지면 + skin 이다.</summary>
        public Vector3 Foot => transform.position;

        /// <summary>
        /// 마지막으로 땅에 닿아 있던 발 위치. 놓는 순간(<see cref="Seat"/>)은 그 자리이고, 이후 접지한 <see cref="Tick"/> 마다 갱신된다.
        /// **낙하 구제용**이다: 차가 지상 평지·경계 케이지 가장자리를 넘어 월드 밖으로 떨어지면 <see cref="VehicleYard"/> 가 이 자리로 되돌린다.
        /// </summary>
        public Vector3 LastGroundedFoot { get; private set; }

        /// <summary>운전석 눈높이 (발 기준, m).</summary>
        public float EyeHeight => VehicleSpec.EyeHeight(Kind);

        /// <summary>발자국 원의 반지름 = 충돌 유효 반지름 r + skin = 유효 폭 E / 2. 상호작용 거리·설치물 칸 점유·차량끼리 간격이 이 반지름을 쓴다.</summary>
        public float Footprint => VehicleSpec.EffectiveWidth(Kind) * 0.5f;

        // ── 지형 변화 재안착 (VehicleYard 가 쓴다) ──

        int wakeFrames;

        /// <summary>마지막으로 본 <see cref="Voxel.VoxelWorld.Revision"/>. 달라지면 지형이 바뀐 것이다.</summary>
        public int SeenRevision { get; set; }

        /// <summary>앞으로 몇 프레임 더 Tick 을 돌려야 하는가 (재안착).</summary>
        public int WakeFramesLeft => wakeFrames;

        /// <summary>서 있는 차량도 한동안 Tick 을 돌려 재안착하게 한다 (설치 직후 · 지형이 바뀐 뒤).</summary>
        public void Wake(int frames = RestFrames) => wakeFrames = Mathf.Max(wakeFrames, frames);

        /// <summary>
        /// 이번 프레임에 Tick 이 필요한가. 탑승 중 · 입력이 있다 · 아직 움직인다 · 공중에 떠 있다(떨어지는 중) · 재안착 대기 중이면 필요하다.
        /// 아니면 서 있는 차량은 아무것도 안 한다 — 매 프레임 CharacterController.Move 를 돌릴 이유가 없다(수레도 서 있는 동안 아무것도 안 한다).
        /// </summary>
        public bool NeedsTick =>
            IsRidden || Input.Move.sqrMagnitude > 1e-6f || Mathf.Abs(Speed) > 0.001f || !Controller.isGrounded || wakeFrames > 0;

        // ── 조립 ──

        void Awake() => Controller = GetComponent<CharacterController>();

        void OnEnable()
        {
            if (Controller == null) return;
            PhysicsLayers.Ensure();
            gameObject.layer = PhysicsLayers.Vehicle;
        }

        /// <summary>
        /// 종류를 정하고 몸을 만든다: 인벤, CharacterController 설정, 모터, 상자 자리표시자. 한 번만 부른다.
        /// <paramref name="bodyMaterial"/> 은 몸통, <paramref name="markerMaterial"/> 은 앞쪽 방향 표식 — 없으면 몸통 재질을 쓴다(둘이 같아 표식이 안 보일 뿐).
        /// </summary>
        public void Configure(VehicleKind kind, Material bodyMaterial = null, Material markerMaterial = null)
        {
            Kind = kind;
            Inventory = new Inventory(VehicleSpec.SlotCount(kind));
            if (Controller == null) Controller = GetComponent<CharacterController>();
            PhysicsLayers.Ensure();
            gameObject.layer = PhysicsLayers.Vehicle;
            SyncFromSpec();
            BuildBody(bodyMaterial, markerMaterial != null ? markerMaterial : bodyMaterial);
        }

        /// <summary>
        /// 모터 파라미터를 <see cref="VehicleSpec"/> 에서 다시 읽고 CharacterController 에 바로 쓴다. 설치·복원(<see cref="Seat"/>)이 매번 부른다 — 표의 값이 바뀌어도 어긋나지 않게.
        /// 질의 마스크도 행렬에서 다시 도출한다(<see cref="PhysicsLayers.MaskFor"/>): 차량이 실제로 부딪히는 레이어(지형·지상·박스)만 본다 — 수레·플레이어·다른 차량 CC 를 지면으로 잡지 않는다.
        /// </summary>
        public void SyncFromSpec()
        {
            var p = VehicleMotorParams.For(Kind);
            if (Motor == null)
            {
                Motor = new VehicleMotor(Controller, p);
            }
            else Motor.Reconfigure(p);
            Motor.QueryMask = PhysicsLayers.VehicleMask();
        }

        /// <summary>
        /// 눈에 보이는 몸통 — **명세 크기 상자 자리표시자**(새 3D 에셋 금지). 폭 x 높이 x 길이 = <see cref="VehicleSpec.BodySize"/>, 앞(+z)에 작은 방향 표식 상자 하나.
        /// 콜라이더는 만들자마자 끈 뒤 지운다(<see cref="Minecart.BuildBody"/> 와 같다) — 둘이면 차가 자기 상자에 걸린다.
        /// 상자는 발 skin 만큼 내려 앉힌다: CC 는 지면 위 skin 에 서므로 그대로 두면 바퀴가 skin 만큼 떠 보인다.
        /// 충돌 몸체는 명세 폭의 85% 라 좁은 굴에서는 상자가 벽을 0.15~0.25m 파고든 것처럼 보인다 (실제 모델이 오면 다시 정한다).
        /// </summary>
        void BuildBody(Material body, Material marker)
        {
            if (transform.Find("Body") != null) return;

            Vector3 size = VehicleSpec.BodySize(Kind);
            float skin = VehicleSpec.SkinWidth(Kind);

            var box = MakeBox("Body", body);
            box.localScale = size;
            box.localPosition = new Vector3(0f, BodyCenterOffsetY(Kind), 0f);

            // 방향 표식: 지붕 앞쪽 가장자리의 납작한 상자. 폭 절반, 높이 0.25, 길이 0.4 — 어느 쪽이 앞인지만 알아보면 된다.
            var mark = MakeBox("Marker", marker);
            mark.localScale = new Vector3(size.x * 0.5f, 0.25f, 0.4f);
            mark.localPosition = new Vector3(0f, size.y - skin + 0.125f, size.z * 0.5f - 0.3f);
        }

        Transform MakeBox(string boxName, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = boxName;
            var boxCollider = go.GetComponent<Collider>();
            if (boxCollider != null)
            {
                boxCollider.enabled = false;   // Destroy 는 프레임 끝까지 미뤄진다 — 그 사이 차량·레이가 걸리지 않게 바로 끈다
                if (Application.isPlaying) Destroy(boxCollider);
                else DestroyImmediate(boxCollider);   // 에디터 배치모드 스크린샷도 이걸 부른다
            }
            go.transform.SetParent(transform, false);
            if (material != null) go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return go.transform;
        }

        // ── 놓기 ──

        /// <summary>
        /// 발을 이 점에, 차체를 이 방향(yaw, 도)으로 놓는다 (설치·세이브 복원). CharacterController 를 껐다 켜고(켜진 채 position 을 대입하면 다음 Move 가 옛 위치로 되돌린다)
        /// <c>Physics.SyncTransforms()</c> 를 부르고(autoSyncTransforms 꺼짐) 레이어를 다시 적용한다. 모터 상태(속도·세로 속도·막힘)는 비운다.
        /// 놓은 직후 몇 프레임 Tick 을 돌려 지면에 앉힌다.
        /// </summary>
        public void Seat(Vector3 foot, float yawDeg)
        {
            if (Controller == null) Controller = GetComponent<CharacterController>();
            PhysicsLayers.Ensure();
            gameObject.layer = PhysicsLayers.Vehicle;
            // 겹침 복구는 반드시 켜 둔다 (스파이크 E5: 끄면 지형 껍질에 조금만 겹쳐도 껍질을 뚫고 영구 추락한다). 값은 CharacterController 인스턴스마다 읽히지만 **끈 효과는 세션에 이어진다** —
            // 3d 실측: 측정 테스트(E5)가 끈 채 둔 세션에서 새로 만든 차량이 설치 직후 40프레임 내내 떨어졌다(사람이 판 갱도 바닥에 놓은 187곳 중 42곳). 놓을 때마다 다시 켠다.
            Controller.enableOverlapRecovery = true;
            SyncFromSpec();
            LastGroundedFoot = foot;   // 놓을 수 있다고 검사를 통과한 자리 — 접지한 Tick 이 오기 전에 떨어져도 되돌아올 곳이 있다
            Motor.Teleport(foot, yawDeg);
            Input = default;
            Wake();
        }

        // ── 운전 ──

        /// <summary>
        /// 한 프레임. 입력은 **인자로 받는다** — 키보드를 읽는 접착부(인터랙터가 <see cref="Input"/> 을 채운다)와 모터 사이의 결정적 이음매다.
        /// 모터가 dt 를 0.05 로 자른다.
        /// </summary>
        public void Tick(in VehicleInput input, float dt)
        {
            if (wakeFrames > 0) wakeFrames--;
            TickCount++;
            Motor.Tick(input, dt);
            if (Controller.isGrounded && CenterSupported()) LastGroundedFoot = transform.position;
        }

        /// <summary>
        /// 캡슐 축 바로 밑에 지면이 있는가. 가장자리에 걸쳐 간신히 닿은 자리(캡슐 중심이 허공 위)를 "마지막 접지 자리" 로 적어 두면 되돌려 놓아도 가장자리에서 미끄러져 다시 떨어진다 —
        /// 축 밑에 지면이 있는 자리만 구제 자리로 삼는다 (몸이 가장자리 밖으로 최대 반지름만큼 나가 있어도 접촉 법선이 위를 보는 안정된 자리다).
        /// </summary>
        bool CenterSupported() =>
            Physics.Raycast(transform.position + Vector3.up * 0.5f, Vector3.down, 0.8f, Motor.QueryMask, QueryTriggerInteraction.Ignore);

        /// <summary>지금까지 <see cref="Tick"/> 을 돈 횟수 (진단·테스트용 — 서 있는 차량이 아무것도 안 한다는 것을 센다).</summary>
        public int TickCount { get; private set; }

        /// <summary>CharacterController 의 접촉 콜백은 같은 GameObject 의 MonoBehaviour 에만 온다 — 모터가 발밑 면의 법선을 기억하게 넘겨 준다.</summary>
        void OnControllerColliderHit(ControllerColliderHit hit) => Motor?.OnControllerHit(hit);

        /// <summary>낀 차를 위로 들어 올려 한 뼘 앞으로 옮긴다 (모터 <see cref="VehicleMotor.Unstick"/>). 어디도 안 비면 false — 그때는 X 철거로 회수한다.</summary>
        public bool Unstick() => Motor != null && Motor.Unstick();

        // ── 조회 ──

        /// <summary>이 점이 차체 가장자리 <see cref="InteractRange"/> 안인가 (수평). 차량이 클수록 중심에서 더 멀어도 닿는다.</summary>
        public bool InRange(Vector3 point) => EdgeDistance(point) <= InteractRange;

        /// <summary>점에서 차체 가장자리까지의 수평 거리 (m). 발자국 원 안이면 음수.</summary>
        public float EdgeDistance(Vector3 point)
        {
            Vector3 d = transform.position - point;
            d.y = 0f;
            return d.magnitude - Footprint;
        }

        /// <summary>
        /// 조준 레이가 이 차량을 맞히는가 — CharacterController.Raycast (지형 레이는 차를 못 본다). 꺼져 있으면 false.
        /// 맞은 점은 캡슐 겉면이다 (시각 상자와 다를 수 있다).
        ///
        /// **캡슐이 못 맞힌 레이는 눈에 보이는 상자(명세 크기 자리표시자)로 한 번 더 본다.** 충돌 몸체는 명세 폭의 85% 이고 PhysX 프록시는 그것의 80% 라
        /// 상자 가장자리를 겨눠도 캡슐은 빗나간다 — 보이는 곳을 겨눴는데 "철거할 것을 조준하라" 가 뜨는 일이 없게 한다. 캡슐이 맞혔으면 캡슐 결과를 그대로 쓴다
        /// (이때 <c>hit.collider</c> 는 이 CharacterController 다. 상자 판정일 때는 null 이고 거리·점·법선만 채운다).
        /// </summary>
        public bool Raycast(Ray ray, float maxDistance, out RaycastHit hit)
        {
            hit = default;
            if (!IsPlaced || Controller == null || !Controller.enabled) return false;
            if (Controller.Raycast(ray, out hit, maxDistance)) return true;
            return RaycastBody(ray, maxDistance, out hit);
        }

        /// <summary>눈에 보이는 상자(<see cref="BodyCenterOffsetY"/> 높이에 선 <see cref="VehicleSpec.BodySize"/>, 차체 방향으로 돎)에 대한 레이 판정. 레이 시작점이 상자 안이면 빗나간 것으로 본다(Collider.Raycast 와 같다).</summary>
        bool RaycastBody(Ray ray, float maxDistance, out RaycastHit hit)
        {
            hit = default;
            Quaternion inverse = Quaternion.Inverse(transform.rotation);
            Vector3 origin = inverse * (ray.origin - transform.position);
            Vector3 direction = inverse * ray.direction;
            Vector3 size = VehicleSpec.BodySize(Kind);
            var bounds = new Bounds(new Vector3(0f, BodyCenterOffsetY(Kind), 0f), size);
            if (bounds.Contains(origin)) return false;
            if (!bounds.IntersectRay(new Ray(origin, direction), out float distance) || distance > maxDistance) return false;

            Vector3 rel = origin + direction * distance - bounds.center;
            float ax = Mathf.Abs(rel.x) / (size.x * 0.5f), ay = Mathf.Abs(rel.y) / (size.y * 0.5f), az = Mathf.Abs(rel.z) / (size.z * 0.5f);
            Vector3 normal = ax >= ay && ax >= az ? new Vector3(Mathf.Sign(rel.x), 0f, 0f)
                           : ay >= az ? new Vector3(0f, Mathf.Sign(rel.y), 0f)
                           : new Vector3(0f, 0f, Mathf.Sign(rel.z));
            hit.distance = distance;
            hit.point = ray.origin + ray.direction * distance;
            hit.normal = transform.rotation * normal;
            return true;
        }

        /// <summary>시각 상자 중심의 발 기준 높이 (m) — <see cref="BuildBody"/> 가 상자를 놓는 높이이고 설치 고스트가 같은 값을 쓴다. 상자는 CC 가 지면 위 skin 에 서므로 skin 만큼 내려 앉힌다.</summary>
        public static float BodyCenterOffsetY(VehicleKind kind) => VehicleSpec.BodyHeight(kind) * 0.5f - VehicleSpec.SkinWidth(kind);

        /// <summary>그 자리에서 즉시 멈추고 운전 입력을 비운다 (F 로 내릴 때 — 차가 관성으로 더 미끄러지지 않게).</summary>
        public void Halt()
        {
            Input = default;
            Motor?.Halt();
        }

        // ── 점유 칸 ──

        /// <summary>발자국 원이 이 칸 열(x, z)과 겹치는가 — 모터의 설치물 밀어내기와 같은 판정(<c>d &lt; ρ</c>)이다.</summary>
        public static bool FootprintTouchesColumn(Vector3 foot, float rho, int cellX, int cellZ)
        {
            float qx = Mathf.Clamp(foot.x, cellX, cellX + 1), qz = Mathf.Clamp(foot.z, cellZ, cellZ + 1);
            float dx = foot.x - qx, dz = foot.z - qz;
            return dx * dx + dz * dz < rho * rho;
        }

        /// <summary>
        /// 차량 y 구간이 걸치는 칸 y 범위 [y0, y1]. 모터의 설치물 질의와 같은 식이다: 발 위 0.25m 부터(발이 정수 아래로 살짝 내려간 경사에서 바로 아래 칸을 안 잡는다) 유효 높이 끝까지.
        /// </summary>
        public static void CellYRange(Vector3 foot, VehicleKind kind, out int y0, out int y1)
        {
            y0 = Mathf.FloorToInt(foot.y + 0.25f);
            y1 = Mathf.FloorToInt(foot.y + VehicleSpec.EffectiveHeight(kind) - 0.001f);
        }

        /// <summary>
        /// 이 위치에 서면 차량이 차지하는 칸들 (발자국 원 r+skin 이 걸치는 칸 열 x 차량 y 구간). into 를 비우고 채운다.
        /// <paramref name="shrink"/> 는 발자국 반지름에서 뺄 허용치(m)다 — 세이브 복원이 쓴다: 모터는 설치물에 0.5mm 이내로 파고든 것을 풀린 것으로 보므로(<c>bestPen &lt;= 0.0005</c>),
        /// 벽에 바짝 붙여 세운 차가 저장→불러오기에서 "벽 안" 으로 거부되지 않게 한다. 설치 판정은 0(엄격)이다.
        /// </summary>
        public static int OccupiedCells(Vector3 foot, VehicleKind kind, List<Vector3Int> into, float shrink = 0f)
        {
            into.Clear();
            float rho = VehicleSpec.EffectiveWidth(kind) * 0.5f - shrink;
            CellYRange(foot, kind, out int y0, out int y1);
            int x0 = Mathf.FloorToInt(foot.x - rho), x1 = Mathf.FloorToInt(foot.x + rho);
            int z0 = Mathf.FloorToInt(foot.z - rho), z1 = Mathf.FloorToInt(foot.z + rho);
            for (int cx = x0; cx <= x1; cx++)
            for (int cz = z0; cz <= z1; cz++)
            {
                if (!FootprintTouchesColumn(foot, rho, cx, cz)) continue;
                for (int cy = y0; cy <= y1; cy++) into.Add(new Vector3Int(cx, cy, cz));
            }
            return into.Count;
        }

        /// <summary>이 칸을 차량이 차지하고 있는가 (<see cref="OccupiedCells"/> 를 만들지 않고 한 칸만 묻는다 — 설치 판정이 칸마다 부른다).</summary>
        public bool Occupies(Vector3Int cell)
        {
            Vector3 foot = transform.position;
            CellYRange(foot, Kind, out int y0, out int y1);
            if (cell.y < y0 || cell.y > y1) return false;
            return FootprintTouchesColumn(foot, Footprint, cell.x, cell.z);
        }

        public override string ToString() =>
            $"{DisplayName} {(IsPlaced ? $"@ {transform.position:0.0} 속도 {Speed:0.0}" : "(인벤)")}" +
            (Inventory != null ? $" 인벤 {Inventory.TotalCount()}개" : "");
    }
}
