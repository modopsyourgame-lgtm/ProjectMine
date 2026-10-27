using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using ProjectMine.Game;
using ProjectMine.Items;
using ProjectMine.Save;
using ProjectMine.Voxel;
using ProjectMine.World;
using UnityEngine;
using UnityEngine.TestTools;

namespace ProjectMine.Tests
{
    /// <summary>
    /// **입구 확장의 통과/불통** — 진짜 GameBootstrap 지형(입구 트렌치 + 경사로 박스 + 끝 벽)에서, 차량 충돌 크기와 같은 CharacterController 스탠드인 캡슐을
    /// 지상에서 +X 로 몰아 트렌치를 내려가 착지 끝 벽(x=15)을 지나 **광산 안(x ≥ 17)** 에 닿는지 본다:
    ///   1단계: ATV·트럭 둘 다 끝 벽에서 막힌다 / 2단계: ATV 만 들어간다 / 3단계: 둘 다 들어간다 (트렌치 폭 3.0 을 트럭이 지나는 증명이기도 하다).
    /// 스탠드인은 차량 모터가 아니다 — <see cref="VehicleSpec"/> 의 반지름·높이·skin·slopeLimit 만 같은 중력 + 수평 이동 캡슐이다 (모터는 차량 단계 몫).
    /// 막힘 판정은 스톨(30프레임 진행 &lt; 10%)이다 — 플레이어/수레 이동 테스트의 <c>StuckFrames</c> 와 같은 기준.
    /// 경계: 문 폭·높이를 한 치수씩 바꿔 파고(<see cref="FreshDoor"/>) 실제 통과 임계가 충돌 유효 폭 E 가 아니라 2r (높이는 CC 높이) 임을 못 박는다 — E 는 보수적 설계 기준이다.
    /// 그 밖에: 설치물이 막으면 상점 구매가 거부되고(사유·돈·밀도 불변) 철거하면 돈 차감 + 광석 지급으로 성공하는 통합, 세이브 왕복 뒤 같은 통과 결과.
    /// 문 모양 자체(폭·높이·바닥)는 EditMode 의 EntranceExpanderTests, 상점 UI 는 EntranceShopTests 가 본다.
    /// </summary>
    public class EntrancePassageTests
    {
        // ── 스탠드인 캡슐 ───────────────────────────────────────────────

        const float Dt = 1f / 60f;
        const float Gravity = -22f;
        const float StartX = -3f;      // 지상 평지, 트렌치 시작(x=2) 5m 전
        const float LaneZ = 31.5f;     // 트렌치/문 중심
        const float ReachX = 17f;      // "광산 안에 들어갔다" — 끝 벽(15) 2m 뒤, 문 끝(18.5)에서 1.5m 앞
        const float WalkSpeed = 5f;    // 모든 시험이 같은 속도로 비교한다

        /// <summary>
        /// 차량 충돌 크기의 CharacterController 하나 + 중력. 이동식은 FirstPersonController 가 아니라 "수평 속도 + 세로 속도" 를 Move 에 주는 가장 단순한 형태다
        /// (경사 붙이기·접지 유예 없음) — 통과/불통은 캡슐 크기만의 문제여야 한다. stepOffset 은 문턱 규칙과 무관하게 작게 둔다 (0.3, 설계 권장 하한).
        /// </summary>
        sealed class StandIn
        {
            public readonly VehicleKind Kind;
            public readonly GameObject Go;
            public readonly CharacterController Cc;
            float vy;

            public StandIn(VehicleKind kind, Transform parent)
            {
                Kind = kind;
                Go = new GameObject($"StandIn_{VehicleSpec.DisplayName(kind)}");
                Go.transform.SetParent(parent, false);
                Cc = Go.AddComponent<CharacterController>();
                Cc.skinWidth = VehicleSpec.SkinWidth(kind);
                Cc.radius = VehicleSpec.ControllerRadius(kind);
                Cc.height = VehicleSpec.ControllerHeight(kind);
                Cc.center = new Vector3(0f, Cc.height * 0.5f, 0f);   // 발바닥이 원점 (수레·플레이어와 같다)
                Cc.slopeLimit = VehicleSpec.MaxSlopeDegrees;
                Cc.stepOffset = 0.3f;
            }

            public Vector3 Foot => Go.transform.position;

            /// <summary>CC 를 껐다 켜며 옮긴다 (켜진 채 transform 대입은 다음 Move 가 옛 자리로 되돌린다).</summary>
            public void Place(Vector3 foot)
            {
                Cc.enabled = false;
                Go.transform.position = foot;
                Cc.enabled = true;
                Physics.SyncTransforms();
                vy = 0f;
            }

