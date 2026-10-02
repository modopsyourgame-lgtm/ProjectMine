using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Player;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace ProjectMine.Tests
{
    /// <summary>한 프레임의 이동 입력 (키보드를 대신한다).</summary>
    public struct MoveInput
    {
        public Vector2 Move;
        public bool Run, Jump, Crouch;

        public static MoveInput Forward(bool run = false, bool crouch = false, bool jump = false) =>
            new MoveInput { Move = Vector2.up, Run = run, Crouch = crouch, Jump = jump };

        public static MoveInput Hold(bool crouch = false, bool jump = false) =>
            new MoveInput { Crouch = crouch, Jump = jump };
    }

    /// <summary>
    /// 한 번의 달리기(Drive) 동안 틱마다 기록한 궤적과 거기서 뽑는 통계.
    /// </summary>
    public sealed class RunLog
    {
        public readonly Vector3 Start;
        public readonly List<Vector3> Pos = new List<Vector3>();          // 틱 직후 발 위치 (인덱스 = 프레임)
        public readonly List<bool> Grounded = new List<bool>();           // 틱 직후 CharacterController.isGrounded
        public readonly List<CollisionFlags> Flags = new List<CollisionFlags>();
        public readonly List<float> NormalY = new List<float>();          // 틱 직후 FirstPersonController.GroundNormal.y
        public readonly List<int> SnapOutcome = new List<int>();          // 틱 직후 FirstPersonController.LastSnapOutcome (0 시도 없음 / 1 못 맞힘 / 2 급경사 / 3 내림)
        public readonly List<Vector3> SnapNormal = new List<Vector3>();   // 그때 붙이기 구 스윕이 맞힌 면 법선
        public readonly List<float> SnapDistance = new List<float>();

        public RunLog(Vector3 start) { Start = start; }

        public int Frames => Pos.Count;
        public Vector3 End => Pos.Count > 0 ? Pos[Pos.Count - 1] : Start;

        public void Add(Vector3 p, bool grounded, CollisionFlags flags, float normalY, int snapOutcome = 0, Vector3 snapNormal = default, float snapDistance = 0f)
        {
            Pos.Add(p);
            Grounded.Add(grounded);
            Flags.Add(flags);
            NormalY.Add(normalY);
            SnapOutcome.Add(snapOutcome);
            SnapNormal.Add(snapNormal);
            SnapDistance.Add(snapDistance);
        }

        /// <summary>x 범위 안에서 접지가 끊긴 연속 구간(에피소드)의 길이 목록과, 그 구간들의 첫 프레임 설명 (진단용).</summary>
        public List<int> AirborneRuns(float xMin, float xMax, StringBuilder detail, int maxDetail)
        {
            var runs = new List<int>();
            int run = 0, start = -1;
            for (int i = 0; i <= Pos.Count; i++)
            {
                bool inRange = i < Pos.Count && Pos[i].x >= xMin && Pos[i].x <= xMax;
                bool air = inRange && !Grounded[i];
                if (air) { if (run == 0) start = i; run++; }
                else if (run > 0)
                {
                    runs.Add(run);
                    if (detail != null && runs.Count <= maxDetail)
                        detail.AppendLine($"            떴다 #{runs.Count}: 프레임 {start}부터 {run}프레임 (x={Pos[start].x:0.00}, y={Pos[start].y:0.000}, 붙이기 결과 {SnapOutcome[start]} (구 스윕 법선 ({SnapNormal[start].x:0.00}, {SnapNormal[start].y:0.00}, {SnapNormal[start].z:0.00}) 거리 {SnapDistance[start]:0.000}), flags={Flags[start]})");
                    run = 0;
                }
            }
            return runs;
        }

        /// <summary>시작점에서 끝점까지의 변위를 수평 단위벡터 dir 에 투영한 길이.</summary>
        public float Along(Vector3 dir) => Vector3.Dot(End - Start, dir);

        /// <summary>x 가 [xMin, xMax] 인 프레임만 세어 접지 비율(0~1). 프레임이 없으면 NaN.</summary>
        public float GroundedRatioInX(float xMin, float xMax, out int frames)
        {
            int total = 0, grounded = 0;
            for (int i = 0; i < Pos.Count; i++)
            {
                float x = Pos[i].x;
                if (x < xMin || x > xMax) continue;
                total++;
                if (Grounded[i]) grounded++;
            }
            frames = total;
            return total == 0 ? float.NaN : grounded / (float)total;
        }

        public float GroundedRatio()
        {
            if (Pos.Count == 0) return float.NaN;
            int g = 0;
            for (int i = 0; i < Grounded.Count; i++) if (Grounded[i]) g++;
            return g / (float)Grounded.Count;
        }

        /// <summary>CollisionFlags.Above 가 연달아 켜진 가장 긴 프레임 수.</summary>
        public int LongestAboveRun(out int totalAbove)
        {
            int run = 0, best = 0;
            totalAbove = 0;
            foreach (var f in Flags)
            {
                if ((f & CollisionFlags.Above) != 0) { run++; totalAbove++; if (run > best) best = run; }
                else run = 0;
            }
            return best;
        }

        /// <summary>
        /// "끼임" 프레임 수: 30프레임(0.5초) 창 동안 진행이 기대치(속도 x 0.5초)의 fraction 미만인 창이 끝나는 프레임을 센다.
        /// </summary>
        public int StuckFrames(Vector3 dir, float expectedSpeed, int window = 30, float fraction = 0.10f)
        {
            int stuck = 0;
            float expected = expectedSpeed * window * MovementRig.Dt;
            for (int i = window; i < Pos.Count; i++)
            {
                float progress = Vector3.Dot(Pos[i] - Pos[i - window], dir);
                if (progress < fraction * expected) stuck++;
            }
            return stuck;
        }

        /// <summary>프레임 사이 높이 변화 |Δy| 의 최댓값 (이음매 턱이 있으면 튄다).</summary>
        public float MaxDy()
        {
            float best = 0f;
            for (int i = 1; i < Pos.Count; i++) best = Mathf.Max(best, Mathf.Abs(Pos[i].y - Pos[i - 1].y));
            return best;
        }

        public float MinY()
        {
            float m = float.PositiveInfinity;
            foreach (var p in Pos) m = Mathf.Min(m, p.y);
            return m;
        }

        public float MaxY()
        {
            float m = float.NegativeInfinity;
            foreach (var p in Pos) m = Mathf.Max(m, p.y);
            return m;
        }
    }

    /// <summary>
    /// 이동 테스트 공용 조립 — **진짜 FirstPersonController.Tick** 으로 플레이어를 움직이고, 진짜 TerrainCarver 로 굴을 판다.
    /// (테스트가 이동식을 베끼면 구현과 갈라진다. 이 장치는 입력만 대신하고 이동식은 컨트롤러 것을 그대로 쓴다.)
    /// 배치모드엔 입력 장치가 없으니 컨트롤러 컴포넌트의 Update 는 꺼 두고 Tick 을 직접 부른다.
    /// </summary>
    public sealed class MovementRig
    {
        public const float Dt = 1f / 60f;

        public readonly GameBootstrap Boot;
        public readonly VoxelWorld World;
        public readonly FirstPersonController Player;
        public readonly CharacterController Cc;

        readonly TerrainCarver carver = new TerrainCarver();
        readonly CarveResult carved = new CarveResult();

        /// <summary>깎기에서 못 깎아 남긴 고체 표본 수 누적 (암반·광맥·바닥). 0 이 아니면 굴이 지형 때문에 덜 파인 것이다.</summary>
        public long SkippedSolid { get; private set; }

        public int SpheresCarved { get; private set; }

        public MovementRig(GameBootstrap boot)
        {
            Boot = boot;
            World = boot.World;
            Player = boot.PlayerController;
            Cc = Player.GetComponent<CharacterController>();

            Player.enabled = false;           // Update 가 키보드를 읽어 Tick 을 부르지 않게 — Tick 은 우리가 직접 부른다
            boot.Miner.enabled = false;
            boot.Panning.enabled = false;
            boot.Interactor.enabled = false;
        }

        // ── 배치 ──

        public void Teleport(Vector3 foot, float yawDegrees)
        {
            Cc.enabled = false;
            Player.transform.SetPositionAndRotation(foot, Quaternion.Euler(0f, yawDegrees, 0f));
            Cc.enabled = true;
            Physics.SyncTransforms();
        }

        public void Face(float yawDegrees)
        {
            Player.transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            Physics.SyncTransforms();
        }

        /// <summary>(x,z) 에서 fromY 높이부터 아래로 쏴서 맞은 첫 지면의 y. 못 맞히면 NaN. 플레이어 자신의 콜라이더는 건너뛴다.</summary>
        public float GroundY(float x, float z, float fromY)
        {
            int n = Physics.RaycastNonAlloc(new Ray(new Vector3(x, fromY, z), Vector3.down), rayBuffer, 200f, ~0, QueryTriggerInteraction.Ignore);
            float bestDistance = float.PositiveInfinity, y = float.NaN;
            for (int i = 0; i < n; i++)
            {
                var hit = rayBuffer[i];
                if (hit.collider == null || hit.collider.transform.IsChildOf(Player.transform)) continue;   // 플레이어 자신은 건너뛴다
                if (hit.distance < bestDistance) { bestDistance = hit.distance; y = hit.point.y; }
            }
            return y;
        }

        readonly RaycastHit[] rayBuffer = new RaycastHit[16];

        // ── 지형 만들기 ──

        /// <summary>
        /// 상자 안 표본의 재질을 mat 으로 통일한다 (밀도는 그대로). 광맥·암반층·광석 덩어리는 깎기에서 빠지거나 시드마다 달라서
        /// 굴 모양이 시드에 흔들린다 — 균질한 돌로 만들어 두고 판다 (TerrainTestHelpers.FillMaterial 의 복사: EditMode 헬퍼는 못 쓴다).
        /// </summary>
        public void UniformMaterial(Vector3 min, Vector3 max, BlockType mat)
        {
            int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.x)), i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(max.x));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(min.y)), j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(max.y));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.z)), k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(max.z));
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
                World.Field.Material[DensityField.Index(i, j, k)] = (byte)mat;
        }

        /// <summary>
        /// 상자 안 표본의 밀도를 "바닥 높이 floorAtX(x) 아래는 고체, 위는 공기" 로 다시 쓴다 — 구로는 못 만드는 정확한 평면·턱.
        /// 표본 사이(0.5m)에서 면이 이어지므로 x 에 따라 바닥이 갑자기 바뀌면 그 0.5m 안에서 기운 면이 된다.
        /// </summary>
        public void SetFloorProfile(Vector3 min, Vector3 max, Func<float, float> floorAtX)
        {
            int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.x)), i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(max.x));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(min.y)), j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(max.y));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(min.z)), k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(max.z));
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                float floor = floorAtX(WorldSettings.SampleCenter(i));
                World.Field.Density[DensityField.Index(i, j, k)] = DensityScale.FromSignedDistance(WorldSettings.SampleCenterY(j) - floor);
            }
            World.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
        }

        /// <summary>구 하나를 끝까지(구면까지) 깎는다 — 드릴 티어에 아주 큰 작업량이라 한 번에 구 바닥까지 내려간다.</summary>
        public void Carve(Vector3 center, float radius)
        {
            carver.Carve(World, center, radius, 1e6f, PickaxeTier.Drill, null, null, carved);
            SkippedSolid += carved.SkippedSolidSamples;
            SpheresCarved++;
        }

        /// <summary>from → to 를 step 간격으로 이어 구를 찍는다 (양 끝 포함).</summary>
        public void CarveLine(Vector3 from, Vector3 to, float radius, float step)
        {
            int n = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / step));
            for (int i = 0; i <= n; i++) Carve(Vector3.Lerp(from, to, i / (float)n), radius);
        }

        /// <summary>바뀐 청크의 메쉬·콜라이더를 지금 만들고 물리 장면에 반영한다.</summary>
        public void Commit()
        {
            World.FlushDirtyChunks();
            Physics.SyncTransforms();
        }

        // ── 달리기 ──

        /// <summary>
        /// script(프레임) 가 주는 입력으로 Tick 을 최대 maxFrames 번 부른다. done 이 참을 주면 그 프레임에서 멈춘다.
        /// script 는 틱 **직전**에 불리므로 그 안에서 isGrounded 같은 직전 상태를 읽어 입력을 정할 수 있다.
        /// </summary>
        public RunLog Drive(int maxFrames, Func<int, MoveInput> script, Func<RunLog, bool> done = null)
        {
            var log = new RunLog(Player.transform.position);
            for (int f = 0; f < maxFrames; f++)
            {
                MoveInput input = script(f);
                Player.Tick(input.Move, input.Run, input.Jump, input.Crouch, Dt);
                log.Add(Player.transform.position, Cc.isGrounded, Cc.collisionFlags, Player.GroundNormal.y, Player.LastSnapOutcome, Player.LastSnapHitNormal, Player.LastSnapHitDistance);
                if (done != null && done(log)) break;
            }
            return log;
        }

        public RunLog Idle(int frames, bool crouch = false) =>
            Drive(frames, _ => MoveInput.Hold(crouch));
    }

    /// <summary>
    /// B-1 새 지형(밀도 지형)에서 플레이어 이동 검증. 이동식은 FirstPersonController.Tick 을 **그대로** 부른다.
    /// 굴은 TerrainCarver 로 판다 — 곡괭이 구 r=0.8 / 드릴 구 r=1.6 (둘 다 표본 격자와 무관하게 정확한 구면).
    /// 수치는 전부 로그([검증])로 남긴다.
    /// </summary>
    public class TerrainMovementTests
    {
        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        MovementRig rig;

        const float PickaxeR = 0.8f;
        const float DrillR = 1.6f;
        const float WalkSpeed = 4.5f;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = MovementRig.Dt;
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            rig = new MovementRig(bootstrap);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) UnityEngine.Object.Destroy(bootstrapGo);
            yield return null;
        }

        static void Log(StringBuilder sb) => Debug.Log(sb.ToString());

        // ═══ a. 입구 왕복 ═══

        struct EntranceResult
        {
            public bool ReachedLanding, ReturnedOut;
            public Vector3 LandingEnd, ReturnEnd;
            public float DownGrounded, UpGrounded;
            public int DownRampFrames, UpRampFrames;
            public int DownFrames, UpFrames;
            public float DownNormalShare;   // 경사로 프레임 중 지면 법선이 기울어진(y<0.95) 비율 — 경사 접지 로직이 실제로 도는지의 증거
            public int DownStuck, UpStuck;
            public float DownRampSpeed, UpRampSpeed;   // 경사로 구간(x 3~10.5)의 평균 수평 속도 (m/s) — 평지 속도가 그대로 유지되는가
        }

        /// <summary>x 가 [xMin, xMax] 인 첫·끝 프레임 사이의 평균 수평(x) 속도 (m/s).</summary>
        static float MeanSpeedInX(RunLog log, float xMin, float xMax)
        {
            int first = -1, last = -1;
            for (int i = 0; i < log.Frames; i++)
            {
                float x = log.Pos[i].x;
                if (x < xMin || x > xMax) continue;
                if (first < 0) first = i;
                last = i;
            }
            if (first < 0 || last <= first) return float.NaN;
            return Mathf.Abs(log.Pos[last].x - log.Pos[first].x) / ((last - first) * MovementRig.Dt);
        }

        EntranceResult RunEntrance(bool run)
        {
            var r = new EntranceResult();
            const float z = 31.5f;   // 경사로 폭(z 30~33) 한가운데
            rig.Teleport(new Vector3(-3f, 0.1f, z), 90f);
            rig.Idle(20);

            float speed = run ? bootstrap.PlayerController.runSpeed : bootstrap.PlayerController.walkSpeed;

            var down = rig.Drive(1500, _ => MoveInput.Forward(run), l => l.End.x >= 12f);
            r.DownFrames = down.Frames;
            r.ReachedLanding = down.End.x >= 12f;
            r.LandingEnd = down.End;
            r.DownGrounded = down.GroundedRatioInX(3f, 10.5f, out r.DownRampFrames);
            int tilted = 0, rampN = 0;
            for (int i = 0; i < down.Frames; i++)
            {
                float x = down.Pos[i].x;
                if (x < 3f || x > 10.5f) continue;
                rampN++;
                if (down.NormalY[i] < 0.95f) tilted++;
            }
            r.DownNormalShare = rampN == 0 ? 0f : tilted / (float)rampN;
            r.DownStuck = down.StuckFrames(Vector3.right, speed);
            r.DownRampSpeed = MeanSpeedInX(down, 3f, 10.5f);

            rig.Face(270f);   // -x 를 본다
            var up = rig.Drive(2000, _ => MoveInput.Forward(run), l => l.End.x < -1f);
            r.UpFrames = up.Frames;
            r.ReturnedOut = up.End.x < -1f;
            r.ReturnEnd = up.End;
            r.UpGrounded = up.GroundedRatioInX(3f, 10.5f, out r.UpRampFrames);
            r.UpStuck = up.StuckFrames(Vector3.left, speed);
            r.UpRampSpeed = MeanSpeedInX(up, 3f, 10.5f);
            return r;
        }

        /// <summary>예전 이동식(수평 이동 + 접지 -2 눌림, 경사 투영 없음)으로 같은 경사로를 걸어 내려갈 때의 접지 비율 — 비교 증거용.</summary>
        float LegacyFormulaRampGrounded(float speed, out int rampFrames)
        {
            const float z = 31.5f;
            rig.Teleport(new Vector3(-3f, 0.1f, z), 90f);
            rig.Idle(20);

            float vertical = -2f;
            int total = 0, grounded = 0;
            for (int f = 0; f < 1500; f++)
            {
                vertical += -22f * MovementRig.Dt;
                if (rig.Cc.isGrounded && vertical < 0f) vertical = -2f;
                rig.Cc.Move((Vector3.right * speed + Vector3.up * vertical) * MovementRig.Dt);
                float x = rig.Player.transform.position.x;
                if (x >= 3f && x <= 10.5f) { total++; if (rig.Cc.isGrounded) grounded++; }
                if (x >= 12f) break;
            }
            rampFrames = total;
            return total == 0 ? float.NaN : grounded / (float)total;
        }

        [UnityTest]
        public IEnumerator 입구_왕복_걷기는_경사로를_내려갔다_올라오고_하강_접지가_95퍼센트_이상이다()
        {
            // 예전 이동식 기준선 (같은 경사로, 같은 걷기 속도) — 고쳤는지 실측으로 보이려는 비교 로그
            float legacy = LegacyFormulaRampGrounded(WalkSpeed, out int legacyFrames);
            yield return new WaitForFixedUpdate();

            var r = RunEntrance(run: false);

            var sb = new StringBuilder("[검증] 입구 왕복 — 걷기 (진짜 FirstPersonController.Tick, 경사로 29도, 4.5m/s)\n");
            sb.AppendLine($"        내려가기: {r.DownFrames}프레임({r.DownFrames / 60f:0.0}초) → 착지 ({r.LandingEnd.x:0.00}, {r.LandingEnd.y:0.000}, {r.LandingEnd.z:0.00})");
            sb.AppendLine($"        경사로 하강 접지 비율 (x 3~10.5, {r.DownRampFrames}프레임): {r.DownGrounded * 100f:0.0}%   " +
                          $"[비교: 예전 이동식 {legacy * 100f:0.0}% ({legacyFrames}프레임)]");
            sb.AppendLine($"        지면 법선이 기울어진(y<0.95) 경사로 프레임 비율: {r.DownNormalShare * 100f:0}%  (0 이면 OnControllerColliderHit 이 비활성 컴포넌트에 안 닿는 것 — 경사 투영이 죽은 상태)");
            sb.AppendLine($"        올라오기: {r.UpFrames}프레임({r.UpFrames / 60f:0.0}초) → 도착 ({r.ReturnEnd.x:0.00}, {r.ReturnEnd.y:0.000}), 경사로 상승 접지 {r.UpGrounded * 100f:0.0}% ({r.UpRampFrames}프레임)");
            sb.AppendLine($"        끼임 프레임(30프레임 창 진행 <10%): 하강 {r.DownStuck} / 상승 {r.UpStuck}");
            sb.AppendLine($"        경사로 구간 평균 수평 속도: 하강 {r.DownRampSpeed:0.00} / 상승 {r.UpRampSpeed:0.00} m/s (평지 걷기 {bootstrap.PlayerController.walkSpeed:0.0}) — 내리막은 평지 속도 그대로, 오르막은 CharacterController 가 경사에 막혀 줄어든다");
            Log(sb);

            Assert.IsTrue(r.ReachedLanding, "경사로를 걸어 착지면(x≥12)까지 내려가지 못했다");
            Assert.GreaterOrEqual(r.DownRampSpeed, bootstrap.PlayerController.walkSpeed * 0.9f, $"경사로를 내려갈 때 수평 속도가 평지 걷기의 90% 미만이다 ({r.DownRampSpeed:0.00} m/s)");
            // 오르막은 CharacterController 가 경사에 막힌 수평 이동을 면 따라 미끄러뜨려 수평 속도가 줄어든다 (실측 3.5 = 평지의 78%) — 70% 미만이면 이상.
            Assert.GreaterOrEqual(r.UpRampSpeed, bootstrap.PlayerController.walkSpeed * 0.7f, $"경사로를 올라올 때 수평 속도가 평지 걷기의 70% 미만이다 ({r.UpRampSpeed:0.00} m/s)");
            Assert.AreEqual(-5f, r.LandingEnd.y, 0.15f, "착지면 높이(-5)에 서지 못했다");
            Assert.IsTrue(r.ReturnedOut, "경사로를 걸어 올라 지상(x<-1)으로 나오지 못했다");
            Assert.AreEqual(0f, r.ReturnEnd.y, 0.15f, "지상 높이(0)로 돌아오지 못했다");
            Assert.Greater(r.DownNormalShare, 0.5f, "경사로 위에서 지면 법선이 갱신되지 않는다 — 경사 접지(지면 평면 투영)가 돌지 않는다");
            Assert.GreaterOrEqual(r.DownGrounded, 0.95f, $"경사로 걷기 하강 중 접지 프레임 비율이 95% 미만이다 ({r.DownGrounded * 100f:0.0}%)");
            Assert.GreaterOrEqual(r.UpGrounded, 0.95f, $"경사로 걷기 상승 중 접지 프레임 비율이 95% 미만이다 ({r.UpGrounded * 100f:0.0}%)");
            Assert.AreEqual(0, r.DownStuck, "내려가다 끼였다");
            Assert.AreEqual(0, r.UpStuck, "올라오다 끼였다");
        }

        [UnityTest]
        public IEnumerator 입구_왕복_달리기도_경사로를_내려갔다_올라온다()
        {
            float legacy = LegacyFormulaRampGrounded(bootstrap.PlayerController.runSpeed, out int legacyFrames);
            yield return new WaitForFixedUpdate();

            var r = RunEntrance(run: true);

            var sb = new StringBuilder("[검증] 입구 왕복 — 달리기 (진짜 Tick, 7.5m/s)\n");
            sb.AppendLine($"        내려가기: {r.DownFrames}프레임({r.DownFrames / 60f:0.0}초) → 착지 ({r.LandingEnd.x:0.00}, {r.LandingEnd.y:0.000})");
            sb.AppendLine($"        경사로 하강 접지 비율 ({r.DownRampFrames}프레임): {r.DownGrounded * 100f:0.0}%   [비교: 예전 이동식 {legacy * 100f:0.0}% ({legacyFrames}프레임)]");
            sb.AppendLine($"        올라오기: {r.UpFrames}프레임({r.UpFrames / 60f:0.0}초) → 도착 ({r.ReturnEnd.x:0.00}, {r.ReturnEnd.y:0.000}), 상승 접지 {r.UpGrounded * 100f:0.0}% ({r.UpRampFrames}프레임)");
            sb.AppendLine($"        끼임 프레임: 하강 {r.DownStuck} / 상승 {r.UpStuck}");
            sb.AppendLine($"        경사로 구간 평균 수평 속도: 하강 {r.DownRampSpeed:0.00} / 상승 {r.UpRampSpeed:0.00} m/s (평지 달리기 {bootstrap.PlayerController.runSpeed:0.0})");
            Log(sb);

            Assert.IsTrue(r.ReachedLanding, "달려서 착지면까지 내려가지 못했다");
            Assert.GreaterOrEqual(r.DownRampSpeed, bootstrap.PlayerController.runSpeed * 0.9f, $"경사로를 달려 내려갈 때 수평 속도가 평지 달리기의 90% 미만이다 ({r.DownRampSpeed:0.00} m/s)");
            Assert.GreaterOrEqual(r.UpRampSpeed, bootstrap.PlayerController.runSpeed * 0.7f, $"경사로를 달려 올라올 때 수평 속도가 평지 달리기의 70% 미만이다 ({r.UpRampSpeed:0.00} m/s)");
            Assert.IsTrue(r.ReturnedOut, "달려서 지상으로 올라오지 못했다");
            Assert.AreEqual(-5f, r.LandingEnd.y, 0.2f);
            Assert.AreEqual(0f, r.ReturnEnd.y, 0.2f);
            Assert.GreaterOrEqual(r.DownGrounded, 0.90f, $"달리기 하강 접지 비율이 90% 미만이다 ({r.DownGrounded * 100f:0.0}%)");
            Assert.GreaterOrEqual(r.UpGrounded, 0.90f, $"달리기 상승 접지 비율이 90% 미만이다 ({r.UpGrounded * 100f:0.0}%) — 달려 오를 때 순 상승 속도가 눌림보다 커서 접지가 깜빡인다");
            Assert.AreEqual(0, r.DownStuck + r.UpStuck, "달리다 끼였다");
        }

        struct JumpEvent { public int Frame; public bool Grounded; }

        /// <summary>점프 입력을 준 프레임들에 대해 정점 높이(=이후 30프레임 y 최댓값 - 입력 직전 y)를 잰다. 지상 입력만 센다.</summary>
        static void CollectJumpApexes(RunLog log, List<JumpEvent> events, List<float> apexes, ref int groundedPresses)
        {
            foreach (var e in events)
            {
                if (!e.Grounded) continue;   // 공중에서 누른 것은 씹히는 게 맞다 (접지 유예 0.1초는 점프로 이미 썼다)
                groundedPresses++;
                if (e.Frame + 25 >= log.Frames) continue;   // 정점까지 기록이 모자라면 판정에서 뺀다
                float y0 = e.Frame == 0 ? log.Start.y : log.Pos[e.Frame - 1].y;
                float peak = y0;
                for (int i = e.Frame; i <= e.Frame + 30 && i < log.Frames; i++) peak = Mathf.Max(peak, log.Pos[i].y);
                apexes.Add(peak - y0);
            }
        }

        [UnityTest]
        public IEnumerator 경사로에서_점프_입력이_씹히지_않는다_정지_하강_상승_모두_정점_0점9미터_이상()
        {
            const float z = 31.5f;
            float jumpH = bootstrap.PlayerController.jumpHeight;
            var apexes = new List<float>();
            int groundedPresses = 0;
            var sb = new StringBuilder($"[검증] 경사로 위 점프 (jumpHeight {jumpH:0.00}m, 정점 = 이후 30프레임 최고 y - 입력 직전 y)\n");

            // (1) 경사로 중간에 가만히 서서 점프 3번 (60프레임 간격)
            {
                float rampY = rig.GroundY(6f, z, 3f);
                rig.Teleport(new Vector3(6f, rampY + 0.05f, z), 90f);
                rig.Idle(30);
                var events = new List<JumpEvent>();
                var log = rig.Drive(200, f =>
                {
                    bool press = f % 60 == 0;
                    if (press) events.Add(new JumpEvent { Frame = f, Grounded = rig.Cc.isGrounded });
                    return MoveInput.Hold(jump: press);
                });
                var a = new List<float>();
                int g = 0;
                CollectJumpApexes(log, events, a, ref g);
                sb.AppendLine($"        정지 점프: 지상 입력 {g}번 → 정점 [{string.Join(", ", a.ConvertAll(v => v.ToString("0.00")))}] m, 법선 y={rig.Player.GroundNormal.y:0.00}");
                apexes.AddRange(a);
                groundedPresses += g;
            }

            // (2) 걸어 내려가며 20프레임마다 점프 입력
            {
                float rampY = rig.GroundY(3.2f, z, 3f);
                rig.Teleport(new Vector3(3.2f, rampY + 0.05f, z), 90f);
                rig.Idle(20);
                var events = new List<JumpEvent>();
                var log = rig.Drive(300, f =>
                {
                    bool press = f % 20 == 0;
                    if (press) events.Add(new JumpEvent { Frame = f, Grounded = rig.Cc.isGrounded });
                    return MoveInput.Forward(jump: press);
                }, l => l.End.x >= 10.5f);
                var a = new List<float>();
                int g = 0;
                CollectJumpApexes(log, events, a, ref g);
                int airPresses = events.Count - events.FindAll(e => e.Grounded).Count;
                sb.AppendLine($"        걸어 내려가며: 입력 {events.Count}번(공중 {airPresses}번은 무시가 맞다) 중 지상 {g}번 → 정점 [{string.Join(", ", a.ConvertAll(v => v.ToString("0.00")))}] m");
                apexes.AddRange(a);
                groundedPresses += g;
            }

            // (3) 걸어 올라가며 20프레임마다 점프 입력 (달리기: 가장 가혹한 경우)
            {
                float rampY = rig.GroundY(10.5f, z, 3f);
                rig.Teleport(new Vector3(10.5f, rampY + 0.05f, z), 270f);
                rig.Idle(20);
                var events = new List<JumpEvent>();
                var log = rig.Drive(300, f =>
                {
                    bool press = f % 20 == 0;
                    if (press) events.Add(new JumpEvent { Frame = f, Grounded = rig.Cc.isGrounded });
                    return MoveInput.Forward(run: true, jump: press);
                }, l => l.End.x <= 2.5f);
                var a = new List<float>();
                int g = 0;
                CollectJumpApexes(log, events, a, ref g);
                sb.AppendLine($"        달려 올라가며: 입력 {events.Count}번 중 지상 {g}번 → 정점 [{string.Join(", ", a.ConvertAll(v => v.ToString("0.00")))}] m");
                apexes.AddRange(a);
                groundedPresses += g;
            }

            float min = float.PositiveInfinity;
            foreach (var v in apexes) min = Mathf.Min(min, v);
            sb.AppendLine($"        판정된 점프 {apexes.Count}번 (지상 입력 {groundedPresses}번), 최소 정점 {min:0.00}m");
            Log(sb);

            Assert.GreaterOrEqual(apexes.Count, 5, "판정할 점프가 너무 적다 (테스트 구성 문제)");
            Assert.GreaterOrEqual(min, 0.9f, $"경사로에서 점프가 낮거나 씹혔다 (최소 정점 {min:0.00}m)");
            yield return null;
        }

        // ═══ b. 구로 깎은 경사 굴 ═══

        /// <summary>
        /// 지표(y=0)에서 시작해 angle 도로 내려가는 구 굴을 판다. 바닥 평면이 x0 에서 지표와 만나게 축을 r/cos 만큼 띄워 시작해
        /// 입구가 매끈한 홈으로 열린다 (처음 몇 m 는 지붕 없는 홈, 그 뒤로 터널). 바닥 높이 y(x) = -(x-x0)·tan(angle).
        /// 반환: 끝 구 중심 x.
        /// </summary>
        float BuildSlopeTunnel(float x0, float z, float angleDeg, float horizontalLength, float radius, float step)
        {
            float a = angleDeg * Mathf.Deg2Rad;
            float tan = Mathf.Tan(a), cos = Mathf.Cos(a);
            float drop = horizontalLength * tan + radius / cos + 4f;
            rig.UniformMaterial(new Vector3(x0 - 3f, -drop, z - 4f), new Vector3(x0 + horizontalLength + 4f, 3f, z + 4f), BlockType.WeakStone);

            var from = new Vector3(x0, radius / cos, z);
            var to = new Vector3(x0 + horizontalLength, radius / cos - horizontalLength * tan, z);
            rig.CarveLine(from, to, radius, step);
            rig.Commit();
            return to.x;
        }

        [UnityTest]
        public IEnumerator 드릴_구로_판_경사_굴을_걸어_내려갔다_올라온다_25_30_35도()
        {
            var sb = new StringBuilder("[검증] 드릴 구(r=1.6) 경사 굴 왕복 (진짜 Tick, 걷기)\n");
            var failures = new List<string>();
            float[] angles = { 25f, 30f, 35f };
            float z = 10f;

            foreach (float angle in angles)
            {
                const float x0 = 20f, length = 14f;
                float endX = BuildSlopeTunnel(x0, z, angle, length, DrillR, 0.8f);
                yield return new WaitForFixedUpdate();

                // 실제로 파인 바닥 기울기 (중앙선 레이캐스트 — 이론 바닥 위 1m 에서 아래로 쏜다. 지붕 아래 구간은 위에서 쏘면 지표가 먼저 맞는다)
                float tanA = Mathf.Tan(angle * Mathf.Deg2Rad);
                float yA = rig.GroundY(x0 + 3f, z, -3f * tanA + 1f), yB = rig.GroundY(x0 + 9f, z, -9f * tanA + 1f);
                float measured = Mathf.Atan2(yA - yB, 6f) * Mathf.Rad2Deg;

                rig.Teleport(new Vector3(x0 - 3f, 0.1f, z), 90f);
                rig.Idle(20);
                var down = rig.Drive(1800, _ => MoveInput.Forward(), l => l.End.x >= endX - 1.5f);
                bool reached = down.End.x >= endX - 1.5f;
                float groundedDown = down.GroundedRatioInX(x0 + 0.5f, endX - 1.5f, out int downFrames);
                int stuckDown = down.StuckFrames(Vector3.right, WalkSpeed);
                float bottomY = down.End.y;
                var airDetail = new StringBuilder();
                var airRuns = down.AirborneRuns(x0 + 0.5f, endX - 1.5f, airDetail, 4);
                int longestAir = 0;
                foreach (int run in airRuns) longestAir = Mathf.Max(longestAir, run);
                float nySum = 0f; int nyCount = 0; float nyMin = 1f, zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
                for (int i = 0; i < down.Frames; i++)
                {
                    zMin = Mathf.Min(zMin, down.Pos[i].z); zMax = Mathf.Max(zMax, down.Pos[i].z);
                    if (down.Pos[i].x < x0 + 0.5f || down.Pos[i].x > endX - 1.5f || !down.Grounded[i]) continue;
                    nySum += down.NormalY[i]; nyCount++; nyMin = Mathf.Min(nyMin, down.NormalY[i]);
                }
                sb.AppendLine($"        [진단 {angle:0}도 하강] 접지가 끊긴 구간 {airRuns.Count}번 (최장 {longestAir}프레임), 접지 붙이기 누적 {bootstrap.PlayerController.GroundSnapCount}회, " +
                              $"접지 프레임의 밟은 면 법선 y 평균 {(nyCount > 0 ? nySum / nyCount : float.NaN):0.000} / 최소 {nyMin:0.000} (이론 {Mathf.Cos(angle * Mathf.Deg2Rad):0.000}), " +
                              $"옆으로 밀린 거리 z {zMin - z:+0.00;-0.00} ~ {zMax - z:+0.00;-0.00}m (똑바로 걸었다면 0)\n{airDetail}".TrimEnd());

                rig.Face(270f);
                var up = rig.Drive(2400, _ => MoveInput.Forward(), l => l.End.x <= x0 - 1.5f);
                bool outAgain = up.End.x <= x0 - 1.5f;
                float groundedUp = up.GroundedRatioInX(x0 + 0.5f, endX - 1.5f, out int upFrames);
                int stuckUp = up.StuckFrames(Vector3.left, WalkSpeed);

                sb.AppendLine($"        {angle:0}도 (실측 바닥 {measured:0.0}도, 구 {rig.SpheresCarved}개 누적, 못 깎은 고체 표본 {rig.SkippedSolid}): " +
                              $"내려가기 {down.Frames}프레임 → 끝 x={down.End.x:0.0} y={bottomY:0.00} (바닥 기대 y≈{-(down.End.x - x0) * Mathf.Tan(angle * Mathf.Deg2Rad):0.00}), 접지 {groundedDown * 100f:0.0}% ({downFrames}프레임), 끼임 {stuckDown}; " +
                              $"올라오기 {up.Frames}프레임 → x={up.End.x:0.0} y={up.End.y:0.00}, 접지 {groundedUp * 100f:0.0}% ({upFrames}프레임), 끼임 {stuckUp}");

                if (!reached) failures.Add($"{angle:0}도 굴 끝까지 못 내려감 (x={down.End.x:0.0}/{endX - 1.5f:0.0})");
                if (!outAgain) failures.Add($"{angle:0}도 굴에서 못 올라옴 (x={up.End.x:0.0})");
                else if (up.End.y < -0.3f) failures.Add($"{angle:0}도 굴에서 올라왔으나 y={up.End.y:0.00}");
                if (stuckDown + stuckUp > 0) failures.Add($"{angle:0}도 끼임 {stuckDown + stuckUp}프레임");
                if (zMax - zMin > 0.15f) failures.Add($"{angle:0}도 똑바로 걸었는데 옆으로 {zMax - zMin:0.00}m 밀렸다 (둥근 굴 바닥을 타고 벽으로 올라간다)");
                if (groundedDown < 0.90f) failures.Add($"{angle:0}도 하강 접지 {groundedDown * 100f:0.0}% < 90%");
                if (groundedUp < 0.90f) failures.Add($"{angle:0}도 상승 접지 {groundedUp * 100f:0.0}% < 90%");

                if (Mathf.Approximately(angle, 35f))
                {
                    // [비교] 접지 붙이기를 끄고 같은 굴을 한 번 더 — 붙이기가 하는 일의 크기를 숫자로 본다 (기록만)
                    var pc = bootstrap.PlayerController;
                    float savedSnap = pc.groundSnapDistance;
                    int snapsBefore = pc.GroundSnapCount;
                    pc.groundSnapDistance = 0f;
                    rig.Teleport(new Vector3(x0 - 3f, 0.1f, z), 90f);
                    rig.Idle(20);
                    var noSnap = rig.Drive(1800, _ => MoveInput.Forward(), l => l.End.x >= endX - 1.5f);
                    float noSnapGrounded = noSnap.GroundedRatioInX(x0 + 0.5f, endX - 1.5f, out int noSnapFrames);
                    int snapsDuringDown = pc.GroundSnapCount;
                    rig.Face(270f);
                    var noSnapUp = rig.Drive(2400, _ => MoveInput.Forward(), l => l.End.x <= x0 - 1.5f);
                    float noSnapUpGrounded = noSnapUp.GroundedRatioInX(x0 + 0.5f, endX - 1.5f, out int noSnapUpFrames);
                    pc.groundSnapDistance = savedSnap;
                    sb.AppendLine($"        [비교] 35도, 접지 붙이기 끔(groundSnapDistance=0): 하강 접지 {noSnapGrounded * 100f:0.0}% ({noSnapFrames}프레임) / 상승 접지 {noSnapUpGrounded * 100f:0.0}% ({noSnapUpFrames}프레임) " +
                                  $"← 켠 쪽 하강 {groundedDown * 100f:0.0}% / 상승 {groundedUp * 100f:0.0}% (끈 동안 붙이기 횟수 {snapsDuringDown - snapsBefore} 가 0 이어야 한다)");
                }

                z += 8f;
            }

            Log(sb);
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        // ═══ c. 곡괭이 한 줄 굴 (엎드리기) ═══

        const float TrenchWallX = 15f;     // 입구 트렌치 동쪽 벽
        const float LandingY = -5f;        // 착지면
        const float TrenchCenterZ = 31.5f;

        /// <summary>트렌치 동쪽 벽에서 +x 로 가는 곡괭이 한 줄 굴. eyeLevelRow: 눈높이 조준(바닥이 발 위 0.76m) / lowRow: 발 높이에 바닥을 한 줄 더.</summary>
        float BuildPickaxeLine(float spacing, float length, bool eyeLevelRow, bool lowRow)
        {
            float eyeY = LandingY + bootstrap.PlayerController.EyeHeight;   // 서서 눈높이(-3.44)
            rig.UniformMaterial(new Vector3(TrenchWallX - 1f, LandingY - 2f, TrenchCenterZ - 3f),
                                new Vector3(TrenchWallX + length + 3f, -0.5f, TrenchCenterZ + 3f), BlockType.WeakStone);
            if (eyeLevelRow)
                rig.CarveLine(new Vector3(TrenchWallX, eyeY, TrenchCenterZ), new Vector3(TrenchWallX + length, eyeY, TrenchCenterZ), PickaxeR, spacing);
            if (lowRow)
                rig.CarveLine(new Vector3(TrenchWallX, LandingY + PickaxeR, TrenchCenterZ), new Vector3(TrenchWallX + length, LandingY + PickaxeR, TrenchCenterZ), PickaxeR, spacing);
            rig.Commit();
            return TrenchWallX + length;
        }

        /// <summary>엎드린 채(Ctrl 유지) 굴 끝 근처까지 걸어 간다. 시작은 굴 입구 안쪽 startX, 발은 굴 바닥에 놓는다.</summary>
        RunLog ProneWalkTunnel(float startX, float endX, float spawnFootY, string label, StringBuilder sb, out int stuck)
        {
            // 일어선 채로 굴 안에 두면 천장에 박힌다 — 열린 착지면에서 먼저 엎드린 뒤 옮긴다.
            rig.Teleport(new Vector3(TrenchWallX - 1.5f, LandingY + 0.1f, TrenchCenterZ), 90f);
            rig.Idle(10, crouch: true);
            Assert.IsTrue(rig.Player.IsProne, "착지면에서 Ctrl 을 눌렀는데 엎드리지 않았다");

            rig.Teleport(new Vector3(startX, spawnFootY, TrenchCenterZ), 90f);
            rig.Idle(15, crouch: true);
            var log = rig.Drive(1500, _ => MoveInput.Forward(crouch: true), l => l.End.x >= endX);
            stuck = log.StuckFrames(Vector3.right, rig.Player.proneSpeed);
            sb.AppendLine($"        {label}: 엎드려 {startX:0.0}→{log.End.x:0.00} ({log.Frames}프레임 = {log.Frames / 60f:0.0}초, 목표 x≥{endX:0.0}), y {log.MinY():0.00}~{log.MaxY():0.00}, 끼임 {stuck}, 최종 {(rig.Player.IsProne ? "엎드림" : "섬")}");
            return log;
        }

        /// <summary>서서(Ctrl 안 누름) 굴 입구에서 걸어 들어간다 — 막히면 막힌 채로. 기록용.</summary>
        void StandingTryTunnel(float endX, string label, StringBuilder sb)
        {
            rig.Teleport(new Vector3(TrenchWallX - 1.5f, LandingY + 0.1f, TrenchCenterZ), 90f);
            rig.Idle(10);
            var log = rig.Drive(900, _ => MoveInput.Forward(), l => l.End.x >= endX);
            sb.AppendLine($"        {label}: 서서 걷기 → 도달 x={log.End.x:0.00} (목표 {endX:0.0}), y={log.End.y:0.00}, {log.Frames}프레임, 최종 {(rig.Player.IsProne ? "엎드림" : "섬")}");
        }

        [UnityTest]
        public IEnumerator 곡괭이_한_줄_굴은_엎드려서_끝까지_통과한다_눈높이_한_줄과_바닥_두_줄()
        {
            // 먼저 한 줄 굴이 정말 서서는 안 되는 굴인지 (지름 1.6 < 서기 캡슐 1.78) 수치로 본다
            var sb = new StringBuilder("[검증] 곡괭이 한 줄 굴 (r=0.8, 간격 0.4m, 길이 12m) — 엎드리기 통과\n");
            sb.AppendLine($"        캡슐: 서기 {rig.Cc.height:0.00}+skin*2 = {bootstrap.PlayerController.standHeight + bootstrap.PlayerController.skinWidth * 2f:0.00}m / 엎드림 {bootstrap.PlayerController.proneHeight + bootstrap.PlayerController.skinWidth * 2f:0.00}m, 굴 지름 {PickaxeR * 2f:0.00}m");

            // ── c1: 눈높이 조준 한 줄 (바닥이 발 위 0.76m 라 걸어 들어갈 수 없다 — 굴 바닥에 놓고 시작) ──
            float eyeY = LandingY + bootstrap.PlayerController.EyeHeight;
            float tubeFloor = eyeY - PickaxeR;
            sb.AppendLine($"        c1 눈높이 한 줄: 중심 y={eyeY:0.00}, 굴 바닥 y={tubeFloor:0.00} (착지면 {LandingY:0.0} 위 {tubeFloor - LandingY:0.00}m)");
            float endX = BuildPickaxeLine(0.4f, 12f, eyeLevelRow: true, lowRow: false);
            yield return new WaitForFixedUpdate();
            float floorAtStart = rig.GroundY(TrenchWallX + 1.5f, TrenchCenterZ, tubeFloor + 0.7f);
            sb.AppendLine($"        c1 굴 바닥 실측(레이캐스트): x={TrenchWallX + 1.5f:0.0} 에서 y={floorAtStart:0.000}, 못 깎은 고체 표본 {rig.SkippedSolid}");

            int stuck1;
            var c1 = ProneWalkTunnel(TrenchWallX + 1.5f, endX - 1.2f, floorAtStart + 0.02f, "c1 엎드려 통과", sb, out stuck1);
            bool c1Reached = c1.End.x >= endX - 1.2f;
            StandingTryTunnel(endX - 1.2f, "c1 서서(기록)", sb);

            // 엎드린 채 굴 안에서 Ctrl 을 뗀다 → 머리 위가 막혀 있으니 못 일어난다
            rig.Teleport(new Vector3(TrenchWallX - 1.5f, LandingY + 0.1f, TrenchCenterZ), 90f);
            rig.Idle(10, crouch: true);
            rig.Teleport(new Vector3(TrenchWallX + 3f, rig.GroundY(TrenchWallX + 3f, TrenchCenterZ, tubeFloor + 0.7f) + 0.02f, TrenchCenterZ), 90f);
            rig.Idle(10, crouch: true);
            rig.Idle(40, crouch: false);   // 놓는다
            bool proneAfterRelease = rig.Player.IsProne;
            sb.AppendLine($"        c1 굴 안에서 Ctrl 을 뗌: {(proneAfterRelease ? "여전히 엎드림(머리 위 막힘 — 정상)" : "일어섬(!)")}, 캡슐 높이 {rig.Cc.height:0.00}");

            // 엎드려서 입구 쪽으로 걸어 나온다 (-x). 입구 턱(0.76m)에서 떨어져 열린 곳에 닿으면 Ctrl 을 뗀 채로 일어서야 한다
            rig.Face(270f);
            var back = rig.Drive(900, _ => MoveInput.Forward(crouch: false), l => l.End.x <= TrenchWallX - 1.2f);
            rig.Idle(20, crouch: false);
            bool standsInOpen = !rig.Player.IsProne;
            sb.AppendLine($"        c1 Ctrl 뗀 채 입구로 나옴: {back.Frames}프레임 → x={back.End.x:0.00} y={back.End.y:0.00}, 열린 곳에서 {(standsInOpen ? "일어섬(정상)" : "여전히 엎드림(!)")}, 캡슐 높이 {rig.Cc.height:0.00}");

            // ── c2: 눈높이 줄 + 발 높이 줄 (바닥이 착지면과 같다: 걸어 들어간다) ──
            // 같은 월드에 이어서 판다 — 눈높이 줄은 이미 있고, 발 높이 줄만 더한다.
            rig.CarveLine(new Vector3(TrenchWallX, LandingY + PickaxeR, TrenchCenterZ), new Vector3(TrenchWallX + 12f, LandingY + PickaxeR, TrenchCenterZ), PickaxeR, 0.4f);
            rig.Commit();
            yield return new WaitForFixedUpdate();
            float floor2 = rig.GroundY(TrenchWallX + 3f, TrenchCenterZ, LandingY + 1.2f);
            sb.AppendLine($"        c2 두 줄(눈높이+발 높이): 굴 바닥 실측 y={floor2:0.000} (착지면 {LandingY:0.0}), 천장 y≈{eyeY + PickaxeR:0.00}");

            int stuck2;
            var c2 = ProneWalkTunnel(TrenchWallX + 1.5f, endX - 1.2f, floor2 + 0.02f, "c2 엎드려 통과", sb, out stuck2);
            bool c2Reached = c2.End.x >= endX - 1.2f;
            StandingTryTunnel(endX - 1.2f, "c2 서서(기록)", sb);

            // 두 줄 굴 한가운데에서 Ctrl 을 뗀다 → 천장이 충분히 높으면 일어서야 한다 (캡슐 1.78 < 천장 2.36)
            rig.Teleport(new Vector3(TrenchWallX - 1.5f, LandingY + 0.1f, TrenchCenterZ), 90f);
            rig.Idle(10, crouch: true);
            rig.Teleport(new Vector3(TrenchWallX + 4f, rig.GroundY(TrenchWallX + 4f, TrenchCenterZ, LandingY + 1.2f) + 0.02f, TrenchCenterZ), 90f);
            rig.Idle(10, crouch: true);
            rig.Idle(30, crouch: false);
            bool c2Stands = !rig.Player.IsProne;
            sb.AppendLine($"        c2 굴 안에서 Ctrl 을 뗌: {(c2Stands ? "일어섬" : "여전히 엎드림")} (머리 위 여유가 캡슐보다 크면 일어서야 한다), 캡슐 높이 {rig.Cc.height:0.00}");

            Log(sb);

            Assert.IsTrue(c1Reached, $"c1(눈높이 한 줄): 엎드려서 굴 끝까지 못 갔다 (x={c1.End.x:0.00}, 목표 {endX - 1.2f:0.0})");
            Assert.AreEqual(0, stuck1, "c1: 엎드려 가다 끼였다");
            Assert.IsTrue(proneAfterRelease, "c1: 머리 위가 막힌 굴 안에서 Ctrl 을 뗐는데 일어섰다 (천장을 뚫는다)");
            Assert.IsTrue(standsInOpen, "c1: 열린 곳으로 나왔는데 Ctrl 을 뗀 채 못 일어선다");
            Assert.IsTrue(c2Reached, $"c2(눈높이+발 높이 두 줄): 엎드려서 굴 끝까지 못 갔다 (x={c2.End.x:0.00})");
            Assert.AreEqual(0, stuck2, "c2: 엎드려 가다 끼였다");
            Assert.IsTrue(c2Stands, "c2: 천장이 충분히 높은 굴에서 Ctrl 을 떼도 못 일어선다 (HasHeadroom 이 과하게 막는다)");
        }

        // ═══ d. 울퉁불퉁한 바닥 ═══

        /// <summary>
        /// 바닥 줄(구 간격 spacing → 능선)과 머리 위 줄(연속, 능선 위에 점프할 높이를 남긴다)을 +x 로 판다.
        /// 반환: 바닥 높이 F (구 바닥의 가장 낮은 점).
        /// </summary>
        float BuildRidgeTunnel(float x0, float x1, float z, float floorY, float spacing)
        {
            rig.UniformMaterial(new Vector3(x0 - 3f, floorY - 3f, z - 4f), new Vector3(x1 + 3f, floorY + 8f, z + 4f), BlockType.WeakStone);
            // 바닥 줄: 구 간격이 벌어진 만큼 사이사이 바닥이 솟는다
            rig.CarveLine(new Vector3(x0, floorY + DrillR, z), new Vector3(x1, floorY + DrillR, z), DrillR, spacing);
            // 머리 위 줄: 연속 (간격 0.8) — 능선 위에 서도 점프(1.1m)할 천장 여유
            rig.CarveLine(new Vector3(x0, floorY + 2.8f, z), new Vector3(x1, floorY + 2.8f, z), DrillR, 0.8f);
            rig.Commit();
            return floorY;
        }

        /// <summary>중앙선 바닥 높이를 0.05m 간격으로 재 능선 높이(최대-최소)를 낸다. 양 끝 2m 는 뺀다.</summary>
        float MeasureRidgeHeight(float x0, float x1, float z, float floorY, out float lo, out float hi)
        {
            lo = float.PositiveInfinity; hi = float.NegativeInfinity;
            for (float x = x0 + 2f; x <= x1 - 2f; x += 0.05f)
            {
                float y = rig.GroundY(x, z, floorY + 2.0f);
                if (float.IsNaN(y)) continue;
                lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
            }
            return hi - lo;
        }

        [UnityTest]
        public IEnumerator 구가_겹쳐_능선이_생긴_굴_바닥을_걸어서_전진하고_높은_능선은_점프로도_넘는다()
        {
            var sb = new StringBuilder("[검증] 울퉁불퉁한 굴 바닥 (드릴 구 r=1.6 의 간격을 벌려 능선을 만든다. 구 사이 능선 높이 이론값 = r - sqrt(r²-(s/2)²))\n");
            var failures = new List<string>();

            // (간격, 이론 능선, z, 설명, 걷기 전진도 판정하나) — 가장 높은 능선은 걷기를 기록만 한다 (메쉬가 능선을 눕혀 걸어서도 넘을 수 있다)
            var cases = new (float spacing, float theory, float z, string label, bool walkJudged)[]
            {
                (1.9f, 1.6f - Mathf.Sqrt(1.6f * 1.6f - 0.95f * 0.95f), 12f, "낮은 능선", true),
                (2.5f, 1.6f - Mathf.Sqrt(1.6f * 1.6f - 1.25f * 1.25f), 24f, "높은 능선", true),
                (2.8f, 1.6f - Mathf.Sqrt(1.6f * 1.6f - 1.40f * 1.40f), 40f, "0.6m 급 능선", false),
            };

            const float x0 = 14f, x1 = 44f, floorY = -9f;   // x 경계 16/24/32/40 을 가로지른다
            foreach (var c in cases)
            {
                BuildRidgeTunnel(x0, x1, c.z, floorY, c.spacing);
                yield return new WaitForFixedUpdate();
                float ridge = MeasureRidgeHeight(x0, x1, c.z, floorY, out float lo, out float hi);

                float startX = x0 + 1.5f;
                float startY = rig.GroundY(startX, c.z, floorY + 2f);
                float length = 24f;
                int walkFrames = Mathf.CeilToInt(length / (WalkSpeed * MovementRig.Dt));

                // 걷기만 (점프 없음) — 정확히 "이상적 시간" 만큼 걷고 전진량을 기대치와 견준다
                rig.Teleport(new Vector3(startX, startY + 0.05f, c.z), 90f);
                rig.Idle(15);
                var walk = rig.Drive(walkFrames, _ => MoveInput.Forward());
                float walked = walk.Along(Vector3.right);
                int stuck = walk.StuckFrames(Vector3.right, WalkSpeed);
                walk.LongestAboveRun(out int aboveFrames);

                // 점프 (접지하면 바로 다시 뛴다 — 토끼뜀)
                rig.Teleport(new Vector3(startX, startY + 0.05f, c.z), 90f);
                rig.Idle(15);
                var hop = rig.Drive(walkFrames * 2, _ => MoveInput.Forward(jump: rig.Cc.isGrounded), l => l.End.x >= startX + length);
                float hopped = hop.Along(Vector3.right);

                sb.AppendLine($"        {c.label} (간격 {c.spacing:0.0}m, 이론 능선 {c.theory:0.00}m): 실측 능선 {ridge:0.00}m (바닥 y {lo:0.00}~{hi:0.00}) | " +
                              $"걷기 {walkFrames}프레임에 {walked:0.0}m/{length:0}m ({walked / length * 100f:0}%), 끼임 {stuck}, 천장 접촉 프레임 {aboveFrames}, y {walk.MinY():0.00}~{walk.MaxY():0.00} | " +
                              $"점프 토끼뜀 {hop.Frames}프레임에 {hopped:0.0}m, 최고 y {hop.MaxY():0.00}, 못 깎은 고체 {rig.SkippedSolid}");

                if (c.walkJudged && walked < 0.8f * length) failures.Add($"{c.label}: 걸어서 전진 {walked:0.0}m < 기대 {length:0}m 의 80%");
                if (c.walkJudged && stuck > 0) failures.Add($"{c.label}: 걷다 끼임 {stuck}프레임");
                if (hopped < 0.8f * length) failures.Add($"{c.label}: 점프로도 전진 {hopped:0.0}m < 80%");
            }

            Log(sb);
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        [UnityTest]
        public IEnumerator 바닥이_0점6미터_솟은_턱은_점프로_오르고_걷기는_기록만_한다()
        {
            // 구로는 못 만드는 정확한 턱: 바닥 평면이 x=30 에서 0.6m 올라간다 (표본 간격 0.5m 안에서 이어져 기울기 약 50도 — 걷기 한계 근처).
            // 구 능선(위 테스트)은 메쉬가 눕혀 걸어서 넘어지므로, "걷기 한계를 넘는 턱을 점프(1.1m)가 넘는가" 는 이쪽이 본다.
            const float f0 = -9f, ledge = 0.6f, stepX = 30f, z = 13f;
            var min = new Vector3(18f, -14f, 10f);
            var max = new Vector3(42f, -5.01f, 16f);
            rig.UniformMaterial(min, max, BlockType.WeakStone);
            rig.SetFloorProfile(min, max, x => x < stepX ? f0 : f0 + ledge);
            rig.Commit();
            yield return new WaitForFixedUpdate();

            float yLow = rig.GroundY(24f, z, f0 + 2f), yHigh = rig.GroundY(36f, z, f0 + 2f);

            rig.Teleport(new Vector3(24f, yLow + 0.05f, z), 90f);
            rig.Idle(15);
            var walk = rig.Drive(240, _ => MoveInput.Forward());

            rig.Teleport(new Vector3(24f, yLow + 0.05f, z), 90f);
            rig.Idle(15);
            var hop = rig.Drive(400, _ => MoveInput.Forward(jump: rig.Cc.isGrounded), l => l.End.x >= 38f);
            var settle = rig.Idle(60);   // 착지해서 멈출 때까지 기다린 뒤 높이를 본다 (뛰는 도중에 끊으면 공중 높이가 찍힌다)
            Vector3 hopEnd = settle.End;

            var sb = new StringBuilder("[검증] 바닥이 0.6m 솟은 턱 (정확한 평면 두 개, x=30 에서 0.6m 상승)\n");
            sb.AppendLine($"        낮은 바닥 y={yLow:0.000} / 높은 바닥 y={yHigh:0.000} (차 {yHigh - yLow:0.00}m, stepOffset 최대 {rig.Player.maxStepOffset:0.00}m, 점프 높이 {rig.Player.jumpHeight:0.00}m)");
            sb.AppendLine($"        걷기 240프레임: 끝 x={walk.End.x:0.00}, y={walk.End.y:0.000} → {(walk.End.y > yLow + 0.4f ? "걸어서 올랐다" : "턱 앞에서 막혔다")}");
            sb.AppendLine($"        점프(접지하면 바로 다시): {hop.Frames}프레임 → x={hop.End.x:0.00} 에서 멈추고 60프레임 기다린 뒤 y={hopEnd.y:0.000} (높은 바닥 {yHigh:0.000} + skin 0.04 기대)");
            Log(sb);

            Assert.AreEqual(ledge, yHigh - yLow, 0.1f, "전제: 턱 높이가 0.6m 근처여야 한다 (지형 쓰기가 어긋났다)");
            Assert.GreaterOrEqual(hop.End.x, 38f, "점프로 0.6m 턱을 못 넘었다");
            Assert.AreEqual(yHigh + 0.04f, hopEnd.y, 0.12f, "턱 위 바닥에 서지 못했다");
        }

        // ═══ e. 청크 경계 ═══

        struct SeamResult
        {
            public bool Reached;
            public int Stuck;
            public float MaxDy, Progress, GroundedRatio;
        }

        SeamResult WalkAndMeasure(Vector3 startFoot, float yaw, Vector3 dir, float distance, bool run = false)
        {
            rig.Teleport(startFoot, yaw);
            rig.Idle(20);
            float speed = run ? rig.Player.runSpeed : rig.Player.walkSpeed;
            int frames = Mathf.CeilToInt(distance / (speed * MovementRig.Dt) * 1.6f);
            var log = rig.Drive(frames, _ => MoveInput.Forward(run), l => l.Along(dir) >= distance);
            return new SeamResult
            {
                Reached = log.Along(dir) >= distance,
                Stuck = log.StuckFrames(dir, speed),
                MaxDy = log.MaxDy(),
                Progress = log.Along(dir),
                GroundedRatio = log.GroundedRatio(),
            };
        }

        [UnityTest]
        public IEnumerator 청크_경계_8미터_배수를_가로지르는_굴을_이음매에서_끊김없이_통과한다()
        {
            var sb = new StringBuilder("[검증] 청크 경계(8m 배수)를 가로지르는 굴 통과 — 바닥이 청크 y 경계(y=-16, -8) 위에 정확히 놓이는 경우 포함\n");
            var failures = new List<string>();

            // e1: x 방향 수평 굴 — 바닥 y=-16.0 (청크 y 경계 위) 에서 x 16/24/32/40/48 을 지난다
            {
                const float z = 44f, floorY = -16f, x0 = 12f, x1 = 52f;
                rig.UniformMaterial(new Vector3(x0 - 3f, floorY - 3f, z - 4f), new Vector3(x1 + 3f, floorY + 6f, z + 4f), BlockType.WeakStone);
                rig.CarveLine(new Vector3(x0, floorY + DrillR, z), new Vector3(x1, floorY + DrillR, z), DrillR, 0.8f);
                rig.Commit();
                yield return new WaitForFixedUpdate();
                float y = rig.GroundY(x0 + 2f, z, floorY + 1.5f);
                var r = WalkAndMeasure(new Vector3(x0 + 2f, y + 0.05f, z), 90f, Vector3.right, 34f);
                sb.AppendLine($"        e1 x 방향 수평(바닥 y={floorY}, x 경계 16/24/32/40/48): 도달 {r.Progress:0.0}/34m, 끼임 {r.Stuck}, 프레임당 최대 |Δy| {r.MaxDy * 1000f:0.0}mm, 접지 {r.GroundedRatio * 100f:0.0}%");
                if (!r.Reached) failures.Add($"e1 도달 실패 {r.Progress:0.0}m");
                if (r.Stuck > 0) failures.Add($"e1 끼임 {r.Stuck}");
                if (r.MaxDy > 0.10f) failures.Add($"e1 이음매 턱 |Δy| {r.MaxDy:0.000}m");
                if (r.GroundedRatio < 0.98f) failures.Add($"e1 접지 {r.GroundedRatio * 100f:0.0}%");
            }

            // e2: z 방향 수평 굴 — 바닥 y=-8.0 (청크 y 경계 위) 에서 z 8/16/24/32/40 을 지난다. 달리기로.
            {
                const float x = 58f, floorY = -8f, z0 = 6f, z1 = 46f;
                rig.UniformMaterial(new Vector3(x - 4f, floorY - 3f, z0 - 3f), new Vector3(x + 4f, floorY + 6f, z1 + 3f), BlockType.WeakStone);
                rig.CarveLine(new Vector3(x, floorY + DrillR, z0), new Vector3(x, floorY + DrillR, z1), DrillR, 0.8f);
                rig.Commit();
                yield return new WaitForFixedUpdate();
                float y = rig.GroundY(x, z0 + 2f, floorY + 1.5f);
                var r = WalkAndMeasure(new Vector3(x, y + 0.05f, z0 + 2f), 0f, Vector3.forward, 34f, run: true);
                sb.AppendLine($"        e2 z 방향 수평(바닥 y={floorY}, z 경계 8/16/24/32/40), 달리기: 도달 {r.Progress:0.0}/34m, 끼임 {r.Stuck}, 최대 |Δy| {r.MaxDy * 1000f:0.0}mm, 접지 {r.GroundedRatio * 100f:0.0}%");
                if (!r.Reached) failures.Add($"e2 도달 실패 {r.Progress:0.0}m");
                if (r.Stuck > 0) failures.Add($"e2 끼임 {r.Stuck}");
                if (r.MaxDy > 0.10f) failures.Add($"e2 이음매 턱 |Δy| {r.MaxDy:0.000}m");
                if (r.GroundedRatio < 0.98f) failures.Add($"e2 접지 {r.GroundedRatio * 100f:0.0}%");
            }

            // e3: 30도 내리막 — x 경계와 y 경계(-8, -16)를 같이 가로지른다
            {
                const float z = 22f, x0 = 6f, len = 36f;
                float endX = BuildSlopeTunnel(x0, z, 30f, len, DrillR, 0.8f);
                yield return new WaitForFixedUpdate();
                rig.Teleport(new Vector3(x0 - 3f, 0.1f, z), 90f);
                rig.Idle(20);
                var down = rig.Drive(2400, _ => MoveInput.Forward(), l => l.End.x >= endX - 1.5f);
                float grounded = down.GroundedRatioInX(x0 + 0.5f, endX - 1.5f, out int n);
                int stuck = down.StuckFrames(Vector3.right, WalkSpeed);
                bool reached = down.End.x >= endX - 1.5f;
                sb.AppendLine($"        e3 30도 내리막 36m (x 경계 8/16/24/32/40, y 경계 -8/-16 통과): 도달 x={down.End.x:0.0}/{endX - 1.5f:0.0}, 끝 y={down.End.y:0.00}, 끼임 {stuck}, 접지 {grounded * 100f:0.0}% ({n}프레임), 못 깎은 고체 {rig.SkippedSolid}");
                if (!reached) failures.Add($"e3 도달 실패 x={down.End.x:0.0}");
                if (stuck > 0) failures.Add($"e3 끼임 {stuck}");
                if (grounded < 0.90f) failures.Add($"e3 접지 {grounded * 100f:0.0}%");
            }

            Log(sb);
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        // ═══ f. 천장이 서서히 낮아지는 굴 ═══

        /// <summary>바닥은 평평하고(F) 반지름이 r0 → r1 로 서서히 줄어드는 구 줄 (천장 3.2m → 2r1). 끝 4m 는 r1 유지.</summary>
        void BuildTaperTunnel(float x0, float z, float floorY, float r0, float r1, float taperLength, float holdLength)
        {
            float x1 = x0 + taperLength + holdLength;
            rig.UniformMaterial(new Vector3(x0 - 3f, floorY - 3f, z - 4f), new Vector3(x1 + 3f, floorY + 6f, z + 4f), BlockType.WeakStone);
            const float step = 0.4f;
            int n = Mathf.CeilToInt((taperLength + holdLength) / step);
            for (int i = 0; i <= n; i++)
            {
                float x = x0 + i * step;
                float t = Mathf.Clamp01((x - x0) / taperLength);
                float r = Mathf.Lerp(r0, r1, t);
                rig.Carve(new Vector3(x, floorY + r, z), r);
            }
            rig.Commit();
        }

        [UnityTest]
        public IEnumerator 천장이_서서히_낮아지는_굴에서_동적_stepOffset이_전진을_끊지_않는다()
        {
            var sb = new StringBuilder("[검증] 천장이 서서히 낮아지는 굴 (바닥 평평, 천장 3.2m → 2.0m, 12m 에 걸쳐 + 끝 4m 유지) — 진짜 Tick\n");
            var failures = new List<string>();
            var p = rig.Player;

            const float x0 = 20f, floorY = -10f, taper = 12f, hold = 4f;
            float length = taper + hold - 1f;

            // 세 가지 stepOffset 정책을 같은 굴에서 비교한다: 동적(기본) / 0.3 고정 / 0.5 고정. 판정은 동적만, 나머지는 기록.
            var policies = new (string label, float min, float max, float z)[]
            {
                ("동적(기본 0.05~0.3)", p.minStepOffset, p.maxStepOffset, 8f),
                ("0.3 고정", 0.3f, 0.3f, 20f),
                ("0.5 고정", 0.5f, 0.5f, 44f),
            };
            float savedMin = p.minStepOffset, savedMax = p.maxStepOffset;

            foreach (var pol in policies)
            {
                BuildTaperTunnel(x0, pol.z, floorY, 1.6f, 1.0f, taper, hold);
                yield return new WaitForFixedUpdate();
                float y = rig.GroundY(x0 + 0.5f, pol.z, floorY + 1.5f);

                p.minStepOffset = pol.min;
                p.maxStepOffset = pol.max;
                rig.Teleport(new Vector3(x0 + 0.5f, y + 0.05f, pol.z), 90f);
                rig.Idle(15);

                float minStep = float.PositiveInfinity, maxStep = 0f;
                int frames = Mathf.CeilToInt(length / (WalkSpeed * MovementRig.Dt) * 1.5f);
                var log = rig.Drive(frames, _ => MoveInput.Forward(), l =>
                {
                    float so = rig.Cc.stepOffset;
                    minStep = Mathf.Min(minStep, so); maxStep = Mathf.Max(maxStep, so);
                    return l.End.x >= x0 + 0.5f + length;
                });
                int aboveRun = log.LongestAboveRun(out int aboveTotal);
                float advanced = log.Along(Vector3.right);
                int stuck = log.StuckFrames(Vector3.right, WalkSpeed);
                sb.AppendLine($"        {pol.label}: {log.Frames}프레임에 {advanced:0.00}/{length:0.0}m (이상적 {Mathf.CeilToInt(length / (WalkSpeed * MovementRig.Dt))}프레임), " +
                              $"stepOffset {minStep:0.00}~{maxStep:0.00}, 천장 접촉(Above) {aboveTotal}프레임 중 최장 연속 {aboveRun}, 끼임 {stuck}, 접지 {log.GroundedRatio() * 100f:0.0}%, 못 깎은 고체 {rig.SkippedSolid}");

                // 판정은 "전진이 끊기지 않는가" 다. CollisionFlags.Above 는 천장 여유 0.18~0.22m 인 좁은 끝에서 캡슐 머리가 천장 접촉 여유 안에
                // 들어가면 켜진다 — 0.3 고정·0.5 고정에서도 같은 프레임 수가 나오고 전진은 이상적 프레임 수 그대로라(위 로그)
                // "Above 가 뜬다" 자체는 막힘이 아니다. 그래서 Above 는 기록만 하고, 막힘의 증거인 전진 지연·끼임만 단언한다.
                if (pol.label.StartsWith("동적"))
                {
                    if (advanced < length - 0.3f) failures.Add($"동적 stepOffset: 전진 {advanced:0.00}m < {length - 0.3f:0.0}m");
                    if (log.Frames > Mathf.CeilToInt(length / (WalkSpeed * MovementRig.Dt) * 1.15f)) failures.Add($"동적 stepOffset: {log.Frames}프레임 걸림 (이상적의 115% 초과 — 천장에 걸려 느려졌다)");
                    if (stuck > 0) failures.Add($"동적 stepOffset: 끼임 {stuck}프레임");
                }
            }
            p.minStepOffset = savedMin;
            p.maxStepOffset = savedMax;

            // 더 낮은 끝 (천장 1.9 = 캡슐 1.78 + 0.12): 기록만 — 천장이 몸에 바싹 붙는 굴에서도 도달하는지
            {
                const float z = 56f;
                BuildTaperTunnel(x0, z, floorY, 1.6f, 0.95f, taper, hold);
                yield return new WaitForFixedUpdate();
                float y = rig.GroundY(x0 + 0.5f, z, floorY + 1.5f);
                rig.Teleport(new Vector3(x0 + 0.5f, y + 0.05f, z), 90f);
                rig.Idle(15);
                var log = rig.Drive(900, _ => MoveInput.Forward(), l => l.End.x >= x0 + 0.5f + length);
                log.LongestAboveRun(out int aboveTotal);
                sb.AppendLine($"        [기록] 끝 천장 1.9m(동적): {log.Frames}프레임에 {log.Along(Vector3.right):0.00}/{length:0.0}m, Above {aboveTotal}프레임, 끼임 {log.StuckFrames(Vector3.right, WalkSpeed)}");
            }

            Log(sb);
            Assert.IsEmpty(failures, string.Join(" / ", failures));
        }

        // ═══ g. 맵 바닥과 경계 케이지 ═══

        [UnityTest]
        public IEnumerator 맵_바닥_파괴불가_암반_위에_서고_경계_케이지_밖으로_못_나간다()
        {
            var sb = new StringBuilder("[검증] 맵 바닥(깊이 62~63 파괴 불가 암반)과 경계 케이지\n");

            // 지도 모서리(1.2, 1.2)에 드릴 구로 수직 갱도를 맵 바닥(y=-62)까지 판다
            const float cx = 1.2f, cz = 1.2f;
            rig.UniformMaterial(new Vector3(-0.5f, -61.9f, -0.5f), new Vector3(4.5f, 0.2f, 4.5f), BlockType.WeakStone);
            for (float y = 0.4f; y >= -60.6f; y -= 0.8f) rig.Carve(new Vector3(cx, y, cz), DrillR);
            rig.Carve(new Vector3(cx, -60.6f, cz), DrillR);
            rig.Commit();
            yield return new WaitForFixedUpdate();
            sb.AppendLine($"        갱도: 구 {rig.SpheresCarved}개, 못 깎은 고체 표본 {rig.SkippedSolid} (바닥 암반 표본 포함 — 0 이 아니어도 정상)");

            // 지표 위에서 떨어뜨린다 (낙하 하한 -40 m/s)
            rig.Teleport(new Vector3(cx, 1.5f, cz), 270f);
            var fall = rig.Drive(600, _ => MoveInput.Hold(), l => l.Pos.Count > 30 && l.Grounded[l.Frames - 1] && l.Frames > 60);
            float landY = fall.End.y;
            float fallMinY = fall.MinY();
            sb.AppendLine($"        낙하: {fall.Frames}프레임({fall.Frames / 60f:0.0}초) → 착지 y={landY:0.000} (바닥 암반 윗면 -62.0 + skin 0.04 기대), 최저 y={fallMinY:0.000}");

            // 구석으로 민다: -x, -z, 대각선, 달리기
            float minX = float.PositiveInfinity, minZ = float.PositiveInfinity;
            void Push(float yaw, bool run, int frames)
            {
                rig.Face(yaw);
                var l = rig.Drive(frames, _ => MoveInput.Forward(run), null);
                foreach (var pos in l.Pos) { minX = Mathf.Min(minX, pos.x); minZ = Mathf.Min(minZ, pos.z); }
            }
            Push(270f, false, 150);   // -x
            Push(180f, false, 150);   // -z
            Push(225f, true, 150);    // 대각선 달리기
            Push(270f, true, 100);
            Push(180f, true, 100);
            float endY = rig.Player.transform.position.y;
            sb.AppendLine($"        구석 밀기 후 최소 x={minX:0.000}, 최소 z={minZ:0.000} (캡슐 반지름 0.35 + skin 0.04 = {0.39f:0.00} 근처가 기대, 0 미만이면 케이지 밖), 끝 y={endY:0.000}");

            // 같은 구석에서 점프를 계속 눌러도 케이지를 못 넘는다
            rig.Face(225f);
            var hop = rig.Drive(240, _ => MoveInput.Forward(run: true, jump: rig.Cc.isGrounded));
            float hopMinX = float.PositiveInfinity, hopMinZ = float.PositiveInfinity, hopMinY = float.PositiveInfinity;
            foreach (var pos in hop.Pos) { hopMinX = Mathf.Min(hopMinX, pos.x); hopMinZ = Mathf.Min(hopMinZ, pos.z); hopMinY = Mathf.Min(hopMinY, pos.y); }
            sb.AppendLine($"        점프 연타 후 최소 x={hopMinX:0.000}, z={hopMinZ:0.000}, 최저 y={hopMinY:0.000}");

            // [기록] 지표(y=0)에서 맵 동쪽·북쪽·남쪽 가장자리로 걸어 나가면 어떻게 되나 — 케이지 벽 윗면은 지표(y=0)에서 끊긴다(VoxelWorld.BuildBoundaryCage).
            // 지상 평지는 서쪽(x<0) 한쪽에만 깔려 있다. 결과는 기록만 하고 단언하지 않는다 (케이지는 이 갈래의 소유가 아니다).
            var edges = new (string label, Vector3 start, float yaw, Vector3 dir)[]
            {
                ("동쪽(+x)", new Vector3(60f, 0.1f, 31.5f), 90f, Vector3.right),
                ("북쪽(+z)", new Vector3(32f, 0.1f, 60f), 0f, Vector3.forward),
                ("남쪽(-z)", new Vector3(32f, 0.1f, 4f), 180f, Vector3.back),
            };
            foreach (var e in edges)
            {
                rig.Teleport(e.start, e.yaw);
                rig.Idle(20);
                var walk = rig.Drive(420, _ => MoveInput.Forward(run: true));
                float along = Vector3.Dot(walk.End - e.start, e.dir);
                sb.AppendLine($"        [기록] 지표에서 {e.label} 가장자리로 달리기 420프레임: 진행 {along:0.0}m (맵 가장자리까지 4m), 끝 y={walk.End.y:0.0} → {(walk.End.y < -3f ? "맵 밖으로 떨어졌다" : "지표에 남았다")}");
            }
            Log(sb);

            Assert.AreEqual(-62f + 0.04f, landY, 0.12f, "맵 바닥 암반 윗면(-62) 위에 서지 못했다");
            Assert.Greater(fallMinY, -62.3f, "맵 바닥 암반을 뚫고 내려갔다");
            Assert.GreaterOrEqual(minX, -0.01f, "경계 케이지 x=0 을 뚫고 나갔다");
            Assert.GreaterOrEqual(minZ, -0.01f, "경계 케이지 z=0 을 뚫고 나갔다");
            Assert.GreaterOrEqual(hopMinX, -0.01f, "점프 연타로 케이지 x=0 밖으로 나갔다");
            Assert.GreaterOrEqual(hopMinZ, -0.01f, "점프 연타로 케이지 z=0 밖으로 나갔다");
            Assert.Greater(hopMinY, -62.3f, "점프 연타 중 바닥 암반 아래로 빠졌다");
        }

        // ═══ 접지 붙이기 질의 마스크 ═══

        [UnityTest]
        public IEnumerator 접지_붙이기_질의는_플레이어와_충돌하지_않는_수레_레이어를_지면으로_잡지_않는다()
        {
            // 물리 질의는 레이어 충돌 행렬을 안 본다. 접지 붙이기가 ~0 으로 쏘면 플레이어와 충돌하지 않게 해 둔 수레(레이어 9)를 지면으로 잡는다.
            int mask = rig.Player.GroundQueryMask;
            int own = rig.Player.gameObject.layer;
            Debug.Log($"[검증] 접지 붙이기 질의 마스크: 플레이어 레이어 {own}, 수레 레이어 {Minecart.CartLayer}, 마스크 0x{mask:X8} " +
                      $"(수레 레이어 {(((mask >> Minecart.CartLayer) & 1) == 1 ? "포함(!)" : "제외")}, Default 레이어 {((mask & 1) == 1 ? "포함" : "제외(!)")})");

            Assert.AreEqual(Minecart.PlayerLayer, own, "전제: 플레이어는 수레와 짝을 이룬 레이어(8)에 있어야 한다 (GameBootstrap 이 건다)");
            Assert.AreEqual(0, (mask >> Minecart.CartLayer) & 1, "접지 붙이기가 플레이어와 충돌하지 않는 수레 레이어를 지면으로 본다");
            Assert.AreEqual(1, mask & 1, "지형·지면이 있는 Default 레이어가 접지 붙이기 마스크에 없다");
            yield return null;
        }

        // ═══ h. Tick CPU 비용 ═══

        [UnityTest]
        public IEnumerator Tick_한_번의_CPU_비용을_잰다_평균과_최악()
        {
            var sb = new StringBuilder("[검증] FirstPersonController.Tick CPU 비용 (경과 시간, 마이크로초)\n");
            double freq = Stopwatch.Frequency / 1e6;   // tick → µs 환산용 (1 µs 당 tick 수)

            // worst = 가비지 컬렉션이 끼지 않은 틱 중 최악, worstAny = GC 가 낀 틱까지 포함한 최악 (에디터의 GC 한 번이 20ms 대 스파이크를 만든다)
            (double avg, double p99, double worst, double worstAny, int gcTicks, double bytesPerTick) Measure(Func<int, MoveInput> script, int frames)
            {
                for (int w = 0; w < 300; w++) { var i = script(w); rig.Player.Tick(i.Move, i.Run, i.Jump, i.Crouch, MovementRig.Dt); }   // 워밍업(JIT)
                var times = new double[frames];
                double worstClean = 0, worstAny = 0;
                int gcTicks = 0;
                long bytes0 = GC.GetAllocatedBytesForCurrentThread();
                for (int f = 0; f < frames; f++)
                {
                    var i = script(f);
                    int gc0 = GC.CollectionCount(0);
                    long t0 = Stopwatch.GetTimestamp();
                    rig.Player.Tick(i.Move, i.Run, i.Jump, i.Crouch, MovementRig.Dt);
                    double us = (Stopwatch.GetTimestamp() - t0) / freq;
                    times[f] = us;
                    if (us > worstAny) worstAny = us;
                    if (GC.CollectionCount(0) != gc0) gcTicks++;
                    else if (us > worstClean) worstClean = us;
                }
                double bytesPerTick = (GC.GetAllocatedBytesForCurrentThread() - bytes0) / (double)frames;
                double sum = 0;
                foreach (var t in times) sum += t;
                Array.Sort(times);
                return (sum / frames, times[(int)(frames * 0.99)], worstClean, worstAny, gcTicks, bytesPerTick);
            }

            // 1) 지상 평지 걷기 (300프레임마다 뒤돌아 왕복 — 지상 평지 x<0 안에 머문다)
            rig.Teleport(new Vector3(-40f, 0.1f, 31.5f), 90f);
            rig.Idle(30);
            Func<int, MoveInput> pace = f =>
            {
                if (f % 300 == 0) rig.Face((f / 300) % 2 == 0 ? 90f : 270f);
                return MoveInput.Forward();
            };
            var flat = Measure(pace, 2000);
            sb.AppendLine($"        지상 걷기 2000틱: 평균 {flat.avg:0.0} µs / p99 {flat.p99:0.0} µs / 최악(GC 제외) {flat.worst:0.0} µs / 최악(GC 포함) {flat.worstAny:0.0} µs, GC 낀 틱 {flat.gcTicks}, 틱당 할당 {flat.bytesPerTick:0.0} B");

            // 2) 경사 굴 (접지 투영 + 지면 법선 + 천장 측정 + 접지 붙이기). 굴 끝(막다른 벽)에 닿지 않게 걷는 거리보다 길게 판다.
            float endX = BuildSlopeTunnel(20f, 10f, 30f, 30f, DrillR, 0.8f);
            yield return new WaitForFixedUpdate();
            rig.Teleport(new Vector3(17f, 0.1f, 10f), 90f);
            rig.Idle(30);
            var slope = Measure(f => MoveInput.Forward(), 400);
            sb.AppendLine($"        경사 굴 걷기 400틱: 평균 {slope.avg:0.0} µs / p99 {slope.p99:0.0} µs / 최악(GC 제외) {slope.worst:0.0} µs / 최악(GC 포함) {slope.worstAny:0.0} µs, GC 낀 틱 {slope.gcTicks}, 틱당 할당 {slope.bytesPerTick:0.0} B (끝 x={rig.Player.transform.position.x:0.0}, 굴 끝 {endX:0.0})");

            // 3) 엎드림 토글 (HasHeadroom 의 OverlapCapsule 포함) — 열린 지상에서 15프레임마다 Ctrl 을 눌렀다 뗀다
            rig.Teleport(new Vector3(-40f, 0.1f, 31.5f), 90f);
            rig.Idle(30);
            var toggle = Measure(f =>
            {
                if (f % 300 == 0) rig.Face((f / 300) % 2 == 0 ? 90f : 270f);
                return MoveInput.Forward(crouch: (f / 15) % 2 == 0);
            }, 1200);
            sb.AppendLine($"        엎드림 토글 1200틱(15프레임마다): 평균 {toggle.avg:0.0} µs / p99 {toggle.p99:0.0} µs / 최악(GC 제외) {toggle.worst:0.0} µs / 최악(GC 포함) {toggle.worstAny:0.0} µs, GC 낀 틱 {toggle.gcTicks}, 틱당 할당 {toggle.bytesPerTick:0.0} B");
            sb.AppendLine("        (최악 값은 같은 PC 에서 다른 Unity/빌드가 CPU 를 나눠 쓸 때 스케줄링 정지로 10~30ms 씩 튄다 — GC 가 안 낀 틱에서도 나온다. 그래서 판정은 평균과 p99 로 한다. 최악은 기록만.)");

            Log(sb);

            // 판정: 60fps 한 프레임(16,667µs)의 3% 인 500µs 를 평균 상한으로, p99 는 한 프레임의 12%(2ms)를 상한으로 본다.
            Assert.Less(flat.avg, 500.0, $"지상 걷기 Tick 평균이 500µs 를 넘는다 ({flat.avg:0.0}µs)");
            Assert.Less(slope.avg, 500.0, $"경사 굴 Tick 평균이 500µs 를 넘는다 ({slope.avg:0.0}µs)");
            Assert.Less(toggle.avg, 500.0, $"엎드림 토글 Tick 평균이 500µs 를 넘는다 ({toggle.avg:0.0}µs)");
            Assert.Less(Mathf.Max((float)flat.p99, (float)slope.p99, (float)toggle.p99), 2000f, "Tick 의 p99 가 2ms 를 넘는다");
            Assert.AreEqual(0.0, flat.bytesPerTick + slope.bytesPerTick + toggle.bytesPerTick, 64.0, "Tick 이 틱마다 힙을 할당한다 (평지·경사·토글 합 64B 초과)");
        }
    }
}
