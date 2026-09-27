using UnityEngine;
using UnityEngine.InputSystem;

namespace ProjectMine.Player
{
    /// <summary>
    /// SPEC 5장 플레이어. 1인칭 고정, 걷기 / 달리기 / 점프 / 엎드리기.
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
        // 이 값이 2칸 통로의 천장 여유보다 크면 그 스윕이 천장에 걸려 전진이 끊긴다.
        // 블록이 전부 1m 라 0.5 로 둬도 어차피 턱을 걸어서 오를 수는 없었고, 천장에 걸리는 부작용만 있었다.
        [Tooltip("걸어서 그냥 올라갈 수 있는 턱 높이 (m). 2칸 통로 천장 여유보다 작아야 한다.")]
        public float stepOffset = 0.15f;
        public float skinWidth = 0.02f;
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

        bool proneBeforeRide;

        /// <summary>발바닥에서 눈까지의 높이 (m).</summary>
        public float EyeHeight => (prone ? proneHeight : standHeight) - eyeOffset;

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
        public void BeginRide(Vector3 cartFoot)
        {
            if (IsRiding) return;
            IsRiding = true;
            proneBeforeRide = prone;
            prone = true;
            ApplyHeight(proneHeight);
            verticalVelocity = 0f;
            OnCartMoved(cartFoot);
        }

        public void OnCartMoved(Vector3 foot)
        {
            if (!IsRiding) return;
            Vector3 target = foot + Vector3.up * rideSeatHeight;
            bool wasEnabled = controller.enabled;
            controller.enabled = false;
            transform.position = target;
            controller.enabled = wasEnabled;
        }

        /// <summary>내린다. 그 자리에 선다 — 머리 위가 막혔으면 엎드린 채로.</summary>
        public void OnRideEnded()
        {
            if (!IsRiding) return;
            IsRiding = false;
            if (!proneBeforeRide && HasHeadroom())
            {
                prone = false;
                ApplyHeight(standHeight);
            }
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
            UpdateProne(keyboard);

            Vector2 input = Vector2.zero;
            bool running = false;
            bool jumpPressed = false;

            if (keyboard != null)
            {
                if (keyboard.wKey.isPressed) input.y += 1f;
                if (keyboard.sKey.isPressed) input.y -= 1f;
                if (keyboard.dKey.isPressed) input.x += 1f;
                if (keyboard.aKey.isPressed) input.x -= 1f;
                if (input.sqrMagnitude > 1f) input.Normalize();

                running = keyboard.leftShiftKey.isPressed && !prone;
                jumpPressed = keyboard.spaceKey.wasPressedThisFrame;
            }

            CurrentSpeed = prone ? proneSpeed : (running ? runSpeed : walkSpeed);

            Vector3 planar = (transform.right * input.x + transform.forward * input.y) * CurrentSpeed;

            if (controller.isGrounded)
            {
                // 접지 상태를 안정적으로 유지하려고 살짝 아래로 눌러둔다.
                if (verticalVelocity < 0f) verticalVelocity = -2f;
                if (jumpPressed && !prone)
                    verticalVelocity = Mathf.Sqrt(-2f * gravity * jumpHeight);
            }

            verticalVelocity += gravity * Time.deltaTime;

            // 낙하 데미지 없음 (SPEC 5장). 착지 속도로 아무것도 하지 않는다.
            controller.Move((planar + Vector3.up * verticalVelocity) * Time.deltaTime);
        }

        void UpdateProne(Keyboard keyboard)
        {
            bool want = keyboard != null && keyboard.leftCtrlKey.isPressed;
            if (want == prone) return;

            if (!want && !HasHeadroom()) return;   // 위가 막혀 있으면 못 일어난다

            prone = want;
            ApplyHeight(prone ? proneHeight : standHeight);
        }

        bool HasHeadroom()
        {
            Vector3 feet = transform.position + Vector3.up * 0.05f;
            return !Physics.SphereCast(feet + Vector3.up * radius, radius * 0.95f, Vector3.up,
                                       out _, standHeight - radius * 2f, ~0, QueryTriggerInteraction.Ignore);
        }

        void ApplyHeight(float height)
        {
            appliedHeight = height;
            controller.height = height;
            controller.center = new Vector3(0f, height * 0.5f, 0f);

            // transform 원점은 발바닥이다. 카메라는 캡슐 중심(height/2)이 아니라
            // 정수리 바로 아래(height - eyeOffset)에 둬야 시야가 눈높이가 된다.
            if (cam != null) cam.transform.localPosition = new Vector3(0f, height - eyeOffset, 0f);
        }
    }
}
