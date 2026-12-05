using System;
using UnityEngine;

namespace ProjectMine.World
{
    /// <summary>모터가 한 틱에 읽는 입력. 키보드를 직접 읽지 않는다 — 결정적 테스트와 접착부(인터랙터)를 가르는 이음매.</summary>
    public struct VehicleInput
    {
        /// <summary>x = 조향(D−A), y = 전진·후진(W−S). 두 축은 각각 -1~1이다.</summary>
        public Vector2 Move;

        /// <summary>검증 주행에서 기존 재현 경로를 지정할 때만 쓰는 월드 방위 (도).</summary>
        public float? RouteBearingDeg;
    }

    /// <summary>
    /// 차량 모터의 모든 상수. 차량마다 다른 값(몸 크기·속도·가속·선회·오르막)은 <see cref="For"/> 가 <see cref="VehicleSpec"/> 표에서 채우고,
    /// 나머지(마찰·중력·접지 붙이기·턱 올라서기·스톨 …)는 실측(E1~E10)으로 정한 공통값이다.
    /// 불리언은 "그 보조 기능을 켜는가" 이다: 전부 끄면 중력만 얹은 순정 CharacterController 가 되어 CC 자체의 거동을 잴 수 있다 (<see cref="Plain"/>).
    /// </summary>
    public struct VehicleMotorParams
    {
        // ── 몸 (CharacterController 에 그대로 들어간다) ──
        public float Radius;
        public float Height;
        public float SkinWidth;

        // ── 구동 ──
        public float MaxSpeed;
        public float Accel;
        public float FrictionDecel;
        public float ReverseRatio;
        public float MaxTurnDegPerSec;
        public float TurnAccelerationDegPerSecSq;
        public float TurnDecelerationDegPerSecSq;

        // ── 오르막 ──
        /// <summary>cc.slopeLimit (도) 이자 경사 세로 맞춤·접지 붙이기가 "걸을 수 있다" 고 보는 각도. 이보다 가파른 면은 CC 가 막는다 (stepOffset 이 작을 때).</summary>
        public float SlopeLimitDeg;
        /// <summary>보증하는 최대 오르막 (도). 턱 올라서기의 착지면 검사 기준이다 (여기에 ClimbToleranceDeg 를 더한 각도까지 착지로 인정).</summary>
        public float ClimbLimitDeg;
        /// <summary>플랫 음영 삼각형 법선이 이상 각도에서 1~2도 흔들리는 것을 흡수하는 여유 (도).</summary>
        public float ClimbToleranceDeg;

        // ── stepOffset 정책 ──
        // 측정 결과(E1): cc.stepOffset 이 크면(1.0) slopeLimit 이 무시되고 55~60도 면도 계단처럼 쪼개 오른다.
        // 그래서 평소엔 stepOffset 을 작게(BaseStepMax) 두어 slopeLimit 을 CC 가 지키게 하고, 턱은 막혔을 때만 큰 stepOffset 으로 한 번 더 시도(LedgeAssist)해 착지면을 검사한다.
        /// <summary>평소 주행 cc.stepOffset 상한 (m).</summary>
        public float BaseStepMax;
        public float StepMin;
        /// <summary>동적 stepOffset 을 끄면 쓰는 고정값.</summary>
        public float FixedStepOffset;
        /// <summary>동적 stepOffset 이 머리 위 여유를 재는 앞쪽 거리 (m). 0 이면 현재 위치만. 문턱(천장이 내려오는 곳) 직전에 stepOffset 을 줄이려면 필요하다 (E6).</summary>
        public float StepLookAhead;
        /// <summary>넘는 턱 높이 상한 (m). 보조 걸음의 위치 변화가 이보다 크면 되돌린다.</summary>
        public float StepMax;
        public float InclinedStepMax;
        public float InclinedStepMinRun;
        /// <summary>턱 올라서기 때 CC 에 주는 stepOffset (m). StepMax 보다 커야 CC 가 StepMax 높이 턱을 확실히 오른다 — 정확한 상한은 위치 변화 검사가 정한다.</summary>
        public float LedgeStepOffset;
        /// <summary>
        /// 앞 윗면 높이를 못 쟀을 때(<c>ProbeLedgeHeight</c> 실패) 턱 올라서기를 시도하는 작은 stepOffset (m). StepMax(1.0)보다 충분히 작아서(CC 는 stepOffset + 0.1~0.2 까지 오른다 — E2) 높이를 증명하지 못해도
        /// 넘는 턱 한계를 깨지 않는다. 0 이면 이 보조를 끈다. 사람이 판 굴 바닥의 가파른 홈(0.3~0.8m)을 넘는다.
        /// </summary>
        public float SmallAssistStep;
        public float LedgeTolerance;
        /// <summary>턱 올라서기를 시도할 때 앞으로 밀어 주는 최소 속도 (m/s). 턱 발치에서 속도가 0 으로 깎인 채 W 만 눌러서는 한 틱 이동량(수 mm)이 CC 가 계단을 오르기엔 너무 작다.</summary>
        public float AssistPushSpeed;
        /// <summary>
        /// 턱 올라서기 걸음(B) 동안만 CC 에 주는 slopeLimit (도). 평소 <see cref="SlopeLimitDeg"/>는 가파른 면을 벽으로 막는데, **굵은 캡슐이 구 모양 홈이 이어진 바닥(사람이 드릴로 판 굴)을 달릴 때는
        /// 홈 사이 능선이 캡슐 구에 닿는 접촉 법선이 바닥 경사보다 훨씬 가파르다**(실측: 소형·대형 트럭 반지름 1.225 가 37° 굴 바닥에서 54° 능선에 걸려 어느 자리에서도 못 올라왔다 — 스텝을 1.2 까지 키워도
        /// 머리 위 여유가 0.4~0.55m 뿐이라 천장에 닿는다). 이 걸음에서만 한계를 풀어 능선을 타넘게 하되, **받아들이는 건 발자국 규모의 평균 경사가 걸을 만할 때뿐**이다(<c>LandingWalkable</c> —
        /// 접촉 법선 한 점이 아니라 앞뒤 ±<see cref="LandingWindow"/> 의 지면 높이로 잰다). 0 이면 이 보조를 끈다 (순정 CC 리그).
        /// **차량 종류와 무관하다** (<see cref="VehicleSpec.RidgeAssistSlopeDegrees"/> 한 값). 예전엔 트럭에만 켜서 ATV 와 한계가 갈렸다.
        /// </summary>
        public float AssistSlopeLimitDeg;
        /// <summary>착지 검사(<c>LandingWalkable</c>)의 발자국 규모 평균 경사 창의 반폭 (m) — 진행 방향 앞뒤 ±이 값의 지면 높이를 최소제곱 직선으로 맞춘다. 드릴 구 홈 한 주기(수평 1.2m)의 2.5배.</summary>
        public float LandingWindow;
        /// <summary>가파른 연속 구간 검사가 앞쪽으로 더 보는 거리 (m).</summary>
        public float LandingAhead;
        /// <summary>착지 검사 레이 간격 (m).</summary>
        public float LandingStep;

        public float Gravity;
        public float TerminalVelocity;
        /// <summary>접지 붙이기 최소 깊이 (m).</summary>
        public float SnapDepth;
        /// <summary>접지 붙이기 깊이를 속도에 비례해 늘리는 계수: 깊이 = max(SnapDepth, |수평속도|·dt·이 값).</summary>
        public float SnapSpeedScale;
        public float CoyoteSeconds;
        public float MaxStepSeconds;
        /// <summary>설치물 점유 질의를 도는 서브스텝 최대 길이 (m) — 칸 절반.</summary>
        public float SubstepMeters;
        public int StallFrames;
        public float StallFraction;

        // ── 보조 기능 켜기 ──
        public bool MatchSlope;
        public bool Snap;
        public bool EnforceClimb;
        public bool DynamicStep;
        public bool LedgeAssist;
        public bool SideDamping;
        /// <summary>
        /// 옆 접촉 감속을 적용하는 문턱: (이동 방향으로 실제 간 속도 / 원래 속도) 가 이 값보다 작을 때만 속도를 실제 간 속도로 깎는다.
        /// 1 이면 닿기만 해도 매 틱 깎는다 (벽을 비스듬히 긁으면 cosα 배씩 지수적으로 줄어 기어간다 — 측정 D5: 35° 굴 막다른 끝에서 몸을 돌려 올라오려던
        /// ATV·트럭이 옆 접촉 때마다 속도가 0 으로 깎여 영영 못 올라왔다). **기본 0.25** = 정면 충돌(거의 못 간 경우)에만 깎는다: D5 에서 같은 상황이 ATV 102프레임·트럭 453프레임 만에 풀렸다.
        /// </summary>
        public float SideDampMaxAlongFraction;
        /// <summary>접지 붙이기 구 스윕이 모서리에 걸쳐 법선이 가파르게 나오면, 발 밑 중심 레이로 면 자체의 기울기를 다시 본다.</summary>
        public bool SnapRayFallback;