            public void Tick(Vector3 horizontalVelocity)
            {
                vy = Mathf.Max(vy + Gravity * Dt, -40f);
                if (Cc.isGrounded && vy < 0f) vy = -2f;
                Cc.Move((horizontalVelocity + Vector3.up * vy) * Dt);
            }
        }

        struct Passage
        {
            public bool Reached, Stalled;
            public int Frames, ReachFrame, StallFrame;
            public Vector3 End;
            public float MaxX;
            public int LandingFrame;   // 경사로 아래(착지 시작 x=11 + 0.5)에 닿은 프레임 (-1 이면 못 닿음)

            public override string ToString() =>
                Reached ? $"도달 x={End.x:0.00} (프레임 {ReachFrame}, 착지 도착 프레임 {LandingFrame})"
                : Stalled ? $"막힘 x={End.x:0.00} y={End.y:0.00} (최대 x {MaxX:0.00}, 스톨 프레임 {StallFrame}, 착지 도착 프레임 {LandingFrame})"
                : $"시간 초과 x={End.x:0.00}";
        }

        GameObject bootstrapGo;
        GameBootstrap bootstrap;
        string savePath;

        VoxelWorld World => bootstrap.World;
        MachineYard Yard => bootstrap.Yard;
        Inventory Inv => bootstrap.Inventory;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            Time.captureDeltaTime = Dt;
            savePath = Path.Combine(Path.GetTempPath(), $"projectmine-passage-{Random.Range(100000, 999999)}.json");
            bootstrapGo = new GameObject("Bootstrap");
            bootstrap = bootstrapGo.AddComponent<GameBootstrap>();
            yield return null;

            bootstrap.PlayerController.enabled = false;
            bootstrap.Miner.enabled = false;
            bootstrap.Panning.enabled = false;
            bootstrap.Interactor.enabled = false;
            bootstrap.Cheats.enabled = false;
            bootstrap.Pause.enabled = false;
            bootstrap.Yard.enabled = false;   // 0.25초 지지 소실 스윕이 무대 사이에 끼지 않게
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Time.captureDeltaTime = 0f;
            if (bootstrapGo != null) Object.Destroy(bootstrapGo);
            if (savePath != null && File.Exists(savePath)) File.Delete(savePath);
            yield return null;
        }

        EntranceContext Ctx() => new EntranceContext
        {
            Inventory = Inv, Ore = bootstrap.Miner.Ore,
            Protection = Yard, InstallNameAt = Yard.BlockingInstallName,
        };

        /// <summary>단계를 순서대로 (산 것과 같은 길로) 판다. 바뀐 청크의 메쉬·콜라이더를 지금 만들고 물리 장면에 반영한다.</summary>
        IEnumerator ExpandTo(int stage)
        {
            for (int s = World.EntranceStage + 1; s <= stage; s++)
            {
                var plan = EntranceExpander.TryExpand(World, s, Ctx());
                Assert.IsTrue(plan.Applied, $"{s}단계를 못 팠다: {plan.Reason}");
            }
            yield return Settle();
        }

        /// <summary>지형을 바꾼 뒤 물리 질의 전에 거치는 3단 — 메쉬/콜라이더 재생성, 변환 동기화, 고정 업데이트 한 번 (autoSyncTransforms 꺼짐).</summary>
        IEnumerator Settle()
        {
            World.FlushDirtyChunks();
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
        }

        /// <summary>
        /// 지상(x=-3, z=31.5)에서 +X 로 몬다. ReachX 에 닿으면 도달, 30프레임 창 진행이 기대치의 10% 미만이면 스톨(막힘), 아니면 시간 초과.
        /// </summary>
        Passage Drive(StandIn s, float speed, int maxFrames = 1200)
        {
            s.Place(new Vector3(StartX, 0.1f, LaneZ));
            for (int i = 0; i < 20; i++) s.Tick(Vector3.zero);   // 접지 안정화

            var p = new Passage { LandingFrame = -1 };
            var xs = new System.Collections.Generic.List<float>(maxFrames);
            float expected = speed * 30 * Dt;
            for (int f = 0; f < maxFrames; f++)
            {
                s.Tick(Vector3.right * speed);
                float x = s.Foot.x;
                xs.Add(x);
                p.Frames = f + 1;
                p.End = s.Foot;
                p.MaxX = Mathf.Max(p.MaxX, x);
                if (p.LandingFrame < 0 && x >= SurfaceWorld.TrenchEndX + 0.5f) p.LandingFrame = f;

                if (x >= ReachX) { p.Reached = true; p.ReachFrame = f; break; }
                if (f >= 30 && x - xs[f - 30] < 0.10f * expected) { p.Stalled = true; p.StallFrame = f; break; }
            }
            return p;
        }

