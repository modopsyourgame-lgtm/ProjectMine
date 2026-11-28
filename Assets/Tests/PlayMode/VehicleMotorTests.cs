using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    // ═══════════════════════════════════════════════════════════════════════════════════════════
    // 차량 모터 측정·증명. 큰 직립 CharacterController(ATV 반지름 0.81 / 트럭 1.225)가 밀도 지형
    // (Surface Nets 비볼록 MeshCollider) 위에서 실제로 어떻게 움직이는지 재고(E*·D*), 그 결과로 정한 VehicleMotor 가 목표를 지키는지 단언한다(P*).
    //
    // 구성
    //  - VehicleRig                : 차량 한 대(맨 CC + 모터) + 지형 쓰기 도구 (MovementRig 의 SetFloorProfile/Carve/Commit 일반화). Vehicle 컴포넌트를 거치지 않고 모터만 본다.
    //  - VehicleMotorMeasureTests  E1~E8 측정. 거의 기록만 한다 ([검증] 로그가 산출물 — 모터 상수의 근거).
    //  - VehicleMotorTests         모터가 목표(40도 오름·45도 막힘·1.0m 턱 넘음·1.1m 막힘·굴 폭·재메쉬·크레스트·설치물·차량끼리)를 만족하는지 단언 (P*, E9 비용).
    //  - VehicleMotorEntranceTests 진짜 GameBootstrap 지형의 입구 트렌치(램프 박스 이음매·지면 박스 이음매).
    // 순정 CC 측정은 VehicleMotorParams.Plain(...) — 보조 기능을 전부 끈 모터(= 중력만 얹은 CharacterController)로 돈다.
    // 실제 Vehicle·VehicleYard(설치·철거·복원·Tick 이음매·레이어)는 VehicleTests 가 본다.
    // ═══════════════════════════════════════════════════════════════════════════════════════════

    public enum VKind { Atv, Truck }

    /// <summary>
    /// CharacterController 의 OnControllerColliderHit 은 **같은 GameObject 의 MonoBehaviour** 에만 온다. 모터 단독 리그(맨 CC)에는 <see cref="Vehicle"/> 컴포넌트가 없으므로
    /// 이 얇은 중계기가 접촉 이벤트를 모터로 넘긴다 (실제 차량은 Vehicle 이 직접 넘긴다).
    /// </summary>
    public sealed class RigHitRelay : MonoBehaviour
    {
        public Action<ControllerColliderHit> Hit;

        void OnControllerColliderHit(ControllerColliderHit hit) => Hit?.Invoke(hit);
    }

    /// <summary>차량 한 대(CC + 모터)와 지형 쓰기 도구. 테스트가 모터를 직접 Tick/Drive 한다 (Update 를 거치지 않는다).</summary>
    public sealed class VehicleRig
    {
        public const float Dt = 1f / 60f;

        public readonly VoxelWorld World;
        public readonly GameObject Go;
        public readonly CharacterController Cc;
        public readonly RigHitRelay Relay;
        public VehicleMotor Motor { get; private set; }

        readonly TerrainCarver carver = new TerrainCarver();
        readonly CarveResult carved = new CarveResult();
        readonly RaycastHit[] rayBuffer = new RaycastHit[16];

        public long SkippedSolid { get; private set; }
        public int SpheresCarved { get; private set; }

        public VehicleRig(VoxelWorld world)
        {
            World = world;
            Go = new GameObject("RigVehicle");
            Cc = Go.AddComponent<CharacterController>();
            Relay = Go.AddComponent<RigHitRelay>();
        }

        public void Dispose()
        {
            if (Go != null) UnityEngine.Object.Destroy(Go);
        }

        public Vector3 Pos => Go.transform.position;

        public void Configure(in VehicleMotorParams p)
        {
            Motor = new VehicleMotor(Cc, p);
            Relay.Hit = Motor.OnControllerHit;
        }

        public void Place(Vector3 foot, float yawDeg) => Motor.Teleport(foot, yawDeg);

        /// <summary>(x,z) 에서 fromY 높이부터 아래로 쏴서 맞은 첫 지면의 y (차량 자신은 건너뛴다). 못 맞히면 NaN.</summary>
        public float GroundY(float x, float z, float fromY)
        {
            int n = Physics.RaycastNonAlloc(new Ray(new Vector3(x, fromY, z), Vector3.down), rayBuffer, 300f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity, y = float.NaN;
            for (int i = 0; i < n; i++)
            {
                var hit = rayBuffer[i];
                if (hit.collider == null || hit.collider.transform.IsChildOf(Go.transform)) continue;
                if (hit.distance < best) { best = hit.distance; y = hit.point.y; }
            }
            return y;
        }

        // ── 지형 쓰기 ──

        public void UniformMaterial(Vector3 min, Vector3 max, BlockType mat)
        {
            var material = World.Field.Material;
            SampleStage.ForEachInclusive(min, max, (n, i, j, k) => material[n] = (byte)mat);
        }

        /// <summary>상자 안 표본의 밀도를 부호 있는 거리 함수 sd(x,y,z) (양수 = 공기)로 다시 쓴다. 선형이라 면이 sd=0 에 정확히 선다.</summary>
        public void SetSdfXYZ(Vector3 min, Vector3 max, Func<float, float, float, float> sd)
        {
            SampleStage.InclusiveRange(min, max, out int i0, out int j0, out int k0, out int i1, out int j1, out int k1);
            var density = World.Field.Density;
            for (int j = j0; j <= j1; j++)
            {
                float y = WorldSettings.SampleCenterY(j);
                for (int k = k0; k <= k1; k++)
                {
                    float z = WorldSettings.SampleCenter(k);
                    for (int i = i0; i <= i1; i++)
                        density[DensityField.Index(i, j, k)] = DensityScale.FromSignedDistance(sd(WorldSettings.SampleCenter(i), y, z));
                }
            }
            World.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
        }

        public void SetSdfXY(Vector3 min, Vector3 max, Func<float, float, float> sd) => SetSdfXYZ(min, max, (x, y, z) => sd(x, y));

        public void Carve(Vector3 center, float radius)
        {
            carver.Carve(World, center, radius, 1e6f, PickaxeTier.Drill, null, null, carved);
            SkippedSolid += carved.SkippedSolidSamples;
            SpheresCarved++;
        }

        public void CarveLine(Vector3 from, Vector3 to, float radius, float step)
        {
            int n = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / step));
            for (int i = 0; i <= n; i++) Carve(Vector3.Lerp(from, to, i / (float)n), radius);
        }

        public void Commit()
        {
            World.FlushDirtyChunks();
            Physics.SyncTransforms();
        }

        // ── 달리기 ──

        public RunLog Drive(int maxFrames, Action tick, Func<RunLog, bool> done = null)
        {
            var log = new RunLog(Pos);
            for (int f = 0; f < maxFrames; f++)
            {
                tick();
                log.Add(Pos, Cc.isGrounded, Cc.collisionFlags, Motor.GroundNormal.y, Motor.LastSnapOutcome);
                if (done != null && done(log)) break;
            }
            return log;
        }

        public RunLog DriveVelocity(int frames, Vector3 planar, Func<RunLog, bool> done = null) =>
            Drive(frames, () => Motor.Drive(planar, Dt), done);

        public RunLog DriveInput(int frames, Vector2 move, float lookYawDeg, Func<RunLog, bool> done = null) =>
            Drive(frames, () => Motor.Tick(new VehicleInput { Move = move, RouteBearingDeg = lookYawDeg }, Dt), done);

        public RunLog Idle(int frames) => DriveVelocity(frames, Vector3.zero);
    }

    /// <summary>측정 테스트 공용 기반: 경량 월드(플레이어·UI 없음) + 차량 한 대 + 지형 빌더.</summary>
    public abstract class VehicleMotorTestBase
    {
        protected GameObject host;
        protected VoxelWorld world;
        protected VehicleRig rig;

        /// <summary>실험 영역. 이 상자 안은 테스트가 밀도를 통째로 다시 쓴다. 맨 위 y=-3 은 천연 지표(y=0) 밑이다.</summary>
        protected static readonly Vector3 RegionMin = new Vector3(2f, -62f, 24f);
        protected static readonly Vector3 RegionMax = new Vector3(62f, -3f, 40f);
        protected const float F0 = -40f;        // 평지 바닥 높이
        protected const float LaneZ = 32f;
        protected const float SlopeX = 18f;     // 경사가 시작되는 x
        /// <summary>
        /// E10 이 "같은 레이어끼리 CC↔CC 로 막는다 / 레이어 쌍을 끈다" 를 비교하려고 쓰는 **시험용** 레이어 한 쌍. 실제 차량 레이어(<see cref="PhysicsLayers.Vehicle"/> = 10)는
        /// <see cref="PhysicsLayers.Ensure"/> 가 차량끼리를 끄므로 "켠 상태" 를 재려면 행렬이 건드려지지 않은 다른 레이어가 필요하다.
        /// </summary>
        protected const int ProbeLayerA = 20, ProbeLayerB = 21;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = VehicleRig.Dt;
            host = new GameObject("MotorWorld");
            world = host.AddComponent<VoxelWorld>();
            world.logStatsOnGenerate = false;
            world.Generate();
            yield return null;
            rig = new VehicleRig(world);
            rig.UniformMaterial(RegionMin, RegionMax, BlockType.WeakStone);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (rig != null) rig.Dispose();
            if (host != null) UnityEngine.Object.Destroy(host);
            yield return null;
        }

        protected IEnumerator Settle()
        {
            rig.Commit();
            yield return new WaitForFixedUpdate();
        }

        // ── 파라미터 ──

        /// <summary>이 종류의 모터 파라미터 (<see cref="VehicleSpec"/> 표). 트럭은 소형 트럭 — 대형은 가속·선회만 다르다.</summary>
        protected static VehicleMotorParams Base(VKind k) => VehicleMotorParams.For(k == VKind.Atv ? VehicleKind.Atv : VehicleKind.SmallTruck);
        protected static string Name(VKind k) => k == VKind.Atv ? "ATV" : "트럭";

        /// <summary>순정 CC + 중력 (보조 기능 전부 끔).</summary>
        protected static VehicleMotorParams PlainCfg(VKind k, float step, float slope) => Base(k).Plain(step, slope);

        /// <summary>플레이어식 보조(경사 세로 맞춤 + 접지 붙이기)만 켠 CC. 오르막 강제·동적 stepOffset 은 끔.</summary>
        protected static VehicleMotorParams MatchCfg(VKind k, float step, float slope)
        {
            var p = PlainCfg(k, step, slope);
            p.MatchSlope = true; p.Snap = true;
            return p;
        }

        // ── 로그 ──

        /// <summary>긴 표를 6.5KB 씩 잘라 [검증] 줄로 남긴다 (Unity 로그 한 줄 길이 한계를 피한다).</summary>
        protected static void LogBlocks(string tag, StringBuilder sb)
        {
            var lines = sb.ToString().Split('\n');
            var cur = new StringBuilder();
            int part = 1;
            foreach (var raw in lines)
            {
                string line = raw.TrimEnd('\r');
                if (cur.Length + line.Length > 6500)
                {
                    Debug.Log($"[검증] {tag} #{part}\n{cur}");
                    cur.Clear();
                    part++;
                }
                cur.AppendLine(line);
            }
            if (cur.Length > 0) Debug.Log($"[검증] {tag} #{part}\n{cur}");
        }

        protected static int AirFrames(RunLog log, float xMin, float xMax)
        {
            int n = 0;
            for (int i = 0; i < log.Frames; i++)
            {
                float x = log.Pos[i].x;
                if (x < xMin || x > xMax) continue;
                if (!log.Grounded[i]) n++;
            }
            return n;
        }

        protected static float MaxDyIn(RunLog log, float xMin, float xMax)
        {
            float best = 0f;
            for (int i = 1; i < log.Frames; i++)
            {
                float x = log.Pos[i].x;
                if (x < xMin || x > xMax) continue;
                best = Mathf.Max(best, Mathf.Abs(log.Pos[i].y - log.Pos[i - 1].y));
            }
            return best;
        }

        protected static int LongestAir(RunLog log, float xMin, float xMax)
        {
            var runs = log.AirborneRuns(xMin, xMax, null, 0);
            int best = 0;
            foreach (int r in runs) best = Mathf.Max(best, r);
            return best;
        }

        // ── 지형 빌더 (모두 Settle 포함) ──

        protected IEnumerator BuildFlat()
        {
            rig.SetSdfXY(RegionMin, RegionMax, (x, y) => y - F0);
            yield return Settle();
        }

        /// <summary>x=SlopeX 부터 angle 도로 올라가는 정확한 평면 경사 (법선 거리 SDF — 가파른 각도에서 표본 포화 왜곡을 줄인다).</summary>
        protected IEnumerator BuildSlope(float angleDeg)
        {
            float tan = Mathf.Tan(angleDeg * Mathf.Deg2Rad), cos = Mathf.Cos(angleDeg * Mathf.Deg2Rad);
            rig.SetSdfXY(RegionMin, RegionMax, (x, y) => Mathf.Min(y - F0, (y - F0 - tan * (x - SlopeX)) * cos));
            yield return Settle();
        }

        protected float MeasureSlopeAngle()
        {
            float yA = rig.GroundY(SlopeX + 4f, LaneZ, -3f), yB = rig.GroundY(SlopeX + 14f, LaneZ, -3f);
            return Mathf.Atan2(yB - yA, 10f) * Mathf.Rad2Deg;
        }

        protected const float LedgeX = 26f;

        /// <summary>x=LedgeX 에서 바닥이 h 만큼 솟는 턱. slanted = 표본 격자식(SetFloorProfile — 면이 표본 0.5m 안에서 기운다), 아니면 수직 SDF.</summary>
        protected IEnumerator BuildLedge(float h, bool slanted)
        {
            if (slanted) rig.SetSdfXY(RegionMin, RegionMax, (x, y) => y - (x < LedgeX ? F0 : F0 + h));
            else rig.SetSdfXY(RegionMin, RegionMax, (x, y) => Mathf.Min(y - F0, Mathf.Max(y - (F0 + h), LedgeX - x)));
            yield return Settle();
        }

        /// <summary>턱 면의 관측 각도: 높이 F0+0.25h / F0+0.75h 에서 +x 로 쏜 레이가 맞는 x 의 차이.</summary>
        protected float MeasureLedgeAngle(float h)
        {
            bool a = Physics.Raycast(new Vector3(LedgeX - 3f, F0 + 0.25f * h, LaneZ), Vector3.right, out var ha, 8f, ~0, QueryTriggerInteraction.Ignore);
            bool b = Physics.Raycast(new Vector3(LedgeX - 3f, F0 + 0.75f * h, LaneZ), Vector3.right, out var hb, 8f, ~0, QueryTriggerInteraction.Ignore);
            if (!a || !b) return float.NaN;
            float run = hb.point.x - ha.point.x;
            return Mathf.Atan2(0.5f * h, Mathf.Max(run, 1e-4f)) * Mathf.Rad2Deg;
        }

        // 굴 실험 영역 (x 2~62, y -52~-28, z 24~40) — 호스트는 고체, 앞쪽 x<8 은 방, 방 바닥 = F0
        protected static readonly Vector3 TunMin = new Vector3(2f, -52f, 24f);
        protected static readonly Vector3 TunMax = new Vector3(62f, -28f, 40f);
        protected const float TunnelMouthX = 8f;

        protected static float TunnelHostSd(float x, float y, float z)
        {
            float room = Mathf.Min(Mathf.Min(TunnelMouthX - x, y - F0), Mathf.Min((F0 + 8f) - y, Mathf.Min(z - 27f, 37f - z)));
            return Mathf.Max(-5f, room);
        }

        protected float TunR, TunW, TunH, TunYc;

        /// <summary>굴 한가운데(x=30)에서 사방으로 쏜 레이로 잰 실제 단면 폭(z)·높이(y).</summary>
        protected void MeasureTunnel(float yc, out float width, out float height)
        {
            var o = new Vector3(30f, yc, LaneZ);
            float Ray(Vector3 d) => Physics.Raycast(o, d, out var h, 6f, ~0, QueryTriggerInteraction.Ignore) ? h.distance : float.NaN;
            width = Ray(Vector3.forward) + Ray(Vector3.back);
            height = Ray(Vector3.up) + Ray(Vector3.down);
        }

        /// <summary>
        /// 실측 단면(min(폭,높이))이 dTarget 에 맞도록 드릴 구 반지름을 보정하며 곧은 굴을 판다 (구 반지름이 아니라 레이 실측 — 메쉬는 구보다 2~10% 작다).
        /// 결과는 TunR/TunW/TunH/TunYc.
        /// </summary>
        protected IEnumerator BuildStraightTunnel(float dTarget)
        {
            float r = dTarget / (2f * 0.97f);
            for (int it = 0; it < 4; it++)
            {
                TunYc = F0 + dTarget * 0.5f;
                rig.SetSdfXYZ(TunMin, TunMax, TunnelHostSd);
                rig.CarveLine(new Vector3(6f, TunYc, LaneZ), new Vector3(58f, TunYc, LaneZ), r, 0.8f);
                yield return Settle();
                MeasureTunnel(TunYc, out TunW, out TunH);
                TunR = r;
                float d = Mathf.Min(TunW, TunH);
                if (float.IsNaN(d) || Mathf.Abs(d - dTarget) < 0.02f) break;
                r *= dTarget / d;
            }
        }

        /// <summary>지표(y=0)에서 시작해 angle 도로 내려가는 구 굴 (TerrainMovementTests.BuildSlopeTunnel 과 같은 모양). 반환: 끝 구 중심 x.</summary>
        protected IEnumerator BuildSlopeTunnel(float x0, float z, float angleDeg, float horizontalLength, float radius, float step, float roofLift = 0f)
        {
            float a = angleDeg * Mathf.Deg2Rad;
            float tan = Mathf.Tan(a), cos = Mathf.Cos(a);
            float drop = horizontalLength * tan + radius / cos + 4f;
            rig.UniformMaterial(new Vector3(x0 - 3f, -drop, z - 4f), new Vector3(x0 + horizontalLength + 4f, 3f, z + 4f), BlockType.WeakStone);
            var from = new Vector3(x0, radius / cos, z);
            var to = new Vector3(x0 + horizontalLength, radius / cos - horizontalLength * tan, z);
            rig.CarveLine(from, to, radius, step);
            if (roofLift > 0f)
                rig.CarveLine(from + Vector3.up * roofLift, to + Vector3.up * roofLift, radius, step);
            SlopeTunnelEndX = to.x;
            yield return Settle();
        }

        protected float SlopeTunnelEndX;

        // 크레스트 (입구 경사로와 같은 29.05도): 윗꼭지 x=CrestA, 아랫꼭지 x=CrestA+9
        protected const float CrestTop = -30f, CrestA = 10f, CrestRun = 9f, CrestDrop = 5f;

        protected IEnumerator BuildCrest()
        {
            float tan = CrestDrop / CrestRun, cos = 1f / Mathf.Sqrt(1f + tan * tan);
            float yBottom = CrestTop - CrestDrop;
            rig.SetSdfXY(RegionMin, RegionMax, (x, y) =>
                Mathf.Max(y - CrestTop, Mathf.Min((y - (CrestTop - tan * (x - CrestA))) * cos, y - yBottom)));
            yield return Settle();
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════════════════════
    // E1~E8 측정
    // ═══════════════════════════════════════════════════════════════════════════════════════════

    public class VehicleMotorMeasureTests : VehicleMotorTestBase
    {
        sealed class Cfg
        {
            public string Name;
            public VKind Kind;
            public VehicleMotorParams P;
        }

        static readonly float[] E1Angles = { 20f, 29f, 35f, 38f, 40f, 42f, 45f, 50f, 55f, 60f };

        static List<Cfg> E1Configs()
        {
            var list = new List<Cfg>();
            foreach (var kind in new[] { VKind.Atv, VKind.Truck })
            foreach (float slope in new[] { 40f, 90f })
            foreach (float step in new[] { 0.05f, 0.3f, 1.0f })
            {
                list.Add(new Cfg { Name = $"{Name(kind)} 순정 step={step:0.00} slopeLimit={slope:0}", Kind = kind, P = PlainCfg(kind, step, slope) });
                list.Add(new Cfg { Name = $"{Name(kind)} 맞춤 step={step:0.00} slopeLimit={slope:0}", Kind = kind, P = MatchCfg(kind, step, slope) });
            }
            return list;
        }

        // ═══ E1: 경사각 × stepOffset × 차량 ═══

        [UnityTest]
        public IEnumerator E1_경사각_stepOffset_차량_오름과_미끄러짐()
        {
            var cfgs = E1Configs();
            var climb = new StringBuilder[cfgs.Count];
            var stand = new StringBuilder[cfgs.Count];
            for (int c = 0; c < cfgs.Count; c++) { climb[c] = new StringBuilder(); stand[c] = new StringBuilder(); }
            var sb = new StringBuilder();
            var measuredAngles = new StringBuilder();
            try
            {
                foreach (float angle in E1Angles)
                {
                    yield return BuildSlope(angle);
                    float measured = MeasureSlopeAngle();
                    measuredAngles.Append($" {angle:0}→{measured:0.0}");

                    for (int c = 0; c < cfgs.Count; c++)
                    {
                        var cfg = cfgs[c];
                        rig.Configure(cfg.P);
                        rig.Place(new Vector3(10f, F0 + 0.1f, LaneZ), 90f);
                        rig.Idle(40);
                        Vector3 s0 = rig.Pos;
                        float speed = cfg.P.MaxSpeed;
                        var log = rig.DriveVelocity(100, Vector3.right * speed);
                        float dx = log.End.x - s0.x, dy = log.End.y - s0.y;
                        float prog = dx / (speed * 100f * VehicleRig.Dt);
                        climb[c].Append($" {angle:0}:{prog * 100f:0}%/{dy:+0.0;-0.0}/{log.GroundedRatio() * 100f:0}");

                        float yS = rig.GroundY(SlopeX + 8f, LaneZ, -3f);
                        rig.Place(new Vector3(SlopeX + 8f, yS + 0.05f, LaneZ), 90f);
                        var st = rig.Idle(120);
                        float sdx = st.End.x - (SlopeX + 8f), sdy = st.End.y - (yS + 0.05f);
                        stand[c].Append($" {angle:0}:dx{sdx:+0.0;-0.0}/dy{sdy:+0.0;-0.0}/{st.GroundedRatio() * 100f:0}");
                    }
                }

                sb.AppendLine("정확한 평면 경사(법선 거리 SDF). 명목각→실측각(도):" + measuredAngles);
                sb.AppendLine("오름 칸 = 각도:진행률%/Δy(m)/접지% — 평지에서 40프레임 안정 뒤 최대 속도로 100프레임 전진(진행률 = 수평 진행 / (속도×100프레임)). 순정 CC 는 수평 속도만 주므로 경사에서 cos² 로 줄어드는 게 정상, 막히면 ~0%.");
                sb.AppendLine("서 있기 칸 = 각도:dx(m)/dy(m)/접지% — 경사 위에 놓고 입력 없이 120프레임 (dx<0 이면 뒤로 흘러내림).");
                for (int c = 0; c < cfgs.Count; c++)
                {
                    sb.AppendLine($"[{cfgs[c].Name}]");
                    sb.AppendLine("  오름  :" + climb[c]);
                    sb.AppendLine("  서있기:" + stand[c]);
                }
            }
            finally { LogBlocks("E1 경사각 x stepOffset x 차량 (순정 CC / 맞춤=경사세로맞춤+접지붙이기)", sb); }
        }

        // ═══ E2: 수직 턱 ═══

        static readonly float[] LedgeHeights = { 0.5f, 0.9f, 1.0f, 1.1f, 1.5f };

        [UnityTest]
        public IEnumerator E2_수직_턱_통과와_차단()
        {
            var cfgs = new List<Cfg>();
            foreach (var kind in new[] { VKind.Atv, VKind.Truck })
            foreach (float slope in new[] { 40f, 90f })
            foreach (float step in new[] { 0.05f, 0.3f, 1.0f, 1.05f, 1.1f })
            {
                cfgs.Add(new Cfg { Name = $"{Name(kind)} 순정 step={step:0.00} slopeLimit={slope:0}", Kind = kind, P = PlainCfg(kind, step, slope) });
                cfgs.Add(new Cfg { Name = $"{Name(kind)} 맞춤 step={step:0.00} slopeLimit={slope:0}", Kind = kind, P = MatchCfg(kind, step, slope) });
            }

            var rows = new Dictionary<string, StringBuilder>();
            var angles = new StringBuilder();
            var sb = new StringBuilder();
            try
            {
                foreach (bool slanted in new[] { true, false })
                foreach (float h in LedgeHeights)
                {
                    yield return BuildLedge(h, slanted);
                    float angle = MeasureLedgeAngle(h);
                    angles.Append($" {(slanted ? "격자식" : "수직")} h={h:0.0}→{angle:0.0}도;");

                    foreach (var cfg in cfgs)
                    foreach (float speedKey in new[] { 1f, 0f })   // 1 = 최대 속도, 0 = 3 m/s
                    {
                        float speed = speedKey > 0.5f ? cfg.P.MaxSpeed : 3f;
                        rig.Configure(cfg.P);
                        rig.Place(new Vector3(speedKey > 0.5f ? 16f : 21f, F0 + 0.1f, LaneZ), 90f);   // 3 m/s 는 턱 5m 앞에서 (150프레임에 7.5m)
                        rig.Idle(30);
                        var log = rig.DriveVelocity(150, Vector3.right * speed);
                        float rel = log.End.x - LedgeX, up = log.End.y - F0;
                        string r = (rel > 1.5f && up > h - 0.3f) ? "P" : (rel < 0.8f ? "B" : "?");
                        string key = $"{(slanted ? "격자식" : "수직")} / {(speedKey > 0.5f ? "최대속도" : "3m/s")} / {cfg.Name}";
                        if (!rows.TryGetValue(key, out var row)) rows[key] = row = new StringBuilder();
                        row.Append($" {h:0.0}:{r}({rel:+0.0;-0.0},{up:+0.00;-0.00})");
                    }
                }

                sb.AppendLine("턱 면 관측 각도:" + angles);
                sb.AppendLine("칸 = 턱높이:판정(끝 x-턱x, 끝 y-바닥). P=통과(턱 위 1.5m 이상 안쪽, 높이 h-0.3 이상) / B=막힘(턱 앞 0.8m 안) / ?=그 밖. 최대속도 = ATV 11 · 트럭 7.");
                foreach (var kv in rows) sb.AppendLine($"[{kv.Key}]{kv.Value}");
            }
            finally { LogBlocks("E2 수직 턱 (순정 CC / 맞춤)", sb); }
        }

        // ═══ E1b: slopeLimit 임계 정밀 측정 (stepOffset 0.3 — slopeLimit 을 CC 가 지키는 구간) ═══

        [UnityTest]
        public IEnumerator E1b_slopeLimit_임계_정밀_측정()
        {
            var angles = new[] { 36f, 38f, 40f, 41f, 42f, 43f, 44f, 45f };
            var limits = new[] { 40f, 41f, 42f, 43f, 44f, 45f };
            var rows = new Dictionary<string, StringBuilder>();
            var sb = new StringBuilder();
            try
            {
                foreach (float angle in angles)
                {
                    yield return BuildSlope(angle);
                    foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                    foreach (float lim in limits)
                    {
                        var p = MatchCfg(kind, 0.3f, lim);
                        rig.Configure(p);
                        rig.Place(new Vector3(10f, F0 + 0.1f, LaneZ), 90f);
                        rig.Idle(40);
                        Vector3 s0 = rig.Pos;
                        var log = rig.DriveVelocity(100, Vector3.right * p.MaxSpeed);
                        string key = $"{Name(kind)} cc.slopeLimit={lim:0}";
                        if (!rows.TryGetValue(key, out var row)) rows[key] = row = new StringBuilder();
                        row.Append($" {angle:0}도:{log.End.y - s0.y:+0.0;-0.0}");
                    }
                }
                sb.AppendLine("stepOffset 0.3 + 경사 세로 맞춤 + 접지 붙이기. 칸 = 경사각:Δy(m) (100프레임 전진 뒤 높이 변화; 막히면 ≈0, 오르면 +3 이상).");
                foreach (var kv in rows) sb.AppendLine($"[{kv.Key}]{kv.Value}");
            }
            finally { LogBlocks("E1b cc.slopeLimit 임계 (stepOffset 0.3)", sb); }
        }

        // ═══ E2b: stepOffset 별 턱 능력 (CC 가 몇 m 턱까지 올라서는가) ═══

        [UnityTest]
        public IEnumerator E2b_stepOffset_별_턱_능력_속도_모양별()
        {
            var steps = new[] { 0.6f, 0.7f, 0.8f, 0.9f, 1.0f, 1.2f };
            var heights = new[] { 0.8f, 0.9f, 1.0f, 1.1f, 1.2f, 1.3f, 1.4f, 1.5f };
            var speedsFor = new Func<VKind, float[]>(k => new[] { 1.5f, 3f, Base(k).MaxSpeed });
            var rows = new Dictionary<string, StringBuilder>();
            var sb = new StringBuilder();
            try
            {
                foreach (bool slanted in new[] { true, false })
                foreach (float h in heights)
                {
                    yield return BuildLedge(h, slanted);
                    foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                    foreach (float step in steps)
                    foreach (float speed in speedsFor(kind))
                    {
                        var p = MatchCfg(kind, step, 42f);
                        rig.Configure(p);
                        rig.Place(new Vector3(LedgeX - 6f, F0 + 0.1f, LaneZ), 90f);
                        rig.Idle(30);
                        int frames = Mathf.CeilToInt(10f / speed / VehicleRig.Dt) + 30;
                        var log = rig.DriveVelocity(frames, Vector3.right * speed);
                        float rel = log.End.x - LedgeX, up = log.End.y - F0;
                        string r = (rel > 1.5f && up > h - 0.3f) ? "P" : (rel < 0.8f ? "B" : "?");
                        string key = $"{(slanted ? "격자식" : "수직")} / {Name(kind)} / {speed:0.0}m/s / step={step:0.00}";
                        if (!rows.TryGetValue(key, out var row)) rows[key] = row = new StringBuilder();
                        row.Append($" {h:0.0}:{r}");
                    }
                }
                sb.AppendLine("순정 CC(경사 맞춤+접지 붙이기, slopeLimit 42) 가 stepOffset 만으로 올라서는 턱. 칸 = 턱높이:P(통과)/B(막힘)/?(그 밖).");
                foreach (var kv in rows) sb.AppendLine($"[{kv.Key}]{kv.Value}");
            }
            finally { LogBlocks("E2b stepOffset 별 턱 능력 (CC 단독)", sb); }
        }

        // ═══ D1/D2: 진단 (Tick 이 터널 입구에서 멎는 이유 · 트럭이 크레스트에서 뜨는 이유) ═══

        [UnityTest]
        public IEnumerator D1_터널_입구_Tick_진단_ATV()
        {
            var sb = new StringBuilder();
            try
            {
                var bp = Base(VKind.Atv);
                yield return BuildStraightTunnel(bp.EffectiveWidth + 0.3f);
                sb.AppendLine($"ATV, 실측 굴 폭 {TunW:0.00}/높이 {TunH:0.00}, 입구 x={TunnelMouthX}. Tick(W 유지) 으로 x=4.5 에서 출발. 입구 부근(x 6~10) 2틱마다 한 줄.");
                var variants = new List<(string name, VehicleMotorParams p)>();
                variants.Add(("새 정책(기본)", bp));
                var noDamp = bp; noDamp.SideDamping = false;
                variants.Add(("옆 접촉 감속 끔", noDamp));
                var oldPolicy = bp; oldPolicy.BaseStepMax = 1.0f; oldPolicy.StepLookAhead = 0f; oldPolicy.LedgeAssist = false;
                variants.Add(("옛 정책(동적 stepOffset 최대 1.0, 앞보기·보조 없음)", oldPolicy));
                var noLookahead = bp; noLookahead.StepLookAhead = 0f;
                variants.Add(("새 정책 - 앞보기 끔", noLookahead));
                foreach (var v in variants)
                {
                    rig.Configure(v.p);
                    rig.Place(new Vector3(4.5f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(20);
                    var lines = new StringBuilder();
                    int tick = 0;
                    var log = rig.Drive(420, () =>
                    {
                        rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 90f }, VehicleRig.Dt);
                        float x = rig.Pos.x;
                        if (x > 6f && x < 10f && (tick++ % 2) == 0 && tick < 40)
                            lines.AppendLine($"      x={x:0.000} y={rig.Pos.y - F0:+0.000;-0.000} 속도 {rig.Motor.Speed:0.00} 달성 {rig.Motor.LastAchievedSpeed:0.00} flags={rig.Cc.collisionFlags} step={rig.Motor.LastStepOffset:0.00} 천장여유 {rig.Motor.LastCeilingRoom:0.00} 보조시도 {rig.Motor.AssistAttempts}/{rig.Motor.AssistAccepted}");
                    }, l => l.End.x >= 44f);
                    sb.AppendLine($"  [{v.name}] 끝 x={log.End.x:0.0} ({log.Frames}프레임) {(log.End.x >= 44f ? "통과" : "정지")}, 보조 시도 {rig.Motor.AssistAttempts} 수락 {rig.Motor.AssistAccepted} (무진전 {rig.Motor.AssistRejectedNoProgress} 높이 {rig.Motor.AssistRejectedHeight} 착지 {rig.Motor.AssistRejectedLanding} 머리 {rig.Motor.AssistNoHeadroom}), 되돌림 {rig.Motor.ClimbRejects}");
                    sb.Append(lines);
                }
            }
            finally { LogBlocks("D1 터널 입구 Tick 진단 (ATV, 굴 폭 E+0.30)", sb); }
        }

        [UnityTest]
        public IEnumerator D2_크레스트_트럭_진단()
        {
            var sb = new StringBuilder();
            try
            {
                yield return BuildCrest();
                var bp = Base(VKind.Truck);
                var variants = new List<(string name, VehicleMotorParams p, bool constantVelocity)>();
                var e7 = bp; e7.EnforceClimb = false; e7.Snap = true; e7.SnapDepth = 0.3f; e7.SnapSpeedScale = 0f;
                variants.Add(("E7 설정(붙이기 깊이 0.3 고정·속도 계수 0) · 속도 7m/s 고정", e7, true));
                var e7off = e7; e7off.Snap = false; e7off.SnapDepth = 0f;
                variants.Add(("E7 설정(붙이기 끔) · 속도 7m/s 고정", e7off, true));
                variants.Add(("새 정책(기본) · Tick(가속)", bp, false));
                variants.Add(("새 정책(기본) · 속도 7m/s 고정(E7 방식)", bp, true));
                var noFallback = bp; noFallback.SnapRayFallback = false;
                variants.Add(("새 정책 · 레이 보강 끔 · 속도 7m/s 고정", noFallback, true));
                var oldPolicy = bp; oldPolicy.BaseStepMax = 1.0f; oldPolicy.StepLookAhead = 0f; oldPolicy.LedgeAssist = false; oldPolicy.SnapRayFallback = false;
                variants.Add(("옛 정책(동적 stepOffset 최대 1.0) · Tick", oldPolicy, false));
                variants.Add(("옛 정책 · 속도 7m/s 고정", oldPolicy, true));
                var fixed03 = bp; fixed03.DynamicStep = false; fixed03.FixedStepOffset = 0.3f; fixed03.LedgeAssist = false; fixed03.SnapRayFallback = false;
                variants.Add(("고정 stepOffset 0.3, 보조 없음 · 속도 7m/s 고정", fixed03, true));
                foreach (var v in variants)
                {
                    rig.Configure(v.p);
                    rig.Place(new Vector3(5f, CrestTop + 0.1f, LaneZ), 90f);
                    rig.Idle(30);
                    var lines = new StringBuilder();
                    int shown = 0, frame = 0;
                    float prevY = rig.Pos.y;
                    var log = rig.Drive(500, () =>
                    {
                        if (v.constantVelocity) rig.Motor.Drive(Vector3.right * v.p.MaxSpeed, VehicleRig.Dt);
                        else rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 90f }, VehicleRig.Dt);
                        float y = rig.Pos.y;
                        bool air = !rig.Cc.isGrounded;
                        if ((air || Mathf.Abs(y - prevY) > 0.15f) && shown < 40 && rig.Pos.x > 7f && rig.Pos.x < 24f)
                        {
                            shown++;
                            lines.AppendLine($"      f={frame} x={rig.Pos.x:0.000} y={y - CrestTop:+0.000;-0.000} Δy={y - prevY:+0.000;-0.000} 공중={air} 속도 {rig.Motor.Speed:0.00} vy {rig.Motor.VerticalVelocity:0.00} 붙이기 결과 {rig.Motor.LastSnapOutcome} flags={rig.Cc.collisionFlags} step={rig.Motor.LastStepOffset:0.00}");
                        }
                        prevY = y;
                        frame++;
                    }, l => l.End.x >= 32f);
                    sb.AppendLine($"  [{v.name}] 트럭 내려가기: 끝 x={log.End.x:0.0}, 공중 {AirFrames(log, CrestA - 3f, CrestA + CrestRun + 3f)}프레임 (최장 {LongestAir(log, CrestA - 3f, CrestA + CrestRun + 3f)}), 접지 {log.GroundedRatio() * 100f:0}%, 최대|Δy| {log.MaxDy() * 1000f:0}mm, 붙이기 {rig.Motor.SnapCount}회");
                    sb.Append(lines);
                }
            }
            finally { LogBlocks("D2 크레스트 트럭 진단 (29.05도, 7m/s)", sb); }
        }

        [UnityTest]
        public IEnumerator D3_같은_CC_를_ATV_에서_트럭으로_재설정하면_크레스트에서_뜨는가()
        {
            // E7 에서만 트럭이 크레스트에서 41프레임 떴다(642mm). E7 은 같은 CC 를 ATV → 트럭으로 재설정해 쓴다. 그 탓인지 가린다.
            var sb = new StringBuilder();
            VehicleRig extra = null;
            try
            {
                yield return BuildCrest();
                var truck = Base(VKind.Truck);
                for (int mode = 0; mode < 3; mode++)
                {
                    VehicleRig r = rig;
                    if (mode == 2) { extra = new VehicleRig(world); r = extra; }
                    if (mode == 1)
                    {
                        r.Configure(Base(VKind.Atv));
                        r.Place(new Vector3(40f, CrestTop - CrestDrop + 0.1f, LaneZ), 270f);
                        r.Idle(10);
                        r.DriveVelocity(60, Vector3.left * 5f);
                    }
                    r.Configure(truck);
                    string before = $"r={r.Cc.radius:0.000} h={r.Cc.height:0.000} center.y={r.Cc.center.y:0.000} skin={r.Cc.skinWidth:0.000} slopeLimit={r.Cc.slopeLimit:0} step={r.Cc.stepOffset:0.00}";
                    r.Place(new Vector3(5f, CrestTop + 0.1f, LaneZ), 90f);
                    r.Idle(30);
                    string after = $"r={r.Cc.radius:0.000} h={r.Cc.height:0.000} center.y={r.Cc.center.y:0.000} 위치 y={r.Go.transform.position.y - CrestTop:+0.000}";
                    var lines = new StringBuilder();
                    int shown = 0, frame = 0;
                    float prevY = r.Pos.y;
                    var log = r.Drive(400, () =>
                    {
                        r.Motor.Drive(Vector3.right * truck.MaxSpeed, VehicleRig.Dt);
                        float y = r.Pos.y;
                        bool air = !r.Cc.isGrounded;
                        if ((air || Mathf.Abs(y - prevY) > 0.15f) && shown < 12)
                        {
                            shown++;
                            lines.AppendLine($"      f={frame} x={r.Pos.x:0.000} y={y - CrestTop:+0.000;-0.000} Δy={y - prevY:+0.000;-0.000} 공중={air} vy {r.Motor.VerticalVelocity:0.00} 붙이기 결과 {r.Motor.LastSnapOutcome} flags={r.Cc.collisionFlags} step={r.Motor.LastStepOffset:0.00} cc.r={r.Cc.radius:0.000} cc.h={r.Cc.height:0.000}");
                        }
                        prevY = y;
                        frame++;
                    }, l => l.End.x >= 32f);
                    sb.AppendLine($"  [{(mode == 0 ? "이 리그 그대로(트럭만 써 봄)" : mode == 1 ? "같은 CC 를 ATV 로 달리고 트럭으로 재설정" : "새 리그(새 CC)")}] Configure 직후 {before} | Idle 뒤 {after} → 공중 {AirFrames(log, CrestA - 3f, CrestA + CrestRun + 3f)}프레임, 최대|Δy| {log.MaxDy() * 1000f:0}mm");
                    sb.Append(lines);
                }
            }
            finally
            {
                if (extra != null) extra.Dispose();
                LogBlocks("D3 CC 재설정 진단 (트럭 7m/s 고정, 크레스트)", sb);
            }
        }

        [UnityTest]
        public IEnumerator D4_E7_첫_반복을_그대로_재현하고_추적한다()
        {
            var sb = new StringBuilder();
            try
            {
                yield return BuildCrest();
                foreach (int iter in new[] { 0, 1, 2 })
                {
                    var p = Base(VKind.Truck);
                    p.EnforceClimb = false;
                    p.Snap = iter != 0;
                    p.SnapDepth = iter == 0 ? 0f : 0.3f;
                    p.SnapSpeedScale = 0f;
                    float speed = p.MaxSpeed;
                    rig.Configure(p);
                    rig.Place(new Vector3(5f, CrestTop + 0.1f, LaneZ), 90f);
                    rig.Idle(30);
                    var lines = new StringBuilder();
                    int frame = 0, shown = 0;
                    float prevY = rig.Pos.y;
                    var down = rig.Drive(600, () =>
                    {
                        rig.Motor.Drive(Vector3.right * speed, VehicleRig.Dt);
                        float y = rig.Pos.y;
                        if ((!rig.Cc.isGrounded || Mathf.Abs(y - prevY) > 0.15f) && shown < 14)
                        {
                            shown++;
                            lines.AppendLine($"      f={frame} x={rig.Pos.x:0.000} y={y - CrestTop:+0.000;-0.000} Δy={y - prevY:+0.000;-0.000} 접지={rig.Cc.isGrounded} vy {rig.Motor.VerticalVelocity:0.00} 붙이기 {rig.Motor.LastSnapOutcome} flags={rig.Cc.collisionFlags} 법선y {rig.Motor.GroundNormal.y:0.00} 보조 {rig.Motor.AssistAttempts}/{rig.Motor.AssistAccepted}");
                        }
                        prevY = y;
                        frame++;
                    }, l => l.End.x >= 32f);
                    sb.AppendLine($"  [E7 첫 반복 재현 #{iter} 붙이기 {(p.Snap ? "0.3" : "끔")}] 공중 {AirFrames(down, CrestA - 3f, CrestA + CrestRun + 3f)}프레임, 최대|Δy| {down.MaxDy() * 1000f:0}mm, 프레임 {down.Frames}, 끝 x={down.End.x:0.0}, 붙이기 {rig.Motor.SnapCount}회");
                    sb.Append(lines);
                }
            }
            finally { LogBlocks("D4 E7 재현 (트럭 7m/s 고정, 크레스트)", sb); }
        }

        // ═══ E1c: 경사 위에 정확히 얹고 입력 없이 중력만 (E1 의 "서 있기" 는 놓을 때 경사에 파묻혀 밀려나는 값이 섞였다) ═══

        [UnityTest]
        public IEnumerator E1c_경사_위에서_중력만_받으면_미끄러지는가()
        {
            var sb = new StringBuilder();
            try
            {
                var rows = new Dictionary<string, StringBuilder>();
                foreach (float angle in new[] { 20f, 29f, 35f, 40f, 42f, 45f, 50f, 55f, 60f })
                {
                    yield return BuildSlope(angle);
                    float cos = Mathf.Cos(angle * Mathf.Deg2Rad);
                    foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                    {
                        var bp = Base(kind);
                        var configs = new List<(string name, VehicleMotorParams p)>
                        {
                            ($"{Name(kind)} 순정 step=0.30 slopeLimit=40", PlainCfg(kind, 0.3f, 40f)),
                            ($"{Name(kind)} 순정 step=1.00 slopeLimit=40", PlainCfg(kind, 1.0f, 40f)),
                            ($"{Name(kind)} 전체 모터(slopeLimit {bp.SlopeLimitDeg:0})", bp),
                        };
                        foreach (var c in configs)
                        {
                            rig.Configure(c.p);
                            float xs = SlopeX + 8f;
                            float yS = rig.GroundY(xs, LaneZ, -3f);
                            float rho = bp.Radius + bp.SkinWidth;
                            // 구형 바닥이 경사면에 닿는 높이: 중심이 면에서 법선 방향으로 ρ → 세로로는 ρ/cosθ. 발(transform) = 중심 - r.
                            float footY = yS + rho / cos - bp.Radius + 0.03f;
                            rig.Place(new Vector3(xs, footY, LaneZ), 90f);
                            var log = rig.Idle(180);
                            Vector3 p20 = log.Pos[19], p180 = log.End;
                            if (!rows.TryGetValue(c.name, out var row)) rows[c.name] = row = new StringBuilder();
                            row.Append($" {angle:0}:{p180.x - p20.x:+0.00;-0.00}/{p180.y - p20.y:+0.00;-0.00}/{log.GroundedRatio() * 100f:0}");
                        }
                    }
                }
                sb.AppendLine("경사면에 닿게 얹은 뒤(발 높이 = 면 + ρ/cosθ - r + 3cm) 입력 없이 180프레임. 칸 = 각도:dx(m)/dy(m)/접지% — 20~180번째 프레임 사이의 변위(앞 20프레임은 안착). dx<0 이면 뒤로 흘러내림.");
                foreach (var kv in rows) sb.AppendLine($"[{kv.Key}]{kv.Value}");
            }
            finally { LogBlocks("E1c 경사 위에서 중력만 (미끄러짐)", sb); }
        }

        // ═══ D5: P4 의 35도 굴 "시선 고정" 올라오기가 왜 서는가 ═══

        [UnityTest]
        public IEnumerator D5_35도_굴_시선_고정_올라오기가_서는_이유()
        {
            var sb = new StringBuilder();
            try
            {
                const float x0 = 18f, length = 26f, z = 38f;   // P4 와 같은 굴 (35도는 세 번째 줄 z=38)
                yield return BuildSlopeTunnel(x0, z, 35f, length, 1.6f, 0.8f);
                float endX = SlopeTunnelEndX;
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                foreach (var variant in new[] { "감속 문턱 1.0(이전 기본)", "감속 문턱 0.5", "감속 문턱 0.25(현재 기본, 정면 충돌만)", "옆 접촉 감속 끔", "감속 문턱 1.0 + 턱 보조 끔" })
                {
                    var p = Base(kind);
                    switch (variant)
                    {
                        case "감속 문턱 1.0(이전 기본)": p.SideDampMaxAlongFraction = 1f; break;
                        case "감속 문턱 0.5": p.SideDampMaxAlongFraction = 0.5f; break;
                        case "감속 문턱 0.25(현재 기본, 정면 충돌만)": p.SideDampMaxAlongFraction = 0.25f; break;
                        case "옆 접촉 감속 끔": p.SideDamping = false; break;
                        case "감속 문턱 1.0 + 턱 보조 끔": p.SideDampMaxAlongFraction = 1f; p.LedgeAssist = false; break;
                    }
                    rig.Configure(p);
                    rig.Place(new Vector3(x0 - 3f, 0.1f, z), 90f);
                    rig.Idle(30);
                    rig.Drive(1500, () => rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 90f }, VehicleRig.Dt), l => l.End.x >= endX - 2f);
                    // 굴 막다른 끝에서 몸을 돌리는 4초 (P4 와 같다) — 이 동안에도 올라올 수 있어서 위치를 따로 적는다
                    var turn = rig.Drive(240, () => rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 270f }, VehicleRig.Dt));
                    int frame = 0;
                    var up = rig.Drive(2400, () =>
                    {
                        rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 270f }, VehicleRig.Dt);
                        frame++;
                    }, l => l.End.x <= x0 - 2f);
                    bool outAgain = up.End.x <= x0 - 2f;
                    sb.AppendLine($"  [{Name(kind)} / {variant}] 돌리는 4초 끝 x={turn.End.x:0.0} → 올라오기 {(outAgain ? "지상 도달" : "정지")} x={up.End.x:0.00} y={up.End.y:0.00} z={up.End.z:0.00} (올라오기 루프 {frame}프레임, 끼임 플래그 {rig.Motor.Blocked})");
                    if (!outAgain) sb.Append(DumpStuck(rig, frame));
                }
            }
            finally { LogBlocks("D5 35도 굴 시선 고정 올라오기 진단", sb); }
        }

        // ═══ D6: 감속 문턱을 0.25 로 내린 뒤 P2 의 한 칸(ATV · 격자식 0.9 m · 공백 0.3 m)이 턱 면 중턱에서 멎었다 — 추적 ═══

        [UnityTest]
        public IEnumerator D6_ATV_격자식_0점9m_턱_공백_0점3m_중턱에서_멎는_이유()
        {
            var sb = new StringBuilder();
            try
            {
                yield return BuildLedge(0.9f, true);
                foreach (float frac in new[] { 1.0f, 0.5f, 0.25f })
                {
                    var p = Base(VKind.Atv);
                    p.SideDampMaxAlongFraction = frac;
                    rig.Configure(p);
                    float rho = p.Radius + p.SkinWidth;
                    rig.Place(new Vector3(LedgeX - rho - 0.3f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(30);
                    var m = rig.Motor;
                    var lines = new StringBuilder();
                    int f = 0;
                    var log = rig.Drive(300, () =>
                    {
                        m.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 90f }, VehicleRig.Dt);
                        f++;
                        if (f <= 60 && f % 2 == 0 || f % 40 == 0)
                            lines.AppendLine($"      f={f} x={rig.Pos.x:0.000} y={rig.Pos.y - F0:+0.000;-0.000} 속도 {m.Speed:0.00} 달성 {m.LastAchievedSpeed:0.00} flags={rig.Cc.collisionFlags} step={m.LastStepOffset:0.00} 보조 {m.AssistAttempts}/{m.AssistAccepted} 윗면없음 {m.AssistRejectedNoTop} 높이 {m.AssistRejectedHeight} 착지 {m.AssistRejectedLanding} 무진전 {m.AssistRejectedNoProgress} 머리 {m.AssistNoHeadroom} 윗면높이 {m.LastLedgeProbe:0.00} Blocked={m.Blocked} 지면법선y {m.GroundNormal.y:0.00}");
                    });
                    sb.AppendLine($"  [감속 문턱 {frac}] 끝 x-턱 {log.End.x - LedgeX:+0.00;-0.00} y {log.End.y - F0:+0.00}");
                    sb.Append(lines);
                }
            }
            finally { LogBlocks("D6 ATV 격자식 0.9m 턱 공백 0.3m 추적", sb); }
        }

        static string DumpStuck(VehicleRig rig, int frame)
        {
            var m = rig.Motor;
            var sb = new StringBuilder();
            Vector3 pos = rig.Pos;
            Vector3 fwd = Quaternion.Euler(0f, m.HeadingDeg, 0f) * Vector3.forward;
            sb.AppendLine($"      끝 상태 f={frame} pos=({pos.x:0.000},{pos.y:0.000},{pos.z:0.000}) heading={m.HeadingDeg:0.0} 속도 {m.Speed:0.00} 달성 {m.LastAchievedSpeed:0.00} flags={rig.Cc.collisionFlags} step={m.LastStepOffset:0.00} 천장여유 {m.LastCeilingRoom:0.00} 지면법선 {m.GroundNormal.x:0.00},{m.GroundNormal.y:0.00},{m.GroundNormal.z:0.00}");
            sb.AppendLine($"      마지막 옆면 접촉: 법선 ({m.LastSideNormal.x:0.00},{m.LastSideNormal.y:0.00},{m.LastSideNormal.z:0.00}) 점 ({m.LastSidePoint.x:0.00},{m.LastSidePoint.y:0.00},{m.LastSidePoint.z:0.00}) {m.LastSideName}, 발 기준 높이 {m.LastSidePoint.y - pos.y:0.00} 중심선과의 수평거리 {new Vector2(m.LastSidePoint.x - pos.x, m.LastSidePoint.z - pos.z).magnitude:0.00} 앞방향 성분 {Vector3.Dot(m.LastSidePoint - pos, fwd):0.00}");
            foreach (float h in new[] { 0.1f, 0.4f, 0.8f, 1.2f, 1.6f })
            {
                var o = pos + Vector3.up * h;
                bool hf = Physics.Raycast(o, fwd, out var hitF, 3f, ~0, QueryTriggerInteraction.Ignore);
                bool hl = Physics.Raycast(o, Vector3.Cross(Vector3.up, fwd), out var hitL, 3f, ~0, QueryTriggerInteraction.Ignore);
                bool hr = Physics.Raycast(o, -Vector3.Cross(Vector3.up, fwd), out var hitR, 3f, ~0, QueryTriggerInteraction.Ignore);
                sb.AppendLine($"        높이 +{h:0.0}: 앞 {(hf ? hitF.distance.ToString("0.00") + $"(n.y {hitF.normal.y:0.00})" : "없음")} / 좌 {(hl ? hitL.distance.ToString("0.00") : "없음")} / 우 {(hr ? hitR.distance.ToString("0.00") : "없음")}");
            }
            for (float s = 0.5f; s <= 2.0f; s += 0.5f)
            {
                var o = pos + fwd * s + Vector3.up * 2.5f;
                bool hd = Physics.Raycast(o, Vector3.down, out var hitD, 6f, ~0, QueryTriggerInteraction.Ignore);
                sb.AppendLine($"        앞 {s:0.0}m 의 바닥 y(발 기준) {(hd ? (hitD.point.y - pos.y).ToString("+0.00;-0.00") + $" n.y {hitD.normal.y:0.00}" : "없음")}");
            }
            return sb.ToString();
        }

        // ═══ E10: 차량끼리 (두 CC 가 서로 막는 기본 상태) ═══

        [UnityTest]
        public IEnumerator E10_차량끼리_부딪힐_때_밀리거나_올라타는가()
        {
            // D3 에서 우연히 본 현상: 같은 월드에 남아 있던 다른 차량 CC 에 부딪힌 차가 2m 가까이 올라갔다. 설계는 "차량끼리 막는다"(레이어 행렬 10-10 켬) 이므로 실제 거동을 잰다.
            // 변형 A: 두 CC 가 같은 레이어에서 서로 막는 기본 상태. 변형 B: 차량 레이어 쌍을 행렬에서 끄고(IgnoreLayerCollision) 모터의 원-원 밀어내기(Others)로 막는다.
            var sb = new StringBuilder();
            var parkedList = new List<VehicleRig>();
            const int parkedLayer = ProbeLayerB;
            try
            {
                yield return BuildFlat();
                foreach (bool pushOut in new[] { false, true })
                foreach (var parkedKind in new[] { VKind.Truck, VKind.Atv })
                foreach (var moverKind in new[] { VKind.Atv, VKind.Truck })
                foreach (float approach in new[] { 1.0f, 0.0f })   // 1 = 가속해서 최대 속도로, 0 = 바로 앞에서 출발
                {
                    var other = new VehicleRig(world);
                    parkedList.Add(other);
                    rig.Go.layer = ProbeLayerA;
                    other.Go.layer = pushOut ? parkedLayer : ProbeLayerA;
                    Physics.IgnoreLayerCollision(ProbeLayerA, parkedLayer, pushOut);
                    other.Configure(Base(parkedKind));
                    other.Place(new Vector3(30f, F0 + 0.1f, LaneZ), 90f);
                    other.Idle(20);
                    Vector3 parkedStart = other.Pos;
                    float rhoP = Base(parkedKind).Radius + Base(parkedKind).SkinWidth, rhoM = Base(moverKind).Radius + Base(moverKind).SkinWidth;
                    float startX = approach > 0.5f ? 15f : 30f - rhoP - rhoM - 0.3f;
                    rig.Configure(Base(moverKind));
                    if (pushOut) rig.Motor.Others = new[] { other.Motor };
                    rig.Place(new Vector3(startX, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(20);
                    var log = rig.DriveInput(300, Vector2.up, 90f);
                    sb.AppendLine($"  [{(pushOut ? "B 레이어 분리 + 원-원 밀어내기" : "A CC↔CC 충돌(기본)")}] 주차 {Name(parkedKind)} (x=30) ← 돌진 {Name(moverKind)} ({(approach > 0.5f ? "15m 가속" : "0.3m 앞")}): 돌진 차 끝 x={log.End.x:0.00} y={log.End.y - F0:+0.00} (최고 y {log.MaxY() - F0:+0.00}), 두 차 중심 거리 {Mathf.Abs(30f - log.End.x):0.00} (발자국 r+skin 합 {rhoP + rhoM:0.00}, CC 반지름 합 {Base(parkedKind).Radius + Base(moverKind).Radius:0.00}); 주차 차는 x {other.Pos.x - parkedStart.x:+0.000;-0.000} y {other.Pos.y - parkedStart.y:+0.000;-0.000} 움직임, 밀어내기 {rig.Motor.ObstaclePushes}회 미해결 {rig.Motor.ObstacleUnresolved}");
                    other.Dispose();
                    yield return null;
                }
            }
            finally
            {
                Physics.IgnoreLayerCollision(ProbeLayerA, parkedLayer, false);
                foreach (var o in parkedList) o.Dispose();
                LogBlocks("E10 차량끼리 충돌 (정지한 차에 박기)", sb);
            }
        }

        // ═══ E3: 굴 폭 ═══

        [UnityTest]
        public IEnumerator E3_굴_폭_통과와_정지()
        {
            var sb = new StringBuilder();
            try
            {
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var bp = Base(kind);
                    float e = bp.EffectiveWidth, h = bp.EffectiveHeight;
                    sb.AppendLine($"[{Name(kind)}] 유효 폭 E={e:0.00} 유효 높이 {h:0.00} (원형 굴을 지나려면 지름 ≥ 유효 높이 {h:0.00} 가 필요 — 직립 캡슐의 단면 외접원)");
                    foreach (float delta in new[] { -0.2f, -0.05f, 0.1f, 0.3f })
                    {
                        float dTarget = e + delta;
                        yield return BuildStraightTunnel(dTarget);
                        foreach (var mode in new[] { "순정(step 0.3)", "전체 모터" })
                        {
                            var p = mode.StartsWith("순정") ? MatchCfg(kind, 0.3f, 40f) : Base(kind);
                            rig.Configure(p);
                            rig.Place(new Vector3(4.5f, F0 + 0.1f, LaneZ), 90f);
                            rig.Idle(20);
                            var log = rig.DriveVelocity(900, Vector3.right * 4f, l => l.End.x >= 44f);
                            bool pass = log.End.x >= 44f;
                            int stuck = log.StuckFrames(Vector3.right, 4f);
                            sb.AppendLine($"  E{delta:+0.00;-0.00} 목표 {dTarget:0.00} → 실측 폭 {TunW:0.00} / 높이 {TunH:0.00} (구 반지름 {TunR:0.000}), {mode}: " +
                                          $"{(pass ? "통과" : "정지")} 끝 x={log.End.x:0.0} y={log.End.y:0.00} ({log.Frames}프레임), 끼임 {stuck}, 접지 {log.GroundedRatio() * 100f:0}%");
                        }
                    }
                }

                // 곡괭이 한 줄 굴(r=0.8, 지름 ≈1.44)·드릴 한 줄 굴(r=1.6, 지름 ≈3.0) — 설계 가정 검증
                foreach (var spec in new[] { ("곡괭이 r=0.8", 0.8f), ("드릴 r=1.6", 1.6f) })
                {
                    rig.SetSdfXYZ(TunMin, TunMax, TunnelHostSd);
                    float yc = F0 + spec.Item2 * 0.97f;
                    rig.CarveLine(new Vector3(6f, yc, LaneZ), new Vector3(58f, yc, LaneZ), spec.Item2, 0.8f);
                    yield return Settle();
                    MeasureTunnel(yc, out float w, out float h);
                    sb.AppendLine($"[{spec.Item1} 한 줄 굴] 실측 폭 {w:0.00} / 높이 {h:0.00}");
                    foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                    {
                        rig.Configure(Base(kind));
                        rig.Place(new Vector3(4.5f, F0 + 0.1f, LaneZ), 90f);
                        rig.Idle(20);
                        var log = rig.DriveVelocity(900, Vector3.right * 4f, l => l.End.x >= 44f);
                        sb.AppendLine($"  {Name(kind)} (E={Base(kind).EffectiveWidth:0.00}/H={Base(kind).EffectiveHeight:0.00}): {(log.End.x >= 44f ? "통과" : "정지")} 끝 x={log.End.x:0.0} y={log.End.y:0.00}, 끼임 {log.StuckFrames(Vector3.right, 4f)}");
                    }
                }
            }
            finally { LogBlocks("E3 굴 폭 (곧은 굴, 레이 실측 단면)", sb); }
        }

        [UnityTest]
        public IEnumerator E3b_드릴_경사_굴_25_30_35도_ATV와_트럭()
        {
            var sb = new StringBuilder();
            try
            {
                float z = 10f;
                foreach (float angle in new[] { 25f, 30f, 35f })
                {
                    const float x0 = 18f, length = 26f;
                    yield return BuildSlopeTunnel(x0, z, angle, length, 1.6f, 0.8f);
                    float endX = SlopeTunnelEndX;
                    foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                    foreach (var mode in new[] { "전체 모터", "맞춤 step0.3" })
                    {
                        var p = mode == "전체 모터" ? Base(kind) : MatchCfg(kind, 0.3f, 40f);
                        rig.Configure(p);
                        rig.Place(new Vector3(x0 - 3f, 0.1f, z), 90f);
                        rig.Idle(30);
                        var down = rig.DriveVelocity(1500, Vector3.right * 4f, l => l.End.x >= endX - 2f);
                        bool reached = down.End.x >= endX - 2f;
                        rig.Motor.Teleport(down.End + Vector3.up * 0.02f, 270f);
                        var up = rig.DriveVelocity(2400, Vector3.left * 4f, l => l.End.x <= x0 - 2f);
                        bool outAgain = up.End.x <= x0 - 2f;
                        sb.AppendLine($"  {angle:0}도 {Name(kind)} {mode}: 내려가기 {(reached ? "도달" : "정지")} x={down.End.x:0.0} y={down.End.y:0.0} 접지 {down.GroundedRatio() * 100f:0}% 끼임 {down.StuckFrames(Vector3.right, 4f)} | " +
                                      $"올라오기 {(outAgain ? "지상 도달" : "정지")} x={up.End.x:0.0} y={up.End.y:0.0} 접지 {up.GroundedRatio() * 100f:0}% 끼임 {up.StuckFrames(Vector3.left, 4f)}");
                    }
                    z += 14f;
                }
            }
            finally { LogBlocks("E3b 드릴 구 경사 굴 (r=1.6 줄, 굴 단면 ≈3.0)", sb); }
        }

        // ═══ E4: 재메쉬 중 주행 ═══

        [UnityTest]
        public IEnumerator E4_매_프레임_재메쉬_중_주행()
        {
            var sb = new StringBuilder();
            try
            {
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                foreach (int variant in new[] { 0, 1, 2 })
                {
                    yield return BuildFlat();
                    var p = Base(kind);
                    rig.Configure(p);
                    rig.Place(new Vector3(8f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(40);
                    float speed = p.MaxSpeed;
                    double colliderMs = 0, meshMs = 0; int rebuilt = 0;
                    var log = rig.Drive(300, () =>
                    {
                        if (variant >= 1)
                        {
                            Vector3 pos = rig.Pos;
                            world.MarkDirtyRange(WorldSettings.SampleIndexOf(pos.x - 3f), WorldSettings.SampleIndexOfY(F0 - 2f), WorldSettings.SampleIndexOf(pos.z - 3f),
                                                 WorldSettings.SampleIndexOf(pos.x + 3f), WorldSettings.SampleIndexOfY(F0 + 3f), WorldSettings.SampleIndexOf(pos.z + 3f));
                            if (variant == 2) rig.Carve(new Vector3(pos.x, F0, 36f), 0.8f);
                            world.FlushDirtyChunks();
                            Physics.SyncTransforms();
                            colliderMs += world.LastFlushColliderMs; meshMs += world.LastFlushMeshMs; rebuilt += world.LastRebuiltChunkCount;
                        }
                        rig.Motor.Drive(Vector3.right * speed, VehicleRig.Dt);
                    });
                    string label = variant == 0 ? "대조(재메쉬 없음)" : variant == 1 ? "매 프레임 Dirty+Flush(모양 그대로)" : "매 프레임 Dirty+Flush+옆 구멍 파기";
                    sb.AppendLine($"  {Name(kind)} {label}: 진행 {log.End.x - 8f:0.0}m / 기대 {speed * 300f * VehicleRig.Dt:0.0}m, 프레임 최대 |Δy| {log.MaxDy() * 1000f:0.0}mm, y {log.MinY() - F0:+0.000;-0.000}~{log.MaxY() - F0:+0.000;-0.000}, " +
                                  $"접지 {log.GroundedRatio() * 100f:0.0}%, 끼임 {log.StuckFrames(Vector3.right, speed)}, 프레임당 재빌드 청크 {rebuilt / 300f:0.0}개 (콜라이더 {colliderMs / 300:0.00}ms + 메쉬 {meshMs / 300:0.00}ms)");
                }
            }
            finally { LogBlocks("E4 매 프레임 재메쉬 중 주행 (전체 모터, 최대 속도)", sb); }
        }

        // ═══ E5: 채움 직후 겹침 복구 ═══

        [UnityTest]
        public IEnumerator E5_차량_발밑이_솟아오를_때_겹침_복구()
        {
            var sb = new StringBuilder();
            try
            {
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                foreach (bool recovery in new[] { true, false })
                foreach (float h in new[] { 0.1f, 0.3f, 0.6f, 1.0f, 2.0f, 3.5f })
                {
                    float hh = h;
                    rig.SetSdfXYZ(RegionMin, RegionMax, (x, y, z) => y - F0);
                    yield return Settle();
                    var p = Base(kind);
                    rig.Configure(p);
                    rig.Cc.enableOverlapRecovery = recovery;
                    rig.Place(new Vector3(30f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(30);
                    float y0 = rig.Pos.y;

                    rig.SetSdfXYZ(RegionMin, RegionMax, (x, y, z) => y - (F0 + ((x >= 22f && x <= 38f && z >= 26f && z <= 38f) ? hh : 0f)));
                    yield return Settle();
                    var log = rig.Idle(90);
                    float Y(int f) => log.Pos[Mathf.Min(f, log.Frames - 1)].y - F0;
                    float end = log.End.y - F0;
                    string verdict = end >= hh - 0.15f ? "위로 밀려 올라섬" : (end > -1f ? "고체 속에 박힘(껍질 아래)" : "껍질을 뚫고 추락");
                    sb.AppendLine($"  {Name(kind)} enableOverlapRecovery={recovery} 솟은 높이 {h:0.0}m: 발 y(바닥 기준) {y0 - F0:+0.00}→1f {Y(0):+0.00;-0.00} / 5f {Y(4):+0.00;-0.00} / 20f {Y(19):+0.00;-0.00} / 90f {Y(89):+0.00;-0.00} → {verdict} (기대 {hh:0.0}), 수평 이동 {Mathf.Abs(log.End.x - 30f):0.00}m, 접지 {log.GroundedRatio() * 100f:0}%");
                }
            }
            finally
            {
                // 이 설정은 세션 전역처럼 동작한다 — 끈 채 두면 뒤따르는 테스트의 새 차량이 지형 껍질을 뚫고 떨어진다 (3d 실측).
                rig.Cc.enableOverlapRecovery = true;
                LogBlocks("E5 채움 직후 겹침 복구", sb);
            }
        }

        // ═══ E6: 천장 높이 ═══

        [UnityTest]
        public IEnumerator E6_천장_높이와_stepOffset()
        {
            var sb = new StringBuilder();
            const float lintelX = 14f;
            try
            {
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var bp = Base(kind);
                    float eh = bp.EffectiveHeight;
                    sb.AppendLine($"[{Name(kind)}] 유효 높이 {eh:0.00}");
                    foreach (bool lintel in new[] { true, false })
                    foreach (float extra in new[] { 0.05f, 0.3f, 1.0f })
                    {
                        float hc = eh + extra;
                        float lx = lintel ? lintelX : -100f;
                        rig.SetSdfXY(RegionMin, RegionMax, (x, y) => Mathf.Min(y - F0, Mathf.Min(F0 + 12f - y, Mathf.Max(F0 + hc - y, lx - x))));
                        yield return Settle();
                        foreach (var mode in new[] { "고정0.05", "고정0.3", "고정1.0", "동적", "동적+앞보기" })
                        {
                            VehicleMotorParams p = MatchCfg(kind, 0.05f, 40f);
                            switch (mode)
                            {
                                case "고정0.05": p.FixedStepOffset = 0.05f; break;
                                case "고정0.3": p.FixedStepOffset = 0.3f; break;
                                case "고정1.0": p.FixedStepOffset = 1.0f; break;
                                case "동적": p.DynamicStep = true; break;
                                default: p.DynamicStep = true; p.StepLookAhead = bp.Radius + 1.0f; break;
                            }
                            rig.Configure(p);
                            rig.Place(new Vector3(lintel ? 6f : 16f, F0 + 0.1f, LaneZ), 90f);
                            rig.Idle(30);
                            float speed = 0.6f * bp.MaxSpeed;
                            var log = rig.DriveVelocity(150, Vector3.right * speed);
                            log.LongestAboveRun(out int above);
                            float expected = speed * 150f * VehicleRig.Dt;
                            sb.AppendLine($"  {(lintel ? "문턱(x=14 에서 천장이 내려옴)" : "처음부터 낮은 천장")} 여유 +{extra:0.00} {mode}: 진행 {log.Along(Vector3.right):0.0}/{expected:0.0}m, 천장 접촉 프레임 {above}, 끼임 {log.StuckFrames(Vector3.right, speed)}, y {log.End.y - F0:+0.00}, 마지막 stepOffset {rig.Motor.LastStepOffset:0.00}");
                        }
                    }
                }
            }
            finally { LogBlocks("E6 천장 높이 x stepOffset (평평한 천장)", sb); }
        }

        // ═══ E7: 크레스트 ═══

        [UnityTest]
        public IEnumerator E7_크레스트에서_접지_붙이기_깊이()
        {
            var sb = new StringBuilder();
            try
            {
                yield return BuildCrest();
                float tan = CrestDrop / CrestRun;
                sb.AppendLine($"입구 경사로와 같은 {Mathf.Atan(tan) * Mathf.Rad2Deg:0.00}도, 윗꼭지 x={CrestA}, 아랫꼭지 x={CrestA + CrestRun}. 방향: 내려가기(+x, 윗꼭지→아랫꼭지) / 올라가기(-x, 아랫꼭지→윗꼭지). 공중 = 꼭지 ±3m 안에서 접지 끊긴 프레임.");
                int shownTraces = 0;
                foreach (bool oldPolicy in new[] { false, true })
                foreach (var kind in new[] { VKind.Truck, VKind.Atv })   // 트럭을 먼저: 1차 측정에서 ATV 다음 트럭만 크레스트에서 떴다(같은 CC 재설정 탓인지 순서 바꿔 확인)
                foreach (float scale in new[] { 1.0f, 0.5f })
                foreach (float snap in new[] { 0f, 0.1f, 0.2f, 0.3f, 0.5f, 1.0f })
                {
                    var p = Base(kind);
                    p.EnforceClimb = false;
                    p.Snap = snap > 0f;
                    p.SnapDepth = snap;
                    p.SnapSpeedScale = 0f;   // 깊이를 고정해서 잰다
                    if (oldPolicy) { p.BaseStepMax = 1.0f; p.StepLookAhead = 0f; p.LedgeAssist = false; }   // 1차 측정 때의 정책: 동적 stepOffset 최대 1.0
                    float speed = p.MaxSpeed * scale;
                    rig.Configure(p);

                    rig.Place(new Vector3(5f, CrestTop + 0.1f, LaneZ), 90f);
                    var idleLog = rig.Idle(30);
                    var anomaly = new StringBuilder();
                    int fr = 0, shownE7 = 0;
                    float prevYE7 = rig.Pos.y;
                    var down = rig.Drive(600, () =>
                    {
                        rig.Motor.Drive(Vector3.right * speed, VehicleRig.Dt);
                        float yy = rig.Pos.y;
                        if ((!rig.Cc.isGrounded || Mathf.Abs(yy - prevYE7) > 0.15f) && shownE7 < 8)
                        {
                            shownE7++;
                            anomaly.AppendLine($"        f={fr} x={rig.Pos.x:0.000} y={yy - CrestTop:+0.000;-0.000} Δy={yy - prevYE7:+0.000;-0.000} 접지={rig.Cc.isGrounded} vy {rig.Motor.VerticalVelocity:0.00} 붙이기 {rig.Motor.LastSnapOutcome} flags={rig.Cc.collisionFlags}");
                        }
                        prevYE7 = yy;
                        fr++;
                    }, l => l.End.x >= 32f);
                    int dAir = AirFrames(down, CrestA - 3f, CrestA + CrestRun + 3f);
                    int dRun = LongestAir(down, CrestA - 3f, CrestA + CrestRun + 3f);
                    if (dAir > 3 && shownTraces++ < 2)
                        sb.AppendLine($"      (진단) 시작 직전 Idle 30프레임 y {idleLog.Pos[0].y - CrestTop:+0.000}→{idleLog.End.y - CrestTop:+0.000}, 시작 위치 x={down.Start.x:0.00} y={down.Start.y - CrestTop:+0.000}; 공중 {dAir}프레임 추적:\n{anomaly}");

                    rig.Place(new Vector3(36f, CrestTop - CrestDrop + 0.1f, LaneZ), 270f);
                    rig.Idle(30);
                    var up = rig.DriveVelocity(900, Vector3.left * speed, l => l.End.x <= 6f);
                    int uAir = AirFrames(up, CrestA - 3f, CrestA + CrestRun + 3f);
                    int uRun = LongestAir(up, CrestA - 3f, CrestA + CrestRun + 3f);

                    sb.AppendLine($"  [{(oldPolicy ? "옛 정책(stepOffset 최대 1.0)" : "새 정책(stepOffset 최대 0.3 + 턱 보조)")}] {Name(kind)} {speed:0.0}m/s 붙이기 {(snap > 0f ? snap.ToString("0.0") : "끔")}m: 내려가기 공중 {dAir}프레임(최장 {dRun}) 접지 {down.GroundedRatio() * 100f:0}% 최대|Δy| {down.MaxDy() * 1000f:0}mm 도착 {(down.End.x >= 32f ? "O" : "X")} 붙이기 {rig.Motor.SnapCount}회누적 | " +
                                  $"올라가기 공중 {uAir}프레임(최장 {uRun}) 접지 {up.GroundedRatio() * 100f:0}% 최대|Δy| {up.MaxDy() * 1000f:0}mm 도착 {(up.End.x <= 6f ? "O" : "X")} 끼임 {up.StuckFrames(Vector3.left, speed)}");
                }
            }
            finally { LogBlocks("E7 크레스트(29.05도) x 접지 붙이기 깊이", sb); }
        }

        // ═══ E8: 이음매 (경량 월드: 지표 → 경계 케이지 윗면) ═══

        [UnityTest]
        public IEnumerator E8_지표에서_경계_케이지_윗면으로_달릴_때()
        {
            var sb = new StringBuilder();
            try
            {
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var p = Base(kind);
                    rig.Configure(p);
                    // 지표 위 (x 50 → 65.5): 천연 지표(y=0) → x=64~65 에서 케이지 XMax 윗면(y=0) → 그 너머는 허공
                    rig.Place(new Vector3(48f, 0.1f, 20f), 90f);
                    rig.Idle(30);
                    var log = rig.DriveVelocity(300, Vector3.right * p.MaxSpeed, l => l.End.x >= 65.2f);
                    sb.AppendLine($"  {Name(kind)} {p.MaxSpeed:0}m/s 지표→케이지 윗면: 끝 x={log.End.x:0.00} y={log.End.y:0.00}; x 50~64.8 구간 최대|Δy| {MaxDyIn(log, 50f, 64.8f) * 1000f:0.0}mm, 접지 끊긴 프레임 {AirFrames(log, 50f, 64.8f)}; " +
                                  $"x 63~65 구간 y {RangeY(log, 63f, 65f)}");
                }
                // 지표 → 같은 높이 평지 (이음매 없는 대조): 같은 속도로 x 20 → 40
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var p = Base(kind);
                    rig.Configure(p);
                    rig.Place(new Vector3(20f, 0.1f, 20f), 90f);
                    rig.Idle(30);
                    var log = rig.DriveVelocity(150, Vector3.right * p.MaxSpeed);
                    sb.AppendLine($"  [대조] {Name(kind)} 천연 지표만 (x 20→40): 최대|Δy| {log.MaxDy() * 1000f:0.0}mm, 접지 {log.GroundedRatio() * 100f:0}%");
                }
            }
            finally { LogBlocks("E8 이음매 (경량 월드: 천연 지표 / 경계 케이지 윗면)", sb); }
            yield return null;
        }

        static string RangeY(RunLog log, float xMin, float xMax)
        {
            float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
            for (int i = 0; i < log.Frames; i++)
            {
                float x = log.Pos[i].x;
                if (x < xMin || x > xMax) continue;
                lo = Mathf.Min(lo, log.Pos[i].y); hi = Mathf.Max(hi, log.Pos[i].y);
            }
            return float.IsPositiveInfinity(lo) ? "없음" : $"{lo:0.000}~{hi:0.000}";
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════════════════════
    // 프로토타입 모터가 목표를 만족하는지 증명 (Tick = 조향 포함 전체 경로)
    // ═══════════════════════════════════════════════════════════════════════════════════════════

    public class VehicleMotorTurnTests
    {
        [TestCase(VehicleKind.Atv, 78)]
        [TestCase(VehicleKind.SmallTruck, 147)]
        [TestCase(VehicleKind.LargeTruck, 170)]
        public void 조향_각속도는_부드럽게_바뀌고_정지_출발_반바퀴는_늦어지지_않는다(VehicleKind kind, int baselineFrames)
        {
            const float dt = VehicleRig.Dt;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = Vector3.down * 0.5f;
            floor.transform.localScale = new Vector3(240f, 1f, 240f);
            var body = new GameObject("Turn probe");
            try
            {
                var motor = new VehicleMotor(body.AddComponent<CharacterController>(), VehicleMotorParams.For(kind));
                float skin = VehicleSpec.SkinWidth(kind);
                float max = VehicleSpec.TurnRate(kind);
                float acceleration = VehicleSpec.TurnAcceleration(kind);
                float deceleration = VehicleSpec.TurnDeceleration(kind);
                Physics.SyncTransforms();
                motor.Teleport(Vector3.up * skin, 0f);
                var input = new VehicleInput { Move = Vector2.up };
                for (int f = 0; f < 360; f++) motor.Tick(input, dt);
                Assert.AreEqual(0f, motor.HeadingDeg, 0.01f, "W만으로는 차체 방향이 바뀌지 않는다");

                motor.Teleport(Vector3.up * skin, 0f);
                input.Move = new Vector2(1f, 1f);
                int frames = 0;
                float turned = 0f, rate = 0f, first = 0f, peak = 0f, peakAccel = 0f;
                for (; frames <= baselineFrames && turned < 179.999f; frames++)
                {
                    float heading = motor.HeadingDeg;
                    motor.Tick(input, dt);
                    float delta = Mathf.DeltaAngle(heading, motor.HeadingDeg);
                    turned += delta;
                    float nextRate = delta / dt;
                    if (frames == 0) first = nextRate;
                    peak = Mathf.Max(peak, nextRate);
                    peakAccel = Mathf.Max(peakAccel, (nextRate - rate) / dt);
                    rate = nextRate;
                }
                Assert.That(first, Is.GreaterThan(0f).And.LessThan(max * 0.25f));
                Assert.That(peak, Is.EqualTo(max).Within(0.1f));
                Assert.That(peakAccel, Is.EqualTo(acceleration).Within(0.3f));
                Assert.That(turned, Is.GreaterThanOrEqualTo(179.999f));
                Assert.That(frames, Is.LessThanOrEqualTo(baselineFrames));

                input.Move = Vector2.up;
                float releaseRate = 0f, peakDecel = 0f;
                int settleFrames = Mathf.CeilToInt(max / (deceleration * dt)) + 2;
                for (int f = 0; f < settleFrames; f++)
                {
                    float heading = motor.HeadingDeg;
                    motor.Tick(input, dt);
                    float nextRate = Mathf.DeltaAngle(heading, motor.HeadingDeg) / dt;
                    if (f == 0) releaseRate = nextRate;
                    peakDecel = Mathf.Max(peakDecel, (rate - nextRate) / dt);
                    rate = nextRate;
                }
                Assert.That(releaseRate, Is.GreaterThan(0f).And.LessThan(max));
                Assert.AreEqual(deceleration, peakDecel, 0.4f);
                Assert.AreEqual(0f, motor.TurnVelocityDegPerSec);

                motor.Teleport(Vector3.up * skin, 0f);
                input.Move = Vector2.right;
                for (int f = 0; f < 30; f++) motor.Tick(input, dt);
                Assert.AreEqual(0f, motor.HeadingDeg, "정차 조향만으로는 제자리 돌지 않는다");
                input.Move = new Vector2(1f, 0.05f);
                for (int f = 0; f < 60; f++) motor.Tick(input, dt);
                float slowRate = motor.TurnVelocityDegPerSec;
                Assert.That(slowRate, Is.GreaterThan(0f).And.LessThan(max * 0.75f));

                input.Move = new Vector2(-1f, 0.05f);
                bool stopped = false;
                for (int f = 0; f < settleFrames; f++)
                {
                    motor.Tick(input, dt);
                    float turnRate = motor.TurnVelocityDegPerSec;
                    if (turnRate == 0f) stopped = true;
                    if (turnRate < 0f) Assert.IsTrue(stopped, "반대 조향은 기존 회전이 0을 지난 뒤 시작한다");
                }
                Assert.Less(motor.TurnVelocityDegPerSec, 0f);
                Debug.Log($"[Turn 1] {kind} first {first:0.00} deg/s, peak {peak:0.00} deg/s, acceleration {peakAccel:0.00} deg/s2, release {releaseRate:0.00} deg/s, deceleration {peakDecel:0.00} deg/s2, 180 {frames} ticks {frames * dt:0.000} s, slow {slowRate:0.00} deg/s, W only 0 deg over 6s");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(body);
                UnityEngine.Object.DestroyImmediate(floor);
            }
        }
    }

    public class VehicleMotorTests : VehicleMotorTestBase
    {
        [UnityTest]
        public IEnumerator P1_경사_오름_40도까지_오르고_45도부터_못_오른다()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                foreach (float angle in new[] { 20f, 29f, 35f, 38f, 40f, 42f, 45f, 50f, 55f, 60f })
                {
                    yield return BuildSlope(angle);
                    float measured = MeasureSlopeAngle();
                    foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                    {
                        rig.Configure(Base(kind));
                        rig.Place(new Vector3(8f, F0 + 0.1f, LaneZ), 90f);
                        rig.Idle(30);
                        Vector3 s0 = rig.Pos;
                        var log = rig.DriveInput(300, Vector2.up, 90f);
                        float dy = log.End.y - s0.y, dx = log.End.x - s0.x;
                        // 그 자리에 서 있기(가속 안 함) — 흘러내림
                        var stand = rig.DriveInput(120, Vector2.zero, 90f);
                        float slide = stand.End.x - log.End.x;
                        sb.AppendLine($"  {angle:0}도(실측 {measured:0.0}) {Name(kind)}: 전진 dx={dx:0.0} dy={dy:+0.0;-0.0} 접지 {log.GroundedRatio() * 100f:0}% 되돌림 {rig.Motor.ClimbRejects}회 끼임플래그 {rig.Motor.Blocked}; 멈춘 뒤 120프레임 흘러내림 dx={slide:+0.00;-0.00} dy={stand.End.y - log.End.y:+0.00;-0.00}");
                        // 판정은 명목각 기준: 40도 이하는 올라야 하고 45도부터는 높이를 거의 못 얻어야 한다
                        if (angle <= 40f && dy < 4.0f) failures.Add($"{Name(kind)} {angle:0}도(실측 {measured:0.0}) 에서 못 올랐다 (dy {dy:0.0})");
                        // 45도 이상은 접지 직후 밑 모서리가 둥글어 첫 1m 남짓은 오른다(측정 1.0~1.1m) — 그 뒤로는 막혀야 한다
                        if (angle >= 45f && dy > 1.5f) failures.Add($"{Name(kind)} {angle:0}도(실측 {measured:0.0}) 를 올라 버렸다 (dy {dy:0.0})");
                    }
                }
            }
            finally { LogBlocks("P1 경사 오름 (전체 모터 Tick, W 유지 300프레임)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator P2_턱_1점0미터까지_넘고_1점1미터부터_막힌다()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                foreach (bool slanted in new[] { true, false })
                foreach (float h in new[] { 0.5f, 0.9f, 1.0f, 1.1f, 1.5f })
                {
                    yield return BuildLedge(h, slanted);
                    float angle = MeasureLedgeAngle(h);
                    foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                    foreach (float gap in new[] { 0.3f, 3f, 12f })   // 턱 앞 공백 (m) — 가속 곡선 때문에 닿는 속도가 달라진다 (ATV 2.2 / 6.9 / 11, 트럭 1.5 / 4.9 / 7 m/s)
                    {
                        rig.Configure(Base(kind));
                        float rho = Base(kind).Radius + Base(kind).SkinWidth;
                        rig.Place(new Vector3(LedgeX - rho - gap, F0 + 0.1f, LaneZ), 90f);
                        rig.Idle(30);
                        var log = rig.DriveInput(600, Vector2.up, 90f);
                        float rel = log.End.x - LedgeX, up = log.End.y - F0;
                        bool passed = rel > 1.5f && up > h - 0.3f;
                        bool blocked = rel < 0.8f && up < 0.3f;
                        var m = rig.Motor;
                        sb.AppendLine($"  {(slanted ? "격자식" : "수직")} h={h:0.0}(관측 {angle:0.0}도) {Name(kind)} 공백 {gap:0.0}m: {(passed ? "통과" : blocked ? "막힘" : "?")} (끝 x-턱 {rel:+0.0;-0.0}, y {up:+0.00;-0.00}) 보조 시도 {m.AssistAttempts} 수락 {m.AssistAccepted} (무진전 {m.AssistRejectedNoProgress} 높이 {m.AssistRejectedHeight} 착지 {m.AssistRejectedLanding} 머리 {m.AssistNoHeadroom}) 마지막 dy {m.LastAssistDy:0.000} [착지 평균경사거부 {m.LandingSlopeRejects} 가파른구간거부 {m.LandingRunRejects} 옛검사 {m.LandingFallbacks} 마지막 경사 {m.LastLandingSlopeDeg:0.0}도 구간 {m.LastLandingRun:0.00}m]");
                        if (h <= 1.0f && !passed) failures.Add($"{Name(kind)} {(slanted ? "격자식" : "수직")} {h:0.0}m 턱(공백 {gap:0.0})을 못 넘었다 (rel {rel:0.0}, up {up:0.00})");
                        if (h >= 1.1f && !blocked) failures.Add($"{Name(kind)} {(slanted ? "격자식" : "수직")} {h:0.0}m 턱(공백 {gap:0.0})이 안 막혔다 (rel {rel:0.0}, up {up:0.00})");
                    }
                }
            }
            finally { LogBlocks("P2 수직 턱 (전체 모터 Tick)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator P3_굴_폭_유효폭보다_좁으면_못_지나고_넉넉하면_지난다()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var bp = Base(kind);
                    foreach (float delta in new[] { -0.2f, -0.05f, 0.1f, 0.55f })
                    {
                        float dTarget = bp.EffectiveWidth + delta;
                        yield return BuildStraightTunnel(dTarget);
                        rig.Configure(bp);
                        rig.Place(new Vector3(4.5f, F0 + 0.1f, LaneZ), 90f);
                        rig.Idle(20);
                        var log = rig.DriveInput(900, Vector2.up, 90f, l => l.End.x >= 44f);
                        bool pass = log.End.x >= 44f;
                        sb.AppendLine($"  {Name(kind)} E{delta:+0.00;-0.00} (실측 폭 {TunW:0.00}/높이 {TunH:0.00}, 유효폭 {bp.EffectiveWidth:0.00}/유효높이 {bp.EffectiveHeight:0.00}): {(pass ? "통과" : "정지")} x={log.End.x:0.0} 끼임 {log.StuckFrames(Vector3.right, 3f)}");
                        if (delta <= -0.05f && pass) failures.Add($"{Name(kind)} E{delta:0.00} 인데 통과했다 (실측 {TunW:0.00}/{TunH:0.00})");
                        if (delta >= 0.55f && !pass) failures.Add($"{Name(kind)} E+{delta:0.00} 인데 못 지났다 (x={log.End.x:0.0}, 실측 {TunW:0.00}/{TunH:0.00})");
                    }
                }

                // 드릴 한 줄은 ATV용이다. 트럭은 두 번째 줄로 천장을 높인다.
                foreach (var spec in new[] { ("곡괭이", 0.8f, false), ("드릴 한 줄", 1.6f, false), ("드릴 두 줄", 1.6f, true) })
                {
                    rig.SetSdfXYZ(TunMin, TunMax, (x, y, z) => Mathf.Max(-5f, Mathf.Min(Mathf.Min(TunnelMouthX - x, y - F0), Mathf.Min((F0 + 8f) - y, Mathf.Min(z - 27f, 37f - z)))));
                    float yc = F0 + spec.Item2 * 0.97f;
                    var start = new Vector3(6f, yc, LaneZ);
                    var end = new Vector3(58f, yc, LaneZ);
                    rig.CarveLine(start, end, spec.Item2, 1.5f);
                    if (spec.Item3) rig.CarveLine(start + Vector3.up * 1.25f, end + Vector3.up * 1.25f, spec.Item2, 1.5f);
                    yield return Settle();
                    MeasureTunnel(yc, out float w, out float h);
                    foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                    {
                        rig.Configure(Base(kind));
                        rig.Place(new Vector3(4.5f, F0 + 0.1f, LaneZ), 90f);
                        rig.Idle(20);
                        var log = rig.DriveInput(900, Vector2.up, 90f, l => l.End.x >= 44f);
                        bool pass = log.End.x >= 44f;
                        sb.AppendLine($"  {spec.Item1} 굴(실측 {w:0.00}/{h:0.00}) {Name(kind)}: {(pass ? "통과" : "정지")} x={log.End.x:0.0}");
                        bool expected = spec.Item2 == 1.6f && (spec.Item3 || kind == VKind.Atv);
                        if (!expected && pass) failures.Add($"{spec.Item1} 굴을 {Name(kind)} 가 지났다");
                        if (expected && !pass) failures.Add($"{spec.Item1} 굴을 {Name(kind)} 가 못 지났다 (x={log.End.x:0.0})");
                    }
                }
            }
            finally { LogBlocks("P3 굴 폭 (전체 모터 Tick)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator P4_드릴_경사_굴_25_30_35도를_ATV와_트럭이_내려갔다_올라온다()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                float z = 10f;
                foreach (float angle in new[] { 25f, 30f, 35f })
                {
                    const float x0 = 18f, length = 26f;
                    yield return BuildSlopeTunnel(x0, z, angle, length, 1.6f, 0.8f, roofLift: 1.25f);
                    float endX = SlopeTunnelEndX;
                    foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                    foreach (bool steer in new[] { true, false })
                    {
                        // steer = 차선 유지 조향: 시선을 굴 중심선(z) 쪽으로 최대 25도 비튼다 (사람이 마우스로 하는 일). 끄면 시선을 정확히 ±x 로 고정한다 — 기록만 한다.
                        float LaneYaw(float baseYaw, float zNow) =>
                            steer ? baseYaw + (baseYaw > 180f ? -1f : 1f) * Mathf.Clamp((zNow - z) * 40f, -25f, 25f) : baseYaw;
                        rig.Configure(Base(kind));
                        rig.Place(new Vector3(x0 - 3f, 0.1f, z), 90f);
                        rig.Idle(30);
                        var down = rig.Drive(1500, () => rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = LaneYaw(90f, rig.Pos.z) }, VehicleRig.Dt), l => l.End.x >= endX - 2f);
                        bool reached = down.End.x >= endX - 2f;
                        // 굴 바닥에서 몸을 돌려 올라온다 (후진 없이 S3 조향으로: 시선을 -x 로)
                        rig.Drive(240, () => rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = LaneYaw(270f, rig.Pos.z) }, VehicleRig.Dt));
                        var trace = new StringBuilder();
                        int tf = 0;
                        float zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
                        var up = rig.Drive(2400, () =>
                        {
                            rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = LaneYaw(270f, rig.Pos.z) }, VehicleRig.Dt);
                            zMin = Mathf.Min(zMin, rig.Pos.z); zMax = Mathf.Max(zMax, rig.Pos.z);
                            if (++tf % 60 == 0 && tf <= 1200)
                                trace.AppendLine($"        t={tf / 60}s x={rig.Pos.x:0.00} y={rig.Pos.y:0.00} z={rig.Pos.z:0.00} heading={rig.Motor.HeadingDeg:0} 속도 {rig.Motor.Speed:0.00} 달성 {rig.Motor.LastAchievedSpeed:0.00} flags={rig.Cc.collisionFlags} 끼임플래그 {rig.Motor.Blocked} step={rig.Motor.LastStepOffset:0.00}");
                        }, l => l.End.x <= x0 - 2f);
                        bool outAgain = up.End.x <= x0 - 2f;
                        var m = rig.Motor;
                        sb.AppendLine($"  {angle:0}도 {Name(kind)} {(steer ? "차선 유지 조향" : "시선 고정")}: 내려가기 {(reached ? "도달" : "정지")} x={down.End.x:0.0} y={down.End.y:0.0} 접지 {down.GroundedRatio() * 100f:0}% | 돌기 후 올라오기 {(outAgain ? "지상 도달" : "정지")} x={up.End.x:0.0} y={up.End.y:0.0} 접지 {up.GroundedRatio() * 100f:0}% 옆 흐름 z {zMin - z:+0.00;-0.00}~{zMax - z:+0.00;-0.00} 되돌림 {m.ClimbRejects} 끼임 플래그 {m.Blocked} | 턱 보조 시도 {m.AssistAttempts} 수락 {m.AssistAccepted} (무진전 {m.AssistRejectedNoProgress} 높이 {m.AssistRejectedHeight} 윗면없음 {m.AssistRejectedNoTop} 착지 {m.AssistRejectedLanding} 머리 {m.AssistNoHeadroom})");
                        if (!outAgain) sb.Append(trace);
                        if (!outAgain && !steer)
                        {
                            // 멎은 뒤 사람이 하는 일: 잠깐 후진해서 시선을 살짝 돌려 다시 출발
                            rig.Drive(90, () => rig.Motor.Tick(new VehicleInput { Move = new Vector2(0f, -1f), RouteBearingDeg = 270f }, VehicleRig.Dt));
                            var up2 = rig.Drive(1800, () => rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 285f }, VehicleRig.Dt), l => l.End.x <= x0 - 2f);
                            sb.AppendLine($"      → 1.5초 후진 뒤 시선 +15도로 다시 출발: {(up2.End.x <= x0 - 2f ? "빠져나와 지상 도달" : "여전히 정지")} x={up2.End.x:0.0} y={up2.End.y:0.0}");
                            if (up2.End.x > x0 - 2f)
                            {
                                bool moved = rig.Motor.Unstick();
                                var up3 = rig.Drive(2400, () => rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 270f }, VehicleRig.Dt), l => l.End.x <= x0 - 2f);
                                sb.AppendLine($"      → Unstick()(위 0.45m·앞 0.6m 로 옮김={moved}) 뒤 다시 출발: {(up3.End.x <= x0 - 2f ? "빠져나와 지상 도달" : "여전히 정지")} x={up3.End.x:0.0} y={up3.End.y:0.0}");
                            }
                        }
                        // 시선 고정(조향 없음)도 단언한다 — 옆 접촉 감속 문턱(SideDampMaxAlongFraction)을 0.25 로 내리기 전엔 35도에서 ATV·트럭이 멎었다(D5).
                        string mode = steer ? "차선 유지 조향" : "시선 고정";
                        if (!reached) failures.Add($"{angle:0}도 {Name(kind)} ({mode}) 내려가기 실패 x={down.End.x:0.0}");
                        if (!outAgain) failures.Add($"{angle:0}도 {Name(kind)} ({mode}) 올라오기 실패 x={up.End.x:0.0} y={up.End.y:0.0}");
                    }
                    z += 14f;
                }
            }
            finally { LogBlocks("P4 드릴 경사 굴 왕복 (전체 모터 Tick)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator P5_재메쉬_중에도_튀거나_끼거나_떨어지지_않는다()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    yield return BuildFlat();
                    var p = Base(kind);
                    rig.Configure(p);
                    rig.Place(new Vector3(8f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(40);
                    var log = rig.Drive(300, () =>
                    {
                        Vector3 pos = rig.Pos;
                        world.MarkDirtyRange(WorldSettings.SampleIndexOf(pos.x - 3f), WorldSettings.SampleIndexOfY(F0 - 2f), WorldSettings.SampleIndexOf(pos.z - 3f),
                                             WorldSettings.SampleIndexOf(pos.x + 3f), WorldSettings.SampleIndexOfY(F0 + 3f), WorldSettings.SampleIndexOf(pos.z + 3f));
                        rig.Carve(new Vector3(pos.x, F0, 36f), 0.8f);
                        world.FlushDirtyChunks();
                        Physics.SyncTransforms();
                        rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 90f }, VehicleRig.Dt);
                    });
                    float minY = log.MinY() - F0, maxY = log.MaxY() - F0;
                    sb.AppendLine($"  {Name(kind)}: 진행 {log.End.x - 8f:0.0}m, 프레임 최대|Δy| {log.MaxDy() * 1000f:0.0}mm, y {minY:+0.000;-0.000}~{maxY:+0.000;-0.000}, 접지 {log.GroundedRatio() * 100f:0.0}%, 끼임 {log.StuckFrames(Vector3.right, p.MaxSpeed * 0.5f)}");
                    if (log.MaxDy() > 0.10f) failures.Add($"{Name(kind)} 재메쉬 중 |Δy| {log.MaxDy():0.000}");
                    if (log.GroundedRatio() < 0.98f) failures.Add($"{Name(kind)} 재메쉬 중 접지 {log.GroundedRatio() * 100f:0.0}%");
                    if (minY < -0.2f) failures.Add($"{Name(kind)} 재메쉬 중 떨어졌다 (min y {minY:0.00})");
                    if (log.End.x - 8f < 20f) failures.Add($"{Name(kind)} 재메쉬 중 전진 {log.End.x - 8f:0.0}m 뿐");
                }
            }
            finally { LogBlocks("P5 매 프레임 재메쉬 중 주행 (전체 모터 Tick)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator P6_크레스트에서_접지가_끊기지_않는다_최대_속도()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                yield return BuildCrest();
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var p = Base(kind);
                    rig.Configure(p);
                    rig.Place(new Vector3(5f, CrestTop + 0.1f, LaneZ), 90f);
                    rig.Idle(30);
                    var down = rig.DriveInput(900, Vector2.up, 90f, l => l.End.x >= 32f);
                    int dAir = AirFrames(down, CrestA - 3f, CrestA + CrestRun + 3f);
                    rig.Place(new Vector3(36f, CrestTop - CrestDrop + 0.1f, LaneZ), 270f);
                    rig.Idle(30);
                    var up = rig.DriveInput(900, Vector2.up, 270f, l => l.End.x <= 6f);
                    int uAir = AirFrames(up, CrestA - 3f, CrestA + CrestRun + 3f);
                    sb.AppendLine($"  {Name(kind)}: 내려가기 공중 {dAir}프레임 접지 {down.GroundedRatio() * 100f:0}% 최대|Δy| {down.MaxDy() * 1000f:0}mm 도착 {down.End.x:0.0} | 올라가기 공중 {uAir}프레임 접지 {up.GroundedRatio() * 100f:0}% 최대|Δy| {up.MaxDy() * 1000f:0}mm 도착 {up.End.x:0.0}");
                    if (dAir > 3) failures.Add($"{Name(kind)} 내려가며 크레스트에서 {dAir}프레임 떴다");
                    if (uAir > 3) failures.Add($"{Name(kind)} 올라가며 크레스트에서 {uAir}프레임 떴다");
                    if (down.End.x < 32f) failures.Add($"{Name(kind)} 내려가기 도착 못 함 x={down.End.x:0.0}");
                    if (up.End.x > 6.5f) failures.Add($"{Name(kind)} 올라가기 도착 못 함 x={up.End.x:0.0}");
                }
            }
            finally { LogBlocks("P6 크레스트 접지 (전체 모터 Tick, 최대 속도)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator P6b_크레스트_속도_고정_Drive_방식에서도_접지가_끊기지_않는다()
        {
            // 1차 측정에서 트럭만 Drive(7m/s 고정)로 크레스트를 넘을 때 41프레임 떴다(642mm) — Tick 경로(P6)는 멀쩡했다. 접지 붙이기 레이 보강 뒤에도 그런지 본다.
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                yield return BuildCrest();
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                foreach (float scale in new[] { 1.0f, 0.5f })
                {
                    var p = Base(kind);
                    float speed = p.MaxSpeed * scale;
                    rig.Configure(p);
                    rig.Place(new Vector3(5f, CrestTop + 0.1f, LaneZ), 90f);
                    rig.Idle(30);
                    var down = rig.DriveVelocity(600, Vector3.right * speed, l => l.End.x >= 32f);
                    int dAir = AirFrames(down, CrestA - 3f, CrestA + CrestRun + 3f);
                    rig.Place(new Vector3(36f, CrestTop - CrestDrop + 0.1f, LaneZ), 270f);
                    rig.Idle(30);
                    var up = rig.DriveVelocity(900, Vector3.left * speed, l => l.End.x <= 6f);
                    int uAir = AirFrames(up, CrestA - 3f, CrestA + CrestRun + 3f);
                    sb.AppendLine($"  {Name(kind)} {speed:0.0}m/s 고정: 내려가기 공중 {dAir}프레임 접지 {down.GroundedRatio() * 100f:0}% 최대|Δy| {down.MaxDy() * 1000f:0}mm | 올라가기 공중 {uAir}프레임 접지 {up.GroundedRatio() * 100f:0}% 최대|Δy| {up.MaxDy() * 1000f:0}mm");
                    if (dAir > 3) failures.Add($"{Name(kind)} {speed:0.0}m/s 내려가며 크레스트에서 {dAir}프레임 떴다");
                    if (uAir > 3) failures.Add($"{Name(kind)} {speed:0.0}m/s 올라가며 크레스트에서 {uAir}프레임 떴다");
                }
            }
            finally { LogBlocks("P6b 크레스트 접지 (전체 모터 Drive, 속도 고정)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator P9_가속_감속_후진_선회_곡선()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                yield return BuildFlat();
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var p = Base(kind);
                    rig.Configure(p);

                    // 가속: W 유지 (평지, 시선 90도 = 차 방향)
                    rig.Place(new Vector3(6f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(30);
                    float t90 = -1f; int f = 0;
                    var acc = new StringBuilder();
                    rig.Drive(180, () =>
                    {
                        rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 90f }, VehicleRig.Dt);
                        f++;
                        if (t90 < 0f && rig.Motor.Speed >= 0.9f * p.MaxSpeed) t90 = f * VehicleRig.Dt;
                        if (f % 30 == 0) acc.Append($" {f / 60f:0.0}s:{rig.Motor.Speed:0.0}");
                    });
                    float topSpeed = rig.Motor.Speed;

                    // 감속: 입력을 뗀다 (마찰 6 m/s²)
                    f = 0; float tStop = -1f;
                    rig.Drive(240, () =>
                    {
                        rig.Motor.Tick(new VehicleInput { Move = Vector2.zero, RouteBearingDeg = 90f }, VehicleRig.Dt);
                        f++;
                        if (tStop < 0f && rig.Motor.Speed < 0.05f) tStop = f * VehicleRig.Dt;
                    });

                    // 선회: 1초 가속한 뒤 시선을 30도 돌린다 → 차 heading 이 따라붙는 시간
                    rig.Place(new Vector3(6f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(30);
                    rig.DriveInput(60, Vector2.up, 90f);
                    f = 0; float tAlign = -1f; float speedAtTurn = rig.Motor.Speed;
                    rig.Drive(45, () =>   // 0.75초 — 시선 쪽(-z)으로 8m 폭 레인 안에 머물도록 짧게
                    {
                        rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 120f }, VehicleRig.Dt);
                        f++;
                        if (tAlign < 0f && Mathf.Abs(Mathf.DeltaAngle(rig.Motor.HeadingDeg, 120f)) < 1f) tAlign = f * VehicleRig.Dt;
                    });
                    float speedAfterTurn = rig.Motor.Speed;

                    // 후진: S 단독 — heading 유지, 최대 후진 속도 = 최대 속도 × 0.4
                    rig.Place(new Vector3(40f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(30);
                    rig.DriveInput(180, new Vector2(0f, -1f), 200f);   // 시선을 일부러 딴 데 둔다
                    float reverseSpeed = rig.Motor.Speed, reverseHeading = rig.Motor.HeadingDeg;

                    sb.AppendLine($"  {Name(kind)}: 가속(최대 {p.MaxSpeed:0.#}, 가속 {p.Accel:0.#}){acc} → 90% 도달 {t90:0.00}s, 최고 {topSpeed:0.00} | 감속(마찰 {p.FrictionDecel:0}) 정지까지 {tStop:0.00}s | " +
                                  $"선회(최대 {p.MaxTurnDegPerSec:0}°/s, 시선 +30°) 정렬까지 {tAlign:0.00}s, 속도 {speedAtTurn:0.0}→{speedAfterTurn:0.0} | 후진 {reverseSpeed:0.00} (기대 {-0.4f * p.MaxSpeed:0.00}), heading {reverseHeading:0.0} (시선 200 이어도 90 유지)");
                    if (t90 < 0f || t90 > p.MaxSpeed / p.Accel * 1.3f + 0.3f) failures.Add($"{Name(kind)} 90% 속도까지 {t90:0.00}s");
                    if (tStop < 0f || tStop > p.MaxSpeed / p.FrictionDecel * 1.3f + 0.3f) failures.Add($"{Name(kind)} 정지까지 {tStop:0.00}s");
                    if (tAlign < 0f || tAlign > 30f / p.MaxTurnDegPerSec * 2f + 0.3f) failures.Add($"{Name(kind)} 선회 정렬까지 {tAlign:0.00}s");
                    if (speedAfterTurn < speedAtTurn * 0.9f) failures.Add($"{Name(kind)} 선회 중 속도가 {speedAtTurn:0.0}→{speedAfterTurn:0.0} 로 줄었다");
                    if (Mathf.Abs(reverseSpeed + 0.4f * p.MaxSpeed) > 0.1f) failures.Add($"{Name(kind)} 후진 최대 속도 {reverseSpeed:0.00}");
                    if (Mathf.Abs(Mathf.DeltaAngle(reverseHeading, 90f)) > 0.5f) failures.Add($"{Name(kind)} 후진 중 heading 이 {reverseHeading:0.0} 로 돌았다");
                }
            }
            finally { LogBlocks("P9 가속·감속·선회·후진 곡선 (Tick, 평지)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator P12_dt_상한_0점05초_긴_프레임에도_한_걸음이_튀지_않는다()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                yield return BuildFlat();
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var p = Base(kind);
                    rig.Configure(p);
                    // 최대 속도로 달리다가 0.5초짜리(재메쉬·로드 직후) 프레임 한 번
                    rig.Place(new Vector3(6f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(20);
                    rig.DriveInput(240, Vector2.up, 90f);
                    float v0 = rig.Motor.Speed;
                    Vector3 a = rig.Pos;
                    rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 90f }, 0.5f);
                    float stepped = rig.Pos.x - a.x;
                    // 정지에서 0.5초 한 번: 속도는 Accel×0.05 까지만
                    rig.Place(new Vector3(6f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(20);
                    rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 90f }, 0.5f);
                    float vFromRest = rig.Motor.Speed;
                    sb.AppendLine($"  {Name(kind)}: 최대 속도 {v0:0.0} m/s 에서 dt=0.5 한 틱 이동 {stepped:0.000} m (상한 {p.MaxSpeed * p.MaxStepSeconds:0.000} m), 정지에서 dt=0.5 한 틱 뒤 속도 {vFromRest:0.000} m/s (상한 {p.Accel * p.MaxStepSeconds:0.000})");
                    if (stepped > p.MaxSpeed * p.MaxStepSeconds + 0.01f) failures.Add($"{Name(kind)} dt=0.5 한 틱에 {stepped:0.000} m 갔다");
                    if (vFromRest > p.Accel * p.MaxStepSeconds + 0.01f) failures.Add($"{Name(kind)} dt=0.5 한 틱에 속도 {vFromRest:0.000}");
                }
            }
            finally { LogBlocks("P12 dt 상한", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator P10_스톨_가드_막히면_Blocked_가_서고_가속_중에는_안_서고_입력을_떼면_풀린다()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                yield return BuildLedge(1.5f, false);   // 넘을 수 없는 1.5m 턱
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var p = Base(kind);
                    float rho = p.Radius + p.SkinWidth;
                    rig.Configure(p);
                    rig.Place(new Vector3(LedgeX - rho - 6f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(20);
                    int frame = 0, firstBlocked = -1, contactFrame = -1;
                    float contactX = LedgeX - rho - 0.3f;
                    var log = rig.Drive(300, () =>
                    {
                        rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 90f }, VehicleRig.Dt);
                        if (contactFrame < 0 && rig.Pos.x >= contactX) contactFrame = frame;
                        if (firstBlocked < 0 && rig.Motor.Blocked) firstBlocked = frame;
                        frame++;
                    });
                    bool blockedAtEnd = rig.Motor.Blocked;
                    rig.Drive(60, () => rig.Motor.Tick(new VehicleInput { Move = Vector2.zero, RouteBearingDeg = 90f }, VehicleRig.Dt));
                    bool blockedAfterRelease = rig.Motor.Blocked;
                    sb.AppendLine($"  {Name(kind)}: 턱 앞 접촉 프레임 {contactFrame}, Blocked 최초 {firstBlocked} (접촉 뒤 {(firstBlocked - contactFrame) / 60f:0.00}초), 끝에서 Blocked={blockedAtEnd}, 입력 뗀 뒤 Blocked={blockedAfterRelease}, 끝 x={log.End.x:0.00} (벽 {LedgeX - rho:0.00})");
                    if (firstBlocked < 0) failures.Add($"{Name(kind)} 턱에 막혔는데 Blocked 가 안 섰다");
                    else if (firstBlocked < contactFrame) failures.Add($"{Name(kind)} 정상 가속 중에 Blocked 가 섰다 (프레임 {firstBlocked} < 접촉 {contactFrame})");
                    if (!blockedAtEnd) failures.Add($"{Name(kind)} 끝에서 Blocked 가 꺼져 있다");
                    if (blockedAfterRelease) failures.Add($"{Name(kind)} 입력을 뗐는데 Blocked 가 안 풀렸다");
                    if (log.End.x > LedgeX - rho + 0.1f) failures.Add($"{Name(kind)} 1.5m 턱 벽을 파고들었다 (x {log.End.x:0.00})");
                }
            }
            finally { LogBlocks("P10 스톨 가드 (1.5m 턱에 W 유지 300프레임)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator P11_차량은_정지한_다른_차량을_올라타거나_밀지_않고_막힌다()
        {
            // 설계는 "차량끼리 막는다". E10 측정: 같은 레이어에서 CC↔CC 로 막으면 트럭이 정지한 ATV 를 타고 넘어간다(큰 구가 작은 캡슐 위를 구른다) →
            // 차량 레이어 쌍을 행렬에서 끄고(PhysicsLayers.Ensure) 모터의 원-원 밀어내기(VehicleMotor.Others)로 막는다. 여기서 그 방식이 4가지 조합 모두에서 막는지 증명한다.
            // 두 차 모두 **실제 차량 레이어**(10)에 있고 질의 마스크도 행렬에서 도출한 것이다 (Vehicle 컴포넌트가 하는 그대로).
            var failures = new List<string>();
            var sb = new StringBuilder();
            var parkedList = new List<VehicleRig>();
            try
            {
                yield return BuildFlat();
                PhysicsLayers.Ensure();
                int mask = PhysicsLayers.MaskFor(PhysicsLayers.Vehicle);
                foreach (var parkedKind in new[] { VKind.Truck, VKind.Atv })
                foreach (var moverKind in new[] { VKind.Atv, VKind.Truck })
                foreach (float approach in new[] { 1.0f, 0.0f })
                {
                    var other = new VehicleRig(world);
                    parkedList.Add(other);
                    rig.Go.layer = PhysicsLayers.Vehicle;
                    other.Go.layer = PhysicsLayers.Vehicle;
                    other.Configure(Base(parkedKind));
                    other.Motor.QueryMask = mask;
                    other.Place(new Vector3(30f, F0 + 0.1f, LaneZ), 90f);
                    other.Idle(20);
                    Vector3 parkedStart = other.Pos;
                    float rhoP = Base(parkedKind).Radius + Base(parkedKind).SkinWidth, rhoM = Base(moverKind).Radius + Base(moverKind).SkinWidth;
                    rig.Configure(Base(moverKind));
                    rig.Motor.QueryMask = mask;
                    rig.Motor.Others = new[] { other.Motor };
                    rig.Place(new Vector3(approach > 0.5f ? 15f : 30f - rhoP - rhoM - 0.3f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(20);
                    var log = rig.DriveInput(300, Vector2.up, 90f);
                    float gap = (30f - log.End.x) - (rhoP + rhoM);
                    float maxPen = 0f;
                    for (int i = 0; i < log.Frames; i++) maxPen = Mathf.Max(maxPen, (rhoP + rhoM) - (30f - log.Pos[i].x));
                    float climbed = log.MaxY() - F0;
                    float parkedMoved = (other.Pos - parkedStart).magnitude;
                    string tag = $"주차 {Name(parkedKind)} ← 돌진 {Name(moverKind)} ({(approach > 0.5f ? "15m 가속" : "0.3m 앞")})";
                    sb.AppendLine($"  {tag}: 끝 x={log.End.x:0.00} 최고 y {climbed:+0.00}, 발자국 틈 {gap:+0.000;-0.000}m (전 프레임 최대 침투 {maxPen * 1000f:0.0}mm), 주차 차 움직임 {parkedMoved * 1000f:0.0}mm, 밀어내기 {rig.Motor.ObstaclePushes}회 미해결 {rig.Motor.ObstacleUnresolved}, 끼임플래그 {rig.Motor.Blocked}");
                    if (climbed > 0.3f) failures.Add($"{tag} 올라탔다 (최고 y {climbed:0.00})");
                    if (maxPen > 0.02f) failures.Add($"{tag} 파고들었다 (최대 침투 {maxPen:0.000})");
                    if (log.End.x > 30f) failures.Add($"{tag} 지나가 버렸다 (x {log.End.x:0.0})");
                    if (parkedMoved > 0.01f) failures.Add($"{tag} 정지한 차가 밀렸다 ({parkedMoved:0.000}m)");
                    other.Dispose();
                    yield return null;
                }
            }
            finally
            {
                foreach (var o in parkedList) o.Dispose();
                LogBlocks("P11 차량 ↔ 차량 (레이어 분리 + 모터 원-원 밀어내기)", sb);
            }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        // ── 설치물 장애물 ──

        static HashSet<Vector3Int> WallCells(int x, int z0, int z1, int y)
        {
            var set = new HashSet<Vector3Int>();
            for (int z = z0; z <= z1; z++) set.Add(new Vector3Int(x, y, z));
            return set;
        }

        [UnityTest]
        public IEnumerator P7_설치물_벽을_뚫지도_밀지도_않고_미끄러진다()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                yield return BuildFlat();
                int floorCell = Mathf.RoundToInt(F0);
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var p = Base(kind);
                    float rho = p.Radius + p.SkinWidth;
                    var cells = WallCells(30, 20, 44, floorCell);
                    var snapshot = new HashSet<Vector3Int>(cells);
                    rig.Configure(p);
                    rig.Motor.Obstacle = c => cells.Contains(c);

                    // (1) 정면 돌진 — 최대 속도로 벽(x=30)에 박는다
                    rig.Place(new Vector3(18f, F0 + 0.1f, LaneZ), 90f);
                    rig.Idle(20);
                    var head = rig.DriveInput(400, Vector2.up, 90f);
                    float gap = 30f - (head.End.x + rho);
                    float maxPen = 0f;
                    for (int i = 0; i < head.Frames; i++) maxPen = Mathf.Max(maxPen, head.Pos[i].x + rho - 30f);
                    sb.AppendLine($"  {Name(kind)} 정면 돌진: 끝 x={head.End.x:0.000} (벽 x=30, 발자국 반경 {rho:0.000}) → 벽과의 틈 {gap:+0.000;-0.000}m, 전 프레임 최대 침투 {maxPen * 1000f:0.0}mm, 밀어내기 {rig.Motor.ObstaclePushes}회 미해결 {rig.Motor.ObstacleUnresolved}, 끼임플래그 {rig.Motor.Blocked}, 속도 {rig.Motor.Speed:0.00}");
                    if (maxPen > 0.005f) failures.Add($"{Name(kind)} 정면 돌진에서 벽을 {maxPen * 1000f:0}mm 파고들었다");   // 4c: 30mm → 5mm (통합 돌진 시험과 같다 — 모터의 침투 0 보장은 0.5mm)

                    // (2) 비스듬히 박기 — 45도로 벽을 긁으며 미끄러져야 한다 (z 방향 진행)
                    rig.Place(new Vector3(20f, F0 + 0.1f, 26f), 45f);   // 실험 영역 가장자리(z 24)의 자연 암벽에 캡슐이 걸치지 않게 2m 안쪽에서 출발
                    rig.Idle(20);
                    var slide = rig.DriveInput(300, Vector2.up, 45f);
                    float maxPen2 = 0f;
                    for (int i = 0; i < slide.Frames; i++) maxPen2 = Mathf.Max(maxPen2, slide.Pos[i].x + rho - 30f);
                    sb.AppendLine($"  {Name(kind)} 45도 긁기: 끝 ({slide.End.x:0.00}, {slide.End.z:0.00}) 바닥 위 {slide.End.y - F0:+0.00}m, 최대 침투 {maxPen2 * 1000f:0.0}mm, z 진행 {slide.End.z - 26f:0.0}m, 속도 {rig.Motor.Speed:0.00}");
                    if (maxPen2 > 0.005f) failures.Add($"{Name(kind)} 45도 긁기에서 벽을 {maxPen2 * 1000f:0}mm 파고들었다");
                    if (slide.End.z - 26f < 3f) failures.Add($"{Name(kind)} 45도로 긁으면 미끄러져야 하는데 z 진행 {slide.End.z - 26f:0.0}m 뿐");

                    // 설치물은 힘을 받지 않는다 — 집합이 그대로여야 한다 (구조적 보장의 확인)
                    Assert.IsTrue(cells.SetEquals(snapshot), "설치물 집합이 바뀌었다");
                    rig.Motor.Obstacle = null;
                }
            }
            finally { LogBlocks("P7 설치물 장애물 (가짜 점유 함수, 칸 전체 높이 벽)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator P7b_설치물이_차체_윗층_칸에만_있어도_막히고_차체_위_칸은_지나간다()
        {
            // P7 은 장애물을 발 높이 한 층에만 둔다 — 키가 칸 두세 층인 차량의 윗층 칸(상자 2단 쌓기 · 단 위 레일 · 머리 높이 레버)을 모터가 보는지 검증이 없었다
            // (변이 C2: 모터 y1 을 pos.y+0.9 로 줄여도 스위트가 통과). 여기서는 **한 층에만** 벽을 둔다: 발 칸이 비어 있어도 윗층 벽에 막히고, 몸 위 칸의 벽 밑은 지나간다.
            // 몸이 걸치는 층 수는 프로덕션 함수(Vehicle.CellYRange)를 빌리지 않고 평탄한 지면에서 실제 차체 높이로 독립하게 센다.
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                yield return BuildFlat();
                int floorCell = Mathf.RoundToInt(F0);
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var p = Base(kind);
                    float rho = p.Radius + p.SkinWidth;
                    int topLayer = Mathf.CeilToInt(p.Height) - 1;   // 0 = 발 칸. ATV 1, 트럭 2.
                    rig.Configure(p);
                    for (int layer = 0; layer <= topLayer + 1; layer++)
                    {
                        bool shouldBlock = layer <= topLayer;
                        var cells = WallCells(30, 20, 44, floorCell + layer);
                        rig.Motor.Obstacle = c => cells.Contains(c);
                        rig.Place(new Vector3(18f, F0 + 0.1f, LaneZ), 90f);
                        rig.Idle(20);
                        var log = rig.DriveInput(400, Vector2.up, 90f);
                        float maxPen = 0f;
                        for (int i = 0; i < log.Frames; i++) maxPen = Mathf.Max(maxPen, log.Pos[i].x + rho - 30f);
                        bool passed = log.End.x > 30f + 1f;
                        sb.AppendLine($"  {Name(kind)} 벽을 {layer}층(발 칸 +{layer}, 몸이 걸치는 층 0~{topLayer})에만: 끝 x={log.End.x:0.000} 최대 침투 {maxPen * 1000f:0.0}mm → {(passed ? "지나감" : "막힘")} (기대 {(shouldBlock ? "막힘" : "지나감")})");
                        if (shouldBlock && (passed || maxPen > 0.03f)) failures.Add($"{Name(kind)}: {layer}층 벽을 못 막았다 (끝 x {log.End.x:0.00}, 침투 {maxPen * 1000f:0}mm)");
                        if (!shouldBlock && !passed) failures.Add($"{Name(kind)}: 몸 위 {layer}층 벽 밑을 못 지났다 (끝 x {log.End.x:0.00}) — 모터가 몸보다 높은 칸까지 본다");
                    }
                    rig.Motor.Obstacle = null;
                }
            }
            finally { LogBlocks("P7b 설치물 윗층 칸 (가짜 점유 함수, 한 층만)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        // ── E9: 비용 ──

        [UnityTest]
        public IEnumerator E9_설치물_점유_서브스텝_Tick_CPU_비용()
        {
            var sb = new StringBuilder();
            double freq = Stopwatch.Frequency / 1e6;
            var failures = new List<string>();
            try
            {
                yield return BuildFlat();
                int floorCell = Mathf.RoundToInt(F0);
                var rng = new System.Random(20261026);

                var scenarios = new List<(string name, HashSet<Vector3Int> cells, bool delegateOn)>();
                scenarios.Add(("설치물 질의 없음(Obstacle=null)", new HashSet<Vector3Int>(), false));
                scenarios.Add(("질의 켬 · 설치물 0개", new HashSet<Vector3Int>(), true));
                // 실제 MachineYard.HasObstacleAt 은 사전 ~13개를 차례로 조회한다 (collision-terrain H16). 같은 비용을 흉내: 13번 연속 Contains (앞 12번은 헛조회).
                var thirteenSets = new HashSet<Vector3Int>[12];
                for (int s = 0; s < thirteenSets.Length; s++) thirteenSets[s] = new HashSet<Vector3Int> { new Vector3Int(-1000 - s, 0, 0) };
                var scattered = new HashSet<Vector3Int>();
                while (scattered.Count < 500)
                {
                    int x = rng.Next(10, 56), z = rng.Next(25, 40);
                    if (Mathf.Abs(z - 32) < 4) continue;       // 주행선(z 28~36) 옆에만 흩뿌린다
                    scattered.Add(new Vector3Int(x, floorCell + rng.Next(0, 2), z));
                }
                scenarios.Add(("질의 켬 · 설치물 500개(주행선 옆 흩어짐)", scattered, true));
                scenarios.Add(("질의 켬 · 설치물 500개 + 사전 13개 순차 조회 모사(MachineYard.HasObstacleAt 비용)", scattered, true));
                var near = new HashSet<Vector3Int>();
                for (int x = 12; x < 56; x++) { near.Add(new Vector3Int(x, floorCell, 29)); near.Add(new Vector3Int(x, floorCell, 35)); }
                scenarios.Add(("질의 켬 · 주행선 양옆 벽(88칸) — 매 틱 근접", near, true));
                var blocking = WallCells(30, 20, 44, floorCell);
                scenarios.Add(("질의 켬 · 정면 벽에 박은 채(밀어내기 매 틱)", blocking, true));

                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    foreach (var sc in scenarios)
                    {
                        var p = Base(kind);
                        rig.Configure(p);
                        var set = sc.cells;
                        long queries0 = 0;
                        bool thirteen = sc.name.Contains("13개");
                        Func<Vector3Int, bool> query = thirteen
                            ? (Func<Vector3Int, bool>)(c => { for (int s = 0; s < thirteenSets.Length; s++) if (thirteenSets[s].Contains(c)) return true; return set.Contains(c); })
                            : (c => set.Contains(c));
                        rig.Motor.Obstacle = sc.delegateOn ? query : null;
                        bool pushScenario = sc.name.Contains("박은 채");
                        Vector3 start = pushScenario ? new Vector3(25f, F0 + 0.1f, LaneZ) : new Vector3(10f, F0 + 0.1f, LaneZ);

                        const int warm = 300, n = 1500;
                        var times = new double[n];
                        double worstClean = 0; int gcTicks = 0;
                        long bytes0 = 0;
                        for (int f = -warm; f < n; f++)
                        {
                            if (f == -warm || (!pushScenario && (f - 0) % 250 == 0) || (f == 0 && !pushScenario))
                            {
                                rig.Place(start, 90f);
                            }
                            if (f == 0) { bytes0 = GC.GetAllocatedBytesForCurrentThread(); queries0 = rig.Motor.ObstacleQueries; }
                            int gc0 = GC.CollectionCount(0);
                            long t0 = Stopwatch.GetTimestamp();
                            rig.Motor.Tick(new VehicleInput { Move = Vector2.up, RouteBearingDeg = 90f }, VehicleRig.Dt);
                            double us = (Stopwatch.GetTimestamp() - t0) / freq;
                            if (f >= 0)
                            {
                                times[f] = us;
                                if (GC.CollectionCount(0) != gc0) gcTicks++; else if (us > worstClean) worstClean = us;
                            }
                        }
                        double alloc = (GC.GetAllocatedBytesForCurrentThread() - bytes0) / (double)n;
                        double sum = 0; foreach (var t in times) sum += t;
                        Array.Sort(times);
                        double avg = sum / n, p99 = times[(int)(n * 0.99)];
                        double qPerTick = (rig.Motor.ObstacleQueries - queries0) / (double)n;
                        sb.AppendLine($"  {Name(kind)} {sc.name}: 평균 {avg:0.0}µs / p99 {p99:0.0}µs / 최악(GC 제외) {worstClean:0.0}µs, GC 낀 틱 {gcTicks}, 틱당 할당 {alloc:0.0}B, 틱당 점유 질의 {qPerTick:0.0}회 (밀어내기 누적 {rig.Motor.ObstaclePushes})");
                        if (avg > 500.0) failures.Add($"{Name(kind)} {sc.name} 평균 {avg:0}µs > 500µs");
                        if (p99 > 2000.0) failures.Add($"{Name(kind)} {sc.name} p99 {p99:0}µs > 2000µs");
                        rig.Motor.Obstacle = null;
                    }
                }
                sb.AppendLine("(다른 Unity 가 동시에 돌면 최악·p99 가 튄다 — 평균을 본다.)");
            }
            finally { LogBlocks("E9 설치물 점유 서브스텝 Tick CPU (경량 월드, 가짜 점유 함수 HashSet)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════════════════════
    // 진짜 GameBootstrap 지형: 입구 트렌치(램프 박스) + 지면 박스 이음매
    // ═══════════════════════════════════════════════════════════════════════════════════════════

    public class VehicleMotorEntranceTests
    {
        GameObject bootGo;
        GameBootstrap boot;
        VehicleRig rig;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = VehicleRig.Dt;
            bootGo = new GameObject("Bootstrap");
            boot = bootGo.AddComponent<GameBootstrap>();
            yield return null;
            boot.PlayerController.enabled = false;
            boot.Miner.enabled = false;
            boot.Panning.enabled = false;
            boot.Interactor.enabled = false;
            boot.Cheats.enabled = false;
            boot.Pause.enabled = false;
            boot.Yard.enabled = false;
            boot.PlayerController.GetComponent<CharacterController>().enabled = false;   // 플레이어 캡슐이 차량 길을 막지 않게
            yield return null;
            rig = new VehicleRig(boot.World);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (rig != null) rig.Dispose();
            if (bootGo != null) UnityEngine.Object.Destroy(bootGo);
            yield return null;
        }

        static VehicleMotorParams Base(VKind k) => VehicleMotorParams.For(k == VKind.Atv ? VehicleKind.Atv : VehicleKind.SmallTruck);
        static string Name(VKind k) => k == VKind.Atv ? "ATV" : "트럭";

        static void LogBlocks(string tag, StringBuilder sb)
        {
            var cur = new StringBuilder();
            int part = 1;
            foreach (var raw in sb.ToString().Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (cur.Length + line.Length > 6500) { Debug.Log($"[검증] {tag} #{part}\n{cur}"); cur.Clear(); part++; }
                cur.AppendLine(line);
            }
            if (cur.Length > 0) Debug.Log($"[검증] {tag} #{part}\n{cur}");
        }

        static float MaxDyIn(RunLog log, float xMin, float xMax)
        {
            float best = 0f;
            for (int i = 1; i < log.Frames; i++)
            {
                float x = log.Pos[i].x;
                if (x < xMin || x > xMax) continue;
                best = Mathf.Max(best, Mathf.Abs(log.Pos[i].y - log.Pos[i - 1].y));
            }
            return best;
        }

        static int AirIn(RunLog log, float xMin, float xMax)
        {
            int n = 0;
            for (int i = 0; i < log.Frames; i++)
            {
                float x = log.Pos[i].x;
                if (x >= xMin && x <= xMax && !log.Grounded[i]) n++;
            }
            return n;
        }

        [UnityTest]
        public IEnumerator E7b_진짜_입구_트렌치를_ATV와_트럭이_오르내린다_램프_박스_이음매()
        {
            var sb = new StringBuilder();
            try
            {
                const float z = 31.5f;
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                foreach (float scale in new[] { 1.0f, 0.5f })
                foreach (int snapMode in new[] { 0, 1 })   // 0 = 접지 붙이기 끔, 1 = 0.3m
                {
                    var p = Base(kind);
                    p.EnforceClimb = false;
                    p.Snap = snapMode == 1;
                    float speed = p.MaxSpeed * scale;
                    rig.Configure(p);
                    rig.Place(new Vector3(-4f, 0.1f, z), 90f);
                    rig.Idle(30);
                    var down = rig.DriveVelocity(1200, Vector3.right * speed, l => l.End.x >= 12.5f);
                    bool reached = down.End.x >= 12.5f;
                    rig.Place(new Vector3(13f, -5f + 0.1f, z), 270f);
                    rig.Idle(30);
                    var up = rig.DriveVelocity(1500, Vector3.left * speed, l => l.End.x <= -3f);
                    bool outAgain = up.End.x <= -3f;
                    sb.AppendLine($"  {Name(kind)} {speed:0.0}m/s 붙이기 {(snapMode == 1 ? "0.3m" : "끔")}: " +
                                  $"내려가기 {(reached ? "도달" : "정지")} x={down.End.x:0.0} y={down.End.y:0.00} 접지 {down.GroundedRatio() * 100f:0}% 공중 {AirIn(down, -2f, 14f)}프레임(최장 {LongestAir(down)}) 최대|Δy| 윗이음 {MaxDyIn(down, 1.5f, 3.5f) * 1000f:0}mm / 아랫이음 {MaxDyIn(down, 10f, 12.5f) * 1000f:0}mm, 끼임 {down.StuckFrames(Vector3.right, speed)} | " +
                                  $"올라오기 {(outAgain ? "지상 도달" : "정지")} x={up.End.x:0.0} y={up.End.y:0.00} 접지 {up.GroundedRatio() * 100f:0}% 공중 {AirIn(up, -2f, 14f)}프레임(최장 {LongestAir(up)}) 최대|Δy| 아랫이음 {MaxDyIn(up, 10f, 12.5f) * 1000f:0}mm / 윗이음 {MaxDyIn(up, 1.5f, 3.5f) * 1000f:0}mm, 끼임 {up.StuckFrames(Vector3.left, speed)}");
                }
            }
            finally { LogBlocks("E7b 진짜 입구 트렌치 (램프 박스 29.05도, 폭 3.0m) 오르내리기", sb); }
            yield return null;
        }

        static int LongestAir(RunLog log)
        {
            var runs = log.AirborneRuns(-100f, 100f, null, 0);
            int best = 0;
            foreach (int r in runs) best = Mathf.Max(best, r);
            return best;
        }

        [UnityTest]
        public IEnumerator E8a_지면_박스에서_천연_지표로_넘어가는_이음매_x0()
        {
            var sb = new StringBuilder();
            try
            {
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var p = Base(kind);
                    rig.Configure(p);
                    rig.Place(new Vector3(-12f, 0.1f, 20f), 90f);
                    rig.Idle(30);
                    var log = rig.DriveVelocity(300, Vector3.right * p.MaxSpeed, l => l.End.x >= 12f);
                    sb.AppendLine($"  {Name(kind)} {p.MaxSpeed:0}m/s 지면 박스→천연 지표(x=0): 끝 x={log.End.x:0.0} y={log.End.y:0.000}, x -2~2 최대|Δy| {MaxDyIn(log, -2f, 2f) * 1000f:0.0}mm, 전체 최대|Δy| {log.MaxDy() * 1000f:0.0}mm, 접지 끊긴 프레임 {AirIn(log, -3f, 3f)}");
                    rig.Place(new Vector3(12f, 0.1f, 20f), 270f);
                    rig.Idle(30);
                    var back = rig.DriveVelocity(300, Vector3.left * p.MaxSpeed, l => l.End.x <= -12f);
                    sb.AppendLine($"  {Name(kind)} 반대 방향: 끝 x={back.End.x:0.0} y={back.End.y:0.000}, x -2~2 최대|Δy| {MaxDyIn(back, -2f, 2f) * 1000f:0.0}mm, 접지 끊긴 프레임 {AirIn(back, -3f, 3f)}");
                }
            }
            finally { LogBlocks("E8a 지면 박스 ↔ 천연 지표 이음매", sb); }
            yield return null;
        }

        [UnityTest]
        public IEnumerator P8_입구_트렌치를_전체_모터_Tick_으로_오르내린다_ATV와_트럭()
        {
            var failures = new List<string>();
            var sb = new StringBuilder();
            try
            {
                const float z = 31.5f;
                foreach (var kind in new[] { VKind.Atv, VKind.Truck })
                {
                    var p = Base(kind);
                    rig.Configure(p);
                    rig.Place(new Vector3(-6f, 0.1f, z), 90f);
                    rig.Idle(30);
                    var down = rig.DriveInput(1200, Vector2.up, 90f, l => l.End.x >= 12.5f);
                    bool reached = down.End.x >= 12.5f;
                    // 막다른 벽(x=15) 앞에서 시선을 돌려 되돌아 나간다
                    rig.Motor.Teleport(new Vector3(13f, -5f + 0.1f, z), 270f);
                    rig.Idle(30);
                    var up = rig.DriveInput(1500, Vector2.up, 270f, l => l.End.x <= -3f);
                    bool outAgain = up.End.x <= -3f;
                    sb.AppendLine($"  {Name(kind)}: 내려가기 {(reached ? "도달" : "정지")} x={down.End.x:0.0} y={down.End.y:0.00} 접지 {down.GroundedRatio() * 100f:0}% 공중 {AirIn(down, -2f, 14f)} 최대|Δy| {down.MaxDy() * 1000f:0}mm | 올라오기 {(outAgain ? "도달" : "정지")} x={up.End.x:0.0} y={up.End.y:0.00} 접지 {up.GroundedRatio() * 100f:0}% 공중 {AirIn(up, -2f, 14f)} 최대|Δy| {up.MaxDy() * 1000f:0}mm 되돌림 {rig.Motor.ClimbRejects}");
                    if (!reached) failures.Add($"{Name(kind)} 트렌치 내려가기 실패 x={down.End.x:0.0}");
                    if (!outAgain) failures.Add($"{Name(kind)} 트렌치 올라오기 실패 x={up.End.x:0.0} y={up.End.y:0.0}");
                    if (Mathf.Abs(down.End.y + 5f) > 0.4f) failures.Add($"{Name(kind)} 착지면 높이가 이상하다 y={down.End.y:0.00}");
                }
            }
            finally { LogBlocks("P8 입구 트렌치 (전체 모터 Tick)", sb); }
            Assert.IsEmpty(failures, string.Join(" / ", failures));
            yield return null;
        }
    }
}
