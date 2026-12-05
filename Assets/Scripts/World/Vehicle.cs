using System.Collections.Generic;
using ProjectMine.Items;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>
    /// 자유 주행 차량 한 대 (ATV·소형 트럭·대형 트럭). <see cref="Minecart"/> 가 레일 위의 점이라면 이쪽은 **WASD로 지형을 달리는** 직립 CharacterController 다.
    /// 종류당 한 대뿐이고 실체는 <see cref="VehicleYard"/> 가 시작할 때 3개를 만들어 꺼 둔다(수레 BuildCart 선례) — 설치/철거는 켜고 끄는 것이다.
    ///
    /// **무엇이 어디 있나.** 움직임(조향·가속·경사·턱·접지·스톨·설치물/차량 밀어내기)은 <see cref="VehicleMotor"/>, 수치는 전부 <see cref="VehicleSpec"/>, 설치·철거·복원·조회는 <see cref="VehicleYard"/>.
    /// 이 컴포넌트는 그 셋을 잇는 몸이다: CharacterController, 레이어, 차량 모델, 인벤, 좌석, 범위 질의, 조준용 레이캐스트.
    ///
    /// **CC 설정은 한 번 복사하고 마는 게 아니다** (수레의 <c>EnsureController</c> 는 한 번만 복사해 값이 바뀌면 어긋났다 — H17). 모터가 매 틱 <see cref="VehicleSpec"/> 에서 만든 파라미터를 CC 에 다시 써 넣고,
    /// <see cref="SyncFromSpec"/> 이 설치·복원 때 파라미터 자체를 표에서 다시 읽는다.
    ///
    /// 레이어 10(<see cref="PhysicsLayers.Vehicle"/>) — 플레이어·수레·다른 차량과 충돌하지 않고 지형·지상·박스와만 부딪힌다. 시각 몸체에는 별도 콜라이더가 없다(있으면 자기 CC 에 걸린다).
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

        const float VisualTiltTime = 0.22f;
        const float VisualContactGrace = 0.12f;
        const float WheelSteerDegrees = 26f;
        const float WheelSteerTime = 0.09f;
        static readonly string[] WheelPartNames = { "WheelFrontLeft", "WheelFrontRight", "WheelRearLeft", "WheelRearRight" };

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
        public bool IsRidden
        {
            get => isRidden;
            set
            {
                isRidden = value;
                if (driver != null) driver.SetActive(value);
            }
        }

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

        /// <summary>3인칭 추적 높이 (차량 발 기준, m).</summary>
        public float EyeHeight => VehicleSpec.EyeHeight(Kind);

        /// <summary>숨겨진 상태에서도 표시 운전자와 같은 위치를 쓰는 운전석 눈.</summary>
        public Vector3 DriverEye => driver != null ? driver.transform.TransformPoint(driverEyeOffset)
            : transform.TransformPoint(Vector3.up * EyeHeight);

        internal void HideDriverFromRideCamera(bool hide)
        {
            bool show = IsRidden && !hide;
            if (driver != null && driver.activeSelf != show) driver.SetActive(show);
        }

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
        /// 종류를 정하고 인벤, CharacterController, 모터와 외형을 만든다. 한 번만 부른다.
        /// 모델이 없을 때 <paramref name="bodyMaterial"/>과 <paramref name="markerMaterial"/>로 자리표시자를 그린다.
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

        Mesh bodyMesh;
        Material modelMaterial;
        Material glassMaterial;
        Material driverMaterial;
        Transform bodyTransform;
        GameObject driver;
        bool isRidden;
        readonly List<WheelVisual> wheels = new(4);
        float visualSteer;
        Vector3 visualUp = Vector3.up;
        float visualAirTime;
        float lastVisualSpeed;
        Vector2 visualLean;
        Vector2 visualLeanVelocity;

        /// <summary>경사 기울기에 더한 표시 피치(x)와 롤(y), 단위는 도다.</summary>
        public Vector2 VisualLeanDegrees => visualLean;

        sealed class WheelVisual
        {
            public Transform Pivot;
            public float Radius;
            public bool Front;
            public float Roll;
        }

        void BuildBody(Material body, Material marker)
        {
            if (bodyTransform != null || TryBuildModel(body)) return;

            // 모델이 없으면 Unity 캡슐의 반구를 등비로 키우고 가운데 직선 구간을 조절한다.
            var placeholder = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            placeholder.name = "Body";
            var collider = placeholder.GetComponent<Collider>();
            collider.enabled = false;
            if (Application.isPlaying) Destroy(collider);
            else DestroyImmediate(collider);

            Vector3 size = VehicleSpec.BodySize(Kind);
            bodyTransform = placeholder.transform;
            bodyTransform.SetParent(transform, false);
            bodyTransform.localPosition = Vector3.up * BodyCenterOffsetY(Kind);
            bodyTransform.localScale = size;

            var meshFilter = placeholder.GetComponent<MeshFilter>();
            bodyMesh = Instantiate(meshFilter.sharedMesh);
            meshFilter.sharedMesh = bodyMesh;
            var vertices = bodyMesh.vertices;
            float diameterRatio = size.x / size.y;
            for (int i = 0; i < vertices.Length; i++)
            {
                float y = vertices[i].y;
                float segment = Mathf.Clamp(y, -0.5f, 0.5f);
                vertices[i].y = (y - segment) * diameterRatio + segment * (1f - diameterRatio);
            }
            var normals = bodyMesh.normals;
            for (int i = 0; i < normals.Length; i++)
                normals[i] = Vector3.Scale(normals[i], size).normalized;
            bodyMesh.normals = normals;
            bodyMesh.vertices = vertices;
            bodyMesh.RecalculateBounds();

            var renderer = placeholder.GetComponent<MeshRenderer>();
            var triangles = bodyMesh.triangles;
            var bodyTriangles = new List<int>(triangles.Length);
            var markerTriangles = new List<int>();
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                Vector3 center = (vertices[a] + vertices[b] + vertices[c]) / 3f;
                var region = center.z > 0.25f && center.y > 0.15f && Mathf.Abs(center.x) < 0.2f
                    ? markerTriangles : bodyTriangles;
                region.Add(a);
                region.Add(b);
                region.Add(c);
            }
            bodyMesh.subMeshCount = 2;
            bodyMesh.SetTriangles(bodyTriangles, 0, false);
            bodyMesh.SetTriangles(markerTriangles, 1, false);
            Material bodyMaterial = body ?? renderer.sharedMaterial;
            renderer.sharedMaterials = new[] { bodyMaterial, marker ?? bodyMaterial };
        }

        bool TryBuildModel(Material body)
        {
            string path = $"VehicleModels/{Kind}";
            var source = Resources.Load<GameObject>(path);
            var texture = Resources.Load<Texture2D>(path + "_BaseColor");
            if (source == null || texture == null) return false;

            var visual = new GameObject("Body");
            var root = visual.transform;
            root.SetParent(transform, false);
            var model = new GameObject("Model").transform;
            model.SetParent(root, false);
            AddModelPart(source, model, "Chassis");
            var wheelParts = new GameObject[WheelPartNames.Length];
            for (int i = 0; i < WheelPartNames.Length; i++)
                wheelParts[i] = AddModelPart(Resources.Load<GameObject>(path + "_" + WheelPartNames[i]), model, WheelPartNames[i]);
            var glass = AddModelPart(Resources.Load<GameObject>(path + "_Glass"), model, "Glass");

            var meshes = model.GetComponentsInChildren<MeshFilter>(true);
            Bounds bounds = ModelBounds(root, meshes);
            Vector3 size = VehicleSpec.BodySize(Kind);
            if (bounds.size.x <= 0f || bounds.size.y <= 0f || bounds.size.z <= 0f)
            {
                DestroyVisual(visual);
                return false;
            }

            bodyTransform = root;
            root.localPosition = Vector3.up * BodyCenterOffsetY(Kind);
            float scale = Mathf.Min(size.x / bounds.size.x, size.y / bounds.size.y);
            root.localScale = Vector3.one * scale;
            model.localPosition -= bounds.center + Vector3.up * ((size.y / scale - bounds.size.y) * 0.5f);
            modelMaterial = TexturedMaterial(body, texture, $"{Kind} Meshy");
            foreach (var renderer in model.GetComponentsInChildren<MeshRenderer>(true))
                renderer.sharedMaterial = modelMaterial;
            if (glass != null)
            {
                glassMaterial = new Material(modelMaterial) { color = new Color(0.78f, 0.88f, 1f, 0.23f) };
                SurfaceWorld.ConfigureTransparentMaterial(glassMaterial);
                foreach (var renderer in glass.GetComponentsInChildren<MeshRenderer>(true))
                    renderer.sharedMaterial = glassMaterial;
            }
            for (int i = 0; i < wheelParts.Length; i++)
                if (wheelParts[i] != null) AddWheel(wheelParts[i].transform, root, scale, i < 2);
            BuildDriver(root, scale);
            return true;
        }

        static GameObject AddModelPart(GameObject source, Transform parent, string partName)
        {
            if (source == null) return null;
            var part = Instantiate(source, parent, false);
            part.name = partName;
            return part;
        }

        void AddWheel(Transform mesh, Transform root, float scale, bool front)
        {
            Bounds bounds = ModelBounds(root, mesh.GetComponentsInChildren<MeshFilter>(true));
            var pivot = new GameObject(mesh.name + "Pivot").transform;
            pivot.SetParent(root, false);
            pivot.localPosition = bounds.center;
            mesh.SetParent(pivot, true);
            wheels.Add(new WheelVisual
            {
                Pivot = pivot,
                Radius = bounds.extents.y * scale,
                Front = front,
            });
        }

        // Driver.obj의 정사영에서 읽은 기준점. 앉은 모델의 발목·무릎·엉덩이·맨정수리 길이를 펴서 신장을 환산한다.
        const float DriverMeshSole = -0.474854f;
        const float DriverMeshHelmet = 0.476318f;
        static readonly Vector3 DriverMeshAnkle = new(0f, -0.397f, 0.115f);
        static readonly Vector3 DriverMeshKnee = new(0f, -0.061f, 0.142f);
        static readonly Vector3 DriverMeshHip = new(0f, -0.106f, -0.155f);
        static readonly Vector3 DriverMeshCrown = new(0f, 0.416f, 0.063f);
        static readonly Vector3 DriverMeshSeat = new(0f, -0.158f, -0.162f);
        static readonly Vector3 DriverMeshEyes = new(0f, 0.326f, 0.115f);
        static readonly float DriverMeshStature = DriverMeshAnkle.y - DriverMeshSole
            + Vector3.Distance(DriverMeshAnkle, DriverMeshKnee)
            + Vector3.Distance(DriverMeshKnee, DriverMeshHip)
            + Vector3.Distance(DriverMeshHip, DriverMeshCrown);

        Vector3 driverEyeOffset;

        void BuildDriver(Transform root, float vehicleScale)
        {
            const string path = "VehicleModels/Driver";
            var prefab = Resources.Load<GameObject>(path);
            var texture = Resources.Load<Texture2D>(path + "_BaseColor");
            if (prefab == null || texture == null) return;

            driver = new GameObject("Driver");
            var driverRoot = driver.transform;
            driverRoot.SetParent(root, false);
            var model = Instantiate(prefab, driverRoot, false);
            Bounds bounds = ModelBounds(driverRoot, model.GetComponentsInChildren<MeshFilter>(true));
            float importScale = bounds.size.y / (DriverMeshHelmet - DriverMeshSole);
            driverRoot.localPosition = (VehicleSpec.DriverSeat(Kind) - root.localPosition) / vehicleScale;
            driverRoot.localScale = Vector3.one * (VehicleSpec.DriverStandingHeight / (DriverMeshStature * importScale * vehicleScale));
            model.transform.localPosition -= DriverMeshSeat * importScale;
            driverEyeOffset = (DriverMeshEyes - DriverMeshSeat) * importScale;
            driverMaterial = TexturedMaterial(modelMaterial, texture, "Miner driver");
            foreach (var renderer in model.GetComponentsInChildren<MeshRenderer>(true))
                renderer.sharedMaterial = driverMaterial;
            driver.SetActive(IsRidden);
        }

        static Material TexturedMaterial(Material baseMaterial, Texture texture, string materialName)
        {
            var material = baseMaterial != null ? new Material(baseMaterial) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            material.name = materialName;
            material.color = Color.white;
            material.mainTexture = texture;
            material.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            return material;
        }

        static Bounds ModelBounds(Transform root, MeshFilter[] meshes)
        {
            Bounds result = default;
            bool hasPoint = false;
            foreach (var filter in meshes)
            {
                if (filter.sharedMesh == null) continue;
                var bounds = filter.sharedMesh.bounds;
                var toRoot = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                        new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    Vector3 point = toRoot.MultiplyPoint3x4(corner);
                    if (hasPoint) result.Encapsulate(point);
                    else { result = new Bounds(point, Vector3.zero); hasPoint = true; }
                }
            }
            return result;
        }

        static void DestroyVisual(Object asset)
        {
            if (asset == null) return;
            if (Application.isPlaying) Destroy(asset);
            else DestroyImmediate(asset);
        }

        void OnDestroy()
        {
            DestroyVisual(bodyMesh);
            DestroyVisual(modelMaterial);
            DestroyVisual(glassMaterial);
            DestroyVisual(driverMaterial);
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
            visualUp = Vector3.up;
            visualAirTime = 0f;
            lastVisualSpeed = 0f;
            visualLean = Vector2.zero;
            visualLeanVelocity = Vector2.zero;
            if (bodyTransform != null) bodyTransform.localRotation = Quaternion.identity;
            visualSteer = 0f;
            foreach (var wheel in wheels)
            {
                wheel.Roll = 0f;
                wheel.Pivot.localRotation = Quaternion.identity;
            }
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
            Vector3 previousFoot = Foot;
            Motor.Tick(input, dt);
            UpdateWheels(input, dt, Foot - previousFoot);
            if (Controller.isGrounded && CenterSupported()) LastGroundedFoot = transform.position;
        }

        void UpdateWheels(in VehicleInput input, float dt, Vector3 displacement)
        {
            if (wheels.Count == 0) return;
            float targetSteer = input.RouteBearingDeg.HasValue ? 0f : Mathf.Clamp(input.Move.x, -1f, 1f) * WheelSteerDegrees;
            visualSteer = Mathf.Lerp(visualSteer, targetSteer, 1f - Mathf.Exp(-dt / WheelSteerTime));
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, visualUp).normalized;
            float travel = Vector3.Dot(displacement, forward);
            foreach (var wheel in wheels)
            {
                wheel.Roll = Mathf.Repeat(wheel.Roll + travel / wheel.Radius * Mathf.Rad2Deg, 360f);
                wheel.Pivot.localRotation = Quaternion.Euler(0f, wheel.Front ? visualSteer : 0f, 0f)
                    * Quaternion.Euler(wheel.Roll, 0f, 0f);
            }
        }

        /// <summary>평활화한 지면 법선과 관성 쏠림을 표시 몸체에만 합친다.</summary>
        internal void UpdateVisualTilt(float dt)
        {
            if (bodyTransform == null) return;

            bool grounded = Motor.Grounded;
            visualAirTime = grounded ? 0f : visualAirTime + dt;
            Vector3 targetUp = grounded ? Motor.GroundNormal
                : visualAirTime <= VisualContactGrace ? visualUp : Vector3.up;

            bool tiltedByTerrain = targetUp != Vector3.up || visualUp != Vector3.up;
            if (tiltedByTerrain)
                visualUp = Vector3.Slerp(visualUp, targetUp, 1f - Mathf.Exp(-dt / VisualTiltTime));

            Vector2 lastLean = visualLean;
            UpdateBodyLean(grounded, dt);
            if (!tiltedByTerrain && lastLean == Vector2.zero && visualLean == Vector2.zero)
                return;

            Vector3 localUp = transform.InverseTransformDirection(visualUp);
            float pitch = Mathf.Atan2(localUp.z, localUp.y) * Mathf.Rad2Deg;
            float bank = -Mathf.Asin(Mathf.Clamp(localUp.x, -1f, 1f)) * Mathf.Rad2Deg;
            float roll = Mathf.Clamp(bank + visualLean.y, -VehicleSpec.MaxBodyRollDegrees, VehicleSpec.MaxBodyRollDegrees);
            bodyTransform.localRotation = Quaternion.AngleAxis(pitch + visualLean.x, Vector3.right)
                * Quaternion.AngleAxis(roll, Vector3.forward);
        }

        void UpdateBodyLean(bool grounded, float dt)
        {
            float speedChange = Speed - lastVisualSpeed;
            lastVisualSpeed = Speed;
            Vector2 load = Vector2.zero;
            if (grounded)
            {
                float lateral = Speed * Motor.TurnVelocityDegPerSec * Mathf.Deg2Rad;
                float motorDt = Mathf.Min(dt, Motor.P.MaxStepSeconds);
                float pitch = Mathf.Clamp(-speedChange / (motorDt * VehicleSpec.Acceleration(Kind)), -1f, 1f);
                float roll = Mathf.Clamp(lateral / VehicleSpec.BodyLeanLateralFull, -1f, 1f);
                load = new Vector2(pitch, roll);
            }

            if (load == Vector2.zero && visualLean.sqrMagnitude < 1e-6f && visualLeanVelocity.sqrMagnitude < 1e-6f)
            {
                visualLean = Vector2.zero;
                visualLeanVelocity = Vector2.zero;
                return;
            }

            Vector2 limits = VehicleSpec.BodyLeanLimits(Kind);
            Vector2 target = Vector2.Scale(limits, load) * VehicleSpec.BodyLeanTargetFraction;
            // 감쇠 조화 진동의 해를 한 번에 적용해 프레임 간격이 달라도 반동이 튀지 않는다.
            float frequency = VehicleSpec.BodyLeanFrequency(Kind);
            float decayRate = frequency * VehicleSpec.BodyLeanDampingRatio;
            float wave = Mathf.Sqrt(frequency * frequency - decayRate * decayRate);
            float envelope = Mathf.Exp(-decayRate * dt);
            float cosine = Mathf.Cos(wave * dt);
            float sine = Mathf.Sin(wave * dt) / wave;
            Vector2 offset = visualLean - target;
            visualLean = target + envelope * (offset * cosine + (visualLeanVelocity + decayRate * offset) * sine);
            visualLeanVelocity = envelope * (visualLeanVelocity * cosine
                - (decayRate * visualLeanVelocity + frequency * frequency * offset) * sine);
            for (int axis = 0; axis < 2; axis++)
            {
                float limit = limits[axis];
                if (Mathf.Abs(visualLean[axis]) <= limit) continue;
                visualLean[axis] = Mathf.Clamp(visualLean[axis], -limit, limit);
                visualLeanVelocity[axis] = 0f;
            }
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

        /// <summary>조준 레이를 차량의 직립 충돌 캡슐에 쏜다.</summary>
        public bool Raycast(Ray ray, float maxDistance, out RaycastHit hit)
        {
            hit = default;
            if (!IsPlaced || Controller == null || !Controller.enabled) return false;

            float radius = VehicleSpec.ControllerRadius(Kind);
            float halfSegment = BodyCenterOffsetY(Kind) - radius;
            Vector3 origin = ray.origin - (Foot + Vector3.up * BodyCenterOffsetY(Kind));
            Vector3 direction = ray.direction;
            float y = Mathf.Clamp(origin.y, -halfSegment, halfSegment);
            if ((origin - Vector3.up * y).sqrMagnitude <= radius * radius) return false;

            float distance = SphereRayDistance(origin + Vector3.up * halfSegment, direction, radius);
            distance = Mathf.Min(distance, SphereRayDistance(origin - Vector3.up * halfSegment, direction, radius));
            float a = direction.x * direction.x + direction.z * direction.z;
            float b = origin.x * direction.x + origin.z * direction.z;
            float c = origin.x * origin.x + origin.z * origin.z - radius * radius;
            float discriminant = b * b - a * c;
            if (a > 1e-6f && discriminant >= 0f)
            {
                float side = (-b - Mathf.Sqrt(discriminant)) / a;
                if (side >= 0f && Mathf.Abs(origin.y + side * direction.y) <= halfSegment)
                    distance = Mathf.Min(distance, side);
            }
            if (distance > maxDistance || float.IsPositiveInfinity(distance)) return false;

            Vector3 touch = origin + direction * distance;
            touch.y -= Mathf.Clamp(touch.y, -halfSegment, halfSegment);
            hit.distance = distance;
            hit.point = ray.GetPoint(distance);
            hit.normal = touch.normalized;
            return true;
        }

        static float SphereRayDistance(Vector3 origin, Vector3 direction, float radius)
        {
            float b = Vector3.Dot(origin, direction);
            float discriminant = b * b - origin.sqrMagnitude + radius * radius;
            if (discriminant < 0f) return float.PositiveInfinity;
            float t = -b - Mathf.Sqrt(discriminant);
            return t < 0f ? float.PositiveInfinity : t;
        }

        public static float BodyCenterOffsetY(VehicleKind kind) => VehicleSpec.BodyHeight(kind) * 0.5f;

        /// <summary>그 자리에서 즉시 멈추고 운전 입력을 비운다 (F 로 내릴 때 — 차가 관성으로 더 미끄러지지 않게).</summary>
        public void Halt()
        {
            Input = default;
            lastVisualSpeed = 0f;
            visualSteer = 0f;
            foreach (var wheel in wheels) wheel.Pivot.localRotation = Quaternion.Euler(wheel.Roll, 0f, 0f);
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
            y1 = Mathf.FloorToInt(foot.y + VehicleSpec.BodyHeight(kind) - VehicleSpec.SkinWidth(kind) - 0.001f);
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
