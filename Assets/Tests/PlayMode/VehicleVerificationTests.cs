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
    // 3단계 3d / 4단계 4c — 사용자가 "직접 확인할 것" 중 수치로 증명할 수 있는 것.
    //  - VehicleFieldVerificationTests : 실제 Vehicle + VehicleYard.Step 으로 최대 경사(45° 오름 · 50° 막힘)와 일반 턱(1.0m 넘음 · 1.1m 막힘).
    //    스파이크(VehicleMotorTests P1/P2)는 맨 CharacterController + 모터 단독이었다 — 여기서는 Vehicle 컴포넌트·레이어·야드 틱 경로까지 거친다.
    //    3d 는 ATV 로, 4c 는 **실제 소형·대형 트럭**으로 같은 표를 되풀이한다 (트럭은 캡슐이 굵고(반지름 1.225) 최고 속도가 7 m/s 라 한계가 ATV 와 다를 수 있다 — 측정값을 그대로 기록한다).
    //  - (깊이 35 경사 갱도는 VehicleShaftTests.cs — 진짜 GameBootstrap + 진짜 PlayerMiner(드릴)로 판 굴을 차량이 올라오고 내려간다.)
    // 좁은 굴 / 넉넉한 굴(VehicleTests), 설치물 장애물(VehicleIntegrationTests 4종), 입구 단계 통과/불통(EntrancePassageTests)은 이미 실제 Vehicle 로 돈다 — 중복해서 만들지 않았다.
    // ═══════════════════════════════════════════════════════════════════════════════════════════

    public class VehicleFieldVerificationTests : VehicleMotorTestBase
    {
        const float Dt = VehicleRig.Dt;

        /// <summary>시험 대상 차량 종류. 기본은 ATV(3단계)이고, 트럭 시험(4c)이 시작할 때 바꾼다 — <see cref="YardSetup"/> 이 매번 ATV 로 되돌린다.</summary>
        VehicleKind K = VehicleKind.Atv;

        VehicleYard yard;
        GameObject yardGo;

        /// <summary>시험 대상 차량 (<see cref="K"/> 종류).</summary>
        Vehicle Veh => yard.Get(K);
        Vehicle Atv => yard.Get(VehicleKind.Atv);

        [UnitySetUp]
        public IEnumerator YardSetup()
        {
            K = VehicleKind.Atv;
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

        static VehicleInput Drive(float lookYaw) => new VehicleInput { Move = Vector2.up, RouteBearingDeg = lookYaw };

        /// <summary>발을 (x, footY, z) 에 두고 yaw 를 보게 놓는다 — 아직 안 놓았으면 평지 위에 설치(Install), 놓았으면 Seat. 30프레임 안착시킨다.</summary>
        Vehicle Put(float x, float footY, float z, float yaw)
        {
            if (Veh.IsPlaced) Veh.Seat(new Vector3(x, footY, z), yaw);
            else Assert.IsTrue(yard.Install(K, new Vector3(x, F0, z), yaw), $"무대: {VehicleSpec.DisplayName(K)} 설치");
            Steps(30);
            return Veh;
        }

        [UnityTest]
        public IEnumerator WorkAtvCannotEnterPickaxeTunnel()
        {
            const float radius = 0.8f;
            foreach (float gap in new[] { 0.4f, 0.8f })
            {
                TunYc = F0 + radius * 0.97f;
                rig.SetSdfXYZ(TunMin, TunMax, TunnelHostSd);
                rig.CarveLine(new Vector3(6f, TunYc, LaneZ), new Vector3(58f, TunYc, LaneZ), radius, gap);
                yield return Settle();
                MeasureTunnel(TunYc, out float width, out float height);
                var v = Put(4.5f, F0 + 0.1f, LaneZ, 90f);
                v.Input = Drive(90f);
                Steps(900);
                Debug.Log($"[ATV 곡괭이 굴] 간격 {gap:F2}m, 단면 {width:F3}×{height:F3}m, 캡슐 {2f * v.Controller.radius:F2}×{v.Controller.height:F2}m, 끝 x={v.Foot.x:F2}m");
                Assert.Greater(width, 1.49f, "시험 굴의 폭은 이전 실측치에 가까워야 한다");
                Assert.Less(v.Foot.x, TunnelMouthX + 1f, "곡괭이 굴 입구에서 막힌다");
            }
        }

        [UnityTest]
        public IEnumerator RoundedTunnelDoesNotLiftAtvIntoSideWall()
        {
            const float maxBank = 12f;
            const float wallRiseLimit = 0.3f;
            var failures = new List<string>();
            var results = new StringBuilder();
            foreach (float clearance in new[] { 0.35f, -0.08f })
            {
                yield return BuildStraightTunnel(VehicleSpec.EffectiveWidth(K) + clearance);
                foreach (float yaw in new[] { 90f, 70f })
                {
                    const float startX = 4.5f;
                    float startZ = LaneZ - (TunnelMouthX - startX) * Mathf.Tan((90f - yaw) * Mathf.Deg2Rad);
                    var v = Put(startX, F0 + 0.1f, startZ, yaw);
                    var body = v.transform.Find("Body");
                    Assert.IsNotNull(body);
                    v.Input = Drive(yaw);
                    float rise = 0f;
                    float roll = 0f;
                    for (int i = 0; i < 180; i++)
                    {
                        yard.Step(Dt);
                        rise = Mathf.Max(rise, v.Foot.y - F0);
                        roll = Mathf.Max(roll, Mathf.Asin(Mathf.Abs(Vector3.Dot(body.up, v.transform.right))) * Mathf.Rad2Deg);
                    }
                    string result = $"폭 {TunW:F2}m, 높이 {TunH:F2}m, 진입 {90f - yaw:F0}°: x={v.Foot.x:F2}, 상승 {rise:F2}m, 롤 {roll:F1}°";
                    results.AppendLine(result);
                    if (roll > maxBank + 0.1f || rise > wallRiseLimit || (clearance < 0f && v.Foot.x >= 11f)
                        || (clearance > 0f && v.Foot.x < 14f))
                        failures.Add(result);
                }

                if (clearance < 0f) continue;
                var inside = Put(17f, F0 + 0.1f, LaneZ, 90f);
                float rest = inside.Foot.y;
                var insideBody = inside.transform.Find("Body");
                inside.Input = new VehicleInput { Move = new Vector2(1f, 1f) };
                float turnRise = 0f;
                float turnRoll = 0f;
                for (int i = 0; i < 150; i++)
                {
                    yard.Step(Dt);
                    turnRise = Mathf.Max(turnRise, inside.Foot.y - rest);
                    turnRoll = Mathf.Max(turnRoll, Mathf.Asin(Mathf.Abs(Vector3.Dot(insideBody.up, inside.transform.right))) * Mathf.Rad2Deg);
                }
                inside.Input = default;
                Steps(120);
                float remainingRise = inside.Foot.y - rest;
                string turn = $"폭 {TunW:F2}m 굴 안 W+D: 상승 {turnRise:F2}m, 롤 {turnRoll:F1}°, 입력을 놓은 뒤 상대 높이 {remainingRise:F2}m";
                results.AppendLine(turn);
                if (turnRoll > maxBank + 0.1f || turnRise > wallRiseLimit || remainingRise > 0.12f) failures.Add(turn);
            }

            Debug.Log($"[벽 타기 실측]\n{results}");
            Assert.IsEmpty(failures, string.Join(" / ", failures));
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
        public IEnumerator 실제_ATV_는_45도까지_오르고_50도부터_못_오른다_서_있으면_흘러내리지_않는다()
        {
            yield return SlopeTable(VehicleKind.Atv);
        }

        /// <summary>
        /// 4c — 실제 소형·대형 트럭의 최대 오르막. 막혔을 때만 턱 보조 걸음에서 slopeLimit 을 70도까지 푸는 능선 보조(VehicleSpec.RidgeAssistSlopeDegrees)는 전 종류가 같고,
        /// 받아들임은 발자국 규모의 평균 경사로 가르므로 평면 한계도 ATV와 같다.
        /// </summary>
        [UnityTest]
        public IEnumerator 실제_트럭은_45도까지_오르고_50도부터_못_오른다_서_있으면_흘러내리지_않는다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return SlopeTable(kind);
        }

        /// <summary>
        /// 경사의 실제 기울기 — 지형 콜라이더만 본다. 기본 <c>MeasureSlopeAngle</c> 의 레이는 <c>~0</c> 마스크라 **앞 칸에서 비탈 위에 올라 서 있는 트럭**의 캡슐을 맞혀 값이 어긋났다
        /// (4c 실측: 대형 트럭 35도 → "38.4", 소형 트럭 44도 → "33.6" — 막힘·오름 판정은 진짜 지형으로 했으니 결과는 맞았고 표의 "실측" 열만 거짓이었다). 차량 레이어를 뺀 마스크로 잰다.
        /// </summary>
        static float MeasureSlopeAngleTerrainOnly()
        {
            float yA = TerrainOnlyY(SlopeX + 4f), yB = TerrainOnlyY(SlopeX + 14f);
            return Mathf.Atan2(yB - yA, 10f) * Mathf.Rad2Deg;
        }

        static float TerrainOnlyY(float x) =>
            Physics.Raycast(new Vector3(x, -3f, LaneZ), Vector3.down, out var hit, 300f, PhysicsLayers.VehicleMask(), QueryTriggerInteraction.Ignore) ? hit.point.y : float.NaN;

        IEnumerator SlopeTable(VehicleKind kind)
        {
            K = kind;
            string who = VehicleSpec.DisplayName(kind);
            var failures = new List<string>();
            var sb = new StringBuilder();
            float climbedMax = 0f, blockedMin = float.PositiveInfinity;
            foreach (float angle in new[] { 20f, 30f, 35f, 38f, 40f, 41f, 42f, 43f, 44f, 45f, 50f, 60f })
            {
                yield return BuildSlope(angle);
                float measured = MeasureSlopeAngleTerrainOnly();
                if (float.IsNaN(measured) || Mathf.Abs(measured - angle) > 1.5f) failures.Add($"무대: {angle:0}도 경사를 만들었는데 실측이 {measured:0.0}도다 — 경사가 의도와 다르다");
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
                sb.AppendLine($"  {angle:0}도(실측 {measured:0.0}) {who}: {(climbed ? "오름" : "못 오름")} — 300프레임 dx={dx:0.0} dy={dy:+0.0;-0.0} 접지 {grounded * 100f / frames:0}% 최대 접촉 법선 {worstNormalDeg:0.0}도 막힘 플래그 {blockedFrames}프레임; 손 뗀 뒤 120프레임 흘러내림 dx={slide:+0.00;-0.00}");
                if (angle <= 45f && !climbed) failures.Add($"{angle:0}도(실측 {measured:0.0}) 를 못 올랐다 (dy {dy:0.0})");
                if (angle >= 50f && dy > 0.5f) failures.Add($"{angle:0}도(실측 {measured:0.0}) 를 올라 버렸다 (dy {dy:0.0})");
                if (Mathf.Abs(slide) > 0.05f) failures.Add($"{angle:0}도에 서 있는데 {slide:0.00}m 흘러내렸다");
            }
            sb.AppendLine($"  => 오르는 최대 각도(이 표 안) {climbedMax:0}도 / 못 오르는 최소 각도 {blockedMin:0}도 — 설계 보증 {VehicleSpec.MaxSlopeDegrees:0}도, CC slopeLimit 은 보증 + 허용 3도");
            LogBlocks($"실제 {who} 경사 (Vehicle + VehicleYard.Step, W 유지 300프레임)", sb);
            Assert.GreaterOrEqual(climbedMax, 45f);
            Assert.LessOrEqual(blockedMin, 50f, "50도가 막히지 않았다");
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        // ═══ 턱 ═══

        [UnityTest]
        public IEnumerator 실제_ATV_는_1점0m_턱을_넘고_1점1m_턱은_못_넘는다()
        {
            yield return LedgeTable(VehicleKind.Atv);
        }

        /// <summary>4c — 실제 소형·대형 트럭의 턱: 같은 30칸 표(격자식·수직 x 0.5/0.9/1.0/1.1/1.5m x 닿는 속도 3종). 트럭은 7 m/s 가 상한이라 가장 빠른 칸의 닿는 속도가 ATV(11)보다 낮다.</summary>
        [UnityTest]
        public IEnumerator 실제_트럭은_1점0m_턱을_넘고_1점1m_턱은_못_넘는다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            yield return LedgeTable(kind);
        }

        /// <summary>
        /// 경사 끝에 수직 턱이 오는 조합 — 평지 턱 표(<see cref="LedgeTable"/>)가 못 보던 구멍이었다. 사람이 판 굴·림에는 경사 위 단차가 흔하다.
        /// 세 차종은 20° 이하 경사 뒤 1.0m, 40° 이하 경사 뒤 0.9m 턱을 넘는다. 1.2m 일반 턱은 전부 막는다.
        /// 1.1m 및 30° 뒤 1.0m는 공통 통과 보증 밖의 크기별 경계다. 나머지는 종류별로 같고, 턱이 높아지거나 경사가 가팔라져도 결과가 역전되지 않는다.
        /// </summary>
        [UnityTest]
        public IEnumerator 경사_끝의_턱은_공통_한계와_크기별_경계를_지킨다()
        {
            var angles = new[] { 0f, 20f, 30f, 35f, 40f };
            var heights = new[] { 0.9f, 1.0f, 1.1f, 1.2f };
            var kinds = new[] { VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck };
            var passed = new bool[kinds.Length, angles.Length, heights.Length];
            var sb = new StringBuilder();
            for (int ki = 0; ki < kinds.Length; ki++)
            {
                K = kinds[ki];
                sb.AppendLine($"  [{VehicleSpec.DisplayName(K)}]");
                for (int ai = 0; ai < angles.Length; ai++)
                for (int hi = 0; hi < heights.Length; hi++)
                {
                    float ang = angles[ai], h = heights[hi];
                    float tan = Mathf.Tan(ang * Mathf.Deg2Rad), cos = Mathf.Cos(ang * Mathf.Deg2Rad);
                    const float rise = 2.0f;
                    float xe = ang < 1f ? SlopeX : SlopeX + rise / tan;
                    float top = ang < 1f ? 0f : rise;
                    rig.SetSdfXY(RegionMin, RegionMax, (x, y) => Mathf.Min(Mathf.Min(y - F0, Mathf.Max((y - F0 - tan * (x - SlopeX)) * cos, x - xe)), Mathf.Max(y - (F0 + top + h), xe - x)));
                    yield return Settle();
                    var v = Put(8f, F0 + 0.1f, LaneZ, 90f);
                    float peak = 0f;
                    for (int f = 0; f < 900; f++)
                    {
                        v.Input = Drive(90f);
                        yard.Step(Dt);
                        peak = Mathf.Max(peak, v.Foot.y - F0);
                    }
                    float rel = v.Foot.x - xe, up = v.Foot.y - F0;
                    bool ok = rel > 1.5f && up > top + h - 0.3f;
                    passed[ki, ai, hi] = ok;
                    sb.AppendLine($"    경사 {ang:0}도 끝(높이 {top:0.0}) 뒤 턱 {h:0.0}: {(ok ? "통과" : "막힘")} (끝 x-턱 {rel:+0.0;-0.0}, y {up:+0.00;-0.00}) 턱 보조 시도 {v.Motor.AssistAttempts} 수락 {v.Motor.AssistAccepted} 높이거부 {v.Motor.AssistRejectedHeight} " +
                                  $"착지거부(평균경사 {v.Motor.LandingSlopeRejects} / 가파른구간 {v.Motor.LandingRunRejects})");
                }
            }
            LogBlocks("경사 끝 턱 조합 (Vehicle + VehicleYard.Step, 900프레임 전속)", sb);

            var failures = new List<string>();
            for (int ki = 0; ki < kinds.Length; ki++)
            {
                string who = VehicleSpec.DisplayName(kinds[ki]);
                for (int ai = 0; ai < angles.Length; ai++)
                for (int hi = 0; hi < heights.Length; hi++)
                {
                    bool ok = passed[ki, ai, hi];
                    float ang = angles[ai], h = heights[hi];
                    if (h >= 1.2f && ok) failures.Add($"{who}: 경사 {ang:0}도 뒤 {h:0.0}m 턱을 넘었다 (설계 한계 1.0m 초과)");
                    if (((ang <= 20f && h <= 1.0f) || (ang <= 40f && h <= 0.9f)) && !ok) failures.Add($"{who}: 경사 {ang:0}도 뒤 {h:0.0}m 턱을 못 넘었다");
                    if (hi > 0 && ok && !passed[ki, ai, hi - 1]) failures.Add($"{who}: 경사 {ang:0}도에서 {heights[hi - 1]:0.0}m 턱은 막히는데 더 높은 {h:0.0}m 턱은 넘었다 (비단조)");
                    if (ai > 0 && h != 1.1f && ok && !passed[ki, ai - 1, hi]) failures.Add($"{who}: {h:0.0}m 턱이 {angles[ai - 1]:0}도 경사 뒤에서는 막히는데 더 가파른 {ang:0}도 뒤에서는 넘었다 (비단조)");
                    bool sizeBoundary = h == 1.1f || (ang == 30f && h == 1.0f);
                    if (ki > 0 && !sizeBoundary && ok != passed[0, ai, hi]) failures.Add($"{who}: 경사 {ang:0}도 뒤 {h:0.0}m 턱의 결과({(ok ? "통과" : "막힘")})가 ATV({(passed[0, ai, hi] ? "통과" : "막힘")})와 다르다 — 종류별 한계가 갈렸다");
                }
            }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        /// <summary>
        /// **계단식 비탈** — 오름 1.0m(넘는 턱 한계 그대로) · 디딤 0.8m 의 계단이 끝없이 이어진다 (평균 51도, 보증 40도 · 허용 43도 초과). 턱 하나하나는 규칙 안이지만 합은 가파른 비탈이다.
        /// 세 종류 모두 첫 단 앞에서 멈춘다 — 앞 윗면 높이 검사(앞 1.25m 안 최고 윗면 ≤ 1.05m)가 두 번째 단까지 한 덩어리 턱으로 보고, ATV 는 가파른 구간 검사도 걸린다.
        /// 단언은 "한두 단(첫 단은 평지에서 1.0m 턱이라 넘는다) 이상 못 오른다" — 착지 판정을 느슨하게 바꾸다 계단 비탈을 끝없이 오르게 되는 회귀를 막는 가드다.
        /// (평균 경사 검사 자체의 변이는 이 시험이 아니라 45도 굴 각도 시험(VehicleShaftTests)이 잡는다.)
        /// </summary>
        [UnityTest]
        public IEnumerator 계단식_비탈은_턱_하나하나가_규칙_안이어도_평균이_가파르면_종류_불문_두_단_넘게_못_오른다(
            [Values(VehicleKind.Atv, VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            K = kind;
            const float riser = 1.0f, tread = 0.8f;
            rig.SetSdfXY(RegionMin, RegionMax, (x, y) => y - (F0 + (x < SlopeX ? 0f : riser * (Mathf.Floor((x - SlopeX) / tread) + 1f))));
            yield return Settle();
            var v = Put(8f, F0 + 0.1f, LaneZ, 90f);
            float peak = 0f;
            for (int f = 0; f < 600; f++)
            {
                v.Input = Drive(90f);
                yard.Step(Dt);
                peak = Mathf.Max(peak, v.Foot.y - F0);
            }
            float up = v.Foot.y - F0;
            Debug.Log($"[검증] 계단식 비탈(오름 {riser:0.0}m 디딤 {tread:0.0}m, 평균 {Mathf.Atan2(riser, tread) * Mathf.Rad2Deg:0}도) {VehicleSpec.DisplayName(kind)}: 600프레임 뒤 x {v.Foot.x:0.0}, 오른 높이 {up:+0.00;-0.00}m (최고 {peak:0.00}m), 막힘 {v.Blocked}, " +
                      $"턱 보조 시도 {v.Motor.AssistAttempts} 수락 {v.Motor.AssistAccepted} 착지거부(평균경사 {v.Motor.LandingSlopeRejects} / 가파른구간 {v.Motor.LandingRunRejects})");
            Assert.LessOrEqual(peak, 2.2f, $"{VehicleSpec.DisplayName(kind)} 가 평균 51도 계단식 비탈을 {peak:0.0}m 올랐다 (턱 하나는 규칙 안이어도 합이 가파른 비탈은 못 올라야 한다)");
            Assert.IsTrue(v.Blocked, "계단식 비탈 앞에서 멈췄는데 스톨 가드(막힘 플래그)가 안 섰다");
        }

        IEnumerator LedgeTable(VehicleKind kind)
        {
            K = kind;
            string who = VehicleSpec.DisplayName(kind);
            var failures = new List<string>();
            var sb = new StringBuilder();
            int cells = 0;
            foreach (bool slanted in new[] { true, false })
            foreach (float h in new[] { 0.5f, 0.9f, 1.0f, 1.1f, 1.5f })
            {
                yield return BuildLedge(h, slanted);
                float angle = MeasureLedgeAngle(h);
                foreach (float gap in new[] { 0.3f, 3f, 12f })   // 턱 앞 공백 (m) — 닿는 속도가 달라진다 (ATV 2.2 / 6.9 / 11 m/s, 트럭은 가속 4~3 m/s² 라 1.5 / 4.9 / 7)
                {
                    float rho = VehicleSpec.EffectiveWidth(kind) * 0.5f;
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
            LogBlocks($"실제 {who} 턱 (Vehicle + VehicleYard.Step)", sb);
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }
    }
}