        // ── 단계별 통과/불통 ────────────────────────────────────────────

        /// <summary>단계 하나에서 ATV 와 트럭을 차례로 몰아 로그 한 덩어리를 남기고 결과를 돌려준다.</summary>
        (Passage atv, Passage truck) DriveBoth(int stage, StringBuilder sb)
        {
            // 한 대씩 차례로: 먼저 간 차가 문 안에 서 있으면 다음 차를 막으므로 몰고 나면 곧바로 치운다 (Destroy 는 프레임 끝이라 비활성부터).
            var a = DriveOne(VehicleKind.Atv, WalkSpeed);
            var t = DriveOne(VehicleKind.LargeTruck, WalkSpeed);   // 소형·대형 트럭은 충돌 크기가 같다
            sb.AppendLine($"        {stage}단계 ({EntranceStages.Name(stage)}, 문 {EntranceStages.DoorWidth(stage):0.#} x {EntranceStages.DoorHeight(stage):0.#}): " +
                          $"ATV(E {VehicleSpec.EffectiveWidth(VehicleKind.Atv):0.00}) {a} / 트럭(E {VehicleSpec.EffectiveWidth(VehicleKind.LargeTruck):0.00}) {t}");
            return (a, t);
        }

        Passage DriveOne(VehicleKind kind, float speed)
        {
            var standIn = new StandIn(kind, bootstrapGo.transform);
            var result = Drive(standIn, speed);
            standIn.Cc.enabled = false;
            standIn.Go.SetActive(false);
            Object.Destroy(standIn.Go);
            return result;
        }

        [UnityTest]
        public IEnumerator 입구_1단계에서는_ATV도_트럭도_끝_벽에서_막힌다_트렌치_3m는_트럭도_지난다()
        {
            Assert.AreEqual(1, World.EntranceStage);
            yield return Settle();

            var sb = new StringBuilder("[검증] 입구 통과 — 스탠드인 캡슐, 지상 x=-3 → +X 로 5m/s\n");
            var (atv, truck) = DriveBoth(1, sb);
            Debug.Log(sb.ToString());

            Assert.IsFalse(atv.Reached, $"1단계인데 ATV 가 광산 안(x≥{ReachX})에 들어갔다: {atv}");
            Assert.IsFalse(truck.Reached, $"1단계인데 트럭이 광산 안(x≥{ReachX})에 들어갔다: {truck}");
            Assert.IsTrue(atv.Stalled && truck.Stalled, $"막힘이 스톨로 잡히지 않았다 (ATV {atv} / 트럭 {truck})");

            // 막힌 곳이 끝 벽이다 (트렌치 자체가 좁아서 중간에 낀 게 아니다): 트렌치 폭 3.0 을 트럭(유효 2.55)도 지나 착지 끝까지 닿는다.
            float atvWall = SurfaceWorld.TrenchEndX + 4f - (VehicleSpec.ControllerRadius(VehicleKind.Atv) + VehicleSpec.SkinWidth(VehicleKind.Atv));
            float truckWall = SurfaceWorld.TrenchEndX + 4f - (VehicleSpec.ControllerRadius(VehicleKind.LargeTruck) + VehicleSpec.SkinWidth(VehicleKind.LargeTruck));
            Assert.Less(atv.End.x, 15f, "ATV 가 끝 벽(x=15)을 넘었다");
            Assert.Less(truck.End.x, 15f, "트럭이 끝 벽(x=15)을 넘었다");
            Assert.GreaterOrEqual(atv.End.x, atvWall - 0.3f, $"ATV 가 끝 벽 앞({atvWall:0.00})까지 못 갔다 — 트렌치 중간에서 막혔다");
            Assert.GreaterOrEqual(truck.End.x, truckWall - 0.3f, $"트럭이 끝 벽 앞({truckWall:0.00})까지 못 갔다 — 트렌치 폭 3.0 을 못 지났다 (E {VehicleSpec.EffectiveWidth(VehicleKind.LargeTruck):0.00})");
            Assert.AreEqual(-5f, truck.End.y, 0.25f, "트럭이 착지면(y=-5)에 서지 못했다");
        }