        public float EffectiveWidth => 2f * (Radius + SkinWidth);
        public float EffectiveHeight => Height + 2f * SkinWidth;

        static VehicleMotorParams Common()
        {
            return new VehicleMotorParams
            {
                FrictionDecel = 6f, ReverseRatio = 0.4f,
                SlopeLimitDeg = VehicleSpec.MaxSlopeDegrees + VehicleSpec.ClimbToleranceDegrees,
                ClimbLimitDeg = VehicleSpec.MaxSlopeDegrees, ClimbToleranceDeg = VehicleSpec.ClimbToleranceDegrees,
                BaseStepMax = 0.3f, StepMin = 0.05f, FixedStepOffset = 0.3f, StepLookAhead = 0f,
                StepMax = 1.0f, LedgeStepOffset = 1.2f, SmallAssistStep = 0.65f, LedgeTolerance = 0.05f, AssistPushSpeed = 3f, AssistSlopeLimitDeg = 0f,
                LandingWindow = 1.5f, LandingAhead = 2.5f, LandingStep = 0.25f,
                Gravity = -22f, TerminalVelocity = -40f, SnapDepth = 0.3f, SnapSpeedScale = 1.8f,
                CoyoteSeconds = 0.1f, MaxStepSeconds = 0.05f, SubstepMeters = 0.5f,
                StallFrames = 30, StallFraction = 0.1f,
                MatchSlope = true, Snap = true, EnforceClimb = false, DynamicStep = true, LedgeAssist = true, SideDamping = true, SideDampMaxAlongFraction = 0.25f, SnapRayFallback = true,
            };
        }

        /// <summary>
        /// 이 차량 종류의 모터 파라미터 — 몸 크기(반지름·높이·skin)·최대 속도·가속·후진 비율·선회·최대 오르막·넘는 턱 높이를 <see cref="VehicleSpec"/> 에서 읽는다.
        /// 오르막: 보증 각도 + 삼각형 오차 허용각을 매 틱 CC에 반영한다(<c>ApplyControllerSettings</c>).
        /// </summary>
        public static VehicleMotorParams For(VehicleKind kind)
        {
            var p = Common();
            p.Radius = VehicleSpec.ControllerRadius(kind);
            p.Height = VehicleSpec.ControllerHeight(kind);
            p.SkinWidth = VehicleSpec.SkinWidth(kind);
            p.MaxSpeed = VehicleSpec.MaxSpeed(kind);
            p.Accel = VehicleSpec.Acceleration(kind);
            p.ReverseRatio = VehicleSpec.ReverseSpeedRatio;
            p.MaxTurnDegPerSec = VehicleSpec.TurnRate(kind);
            p.TurnAccelerationDegPerSecSq = VehicleSpec.TurnAcceleration(kind);
            p.TurnDecelerationDegPerSecSq = VehicleSpec.TurnDeceleration(kind);
            p.ClimbLimitDeg = VehicleSpec.MaxSlopeDegrees;
            p.SlopeLimitDeg = VehicleSpec.MaxSlopeDegrees + p.ClimbToleranceDeg;
            p.StepMax = VehicleSpec.MaxStepHeight;
            p.InclinedStepMax = VehicleSpec.MaxInclinedStepHeight;
            p.InclinedStepMinRun = VehicleSpec.MinInclinedStepRun;
            p.StepLookAhead = p.Radius + 1.0f;
            p.AssistSlopeLimitDeg = VehicleSpec.RidgeAssistSlopeDegrees;
            return p;
        }

        /// <summary>보조 기능을 전부 끈 순정 CharacterController (중력만 얹는다).</summary>
        public VehicleMotorParams Plain(float stepOffset, float slopeLimitDeg)
        {
            var p = this;
            p.MatchSlope = false; p.Snap = false; p.EnforceClimb = false; p.DynamicStep = false; p.LedgeAssist = false;
            p.FixedStepOffset = stepOffset; p.SlopeLimitDeg = slopeLimitDeg;
            return p;
        }
    }

    /// <summary>
    /// 자유 주행 차량의 이동 모터 (MonoBehaviour 아님). CharacterController 와 상태를 받아 <see cref="Tick"/> 한 번이 한 프레임이다.
    /// <see cref="Vehicle"/> 컴포넌트가 하나씩 들고 있고, 모터 단독 측정·증명 테스트(VehicleMotorTests)는 맨 CharacterController 에 직접 물린다.
    ///
    /// 설계 §1-3: 조향(S3) · 가속 곡선 · 경사 세로 맞춤 · 접지 붙이기 · 접지 유예 · dt 상한 · 동적 stepOffset ·
    /// 턱 올라서기(막혔을 때만 큰 stepOffset 으로 재시도 + 착지면 검사) · 스톨 가드 · 서브스텝 + 설치물 점유 질의(원 vs 칸 AABB 밀어내기) ·
    /// 차량끼리 원-원 밀어내기(<see cref="Others"/>). 측정 근거와 상수는 VehicleMotorMeasureTests(E*·D*)의 [검증] 로그와 DEVLOG 의 차량 모터 절을 본다.
    /// OnControllerColliderHit 은 CC 와 같은 GameObject 의 MonoBehaviour 에만 오므로 <see cref="Vehicle"/> 컴포넌트가 <see cref="OnControllerHit"/> 로 넘긴다.
    /// </summary>
    public sealed class VehicleMotor
    {
        readonly CharacterController cc;
        readonly Transform t;
        public VehicleMotorParams P;

        /// <summary>설치물 점유 질의 (칸 좌표 → 막는가). null 이면 설치물 처리를 통째로 건너뛴다.</summary>
        public Func<Vector3Int, bool> Obstacle;

        /// <summary>물리 질의 마스크 (머리 위 여유·접지 붙이기·착지 검사). 기본은 전부 — 호출자가 차량이 실제로 부딪히는 레이어로 좁힌다.</summary>
        public int QueryMask = ~0;

        /// <summary>
        /// 같은 월드의 다른 차량 모터들. 차량끼리는 CharacterController 충돌(레이어 행렬 켬)에 맡기면 안 된다 — 측정 E10: 반지름이 큰 트럭의 아랫구가
        /// 작은 ATV 캡슐 윗부분과 닿으면 접촉 법선이 위로 10도쯤 기울어(걸을 만한 경사로 판정) 트럭이 정지한 ATV 를 **타고 넘어 지나갔다**(최고 y +1.79).
        /// 그래서 차량 레이어끼리는 행렬에서 끄고(Physics.IgnoreLayerCollision), 모터가 원-원(발자국 반지름 r+skin) 밀어내기로 막는다.
        /// 서브스텝마다 CC 이동 뒤에 푼다 (설치물 밀어내기와 같은 자리). null 이면 건너뛴다.
        /// </summary>
        public VehicleMotor[] Others;

        // ── 상태 ──
        public float HeadingDeg { get; private set; }
        public float TurnVelocityDegPerSec { get; private set; }
        public float Speed { get; private set; }            // 부호 있는 전진 속도 (m/s)
        public float VerticalVelocity { get; private set; }
        public Vector3 GroundNormal { get; private set; } = Vector3.up;
        public bool Blocked { get; private set; }

        public Vector3Int? BlockingInstallCell { get; private set; }
        public CollisionFlags LastFlags { get; private set; }

