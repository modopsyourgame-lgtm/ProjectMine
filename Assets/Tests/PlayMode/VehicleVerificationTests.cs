using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Player;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace ProjectMine.Tests
{
    // ═══════════════════════════════════════════════════════════════════════════════════════════
    // 3단계 3d — 사용자가 "직접 확인할 것" 중 수치로 증명할 수 있는 것.
    //  - VehicleFieldVerificationTests : 실제 Vehicle(ATV) + VehicleYard.Step 으로 최대 경사(40° 오름 · 45° 막힘)와 턱(1.0m 넘음 · 1.1m 막힘).
    //    스파이크(VehicleMotorTests P1/P2)는 맨 CharacterController + 모터 단독이었다 — 여기서는 Vehicle 컴포넌트·레이어·야드 틱 경로까지 거친다.
    //  - (깊이 35 경사 갱도는 VehicleShaftTests.cs — 진짜 GameBootstrap + 진짜 PlayerMiner(드릴)로 판 굴을 ATV 가 올라오고 내려간다.)
    // 좁은 굴 / 넉넉한 굴(VehicleTests), 설치물 장애물(VehicleIntegrationTests 4종), 입구 단계 통과/불통(EntrancePassageTests)은 이미 실제 Vehicle 로 돈다 — 중복해서 만들지 않았다.
    // ═══════════════════════════════════════════════════════════════════════════════════════════

    public class VehicleFieldVerificationTests : VehicleMotorTestBase
    {
        const float Dt = VehicleRig.Dt;
        const VehicleKind K = VehicleKind.Atv;

        VehicleYard yard;
        GameObject yardGo;

        Vehicle Atv => yard.Get(K);

        [UnitySetUp]
        public IEnumerator YardSetup()
        {
            rig.Go.SetActive(false);   // 모터 리그의 맨 CC (원점) 는 안 쓴다
            PhysicsLayers.Ensure();
            yardGo = new GameObject("VehicleYard");
            yard = yardGo.AddComponent<VehicleYard>();
            yard.enabled = false;      // Update 를 끄고 Step 을 직접 부른다
            yard.world = world;
            yard.BuildAll();
            yield return BuildFlat();
        }

        [UnityTearDown]
        public IEnumerator YardTearDown()
        {
            if (yardGo != null) Object.Destroy(yardGo);
            yield return null;
        }

        void Steps(int frames)
        {
            for (int i = 0; i < frames; i++) yard.Step(Dt);
        }

        static VehicleInput Drive(float lookYaw) => new VehicleInput { Move = Vector2.up, LookYawDeg = lookYaw };

        /// <summary>발을 (x, footY, z) 에 두고 yaw 를 보게 놓는다 — 아직 안 놓았으면 평지 위에 설치(Install), 놓았으면 Seat. 30프레임 안착시킨다.</summary>
        Vehicle Put(float x, float footY, float z, float yaw)
        {
            if (Atv.IsPlaced) Atv.Seat(new Vector3(x, footY, z), yaw);
            else Assert.IsTrue(yard.Install(K, new Vector3(x, F0, z), yaw), "무대: ATV 설치");
            Steps(30);
            return Atv;
        }

        // ═══ 겹침 복구 (세션 전역 설정) ═══

        [UnityTest]
        public IEnumerator 겹침_복구가_꺼진_채_이어진_세션에서도_차량을_놓으면_다시_켜져_껍질을_뚫지_않는다()
        {
            // 3d 에서 찾은 결함: 측정 테스트(E5)가 CharacterController.enableOverlapRecovery 를 끈 채 두자, 그 **뒤에 새로 만든 차량**이 지형 껍질에 조금만 겹쳐도
            // 껍질을 뚫고 영구 추락했다 (사람이 판 갱도 바닥에 설치한 187곳 중 42곳이 40프레임 내내 떨어졌다 — 값은 인스턴스마다 따로 읽히는데 효과는 세션에 이어졌다).
            // 스파이크 E5 의 결론("반드시 켠다")을 코드가 지키도록 Vehicle.Seat 가 놓을 때마다 켠다. 여기서는 다른 CC 가 끈 상황을 만들어 그 뒤 차량을 놓고, 차량 CC 의 값을 본다.
            var probe = new GameObject("RecoveryProbe").AddComponent<CharacterController>();
            try
            {
                bool defaultOn = probe.enableOverlapRecovery;
                probe.enableOverlapRecovery = false;               // 다른 누군가가(측정 테스트·미래의 코드) 꺼 둔 상황
                bool atvBefore = Atv.Controller.enableOverlapRecovery;
                var v = Put(20f, F0 + 0.1f, LaneZ, 90f);             // Install → Seat
                bool atvAfter = v.Controller.enableOverlapRecovery;
                Debug.Log($"[검증] 겹침 복구: 기본 {defaultOn}, 다른 CC 가 끈 뒤 차량 CC 값 {atvBefore}, 차량을 놓은 뒤 차량 CC {atvAfter} / 끈 CC {probe.enableOverlapRecovery} (끈 값은 한 번 쓰면 이어진다 — E5 뒤 세션 실측)");
                Assert.IsTrue(defaultOn, "기본값은 켜짐이다");
                Assert.IsTrue(atvAfter, "차량을 놓았는데 겹침 복구가 꺼져 있다");
            }
            finally
            {
                probe.enableOverlapRecovery = true;
                Object.Destroy(probe.gameObject);
            }
            yield return null;
        }

        // ═══ 최대 경사 ═══

        [UnityTest]
        public IEnumerator 실제_ATV_는_40도까지_오르고_45도부터_못_오른다_서_있으면_흘러내리지_않는다()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            float climbedMax = 0f, blockedMin = float.PositiveInfinity;
            foreach (float angle in new[] { 20f, 30f, 35f, 38f, 40f, 41f, 42f, 43f, 44f, 45f, 50f, 60f })
            {
                yield return BuildSlope(angle);
                float measured = MeasureSlopeAngle();
                var v = Put(8f, F0 + 0.1f, LaneZ, 90f);
                Vector3 s0 = v.Foot;
                int grounded = 0, blockedFrames = 0;
                float worstNormalDeg = 0f;
                const int frames = 300;
                for (int f = 0; f < frames; f++)
                {
                    v.Input = Drive(90f);
                    yard.Step(Dt);
                    if (v.Controller.isGrounded) grounded++;
                    if (v.Blocked) blockedFrames++;
                    worstNormalDeg = Mathf.Max(worstNormalDeg, Mathf.Acos(Mathf.Clamp01(v.Motor.GroundNormal.y)) * Mathf.Rad2Deg);
                }
                float dx = v.Foot.x - s0.x, dy = v.Foot.y - s0.y;
                v.Halt();   // 관성으로 더 미끄러진 거리가 섞이지 않게 그 자리에서 멈춘다 (F 로 내릴 때와 같은 동작)
                Steps(10);
                Vector3 atRest = v.Foot;
                Steps(120);
                float slide = v.Foot.x - atRest.x;
                bool climbed = dy >= 4.0f;
                if (climbed) climbedMax = Mathf.Max(climbedMax, angle);
                else blockedMin = Mathf.Min(blockedMin, angle);
                sb.AppendLine($"  {angle:0}도(실측 {measured:0.0}) ATV: {(climbed ? "오름" : "못 오름")} — 300프레임 dx={dx:0.0} dy={dy:+0.0;-0.0} 접지 {grounded * 100f / frames:0}% 최대 접촉 법선 {worstNormalDeg:0.0}도 막힘 플래그 {blockedFrames}프레임; 손 뗀 뒤 120프레임 흘러내림 dx={slide:+0.00;-0.00}");
                if (angle <= 40f && !climbed) failures.Add($"{angle:0}도(실측 {measured:0.0}) 를 못 올랐다 (dy {dy:0.0})");
                if (angle >= 45f && dy > 1.5f) failures.Add($"{angle:0}도(실측 {measured:0.0}) 를 올라 버렸다 (dy {dy:0.0})");
                if (Mathf.Abs(slide) > 0.05f) failures.Add($"{angle:0}도에 서 있는데 {slide:0.00}m 흘러내렸다");
            }
            sb.AppendLine($"  => 오르는 최대 각도(이 표 안) {climbedMax:0}도 / 못 오르는 최소 각도 {blockedMin:0}도 — 설계 보증 {VehicleSpec.MaxSlopeDegrees:0}도, CC slopeLimit 은 보증 + 허용 3도");
            LogBlocks("실제 ATV 경사 (Vehicle + VehicleYard.Step, W 유지 300프레임)", sb);
            Assert.GreaterOrEqual(climbedMax, 40f);
            Assert.Less(blockedMin, 46f, "45도가 막히지 않았다");
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        // ═══ 턱 ═══

        [UnityTest]
        public IEnumerator 실제_ATV_는_1점0m_턱을_넘고_1점1m_턱은_못_넘는다()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            int cells = 0;
            foreach (bool slanted in new[] { true, false })
            foreach (float h in new[] { 0.5f, 0.9f, 1.0f, 1.1f, 1.5f })
            {
                yield return BuildLedge(h, slanted);
                float angle = MeasureLedgeAngle(h);
                foreach (float gap in new[] { 0.3f, 3f, 12f })   // 턱 앞 공백 (m) — 닿는 속도가 달라진다 (ATV 2.2 / 6.9 / 11 m/s)
                {
                    float rho = VehicleSpec.EffectiveWidth(K) * 0.5f;
                    var v = Put(LedgeX - rho - gap, F0 + 0.1f, LaneZ, 90f);
                    float speedAtLedge = 0f;
                    for (int f = 0; f < 600; f++)
                    {
                        v.Input = Drive(90f);
                        yard.Step(Dt);
                        if (v.Foot.x + rho < LedgeX) speedAtLedge = v.Speed;
                    }
                    float rel = v.Foot.x - LedgeX, up = v.Foot.y - F0;
                    bool passed = rel > 1.5f && up > h - 0.3f;
                    bool blocked = rel < 0.8f && up < 0.3f;
                    cells++;
                    // 통과한 뒤에는 영역 끝(x=62)까지 가서 그 벽에 막힌다 — 막힘 플래그는 막힌 칸에서만 의미가 있다.
                    sb.AppendLine($"  {(slanted ? "격자식" : "수직")} h={h:0.0}(관측 {angle:0.0}도) 공백 {gap:0.0}m(닿는 속도 {speedAtLedge:0.0}): {(passed ? "통과" : blocked ? "막힘" : "?")} (끝 x-턱 {rel:+0.0;-0.0}, y {up:+0.00;-0.00})" +
                                  (blocked ? $" 스톨 가드(막힘 플래그) {v.Blocked}" : "") + $" 턱 보조 시도 {v.Motor.AssistAttempts} 수락 {v.Motor.AssistAccepted}");
                    if (h <= 1.0f && !passed) failures.Add($"{(slanted ? "격자식" : "수직")} {h:0.0}m 턱(공백 {gap:0.0})을 못 넘었다 (rel {rel:0.0}, up {up:0.00})");
                    if (h >= 1.1f && !blocked) failures.Add($"{(slanted ? "격자식" : "수직")} {h:0.0}m 턱(공백 {gap:0.0})이 안 막혔다 (rel {rel:0.0}, up {up:0.00})");
                    if (h >= 1.1f && blocked && !v.Blocked) failures.Add($"{(slanted ? "격자식" : "수직")} {h:0.0}m 턱에서 멈췄는데 스톨 가드(막힘 플래그)가 안 섰다");
                }
            }
            sb.AppendLine($"  => {cells}칸 (격자식·수직 x 0.5/0.9/1.0/1.1/1.5m x 공백 3종): 1.0m 이하 통과, 1.1m 이상 막힘 — 설계 {VehicleSpec.MaxStepHeight:0.0}m");
            LogBlocks("실제 ATV 턱 (Vehicle + VehicleYard.Step)", sb);
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }
    }
}