        [UnityTest]
        public IEnumerator 입구_2단계에서는_ATV만_들어가고_트럭은_문틀에서_막힌다()
        {
            yield return ExpandTo(2);
            Assert.AreEqual(2, World.EntranceStage);

            var sb = new StringBuilder("[검증] 입구 통과 — 스탠드인 캡슐, 지상 x=-3 → +X 로 5m/s\n");
            var (atv, truck) = DriveBoth(2, sb);

            // ATV 는 빠르게도 들어간다 (명세 최고 속도 11 m/s) — 같은 지형, 같은 캡슐
            var atvFast = DriveOne(VehicleKind.Atv, VehicleSpec.MaxSpeed(VehicleKind.Atv));
            sb.AppendLine($"        2단계 ATV 최고 속도 {VehicleSpec.MaxSpeed(VehicleKind.Atv):0} m/s: {atvFast}");
            Debug.Log(sb.ToString());

            Assert.IsTrue(atv.Reached, $"2단계(문 {EntranceStages.DoorWidth(2):0.#} x {EntranceStages.DoorHeight(2):0.#})인데 ATV 가 못 들어갔다: {atv}");
            Assert.IsTrue(atvFast.Reached, $"ATV 가 최고 속도로는 못 들어갔다: {atvFast}");
            Assert.AreEqual(-5f, atv.End.y, 0.25f, "ATV 가 문 안 바닥(y=-5)에 서지 못했다");
            Assert.IsFalse(truck.Reached, $"2단계 문({EntranceStages.DoorWidth(2):0.#})에 트럭(E {VehicleSpec.EffectiveWidth(VehicleKind.LargeTruck):0.00})이 들어갔다: {truck}");
            Assert.IsTrue(truck.Stalled, $"트럭 막힘이 스톨로 잡히지 않았다: {truck}");
            Assert.Less(truck.End.x, 15f, "트럭이 끝 벽 평면(x=15)을 넘었다");
            float truckWall = SurfaceWorld.TrenchEndX + 4f - (VehicleSpec.ControllerRadius(VehicleKind.LargeTruck) + VehicleSpec.SkinWidth(VehicleKind.LargeTruck));
            Assert.GreaterOrEqual(truck.End.x, truckWall - 0.3f - 1.0f, $"트럭이 문틀 앞까지도 못 갔다: {truck}");
        }

        [UnityTest]
        public IEnumerator 입구_3단계에서는_ATV도_트럭도_들어간다()
        {
            yield return ExpandTo(3);
            Assert.AreEqual(3, World.EntranceStage);

            var sb = new StringBuilder("[검증] 입구 통과 — 스탠드인 캡슐, 지상 x=-3 → +X 로 5m/s\n");
            var (atv, truck) = DriveBoth(3, sb);
            Debug.Log(sb.ToString());

            Assert.IsTrue(atv.Reached, $"3단계인데 ATV 가 못 들어갔다: {atv}");
            Assert.IsTrue(truck.Reached, $"3단계(문 {EntranceStages.DoorWidth(3):0.#} x {EntranceStages.DoorHeight(3):0.#})인데 트럭이 못 들어갔다: {truck}");
            Assert.AreEqual(-5f, truck.End.y, 0.25f, "트럭이 문 안 바닥(y=-5)에 서지 못했다");
            Assert.Less(truck.End.x, EntranceStages.DigEndX, "트럭이 문 끝(18.5)을 넘었다 — 지형 밖으로 샜다");
        }

        [UnityTest]
        public IEnumerator 치트처럼_3단계로_직행해도_같은_통과_결과다()
        {
            // 치트(F7) 경로: 2단계를 건너뛰고 3단계 상자를 한 번에 판다 — 문 모양이 같아야 한다.
            string refusal = EntranceExpander.ForceApply(World, 3, Ctx());
            Assert.IsNull(refusal, refusal);
            Assert.AreEqual(3, World.EntranceStage);
            yield return Settle();

            var sb = new StringBuilder("[검증] 입구 통과 — 3단계 직행(치트 경로), 스탠드인 캡슐\n");
            var (atv, truck) = DriveBoth(3, sb);
            Debug.Log(sb.ToString());
            Assert.IsTrue(atv.Reached, $"직행한 3단계에서 ATV 가 못 들어갔다: {atv}");
            Assert.IsTrue(truck.Reached, $"직행한 3단계에서 트럭이 못 들어갔다: {truck}");
        }

        // ── 통과 임계 (문 한 치수만 바꿔 가며 재는 경계) ───────────────