        // ── 진단 ──
        public int LastSnapOutcome { get; private set; }   // 0 시도 없음 / 1 못 맞힘 / 2 급경사 / 3 내림
        public int SnapCount { get; private set; }
        public int ClimbRejects { get; private set; }
        public float LastStepOffset { get; private set; }
        public float LastCeilingRoom { get; private set; }
        public int LastSubsteps { get; private set; }
        public int ObstaclePushes { get; private set; }
        public int ObstacleUnresolved { get; private set; }
        public long ObstacleQueries { get; private set; }
        public float LastAchievedSpeed { get; private set; }
        public int AssistAttempts { get; private set; }
        public int AssistAccepted { get; private set; }
        public int AssistRejectedNoProgress { get; private set; }
        public int AssistRejectedHeight { get; private set; }
        public int AssistRejectedLanding { get; private set; }
        public int AssistRejectedNoTop { get; private set; }
        /// <summary>윗면 높이를 못 재서 작은 단(<see cref="VehicleMotorParams.SmallAssistStep"/>)으로 시도한 횟수 / 그중 받아들인 횟수.</summary>
        public int AssistSmallTries { get; private set; }
        public int AssistSmallAccepted { get; private set; }
        public int AssistNoHeadroom { get; private set; }
        /// <summary>착지 검사 진단: 평균 경사로 거부한 횟수 / 가파른 연속 구간 상승량으로 거부한 횟수 / 표본 모자라 옛 검사로 돌아간 횟수 / 마지막 평균 경사(°)·가파른 구간 상승(m).</summary>
        public int LandingSlopeRejects { get; private set; }
        public int LandingRunRejects { get; private set; }
        public int LandingFallbacks { get; private set; }
        public float LastLandingSlopeDeg { get; private set; }
        public float LastLandingRun { get; private set; }
        public float LastLedgeProbe { get; private set; }
        public float LastAssistDy { get; private set; }
        /// <summary>마지막 Move 동안 닿은 옆면(normal.y ≤ 0.2) 중 마지막 것 — 낀 이유를 로그로 보려는 진단용.</summary>
        public Vector3 LastSideNormal { get; private set; }
        public Vector3 LastSidePoint { get; private set; }
        public string LastSideName { get; private set; }

        bool groundHit;
        bool obstacleContact;
        bool assistAccepted;
        bool inTick;
        float commandedSpeed;
        float timeSinceGrounded;
        Vector3 supportVelocity;
        int stallCounter;

        public VehicleMotor(CharacterController controller, in VehicleMotorParams p)
        {
            cc = controller;
            t = controller.transform;
            P = p;
            ApplyControllerSettings();
        }

        public bool Grounded => cc.isGrounded;

        /// <summary>파라미터를 바꾸고 CharacterController 에 바로 반영한다 (평소엔 매 <see cref="Drive"/> 가 다시 써 넣지만, 한 번도 안 굴린 채 CC 를 읽는 쪽을 위해).</summary>
        public void Reconfigure(in VehicleMotorParams p)
        {
            P = p;
            ApplyControllerSettings();
        }

        /// <summary>CharacterController 의 OnControllerColliderHit 을 여기로 넘긴다. 발밑 면의 법선만 기억한다.</summary>
        public void OnControllerHit(ControllerColliderHit hit)
        {
            if (hit.normal.y <= 0.2f)
            {
                LastSideNormal = hit.normal;
                LastSidePoint = hit.point;
                LastSideName = hit.collider != null ? hit.collider.name : "?";
            }
            // 여러 면을 동시에 밟으면 가장 평평한 면을 쓴다 (FirstPersonController 와 같은 규칙).
            if (hit.normal.y > 0.2f && (!groundHit || hit.normal.y > GroundNormal.y))
            {
                GroundNormal = hit.normal;
                groundHit = true;
            }
        }

        /// <summary>발을 이 점에, 몸을 이 방향으로 놓고 상태를 비운다. CC 를 껐다 켠다 (켜진 채 position 을 대입하면 다음 Move 가 되돌린다).</summary>
        public void Teleport(Vector3 foot, float yawDeg)
        {
            bool wasEnabled = cc.enabled;
            cc.enabled = false;
            t.SetPositionAndRotation(foot, Quaternion.Euler(0f, yawDeg, 0f));
            cc.enabled = wasEnabled;
            Physics.SyncTransforms();
            HeadingDeg = yawDeg;
            TurnVelocityDegPerSec = 0f;
            Speed = 0f;
            VerticalVelocity = 0f;
            GroundNormal = Vector3.up;
            groundHit = false;
            timeSinceGrounded = 0f;
            supportVelocity = Vector3.zero;
            stallCounter = 0;
            Blocked = false;
        }

        /// <summary>
        /// 그 자리에서 즉시 멈춘다 (속도·원하는 속도·막힘 카운터를 비운다). 위치는 안 건드린다 — 달리는 차에서 F 로 내릴 때 차가 관성으로 더 미끄러지지 않게.
        /// 세로 속도는 그대로다 (공중에 떠 있었다면 계속 떨어진다).
        /// </summary>
        public void Halt()
        {
            Speed = 0f;
            TurnVelocityDegPerSec = 0f;
            commandedSpeed = 0f;
            stallCounter = 0;
            Blocked = false;
        }

        // ═══ 한 틱 ═══

        /// <summary>차체를 기준으로 조향·구동하고, 이어서 지형 충돌을 적용한다.</summary>
        public void Tick(in VehicleInput input, float dt)
        {
            dt = Mathf.Min(dt, P.MaxStepSeconds);
            if (dt <= 0f) return;

            Steer(input, dt);
            t.rotation = Quaternion.Euler(0f, HeadingDeg, 0f);

            Vector3 dir = Quaternion.Euler(0f, HeadingDeg, 0f) * Vector3.forward;
            inTick = true;
            Drive(dir * Speed, dt);
            inTick = false;

            // 벽에 부딪혔으면 못 간 만큼 속도를 잃는다 (벽을 향해 가속을 쌓아 두지 않는다).
            // (턱을 올라서는 걸음은 막힌 게 아니다 — 속도를 깎으면 1m 턱에 7초 걸린다: P2 2차 ATV 0.9m 턱)
            if (P.SideDamping && !assistAccepted && ((LastFlags & CollisionFlags.Sides) != 0 || obstacleContact) && Mathf.Abs(Speed) > 0.01f)
            {
                // LastAchievedSpeed 는 이동 방향(후진이면 뒤쪽)으로 잰 값이라 부호를 뒤집을 필요가 없다.
                float along = Mathf.Max(0f, LastAchievedSpeed);
                if (along < Mathf.Abs(Speed) * P.SideDampMaxAlongFraction)
                {
                    float collisionSpeed = Mathf.Sign(Speed) * along;
                    Vector3 travelDirection = Speed < 0f ? -dir : dir;
                    Speed = OnUphillRidge(GroundNormal, travelDirection)
                        ? Mathf.MoveTowards(Speed, collisionSpeed, P.Accel * VehicleSpec.RidgeSpeedLossPerAcceleration * dt)
                        : collisionSpeed;
                }
            }

            // 스톨 판정은 현재 속도가 아니라 **운전자가 원하는 속도**로 한다 — 막혀서 속도가 0 으로 깎이면 "원하는 속도" 가 0 이 되어 영영 안 걸린다(P4 에서 확인).
            // Blocked 는 플래그일 뿐이다: 속도를 매 틱 0 으로 누르면 출발이 영영 안 된다(측정: 막다른 굴 바닥에서 몸을 돌린 트럭이 못 올라왔다),
            // 매 틱 옆으로 흔드는 것(nudge)도 접지를 깨고 좁은 굴에서 역효과였다 — 낀 차는 Unstick() 으로 구출한다.
            UpdateBlockedByIntent(commandedSpeed);
        }

        void UpdateBlockedByIntent(float commanded)
        {
            if (commanded > 0.5f && LastAchievedSpeed < P.StallFraction * commanded) stallCounter++;
            else { stallCounter = 0; Blocked = false; }
            if (stallCounter >= P.StallFrames) Blocked = true;
        }

        void Steer(in VehicleInput input, float dt)
        {
            Vector2 keys = input.Move;
            float throttle = Mathf.Clamp(keys.y, -1f, 1f);
            float targetSpeed = P.MaxSpeed * (throttle < 0f ? P.ReverseRatio : 1f) * throttle;

            if (input.RouteBearingDeg is float bearing)
            {
                TurnVelocityDegPerSec = 0f;
                float routeRate = P.MaxTurnDegPerSec * Mathf.Lerp(0.25f, 1f, Mathf.Abs(Speed) / 2f);
                targetSpeed = FollowValidationRoute(keys, bearing, routeRate * dt);
            }
            else UpdateDriverTurn(keys.x, throttle, dt);

            commandedSpeed = Mathf.Abs(targetSpeed);
            float acceleration = commandedSpeed > 0.001f ? P.Accel : P.FrictionDecel;
            Speed = Mathf.MoveTowards(Speed, targetSpeed, acceleration * dt);
        }

