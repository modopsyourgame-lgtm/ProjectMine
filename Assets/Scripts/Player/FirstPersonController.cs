using ProjectMine.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectMine.Player
{
    /// <summary>
    /// SPEC 5장 플레이어. 보행과 수레는 1인칭, 차량은 3인칭이다.
    /// 체력·허기·갈증·낙하 데미지 전부 없음 — 그래서 이 스크립트에는 데미지 개념 자체가 없다.
    ///
    /// 입력은 Input System 의 디바이스를 직접 읽는다.
    /// (.inputactions 에셋을 거치면 프로토타입 단계에서 바인딩 관리 비용만 늘어난다)
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class FirstPersonController : MonoBehaviour, ProjectMine.World.IRailRider
    {
        [Header("이동 속도 (m/s)")]
        public float walkSpeed = 4.5f;
        public float runSpeed = 7.5f;
        public float proneSpeed = 1.3f;

        [Header("점프 / 중력")]
        [Tooltip("점프로 올라가는 최고 높이 (m). 1블록=1m 이므로 1.1 이면 한 칸 턱을 넘는다.")]
        public float jumpHeight = 1.1f;
        public float gravity = -22f;

        [Header("카메라")]
        [Tooltip("마우스 1픽셀당 회전 각도(도).")]
        public float mouseSensitivity = 0.10f;
        public float pitchLimit = 89f;

        [Header("몸 크기 (m)")]
        [Tooltip("서 있을 때 캡슐 키. 유효 높이 = 이 값 + skinWidth*2 이며, 2칸(2m) 통로를 지나가려면 2.0 보다 충분히 작아야 한다.")]
        public float standHeight = 1.7f;
        public float proneHeight = 0.7f;
        [Tooltip("정수리에서 눈까지의 거리. 눈높이 = standHeight - 이 값.")]
        public float eyeOffset = 0.14f;
        public float radius = 0.35f;

        [Header("충돌")]
        // CharacterController 는 전진하기 전에 stepOffset 만큼 위로 스윕한다.
        // 이 값이 천장 여유보다 크면 그 스윕이 천장에 걸려 전진이 끊긴다 (옛 2칸 통로 사건, DEVLOG 2026-09 "stepOffset 0.5 > 천장 여유").
        // 블록 시절엔 0.15 로 고정했다. B-1 의 밀도 지형은 굴 천장 높이가 제각각이고 구가 겹친 바닥에 능선이 생기므로
        // 시작값만 여기 두고, 실제 값은 매 틱 머리 위 여유를 재서 0.05~maxStepOffset(0.3) 사이로 정한다 (UpdateStepOffset).
        [Tooltip("stepOffset 시작값 (m). 이동 중에는 머리 위 여유에 맞춰 자동으로 바뀐다 (최대 maxStepOffset).")]
        public float stepOffset = 0.15f;

        // 0.02 → 0.04: Unity 권고는 반지름의 10% 이상(0.035)이다. 작으면 불규칙한 메쉬(밀도 지형)에서 떨림·끼임이 난다.
        // 유효 폭 0.78 / 유효 높이 1.78 로 기존 통로 단언(≤0.8 / ≤1.9) 안이다.
        [Tooltip("접촉 여유 (m). 유효 폭 = 반지름*2 + 이 값*2.")]
        public float skinWidth = 0.04f;
        public float slopeLimit = 50f;

        [Tooltip("코드로 조립하는 경우 SetCamera 로 넣어라. Awake 이후에 대입하면 눈높이가 반영되지 않는다.")]
        public Camera cam;

        CharacterController controller;
        float pitch;
        float verticalVelocity;
        bool prone;
        float appliedHeight;

        public bool IsProne => prone;
        public float CurrentSpeed { get; private set; }

        /// <summary>레일 위 수레에 타고 있는가. 타는 동안 이동 입력·중력은 없고 수레가 위치를 정한다.</summary>
        public bool IsRiding { get; private set; }

        [Tooltip("탈 때 수레 발에서 플레이어 발까지의 높이. 수레 몸통(0.7) 위에 엎드려 앉은 눈높이가 된다.")]
        public float rideSeatHeight = 0.35f;

        /// <summary>
        /// 차량(<c>Vehicle</c>)에 타고 있는가 — <see cref="IsRiding"/> 의 한 갈래다 (수레에 타면 false). 차량을 타는 동안 플레이어 CharacterController 는 **꺼져 있다**
        /// (<see cref="BeginRide"/> 의 disableBody) — 3m 짜리 차 위치를 따라 매 프레임 껐다 켜는 비용과 충돌 무시 재설정 문제가 없다. <see cref="EndVehicleRide"/> 가 켠다.
        /// </summary>
        public bool IsRidingVehicle { get; private set; }

        bool proneBeforeRide;
        float rideSeat;   // 이번 탑승의 좌석 높이 (OnCartMoved 가 쓴다). 수레는 rideSeatHeight, 차량은 0.
        float rideEye;
        const float VehicleCameraRelocateDistance = 4.5f;
        const float VehicleCameraPitch = 18f;
        const float VehicleCameraRadius = 0.18f;
        const float VehicleCameraClearance = 0.05f;
        const float VehicleCameraFollowTime = 0.16f;
        const float VehicleCameraTurnTime = 0.12f;
        const float VehicleCameraMaxPositionLag = 0.65f;
        const float VehicleCameraRollFraction = 0.15f;
        const float VehicleCameraMaxRoll = 0.9f;
        const float VehicleCameraClearanceRecoverySpeed = 12f;
        Vector3 trackedVehicleFocus;
        float trackedVehicleYaw;
        float trackedVehiclePitch;
        float trackedVehicleRoll;
        float trackedVehicleDistance;
        float desiredVehicleCameraDistance;
        float easedVehicleCameraDistance;
        bool vehicleFirstPerson;
        float vehicleOrbitWeight;
        Vector3 vehicleDriverEye;
        bool vehicleCameraDistanceLimited;
        int vehicleCameraMask;
        bool vehicleFreeLook;
        float orbitYaw;
        float orbitPitch;

        /// <summary>발바닥에서 눈까지의 높이 (m). 차량을 타는 동안은 운전석 눈높이다.</summary>
        public float EyeHeight => rideEye > 0f ? rideEye : (prone ? proneHeight : standHeight) - eyeOffset;

        /// <summary>
        /// 카메라를 연결하고 눈높이를 즉시 반영한다.
        /// AddComponent 직후 필드에 그냥 대입하면 이미 지나간 Awake 의 ApplyHeight 가 카메라를 못 보고
        /// 카메라가 발밑(localPosition 0)에 남는다. 그러면 시야가 지면에 묻힌다.
        /// </summary>
        public void SetCamera(Camera camera)
        {
            cam = camera;
            ApplyHeight(appliedHeight > 0f ? appliedHeight : standHeight);
        }

        void Awake()
        {
            controller = GetComponent<CharacterController>();
            controller.radius = radius;
            controller.slopeLimit = slopeLimit;
            controller.stepOffset = stepOffset;
            controller.skinWidth = skinWidth;
            ApplyHeight(standHeight);
        }

        void Start()
        {
            // Awake 시점에 cam 이 아직 null 이었을 수 있다. 인스펙터로 연결한 경우까지 여기서 한 번 더 맞춘다.
            ApplyHeight(appliedHeight > 0f ? appliedHeight : standHeight);
            LockCursor(true);
        }

        void Update()
        {
            HandleCursor();
            if (IsRidingVehicle) return;
            if (Cursor.lockState == CursorLockMode.Locked) Look();
            if (IsRiding) return;   // 수레가 옮긴다. 시선만 자유.
            Move();
        }

        // ── 레일 위 수레 타기 (IRailRider) ──

        /// <summary>
        /// 수레에 탄다. 엎드린 키(0.7)로 줄여 2블록 갱도 천장에 머리가 안 닿게 하고, 이동 입력을 끊는다.
        /// 위치는 수레가 프레임마다 OnCartMoved 로 넣어 준다 — CharacterController 를 잠시 끄고 대입한다
        /// (켜진 채 position 을 쓰면 먹지 않는다).
        /// </summary>
        public void BeginRide(Vector3 cartFoot) => BeginRide(cartFoot, -1f, 0f, true, false);

        /// <summary>
        /// 탑승의 일반형 — 수레(<c>BeginRide(cartFoot)</c>)와 차량이 같이 쓴다. 기본값(위 한 줄 짜리)이 수레의 옛 동작이다.
        /// <paramref name="seatHeight"/>: 좌석에서 발까지의 높이 (음수면 <see cref="rideSeatHeight"/>). <paramref name="eyeHeight"/>: 0 보다 크면 탑승 동안 카메라를 발 기준 이 높이에 둔다
        /// (차량 운전석 — 서기·엎드림 자세가 아니라 차가 눈높이를 정한다). <paramref name="forceProne"/>: 엎드린 키로 줄이는가 (수레: 2블록 갱도 천장에 머리가 안 닿게. 차량: 아니오 — 몸은 차 안이다).
        /// <paramref name="disableBody"/>: 탑승 동안 CharacterController 를 끄는가 (차량. <see cref="EndVehicleRide"/> 가 켠다).
        /// </summary>
        public void BeginRide(Vector3 seatFoot, float seatHeight, float eyeHeight, bool forceProne, bool disableBody)
        {
            if (IsRiding) return;
            IsRiding = true;
            IsRidingVehicle = disableBody;
            proneBeforeRide = prone;
            rideSeat = seatHeight >= 0f ? seatHeight : rideSeatHeight;
            rideEye = eyeHeight;
            if (forceProne) prone = true;
            ApplyHeight(forceProne ? proneHeight : (appliedHeight > 0f ? appliedHeight : standHeight));
            verticalVelocity = 0f;
            OnCartMoved(seatFoot);
            if (disableBody) controller.enabled = false;   // 위치를 놓은 뒤에 끈다 — 꺼진 채 transform.position 대입은 CC 가 되돌리지 않는다
        }

        /// <summary>
        /// 차량에 탄다. 플레이어 발은 차량에 붙고, 카메라는 차량 방향 뒤에서 운전석 높이를 바라본다.
        /// 위치는 차량이 움직일 때마다 <see cref="OnVehicleMoved"/> 로 받는다.
        /// </summary>
        public void BeginVehicleRide(Vector3 vehicleFoot, float eyeHeight, float heading,
            float cameraDistance = VehicleSpec.AtvCameraDistance, bool firstPerson = false, Vector3? driverEye = null)
        {
            if (IsRiding) return;
            BeginRide(vehicleFoot, 0f, eyeHeight, false, true);
            vehicleCameraMask = PhysicsLayers.VehicleMask();
            vehicleFreeLook = false;
            vehicleFirstPerson = firstPerson;
            desiredVehicleCameraDistance = cameraDistance;
            easedVehicleCameraDistance = cameraDistance;
            ResetVehicleCamera(vehicleFoot + Vector3.up * eyeHeight, heading);
            OnVehicleMoved(vehicleFoot, heading, 0f, driverEye: driverEye);
        }

        internal bool RideCameraHidesDriver => vehicleFirstPerson || vehicleOrbitWeight < 0.65f;

        internal void SetVehicleCameraDistance(float distance, bool firstPerson)
        {
            desiredVehicleCameraDistance = distance;
            vehicleFirstPerson = firstPerson;
        }

        /// <summary>차량을 움직인 프레임에 플레이어와 카메라를 함께 갱신한다.</summary>
        public void OnVehicleMoved(Vector3 vehicleFoot, float heading, float dt, float bodyRoll = 0f, Vector3? driverEye = null)
        {
            if (!IsRidingVehicle) return;
            bool relocated = (vehicleFoot - transform.position).sqrMagnitude >
                VehicleCameraRelocateDistance * VehicleCameraRelocateDistance;
            transform.position = vehicleFoot + Vector3.up * rideSeat;
            if (cam == null) return;

            float blend = 1f - Mathf.Exp(-dt / VehicleCameraFollowTime);
            easedVehicleCameraDistance = Mathf.Lerp(easedVehicleCameraDistance, desiredVehicleCameraDistance, blend);
            vehicleOrbitWeight = Mathf.Lerp(vehicleOrbitWeight, vehicleFirstPerson ? 0f : 1f, blend);
            Vector3 focus = vehicleFoot + Vector3.up * rideEye;
            vehicleDriverEye = driverEye ?? focus;
            if (relocated) ResetVehicleCamera(focus, heading);
            if (vehicleFreeLook) TrackVehicleOrbit(focus);
            else if (!relocated)
            {
                float turnBlend = 1f - Mathf.Exp(-dt / VehicleCameraTurnTime);
                var followFocus = Vector3.Lerp(trackedVehicleFocus, focus, blend);
                trackedVehicleFocus = focus + Vector3.ClampMagnitude(followFocus - focus, VehicleCameraMaxPositionLag);
                trackedVehicleYaw = Mathf.LerpAngle(trackedVehicleYaw, heading, turnBlend);
                trackedVehiclePitch = Mathf.Lerp(trackedVehiclePitch, vehicleFirstPerson ? 0f : VehicleCameraPitch, blend);
                float targetRoll = Mathf.Clamp(bodyRoll * VehicleCameraRollFraction, -VehicleCameraMaxRoll, VehicleCameraMaxRoll);
                trackedVehicleRoll = Mathf.Lerp(trackedVehicleRoll, targetRoll, turnBlend);
            }

            RenderVehicleCamera(focus, dt);
        }

        void RenderVehicleCamera(Vector3 focus, float dt)
        {
            Quaternion view = Quaternion.Euler(trackedVehiclePitch, trackedVehicleYaw, 0f);
            Vector3 orbitOffset = trackedVehicleFocus - focus + view * Vector3.back * easedVehicleCameraDistance;
            Vector3 offset = Vector3.Lerp(vehicleDriverEye - focus, orbitOffset, vehicleOrbitWeight);
            float desiredDistance = offset.magnitude;
            Vector3 back = desiredDistance > 0.0001f ? offset / desiredDistance : view * Vector3.back;
            bool obstructed = Physics.SphereCast(focus, VehicleCameraRadius, back, out var hit, desiredDistance,
                vehicleCameraMask, QueryTriggerInteraction.Ignore);
            float safeDistance = obstructed ? Mathf.Max(0f, hit.distance - VehicleCameraClearance) : desiredDistance;

            // 벽이 가까워지면 즉시 당긴다. 거리가 다시 열릴 때만 복귀 속도를 제한한다.
            trackedVehicleDistance = vehicleCameraDistanceLimited
                ? Mathf.MoveTowards(trackedVehicleDistance, safeDistance, VehicleCameraClearanceRecoverySpeed * dt)
                : safeDistance;
            trackedVehicleDistance = Mathf.Min(trackedVehicleDistance, safeDistance);
            vehicleCameraDistanceLimited = obstructed || trackedVehicleDistance < desiredDistance - 0.001f;

            Quaternion orbitView = Quaternion.LookRotation(-orbitOffset, Vector3.up);
            Quaternion rotation = Quaternion.Slerp(view, orbitView, vehicleOrbitWeight);
            if (trackedVehicleRoll != 0f) rotation *= Quaternion.AngleAxis(trackedVehicleRoll, Vector3.forward);
            cam.transform.SetPositionAndRotation(focus + back * trackedVehicleDistance, rotation);
        }

        void TrackVehicleOrbit(Vector3 focus)
        {
            trackedVehicleFocus = focus;
            trackedVehicleYaw = orbitYaw;
            trackedVehiclePitch = orbitPitch;
            trackedVehicleRoll = 0f;
        }

        void ResetVehicleCamera(Vector3 focus, float heading)
        {
            trackedVehicleFocus = focus;
            trackedVehicleYaw = heading;
            trackedVehiclePitch = vehicleFirstPerson ? 0f : VehicleCameraPitch;
            trackedVehicleRoll = 0f;
            vehicleOrbitWeight = vehicleFirstPerson ? 0f : 1f;
            trackedVehicleDistance = easedVehicleCameraDistance;
            vehicleCameraDistanceLimited = false;
        }

        /// <summary>우클릭을 누르는 동안만 월드 기준 자유시점을 조절한다.</summary>
        public void UpdateVehicleLook(bool held, Vector2 mouseDelta)
        {
            if (!IsRidingVehicle) return;
            bool startedOrbit = held && !vehicleFreeLook;
            if (startedOrbit)
            {
                orbitYaw = trackedVehicleYaw;
                orbitPitch = trackedVehiclePitch;
            }
            vehicleFreeLook = held;
            if (!held) return;

            orbitYaw = Mathf.Repeat(orbitYaw + mouseDelta.x * mouseSensitivity, 360f);
            orbitPitch = Mathf.Clamp(orbitPitch - mouseDelta.y * mouseSensitivity, -50f, 70f);

            // 입력이 차량 Update 뒤에 와도 이번 화면에서 자유시점 각도를 반영한다.
            if (cam != null && (startedOrbit || mouseDelta != Vector2.zero))
            {
                Vector3 focus = transform.position + Vector3.up * (rideEye - rideSeat);
                TrackVehicleOrbit(focus);
                RenderVehicleCamera(focus, 0f);
            }
        }

        public void OnCartMoved(Vector3 foot)
        {
            if (!IsRiding) return;
            Vector3 target = foot + Vector3.up * rideSeat;
            bool wasEnabled = controller.enabled;
            controller.enabled = false;
            transform.position = target;
            controller.enabled = wasEnabled;
        }

        /// <summary>내린다. 그 자리에 선다 — 머리 위가 막혔으면 엎드린 채로.</summary>
        public void OnRideEnded()
        {
            if (!IsRiding) return;
            bool wasDriving = IsRidingVehicle;
            IsRiding = false;
            IsRidingVehicle = false;
            rideEye = 0f;   // 운전석 눈높이를 풀면 카메라는 자세가 정한 높이로 돌아온다 (아래 어느 분기든 ApplyHeight 가 다시 단다)
            if (!proneBeforeRide && HasHeadroom())
            {
                prone = false;
                ApplyHeight(standHeight);
            }
            else ApplyHeight(appliedHeight > 0f ? appliedHeight : standHeight);
            if (wasDriving && cam != null) cam.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        /// <summary>
        /// 차량에서 내린다 — <paramref name="foot"/> 에 세운다. **순서가 중요하다 (H9):** 먼저 발을 옮기고(꺼 둔 CharacterController 를 켠다) **그 자리에서** 서기 판정(<see cref="OnRideEnded"/> 의 헤드룸)을 한다.
        /// 좌석 위치에서 판정하면 차량 캡슐이 곁에 있어 못 서고 엎드린 채 내린다. 차량을 타고 있지 않으면 아무 일도 안 한다.
        /// </summary>
        public void EndVehicleRide(Vector3 foot)
        {
            if (!IsRidingVehicle) return;
            controller.enabled = false;
            transform.position = foot;
            controller.enabled = true;
            Physics.SyncTransforms();
            verticalVelocity = 0f;
            OnRideEnded();
        }

        /// <summary>
        /// 발을 이 점으로 옮긴다 — F 로 내릴 때 레일 옆 안전한 칸에 세운다(<see cref="OnRideEnded"/> 뒤에 부른다).
        /// CharacterController 가 켜진 채 position 을 대입하면 다음 Move 가 옛 위치로 되돌리므로 껐다 켠다
        /// (Minecart.Seat 와 같은 이유).
        /// </summary>
        public void PlaceFoot(Vector3 foot)
        {
            bool wasEnabled = controller.enabled;
            controller.enabled = false;
            transform.position = foot;
            controller.enabled = wasEnabled;
            Physics.SyncTransforms();
        }

        internal void ResetForNewGame(Vector3 foot)
        {
            PlaceFoot(foot);
            OnRideEnded();
            controller.enabled = true;
            verticalVelocity = 0f;
            prone = false;
            ApplyHeight(standHeight);
            RestoreLook(90f, 0f);
        }

        /// <summary>
        /// ESC 는 더 이상 여기서 처리하지 않는다. PauseMenuController 가 ESC 메뉴를 띄우면서
        /// 커서를 함께 푼다. 두 곳에서 커서를 잡으면 서로 싸운다.
        /// 좌클릭으로 다시 잠그는 것만 남긴다.
        /// </summary>
        void HandleCursor()
        {
            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked) LockCursor(true);
        }

        /// <summary>세이브가 시선 각도를 되돌릴 때 쓴다.</summary>
        public float Pitch => pitch;

        public void RestoreLook(float yawDegrees, float pitchDegrees)
        {
            transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            pitch = Mathf.Clamp(pitchDegrees, -pitchLimit, pitchLimit);
            if (cam != null) cam.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        static void LockCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        void Look()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;

            Vector2 delta = mouse.delta.ReadValue() * mouseSensitivity;

            transform.Rotate(Vector3.up, delta.x, Space.World);

            pitch = Mathf.Clamp(pitch - delta.y, -pitchLimit, pitchLimit);
            if (cam != null) cam.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        void Move()
        {
            // 키보드가 없어도(배치모드/포커스 소실) 중력과 이동 적용은 계속 돌아야 한다.
            // 여기서 일찍 return 하면 플레이어가 공중에 멈춰 선다.
            var keyboard = Keyboard.current;

            Vector2 input = Vector2.zero;
            bool running = false;
            bool jumpPressed = false;
            bool crouch = false;

            if (keyboard != null)
            {
                if (keyboard.wKey.isPressed) input.y += 1f;
                if (keyboard.sKey.isPressed) input.y -= 1f;
                if (keyboard.dKey.isPressed) input.x += 1f;
                if (keyboard.aKey.isPressed) input.x -= 1f;

                running = keyboard.leftShiftKey.isPressed;
                jumpPressed = keyboard.spaceKey.wasPressedThisFrame;
                crouch = keyboard.leftCtrlKey.isPressed;
            }

            Tick(input, running, jumpPressed, crouch, Time.deltaTime);
        }

        // ── 이동 한 틱 (테스트가 입력 없이 직접 부른다) ──

        /// <summary>
        /// 입력 한 번을 이동으로 바꾼다 — <see cref="Move"/> 가 키보드를 읽어 이 함수를 부른다.
        /// 입력에서 분리한 이유: 이동식(접지·경사·점프)을 테스트가 **복사해 쓰지 않고 실제 코드로** 돌리게 하려는 것이다
        /// (예전엔 테스트마다 이동식을 베껴 써서 중력 순서가 둘로 갈라져 있었다).
        /// </summary>
        /// <param name="input">x = 오른쪽, y = 앞. 길이 1 을 넘으면 정규화한다.</param>
        public void Tick(Vector2 input, bool run, bool jump, bool crouch, float dt)
        {
            dt = Mathf.Min(dt, maxStepSeconds);   // 재메쉬 같은 긴 프레임 뒤에 한 걸음이 튀지 않게
            if (input.sqrMagnitude > 1f) input.Normalize();

            ApplyControllerSettings();
            UpdateProne(crouch);
            UpdateStepOffset();

            bool running = run && !prone;
            CurrentSpeed = prone ? proneSpeed : (running ? runSpeed : walkSpeed);

            Vector3 planar = (transform.right * input.x + transform.forward * input.y) * CurrentSpeed;

            bool grounded = controller.isGrounded;
            bool wasGrounded = grounded;   // 이번 틱 시작 때 서 있었는가 (이동 뒤 접지 붙이기 판단용)
            if (grounded) timeSinceGrounded = 0f; else timeSinceGrounded += dt;
            // 접지가 잠깐 끊겨도(울퉁불퉁한 굴 바닥·내리막) 점프 입력이 씹히지 않게 유예를 둔다.
            bool canJump = grounded || timeSinceGrounded <= coyoteSeconds;

            if (grounded)
            {
                // 접지 상태를 안정적으로 유지하려고 살짝 아래로 눌러둔다.
                if (verticalVelocity < 0f) verticalVelocity = -2f;

                // 경사 위에서는 세로 성분을 지면과 나란하게 맞춘다. 수평으로만 밀면 내리막에서 발이 지면을 앞질러 접지가
                // 깜빡인다(입구 경사로 29°를 걸어 내려갈 때 하강률 2.5 m/s 가 눌림 2.37 m/s 를 넘는다).
                // **수평 속도와 방향은 그대로 두고 세로만 푼다** (v·n = 0 을 만족하는 y). 이동 벡터 전체를
                // Vector3.ProjectOnPlane 으로 눌러 펴면 두 가지가 틀어진다 (둘 다 실측했다):
                //  - 수평 속도가 cos²θ 로 줄어 경사로 29° 에서 4.5 → 3.4 m/s (평지·옛 이동과 달라진다),
                //  - 둥근 굴 바닥처럼 옆으로도 기운 면에서는 앞으로 가려는 입력이 옆(벽 쪽) 성분을 얻어 굴 벽을 타고 올라간다
                //    (구 굴 30° 를 똑바로 걸었는데 1.1m 옆으로 밀려 벽에 붙었고 접지가 76% 로 깜빡였다).
                // 걸을 수 있는 면(slopeLimit 이내)일 때만 맞춘다.
                if (groundNormal.y >= Mathf.Cos(slopeLimit * Mathf.Deg2Rad) && groundNormal.y < 0.999f)
                    planar.y = -(planar.x * groundNormal.x + planar.z * groundNormal.z) / groundNormal.y;
            }

            bool jumped = false;
            if (jump && canJump && !prone)
            {
                verticalVelocity = Mathf.Sqrt(-2f * gravity * jumpHeight);
                timeSinceGrounded = coyoteSeconds + 1f;   // 한 번 뛰면 유예를 쓴 것 — 공중 연속 점프 방지
                planar.y = 0f;                             // 뛰는 틱에는 지면을 따라가는 세로 성분을 뺀다 (점프 높이가 경사에 안 흔들리게)
                jumped = true;
            }

            verticalVelocity = Mathf.Max(verticalVelocity + gravity * dt, terminalVelocity);

            groundNormal = Vector3.up;   // OnControllerColliderHit 이 이번 Move 에서 다시 채운다
            groundHit = false;

            // 낙하 데미지 없음 (SPEC 5장). 착지 속도로 아무것도 하지 않는다.
            controller.Move((planar + Vector3.up * verticalVelocity) * dt);

            // 서 있다가(접지) 이번 이동으로 접지가 끊겼는데 뛴 것도 오르는 중도 아니면 — 내리막이나 굴 바닥 굴곡에서 발이 지면을 앞질러 뜬 것이다.
            // 그대로 두면 한두 프레임 떴다 내려앉는 튐이 되풀이된다(구 굴 30도 내리막 접지 76% / 달려 오르막 49% 실측).
            LastTickSnapped = false;
            LastSnapOutcome = 0;
            if (wasGrounded && !jumped && !controller.isGrounded && verticalVelocity <= 0f && groundSnapDistance > 0f)
                SnapToGround();
        }

        /// <summary>마지막 Tick 에서 접지 붙이기가 발을 지면으로 내렸는가. 진단·테스트용.</summary>
        public bool LastTickSnapped { get; private set; }

        /// <summary>접지 붙이기가 발을 내린 누적 횟수 (진단·테스트용).</summary>
        public int GroundSnapCount { get; private set; }

        /// <summary>마지막 접지 붙이기 시도의 결과 (진단·테스트용): 0 = 시도 없음, 1 = 쏜 구가 지면을 못 맞힘, 2 = 급경사라 포기, 3 = 내림.</summary>
        public int LastSnapOutcome { get; private set; }

        /// <summary>마지막 접지 붙이기 구 스윕이 맞힌 면의 법선·거리 (진단·테스트용).</summary>
        public Vector3 LastSnapHitNormal { get; private set; }
        public float LastSnapHitDistance { get; private set; }

        [Tooltip("접지가 끊긴 직후(내리막·울퉁불퉁한 굴 바닥) 이 거리 안에 걸을 수 있는 지면이 있으면 발을 그 지면에 붙인다 (m). 0 이면 끈다. 점프·상승 중에는 안 붙인다. 이보다 깊은 낭떠러지는 그대로 떨어진다.")]
        public float groundSnapDistance = 0.3f;

        /// <summary>
        /// 플레이어가 실제로 부딪히는 레이어만 담은 질의 마스크. 물리 질의(SphereCast 등)는 레이어 충돌 행렬을 안 본다 —
        /// 그냥 ~0 으로 쏘면 플레이어와 충돌하지 않게 해 둔 광산수레(Minecart.IgnoreCollisionWith 가 레이어 쌍을 끈다)와 차량(레이어 10, PhysicsLayers.Ensure 가 끈다)을 지면·천장으로 잘못 잡는다.
        /// 접지 붙이기뿐 아니라 머리 위 여유(<see cref="MeasureCeilingRoom"/>)·일어서기 헤드룸(<see cref="HasHeadroom"/>)도 이 마스크로 쏜다 —
        /// 안 그러면 3m 차량 캡슐이 곁에 서 있는 것만으로 일어서기·stepOffset 이 막힌다.
        /// </summary>
        public int GroundQueryMask
        {
            get
            {
                int mask = 0, own = gameObject.layer;
                for (int layer = 0; layer < 32; layer++)
                    if (!Physics.GetIgnoreLayerCollision(own, layer)) mask |= 1 << layer;
                return mask;
            }
        }

        /// <summary>발 밑 groundSnapDistance 안의 걸을 수 있는 지면(기울기 slopeLimit 이내)으로 컨트롤러를 내려 붙인다.</summary>
        void SnapToGround()
        {
            // 캡슐 아래 구보다 조금 작은 구를 조금 위에서 아래로 쏜다 — 시작 위치가 지면과 겹쳐 무시되는 일이 없게. 자기 캡슐은 시작부터 겹치므로 무시된다.
            Vector3 origin = transform.position + Vector3.up * (controller.radius + 0.02f);
            float reach = groundSnapDistance + 0.02f + controller.skinWidth;
            if (!Physics.SphereCast(origin, controller.radius * 0.95f, Vector3.down, out var hit, reach, GroundQueryMask, QueryTriggerInteraction.Ignore)) { LastSnapOutcome = 1; return; }
            LastSnapHitNormal = hit.normal;
            LastSnapHitDistance = hit.distance;
            if (hit.normal.y < Mathf.Cos(slopeLimit * Mathf.Deg2Rad)) { LastSnapOutcome = 2; return; }   // 못 걷는 급경사·벽에는 붙지 않는다

            // 지면에 닿을 때까지 내린다 (조금 더 — 지면에서 막히면 접촉 여유에서 멈추고 접지로 잡힌다)
            controller.Move(Vector3.down * (hit.distance + 0.05f));
            LastSnapOutcome = 3;
            LastTickSnapped = true;
            GroundSnapCount++;
        }

        /// <summary>접지 유예 (초). 땅에서 떨어진 직후 이 시간 안에는 점프가 먹는다.</summary>
        [Tooltip("접지 유예 (초). 땅에서 떨어진 직후 이 시간 안에는 점프 입력이 먹는다.")]
        public float coyoteSeconds = 0.1f;

        [Tooltip("낙하 속도 하한 (m/s, 음수). 깊이 64 자유낙하가 약 52 m/s 라 프레임 한 번에 지형을 뚫지 않게 한다.")]
        public float terminalVelocity = -40f;

        [Tooltip("한 틱에 쓰는 시간 상한 (초). 긴 프레임 뒤에 한 걸음이 튀는 것을 막는다.")]
        public float maxStepSeconds = 0.05f;

        [Tooltip("머리 위 여유가 이 값 + 여유보다 많으면 stepOffset 을 이 최댓값까지 쓴다. 좁은 굴(천장이 캡슐에 바싹)에서는 자동으로 줄어든다.")]
        public float maxStepOffset = 0.3f;

        float timeSinceGrounded;
        Vector3 groundNormal = Vector3.up;
        bool groundHit;   // 이번 Move 에서 발밑 면을 밟았는가 (groundNormal 이 그 법선인가)

        /// <summary>마지막 Move 에서 밟은 지면의 법선 (없으면 위쪽). 진단·테스트용.</summary>
        public Vector3 GroundNormal => groundNormal;

        /// <summary>CharacterController 가 지금 접지 상태라고 보는가.</summary>
        public bool Grounded => controller != null && controller.isGrounded;

        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            // 발밑을 밟은 면의 법선만 기억한다 (벽·천장 접촉은 무시).
            // 여러 면을 동시에 밟으면 가장 평평한 면(법선 y 가 큰 것)을 쓴다.
            if (hit.normal.y > 0.2f && (!groundHit || hit.normal.y > groundNormal.y))
            {
                groundNormal = hit.normal;
                groundHit = true;
            }
        }

        /// <summary>
        /// Inspector 값은 Awake 에서 한 번 CharacterController 에 복사되던 것을, 틱마다 바뀐 것만 다시 넣는다 —
        /// B-1 은 손맛 조절 단계라 Play 중에 값을 바꿔 보면 바로 먹어야 한다.
        /// </summary>
        void ApplyControllerSettings()
        {
            if (!Mathf.Approximately(controller.radius, radius)) controller.radius = radius;
            if (!Mathf.Approximately(controller.slopeLimit, slopeLimit)) controller.slopeLimit = slopeLimit;
            if (!Mathf.Approximately(controller.skinWidth, skinWidth)) controller.skinWidth = skinWidth;
        }

        /// <summary>
        /// stepOffset 은 CharacterController 가 전진 전에 위로 쓸어올리는 높이다. 머리 위 천장이 그보다 가까우면 그 스윕이 막혀
        /// 전진이 끊긴다(옛 2칸 통로 사건). 밀도 지형의 굴은 천장 높이가 제각각이라 상수 하나로는 안 맞는다 —
        /// 머리 위 여유를 짧게 재서 stepOffset 을 그 안쪽으로 줄인다. 땅에 서 있을 때만 바꾼다.
        /// </summary>
        void UpdateStepOffset()
        {
            float target = Mathf.Min(maxStepOffset, ceilingRoom - skinWidth - 0.01f);
            target = Mathf.Max(target, minStepOffset);
            ceilingRoom = MeasureCeilingRoom();   // 다음 틱에 쓸 값 (이번 틱은 직전 측정)
            if (!Mathf.Approximately(controller.stepOffset, target)) controller.stepOffset = target;
        }

        [Tooltip("stepOffset 하한 (m). 천장이 아무리 낮아도 이 이하로는 안 줄인다.")]
        public float minStepOffset = 0.05f;

        float ceilingRoom = 10f;

        float MeasureCeilingRoom()
        {
            // 서 있는 캡슐 머리 위로 짧게 구를 쏜다. 시작점이 이미 겹친 콜라이더(자기 자신)는 SphereCast 가 무시한다.
            float height = controller.height;
            Vector3 headCenter = transform.position + Vector3.up * (height - radius);
            const float probe = 0.6f;
            return Physics.SphereCast(headCenter, radius * 0.9f, Vector3.up, out var hit, probe, GroundQueryMask, QueryTriggerInteraction.Ignore)
                ? hit.distance
                : probe;
        }

        void UpdateProne(bool want)
        {
            if (want == prone) return;

            if (!want && !HasHeadroom()) return;   // 위가 막혀 있으면 못 일어난다

            prone = want;
            ApplyHeight(prone ? proneHeight : standHeight);
        }

        static readonly Collider[] HeadroomHits = new Collider[16];

        /// <summary>
        /// 엎드린 머리 위에서 선 머리까지의 부피(엎드림 높이 ~ 서기 높이)가 비었는가. 몸통 전체를 캡슐로 본다 —
        /// 중심선만 보면 경사진 천장 아래서 어깨가 걸려 일어서다 겹침 복구로 밀린다. 발 근처는 안 본다(경사 바닥이 걸리지 않게).
        /// </summary>
        bool HasHeadroom()
        {
            Vector3 feet = transform.position;
            float r = radius * 0.95f;
            Vector3 bottom = feet + Vector3.up * (proneHeight + r * 0.6f);
            Vector3 top = feet + Vector3.up * (standHeight - r);
            if (top.y < bottom.y) top = bottom;

            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, r, HeadroomHits, GroundQueryMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var c = HeadroomHits[i];
                if (c == null || c.transform == transform || c.transform.IsChildOf(transform)) continue;
                return false;
            }
            return true;
        }

        void ApplyHeight(float height)
        {
            appliedHeight = height;
            controller.height = height;
            controller.center = new Vector3(0f, height * 0.5f, 0f);

            // transform 원점은 발바닥이다. 카메라는 캡슐 중심(height/2)이 아니라
            // 정수리 바로 아래(height - eyeOffset)에 둬야 시야가 눈높이가 된다.
            // 차량을 타는 동안은 운전석 눈높이(rideEye)가 대신한다 — 몸은 차 안이라 서기·엎드림 키와 무관하다.
            if (cam != null) cam.transform.localPosition = new Vector3(0f, rideEye > 0f ? rideEye : height - eyeOffset, 0f);
        }
    }
}