        /// <summary>
        /// 월드를 처음 상태로 되돌린 뒤 **임의 폭 x 높이** 문을 판다 (단계 문과 같은 상자·같은 부호 있는 거리 식 — <see cref="EntranceStages.SignedDistance(float,float,float,float,float)"/>).
        /// 단계 정수는 안 건드린다 (1단계 그대로) — 물리 임계를 재는 용도라 상점·세이브와 무관하다.
        /// </summary>
        IEnumerator FreshDoor(float width, float height)
        {
            Assert.LessOrEqual(width, EntranceStages.DoorWidth(EntranceStages.Last) + 1e-4f, "프로브 문이 3단계 상자보다 넓다");
            Assert.LessOrEqual(height, EntranceStages.DoorHeight(EntranceStages.Last) + 1e-4f, "프로브 문이 3단계 상자보다 높다");
            World.Generate();

            Bounds box = EntranceStages.DigBounds(EntranceStages.Last);   // 가장 큰 단계 상자 안에서만 바뀐다 (1m 여유)
            int i0 = Mathf.Max(0, WorldSettings.SampleIndexOf(box.min.x - 1f));
            int i1 = Mathf.Min(DensityField.SX - 1, WorldSettings.SampleIndexOf(box.max.x + 1f));
            int k0 = Mathf.Max(0, WorldSettings.SampleIndexOf(box.min.z - 1f));
            int k1 = Mathf.Min(DensityField.SZ - 1, WorldSettings.SampleIndexOf(box.max.z + 1f));
            int j0 = Mathf.Max(0, WorldSettings.SampleIndexOfY(box.min.y - 1f));
            int j1 = Mathf.Min(DensityField.SY - 1, WorldSettings.SampleIndexOfY(box.max.y + 1f));
            DensityField field = World.Field;
            for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            for (int i = i0; i <= i1; i++)
            {
                float sd = EntranceStages.SignedDistance(width, height, WorldSettings.SampleCenter(i), WorldSettings.SampleCenterY(j), WorldSettings.SampleCenter(k));
                ushort cavity = DensityScale.FromFloat(0.5f + sd);
                int n = DensityField.Index(i, j, k);
                if (cavity < field.Density[n]) field.Density[n] = cavity;
            }
            World.MarkDirtyRange(i0, j0, k0, i1, j1, k1);
            yield return Settle();
        }

        const float ProbeMargin = 0.05f;   // 임계 앞뒤 간격 — 표본 간격(0.5)의 1/10 이라 모서리 둥글림(≈0.1)이 임계 한쪽으로 쏠려도 판정이 안 뒤집힌다

        /// <summary>
        /// 문 폭이 **2r 보다 0.05 좁으면 막히고 0.05 넓으면 지난다** — 그리고 그 "지나는 폭" 은 충돌 유효 폭 E 보다 좁다.
        /// 즉 E(= 2(r+skin))는 실제 임계가 아니라 보수적 설계 기준이다: 벽에 서는 위치는 r+skin 이지만 틈을 지나는 데는 skin 이 안 든다.
        /// </summary>
        [UnityTest]
        public IEnumerator 문_폭의_실제_통과_임계는_E가_아니라_2r이다()
        {
            var sb = new StringBuilder("[검증] 문 폭 임계 — 스탠드인 캡슐, 높이는 3.5(넉넉), 5m/s\n");
            foreach (var kind in new[] { VehicleKind.Atv, VehicleKind.LargeTruck })
            {
                float threshold = VehicleSpec.PassThroughWidth(kind);   // 2r
                float e = VehicleSpec.EffectiveWidth(kind);

                float narrow = threshold - ProbeMargin;
                yield return FreshDoor(narrow, EntranceStages.DoorHeight(EntranceStages.Last));
                var blocked = DriveOne(kind, WalkSpeed);

                float wide = threshold + ProbeMargin;
                yield return FreshDoor(wide, EntranceStages.DoorHeight(EntranceStages.Last));
                var through = DriveOne(kind, WalkSpeed);

                sb.AppendLine($"        {VehicleSpec.DisplayName(kind)} (r {VehicleSpec.ControllerRadius(kind):0.000}, 2r {threshold:0.000}, E {e:0.000}): " +
                              $"문 {narrow:0.000} → {blocked} / 문 {wide:0.000} (E 보다 {e - wide:0.000} 좁다) → {through}");
                Assert.IsFalse(blocked.Reached, $"{kind}: 문 {narrow:0.000}(2r−{ProbeMargin})에 들어갔다: {blocked}");
                Assert.IsTrue(blocked.Stalled, $"{kind}: 막힘이 스톨로 잡히지 않았다: {blocked}");
                Assert.GreaterOrEqual(blocked.End.x, 13f, $"{kind}: 문틀이 아니라 트렌치 어디선가 막혔다: {blocked}");
                Assert.Less(blocked.End.x, EntranceStages.DigStartX + 2f, $"{kind}: 문 안 깊이 들어간 채 막혔다 — 문틀에서 막힌 게 아니다: {blocked}");
                Assert.IsTrue(through.Reached, $"{kind}: 문 {wide:0.000}(2r+{ProbeMargin})에 못 들어갔다: {through}");
                Assert.Less(wide, e, $"{kind}: 통과한 문 폭이 E 보다 넓다 — 이 시험이 'E 는 보수적 기준' 을 보이지 못한다");
            }
            Debug.Log(sb.ToString());
        }