        void UpdateDriverTurn(float steering, float throttle, float dt)
        {
            float speed = Mathf.Abs(Speed);
            if (speed <= 0.01f && Mathf.Abs(throttle) <= 0.01f)
            {
                TurnVelocityDegPerSec = 0f;
                return;
            }

            float previous = TurnVelocityDegPerSec;
            float travelSign = Mathf.Sign(speed > 0.01f ? Speed : throttle);
            float speedFraction = Mathf.Lerp(VehicleSpec.LowSpeedTurnFraction, 1f, speed / VehicleSpec.FullTurnSpeed);
            float target = Mathf.Clamp(steering, -1f, 1f) * travelSign * P.MaxTurnDegPerSec * speedFraction;

            // 반대 조향은 먼저 기존 회전을 멈춘 뒤 반대로 가속한다.
            if (target * previous < 0f) target = 0f;
            float acceleration = Mathf.Abs(target) > Mathf.Abs(previous)
                ? P.TurnAccelerationDegPerSecSq : P.TurnDecelerationDegPerSecSq;
            TurnVelocityDegPerSec = Mathf.MoveTowards(previous, target, acceleration * dt);
            if (previous != 0f || TurnVelocityDegPerSec != 0f)
                HeadingDeg = Mathf.Repeat(HeadingDeg + (previous + TurnVelocityDegPerSec) * (0.5f * dt), 360f);
        }

        // 기존 갱도·충돌 검증의 주행 경로를 재현할 때 사용하는 월드 방위 제어.
        float FollowValidationRoute(Vector2 move, float bearing, float maxTurn)
        {
            if (move.sqrMagnitude > 1f) move.Normalize();
            const float dead = 0.01f;
            if (move.y < -dead) return -P.MaxSpeed * P.ReverseRatio;
            if (move.y <= dead && Mathf.Abs(move.x) <= dead) return 0f;

            float offset = Mathf.Atan2(move.x, Mathf.Max(move.y, 0f)) * Mathf.Rad2Deg;
            float targetHeading = bearing + offset;
            HeadingDeg = Mathf.MoveTowardsAngle(HeadingDeg, targetHeading, maxTurn);
            float error = Mathf.DeltaAngle(HeadingDeg, targetHeading);
            return Mathf.Cos(error * Mathf.Deg2Rad) >= 0.3f ? P.MaxSpeed * Mathf.Min(1f, move.magnitude) : 0f;
        }

        /// <summary>
        /// 조향 없이 수평 속도 벡터(m/s)로 한 틱 움직인다 — 모터의 나머지 전부(경사 맞춤·중력·stepOffset·Move·턱 올라서기·붙이기·스톨)를 돈다.
        /// 보조 기능을 끈 파라미터로 부르면 순정 CC 측정이 된다.
        /// </summary>
        public void Drive(Vector3 planar, float dt)
        {
            dt = Mathf.Min(dt, P.MaxStepSeconds);
            if (dt <= 0f) return;
            planar.y = 0f;

            ApplyControllerSettings();
            Vector3 startPos = t.position;
            Vector3 dirH = planar.sqrMagnitude > 1e-8f ? planar.normalized : Vector3.zero;
            obstacleContact = false;
            BlockingInstallCell = null;
            assistAccepted = false;

            UpdateStepOffset(dirH);

            bool grounded = cc.isGrounded;
            bool wasGrounded = grounded;
            if (grounded) timeSinceGrounded = 0f; else timeSinceGrounded += dt;
            bool groundedForSlope = grounded || timeSinceGrounded <= P.CoyoteSeconds;

            if (grounded && VerticalVelocity < 0f) VerticalVelocity = -2f;

            bool sideBank = false;
            if (P.MatchSlope && groundedForSlope)
            {
                Vector3 n = GroundNormal;
                Vector3 forward = dirH == Vector3.zero ? t.forward : dirH;
                sideBank = IsSideBank(n, startPos, forward);
                if (sideBank)
                {
                    // 둥근 벽 쪽으로 미는 성분을 없애고 경사의 낮은 쪽으로 빠져나온다.
                    Vector3 downhill = Vector3.ProjectOnPlane(n, Vector3.up).normalized;
                    planar -= downhill * Mathf.Min(0f, Vector3.Dot(planar, downhill));
                    planar += downhill * VehicleSpec.CrossSlopeSlideSpeed;
                    cc.stepOffset = 0f;
                }
                else if (dirH != Vector3.zero)
                {
                    float slope = ForwardRise(n, dirH);
                    float maxGrade = Mathf.Tan(P.SlopeLimitDeg * Mathf.Deg2Rad);
                    float trend = UphillGrade(dirH, slope, maxGrade);
                    float speed = planar.magnitude;
                    if (trend > 0.15f)
                    {
                        float topSpeed = P.MaxSpeed * (Vector3.Dot(dirH, t.forward) < 0f ? P.ReverseRatio : 1f);
                        speed = Mathf.Min(speed, topSpeed * VehicleSpec.UphillPathSpeedFraction / Mathf.Sqrt(1f + trend * trend));
                    }
                    planar = dirH * speed;
                    if (Mathf.Abs(slope) <= maxGrade) planar.y = slope * speed;
                }
            }

            VerticalVelocity = Mathf.Max(VerticalVelocity + P.Gravity * dt, P.TerminalVelocity);

            GroundNormal = Vector3.up;
            groundHit = false;

            Vector3 delta = (planar + Vector3.up * VerticalVelocity) * dt;
            MoveSub(delta);

            // 앞이 막혔으면(턱) 큰 stepOffset 으로 한 번 더 — 착지면이 걸을 만하고 높이가 StepMax 이내일 때만 받아들인다.
            if (P.LedgeAssist && wasGrounded && dirH != Vector3.zero && !sideBank && !IsSideBank(GroundNormal, t.position, dirH))
                assistAccepted = TryLedgeAssist(startPos, dirH, delta, dt);

            LastSnapOutcome = 0;
            if (P.Snap && wasGrounded && !cc.isGrounded && VerticalVelocity <= 0f)
                SnapToGround(planar, dt);

            // (선택) 접촉 법선으로 최대 오르막 강제 — 측정 결과 턱 올라서기와 충돌해(E2/P2) 기본은 끈다.
            Vector3 endPos = t.position;
            if (P.EnforceClimb && groundHit)
            {
                float cosLimit = Mathf.Cos((P.ClimbLimitDeg + P.ClimbToleranceDeg) * Mathf.Deg2Rad);
                if (GroundNormal.y < cosLimit && endPos.y - startPos.y > 0.005f)
                {
                    RevertTo(startPos);
                    ClimbRejects++;
                    VerticalVelocity = 0f;
                    endPos = startPos;
                    LastAchievedSpeed = 0f;
                    if (!inTick) UpdateBlocked(planar, 0f, dt);
                    return;
                }
            }

            Vector3 movedH = endPos - startPos;
            Vector3 motion = groundedForSlope && !sideBank ? movedH / dt : Vector3.zero;
            supportVelocity = Vector3.Lerp(supportVelocity, motion, 1f - Mathf.Exp(-dt / 0.2f));
            movedH.y = 0f;
            float achieved = dirH == Vector3.zero ? 0f : Vector3.Dot(movedH, dirH) / dt;
            LastAchievedSpeed = achieved;
            if (!inTick) UpdateBlocked(planar, achieved, dt);   // Tick 은 운전 의도로 따로 판정한다
        }

        static readonly Collider[] unstickHits = new Collider[8];

