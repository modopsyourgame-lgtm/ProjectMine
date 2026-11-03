using System.Collections;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// **4단계 — 좁은 굴 · 드릴 경사 굴을 실제 소형·대형 트럭(<see cref="Vehicle"/> + <see cref="VehicleYard.Step"/>)으로.** 모터 단독 증명(VehicleMotorTests P3/P4)은 맨 CC 에 소형 트럭 파라미터만 썼고
    /// 대형 트럭(가속 3 · 선회 70°/s)은 돌린 적이 없다. 경량 월드(플레이어·UI 없음)에서:
    ///  - 높이 3m 의 세로 틈을 SDF 로 파고 폭만 바꾼다: 통과 임계 2r = 2.45 ± 0.05 에서 불통 / 통과 (높이가 폭 임계를 가리지 않는다)
    ///  - 반대로 폭 4.5m 의 낮은 터널을 파고 천장 높이만 바꾼다: 통과 임계 높이 = CC 높이 2.55 에서 불통 / 통과 (폭이 높이 임계를 가리지 않는다)
    ///  - 곡괭이 한 줄 굴(실측 ≈ 1.5)은 불통, 드릴 한 줄 굴(실측 ≈ 3.1)은 통과
    ///  - 드릴 경사 굴 25 / 30 / 35° 를 내려갔다 몸을 돌려 올라온다 (차선 유지 조향 / 시선 고정)
    /// 진짜 PlayerMiner 로 판 깊이 35 갱도를 올라와 지상에 나오는 시험은 VehicleShaftTests(진짜 GameBootstrap) 가 트럭으로 한다.
    /// </summary>
    public class VehicleTruckTunnelTests : VehicleMotorTestBase
    {
        const float Dt = VehicleRig.Dt;

        VehicleYard yard;
        GameObject yardGo;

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
            // BuildFlat() 을 부르지 않는다: 경사 굴 시험(z 10 / 24 / 38)은 천연 지형(지표 y=0 아래 고체)에 판다. 실험 영역(z 24~40)을 평지 바닥(F0)으로 비워 두면 30° 굴(z=24)과 35° 굴(z=38)이
            // 공중에 뜬 큰 홀 속으로 들어가 굴이 아니게 된다. 굴 폭 시험은 매번 자기 SDF 로 TunMin~TunMax 를 다시 쓴다.
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator YardTearDown()
        {
            if (yardGo != null) Object.Destroy(yardGo);
            yield return null;
        }

        // ── 도우미 ──

        static string Name(VehicleKind kind) => VehicleSpec.DisplayName(kind);

        void Steps(int frames)
        {
            for (int i = 0; i < frames; i++) yard.Step(Dt);
        }

        static VehicleInput Drive(float lookYaw, float x = 0f, float y = 1f) => new VehicleInput { Move = new Vector2(x, y), LookYawDeg = lookYaw };

        /// <summary>이 자리에 차를 놓는다. 이미 놓여 있으면 그 자리로 다시 앉힌다(Seat). 40프레임 지면에 앉힌다.</summary>
        Vehicle PlaceAt(VehicleKind kind, Vector3 point, float yaw = 90f)
        {
            var v = yard.Get(kind);
            if (v.IsPlaced) { v.Halt(); v.Seat(point + Vector3.up * 0.1f, yaw); }
            else
            {
                Assert.IsTrue(yard.CanInstall(kind, point, yaw, out string why), $"무대: {Name(kind)} 를 놓을 수 있어야 한다 — {why}");
                Assert.IsTrue(yard.Install(kind, point, yaw), $"무대: {Name(kind)} 설치");
            }
            Steps(40);
            return v;
        }

        /// <summary>굴 입구(방)에서 차를 놓거나 다시 놓고 x = 44 에 닿을 때까지(최대 1200프레임) 몬다. 닿았으면 true.</summary>
        bool DriveTunnel(VehicleKind kind, out float endX, out int blockedFrames)
        {
            var v = PlaceAt(kind, new Vector3(4.5f, F0, LaneZ), 90f);
            blockedFrames = 0;
            for (int f = 0; f < 1200; f++)
            {
                v.Input = Drive(90f);
                yard.Step(Dt);
                if (v.Blocked) blockedFrames++;
                if (v.Foot.x >= 44f) break;
            }
            endX = v.Foot.x;
            return endX >= 44f;
        }

        /// <summary>높이가 넉넉한(3m) 곧은 세로 틈 — 폭만 바꾼다 (VehicleTests.BuildSlot 과 같은 모양). 단면이 부호 있는 거리 함수의 평면이라 폭이 정확하다.</summary>
        IEnumerator BuildSlot(float width)
        {
            rig.SetSdfXYZ(TunMin, TunMax, (x, y, z) =>
            {
                float slot = Mathf.Min(Mathf.Min(width * 0.5f - Mathf.Abs(z - LaneZ), y - F0), Mathf.Min((F0 + 3f) - y, x - 6f));
                return Mathf.Max(TunnelHostSd(x, y, z), slot);
            });
            yield return Settle();
            MeasureTunnel(F0 + 1f, out TunW, out TunH);
        }

        // ═══ 굴 폭 ═══

        [UnityTest]
        public IEnumerator 굴_폭_임계는_트럭도_높이와_따로_잰다_높이_3m_틈에서_2r_2점45보다_좁으면_못_지나고_넓으면_지난다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 폭 임계(= 2r = PassThroughWidth 2.45)가 지켜지는지를 높이와 분리해서 본다. 높이 3m 는 트럭 CC 높이 2.55 · 유효 높이 2.65 보다 넉넉하다.
            // 경계 ±0.05 안은 불확실 띠(VehicleSpec 주석: 정확히 2r 는 아직 막히고 +0.02 부터 지난다)라 띠 밖만 단언하고, 띠 안(2r-0.03)은 불통으로 본다(ATV 와 같다).
            // [사용자 결정 대기] 아래 통과 기대 폭(2r+0.05=2.50, E+0.10, E+0.30)은 전부 시각 몸통 폭(3.0m)보다 좁다 — 충돌 몸체를 명세 폭의 85%(VehicleSpec.CollisionWidthRatio)로 줄인 현재 설계를 그대로 쓴 기대다.
            // "몸통(3.0m)보다 좁은 터널은 못 지난다" 는 원문 요구와 "사람이 드릴로 판 굴(최소 폭 약 2.77~2.81)을 트럭이 오른다" 는 요구는 3.0m 몸통으로는 동시에 성립하지 않는다 — 비율 결정은 사용자 몫이다.
            // 이 시험은 그 결정을 굳히지도 뒤집지도 않는다(단언은 그대로). 결정이 나서 비율이 바뀌면 여기 expectPass == true 인 폭들을 고쳐야 하고, 같은 85% 에 기대는 다른 시험(드릴 굴 마진 · 입구 중심선 어긋남 · 문 폭 임계)도 함께 본다.
            float e = VehicleSpec.EffectiveWidth(kind), twoR = VehicleSpec.PassThroughWidth(kind);
            var failures = new List<string>();
            var sb = new StringBuilder();
            foreach (var (label, width, expectPass) in new[]
            {
                ("E-0.20", e - 0.20f, false),
                ("2r-0.05", twoR - 0.05f, false),
                ("2r-0.03", twoR - 0.03f, false),
                ("2r+0.05", twoR + 0.05f, true),
                ("E+0.10", e + 0.10f, true),
                ("E+0.30", e + 0.30f, true),
            })
            {
                yield return BuildSlot(width);
                Assert.AreEqual(width, TunW, 0.03f, $"무대: {label} 틈의 실측 폭");
                Assert.Greater(TunH, 2.9f, $"무대: {label} 틈의 높이는 넉넉해야 한다 (높이가 막으면 폭 임계를 못 잰다)");
                bool pass = DriveTunnel(kind, out float endX, out int blocked);
                sb.AppendLine($"  {Name(kind)} 틈 폭 {label} = {width:0.000} (실측 {TunW:0.000} / 높이 {TunH:0.00}; E {e:0.00}, 2r {twoR:0.00}): {(pass ? "통과" : "정지")} x={endX:0.0} 막힘 프레임 {blocked} (기대 {(expectPass ? "통과" : "정지")})");
                if (pass != expectPass) failures.Add($"{label}({width:0.00}m): {(pass ? "지났다" : "못 지났다")} — 기대는 {(expectPass ? "통과" : "정지")}");
                if (!expectPass && !pass && blocked == 0) failures.Add($"{label}: 못 지났는데 막힘 플래그(스톨 가드)가 안 섰다");
                if (expectPass && blocked > 0) failures.Add($"{label}: 지났지만 막힘 플래그가 {blocked}프레임 섰다 (끼었다)");
            }
            LogBlocks($"굴 폭 임계 — 높이 3m 틈 (실제 Vehicle + VehicleYard.Step, {Name(kind)})", sb);
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator 곡괭이_한_줄_굴은_트럭이_못_지나고_드릴_한_줄_굴은_지난다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            foreach (var (name, radius, shouldPass) in new[] { ("곡괭이", 0.8f, false), ("드릴", 1.6f, true) })
            {
                rig.SetSdfXYZ(TunMin, TunMax, TunnelHostSd);
                float yc = F0 + radius * 0.97f;
                rig.CarveLine(new Vector3(6f, yc, LaneZ), new Vector3(58f, yc, LaneZ), radius, 0.8f);
                yield return Settle();
                MeasureTunnel(yc, out float w, out float h);
                bool pass = DriveTunnel(kind, out float endX, out int blocked);
                sb.AppendLine($"  {name} 한 줄 굴 (실측 {w:0.00} / {h:0.00}): {Name(kind)} {(pass ? "통과" : "정지")} x={endX:0.0} 막힘 프레임 {blocked} (통과 임계 폭 {VehicleSpec.PassThroughWidth(kind):0.00} · 높이 {VehicleSpec.PassThroughHeight(kind):0.00})");
                if (shouldPass && !pass) failures.Add($"{name} 굴을 {Name(kind)} 가 못 지났다 (x={endX:0.0})");
                if (!shouldPass && pass) failures.Add($"{name} 굴을 {Name(kind)} 가 지났다");
                if (!shouldPass && !pass && blocked == 0) failures.Add($"{name} 굴: 못 지났는데 막힘 플래그가 안 섰다");
                if (shouldPass) Assert.Greater(w, VehicleSpec.PassThroughWidth(kind) + 0.4f, $"무대: 드릴 굴 실측 폭 {w:0.00} 이 트럭 임계에 너무 가깝다");
            }
            LogBlocks($"곡괭이·드릴 한 줄 굴 (실제 Vehicle + VehicleYard.Step, {Name(kind)})", sb);
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        /// <summary>폭이 넉넉한(4.5m) 곧은 낮은 터널 — 천장 높이만 바꾼다 (BuildSlot 의 짝: 폭 임계와 높이 임계를 서로 가리지 않게 따로 잰다).</summary>
        IEnumerator BuildLowCeiling(float height)
        {
            const float wide = 4.5f;
            rig.SetSdfXYZ(TunMin, TunMax, (x, y, z) =>
            {
                float slot = Mathf.Min(Mathf.Min(wide * 0.5f - Mathf.Abs(z - LaneZ), y - F0), Mathf.Min((F0 + height) - y, x - 6f));
                return Mathf.Max(TunnelHostSd(x, y, z), slot);
            });
            yield return Settle();
            MeasureTunnel(F0 + 1f, out TunW, out TunH);
        }

        [UnityTest]
        public IEnumerator 천장_높이_임계도_트럭은_폭과_따로_잰다_폭_4점5m_터널에서_CC_높이_2점55보다_낮으면_못_지나고_높으면_지난다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            // 통과 임계 높이 = CC 높이 2.55 (VehicleSpec.PassThroughHeight), 보수적 설계 기준은 유효 높이 2.65. 정확히 임계는 불확실 띠(+0.02~0.03 부터 지난다)라 띠 밖만 단언한다.
            // 폭 4.5m 는 트럭 폭(2.55)보다 훨씬 넉넉하다 — 막는 건 오직 천장이다.
            float h = VehicleSpec.PassThroughHeight(kind), eff = VehicleSpec.EffectiveHeight(kind);
            var failures = new List<string>();
            var sb = new StringBuilder();
            foreach (var (label, height, expectPass) in new[]
            {
                ("CC높이-0.20", h - 0.20f, false),
                ("CC높이-0.05", h - 0.05f, false),
                ("CC높이+0.05", h + 0.05f, true),
                ("유효높이+0.10", eff + 0.10f, true),
                ("CC높이+0.50", h + 0.50f, true),
            })
            {
                yield return BuildLowCeiling(height);
                Assert.AreEqual(height, TunH, 0.03f, $"무대: {label} 터널의 실측 높이");
                Assert.Greater(TunW, 4.2f, $"무대: {label} 터널의 폭은 넉넉해야 한다 (폭이 막으면 높이 임계를 못 잰다)");
                bool pass = DriveTunnel(kind, out float endX, out int blocked);
                sb.AppendLine($"  {Name(kind)} 터널 높이 {label} = {height:0.000} (실측 {TunH:0.000} / 폭 {TunW:0.00}; CC 높이 {h:0.00}, 유효 높이 {eff:0.00}): {(pass ? "통과" : "정지")} x={endX:0.0} 막힘 프레임 {blocked} (기대 {(expectPass ? "통과" : "정지")})");
                if (pass != expectPass) failures.Add($"{label}({height:0.00}m): {(pass ? "지났다" : "못 지났다")} — 기대는 {(expectPass ? "통과" : "정지")}");
                if (!expectPass && !pass && blocked == 0) failures.Add($"{label}: 못 지났는데 막힘 플래그(스톨 가드)가 안 섰다");
                if (expectPass && blocked > 0) failures.Add($"{label}: 지났지만 막힘 플래그가 {blocked}프레임 섰다 (끼었다)");
            }
            LogBlocks($"천장 높이 임계 — 폭 4.5m 터널 (실제 Vehicle + VehicleYard.Step, {Name(kind)})", sb);
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        // ═══ 드릴 경사 굴 25 / 30 / 35° 왕복 ═══

        [UnityTest]
        public IEnumerator 드릴_경사_굴_25_30_35도를_실제_트럭이_내려갔다_몸을_돌려_지상까지_올라온다(
            [Values(VehicleKind.SmallTruck, VehicleKind.LargeTruck)] VehicleKind kind)
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            float z = 10f;
            foreach (float angle in new[] { 25f, 30f, 35f })
            {
                const float x0 = 18f, length = 26f;
                yield return BuildSlopeTunnel(x0, z, angle, length, 1.6f, 0.8f);
                float endX = SlopeTunnelEndX;
                foreach (bool steer in new[] { true, false })
                {
                    // steer = 차선 유지 조향: 시선을 굴 중심선(z) 쪽으로 최대 25도 비튼다 (사람이 마우스로 하는 일). 끄면 시선을 정확히 ±x 로 고정한다.
                    float zNow = z;
                    float LaneYaw(float baseYaw) =>
                        steer ? baseYaw + (baseYaw > 180f ? -1f : 1f) * Mathf.Clamp((zNow - z) * 40f, -25f, 25f) : baseYaw;

                    var v = PlaceAt(kind, new Vector3(x0 - 3f, 0f, z), 90f);
                    var downLog = new RunLog(v.Foot);
                    int blockedDown = 0, f = 0;
                    for (; f < 1800; f++)
                    {
                        zNow = v.Foot.z;
                        v.Input = Drive(LaneYaw(90f));
                        yard.Step(Dt);
                        downLog.Add(v.Foot, v.Controller.isGrounded, v.Controller.collisionFlags, v.Motor.GroundNormal.y, v.Motor.LastSnapOutcome);
                        if (v.Blocked) blockedDown++;
                        if (v.Foot.x >= endX - 2f) break;
                    }
                    bool reached = v.Foot.x >= endX - 2f;
                    float downX = v.Foot.x, downY = v.Foot.y;

                    // 굴 바닥에서 몸을 돌려 올라온다 (후진 없이 S3 조향으로: 시선을 -x 로) — 막다른 끝에서 3m 폭 굴 안에서 돈다
                    for (int i = 0; i < 480; i++)
                    {
                        zNow = v.Foot.z;
                        v.Input = Drive(LaneYaw(270f));
                        yard.Step(Dt);
                    }
                    var upLog = new RunLog(v.Foot);
                    float zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
                    int blockedUp = 0, g = 0;
                    var trace = new StringBuilder();
                    for (; g < 3000; g++)
                    {
                        zNow = v.Foot.z;
                        v.Input = Drive(LaneYaw(270f));
                        yard.Step(Dt);
                        if (g % 60 == 0 && g <= 1200)
                            trace.AppendLine($"        t={g / 60}s x={v.Foot.x:0.00} y={v.Foot.y:0.00} z={v.Foot.z:0.00} heading={v.HeadingDeg:0} 속도 {v.Speed:0.00} 막힘 {v.Blocked} 접지 {v.Controller.isGrounded} flags={v.Controller.collisionFlags} step={v.Motor.LastStepOffset:0.00} 법선y {v.Motor.GroundNormal.y:0.00} 보조 시도 {v.Motor.AssistAttempts} 수락 {v.Motor.AssistAccepted}");
                        upLog.Add(v.Foot, v.Controller.isGrounded, v.Controller.collisionFlags, v.Motor.GroundNormal.y, v.Motor.LastSnapOutcome);
                        zMin = Mathf.Min(zMin, v.Foot.z); zMax = Mathf.Max(zMax, v.Foot.z);
                        if (v.Blocked) blockedUp++;
                        if (v.Foot.x <= x0 - 2f) break;
                    }
                    bool outAgain = v.Foot.x <= x0 - 2f;
                    string mode = steer ? "차선 유지 조향" : "시선 고정";
                    sb.AppendLine($"  {angle:0}도 {Name(kind)} {mode}: 내려가기 {(reached ? "도달" : "정지")} x={downX:0.0} y={downY:0.0} {f}프레임 접지 {downLog.GroundedRatio() * 100f:0}% 막힘 {blockedDown}프레임 | " +
                                  $"돌기 480프레임 뒤 올라오기 {(outAgain ? "지상 도달" : "정지")} x={v.Foot.x:0.0} y={v.Foot.y:0.0} {g}프레임 접지 {upLog.GroundedRatio() * 100f:0}% 막힘 {blockedUp}프레임 옆 흐름 z {zMin - z:+0.00;-0.00}~{zMax - z:+0.00;-0.00}");
                    if (!outAgain) sb.Append(trace);
                    if (!reached) failures.Add($"{angle:0}도 {Name(kind)} ({mode}) 내려가기 실패 x={downX:0.0}");
                    if (!outAgain) failures.Add($"{angle:0}도 {Name(kind)} ({mode}) 올라오기 실패 x={v.Foot.x:0.0} y={v.Foot.y:0.0}");
                }
                z += 14f;
            }
            LogBlocks($"드릴 경사 굴 왕복 (실제 Vehicle + VehicleYard.Step, {Name(kind)})", sb);
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }
    }
}