        /// <summary>문 높이도 같다: CC 높이보다 0.05 낮으면 막히고 0.05 높으면 지난다 — 유효 높이(CC 높이 + 2 skin)보다 낮은 문이 지난다.</summary>
        [UnityTest]
        public IEnumerator 문_높이의_실제_통과_임계는_유효_높이가_아니라_CC_높이다()
        {
            var sb = new StringBuilder("[검증] 문 높이 임계 — 스탠드인 캡슐, 폭은 3.0(넉넉), 5m/s\n");
            foreach (var kind in new[] { VehicleKind.Atv, VehicleKind.LargeTruck })
            {
                float threshold = VehicleSpec.PassThroughHeight(kind);   // CC 높이
                float eh = VehicleSpec.EffectiveHeight(kind);

                float low = threshold - ProbeMargin;
                yield return FreshDoor(EntranceStages.DoorWidth(EntranceStages.Last), low);
                var blocked = DriveOne(kind, WalkSpeed);

                float high = threshold + ProbeMargin;
                yield return FreshDoor(EntranceStages.DoorWidth(EntranceStages.Last), high);
                var through = DriveOne(kind, WalkSpeed);

                sb.AppendLine($"        {VehicleSpec.DisplayName(kind)} (CC 높이 {threshold:0.000}, 유효 높이 {eh:0.000}): " +
                              $"문 {low:0.000} → {blocked} / 문 {high:0.000} (유효 높이보다 {eh - high:0.000} 낮다) → {through}");
                Assert.IsFalse(blocked.Reached, $"{kind}: 문 높이 {low:0.000}(CC−{ProbeMargin})에 들어갔다: {blocked}");
                Assert.IsTrue(blocked.Stalled, $"{kind}: 막힘이 스톨로 잡히지 않았다: {blocked}");
                Assert.GreaterOrEqual(blocked.End.x, 13f, $"{kind}: 문틀이 아니라 트렌치 어디선가 막혔다: {blocked}");
                Assert.Less(blocked.End.x, EntranceStages.DigStartX + 2f, $"{kind}: 문 안 깊이 들어간 채 막혔다 — 문틀에서 막힌 게 아니다: {blocked}");
                Assert.IsTrue(through.Reached, $"{kind}: 문 높이 {high:0.000}(CC+{ProbeMargin})에 못 들어갔다: {through}");
                Assert.Less(high, eh, $"{kind}: 통과한 문 높이가 유효 높이보다 높다 — 이 시험이 'EffectiveHeight 는 보수적 기준' 을 보이지 못한다");
            }
            Debug.Log(sb.ToString());
        }

        // ── 설치물 거부 통합 (상점 → 월드 → 야드) ─────────────────────

        Snapshot Snap => new Snapshot(bootstrap);

        /// <summary>상점 구매 한 번의 전후 상태 (돈·단계·광석) 를 읽는 도우미 — 거부가 아무것도 안 바꿨는지 보려는 것.</summary>
        sealed class Snapshot
        {
            readonly GameBootstrap b;
            public Snapshot(GameBootstrap boot) { b = boot; }

            public int Money => b.Finances.Money;
            public int Stage => b.World.EntranceStage;
            public ushort[] Density() => (ushort[])b.World.Field.Density.Clone();
            public int Copper => b.Inventory.TotalCount(ItemType.CopperOre);
        }