        /// <summary>
        /// 끼었을 때(Blocked) 구출: 차를 위로 들어 올려 진행 방향으로 한 뼘 옮겨 놓는다. 후보 자리 {위+앞 forward, 위+앞 forward/2, 위} 중
        /// 차 캡슐(자기 자신 제외)이 비는 첫 자리에 CC 를 껐다 켜며 놓는다. 어디도 안 비면 false.
        /// (측정 P4: 35도 드릴 굴 바닥의 국소 홈에 낀 ATV 는 후진·시선 조정으로 안 풀린다. 낀 차는 이걸로 구하고, 그래도 안 되면 X 철거로 언제나 회수할 수 있다.)
        /// </summary>
        public bool Unstick(float lift = 0.45f, float forward = 0.6f)
        {
            Vector3 p0 = t.position;
            Vector3 dir = Quaternion.Euler(0f, HeadingDeg, 0f) * Vector3.forward;
            Vector3[] candidates =
            {
                p0 + Vector3.up * lift + dir * forward,
                p0 + Vector3.up * lift + dir * (forward * 0.5f),
                p0 + Vector3.up * lift,
            };
            foreach (var c in candidates)
            {
                Vector3 bottom = c + Vector3.up * P.Radius;
                Vector3 top = c + Vector3.up * (P.Height - P.Radius);
                int n = Physics.OverlapCapsuleNonAlloc(bottom, top, P.Radius * 0.98f, unstickHits, QueryMask, QueryTriggerInteraction.Ignore);
                bool free = true;
                for (int i = 0; i < n; i++)
                    if (unstickHits[i] != null && unstickHits[i].transform != t && !unstickHits[i].transform.IsChildOf(t)) { free = false; break; }
                if (!free) continue;
                RevertTo(c);
                VerticalVelocity = 0f;
                Speed = 0f;
                TurnVelocityDegPerSec = 0f;
                stallCounter = 0;
                Blocked = false;
                return true;
            }
            return false;
        }

        void UpdateBlocked(Vector3 planar, float achieved, float dt)
        {
            float wanted = new Vector2(planar.x, planar.z).magnitude;
            if (wanted > 0.5f && achieved < P.StallFraction * wanted) stallCounter++;
            else { stallCounter = 0; Blocked = false; }
            if (stallCounter >= P.StallFrames) Blocked = true;
        }

        void RevertTo(Vector3 pos)
        {
            bool wasEnabled = cc.enabled;
            cc.enabled = false;
            t.position = pos;
            cc.enabled = wasEnabled;
            Physics.SyncTransforms();
        }

        void ApplyControllerSettings()
        {
            if (!Mathf.Approximately(cc.radius, P.Radius)) cc.radius = P.Radius;
            if (!Mathf.Approximately(cc.height, P.Height)) cc.height = P.Height;
            var center = new Vector3(0f, P.Height * 0.5f, 0f);
            if ((cc.center - center).sqrMagnitude > 1e-8f) cc.center = center;
            if (!Mathf.Approximately(cc.skinWidth, P.SkinWidth)) cc.skinWidth = P.SkinWidth;
            if (!Mathf.Approximately(cc.slopeLimit, P.SlopeLimitDeg)) cc.slopeLimit = P.SlopeLimitDeg;
        }

        // ═══ stepOffset ═══

        void UpdateStepOffset(Vector3 dirH)
        {
            float target;
            if (P.DynamicStep)
            {
                float room = MeasureCeilingRoom(t.position);
                if (P.StepLookAhead > 0f && dirH != Vector3.zero)
                    room = Mathf.Min(room, MeasureCeilingRoom(t.position + dirH * P.StepLookAhead));
                LastCeilingRoom = room;
                target = Mathf.Max(P.StepMin, Mathf.Min(P.BaseStepMax, room - P.SkinWidth - 0.01f));
            }
            else target = P.FixedStepOffset;

            LastStepOffset = target;
            if (!Mathf.Approximately(cc.stepOffset, target)) cc.stepOffset = target;
        }

        /// <summary>
        /// 서 있는 캡슐 머리 위 천장까지의 빈 높이 (m, 캡슐 윗면 기준). 시작점이 자기 CC 와 겹치므로 SphereCast 가 자기 자신은 무시한다.
        /// </summary>
        public float MeasureCeilingRoom(Vector3 foot)
        {
            float probe = P.LedgeStepOffset + P.SkinWidth + 0.2f;
            Vector3 headCenter = foot + Vector3.up * (P.Height - P.Radius);
            if (!Physics.SphereCast(headCenter, P.Radius * 0.9f, Vector3.up, out var hit, probe, QueryMask, QueryTriggerInteraction.Ignore))
                return probe;
            return Mathf.Max(0f, hit.distance - 0.1f * P.Radius);   // 반지름 0.9r 구가 닿은 거리 → 캡슐 윗면(반지름 r)까지의 여유
        }

        // ═══ 턱 올라서기 ═══

        /// <summary>
        /// 막힌 걸음(A)이 의도한 전진의 40% 도 못 갔고 옆(Sides)이 닿았으면, 같은 걸음을 큰 stepOffset 으로 A 의 끝에서 한 번 더 한다(B).
        /// 시도 전 조건: 앞에 걸을 만한 윗면이 있고(<see cref="ProbeLedgeHeight"/>) 그 높이가 StepMax 이내이며 머리 위 여유가 있다.
        /// B 를 받아들이는 조건: 실제로 앞으로 나갔고(의도의 절반 이상) 착지면이 걸을 만하다(ClimbLimit+허용). 아니면 A 의 끝으로 되돌린다.
        /// 이 검사가 필요한 이유(E1): stepOffset 1.0 의 CC 는 slopeLimit 을 무시하고 55~60도 면을 계단처럼 오른다.
        /// </summary>
        bool TryLedgeAssist(Vector3 startPos, Vector3 dirH, Vector3 delta, float dt)
        {
            Vector3 posA = t.position;
            Vector3 movedA = posA - startPos;
            movedA.y = 0f;
            float intended = new Vector2(delta.x, delta.z).magnitude;
            float achievedA = Vector3.Dot(movedA, dirH);
            bool uphill = OnUphillRidge(GroundNormal, dirH);
            float assistThreshold = uphill ? VehicleSpec.RidgeAssistProgressFraction : 0.4f;
            if (intended < 0.0005f || achievedA > assistThreshold * intended) return false;
            if ((LastFlags & CollisionFlags.Sides) == 0) return false;

            // 속도가 막혀서 0 근처로 깎인 채 W 만 누르고 있으면 걸음이 수 mm 라 CC 가 계단을 못 오른다 — 올라서는 걸음만 최소 속도로 민다.
            float assistSpeed = P.AssistPushSpeed;
            if (uphill)
            {
                float speedLimit = P.MaxSpeed * (Speed < 0f ? P.ReverseRatio : 1f);
                assistSpeed = Mathf.Max(assistSpeed, speedLimit * VehicleSpec.RidgeAssistSpeedFraction);
            }
            float push = assistSpeed * dt;
            if (intended < push)
            {
                delta += dirH * (push - intended);
                intended = push;
            }
            AssistAttempts++;

            // 먼저 앞 턱의 높이를 잰다. CC 는 stepOffset 만큼 턱을 여러 틱에 나눠 쪼개 오르기도 하므로(P2 1차: 1.5m 턱을 ATV 가 올랐다)
            // 틱마다 위치 변화를 재는 것으로는 높이를 못 막는다 — 시작 전에 윗면 높이를 보고 StepMax 를 넘으면 아예 시도하지 않는다.
            float stepCap = P.LedgeStepOffset;
            if (ProbeLedgeHeight(posA, dirH, out float ledgeHeight))
            {
                LastLedgeProbe = ledgeHeight;
                if (ledgeHeight + P.SkinWidth > P.StepMax + P.LedgeTolerance) { AssistRejectedHeight++; return false; }
            }
            else
            {
                // 윗면을 못 쟀다 — 걸을 만한 윗면이 없거나(가파른 벽·경사), 앞 지면이 "경사 상승분" 으로 설명돼 턱이 지워졌다. 후자는 사람이 드릴로 판 굴 바닥에서 일어난다(3d 실측):
                // 구를 1.5m 간격으로 이은 바닥은 0.3~0.8m 높이의 가파른(50~64도) 홈이 계속 이어지는데, 발 밑 중심 레이가 완만한 면을 읽으면 앞 높이가 전부 "경사" 로 설명돼
                // 턱이 없는 것으로 판정돼 영영 못 올랐다(37도 굴 깊이 25 에서 3482번 윗면없음). 높이를 증명하지 못한 채 큰 stepOffset(1.2)을 주면 StepMax 를 넘는 턱을 오를 수 있으니
                // 대신 **작은 단(SmallAssistStep)** 으로만 시도한다 — 0.65 의 CC 는 1.0m 를 넘지 못하고, 착지면 검사(LandingWalkable)가 가파른 경사를 계단처럼 오르는 것을 막는다.
                AssistRejectedNoTop++;
                if (P.SmallAssistStep <= P.BaseStepMax + 0.05f) return false;
                stepCap = P.SmallAssistStep;
                AssistSmallTries++;

                // 구 홈 사이를 이어 달리는 능선 보조는 경사 이동량을 공유한다. 높이가 확인된 단차의 보조 걸음은 위 분기에서 처리한다.
                float grade = UphillGrade(dirH, ForwardRise(GroundNormal, dirH), Mathf.Tan(P.SlopeLimitDeg * Mathf.Deg2Rad));
                if (uphill && grade > 0.15f)
                {
                    float topSpeed = P.MaxSpeed * (Speed < 0f ? P.ReverseRatio : 1f);
                    float remaining = topSpeed * dt * VehicleSpec.UphillPathSpeedFraction / Mathf.Sqrt(1f + grade * grade)
                        - Mathf.Max(0f, achievedA);
                    if (remaining < intended)
                    {
                        if (remaining < 0.0005f) return false;
                        delta *= remaining / intended;
                        intended = remaining;
                    }
                }
            }

            float room = MeasureCeilingRoom(posA);
            float bigStep = Mathf.Min(stepCap, room - P.SkinWidth - 0.01f);
            bool canStepUp = bigStep > P.BaseStepMax + 0.05f;
            // 머리 위 여유가 모자라 큰 단을 못 줘도 slopeLimit 만 푼 걸음은 시도한다 (아래 AssistSlopeLimitDeg — 굵은 캡슐이 좁은 경사 굴에서 능선을 타넘는 길).
            bool canRaiseSlope = P.AssistSlopeLimitDeg > cc.slopeLimit + 1f;
            if (!canStepUp && !canRaiseSlope) { AssistNoHeadroom++; return false; }

            var flagsA = LastFlags;
            var normalA = GroundNormal;
            bool hitA = groundHit;
            float stepBefore = cc.stepOffset;
            float slopeBefore = cc.slopeLimit;

            if (canStepUp) cc.stepOffset = bigStep;
            if (canRaiseSlope) cc.slopeLimit = P.AssistSlopeLimitDeg;
            groundHit = false;
            GroundNormal = Vector3.up;
            MoveSub(delta);
            cc.stepOffset = stepBefore;
            cc.slopeLimit = slopeBefore;

            Vector3 posB = t.position;
            Vector3 movedB = posB - posA;
            movedB.y = 0f;
            float progressB = Vector3.Dot(movedB, dirH);
            float dy = posB.y - startPos.y;

            bool ok = progressB > 0.5f * intended;
            if (!ok) AssistRejectedNoProgress++;
            if (ok && (IsSideBank(GroundNormal, posB, dirH) || !LandingWalkable(posB, dirH))) { ok = false; AssistRejectedLanding++; }

            if (ok)
            {
                AssistAccepted++;
                if (stepCap < P.LedgeStepOffset) AssistSmallAccepted++;
                LastAssistDy = dy;
                return true;
            }

            if ((posB - posA).sqrMagnitude > 1e-6f)
            {
                RevertTo(posA);
                cc.Move(Vector3.down * 0.002f);   // 접지 상태(isGrounded)를 되살린다
            }
            LastFlags = flagsA;
            GroundNormal = normalA;
            groundHit = hitA;
            return false;
        }

        bool OnUphillRidge(Vector3 normal, Vector3 travelDirection) =>
            normal.y >= Mathf.Cos(P.AssistSlopeLimitDeg * Mathf.Deg2Rad)
            && Vector3.Dot(normal, travelDirection) < -0.15f
            && !IsSideBank(normal, t.position, travelDirection);

        static float ForwardRise(Vector3 normal, Vector3 forward) =>
            -Vector3.Dot(normal, forward) / Mathf.Max(normal.y, 0.01f);

        bool IsSideBank(Vector3 normal, Vector3 foot, Vector3 forward)
        {
            float cross = Mathf.Abs(Vector3.Dot(normal, Vector3.Cross(Vector3.up, forward)));
            if (cross <= normal.y * Mathf.Tan(VehicleSpec.CrossSlopeDegrees * Mathf.Deg2Rad)
                || cross <= 1.2f * Mathf.Abs(Vector3.Dot(normal, forward))) return false;

            // 드릴 홈의 비스듬한 삼각형도 옆 법선을 준다. 접촉이 비스듬해도 앞뒤 바닥이 이어지면 종방향 주행면이다.
            float span = P.Radius * 0.8f;
            if (!TryFloorPoint(foot, forward, span, out var ahead) || !TryFloorPoint(foot, forward, -span, out var behind))
                return true;
            float grade = (ahead.y - behind.y) / (2f * span);
            return Mathf.Abs(grade) < 0.25f || Mathf.Abs(grade) > Mathf.Tan(P.SlopeLimitDeg * Mathf.Deg2Rad);
        }

        bool TryFloorPoint(Vector3 foot, Vector3 forward, float offset, out Vector3 point)
        {
            float lift = 0.75f + Mathf.Abs(offset);
            var origin = foot + forward * offset + Vector3.up * lift;
            bool found = Physics.Raycast(origin, Vector3.down, out var hit, lift + 1.25f + Mathf.Abs(offset),
                QueryMask, QueryTriggerInteraction.Ignore);
            point = hit.point;
            return found;
        }

        float UphillGrade(Vector3 forward, float localGrade, float maxGrade)
        {
            // 구 홈 가장자리 한 점이 평평하거나 가파르게 읽혀도 직전 주행의 상승 추세를 같이 사용한다.
            float along = Vector3.Dot(supportVelocity, forward);
            float recentGrade = along > 0.5f ? supportVelocity.y / along : 0f;
            return Mathf.Clamp(Mathf.Max(localGrade, recentGrade), 0f, maxGrade);
        }

        /// <summary>
        /// 앞 턱의 윗면 높이(발 기준 m)를 잰다: 진행 방향으로 ρ+0.25 ~ ρ+1.25m 앞(0.25m 간격 5곳)에서 발 위 StepMax+허용+0.25m 높이에서 아래로 쏘아,
        /// 윗면 기준 각도 이하에 맞은 것 중 **가장 높은** 높이를 돌려준다. 첫 번째 평면을 쓰면 안 된다 —
        /// 턱 모서리는 Surface Nets 가 둥글려서(반경 ≈0.25~0.5m) 모서리 바로 앞이 이미 "걸을 만한" 법선인데 윗면보다 낮다(P2 2차: 1.1m 턱을 1.0 으로 읽어 통과시켰다).
        /// 걸을 만한 윗면이 없거나(가파른 경사·높은 벽) 발보다 낮으면 false.
        /// </summary>
        bool ProbeLedgeHeight(Vector3 foot, Vector3 dirH, out float height)
        {
            height = 0f;
            float cosLimit = Mathf.Cos(VehicleSpec.LedgeTopMaxSlopeDegrees * Mathf.Deg2Rad);
            float rho = P.Radius + P.SkinWidth;
            float above = P.StepMax + P.LedgeTolerance + 0.25f;

            // 오르막 위의 턱: 지면이 이미 진행 방향으로 rise(m/m) 만큼 오르므로 그만큼은 턱 높이가 아니다 (35도 굴 바닥의 작은 모서리를 1m 넘는 턱으로 읽어 거부했다 — P4).
            // 접촉 콜백의 법선은 못 쓴다: 턱 모서리에 걸쳐 선 순간엔 모서리 법선(경사처럼 기운 값)이라 턱 윗면 높이가 "경사 상승분" 으로 지워진다.
            // 지면 기울기는 발 밑 중심 레이 하나로 잰다. (시도했다가 되돌린 것: 몸 뒤 레이와의 min — 막다른 굴 끝의 오목한 바닥 뒤쪽이 내리막으로 읽혀 기울기가
            // 틀어지고 30°·35° 트럭 시선 고정이 영영 못 올라왔다. D5/P4.) 대신 아래 raw 우선 규칙으로 D6 결함을 푼다.
            float riseCenter = GroundRise(foot, dirH);
            float rise = float.IsNaN(riseCenter) ? 0f : riseCenter;

            // 기울기 보정 없는 높이(raw)와 보정한 높이(corrected) 둘 다 잰다. raw 가 한계 이내면 보정이 필요 없다(보정은 높이를 줄이기만 한다) — 보정은 raw 가 한계를
            // 넘을 때 "그 초과분이 지면 기울기뿐인가" 를 가리는 데만 쓴다. 턱 발치의 오목한 둥근 모서리(Surface Nets 필렛)에 걸쳐 서면 중심 레이가 가파른 "경사" 를
            // 읽어 corrected 가 0 아래로 지워지는데(D6: 0.9 m 턱 중턱에서 윗면없음 256번 → 영구 정지), raw 는 0.41 m 로 멀쩡하다.
            float bestRaw = float.NegativeInfinity, bestCorrected = float.NegativeInfinity;
            for (int i = 0; i < 5; i++)
            {
                float s = rho + 0.25f + 0.25f * i;
                float lift = above + Mathf.Max(0f, s * rise);   // 레이 출발점이 오르는 지면 속에 묻히지 않게
                Vector3 o = foot + dirH * s + Vector3.up * lift;
                if (!Physics.Raycast(o, Vector3.down, out var hit, lift + 0.7f, QueryMask, QueryTriggerInteraction.Ignore)) continue;
                if (hit.normal.y < cosLimit) continue;
                float raw = hit.point.y - foot.y;
                bestRaw = Mathf.Max(bestRaw, raw);
                bestCorrected = Mathf.Max(bestCorrected, raw - s * rise);
            }
            if (bestRaw <= 0.05f) { height = bestRaw; return false; }
            height = bestRaw + P.SkinWidth <= P.StepMax + P.LedgeTolerance ? bestRaw : bestCorrected;
            return height > 0.05f;
        }