        [UnityTest]
        public IEnumerator 문_위에_상자가_있으면_구매가_거부되고_철거하면_돈이_빠지고_광석이_나온다()
        {
            bootstrap.Finances.Earn(10000);
            var shop = bootstrap.Shop;

            // 문 윗면(y=-2.8) 바로 위 칸의 상자: 칸 자체의 표본은 안 바뀌지만 아래 칸(문 맨 윗 판)이 그 상자의 지지 칸이다.
            var above = new Vector3Int(16, -2, (int)SurfaceWorld.LaneZ);
            CellStage.Room(World, above, new Vector3Int(1, 2, 1));
            // 문 안에 광석이 있게 한다 — 구매가 광석을 인벤에 넣는지 본다 (깎이는 부피 = 지급 개수, 굴착·평탄화와 같은 회계)
            CellStage.FillMaterial(World, new Vector3Int(16, -5, (int)SurfaceWorld.LaneZ), new Vector3Int(2, 2, 1), BlockType.CopperOre);
            yield return Settle();
            Inv.Add(ItemType.StorageBox, 1);
            var box = Yard.InstallBox(above);
            Assert.IsNotNull(box, "무대: 문 위 상자");

            var h = Snap;
            int moneyBefore = h.Money;
            var densityBefore = h.Density();
            int revision = World.Revision;
            int copperBefore = h.Copper;
            // 거부된 계획은 변경이 0 이다 (원자성) — 광석 지급 예측은 상자를 치운 뒤에 세운다.
            var refused = EntranceExpander.Plan(World, 2, Ctx());
            Assert.AreEqual(EntranceRefusal.Installed, refused.Refusal, "무대: 상자가 계획을 거부해야 한다");
            Assert.AreEqual(0, refused.ChangeCount, "거부된 계획이 변경을 들고 있다");

            bool ok = shop.TryBuyEntrance(out string reason);
            Debug.Log($"[검증] 문 위 상자 → 상점에서 2단계 구매: {(ok ? "성공" : "거부")} — \"{reason}\" / 돈 {moneyBefore:N0} → {h.Money:N0}");
            Assert.IsFalse(ok, "설치물이 있는데 구매됐다");
            StringAssert.Contains("상자", reason);
            StringAssert.Contains($"{above.x}, {above.y}, {above.z}", reason);
            Assert.AreEqual(moneyBefore, h.Money, "거부됐는데 돈이 빠졌다");
            Assert.AreEqual(1, h.Stage, "거부됐는데 단계가 올랐다");
            Assert.IsTrue(densityBefore.SequenceEqual(World.Field.Density), "거부됐는데 밀도가 바뀌었다 (원자성)");
            Assert.AreEqual(revision, World.Revision, "거부됐는데 지형 Revision 이 올랐다");
            Assert.AreEqual(copperBefore, h.Copper, "거부됐는데 광석이 지급됐다");
            Assert.AreEqual(reason, shop.EntranceBuyBlock(2), "상점의 미리보기 사유가 실제 거부 사유와 다르다");

            // 철거하면 된다
            Assert.IsTrue(Yard.RemoveBox(box), "무대: 상자 철거");
            Assert.AreEqual(1, Inv.TotalCount(ItemType.StorageBox), "철거한 상자가 인벤으로 돌아오지 않았다");
            var predicted = EntranceExpander.Plan(World, 2, Ctx());
            Assert.IsTrue(predicted.Ok, $"철거했는데 계획이 거부됐다: {predicted.Reason}");
            Assert.IsTrue(shop.TryBuyEntrance(out reason), $"철거했는데 구매가 거부됐다: {reason}");
            Debug.Log($"[검증] 상자 철거 후 2단계 구매: 성공 — 돈 {moneyBefore:N0} → {h.Money:N0} (가격 {EntranceStages.Price(2):N0}), 구리 광석 {copperBefore} → {h.Copper} (예측 {predicted.PredictedOreItems})");

            Assert.AreEqual(moneyBefore - EntranceStages.Price(2), h.Money, "가격만큼 차감되지 않았다");
            Assert.AreEqual(2, h.Stage);
            Assert.Greater(predicted.PredictedOreItems, 0, "무대: 문 안에 광석이 없다 — 지급 시험이 무의미하다");
            Assert.AreEqual(copperBefore + predicted.PredictedOreItems, h.Copper, "깎인 광석 부피만큼 인벤에 들어오지 않았다 (굴착과 같은 회계)");
            yield return Settle();
        }