        /// <summary>at 에서 아래로 쏜 레이가 맞힌 걸을 만한 면의 진행 방향 오르막 비율 (m/m, −1~1). 못 맞혔거나 걸을 수 없을 만큼 가파르면 NaN.</summary>
        float GroundRise(Vector3 at, Vector3 dirH)
        {
            if (!Physics.Raycast(at + Vector3.up * 0.6f, Vector3.down, out var gh, 1.5f, QueryMask, QueryTriggerInteraction.Ignore)) return float.NaN;
            Vector3 n = gh.normal;
            // 기울기 추정이 목적이라 CC 의 slopeLimit 이 아니라 턱 올라서기 걸음의 한계(AssistSlopeLimitDeg)까지 읽는다 — 사람이 판 굴 바닥은 국부 법선이 43°를 넘는 능선 위에 서는 일이 잦고
            // (소형·대형 트럭이 37° 굴에서 45° 능선 위에 섰을 때 기울기를 NaN(=0)으로 읽어 굴 바닥의 오르막 전체(앞 1.5~2.5m 에서 1.1~1.9m 상승)를 "1m 넘는 턱" 으로 오인해 거부했다).
            float limit = Mathf.Max(P.SlopeLimitDeg, P.AssistSlopeLimitDeg);
            if (n.y < Mathf.Cos(limit * Mathf.Deg2Rad) || n.y <= 0.01f || IsSideBank(n, at, dirH)) return float.NaN;
            return Mathf.Clamp(ForwardRise(n, dirH), -1f, 1f);
        }

        /// <summary>
        /// 턱 올라서기 걸음(B)의 착지가 걸을 만한가 — 발자국 규모의 평균 경사 + 가파른 구간의 연속 상승으로 판정한다 (<see cref="TryWindowLanding"/>, 차량 종류와 무관).
        /// 레이가 모자라 평균을 못 내면 예전 판정(<see cref="LandingWalkableLocal"/>: 발 위 0.8m 에서 쏜 세 레이의 가장 평평한 면)으로 돌아간다.
        /// (CC 의 접촉 콜백은 턱을 올라선 직후 윗면을 안 줘서 법선을 못 쓴다 — P2.)
        /// </summary>
        bool LandingWalkable(Vector3 pos, Vector3 dirH)
        {
            if (TryWindowLanding(pos, dirH, out bool walkable)) return walkable;
            return LandingWalkableLocal(pos, dirH);
        }

        // 착지 창 표본 (재사용 — 틱당 할당 0)
        const int MaxLandingSamples = 48;
        static readonly float[] landingY = new float[MaxLandingSamples];
        static readonly bool[] landingOk = new bool[MaxLandingSamples];
        static readonly RaycastHit[] landingHits = new RaycastHit[8];

        /// <summary>
        /// 진행 방향 앞뒤의 지면 높이를 재서 발자국 규모의 평균 경사를 판정한다. 앞쪽으로 이어지는 급경사의 연속 상승도 별도로 제한한다.
        /// 보통 턱 한계를 넘는 구간은 경사면이 능선 보조 각도 이내로 최소 수평 길이만큼 이어지고 정해진 상승 이하일 때 허용한다.
        /// 표본이 모자라면(레이가 절반 넘게 빗나감) false 를 돌려주어 호출자가 옛 3레이 검사로 돌아가게 한다.
        /// </summary>
        bool TryWindowLanding(Vector3 pos, Vector3 dirH, out bool walkable)
        {
            walkable = false;
            float step = Mathf.Max(0.05f, P.LandingStep);
            int back = Mathf.RoundToInt(P.LandingWindow / step);
            int ahead = Mathf.Max(back, Mathf.RoundToInt(P.LandingAhead / step));
            int total = back + ahead + 1;
            if (total > MaxLandingSamples) return false;

            for (int k = 0; k < total; k++)
            {
                float s = (k - back) * step;
                float lift = 0.8f + Mathf.Max(0f, s);                              // 오르는 지면(45° 까지) 속에 레이 출발점이 묻히지 않게 — 너무 높이면 얕은 곳에서 지표 위로 나가 지표를 맞힌다
                Vector3 o = pos + dirH * s + Vector3.up * lift;
                float len = lift + 1.6f + Mathf.Max(0f, -s) * 1.5f;
                // 자기 CharacterController 는 건너뛴다 (QueryMask 가 전부인 모터 단독 리그에서는 캡슐 윗면이 맞아 지면 높이가 거짓으로 솟는다).
                int count = Physics.RaycastNonAlloc(o, Vector3.down, landingHits, len, QueryMask, QueryTriggerInteraction.Ignore);
                float bestDistance = float.PositiveInfinity, groundY = 0f;
                for (int i = 0; i < count; i++)
                {
                    if (landingHits[i].collider == cc || landingHits[i].distance >= bestDistance) continue;
                    bestDistance = landingHits[i].distance;
                    groundY = landingHits[i].point.y;
                }
                landingOk[k] = bestDistance < float.PositiveInfinity;
                landingY[k] = groundY;
            }

            // 최소제곱 기울기 (대칭 창 -back..back)
            int n = 0; double sumS = 0, sumY = 0;
            for (int k = 0; k <= 2 * back; k++)
            {
                if (!landingOk[k]) continue;
                n++; sumS += (k - back) * step; sumY += landingY[k];
            }
            if (n < back + 1) { LandingFallbacks++; return false; }
            double meanS = sumS / n, meanY = sumY / n, num = 0, den = 0;
            for (int k = 0; k <= 2 * back; k++)
            {
                if (!landingOk[k]) continue;
                double ds = (k - back) * step - meanS;
                num += ds * (landingY[k] - meanY); den += ds * ds;
            }
            float slope = den > 1e-9 ? (float)(num / den) : 0f;
            float tanLimit = Mathf.Tan((P.ClimbLimitDeg + P.ClimbToleranceDeg) * Mathf.Deg2Rad);
            walkable = slope <= tanLimit;
            LastLandingSlopeDeg = Mathf.Atan(slope) * Mathf.Rad2Deg;
            if (!walkable) LandingSlopeRejects++;

            if (walkable)
            {
                float run = 0f, worst = 0f, runLength = 0f, runSlope = 0f;
                float tanAssist = Mathf.Tan(P.AssistSlopeLimitDeg * Mathf.Deg2Rad);
                bool overLimit = false;
                for (int k = 0; k + 1 < total; k++)
                {
                    float dy = landingOk[k] && landingOk[k + 1] ? landingY[k + 1] - landingY[k] : 0f;
                    if (dy > step * tanLimit)
                    {
                        run += dy;
                        runLength += step;
                        runSlope = Mathf.Max(runSlope, dy / step);
                        worst = Mathf.Max(worst, run);
                        if (k + 2 < total) continue;
                    }
                    bool inclinedStep = runLength >= P.InclinedStepMinRun && runSlope <= tanAssist
                        && run <= P.InclinedStepMax;
                    if (run > P.StepMax + P.LedgeTolerance && !inclinedStep) overLimit = true;
                    run = 0f;
                    runLength = 0f;
                    runSlope = 0f;
                }
                LastLandingRun = worst;
                if (overLimit) { walkable = false; LandingRunRejects++; }
            }
            return true;
        }