        [UnityTest]
        public IEnumerator 문_안_컨베이어가_3단계_구매를_거부하고_철거하면_된다()
        {
            bootstrap.Finances.Earn(20000);
            var shop = bootstrap.Shop;

            // 2단계는 상점에서 산다
            Assert.IsTrue(shop.TryBuyEntrance(out string reason), reason);
            Assert.AreEqual(2, World.EntranceStage);
            yield return Settle();

            // 문 안 바닥을 평탄화로 1m 올리고 컨베이어를 놓는다 (게임과 같은 평탄화 → 설치 경로)
            var cell = new Vector3Int(16, -4, (int)SurfaceWorld.LaneZ);
            var flatten = TerrainFlattener.TryFlatten(World, cell, new FlattenContext
            {
                Tier = PickaxeTier.Wood, HasPickaxe = true, Inventory = Inv, Ore = bootstrap.Miner.Ore, Protection = Yard,
            });
            Assert.IsTrue(flatten.Ok && flatten.Applied, $"문 안 바닥을 못 올렸다: {flatten.Reason}");
            World.FlushDirtyChunks();
            Assert.GreaterOrEqual(Yard.Conveyors.Place(cell, ConveyorKind.Straight, Facing.East, true), 0, "무대: 문 안 컨베이어");

            var h = Snap;
            int moneyBefore = h.Money;
            var densityBefore = h.Density();
            bool ok = shop.TryBuyEntrance(out reason);
            Debug.Log($"[검증] 문 안 컨베이어 {cell} → 상점에서 3단계 구매: {(ok ? "성공" : "거부")} — \"{reason}\" / 돈 {moneyBefore:N0} → {h.Money:N0}");
            Assert.IsFalse(ok);
            StringAssert.Contains("컨베이어", reason);
            StringAssert.Contains($"{cell.x}, {cell.y}, {cell.z}", reason);
            Assert.AreEqual(moneyBefore, h.Money, "거부됐는데 돈이 빠졌다");
            Assert.AreEqual(2, h.Stage);
            Assert.IsTrue(densityBefore.SequenceEqual(World.Field.Density), "거부됐는데 밀도가 바뀌었다");

            Assert.IsTrue(Yard.Conveyors.Remove(cell));
            Assert.IsTrue(shop.TryBuyEntrance(out reason), $"철거했는데 거부됐다: {reason}");
            Assert.AreEqual(moneyBefore - EntranceStages.Price(3), h.Money);
            Assert.AreEqual(3, h.Stage);
            yield return Settle();

            // 구매로 만든 3단계에서 트럭이 들어간다 (산 지형이 통과 시험의 지형과 같다)
            var run = DriveOne(VehicleKind.LargeTruck, WalkSpeed);
            Debug.Log($"[검증] 상점에서 산 3단계 → 트럭 {run}");
            Assert.IsTrue(run.Reached, $"상점에서 3단계를 샀는데 트럭이 못 들어간다: {run}");
        }

        // ── 세이브 왕복 ─────────────────────────────────────────────────

        SaveReport SaveNow() =>
            SaveSystem.Save(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, bootstrap.Inventory,
                            bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, bootstrap.Yard, bootstrap.Hotbar);

        LoadReport LoadNow() =>
            SaveSystem.Load(bootstrap.World, bootstrap.PlayerController.transform, bootstrap.PlayerController, bootstrap.Inventory,
                            bootstrap.Finances, bootstrap.Pickaxes, bootstrap.Clock, savePath, bootstrap.Cart, bootstrap.Yard, bootstrap.Hotbar);

        [UnityTest]
        public IEnumerator 세이브_왕복_뒤에도_입구_단계와_문이_그대로라_같은_통과_결과다()
        {
            bootstrap.Finances.Earn(10000);
            Assert.IsTrue(bootstrap.Shop.TryBuyEntrance(out string reason), reason);
            Assert.AreEqual(2, World.EntranceStage);
            yield return Settle();
            var saved = (ushort[])World.Field.Density.Clone();
            var save = SaveNow();
            Assert.IsTrue(save.Ok, save.Message);
            yield return null;

            // 상태를 망친다: 월드를 처음 상태로 다시 만든다 (문도 단계도 사라진다)
            World.Generate();
            yield return Settle();
            Assert.AreEqual(1, World.EntranceStage, "무대: Generate 가 단계를 처음으로 되돌리지 않았다");
            Assert.IsFalse(saved.SequenceEqual(World.Field.Density), "무대: 지형이 망가지지 않았다");

            var blocked = DriveOne(VehicleKind.Atv, WalkSpeed);
            Assert.IsFalse(blocked.Reached, $"무대: 문이 사라졌는데 ATV 가 들어간다: {blocked}");

            var load = LoadNow();
            Assert.IsTrue(load.Ok, load.Message);
            yield return Settle();
            Debug.Log($"[검증] 입구 세이브 왕복: 단계 {World.EntranceStage} (보고 {load.RestoredEntranceStage}), 되돌린 표본 {load.RestoredSamples:N0}개");

            Assert.AreEqual(2, World.EntranceStage, "불러온 입구 단계가 다르다");
            Assert.IsTrue(saved.SequenceEqual(World.Field.Density), "불러온 문 지형이 저장 때와 다르다");

            var sb = new StringBuilder("[검증] 불러온 뒤 통과 — 스탠드인 캡슐\n");
            var (atv, truck) = DriveBoth(2, sb);
            Debug.Log(sb.ToString());
            Assert.IsTrue(atv.Reached, $"불러온 2단계 문에 ATV 가 못 들어간다: {atv}");
            Assert.IsFalse(truck.Reached, $"불러온 2단계 문에 트럭이 들어간다: {truck}");
        }
    }
}