        /// <summary>
        /// 예전 착지 판정(표본이 모자랄 때의 대비): 발 위 0.8m 에서 아래로 쏜 레이 세 개(중심, 진행 방향 앞·뒤 0.6r)가 맞힌 면 중 가장 평평한 면이 ClimbLimit+허용 이내인가.
        /// 턱 위는 평평하고, 55도 경사면은 세 레이 모두 가파르다. 접촉 법선 한 점이라 구 모양 홈 능선에서는 늘 가파르게 나온다는 한계가 있다.
        /// </summary>
        bool LandingWalkableLocal(Vector3 pos, Vector3 dirH)
        {
            float cosLimit = Mathf.Cos((P.ClimbLimitDeg + P.ClimbToleranceDeg) * Mathf.Deg2Rad);
            float best = -1f;
            for (int i = -1; i <= 1; i++)
            {
                Vector3 o = pos + dirH * (i * P.Radius * 0.6f) + Vector3.up * 0.8f;
                if (Physics.Raycast(o, Vector3.down, out var hit, 1.8f, QueryMask, QueryTriggerInteraction.Ignore))
                    best = Mathf.Max(best, hit.normal.y);
            }
            return best >= cosLimit;
        }

        // ═══ 접지 붙이기 ═══

        void SnapToGround(Vector3 planar, float dt)
        {
            float speedH = new Vector2(planar.x, planar.z).magnitude;
            float depth = Mathf.Max(P.SnapDepth, speedH * dt * P.SnapSpeedScale);
            if (depth <= 0f) return;

            Vector3 origin = t.position + Vector3.up * (P.Radius + 0.02f);
            float reach = depth + 0.02f + P.SkinWidth;
            if (!Physics.SphereCast(origin, P.Radius * 0.95f, Vector3.down, out var hit, reach, QueryMask, QueryTriggerInteraction.Ignore))
            { LastSnapOutcome = 1; return; }
            float cosSlope = Mathf.Cos(P.SlopeLimitDeg * Mathf.Deg2Rad);
            if (hit.normal.y < cosSlope)
            {
                // 구가 모서리(크레스트 꼭지)에 걸쳐 법선이 가파르게 나올 수 있다 — 면 자체는 완만한지 중심 레이로 다시 본다.
                if (!P.SnapRayFallback
                    || !Physics.Raycast(origin, Vector3.down, out var rayHit, reach + P.Radius, QueryMask, QueryTriggerInteraction.Ignore)
                    || rayHit.normal.y < cosSlope)
                { LastSnapOutcome = 2; return; }
            }

            cc.Move(Vector3.down * (hit.distance + 0.05f));
            LastSnapOutcome = 3;
            SnapCount++;
        }

        // ═══ 이동 + 설치물 ═══

        void MoveSub(Vector3 delta)
        {
            LastFlags = CollisionFlags.None;
            bool hasOthers = Others != null && Others.Length > 0;
            if (Obstacle == null && !hasOthers)
            {
                LastSubsteps = 1;
                LastFlags = cc.Move(delta);
                return;
            }

            float horizontal = new Vector2(delta.x, delta.z).magnitude;
            int n = Mathf.Max(1, Mathf.CeilToInt(horizontal / P.SubstepMeters));
            LastSubsteps = n;
            Vector3 piece = delta / n;
            for (int i = 0; i < n; i++)
            {
                LastFlags |= cc.Move(piece);
                if (Obstacle != null) ResolveObstacles(piece);
                if (hasOthers) ResolveVehicles();
            }
        }

        /// <summary>
        /// 다른 차량과 발자국 원(반지름 r+skin)이 겹치면(세로 구간도 겹칠 때만) 중심선 방향으로 밀어낸다. 밀어내기도 cc.Move 를 거친다 (지형 스윕을 같이 받는다).
        /// 3번 안에 못 풀면 ObstacleUnresolved 를 센다. 상대는 안 움직인다 (정지한 차를 밀지 않는다 — 설치물과 같은 규칙).
        /// </summary>
        void ResolveVehicles()
        {
            var others = Others;
            for (int pass = 0; pass < 3; pass++)
            {
                bool any = false;
                Vector3 pos = t.position;
                for (int i = 0; i < others.Length; i++)
                {
                    var o = others[i];
                    if (o == null || o == this || !o.cc.enabled || !o.cc.gameObject.activeInHierarchy) continue;   // 꺼 둔(설치 안 된) 차량은 장애물이 아니다
                    Vector3 op = o.t.position;
                    float overlapY = Mathf.Min(pos.y + P.EffectiveHeight, op.y + o.P.EffectiveHeight) - Mathf.Max(pos.y, op.y);
                    if (overlapY <= 0.05f) continue;
                    float dx = pos.x - op.x, dz = pos.z - op.z;
                    float d = Mathf.Sqrt(dx * dx + dz * dz);
                    float need = (P.Radius + P.SkinWidth) + (o.P.Radius + o.P.SkinWidth);
                    if (d >= need - 0.0005f) continue;
                    Vector3 dir = d > 1e-4f ? new Vector3(dx / d, 0f, dz / d) : -(Quaternion.Euler(0f, HeadingDeg, 0f) * Vector3.forward);
                    ObstaclePushes++;
                    obstacleContact = true;
                    cc.Move(dir * (need - d));
                    pos = t.position;
                    any = true;
                }
                if (!any) return;
            }
            ObstacleUnresolved++;
        }

        /// <summary>
        /// 발자국 원(반지름 r+skin)과 겹치는 설치물 칸을 칸 AABB 의 최근접점으로 밀어낸다. 설치물은 높이와 무관하게 **칸 전체 높이의 벽** 이다.
        /// 밀어내기도 cc.Move 를 거친다 (지형 스윕을 같이 받는다). 4번 안에 못 풀면 ObstacleUnresolved 를 센다.
        /// </summary>
        void ResolveObstacles(Vector3 movement)
        {
            float rho = P.Radius + P.SkinWidth;
            for (int pass = 0; pass < 4; pass++)
            {
                Vector3 pos = t.position;
                int x0 = Mathf.FloorToInt(pos.x - rho), x1 = Mathf.FloorToInt(pos.x + rho);
                int z0 = Mathf.FloorToInt(pos.z - rho), z1 = Mathf.FloorToInt(pos.z + rho);
                int y0 = Mathf.FloorToInt(pos.y + 0.25f), y1 = Mathf.FloorToInt(pos.y + P.Height - P.SkinWidth - 0.001f);

                float bestPen = 0f;
                Vector3 bestPush = Vector3.zero;
                Vector3Int bestCell = default;
                for (int cx = x0; cx <= x1; cx++)
                for (int cz = z0; cz <= z1; cz++)
                {
                    // 이 칸 열이 원과 겹치는지 먼저 본다 (층을 도는 질의 수를 줄인다)
                    float qx = Mathf.Clamp(pos.x, cx, cx + 1), qz = Mathf.Clamp(pos.z, cz, cz + 1);
                    float dx = pos.x - qx, dz = pos.z - qz;
                    float d = Mathf.Sqrt(dx * dx + dz * dz);
                    if (d >= rho) continue;

                    int cy = y0;
                    for (; cy <= y1; cy++)
                    {
                        ObstacleQueries++;
                        if (Obstacle(new Vector3Int(cx, cy, cz))) break;
                    }
                    if (cy > y1) continue;

                    float pen = rho - d;
                    if (pen <= bestPen) continue;
                    bestPen = pen;
                    bestCell = new Vector3Int(cx, cy, cz);
                    if (d > 1e-4f) bestPush = new Vector3(dx / d, 0f, dz / d) * pen;
                    else
                    {
                        // 중심이 칸 안: 가장 가까운 면 바깥으로
                        float l = pos.x - cx, r = cx + 1 - pos.x, b = pos.z - cz, f = cz + 1 - pos.z;
                        float m = Mathf.Min(Mathf.Min(l, r), Mathf.Min(b, f));
                        Vector3 outDir = m == l ? Vector3.left : m == r ? Vector3.right : m == b ? Vector3.back : Vector3.forward;
                        bestPush = outDir * (m + rho);
                    }
                }

                if (bestPen <= 0.0005f) return;
                ObstaclePushes++;
                obstacleContact = true;
                if (Vector3.Dot(bestPush, movement) < 0f)
                    BlockingInstallCell ??= bestCell;
                cc.Move(bestPush);
            }
            ObstacleUnresolved++;
        }
    }
}
